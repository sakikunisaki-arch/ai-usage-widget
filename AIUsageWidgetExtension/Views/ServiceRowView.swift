import SwiftUI

enum ServiceRowStyle {
    /// Header-less 3-row layout in `systemMedium`.
    case compact
    /// Card-style row tuned to fit 2 services cleanly under the header in `systemMedium`.
    case mediumCard
    /// Spacious card-style row for `systemLarge` and 1-service `systemMedium`.
    case largeCard
}

struct ServiceRowView: View {
    let service: ServiceUsage
    let referenceDate: Date
    let style: ServiceRowStyle

    private var isCard: Bool {
        style != .compact
    }

    private var isLarge: Bool {
        style == .largeCard
    }

    private var dotSize: CGFloat {
        switch style {
        case .compact: return 6
        case .mediumCard: return 7
        case .largeCard: return 8
        }
    }

    private var outerSpacing: CGFloat {
        switch style {
        case .compact: return 2
        case .mediumCard: return 3
        case .largeCard: return 6
        }
    }

    private var barSpacing: CGFloat {
        switch style {
        case .compact: return 2.5
        case .mediumCard: return 2.5
        case .largeCard: return 5
        }
    }

    private var fiveHourBarHeight: CGFloat {
        switch style {
        case .compact: return 5
        case .mediumCard: return 6
        case .largeCard: return 8
        }
    }

    private var weeklyBarHeight: CGFloat {
        switch style {
        case .compact: return 4
        case .mediumCard: return 5
        case .largeCard: return 6
        }
    }

    var body: some View {
        VStack(alignment: .leading, spacing: outerSpacing) {
            HStack(spacing: 6) {
                Circle()
                    .fill(service.id.brandColor)
                    .frame(width: dotSize, height: dotSize)

                Text(service.displayName)
                    .font(isLarge ? .subheadline.weight(.semibold) : .caption.weight(.semibold))
                    .lineLimit(1)

                Spacer()

                if let badge = service.status.badgeText {
                    Text(badge)
                        .font(.system(size: isLarge ? 10 : 9, weight: .medium))
                        .padding(.horizontal, 5)
                        .padding(.vertical, 1)
                        .background(Color.orange.opacity(0.2))
                        .foregroundStyle(.orange)
                        .clipShape(Capsule())
                }
            }

            if service.fiveHour == nil && service.weekly == nil {
                Text(service.status.detailMessage ?? "データ未取得")
                    .font(.system(size: isLarge ? 11 : 10))
                    .foregroundStyle(.secondary)
                    .lineLimit(1)
            } else {
                VStack(spacing: barSpacing) {
                    if let fiveHour = service.fiveHour {
                        windowBarRow(window: fiveHour, barHeight: fiveHourBarHeight)
                    }
                    if let weekly = service.weekly {
                        windowBarRow(window: weekly, barHeight: weeklyBarHeight)
                    }
                }
                .opacity(service.status.isOK ? 1.0 : 0.65)
            }
        }
        .padding(.horizontal, style == .largeCard ? 10 : (style == .mediumCard ? 8 : 0))
        .padding(.vertical, style == .largeCard ? 10 : (style == .mediumCard ? 4.5 : 0))
        .background {
            if isCard {
                RoundedRectangle(cornerRadius: isLarge ? 10 : 8, style: .continuous)
                    .fill(Color.primary.opacity(0.05))
            }
        }
    }

    @ViewBuilder
    private func windowBarRow(window: UsageWindow, barHeight: CGFloat) -> some View {
        HStack(spacing: 6) {
            Text(window.label)
                .font(.system(size: isLarge ? 11 : 9, weight: .medium, design: .monospaced))
                .foregroundStyle(.secondary)
                .frame(width: isLarge ? 22 : 18, alignment: .leading)

            UsageBarView(
                utilization: window.clampedUtilization,
                accentColor: service.id.brandColor,
                height: barHeight
            )

            Text("\(window.percentInt)%")
                .font(.system(size: isLarge ? 11 : 10, weight: .semibold, design: .rounded))
                .monospacedDigit()
                .frame(width: isLarge ? 36 : 30, alignment: .trailing)

            Text(UsageDateFormatting.remainingString(until: window.resetsAt, now: referenceDate))
                .font(.system(size: isLarge ? 10 : 9, design: .monospaced))
                .foregroundStyle(.secondary)
                .frame(width: isLarge ? 48 : 42, alignment: .trailing)
                .lineLimit(1)
        }
    }
}

