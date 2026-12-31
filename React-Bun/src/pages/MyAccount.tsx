import { BdSignIn } from "@businessdash/sdk/react";
import { useState } from "react";
import { bd } from "../lib/bd";
import type { Loose } from "../lib/bd";
import { type AccountJob, jobGroups, jobLine, jobName, jobsNotice, REVIEW_FAILED, REVIEW_THANKS } from "../lib/account-work";
// [bd:subscriptions]
import { MembersLink } from "../components/plans/MembersLink";
import { shortDate } from "../lib/account-work";
// [/bd:subscriptions]
// [bd:subscriptions]
import type { CustomerPlan } from "../lib/bd";
// [/bd:subscriptions]
import { ErrorBox, PageHead } from "./ui";
import { useApi } from "./use-api";

/** Where sign-in returns to: a path on this site, or the account page. */
function signInReturn(): string {
	const raw = new URLSearchParams(window.location.search).get("next") ?? "";
	return raw.startsWith("/") && !raw.startsWith("//") && !raw.startsWith("/\\") ? raw : "/my-account";
}

export function MyAccount() {
	const { data, error, loading } = useApi(() => bd.portal.work());

	if (loading)
		return (
			<main className="page">
				<PageHead title="My account" />
				<p className="muted">Loading…</p>
			</main>
		);
	if (error)
		return (
			<main className="page">
				<PageHead title="My account" />
				<ErrorBox error={error} />
			</main>
		);

	if (!data?.signedIn) {
		return (
			<main className="page">
				<PageHead title="My account" />
				<div className="signin-card">
					{/*
					 * The business's own sign-in screen (name, logo and brand colours
					 * from BD): password, emailed codes, and "Continue with Google /
					 * Apple / GitHub / Discord" — WorkOS underneath, through the Bun
					 * server's /api/bd-auth, which sets the session cookie.
					 */}
					<BdSignIn
						start={new URLSearchParams(window.location.search).get("start") === "create" ? "createAccount" : "signIn"}
						redirectTo={signInReturn()}
						brand={{ tagline: "Sign in to see your jobs and invoices." }}
					/>
				</div>
			</main>
		);
	}

	const u: Loose = data.user ?? {};
	const work = (data.work ?? null) as { unlinked: boolean; jobs: AccountJob[] } | null;
	const notice = jobsNotice(work);

	return (
		<main className="page">
			<PageHead title="My account" />
			<div className="account-head">
				<p>{u.firstName ? `Welcome back, ${u.firstName}.` : "Your jobs, quotes, and invoices live here."}</p>
				<a className="btn btn--ghost btn--sm" href="/api/bd-auth/sign-out">
					Sign out
				</a>
			</div>
			{/* [bd:subscriptions] */}
			<PlanCard plan={data.plan ?? null} />
			{/* [/bd:subscriptions] */}
			{notice ? (
				<div className="bd-empty account__section">{notice}</div>
			) : (
				jobGroups(work?.jobs ?? []).map((group) => (
				<section className="account__section" key={group.title}>
					<h2 className="account__sectionTitle">{group.title}</h2>
					<ul className="account__list">
						{group.jobs.map((job) => (
							<li className="bd-card account-job" key={job.id}>
								<div className="account-job__head">
									<div>
										<h3>{jobName(job)}</h3>
										<p className="account-job__meta">{jobLine(job)}</p>
									</div>
									<span className={`bd-badge ${group.completed ? "" : "bd-badge--active"}`}>
										{group.completed ? "Completed" : "In progress"}
									</span>
								</div>
								<details className="account-job__review">
									<summary>★ Leave a review</summary>
									<ReviewForm jobId={job.id} />
								</details>
							</li>
						))}
					</ul>
				</section>
			))
			)}
			<p className="muted">
				<a href="/api/bd-auth/delete-account">Delete my account</a>
			</p>
		</main>
	);
}

/** The review form in a job's card. */
function ReviewForm({ jobId }: { jobId: string }) {
	const [state, setState] = useState<"idle" | "sending" | "sent" | "failed">("idle");

	const submit = async (event: React.FormEvent<HTMLFormElement>) => {
		event.preventDefault();
		const form = new FormData(event.currentTarget);
		setState("sending");
		try {
			await bd.portal.submitReview({
				rating: Number(form.get("rating")),
				title: String(form.get("title") ?? "").trim() || undefined,
				body: String(form.get("body") ?? "").trim(),
				jobId,
			});
			setState("sent");
		} catch {
			setState("failed");
		}
	};

	if (state === "sent") return <p className="account-job__sent">{REVIEW_THANKS}</p>;
	return (
		<form className="account-job__form" onSubmit={submit}>
			<label>
				<span className="bd-label">Rating</span>
				<select className="bd-select" name="rating">
					{[5, 4, 3, 2, 1].map((n) => (
						<option key={n} value={n}>
							{"★".repeat(n)} ({n})
						</option>
					))}
				</select>
			</label>
			<label>
				<span className="bd-label">Title (optional)</span>
				<input className="bd-input" maxLength={200} name="title" />
			</label>
			<label>
				<span className="bd-label">Your review</span>
				<textarea className="bd-textarea" maxLength={5000} name="body" required />
			</label>
			<button className="bd-btn" disabled={state === "sending"} type="submit">
				{state === "sending" ? "Submitting…" : "Submit review"}
			</button>
			{state === "failed" ? <p className="account-job__error">{REVIEW_FAILED}</p> : null}
		</form>
	);
}

// [bd:subscriptions]

/** The customer's plan, with Cancel, or Keep my plan while a cancel is pending. */
function PlanCard({ plan }: { plan: CustomerPlan | null }) {
	// What just happened wins over the stored status, which lags until the
	// payment provider confirms.
	const [change, setChange] = useState<{ cancelAtPeriodEnd: boolean; accessUntil: string | null } | null>(null);
	const [busy, setBusy] = useState(false);
	const [failure, setFailure] = useState("");
	const cancelPending = change?.cancelAtPeriodEnd ?? plan?.cancelledButActive ?? false;
	const until = change?.accessUntil ?? plan?.expiresAt ?? null;

	const toggle = async () => {
		setBusy(true);
		setFailure("");
		try {
			setChange(await bd.portal.changePlan(cancelPending ? "resume" : "cancel"));
		} catch {
			setFailure("We couldn't change your plan. Please try again.");
		} finally {
			setBusy(false);
		}
	};

	return (
		<section className="review-form">
			<h2 className="section-title">Your plan</h2>
			{plan?.hasAccess ? (
				<>
					<p>
						<strong>{plan.plan?.name ?? "Subscription"}</strong> · {cancelPending ? "Cancelled" : "Active"}
					</p>
					{plan.type === "lifetime" ? (
						<p className="muted">Yours for good. Nothing renews.</p>
					) : (
						<>
							<p className="muted">
								{cancelPending
									? `It won't renew. You keep everything${until ? ` until ${shortDate(until)}` : ""}.`
									: until
										? `Renews ${shortDate(until)}.`
										: "Renews automatically."}
							</p>
							<button
								className={cancelPending ? "btn btn--primary" : "btn btn--ghost"}
								type="button"
								disabled={busy}
								onClick={toggle}
							>
								{cancelPending ? "Keep my plan" : "Cancel plan"}
							</button>
						</>
					)}
				</>
			) : (
				<p className="muted">You don't have a plan yet.</p>
			)}
			<p className="account-plan__more">
				<MembersLink hasPlan={plan?.hasAccess ?? false} />
			</p>
			{failure ? <p className="rf__msg">{failure}</p> : null}
		</section>
	);
}
// [/bd:subscriptions]
