import { BdSignIn } from "@businessdash/sdk/react";
import { useFetcher, useLoaderData } from "react-router";
import { Form, useActionData } from "react-router"; // [bd-line:subscriptions]
import type {
	ActionFunctionArgs,
	LoaderFunctionArgs,
	MetaFunction,
} from "react-router";

import { SiteHeader } from "~/components/SiteHeader";
import { jobGroups, jobLine, jobName, jobsNotice, REVIEW_FAILED, REVIEW_THANKS } from "~/lib/account-work";
// [bd:subscriptions]
import { MembersLink } from "~/components/plans/MembersLink";
import { shortDate } from "~/lib/account-work";
// [/bd:subscriptions]
import {
	getCustomerSession,
	getCustomerWork,
	isCustomerPortalConfigured,
	submitCustomerReview,
} from "~/lib/bd-portal.server";
// [bd:subscriptions]
import {
	getCustomerSubscription,
	setPlanCancelled,
} from "~/lib/bd-portal.server";
// [/bd:subscriptions]

/** Where sign-in returns to: a path on this site, or the account page. */
function safeNext(raw: string | null): string {
	return raw?.startsWith("/") && !raw.startsWith("//") && !raw.startsWith("/\\")
		? raw
		: "/my-account";
}

export const meta: MetaFunction = () => [
	{ title: "My account — Your Business" },
];

export async function loader({ request }: LoaderFunctionArgs) {
	const configured = isCustomerPortalConfigured();
	const session = await getCustomerSession(request);
	if (!session) {
		const params = new URL(request.url).searchParams;
		const start = params.get("start");
		return {
			configured,
			signedIn: false as const,
			start: start === "create" ? ("createAccount" as const) : ("signIn" as const),
			next: safeNext(params.get("next")),
		};
	}
	const work = await getCustomerWork(request);
	// [bd:subscriptions]
	const plan = (await getCustomerSubscription(request))?.subscription ?? null;
	// [/bd:subscriptions]
	return {
		configured,
		signedIn: true as const,
		user: session.user,
		// [bd:subscriptions]
		plan,
		// [/bd:subscriptions]
		work,
	};
}

export async function action({ request }: ActionFunctionArgs) {
	const fd = await request.formData();
	// [bd:subscriptions]
	const intent = fd.get("intent");
	if (intent === "cancelPlan" || intent === "resumePlan") {
		try {
			const res = await setPlanCancelled(request, intent === "cancelPlan");
			return {
				status: "plan" as const,
				cancelAtPeriodEnd: res.cancelAtPeriodEnd,
				accessUntil: res.accessUntil,
			};
		} catch {
			return {
				status: "planError" as const,
				message: "We couldn't change your plan. Please try again.",
			};
		}
	}
	// [/bd:subscriptions]
	const rating = Number.parseInt(String(fd.get("rating") ?? "5"), 10);
	const title = (String(fd.get("title") ?? "").trim() || undefined) as
		| string
		| undefined;
	const body = String(fd.get("body") ?? "").trim();
	const jobId = (String(fd.get("jobId") ?? "").trim() || undefined) as
		| string
		| undefined;
	if (!body) {
		return { status: "error" as const, message: "Please write a few words." };
	}
	try {
		const res = await submitCustomerReview(request, {
			rating: Math.min(5, Math.max(1, rating)),
			title,
			body,
			jobId,
		});
		return {
			status: "success" as const,
			message: REVIEW_THANKS,
			reviewStatus: res.status,
		};
	} catch {
		return {
			status: "error" as const,
			message: REVIEW_FAILED,
		};
	}
}

