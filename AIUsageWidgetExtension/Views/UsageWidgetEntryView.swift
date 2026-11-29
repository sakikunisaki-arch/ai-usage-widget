import SwiftUI
import WidgetKit

struct UsageWidgetEntryView: View {
    @Environment(\.widgetFamily) private var family
    let entry: AIUsageEntry

    private var isLarge: Bool {
        family == .systemLarge
    }

    var body: some View {
        VStack(alignment: .leading, spacing: isLarge ? 10 : 4) {
            if isLarge {
                HStack(alignment: .firstTextBaseline) {
                    Label("AI Usage", systemImage: "chart.bar.fill")
                        .font(.headline)
                        .foregroundStyle(.primary)

                    Spacer()

                    Text(UsageDateFormatting.elapsedString(since: entry.snapshot.updatedAt, now: entry.date))
                        .font(.system(size: 11))
                        .foregroundStyle(.secondary)
                }
            }

            VStack(spacing: isLarge ? 10 : 5) {
                ForEach(entry.snapshot.services) { service in
                    ServiceRowView(
                        service: service,
                        referenceDate: entry.date,
                        isLarge: isLarge
                    )
                }
            }

            if isLarge {
                Spacer(minLength: 0)
            }
        }
        .padding(isLarge ? 4 : 0)
    }
}
