import SwiftUI
import WidgetKit

struct AIUsageEntry: TimelineEntry {
    let date: Date
    let snapshot: UsageSnapshot
}

struct AIUsageTimelineProvider: TimelineProvider {
    func placeholder(in context: Context) -> AIUsageEntry {
        AIUsageEntry(date: .now, snapshot: .placeholder())
    }

    func getSnapshot(in context: Context, completion: @escaping (AIUsageEntry) -> Void) {
        if context.isPreview {
            completion(AIUsageEntry(date: .now, snapshot: .placeholder()))
            return
        }
        let snapshot = SharedUsageStore.shared.load() ?? .placeholder()
        completion(AIUsageEntry(date: .now, snapshot: snapshot))
    }

    func getTimeline(in context: Context, completion: @escaping (Timeline<AIUsageEntry>) -> Void) {
        let now = Date()
        let snapshot = SharedUsageStore.shared.load() ?? .empty(now: now)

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
        .supportedFamilies([.systemMedium, .systemLarge])
    }
}
