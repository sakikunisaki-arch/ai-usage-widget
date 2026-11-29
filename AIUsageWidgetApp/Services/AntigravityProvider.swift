import Foundation

struct AntigravityProvider: UsageProvider {
    let serviceID: ServiceID = .antigravity

    static let customBinaryPathDefaultsKey = "antigravity.customAgyPath"

    func fetchUsage() async -> ServiceUsage {
        let now = Date()
        guard let agyPath = resolveAgyBinaryPath() else {
            return .unavailable(
                for: .antigravity,
                message: "agy CLI が見つかりません（メニューバー設定でパス指定または agy を導入してください）",
                now: now
            )
        }

        do {
            let output = try await runProcess(executable: agyPath, arguments: ["-p", "/usage", "--output-format", "json"])
            return Self.parseCLIOutput(output, now: now)
        } catch {
            return .unavailable(for: .antigravity, message: "agy 実行エラー: \(error.localizedDescription)", now: now)
        }
    }

    static func normalizePath(_ raw: String) -> String {
        let trimmed = raw
            .trimmingCharacters(in: .whitespacesAndNewlines)
            .trimmingCharacters(in: CharacterSet(charactersIn: "\"'"))
        return (trimmed as NSString).expandingTildeInPath
    }

    func resolveAgyBinaryPath() -> String? {
        if let rawCustom = UserDefaults.standard.string(forKey: Self.customBinaryPathDefaultsKey) {
            let custom = Self.normalizePath(rawCustom)
            if !custom.isEmpty, FileManager.default.isExecutableFile(atPath: custom) {
                return custom
            }
        }

        let home = FileManager.default.homeDirectoryForCurrentUser.path
        let candidates = [
            "/opt/homebrew/bin/agy",
            "/usr/local/bin/agy",
            "\(home)/.local/bin/agy",
            "\(home)/.antigravity/antigravity/bin/agy",
            "\(home)/.npm-global/bin/agy",
            "/Applications/Antigravity.app/Contents/Resources/app/bin/agy"
        ]
        for path in candidates where FileManager.default.isExecutableFile(atPath: path) {
            return path
        }

        // Resolve via user's login shell PATH (captures Homebrew, nvm, volta, mise, etc.).
        if let resolved = resolveViaLoginShell(),
           FileManager.default.isExecutableFile(atPath: resolved) {
            return resolved
        }
        return nil
    }

    private func resolveViaLoginShell() -> String? {
        let process = Process()
        process.executableURL = URL(fileURLWithPath: "/bin/zsh")
        process.arguments = ["-lc", "command -v agy"]
        let pipe = Pipe()
        process.standardOutput = pipe
        process.standardError = Pipe()
        do {
            try process.run()
            process.waitUntilExit()
            guard process.terminationStatus == 0 else { return nil }
            let data = pipe.fileHandleForReading.readDataToEndOfFile()
            let path = String(data: data, encoding: .utf8)?.trimmingCharacters(in: .whitespacesAndNewlines)
            return (path?.isEmpty == false) ? path : nil
        } catch {
            return nil
        }
    }

