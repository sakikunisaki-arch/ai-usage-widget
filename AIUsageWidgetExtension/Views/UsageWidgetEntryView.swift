import SwiftUI
import WidgetKit

struct UsageWidgetEntryView: View {
    @Environment(\.widgetFamily) private var family
    let entry: AIUsageEntry

    private var visibleServices: [ServiceUsage] {
        entry.snapshot.visibleServices
    }

    var body: some View {
        if visibleServices.isEmpty {
            emptyStateView
        } else {
            switch family {
            case .systemSmall:
                smallBody
            case .systemMedium:
                mediumBody
            case .systemLarge:
                largeBody
            default:
                mediumBody
            }
        }
    }

    // MARK: - Empty State (0 services enabled)

    private var emptyStateView: some View {
        VStack(spacing: 6) {
            Image(systemName: "slider.horizontal.3")
                .font(family == .systemSmall ? .title3 : .title2)
                .foregroundStyle(.secondary)

            Text("表示するサービスがありません")
                .font(family == .systemSmall ? .caption.weight(.semibold) : .subheadline.weight(.semibold))
                .multilineTextAlignment(.center)

            Text("メニューバーから ON にしてください")
                .font(family == .systemSmall ? .system(size: 10) : .caption)
                .foregroundStyle(.secondary)
                .multilineTextAlignment(.center)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .padding(4)
    }

    // MARK: - Small Widget

    @ViewBuilder
    private var smallBody: some View {
        if visibleServices.count == 1, let service = visibleServices.first {
            smallSingleServiceBody(service: service)
        } else {
            let showWeeklyBar = visibleServices.count == 2
            VStack(alignment: .leading, spacing: showWeeklyBar ? 8 : 6) {
                ForEach(visibleServices) { service in
                    SmallServiceRowView(
                        service: service,
                        referenceDate: entry.date,
                        showWeeklyBar: showWeeklyBar
                    )
                }

                Spacer(minLength: 0)

                if showWeeklyBar {
                    smallFooter
                }
            }
        }
    }

    private func smallSingleServiceBody(service: ServiceUsage) -> some View {
        VStack(alignment: .leading, spacing: 6) {
            HStack(spacing: 6) {
                Circle()
                    .fill(service.id.brandColor)
                    .frame(width: 8, height: 8)

                Text(service.displayName)
                    .font(.subheadline.weight(.bold))
                    .lineLimit(1)
                    .minimumScaleFactor(0.85)

                Spacer(minLength: 4)

                if let badge = service.status.badgeText {
                    Text(badge)
                        .font(.system(size: 9, weight: .medium))
                        .padding(.horizontal, 5)
                        .padding(.vertical, 1)
                        .background(Color.orange.opacity(0.2))
                        .foregroundStyle(.orange)
                        .clipShape(Capsule())
                        .lineLimit(1)
                }
            }

            Spacer(minLength: 2)

            if service.fiveHour == nil && service.weekly == nil {
                Text(service.status.detailMessage ?? "データ未取得")
                    .font(.caption)
                    .foregroundStyle(.secondary)
                    .lineLimit(3)
            } else {
                VStack(alignment: .leading, spacing: 8) {
                    if let fiveHour = service.fiveHour {
                        smallSingleWindowBlock(
                            window: fiveHour,
                            accentColor: service.id.brandColor,
                            percentSize: 16,
                            barHeight: 8
                        )
                    }
                    if let weekly = service.weekly {
                        smallSingleWindowBlock(
                            window: weekly,
                            accentColor: service.id.brandColor,
                            percentSize: 14,
                            barHeight: 7
                        )
                    }
                }
                .opacity(service.status.isOK ? 1.0 : 0.65)
            }

            Spacer(minLength: 2)

            smallFooter
        }
    }

    private func smallSingleWindowBlock(
        window: UsageWindow,
        accentColor: Color,
        percentSize: CGFloat,
        barHeight: CGFloat
    ) -> some View {
        VStack(alignment: .leading, spacing: 3) {
            HStack(alignment: .firstTextBaseline, spacing: 4) {
                Text(window.label)
                    .font(.system(size: 10, weight: .medium, design: .monospaced))
                    .foregroundStyle(.secondary)

                Text("\(window.percentInt)%")
                    .font(.system(size: percentSize, weight: .bold, design: .rounded))
                    .monospacedDigit()

                Spacer(minLength: 2)

                Text(UsageDateFormatting.remainingString(until: window.resetsAt, now: entry.date))
                    .font(.system(size: 10, design: .monospaced))
                    .foregroundStyle(.secondary)
                    .lineLimit(1)
                    .minimumScaleFactor(0.85)
            }

            UsageBarView(
                utilization: window.clampedUtilization,
                accentColor: accentColor,
                height: barHeight
            )
        }
    }

    private var smallFooter: some View {
        HStack(spacing: 3) {
            Image(systemName: "clock")
                .font(.system(size: 8.5))
            Text("更新: \(UsageDateFormatting.elapsedString(since: entry.snapshot.updatedAt, now: entry.date))")
                .font(.system(size: 9))
            Spacer()
        }
        .foregroundStyle(.secondary)
    }

    // MARK: - Medium Widget

    @ViewBuilder
    private var mediumBody: some View {
        if visibleServices.count <= 2 {
            let rowStyle: ServiceRowStyle = visibleServices.count == 1 ? .largeCard : .mediumCard
            VStack(alignment: .leading, spacing: visibleServices.count == 1 ? 8 : 5) {
                headerView(compact: visibleServices.count == 2)

                VStack(spacing: visibleServices.count == 1 ? 8 : 5) {
                    ForEach(visibleServices) { service in
                        ServiceRowView(
                            service: service,
                            referenceDate: entry.date,
                            style: rowStyle
                        )
                    }
                }

                Spacer(minLength: 0)
            }
        } else {
            VStack(alignment: .leading, spacing: 4) {
                VStack(spacing: 5) {
                    ForEach(visibleServices) { service in
                        ServiceRowView(
                            service: service,
                            referenceDate: entry.date,
                            style: .compact
                        )
                    }
                }
            }
        }
    }

    // MARK: - Large Widget

    private var largeBody: some View {
        VStack(alignment: .leading, spacing: 10) {
            headerView(compact: false)

            VStack(spacing: 10) {
                ForEach(visibleServices) { service in
                    ServiceRowView(
                        service: service,
                        referenceDate: entry.date,
                        style: .largeCard
                    )
                }
            }

            Spacer(minLength: 0)
        }
        .padding(4)
    }

    private func headerView(compact: Bool) -> some View {
        HStack(alignment: .firstTextBaseline) {
            Label("AI Usage", systemImage: "chart.bar.fill")
                .font(compact ? .caption.weight(.semibold) : .headline)
                .foregroundStyle(.primary)

            Spacer()

            Text(UsageDateFormatting.elapsedString(since: entry.snapshot.updatedAt, now: entry.date))
                .font(.system(size: compact ? 10 : 11))
                .foregroundStyle(.secondary)
        }
    }
}
