import SwiftUI
import WidgetKit

struct AIUsageEntry: TimelineEntry {
    let date: Date
    let snapshot: UsageSnapshot
}

struct AIUsageTimelineProvider: TimelineProvider {
    func placeholder(in context: Context) -> AIUsageEntry {
        AIUsageEntry(date: .now, snapshot: previewSnapshot(for: context.family))
    }

    func getSnapshot(in context: Context, completion: @escaping (AIUsageEntry) -> Void) {
        if context.isPreview {
            completion(AIUsageEntry(date: .now, snapshot: previewSnapshot(for: context.family)))
            return
        }
        let enabled = SharedUsageStore.shared.loadEnabledServices()
        let snapshot: UsageSnapshot
        if let loaded = SharedUsageStore.shared.load() {
            snapshot = loaded.withEnabledServices(enabled)
        } else {
            snapshot = previewSnapshot(for: context.family)
        }
        completion(AIUsageEntry(date: .now, snapshot: snapshot))
    }

    func getTimeline(in context: Context, completion: @escaping (Timeline<AIUsageEntry>) -> Void) {
        let now = Date()
        let enabled = SharedUsageStore.shared.loadEnabledServices()
        let baseSnapshot = SharedUsageStore.shared.load() ?? .empty(now: now)
        let snapshot = baseSnapshot.withEnabledServices(enabled)

        // Provide stepped entries every 15 minutes so remaining-time labels stay fresh between reloads.
        let entries: [AIUsageEntry] = [0, 15, 30, 45].map { offsetMinutes in
            AIUsageEntry(
                date: now.addingTimeInterval(TimeInterval(offsetMinutes * 60)),
                snapshot: snapshot
            )
        }
        let nextReload = now.addingTimeInterval(15 * 60)
        completion(Timeline(entries: entries, policy: .after(nextReload)))
    }

    private func previewSnapshot(for family: WidgetFamily, now: Date = .now) -> UsageSnapshot {
        let configured = SharedUsageStore.shared.loadConfiguredEnabledServices()
        let enabledList: [ServiceID]
        if let configured, !configured.isEmpty {
            let ordered = ServiceID.allCases.filter { configured.contains($0) }
            if family == .systemSmall, let first = ordered.first {
                enabledList = [first]
            } else {
                enabledList = ordered
            }
        } else {
            enabledList = (family == .systemSmall) ? [.antigravity] : ServiceID.allCases
        }
        return UsageSnapshot.placeholder(now: now, enabledServices: enabledList)
    }
}

struct AIUsageWidget: Widget {
    let kind: String = SharedAppConfig.widgetKind

    var body: some WidgetConfiguration {
        StaticConfiguration(kind: kind, provider: AIUsageTimelineProvider()) { entry in
            UsageWidgetEntryView(entry: entry)
                .containerBackground(.fill.tertiary, for: .widget)
        }
        .configurationDisplayName("AI Usage")
        .description("Codex・Claude Code・Antigravity の5時間／週間使用率とリセット残り時間を一覧表示します。")
        .supportedFamilies([.systemSmall, .systemMedium, .systemLarge])
    }
}
