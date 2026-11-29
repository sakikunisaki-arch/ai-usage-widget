import Foundation

struct CodexProvider: UsageProvider {
    let serviceID: ServiceID = .codex

    private static let usageURL = URL(string: "https://chatgpt.com/backend-api/wham/usage")!

    struct Credentials {
        let accessToken: String
        let accountID: String?
    }

    func fetchUsage() async -> ServiceUsage {
        let now = Date()

        // 1. Prefer in-app WebView session if the user logged in via the app.
        let webLoggedIn = await MainActor.run { WebSessionManager.shared.isWebLoggedIn(.codex) }
        if webLoggedIn {
            do {
                let data = try await MainActor.run { WebSessionManager.shared }.fetchCodexUsageJSON()
                return Self.parseResponse(data: data, now: now)
            } catch WebSessionError.authRequired {
                return ServiceUsage(
                    id: .codex,
                    displayName: serviceID.displayName,
                    fetchedAt: now,
                    fiveHour: nil,
                    weekly: nil,
                    status: .authRequired("セッション期限切れ（メニューバーの「ログイン」から再サインインしてください）")
                )
            } catch WebSessionError.rateLimited {
                return ServiceUsage(
                    id: .codex,
                    displayName: serviceID.displayName,
                    fetchedAt: now,
                    fiveHour: nil,
                    weekly: nil,
                    status: .rateLimited(retryAfterSeconds: nil)
                )
            } catch {
                // Fall through to local CLI credentials if available.
            }
        }

        // 2. Fallback to ~/.codex/auth.json from Codex CLI.
        guard let creds = loadCredentials() else {
            return ServiceUsage(
                id: .codex,
                displayName: serviceID.displayName,
                fetchedAt: now,
                fiveHour: nil,
                weekly: nil,
                status: .authRequired("メニューバーの「ログイン」から ChatGPT にサインインしてください")
            )
        }

        var request = URLRequest(url: Self.usageURL)
        request.httpMethod = "GET"
        request.setValue("Bearer \(creds.accessToken)", forHTTPHeaderField: "Authorization")
        if let accountID = creds.accountID, !accountID.isEmpty {
            request.setValue(accountID, forHTTPHeaderField: "ChatGPT-Account-Id")
        }
        request.setValue("application/json", forHTTPHeaderField: "Accept")
        request.setValue("codex-cli", forHTTPHeaderField: "User-Agent")

        do {
            let (data, response) = try await ProviderHTTP.session.data(for: request)
            guard let http = response as? HTTPURLResponse else {
                return .unavailable(for: .codex, message: "不正なHTTPレスポンス", now: now)
            }
            switch http.statusCode {
            case 200:
                return Self.parseResponse(data: data, now: now)
            case 401, 403:
                return ServiceUsage(
                    id: .codex,
                    displayName: serviceID.displayName,
                    fetchedAt: now,
                    fiveHour: nil,
                    weekly: nil,
                    status: .authRequired("トークン期限切れ（Codex CLI で再ログインしてください）")
                )
            case 429:
                return ServiceUsage(
                    id: .codex,
                    displayName: serviceID.displayName,
                    fetchedAt: now,
                    fiveHour: nil,
                    weekly: nil,
                    status: .rateLimited(retryAfterSeconds: ProviderHTTP.parseRetryAfter(http))
                )
            default:
                return .unavailable(for: .codex, message: "HTTP \(http.statusCode)", now: now)
            }
        } catch {
            return .unavailable(for: .codex, message: "通信エラー: \(error.localizedDescription)", now: now)
        }
    }

    static func parseResponse(data: Data, now: Date = .now) -> ServiceUsage {
        struct RawWindow: Decodable {
            let used_percent: Double?
            let limit_window_seconds: Int?
            let reset_after_seconds: Double?
            let reset_at: Double?
        }
        struct RateLimitBlock: Decodable {
            let primary_window: RawWindow?
            let secondary_window: RawWindow?
        }
        struct APIResponse: Decodable {
            let rate_limit: RateLimitBlock?
        }

        guard let decoded = try? JSONDecoder().decode(APIResponse.self, from: data),
              let rateLimit = decoded.rate_limit else {
            return .unavailable(for: .codex, message: "レスポンスの解析に失敗しました", now: now)
        }

        var fiveHour: UsageWindow?
        var weekly: UsageWindow?

        let windows = [rateLimit.primary_window, rateLimit.secondary_window].compactMap { $0 }
        for raw in windows {
            guard let usedPercent = raw.used_percent else { continue }
            let resetsAt: Date? = {
                if let ts = raw.reset_at {
                    return Date(timeIntervalSince1970: ts)
                }
                if let after = raw.reset_after_seconds {
                    return now.addingTimeInterval(after)
                }
                return nil
            }()

            let windowSeconds = raw.limit_window_seconds ?? 18000
            if windowSeconds <= 86400 {
                if fiveHour == nil {
                    let label = windowSeconds == 18000 ? "5h" : "\(max(1, windowSeconds / 3600))h"
                    fiveHour = UsageWindow(label: label, utilization: usedPercent / 100.0, resetsAt: resetsAt)
                }
            } else {
                if weekly == nil {
                    weekly = UsageWindow(label: "7d", utilization: usedPercent / 100.0, resetsAt: resetsAt)
                }
            }
        }

        return ServiceUsage(
            id: .codex,
            displayName: ServiceID.codex.displayName,
            fetchedAt: now,
            fiveHour: fiveHour,
            weekly: weekly,
            status: .ok
        )
    }

    private func loadCredentials() -> Credentials? {
        let authURL = FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent(".codex/auth.json")
        guard let data = try? Data(contentsOf: authURL),
              let json = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
              let tokens = json["tokens"] as? [String: Any],
              let accessToken = tokens["access_token"] as? String,
              !accessToken.isEmpty else {
            return nil
        }
        let accountID = tokens["account_id"] as? String
        return Credentials(accessToken: accessToken, accountID: accountID)
    }
}
