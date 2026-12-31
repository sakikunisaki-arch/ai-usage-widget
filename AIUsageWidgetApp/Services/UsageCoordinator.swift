import AppKit
import Combine
import Foundation
import ServiceManagement
import WidgetKit

@MainActor
final class UsageCoordinator: ObservableObject {
    static let refreshIntervalDefaultsKey = "aiusage.refreshIntervalMinutes"

    @Published var snapshot: UsageSnapshot
    @Published var enabledServices: Set<ServiceID>
    @Published var isRefreshing: Bool = false
    @Published var lastErrorMessage: String?
    @Published var refreshIntervalMinutes: Int {
        didSet {
            UserDefaults.standard.set(refreshIntervalMinutes, forKey: Self.refreshIntervalDefaultsKey)
            restartTimer()
        }
    }
    @Published var customAgyPath: String {
        didSet {
            UserDefaults.standard.set(customAgyPath, forKey: AntigravityProvider.customBinaryPathDefaultsKey)
        }
    }
    @Published var launchAtLogin: Bool {
        didSet {
            updateLaunchAtLogin(enabled: launchAtLogin)
        }
    }

    private let providers: [any UsageProvider]
    private let store: SharedUsageStore
    private var timer: Timer?
    private var wakeObserver: NSObjectProtocol?
    private var needsAnotherRefresh = false

    init(
        providers: [any UsageProvider] = [
            CodexProvider(),
            ClaudeCodeProvider(),
            AntigravityProvider()
        ],
        store: SharedUsageStore = .shared
    ) {
        self.providers = providers
        self.store = store
        let savedEnabled = store.loadEnabledServices()
        self.enabledServices = savedEnabled
        let loaded = store.load() ?? .empty()
        self.snapshot = loaded.withEnabledServices(savedEnabled)
        let savedInterval = UserDefaults.standard.integer(forKey: Self.refreshIntervalDefaultsKey)
        self.refreshIntervalMinutes = savedInterval > 0 ? savedInterval : 5
        self.customAgyPath = UserDefaults.standard.string(forKey: AntigravityProvider.customBinaryPathDefaultsKey) ?? ""
        self.launchAtLogin = (SMAppService.mainApp.status == .enabled)

        startMonitoring()
    }

    var menuBarLabel: String {
        let maxFiveHour = snapshot.visibleServices
            .compactMap { $0.fiveHour?.percentInt }
            .max()
        if let maxFiveHour {
            return "\(maxFiveHour)%"
        }
        return "--"
    }

    func isServiceEnabled(_ service: ServiceID) -> Bool {
        enabledServices.contains(service)
    }

    func setServiceEnabled(_ service: ServiceID, enabled: Bool) {
        guard enabledServices.contains(service) != enabled else { return }

        if enabled {
            enabledServices.insert(service)
        } else {
            enabledServices.remove(service)
        }

        store.saveEnabledServices(enabledServices)

        let updated = snapshot.withEnabledServices(enabledServices)
        self.snapshot = updated
        persistAndReload(updated)

        if enabled {
            let existing = snapshot.services.first(where: { $0.id == service })
            let hasFreshOKData: Bool = {
                guard let existing, existing.status.isOK else { return false }
                let staleThreshold = TimeInterval(max(1, refreshIntervalMinutes) * 60)
                return Date().timeIntervalSince(existing.fetchedAt) < staleThreshold
            }()
            if !hasFreshOKData {
                Task {
                    await refreshNow()
                }
            }
        }
    }

    private var orderedEnabledServices: [ServiceID] {
        ServiceID.allCases.filter { enabledServices.contains($0) }
    }

    func startMonitoring() {
        restartTimer()
        wakeObserver = NSWorkspace.shared.notificationCenter.addObserver(
            forName: NSWorkspace.didWakeNotification,
            object: nil,
            queue: .main
        ) { [weak self] _ in
            Task { @MainActor in
                await self?.refreshNow()
            }
        }
        Task {
            await refreshNow()
        }
    }

