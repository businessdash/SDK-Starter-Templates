import SwiftUI

/// An example of a screen for customers with a plan. Put yours here.
struct MembersView: View {
    var body: some View {
        Paywall {
            ContentUnavailableView {
                Label("Welcome, member", systemImage: "star.circle.fill")
            } description: {
                Text("Thanks for being on a plan. This screen is only for customers like you.")
            }
        }
        .navigationTitle("Members")
    }
}
