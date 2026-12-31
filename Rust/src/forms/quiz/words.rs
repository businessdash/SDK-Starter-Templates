//! Every word a quiz screen shows. Change one here to reword it; the parity
//! test then says which, since these are the words BD's own quiz page uses.

use serde::Serialize;

macro_rules! words {
    ($($name:ident = $text:expr;)*) => {
        #[derive(Clone, Debug, Serialize)]
        #[serde(rename_all = "camelCase")]
        pub struct Words { $(pub $name: &'static str,)* }

        impl Default for Words {
            fn default() -> Self {
                Words { $($name: $text,)* }
            }
        }
    };
}

words! {
    empty = "This quiz has no questions yet.";
    ready_title = "Ready to begin?";
    ready_limit_one = "You have 1 minute. The quiz submits automatically when time expires, and unanswered questions are marked incorrect.";
    ready_limit_many = "You have {minutes} minutes. The quiz submits automatically when time expires, and unanswered questions are marked incorrect.";
    ready_elapsed = "The elapsed timer begins when you press Start. It does not impose a deadline.";
    start = "Start quiz";
    starting = "Starting…";
    time_remaining = "Time remaining";
    elapsed_time = "Elapsed time";
    paused = "Paused";
    question_of = "Question {number} of {total}";
    answered_of = "{answered} of {total} answered";
    locks_when_checked = "Answers lock when checked";
    end_notice = "Answers and rationale appear after the complete quiz is submitted.";
    end_notice_hidden = "Your answers are reviewed after you submit.";
    check_answer = "Check answer";
    lock_answer = "Lock answer & check";
    checking = "Checking…";
    next = "Next";
    next_question = "Next question";
    back = "Back";
    see_results = "See results";
    finish = "Finish quiz";
    submit = "Submit quiz";
    submitting = "Submitting…";
    dont_know = "I don't know";
    required = "{label} is required.";
    correct = "Correct";
    partially_correct = "Partially correct";
    incorrect = "Incorrect";
    pending_ai = "AI review pending";
    unscored = "Not scored";
    accurate = "{percent}% accurate";
    your_answer = "Your answer";
    accepted_answer = "Accepted answer";
    why = "Why";
    why_accepted = "Why the accepted answer is correct";
    why_others = "Why the other choices are wrong";
    no_answer = "No answer";
    yes = "Yes";
    no = "No";
    results_eyebrow = "Quiz results";
    provisional = "Provisional score · AI review is still pending";
    passed = "Passing score achieved";
    not_passed = "Passing score not achieved";
    tally = "{correct} / {total} correct";
    time_limit_reached = "Time limit reached";
    completed = "Completed";
    in_duration = "{label} in {duration}";
    message_excellent = "Excellent. You know this material well.";
    message_solid = "Solid. Review the ones you missed.";
    message_getting_there = "Getting there. Review the ones you missed and try again.";
    message_keep_going = "Keep going. Study the material and try again.";
    retake = "Retake";
    submitted_eyebrow = "Quiz submitted";
    submitted_title = "Thanks — your responses are in.";
    submitted_body = "The team will review your answers and follow up with next steps.";
    locked_eyebrow = "Quiz complete";
    locked_title = "Your results are ready.";
    locked_body = "Sign in — or create a free account with the email this invitation was sent to — to see how you did.";
    locked_action = "Sign in to see your results";
    start_failed = "Couldn't start quiz.";
    lock_failed = "Couldn't lock answer.";
    submit_failed = "Couldn't submit quiz.";
    draft_failed = "Couldn't save quiz progress.";
    timed_submit_failed = "Couldn't submit the timed quiz.";
    unscorable = "The answer could not be scored.";
    loading = "Loading your quiz…";
    load_failed = "We couldn't load your quiz just now. Your progress is saved.";
    try_again = "Try again";
    invalid = "This quiz invitation isn't valid or has been withdrawn.";
    expired = "This quiz invitation has expired.";
    closed = "This quiz is not currently accepting responses.";
    sign_in_title = "Sign in to begin";
    switch_account_title = "Different account required";
    account_body = "This invitation must be completed by the account matching {email}.";
    sign_in_action = "Sign in to continue";
    switch_account_action = "Sign out and switch account";
    eyebrow = "Competency quiz";
    practice_eyebrow = "Practice quiz";
    for_recipient = "For {name}";
    about_minutes = "About {minutes} minutes";
    minute_limit = "{minutes} minute limit";
    authenticated_response = "Authenticated response";
    one_response = "One response per invitation";
    practice_note = "Practice — nothing is recorded";
}

/// `{name}` to its value; an unknown name stays as written.
pub fn fill(template: &str, values: &[(&str, &str)]) -> String {
    let mut out = String::with_capacity(template.len());
    let mut rest = template;
    while let Some((before, after)) = rest.split_once('{') {
        out.push_str(before);
        let found = after.split_once('}').and_then(|(name, tail)| {
            let (_, value) = values.iter().find(|(known, _)| *known == name)?;
            Some((*value, tail))
        });
        match found {
            Some((value, tail)) => {
                out.push_str(value);
                rest = tail;
            }
            None => {
                out.push('{');
                rest = after;
            }
        }
    }
    out.push_str(rest);
    out
}
