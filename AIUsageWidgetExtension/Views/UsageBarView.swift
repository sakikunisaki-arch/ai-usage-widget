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
