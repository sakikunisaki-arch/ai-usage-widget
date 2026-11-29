import SwiftUI

struct UsageBarView: View {
    let utilization: Double
    let accentColor: Color
    let height: CGFloat

    private var fillColor: Color {
        if utilization >= 0.85 {
            return .red
        }
        if utilization >= 0.60 {
            return .orange
        }
        return accentColor
    }

    var body: some View {
        GeometryReader { geo in
            ZStack(alignment: .leading) {
                Capsule()
                    .fill(Color.primary.opacity(0.12))

                Capsule()
                    .fill(fillColor.gradient)
                    .frame(width: max(height, geo.size.width * min(max(utilization, 0.0), 1.0)))
            }
        }
        .frame(height: height)
    }
}

extension ServiceID {
    var brandColor: Color {
        switch self {
        case .codex:
            return Color(red: 0.06, green: 0.72, blue: 0.65)
        case .claudeCode:
            return Color(red: 0.85, green: 0.47, blue: 0.34)
        case .antigravity:
            return Color(red: 0.26, green: 0.52, blue: 0.96)
        }
    }
}