    func refreshNow() async {
        if isRefreshing {
            needsAnotherRefresh = true
            return
        }
        isRefreshing = true
        defer { isRefreshing = false }

        repeat {
            needsAnotherRefresh = false
            await performRefreshPass()
        } while needsAnotherRefresh
    }

    private func performRefreshPass() async {
        let activeProviders = providers.filter { enabledServices.contains($0.serviceID) }
        var currentByID = Dictionary(uniqueKeysWithValues: snapshot.services.map { ($0.id, $0) })

        if activeProviders.isEmpty {
            let ordered = ServiceID.allCases.map { id in
                currentByID[id] ?? .unavailable(for: id, message: "メニューバーアプリからデータ取得待ち")
            }
            let updated = UsageSnapshot(
                updatedAt: Date(),
                services: ordered,
                enabledServices: orderedEnabledServices
            )
            self.snapshot = updated
            persistAndReload(updated)
            return
        }

        await withTaskGroup(of: ServiceUsage.self) { group in
            for provider in activeProviders {
                group.addTask {
                    await provider.fetchUsage()
                }
            }

            // Persist and reload widgets incrementally as each provider finishes
            // so a slow provider never blocks the others from appearing in the widget.
            for await fresh in group {
                let merged: ServiceUsage
                if !fresh.status.isOK,
                   fresh.fiveHour == nil,
                   fresh.weekly == nil,
                   let prev = currentByID[fresh.id],
                   prev.fiveHour != nil || prev.weekly != nil {
                    merged = ServiceUsage(
                        id: fresh.id,
                        displayName: fresh.displayName,
                        fetchedAt: prev.fetchedAt,
                        fiveHour: prev.fiveHour,
                        weekly: prev.weekly,
                        status: fresh.status
                    )
                } else {
                    merged = fresh
                }

                currentByID[fresh.id] = merged
                let ordered = ServiceID.allCases.map { id in
                    currentByID[id] ?? .unavailable(for: id, message: "取得中…")
                }
                let updated = UsageSnapshot(
                    updatedAt: Date(),
                    services: ordered,
                    enabledServices: orderedEnabledServices
                )
                self.snapshot = updated
                persistAndReload(updated)
            }
        }
    }

    private func persistAndReload(_ updated: UsageSnapshot) {
        do {
            try store.save(updated)
            lastErrorMessage = nil
            WidgetCenter.shared.reloadAllTimelines()
        } catch {
            lastErrorMessage = "共有保存エラー: \(error.localizedDescription)"
        }
    }

    func login(service: ServiceID) {
        switch service {
        case .codex, .claudeCode:
            WebSessionManager.shared.openLoginWindow(for: service) { [weak self] in
                Task { @MainActor in
                    await self?.refreshNow()
                }
            }
        case .antigravity:
            WebSessionManager.shared.openTerminalForAgyLogin(customPath: customAgyPath)
        }
    }

    func logout(service: ServiceID) {
        Task { @MainActor in
            await WebSessionManager.shared.logout(service: service)
            await refreshNow()
        }
    }

    func isWebLoggedIn(_ service: ServiceID) -> Bool {
        WebSessionManager.shared.isWebLoggedIn(service)
    }

    private func restartTimer() {
        timer?.invalidate()
        let interval = TimeInterval(max(1, refreshIntervalMinutes) * 60)
        timer = Timer.scheduledTimer(withTimeInterval: interval, repeats: true) { [weak self] _ in
            Task { @MainActor in
                await self?.refreshNow()
            }
        }
    }

    private func updateLaunchAtLogin(enabled: Bool) {
        do {
            if enabled {
                try SMAppService.mainApp.register()
            } else {
                try SMAppService.mainApp.unregister()
            }
        } catch {
            lastErrorMessage = "ログイン項目設定エラー: \(error.localizedDescription)"
        }
    }
}
