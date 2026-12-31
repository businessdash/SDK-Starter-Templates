package app.bdstarter.wear

import app.bd.QuickAnswer
import app.bd.QuickAnswer.Time
import app.bd.QuickAnswers

/**
 * What a tap on the watch can say. **This is the file to make yours.**
 *
 * The key is the name of the table an alert comes from, in the singular
 * ("visit" for a `visits` table). Each answer goes to your form with the
 * alert's record, so a workflow in your dashboard can act on it. An alert
 * from any other table gets "Got it", which marks it read.
 *
 * Up to four sit side by side, two by two. `Time.Optional` offers a time and
 * `Time.Required` won't go without one.
 */
val ANSWERS: Map<String, QuickAnswers> = mapOf(
    // The starter's own todos.
    "todo" to QuickAnswers(
        form = ANSWER_FORM,
        answers = listOf(
            QuickAnswer("done", "Done"),
            QuickAnswer("later", "Later", Time.Optional),
            QuickAnswer("cannot", "Can't do it"),
        ),
    ),
    // Door to door: a new row in a `visits` table is the next address.
    "visit" to QuickAnswers(
        form = ANSWER_FORM,
        answers = listOf(
            QuickAnswer("not_home", "Not home"),
            QuickAnswer("interested", "Interested"),
            QuickAnswer("come_back", "Come back", Time.Optional),
            QuickAnswer("appointment", "Meeting", Time.Required),
            QuickAnswer("not_interested", "Not interested"),
        ),
    ),
)

/** The `quickAnswers` table's form (bd.data-model.config.ts). Set it Live in the dashboard. */
const val ANSWER_FORM = "quick-answer-form"