export default function MyAccount() {
	const data = useLoaderData<typeof loader>();
	const actionData = useActionData<typeof action>(); // [bd-line:subscriptions]
	const work = data.signedIn ? data.work : null;
	const notice = jobsNotice(work);

	return (
		<>
			<SiteHeader />
			<main>
				<section className="section">
					<h1 className="section__title">My account</h1>

					{!data.configured ? (
						<p className="muted">
							Customer accounts aren't connected yet. Set the BD API key and
							base URL to enable sign-in.
						</p>
					) : !data.signedIn ? (
						<div className="card">
							{/*
							 * The business's own sign-in screen (name, logo and brand
							 * colours from BD): password, emailed codes, and "Continue
							 * with Google / Apple / GitHub / Discord" — WorkOS
							 * underneath, through /api/bd-auth, which sets the
							 * session cookie. Mounts in the browser.
							 */}
							<BdSignIn
								start={data.start}
								redirectTo={data.next}
								brand={{ tagline: "Sign in to see your jobs and invoices." }}
							/>
						</div>
					) : (
						<>
							<div className="card">
								<p>
									{data.user.firstName
										? `Welcome back, ${data.user.firstName}.`
										: "Your jobs, quotes, and invoices live here."}
								</p>
								<p className="muted">{data.user.email}</p>
								<p>
									<a className="muted" href="/api/bd-auth/sign-out">
										Sign out
									</a>
									{" · "}
									<a className="muted" href="/api/bd-auth/delete-account">
										Delete my account
									</a>
								</p>
							</div>

							{work && !work.unlinked ? (
								<ul className="stat-row">
									<li>Open jobs: {work.summary.openJobCount}</li>
									<li>Pending quotes: {work.summary.pendingQuoteCount}</li>
									<li>Unpaid invoices: {work.summary.unpaidInvoiceCount}</li>
								</ul>
							) : null}

							{/* [bd:subscriptions] */}
							<h2 className="section__subtitle">Your plan</h2>
							<PlanCard
								plan={data.plan}
								change={
									actionData?.status === "plan" ||
									actionData?.status === "planError"
										? actionData
										: null
								}
							/>
							{/* [/bd:subscriptions] */}

							{notice ? (
								<p className="bd-empty account__section">{notice}</p>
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
						</>
					)}
				</section>
			</main>
		</>
	);
}

/** The review form in a job's card. Each has its own fetcher, so its own answer. */
function ReviewForm({ jobId }: { jobId: string }) {
	const fetcher = useFetcher<typeof action>();
	const answer = fetcher.data;
	const sending = fetcher.state !== "idle";
	if (answer?.status === "success") {
		return <p className="account-job__sent">{answer.message}</p>;
	}
	return (
		<fetcher.Form className="account-job__form" method="post">
			<input name="jobId" type="hidden" value={jobId} />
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
			<button className="bd-btn" disabled={sending} type="submit">
				{sending ? "Submitting…" : "Submit review"}
			</button>
			{answer?.status === "error" ? (
				<p className="account-job__error">{answer.message}</p>
			) : null}
		</fetcher.Form>
	);
}

// [bd:subscriptions]
type Plan = NonNullable<
	Awaited<ReturnType<typeof getCustomerSubscription>>
>["subscription"];
type PlanChange =
	| { status: "plan"; cancelAtPeriodEnd: boolean; accessUntil: string | null }
	| { status: "planError"; message: string };


/** The customer's plan, with Cancel, or Keep my plan while a cancel is pending. */
function PlanCard({ plan, change }: { plan: Plan; change: PlanChange | null }) {
	if (!plan?.hasAccess) {
		return (
			<div className="card">
				<p className="muted">You don't have a plan yet.</p>
				<MembersLink hasPlan={false} />
			</div>
		);
	}
	// What just happened wins over the stored status, which lags until the
	// payment provider confirms.
	const cancelPending =
		change?.status === "plan" ? change.cancelAtPeriodEnd : plan.cancelledButActive;
	const until =
		(change?.status === "plan" ? change.accessUntil : null) ?? plan.expiresAt;
	return (
		<div className="card">
			<h3>
				{plan.plan?.name ?? "Subscription"}{" "}
				<span className="muted">· {cancelPending ? "Cancelled" : "Active"}</span>
			</h3>
			{plan.type === "lifetime" ? (
				<p className="muted">Yours for good. Nothing renews.</p>
			) : cancelPending ? (
				<>
					<p className="muted">
						It won't renew. You keep everything
						{until ? ` until ${shortDate(until)}` : ""}.
					</p>
					<Form method="post">
						<input type="hidden" name="intent" value="resumePlan" />
						<button className="bd-btn" type="submit">
							Keep my plan
						</button>
					</Form>
				</>
			) : (
				<>
					<p className="muted">
						{until ? `Renews ${shortDate(until)}.` : "Renews automatically."}
					</p>
					<Form method="post">
						<input type="hidden" name="intent" value="cancelPlan" />
						<button className="bd-btn" type="submit">
							Cancel plan
						</button>
					</Form>
				</>
			)}
			<p style={{ marginTop: "1rem" }}>
				<MembersLink hasPlan />
			</p>
			{change?.status === "planError" ? (
				<p className="error">{change.message}</p>
			) : null}
		</div>
	);
}
// [/bd:subscriptions]