    private func runProcess(executable: String, arguments: [String]) async throws -> String {
        try await withCheckedThrowingContinuation { continuation in
            DispatchQueue.global(qos: .utility).async {
                let process = Process()
                process.executableURL = URL(fileURLWithPath: executable)
                process.arguments = arguments

                var env = ProcessInfo.processInfo.environment
                let extraPaths = "/opt/homebrew/bin:/usr/local/bin:\(FileManager.default.homeDirectoryForCurrentUser.path)/.local/bin"
                env["PATH"] = extraPaths + ":" + (env["PATH"] ?? "/usr/bin:/bin")
                process.environment = env

                let stdoutPipe = Pipe()
                let stderrPipe = Pipe()
                process.standardOutput = stdoutPipe
                process.standardError = stderrPipe

                do {
                    try process.run()
                } catch {
                    continuation.resume(throwing: error)
                    return
                }

                let deadline = Date().addingTimeInterval(45)
                while process.isRunning && Date() < deadline {
                    Thread.sleep(forTimeInterval: 0.1)
                }
                if process.isRunning {
                    process.terminate()
                    continuation.resume(throwing: NSError(
                        domain: "AntigravityProvider",
                        code: -1,
                        userInfo: [NSLocalizedDescriptionKey: "タイムアウトしました"]
                    ))
                    return
                }

                let outData = stdoutPipe.fileHandleForReading.readDataToEndOfFile()
                let errData = stderrPipe.fileHandleForReading.readDataToEndOfFile()
                let outText = String(data: outData, encoding: .utf8) ?? ""
                let errText = String(data: errData, encoding: .utf8) ?? ""

                if process.terminationStatus != 0 && outText.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
                    continuation.resume(throwing: NSError(
                        domain: "AntigravityProvider",
                        code: Int(process.terminationStatus),
                        userInfo: [NSLocalizedDescriptionKey: errText.isEmpty ? "終了コード \(process.terminationStatus)" : errText]
                    ))
                    return
                }
                continuation.resume(returning: outText)
            }
        }
    }

    /// Parses JSON or plain-text output from `agy -p /usage --output-format json`.
    static func parseCLIOutput(_ rawOutput: String, now: Date = .now) -> ServiceUsage {
        let trimmed = rawOutput.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else {
            return .unavailable(for: .antigravity, message: "agy から空の出力が返りました", now: now)
        }

        if let data = trimmed.data(using: .utf8),
           let json = try? JSONSerialization.jsonObject(with: data) {
            if let parsed = parseJSONObject(json, now: now) {
                return parsed
            }
        }

        // Fallback: text extraction (e.g. "5h: 25%" / "Weekly: 40%")
        let fiveHour = extractWindowFromText(trimmed, patterns: ["5\\s*h", "5[- ]hour", "five[_ ]hour"], label: "5h")
        let weekly = extractWindowFromText(trimmed, patterns: ["7\\s*d", "week", "weekly", "seven[_ ]day"], label: "7d")
        if fiveHour != nil || weekly != nil {
            return ServiceUsage(
                id: .antigravity,
                displayName: ServiceID.antigravity.displayName,
                fetchedAt: now,
                fiveHour: fiveHour,
                weekly: weekly,
                status: .ok
            )
        }

        return .unavailable(for: .antigravity, message: "agy /usage の出力形式を認識できませんでした", now: now)
    }

    private static func parseJSONObject(_ obj: Any, now: Date) -> ServiceUsage? {
        guard let dict = obj as? [String: Any] else { return nil }

        // 1. Official agy JSON schema: command.data.groups[].buckets[]
        if let command = dict["command"] as? [String: Any],
           let data = command["data"] as? [String: Any],
           let groups = data["groups"] as? [[String: Any]],
           !groups.isEmpty {
            let targetGroup = groups.first { group in
                let name = (group["name"] as? String ?? "").lowercased()
                return name.contains("gemini")
            } ?? groups[0]

            if let buckets = targetGroup["buckets"] as? [[String: Any]] {
                var fiveHour: UsageWindow?
                var weekly: UsageWindow?

                for bucket in buckets {
                    let windowKey = (bucket["window"] as? String ?? "").lowercased()
                    let idKey = (bucket["id"] as? String ?? "").lowercased()
                    guard let remaining = bucket["remaining_fraction"] as? Double else { continue }
                    let utilization = min(max(1.0 - remaining, 0.0), 1.0)
                    let rawReset = UsageDateFormatting.parseISO8601(bucket["reset_time"] as? String)
                    // Ignore Unix epoch sentinel (1970-01-01T00:00:00Z) when unused.
                    let resetsAt = rawReset.flatMap { $0.timeIntervalSince1970 > 86400 ? $0 : nil }

                    if windowKey == "5h" || idKey.contains("5h") {
                        fiveHour = UsageWindow(label: "5h", utilization: utilization, resetsAt: resetsAt)
                    } else if windowKey == "weekly" || idKey.contains("weekly") {
                        weekly = UsageWindow(label: "7d", utilization: utilization, resetsAt: resetsAt)
                    }
                }

                if fiveHour != nil || weekly != nil {
                    return ServiceUsage(
                        id: .antigravity,
                        displayName: ServiceID.antigravity.displayName,
                        fetchedAt: now,
                        fiveHour: fiveHour,
                        weekly: weekly,
                        status: .ok
                    )
                }
            }
        }

        // 2. Direct keys (five_hour / seven_day / weekly)
        let fiveHour = parseWindowDict(
            dict["five_hour"] as? [String: Any]
            ?? dict["fiveHour"] as? [String: Any]
            ?? dict["5h"] as? [String: Any],
            label: "5h"
        )
        let weekly = parseWindowDict(
            dict["weekly"] as? [String: Any]
            ?? dict["seven_day"] as? [String: Any]
            ?? dict["sevenDay"] as? [String: Any]
            ?? dict["7d"] as? [String: Any],
            label: "7d"
        )

        if fiveHour != nil || weekly != nil {
            return ServiceUsage(
                id: .antigravity,
                displayName: ServiceID.antigravity.displayName,
                fetchedAt: now,
                fiveHour: fiveHour,
                weekly: weekly,
                status: .ok
            )
        }

        // Nested wrapper such as {"result": "..."} or {"usage": {...}}
        if let nested = dict["usage"] {
            return parseJSONObject(nested, now: now)
        }
        if let nestedText = dict["result"] as? String ?? dict["output"] as? String ?? dict["text"] as? String {
            let fiveH = extractWindowFromText(nestedText, patterns: ["5\\s*h", "5[- ]hour"], label: "5h")
            let week = extractWindowFromText(nestedText, patterns: ["7\\s*d", "week", "weekly"], label: "7d")
            if fiveH != nil || week != nil {
                return ServiceUsage(
                    id: .antigravity,
                    displayName: ServiceID.antigravity.displayName,
                    fetchedAt: now,
                    fiveHour: fiveH,
                    weekly: week,
                    status: .ok
                )
            }
        }
        return nil
    }

    private static func parseWindowDict(_ dict: [String: Any]?, label: String) -> UsageWindow? {
        guard let dict else { return nil }
        let rawUtil: Double? = {
            if let v = dict["utilization"] as? Double { return v > 1.0 ? v / 100.0 : v }
            if let v = dict["used_percent"] as? Double { return v / 100.0 }
            if let v = dict["usedPercent"] as? Double { return v / 100.0 }
            if let v = dict["remaining_percent"] as? Double { return max(0.0, 1.0 - v / 100.0) }
            if let v = dict["remainingFraction"] as? Double { return max(0.0, 1.0 - v) }
            return nil
        }()
        guard let util = rawUtil else { return nil }

        let resetsAt: Date? = {
            if let iso = dict["resets_at"] as? String ?? dict["resetsAt"] as? String ?? dict["resetTime"] as? String {
                return UsageDateFormatting.parseISO8601(iso)
            }
            if let ts = dict["reset_at"] as? Double {
                return Date(timeIntervalSince1970: ts)
            }
            return nil
        }()
        return UsageWindow(label: label, utilization: util, resetsAt: resetsAt)
    }

    private static func extractWindowFromText(_ text: String, patterns: [String], label: String) -> UsageWindow? {
        for pattern in patterns {
            let regexString = "(?i)(?:\(pattern))[^\\n%]*?(\\d{1,3}(?:\\.\\d+)?)\\s*%"
            guard let regex = try? NSRegularExpression(pattern: regexString) else { continue }
            let range = NSRange(text.startIndex..<text.endIndex, in: text)
            if let match = regex.firstMatch(in: text, range: range),
               match.numberOfRanges >= 2,
               let numRange = Range(match.range(at: 1), in: text),
               let percent = Double(text[numRange]) {
                return UsageWindow(label: label, utilization: percent / 100.0, resetsAt: nil)
            }
        }
        return nil
    }
}
