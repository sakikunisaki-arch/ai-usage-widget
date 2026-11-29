import SwiftUI

struct ServiceRowView: View {
    let service: ServiceUsage
    let referenceDate: Date
    let isLarge: Bool

    var body: some View {
        VStack(alignment: .leading, spacing: isLarge ? 6 : 2) {
            HStack(spacing: 6) {
                Circle()
                    .fill(service.id.brandColor)
                    .frame(width: isLarge ? 8 : 6, height: isLarge ? 8 : 6)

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
                VStack(spacing: isLarge ? 5 : 2.5) {
                    if let fiveHour = service.fiveHour {
                        windowBarRow(window: fiveHour, barHeight: isLarge ? 8 : 5)
                    }
                    if let weekly = service.weekly {
                        windowBarRow(window: weekly, barHeight: isLarge ? 6 : 4)
                    }
                }
                .opacity(service.status.isOK ? 1.0 : 0.65)
            }
        }
        .padding(isLarge ? 10 : 0)
        .background {
            if isLarge {
                RoundedRectangle(cornerRadius: 10, style: .continuous)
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
