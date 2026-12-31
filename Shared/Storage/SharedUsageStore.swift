import Foundation

enum SharedAppConfig {
    /// Resolved automatically from Info.plist (`$(TeamIdentifierPrefix)com.local.aiusagewidget`)
    /// so anyone can build with their own Apple Team ID without editing source code.
    static var appGroupIdentifier: String {
        if let value = Bundle.main.object(forInfoDictionaryKey: "AppGroupIdentifier") as? String,
           !value.isEmpty,
           !value.contains("$(") {
            return value
        }
        return "com.local.aiusagewidget"
    }
    static let widgetKind = "AIUsageWidget"
    static let snapshotFileName = "usage_snapshot.json"
    static let enabledServicesFileName = "enabled_services.json"
    static let defaultsSnapshotKey = "aiusage.latestSnapshotJSON"
    static let defaultsEnabledServicesKey = "aiusage.enabledServices"
}

final class SharedUsageStore: Sendable {
    static let shared = SharedUsageStore()

    private let appGroupIdentifier: String

    init(appGroupIdentifier: String = SharedAppConfig.appGroupIdentifier) {
        self.appGroupIdentifier = appGroupIdentifier
    }

    func snapshotFileURL() -> URL? {
        guard let containerURL = FileManager.default.containerURL(
            forSecurityApplicationGroupIdentifier: appGroupIdentifier
        ) else {
            return nil
        }
        return containerURL.appendingPathComponent(SharedAppConfig.snapshotFileName)
    }

    func enabledServicesFileURL() -> URL? {
        guard let containerURL = FileManager.default.containerURL(
            forSecurityApplicationGroupIdentifier: appGroupIdentifier
        ) else {
            return nil
        }
        return containerURL.appendingPathComponent(SharedAppConfig.enabledServicesFileName)
    }

    func saveEnabledServices(_ enabled: Set<ServiceID>) {
        let rawValues = ServiceID.allCases
            .filter { enabled.contains($0) }
            .map(\.rawValue)

        // 1. Save to App Group UserDefaults (works reliably across Sandbox via cfprefsd).
        if let defaults = UserDefaults(suiteName: appGroupIdentifier) {
            defaults.set(rawValues, forKey: SharedAppConfig.defaultsEnabledServicesKey)
            defaults.synchronize()
        }

        // 2. Also write to App Group container file when permitted.
        if let url = enabledServicesFileURL(),
           let data = try? JSONEncoder().encode(rawValues) {
            try? FileManager.default.createDirectory(
                at: url.deletingLastPathComponent(),
                withIntermediateDirectories: true
            )
            try? data.write(to: url, options: .atomic)
        }
    }

    /// Returns the user's explicitly saved enabled services, or `nil` if never configured yet.
    func loadConfiguredEnabledServices() -> Set<ServiceID>? {
        // 1. Check App Group UserDefaults first (atomic across Sandbox via cfprefsd).
        if let defaults = UserDefaults(suiteName: appGroupIdentifier),
           let rawValues = defaults.object(forKey: SharedAppConfig.defaultsEnabledServicesKey) as? [String] {
            return Set(rawValues.compactMap(ServiceID.init(rawValue:)))
        }

        // 2. Fallback to App Group container JSON file.
        if let url = enabledServicesFileURL(),
           let data = try? Data(contentsOf: url),
           let rawValues = try? JSONDecoder().decode([String].self, from: data) {
            return Set(rawValues.compactMap(ServiceID.init(rawValue:)))
        }

        return nil
    }

    func loadEnabledServices() -> Set<ServiceID> {
        loadConfiguredEnabledServices() ?? Set(ServiceID.allCases)
    }

    func save(_ snapshot: UsageSnapshot) throws {
        let encoder = JSONEncoder()
        encoder.dateEncodingStrategy = .iso8601
        encoder.outputFormatting = [.prettyPrinted, .sortedKeys]
        let data = try encoder.encode(snapshot)

        // 1. Save to App Group UserDefaults (works reliably across Sandbox via cfprefsd).
        var savedToDefaults = false
        if let defaults = UserDefaults(suiteName: appGroupIdentifier) {
            defaults.set(data, forKey: SharedAppConfig.defaultsSnapshotKey)
            defaults.synchronize()
            savedToDefaults = true
        }

        // 2. Also write to App Group container file when permitted.
        if let url = snapshotFileURL() {
            do {
                try FileManager.default.createDirectory(
                    at: url.deletingLastPathComponent(),
                    withIntermediateDirectories: true
                )
                try data.write(to: url, options: .atomic)
                return
            } catch {
                if savedToDefaults {
                    return
                }
                throw error
            }
        }

        if !savedToDefaults {
            throw NSError(
                domain: "SharedUsageStore",
                code: -1,
                userInfo: [NSLocalizedDescriptionKey: "App Group (\(appGroupIdentifier)) へ保存できませんでした"]
            )
        }
    }

    func load() -> UsageSnapshot? {
        let decoder = JSONDecoder()
        decoder.dateDecodingStrategy = .iso8601

        // 1. Try App Group container file first.
        if let url = snapshotFileURL(),
           let data = try? Data(contentsOf: url),
           let decoded = try? decoder.decode(UsageSnapshot.self, from: data) {
            return decoded
        }

        // 2. Fallback to App Group UserDefaults.
        if let defaults = UserDefaults(suiteName: appGroupIdentifier),
           let data = defaults.data(forKey: SharedAppConfig.defaultsSnapshotKey),
           let decoded = try? decoder.decode(UsageSnapshot.self, from: data) {
            return decoded
        }

        return nil
    }
}
