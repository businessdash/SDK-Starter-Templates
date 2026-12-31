import BusinessDashKit

/// What a tap on the watch or the TV can say. **This is the file to make yours.**
///
/// The key is the name of the table an alert comes from, in the singular
/// ("visit" for a `visits` table). Each answer goes to your form with the
/// alert's record, so a workflow in your dashboard can act on it. An alert
/// from any other table gets "Got it", which marks it read.
///
/// `.optional` offers a time and `.required` won't go without one.
enum Answers {
    /// The `quickAnswers` table's form (bd.data-model.config.ts). Set it Live in the dashboard.
    static let form = "quick-answer-form"

    static let sets: [String: QuickAnswers] = [
        // The starter's own todos.
        "todo": QuickAnswers(form: form, answers: [
            QuickAnswer("done", "Done", symbol: "checkmark"),
            QuickAnswer("later", "Later", symbol: "clock", time: .optional),
            QuickAnswer("cannot", "Can't do it", symbol: "xmark")
        ]),
        // Door to door: a new row in a `visits` table is the next address.
        "visit": QuickAnswers(form: form, answers: [
            QuickAnswer("not_home", "Not home", symbol: "house"),
            QuickAnswer("interested", "Interested", symbol: "star"),
            QuickAnswer("come_back", "Come back", symbol: "arrow.uturn.left", time: .optional),
            QuickAnswer("appointment", "Meeting", symbol: "calendar", time: .required),
            QuickAnswer("not_interested", "Not interested", symbol: "xmark")
        ])
    ]

    /// Nil for an alert that needs none, and for one that counts several rows,
    /// which can't share an answer.
    static func to(_ alert: CustomerAlert) -> QuickAnswers? {
        alert.recordId == nil ? nil : sets[alert.object.name]
    }
}
