import SwiftUI
import WidgetKit

/// The order on the Lock Screen and, on an iPhone that has one, in the
/// Dynamic Island.
struct OrderLiveActivity: Widget {
    var body: some WidgetConfiguration {
        ActivityConfiguration(for: OrderAttributes.self) { context in
            LockScreenOrder(stage: context.state.stage, placedAt: context.attributes.placedAt)
                .padding()
        } dynamicIsland: { context in
            let stage = context.state.stage
            return DynamicIsland {
                DynamicIslandExpandedRegion(.leading) {
                    Image(systemName: stage.symbol).font(.title2).foregroundStyle(.tint)
                }
                DynamicIslandExpandedRegion(.trailing) {
                    Text(context.attributes.placedAt, style: .time).foregroundStyle(.secondary)
                }
                DynamicIslandExpandedRegion(.center) {
                    Text(stage.title).font(.headline)
                }
                DynamicIslandExpandedRegion(.bottom) {
                    ProgressView(value: stage.progress)
                }
            } compactLeading: {
                Image(systemName: stage.symbol).foregroundStyle(.tint)
            } compactTrailing: {
                ProgressView(value: stage.progress).progressViewStyle(.circular)
            } minimal: {
                Image(systemName: stage.symbol).foregroundStyle(.tint)
            }
        }
    }
}

private struct LockScreenOrder: View {
    let stage: OrderStage
    let placedAt: Date

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack {
                Label(stage.title, systemImage: stage.symbol).font(.headline)
                Spacer()
                Text(placedAt, style: .time).font(.subheadline).foregroundStyle(.secondary)
            }
            ProgressView(value: stage.progress)
        }
    }
}

#Preview("Lock Screen", as: .content, using: OrderAttributes(placedAt: .now)) {
    OrderLiveActivity()
} contentStates: {
    OrderAttributes.ContentState(stage: .placed)
    OrderAttributes.ContentState(stage: .onTheWay)
}
