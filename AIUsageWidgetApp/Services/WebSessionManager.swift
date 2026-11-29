import AppKit
import Foundation
import WebKit

/// Manages in-app WKWebView login windows and authenticated same-origin fetches
/// for Codex (chatgpt.com) and Claude (claude.ai).
@MainActor
final class WebSessionManager: NSObject {
    static let shared = WebSessionManager()

    private var loginWindowControllers: [ServiceID: WebLoginWindowController] = [:]
    private var backgroundWebViews: [ServiceID: WKWebView] = [:]
    private var activeLoaders: [ServiceID: NavigationWaiter] = [:]

    private let loginFlagPrefix = "aiusage.webLoggedIn."

    func isWebLoggedIn(_ service: ServiceID) -> Bool {
        UserDefaults.standard.bool(forKey: loginFlagPrefix + service.rawValue)
    }

    func setWebLoggedIn(_ service: ServiceID, loggedIn: Bool) {
        UserDefaults.standard.set(loggedIn, forKey: loginFlagPrefix + service.rawValue)
    }

    func openLoginWindow(for service: ServiceID, onComplete: @escaping @MainActor () -> Void) {
        guard let targetURL = loginURL(for: service) else { return }

        if let existing = loginWindowControllers[service] {
            existing.showWindow(nil)
            existing.window?.makeKeyAndOrderFront(nil)
            NSApp.activate(ignoringOtherApps: true)
            return
        }

        let controller = WebLoginWindowController(
            service: service,
            initialURL: targetURL,
            onDone: { [weak self] in
                self?.setWebLoggedIn(service, loggedIn: true)
                self?.loginWindowControllers[service] = nil
                onComplete()
            },
            onClose: { [weak self] in
                self?.loginWindowControllers[service] = nil
            }
        )
        loginWindowControllers[service] = controller
        controller.showWindow(nil)
        controller.window?.makeKeyAndOrderFront(nil)
        NSApp.activate(ignoringOtherApps: true)
    }

    func logout(service: ServiceID) async {
        setWebLoggedIn(service, loggedIn: false)
        backgroundWebViews[service] = nil

        let domains: [String]
        switch service {
        case .codex:
            domains = ["chatgpt.com", "openai.com"]
        case .claudeCode:
            domains = ["claude.ai", "anthropic.com"]
        case .antigravity:
            domains = []
        }

        guard !domains.isEmpty else { return }
        let store = WKWebsiteDataStore.default()
        let records = await store.dataRecords(ofTypes: WKWebsiteDataStore.allWebsiteDataTypes())
        let matching = records.filter { record in
            domains.contains { domain in
                record.displayName.localizedCaseInsensitiveContains(domain)
            }
        }
        if !matching.isEmpty {
            await store.removeData(ofTypes: WKWebsiteDataStore.allWebsiteDataTypes(), for: matching)
        }
    }

    /// Fetches Codex usage JSON via the logged-in chatgpt.com web session.
    func fetchCodexUsageJSON() async throws -> Data {
        let webView = try await ensureLoadedWebView(
            for: .codex,
            url: URL(string: "https://chatgpt.com/codex/settings/usage")!
        )

        let script = """
        const controller = new AbortController();
        const timer = setTimeout(() => controller.abort(), 12000);
        try {
            const sessionRes = await fetch('/api/auth/session', { credentials: 'include', signal: controller.signal });
            if (!sessionRes.ok) {
                return JSON.stringify({ __errorStatus: sessionRes.status, __stage: 'session' });
            }
            const session = await sessionRes.json();
            const token = session && session.accessToken;
            if (!token) {
                return JSON.stringify({ __errorStatus: 401, __stage: 'no_token' });
            }
            const headers = {
                'Authorization': 'Bearer ' + token,
                'Accept': 'application/json'
            };
            if (session.account && session.account.id) {
                headers['ChatGPT-Account-Id'] = session.account.id;
            }
            const usageRes = await fetch('/backend-api/wham/usage', {
                credentials: 'include',
                headers,
                signal: controller.signal
            });
            if (!usageRes.ok) {
                return JSON.stringify({ __errorStatus: usageRes.status, __stage: 'usage' });
            }
            return await usageRes.text();
        } finally {
            clearTimeout(timer);
        }
        """

        let raw = try await evaluateAsyncString(webView: webView, script: script)
        guard let data = raw.data(using: .utf8) else {
            throw WebSessionError.invalidResponse
        }
        try checkInlineError(data)
        return data
    }

