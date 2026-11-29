import Foundation
import Security

struct ClaudeCodeProvider: UsageProvider {
    let serviceID: ServiceID = .claudeCode

    private static let usageURL = URL(string: "https://api.anthropic.com/api/oauth/usage")!

    func fetchUsage() async -> ServiceUsage {
        let now = Date()

        // 1. Prefer in-app WebView session if the user logged in via the app.
        let webLoggedIn = await MainActor.run { WebSessionManager.shared.isWebLoggedIn(.claudeCode) }
        if webLoggedIn {
            do {
                let data = try await MainActor.run { WebSessionManager.shared }.fetchClaudeUsageJSON()
                return Self.parseResponse(data: data, now: now)
            } catch WebSessionError.authRequired {
                return ServiceUsage(
                    id: .claudeCode,
                    displayName: serviceID.displayName,
                    fetchedAt: now,
                    fiveHour: nil,
                    weekly: nil,
                    status: .authRequired("セッション期限切れ（メニューバーの「ログイン」から再サインインしてください）")
                )
            } catch WebSessionError.rateLimited {
                return ServiceUsage(
                    id: .claudeCode,
                    displayName: serviceID.displayName,
                    fetchedAt: now,
                    fiveHour: nil,
                    weekly: nil,
                    status: .rateLimited(retryAfterSeconds: nil)
                )
            } catch {
                // Fall through to local Keychain credentials if available.
            }
        }

        // 2. Fallback to Claude Code Keychain / local credentials file.
        guard let token = loadOAuthToken() else {
            return ServiceUsage(
                id: .claudeCode,
                displayName: serviceID.displayName,
                fetchedAt: now,
                fiveHour: nil,
                weekly: nil,
                status: .authRequired("メニューバーの「ログイン」から Claude にサインインしてください")
            )
        }

        var request = URLRequest(url: Self.usageURL)
        request.httpMethod = "GET"
        request.setValue("Bearer \(token)", forHTTPHeaderField: "Authorization")
        request.setValue("oauth-2025-04-20", forHTTPHeaderField: "anthropic-beta")
        request.setValue("claude-code/1.0", forHTTPHeaderField: "User-Agent")
        request.setValue("application/json", forHTTPHeaderField: "Accept")

        do {
            let (data, response) = try await ProviderHTTP.session.data(for: request)
            guard let http = response as? HTTPURLResponse else {
                return .unavailable(for: .claudeCode, message: "不正なHTTPレスポンス", now: now)
            }
            switch http.statusCode {
            case 200:
                return Self.parseResponse(data: data, now: now)
            case 401, 403:
                return ServiceUsage(
                    id: .claudeCode,
                    displayName: serviceID.displayName,
                    fetchedAt: now,
                    fiveHour: nil,
                    weekly: nil,
                    status: .authRequired("トークン期限切れ（Claude Code で再ログインしてください）")
                )
            case 429:
                return ServiceUsage(
                    id: .claudeCode,
                    displayName: serviceID.displayName,
                    fetchedAt: now,
                    fiveHour: nil,
                    weekly: nil,
                    status: .rateLimited(retryAfterSeconds: ProviderHTTP.parseRetryAfter(http))
                )
            default:
                return .unavailable(for: .claudeCode, message: "HTTP \(http.statusCode)", now: now)
            }
        } catch {
            return .unavailable(for: .claudeCode, message: "通信エラー: \(error.localizedDescription)", now: now)
        }
    }

    static func parseResponse(data: Data, now: Date = .now) -> ServiceUsage {
        struct APIWindow: Decodable {
            let utilization: Double?
            let resets_at: String?
        }
        struct APIResponse: Decodable {
            let five_hour: APIWindow?
            let seven_day: APIWindow?
        }

        guard let decoded = try? JSONDecoder().decode(APIResponse.self, from: data) else {
            return .unavailable(for: .claudeCode, message: "レスポンスの解析に失敗しました", now: now)
        }

        let fiveHour: UsageWindow? = decoded.five_hour.flatMap { window in
            guard let util = window.utilization else { return nil }
            return UsageWindow(
                label: "5h",
                utilization: util / 100.0,
                resetsAt: UsageDateFormatting.parseISO8601(window.resets_at)
            )
        }

        let weekly: UsageWindow? = decoded.seven_day.flatMap { window in
            guard let util = window.utilization else { return nil }
            return UsageWindow(
                label: "7d",
                utilization: util / 100.0,
                resetsAt: UsageDateFormatting.parseISO8601(window.resets_at)
            )
        }

        return ServiceUsage(
            id: .claudeCode,
            displayName: ServiceID.claudeCode.displayName,
            fetchedAt: now,
            fiveHour: fiveHour,
            weekly: weekly,
            status: .ok
        )
    }

    private func loadOAuthToken() -> String? {
        if let keychainData = readKeychainItem(service: "Claude Code-credentials"),
           let token = Self.extractToken(from: keychainData) {
            return token
        }
        let fallbackFile = FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent(".claude/.credentials.json")
        if let fileData = try? Data(contentsOf: fallbackFile),
           let token = Self.extractToken(from: fileData) {
            return token
        }
        return nil
    }

    private func readKeychainItem(service: String) -> Data? {
        let query: [String: Any] = [
            kSecClass as String: kSecClassGenericPassword,
            kSecAttrService as String: service,
            kSecReturnData as String: true,
            kSecMatchLimit as String: kSecMatchLimitOne
        ]
        var result: AnyObject?
        let status = SecItemCopyMatching(query as CFDictionary, &result)
        guard status == errSecSuccess, let data = result as? Data else {
            return nil
        }
        return data
    }

    static func extractToken(from data: Data) -> String? {
        guard let json = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else {
            return nil
        }
        if let oauth = json["claudeAiOauth"] as? [String: Any] {
            if let token = oauth["accessToken"] as? String, !token.isEmpty { return token }
            if let token = oauth["access_token"] as? String, !token.isEmpty { return token }
        }
        if let token = json["accessToken"] as? String, !token.isEmpty { return token }
        if let token = json["access_token"] as? String, !token.isEmpty { return token }
        return nil
    }
}
