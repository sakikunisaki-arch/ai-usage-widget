import Foundation

enum ServiceID: String, Codable, CaseIterable, Identifiable, Sendable {
    case codex
    case claudeCode
    case antigravity

    var id: String { rawValue }

    var displayName: String {
        switch self {
        case .codex: return "Codex"
        case .claudeCode: return "Claude Code"
        case .antigravity: return "Antigravity"
        }
    }
}

enum FetchStatus: Codable, Equatable, Sendable {
    case ok
    case authRequired(String)
    case rateLimited(retryAfterSeconds: Int?)
    case unavailable(String)

    var isOK: Bool {
        if case .ok = self { return true }
        return false
    }

    var badgeText: String? {
        switch self {
        case .ok:
            return nil
        case .authRequired:
            return "要ログイン"
        case .rateLimited:
            return "制限中"
        case .unavailable:
            return "未取得"
        }
    }

    var detailMessage: String? {
        switch self {
        case .ok:
            return nil
        case .authRequired(let msg):
            return msg
        case .rateLimited(let seconds):
            if let seconds {
                return "レート制限中（約\(max(1, seconds / 60))分後に再試行）"
            }
            return "レート制限中（しばらく待って再試行）"
        case .unavailable(let msg):
            return msg
        }
    }
}

struct UsageWindow: Codable, Equatable, Sendable {
    /// Short label such as "5h" or "7d".
    let label: String
    /// Normalized utilization ratio in 0.0...1.0 (values > 1.0 are clamped for bar width).
    let utilization: Double
    /// Reset timestamp if available from the provider.
    let resetsAt: Date?

    var clampedUtilization: Double {
        min(max(utilization, 0.0), 1.0)
    }

    var percentInt: Int {
        Int((max(utilization, 0.0) * 100.0).rounded())
    }
}

struct ServiceUsage: Codable, Identifiable, Equatable, Sendable {
    let id: ServiceID
    let displayName: String
    let fetchedAt: Date
    let fiveHour: UsageWindow?
    let weekly: UsageWindow?
    let status: FetchStatus

    static func placeholder(for service: ServiceID, now: Date = .now) -> ServiceUsage {
        switch service {
        case .codex:
            return ServiceUsage(
                id: .codex,
                displayName: service.displayName,
                fetchedAt: now,
                fiveHour: UsageWindow(label: "5h", utilization: 0.42, resetsAt: now.addingTimeInterval(2 * 3600 + 15 * 60)),
                weekly: UsageWindow(label: "7d", utilization: 0.28, resetsAt: now.addingTimeInterval(4 * 86400 + 3 * 3600)),
                status: .ok
            )
        case .claudeCode:
            return ServiceUsage(
                id: .claudeCode,
                displayName: service.displayName,
                fetchedAt: now,
                fiveHour: UsageWindow(label: "5h", utilization: 0.78, resetsAt: now.addingTimeInterval(48 * 60)),
                weekly: UsageWindow(label: "7d", utilization: 0.62, resetsAt: now.addingTimeInterval(2 * 86400 + 11 * 3600)),
                status: .ok
            )
        case .antigravity:
            return ServiceUsage(
                id: .antigravity,
                displayName: service.displayName,
                fetchedAt: now,
                fiveHour: UsageWindow(label: "5h", utilization: 0.15, resetsAt: now.addingTimeInterval(4 * 3600 + 30 * 60)),
                weekly: UsageWindow(label: "7d", utilization: 0.20, resetsAt: now.addingTimeInterval(5 * 86400 + 18 * 3600)),
                status: .ok
            )
        }
    }

    static func unavailable(for service: ServiceID, message: String, now: Date = .now) -> ServiceUsage {
        ServiceUsage(
            id: service,
            displayName: service.displayName,
            fetchedAt: now,
            fiveHour: nil,
            weekly: nil,
            status: .unavailable(message)
        )
    }
}

struct UsageSnapshot: Codable, Equatable, Sendable {
    let updatedAt: Date
    let services: [ServiceUsage]

    static func placeholder(now: Date = .now) -> UsageSnapshot {
        UsageSnapshot(
            updatedAt: now,
            services: ServiceID.allCases.map { ServiceUsage.placeholder(for: $0, now: now) }
        )
    }

    static func empty(now: Date = .now) -> UsageSnapshot {
        UsageSnapshot(
            updatedAt: now,
            services: ServiceID.allCases.map {
                ServiceUsage.unavailable(for: $0, message: "メニューバーアプリからデータ取得待ち", now: now)
            }
        )
    }
}

enum UsageDateFormatting {
    static func parseISO8601(_ value: String?) -> Date? {
        guard let value, !value.isEmpty else { return nil }
        let withFractional = ISO8601DateFormatter()
        withFractional.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        if let date = withFractional.date(from: value) {
            return date
        }
        let standard = ISO8601DateFormatter()
        standard.formatOptions = [.withInternetDateTime]
        return standard.date(from: value)
    }

    /// Formats a remaining duration concisely (e.g. "2h 15m", "4d 3h", "45m").
    static func remainingString(until target: Date?, now: Date = .now) -> String {
        guard let target else { return "--" }
        let seconds = Int(target.timeIntervalSince(now))
        if seconds <= 0 {
            return "まもなく"
        }
        let days = seconds / 86400
        let hours = (seconds % 86400) / 3600
        let minutes = (seconds % 3600) / 60
        if days > 0 {
            return "\(days)d \(hours)h"
        }
        if hours > 0 {
            return "\(hours)h \(minutes)m"
        }
        return "\(max(1, minutes))m"
    }

    static func elapsedString(since date: Date, now: Date = .now) -> String {
        let seconds = max(0, Int(now.timeIntervalSince(date)))
        if seconds < 60 { return "今" }
        let minutes = seconds / 60
        if minutes < 60 { return "\(minutes)分前" }
        let hours = minutes / 60
        if hours < 24 { return "\(hours)時間前" }
        return "\(hours / 24)日前"
    }
}