    /// Fetches Claude usage JSON via the logged-in claude.ai web session.
    func fetchClaudeUsageJSON() async throws -> Data {
        let webView = try await ensureLoadedWebView(
            for: .claudeCode,
            url: URL(string: "https://claude.ai/settings/usage")!
        )

        let script = """
        const controller = new AbortController();
        const timer = setTimeout(() => controller.abort(), 12000);
        try {
            const orgRes = await fetch('/api/organizations', {
                credentials: 'include',
                headers: { 'Accept': 'application/json' },
                signal: controller.signal
            });
            if (!orgRes.ok) {
                return JSON.stringify({ __errorStatus: orgRes.status, __stage: 'organizations' });
            }
            const orgs = await orgRes.json();
            if (!Array.isArray(orgs) || orgs.length === 0) {
                return JSON.stringify({ __errorStatus: 401, __stage: 'no_org' });
            }
            const orgId = orgs[0].uuid || orgs[0].id;
            if (!orgId) {
                return JSON.stringify({ __errorStatus: 401, __stage: 'no_org_id' });
            }
            const usageRes = await fetch('/api/organizations/' + orgId + '/usage', {
                credentials: 'include',
                headers: { 'Accept': 'application/json' },
                signal: controller.signal
            });
            if (!usageRes.ok) {
                return JSON.stringify({ __errorStatus: usageRes.status, __stage: 'usage' });
            }
            return await usageRes.text();
        } finally {
            clearTimeout(timer);
        }
        """

        let raw = try await evaluateAsyncString(webView: webView, script: script)
        guard let data = raw.data(using: .utf8) else {
            throw WebSessionError.invalidResponse
        }
        try checkInlineError(data)
        return data
    }

    func openTerminalForAgyLogin(customPath: String? = nil) {
        let resolved: String
        if let raw = customPath, !raw.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            resolved = AntigravityProvider.normalizePath(raw)
        } else if let found = AntigravityProvider().resolveAgyBinaryPath() {
            resolved = found
        } else {
            resolved = "agy"
        }

        let escaped = resolved.replacingOccurrences(of: "'", with: "'\\''")
        let scriptBody = """
        #!/bin/zsh
        export PATH="/opt/homebrew/bin:/usr/local/bin:$HOME/.local/bin:$PATH"
        clear
        echo "Launching Antigravity CLI: '\(escaped)'"
        '\(escaped)'
        """

        let tempURL = FileManager.default.temporaryDirectory
            .appendingPathComponent("aiusage_launch_agy.command")
        do {
            try scriptBody.write(to: tempURL, atomically: true, encoding: .utf8)
            try FileManager.default.setAttributes([.posixPermissions: 0o755], ofItemAtPath: tempURL.path)
            if let terminalURL = NSWorkspace.shared.urlForApplication(withBundleIdentifier: "com.apple.Terminal") {
                let config = NSWorkspace.OpenConfiguration()
                config.activates = true
                NSWorkspace.shared.open([tempURL], withApplicationAt: terminalURL, configuration: config)
            } else {
                NSWorkspace.shared.open(tempURL)
            }
        } catch {
            NSWorkspace.shared.open(tempURL)
        }
    }

    // MARK: - Helpers

    private func loginURL(for service: ServiceID) -> URL? {
        switch service {
        case .codex:
            return URL(string: "https://chatgpt.com/codex/settings/usage")
        case .claudeCode:
            return URL(string: "https://claude.ai/login")
        case .antigravity:
            return nil
        }
    }

    private func ensureLoadedWebView(for service: ServiceID, url: URL) async throws -> WKWebView {
        if let existing = backgroundWebViews[service],
           let currentHost = existing.url?.host,
           let expectedHost = url.host,
           currentHost.hasSuffix(expectedHost) {
            return existing
        }

        let config = WKWebViewConfiguration()
        config.websiteDataStore = .default()
        let webView = WKWebView(frame: NSRect(x: 0, y: 0, width: 800, height: 600), configuration: config)
        backgroundWebViews[service] = webView

        let loader = NavigationWaiter()
        activeLoaders[service] = loader
        defer { activeLoaders[service] = nil }
        webView.navigationDelegate = loader
        try await loader.load(request: URLRequest(url: url), in: webView)
        return webView
    }

    private func evaluateAsyncString(webView: WKWebView, script: String) async throws -> String {
        let result = try await webView.callAsyncJavaScript(
            script,
            arguments: [:],
            in: nil,
            contentWorld: .page
        )
        if let text = result as? String {
            return text
        }
        throw WebSessionError.invalidResponse
    }

    private func checkInlineError(_ data: Data) throws {
        guard let obj = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
              let status = obj["__errorStatus"] as? Int else {
            return
        }
        if status == 401 || status == 403 {
            throw WebSessionError.authRequired
        }
        if status == 429 {
            throw WebSessionError.rateLimited
        }
        throw WebSessionError.httpError(status)
    }
}

enum WebSessionError: LocalizedError {
    case authRequired
    case rateLimited
    case httpError(Int)
    case invalidResponse
    case navigationTimeout

    var errorDescription: String? {
        switch self {
        case .authRequired:
            return "ログインが必要です（メニューバーの「ログイン」からサインインしてください）"
        case .rateLimited:
            return "レート制限中"
        case .httpError(let code):
            return "HTTP \(code)"
        case .invalidResponse:
            return "レスポンスの取得に失敗しました"
        case .navigationTimeout:
            return "ページの読み込みがタイムアウトしました"
        }
    }
}