/// Compact row designed specifically for `systemSmall` when 2 or 3 services are enabled.
struct SmallServiceRowView: View {
    let service: ServiceUsage
    let referenceDate: Date
    let showWeeklyBar: Bool

    var body: some View {
        VStack(alignment: .leading, spacing: showWeeklyBar ? 3 : 2) {
            HStack(spacing: 5) {
                Circle()
                    .fill(service.id.brandColor)
                    .frame(width: 6, height: 6)

                Text(service.displayName)
                    .font(.system(size: 11, weight: .semibold))
                    .lineLimit(1)
                    .minimumScaleFactor(0.85)

                Spacer(minLength: 4)

                if let badge = service.status.badgeText {
                    Text(badge)
                        .font(.system(size: 8.5, weight: .medium))
                        .padding(.horizontal, 4)
                        .padding(.vertical, 1)
                        .background(Color.orange.opacity(0.2))
                        .foregroundStyle(.orange)
                        .clipShape(Capsule())
                        .lineLimit(1)
                } else if !showWeeklyBar, let fiveHour = service.fiveHour {
                    Text("\(fiveHour.percentInt)%")
                        .font(.system(size: 11, weight: .bold, design: .rounded))
                        .monospacedDigit()
                }
            }

            if service.fiveHour == nil && service.weekly == nil {
                Text(service.status.detailMessage ?? "データ未取得")
                    .font(.system(size: 9))
                    .foregroundStyle(.secondary)
                    .lineLimit(1)
            } else if showWeeklyBar {
                VStack(spacing: 2.5) {
                    if let fiveHour = service.fiveHour {
                        compactBarRow(window: fiveHour, height: 5)
                    }
                    if let weekly = service.weekly {
                        compactBarRow(window: weekly, height: 4)
                    }
                }
                .opacity(service.status.isOK ? 1.0 : 0.65)
            } else {
                VStack(alignment: .leading, spacing: 2) {
                    if let fiveHour = service.fiveHour {
                        UsageBarView(
                            utilization: fiveHour.clampedUtilization,
                            accentColor: service.id.brandColor,
                            height: 5
                        )
                    } else if let weekly = service.weekly {
                        UsageBarView(
                            utilization: weekly.clampedUtilization,
                            accentColor: service.id.brandColor,
                            height: 5
                        )
                    }

                    HStack(spacing: 4) {
                        if let fiveHour = service.fiveHour {
                            Text("5h \(UsageDateFormatting.remainingString(until: fiveHour.resetsAt, now: referenceDate))")
                                .font(.system(size: 8.5, design: .monospaced))
                                .foregroundStyle(.secondary)
                                .lineLimit(1)
                        }
                        Spacer(minLength: 2)
                        if let weekly = service.weekly {
                            Text("7d \(weekly.percentInt)%")
                                .font(.system(size: 8.5, weight: .medium, design: .monospaced))
                                .foregroundStyle(.secondary)
                                .lineLimit(1)
                        }
                    }
                }
                .opacity(service.status.isOK ? 1.0 : 0.65)
            }
        }
    }

    @ViewBuilder
    private func compactBarRow(window: UsageWindow, height: CGFloat) -> some View {
        HStack(spacing: 4) {
            Text(window.label)
                .font(.system(size: 8.5, weight: .medium, design: .monospaced))
                .foregroundStyle(.secondary)
                .frame(width: 15, alignment: .leading)

            UsageBarView(
                utilization: window.clampedUtilization,
                accentColor: service.id.brandColor,
                height: height
            )

            Text("\(window.percentInt)%")
                .font(.system(size: 9.5, weight: .semibold, design: .rounded))
                .monospacedDigit()
                .frame(width: 28, alignment: .trailing)
        }
    }
}
