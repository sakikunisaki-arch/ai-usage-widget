import AppKit
import SwiftUI

struct MenuBarPopoverView: View {
    @ObservedObject var coordinator: UsageCoordinator

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack {
                Text("AI Usage Monitor")
                    .font(.headline)
                Spacer()
                Text("更新: \(UsageDateFormatting.elapsedString(since: coordinator.snapshot.updatedAt))")
                    .font(.caption)
                    .foregroundStyle(.secondary)
                Button {
                    Task { await coordinator.refreshNow() }
                } label: {
                    Image(systemName: "arrow.clockwise")
                        .rotationEffect(.degrees(coordinator.isRefreshing ? 360 : 0))
                        .animation(
                            coordinator.isRefreshing
                                ? .linear(duration: 1).repeatForever(autoreverses: false)
                                : .default,
                            value: coordinator.isRefreshing
                        )
                }
                .buttonStyle(.borderless)
                .disabled(coordinator.isRefreshing)
                .help("今すぐ更新")
            }

            Divider()

            ForEach(coordinator.snapshot.services) { service in
                VStack(alignment: .leading, spacing: 4) {
                    HStack(spacing: 6) {
                        Text(service.displayName)
                            .font(.subheadline.weight(.semibold))
                        Spacer()
                        if let badge = service.status.badgeText {
                            Text(badge)
                                .font(.caption2.weight(.medium))
                                .padding(.horizontal, 6)
                                .padding(.vertical, 2)
                                .background(Color.orange.opacity(0.2))
                                .foregroundStyle(.orange)
                                .clipShape(Capsule())
                        }
                        if service.id == .antigravity {
                            Button("CLI起動") {
                                coordinator.login(service: .antigravity)
                            }
                            .buttonStyle(.bordered)
                            .controlSize(.mini)
                            .help("Terminal で agy を開いてログイン")
                        } else {
                            let loggedIn = coordinator.isWebLoggedIn(service.id)
                            Button(loggedIn ? "再ログイン" : "ログイン") {
                                coordinator.login(service: service.id)
                            }
                            .buttonStyle(.borderedProminent)
                            .controlSize(.mini)

                            if loggedIn {
                                Button {
                                    coordinator.logout(service: service.id)
                                } label: {
                                    Image(systemName: "rectangle.portrait.and.arrow.right")
                                }
                                .buttonStyle(.borderless)
                                .controlSize(.mini)
                                .help("ログアウト")
                            }
                        }
                    }

                    if let fiveHour = service.fiveHour {
                        windowRow(window: fiveHour)
                    }
                    if let weekly = service.weekly {
                        windowRow(window: weekly)
                    }
                    if let detail = service.status.detailMessage {
                        Text(detail)
                            .font(.caption2)
                            .foregroundStyle(.secondary)
                            .lineLimit(2)
                    }
                }
                .padding(.vertical, 2)
            }

            if let error = coordinator.lastErrorMessage {
                Text(error)
                    .font(.caption2)
                    .foregroundStyle(.red)
            }

            Divider()

            VStack(alignment: .leading, spacing: 8) {
                HStack {
                    Text("更新間隔")
                        .font(.caption)
                    Spacer()
                    Picker("", selection: $coordinator.refreshIntervalMinutes) {
                        Text("5分").tag(5)
                        Text("10分").tag(10)
                        Text("15分").tag(15)
                    }
                    .labelsHidden()
                    .pickerStyle(.segmented)
                    .frame(width: 150)
                }

                VStack(alignment: .leading, spacing: 4) {
                    Text("agy CLI パス（任意）")
                        .font(.caption)
                        .foregroundStyle(.secondary)
                    HStack(spacing: 6) {
                        TextField("/opt/homebrew/bin/agy", text: $coordinator.customAgyPath)
                            .textFieldStyle(.roundedBorder)
                            .font(.caption)
                            .onSubmit {
                                Task { await coordinator.refreshNow() }
                            }
                        Button("選択…") {
                            let panel = NSOpenPanel()
                            panel.canChooseFiles = true
                            panel.canChooseDirectories = false
                            panel.allowsMultipleSelection = false
                            panel.showsHiddenFiles = true
                            panel.message = "agy 実行ファイルを選択してください"
                            NSApp.activate(ignoringOtherApps: true)
                            if panel.runModal() == .OK, let url = panel.url {
                                coordinator.customAgyPath = url.path
                                Task { await coordinator.refreshNow() }
                            }
                        }
                        .controlSize(.small)
                    }
                }

                Toggle("ログイン時に自動起動", isOn: $coordinator.launchAtLogin)
                    .font(.caption)
            }

            Divider()

            HStack {
                Text("デスクトップ右クリック →「ウィジェットを編集」から追加")
                    .font(.caption2)
                    .foregroundStyle(.secondary)
                Spacer()
                Button("終了") {
                    NSApplication.shared.terminate(nil)
                }
                .buttonStyle(.borderless)
                .font(.caption)
            }
        }
        .padding(14)
        .frame(width: 320)
    }

    @ViewBuilder
    private func windowRow(window: UsageWindow) -> some View {
        HStack(spacing: 6) {
            Text(window.label)
                .font(.caption2.monospaced())
                .foregroundStyle(.secondary)
                .frame(width: 22, alignment: .leading)

            ProgressView(value: window.clampedUtilization)
                .tint(colorForUtilization(window.clampedUtilization))

            Text("\(window.percentInt)%")
                .font(.caption2.monospacedDigit())
                .frame(width: 34, alignment: .trailing)

            Text(UsageDateFormatting.remainingString(until: window.resetsAt))
                .font(.caption2.monospacedDigit())
                .foregroundStyle(.secondary)
                .frame(width: 48, alignment: .trailing)
        }
    }

    private func colorForUtilization(_ value: Double) -> Color {
        if value >= 0.85 { return .red }
        if value >= 0.60 { return .orange }
        return .accentColor
    }
}