@MainActor
private final class NavigationWaiter: NSObject, WKNavigationDelegate {
    private var continuation: CheckedContinuation<Void, Error>?
    private var timeoutTask: Task<Void, Never>?

    func load(request: URLRequest, in webView: WKWebView) async throws {
        try await withCheckedThrowingContinuation { (cont: CheckedContinuation<Void, Error>) in
            self.continuation = cont
            webView.load(request)
            self.timeoutTask = Task { @MainActor [weak self] in
                try? await Task.sleep(nanoseconds: 15_000_000_000)
                if let self, let pending = self.continuation {
                    self.continuation = nil
                    pending.resume(throwing: WebSessionError.navigationTimeout)
                }
            }
        }
    }

    func webView(_ webView: WKWebView, didFinish navigation: WKNavigation!) {
        timeoutTask?.cancel()
        if let pending = continuation {
            continuation = nil
            pending.resume(returning: ())
        }
    }

    func webView(_ webView: WKWebView, didFail navigation: WKNavigation!, withError error: Error) {
        timeoutTask?.cancel()
        if let pending = continuation {
            continuation = nil
            pending.resume(throwing: error)
        }
    }

    func webView(_ webView: WKWebView, didFailProvisionalNavigation navigation: WKNavigation!, withError error: Error) {
        timeoutTask?.cancel()
        if let pending = continuation {
            continuation = nil
            pending.resume(throwing: error)
        }
    }
}

@MainActor
private final class WebLoginWindowController: NSWindowController, NSWindowDelegate {
    private let service: ServiceID
    private let onDone: @MainActor () -> Void
    private let onClose: @MainActor () -> Void
    private let webView: WKWebView

    init(
        service: ServiceID,
        initialURL: URL,
        onDone: @escaping @MainActor () -> Void,
        onClose: @escaping @MainActor () -> Void
    ) {
        self.service = service
        self.onDone = onDone
        self.onClose = onClose

        let config = WKWebViewConfiguration()
        config.websiteDataStore = .default()
        self.webView = WKWebView(frame: .zero, configuration: config)

        let window = NSWindow(
            contentRect: NSRect(x: 0, y: 0, width: 960, height: 700),
            styleMask: [.titled, .closable, .resizable, .miniaturizable],
            backing: .buffered,
            defer: false
        )
        window.title = "\(service.displayName) にログイン"
        window.center()

        super.init(window: window)
        window.delegate = self
        setupContent(in: window)
        webView.load(URLRequest(url: initialURL))
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) {
        fatalError("init(coder:) has not been implemented")
    }

    private func setupContent(in window: NSWindow) {
        let container = NSView()

        let banner = NSView()
        banner.wantsLayer = true
        banner.layer?.backgroundColor = NSColor.windowBackgroundColor.cgColor

        let hintLabel = NSTextField(labelWithString: "\(service.displayName) にログイン後、右の「ログイン完了」を押してください。")
        hintLabel.font = .systemFont(ofSize: 12)
        hintLabel.textColor = .secondaryLabelColor

        let doneButton = NSButton(title: "ログイン完了（データを取得）", target: self, action: #selector(handleDone))
        doneButton.bezelStyle = .rounded
        doneButton.keyEquivalent = "\r"

        banner.translatesAutoresizingMaskIntoConstraints = false
        hintLabel.translatesAutoresizingMaskIntoConstraints = false
        doneButton.translatesAutoresizingMaskIntoConstraints = false
        webView.translatesAutoresizingMaskIntoConstraints = false

        banner.addSubview(hintLabel)
        banner.addSubview(doneButton)
        container.addSubview(banner)
        container.addSubview(webView)

        NSLayoutConstraint.activate([
            banner.topAnchor.constraint(equalTo: container.topAnchor),
            banner.leadingAnchor.constraint(equalTo: container.leadingAnchor),
            banner.trailingAnchor.constraint(equalTo: container.trailingAnchor),
            banner.heightAnchor.constraint(equalToConstant: 44),

            hintLabel.leadingAnchor.constraint(equalTo: banner.leadingAnchor, constant: 14),
            hintLabel.centerYAnchor.constraint(equalTo: banner.centerYAnchor),

            doneButton.trailingAnchor.constraint(equalTo: banner.trailingAnchor, constant: -14),
            doneButton.centerYAnchor.constraint(equalTo: banner.centerYAnchor),

            webView.topAnchor.constraint(equalTo: banner.bottomAnchor),
            webView.leadingAnchor.constraint(equalTo: container.leadingAnchor),
            webView.trailingAnchor.constraint(equalTo: container.trailingAnchor),
            webView.bottomAnchor.constraint(equalTo: container.bottomAnchor)
        ])

        window.contentView = container
    }

    @objc private func handleDone() {
        window?.close()
        onDone()
    }

    func windowWillClose(_ notification: Notification) {
        onClose()
    }
}
