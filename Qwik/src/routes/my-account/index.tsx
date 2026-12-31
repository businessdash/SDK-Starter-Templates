import { component$ } from "@builder.io/qwik";
import {
	type DocumentHead,
	Form,
	routeAction$,
	routeLoader$,
	zod$,
	z,
} from "@builder.io/qwik-city";

import type { CustomerWorkBundle } from "@businessdash/sdk/contracts";
import { BdSignIn } from "@businessdash/sdk/qwik";

import { Footer } from "../../components/bd/Footer";
import { SiteHeader } from "../../components/bd/SiteHeader";
import {
	getCustomerSession,
	getCustomerWork,
	isCustomerPortalConfigured,
	submitCustomerReview,
} from "../../lib/bd-portal";
import { jobGroups, jobLine, jobName, jobsNotice, REVIEW_FAILED, REVIEW_THANKS } from "../../lib/account-work";
// [bd:subscriptions]
import { usePaywall } from "@businessdash/sdk/qwik";
import { shortDate } from "../../lib/account-work";
// [/bd:subscriptions]
// [bd:subscriptions]
import { getCustomerSubscription, setPlanCancelled } from "../../lib/bd-portal";
// [/bd:subscriptions]

/** Where sign-in returns to: a path on this site, or the account page. */
function safeNext(raw: string | null): string {
	return raw?.startsWith("/") && !raw.startsWith("//") && !raw.startsWith("/\\")
		? raw
		: "/my-account";
}


/**
 * Customer portal "my account" page.
 *
 *  - `routeLoader$` reads the `bd_session` cookie via `getCustomerSession`
 *    (which calls `getTenantSession`), then loads the work bundle (`getWork`).
 *  - When signed out, we render the business's own sign-in screen
 *    (`<BdSignIn>`: name, logo and brand colours from BD; password, emailed
 *    codes, and "Continue with Google / Apple / GitHub / Discord" — WorkOS
 *    underneath, through /api/bd-auth, which sets the cookie).
 *  - `routeAction$` submits a customer review through the portal.
 */
export const useAccount = routeLoader$(async ({ cookie, url }) => {
	const session = await getCustomerSession(cookie);
	if (!session) {
		return {
			configured: isCustomerPortalConfigured(),
			session: null,
			work: null,
			start:
				url.searchParams.get("start") === "create"
					? ("createAccount" as const)
					: ("signIn" as const),
			next: safeNext(url.searchParams.get("next")),
			// [bd:subscriptions]
			plan: null,
			// [/bd:subscriptions]
		};
	}
	const work = await getCustomerWork(cookie);
	// [bd:subscriptions]
	const plan = (await getCustomerSubscription(cookie))?.subscription ?? null;
	// [/bd:subscriptions]
	return {
		configured: true,
		session: {
			email: session.user.email,
			firstName: session.user.firstName,
			lastName: session.user.lastName,
		},
		work,
		// [bd:subscriptions]
		plan,
		// [/bd:subscriptions]
	};
});

// [bd:subscriptions]
/** Cancel the plan at the end of the paid period, or take the cancel back. */
export const useChangePlan = routeAction$(
	async (data, { cookie }) => {
		try {
			const res = await setPlanCancelled(cookie, data.intent === "cancel");
			return {
				ok: true as const,
				cancelAtPeriodEnd: res.cancelAtPeriodEnd,
				accessUntil: res.accessUntil,
			};
		} catch {
			return {
				ok: false as const,
				message: "We couldn't change your plan. Please try again.",
			};
		}
	},
	zod$({ intent: z.enum(["cancel", "resume"]) }),
);
// [/bd:subscriptions]

export const useSubmitReview = routeAction$(
	async (data, { cookie }) => {
		try {
			const res = await submitCustomerReview(cookie, {
				rating: data.rating,
				title: data.title || undefined,
				body: data.body,
				jobId: data.jobId || undefined,
			});
			return {
				ok: true as const,
				// Which job's form was sent, so the answer shows on that one.
				jobId: data.jobId,
				message: REVIEW_THANKS,
				status: res.status,
			};
		} catch {
			return {
				ok: false as const,
				jobId: data.jobId,
				message: REVIEW_FAILED,
			};
		}
	},
	zod$({
		rating: z.coerce.number().int().min(1).max(5),
		title: z.string().trim().max(200).optional(),
		body: z.string().trim().min(1, "Please write a few words.").max(5000),
		jobId: z
			.string()
			.uuid()
			.optional()
			.or(z.literal("").transform(() => undefined)),
	}),
);

function WorkSummary({ work }: { work: CustomerWorkBundle }) {
	const s = work.summary;
	return (
		<div
			class="bd-card"
			style="padding: 1.5rem; display: flex; gap: 1.5rem; flex-wrap: wrap;"
		>
			<div>
				<div style="font-size: 1.5rem; font-weight: 700; color: var(--title);">
					{s.openJobCount}
				</div>
				<div style="color: var(--text-muted); font-size: 0.85rem;">
					Open jobs
				</div>
			</div>
			<div>
				<div style="font-size: 1.5rem; font-weight: 700; color: var(--title);">
					{s.pendingQuoteCount}
				</div>
				<div style="color: var(--text-muted); font-size: 0.85rem;">
					Pending quotes
				</div>
			</div>
			<div>
				<div style="font-size: 1.5rem; font-weight: 700; color: var(--title);">
					{s.unpaidInvoiceCount}
				</div>
				<div style="color: var(--text-muted); font-size: 0.85rem;">
					Unpaid invoices
				</div>
			</div>
		</div>
	);
}

/** The review form in a job's card. */
const ReviewForm = component$(({ jobId }: { jobId: string }) => {
	const review = useSubmitReview();
	const answer = review.value;
	const mine = answer && "jobId" in answer && answer.jobId === jobId;
	if (mine && answer.ok) {
		return <p class="account-job__sent">{answer.message}</p>;
	}
	return (
		<Form action={review} class="account-job__form">
			<input name="jobId" type="hidden" value={jobId} />
			<label>
				<span class="bd-label">Rating</span>
				<select class="bd-select" name="rating">
					{[5, 4, 3, 2, 1].map((n) => (
						<option key={n} value={n}>
							{`${"★".repeat(n)} (${n})`}
						</option>
					))}
				</select>
			</label>
			<label>
				<span class="bd-label">Title (optional)</span>
				<input class="bd-input" maxLength={200} name="title" />
			</label>
			<label>
				<span class="bd-label">Your review</span>
				<textarea class="bd-textarea" maxLength={5000} name="body" required />
			</label>
			<button class="bd-btn" type="submit">
				Submit review
			</button>
			{mine ? <p class="account-job__error">{answer.message}</p> : null}
		</Form>
	);
});

export default component$(() => {
	const data = useAccount();
	const signedIn = !!data.value.session;
	const work = data.value.work;
	const notice = jobsNotice(work);
	// [bd:subscriptions]
	const changePlan = useChangePlan();
	const plan = data.value.plan;
	// One answer for the whole site, kept in the browser, and asked again when
	// the customer comes back from checkout.
	const access = usePaywall();
	const isMember = access.value?.allowed ?? plan?.hasAccess ?? false;
	// What just happened wins over the stored status, which lags until the
	// payment provider confirms.
	const changed = changePlan.value?.ok ? changePlan.value : null;
	const cancelPending = changed
		? changed.cancelAtPeriodEnd
		: (plan?.cancelledButActive ?? false);
	const accessUntil = changed?.accessUntil ?? plan?.expiresAt ?? null;
	// [/bd:subscriptions]

	return (
		<>
			<SiteHeader signedIn={signedIn} />
			<main>
				<section class="bd-section bd-section--narrow">
					<div class="bd-section__lead">
						<span class="bd-section__eyebrow">Account</span>
						<h1 class="bd-section__title">My account</h1>
						{signedIn ? (
							<p class="bd-section__sub">
								{data.value.session?.firstName
									? `Welcome back, ${data.value.session.firstName}.`
									: "Your jobs, quotes, and invoices live here."}
							</p>
						) : null}
					</div>

					{!data.value.configured ? (
						<div class="bd-empty">
							Customer accounts aren't connected yet. Set the BD keys (see
							.env.example).
						</div>
					) : !signedIn ? (
						<div class="bd-card" style="padding: 2rem 1.25rem;">
							<BdSignIn
								start={"start" in data.value ? data.value.start : "signIn"}
								redirectTo={
									"next" in data.value ? data.value.next : "/my-account"
								}
								brand={{
									tagline: "Sign in to view your jobs, quotes, and invoices.",
								}}
							/>
						</div>
					) : (
						<div style="display: flex; flex-direction: column; gap: 2rem;">
							<div class="bd-card" style="padding: 1.5rem;">
								<a
									class="bd-btn bd-btn--ghost"
									href="/api/bd-auth/sign-out"
									style="float: right;"
								>
									Sign out
								</a>
								<div style="font-weight: 600; color: var(--title);">
									{[data.value.session?.firstName, data.value.session?.lastName]
										.filter(Boolean)
										.join(" ") || "Signed in"}
								</div>
								<div style="color: var(--text-muted);">
									{data.value.session?.email}
								</div>
							</div>

							{work && !work.unlinked ? <WorkSummary work={work} /> : null}

							{/* [bd:subscriptions] */}
							<div
								class="bd-card"
								style="padding: 2rem; display: flex; flex-direction: column; gap: 1rem; align-items: flex-start;"
							>
								<h3>Your plan</h3>
								{plan?.hasAccess ? (
									<>
										<div style="font-weight: 600; color: var(--title);">
											{plan.plan?.name ?? "Subscription"}{" "}
											<span class="bd-badge">
												{cancelPending ? "Cancelled" : "Active"}
											</span>
										</div>
										{plan.type === "lifetime" ? (
											<p>Yours for good. Nothing renews.</p>
										) : (
											<>
												<p>
													{cancelPending
														? `It won't renew. You keep everything${accessUntil ? ` until ${shortDate(accessUntil)}` : ""}.`
														: accessUntil
															? `Renews ${shortDate(accessUntil)}.`
															: "Renews automatically."}
												</p>
												<Form action={changePlan}>
													<input
														name="intent"
														type="hidden"
														value={cancelPending ? "resume" : "cancel"}
													/>
													<button
														class={
															cancelPending ? "bd-btn" : "bd-btn bd-btn--ghost"
														}
														type="submit"
													>
														{cancelPending ? "Keep my plan" : "Cancel plan"}
													</button>
												</Form>
											</>
										)}
									</>
								) : (
									<p>You don't have a plan yet.</p>
								)}
								{isMember ? (
									<a class="bd-btn bd-btn--ghost" href="/members">
										Members
									</a>
								) : (
									<a class="bd-btn" href="/subscriptions">
										See plans
									</a>
								)}
								{changePlan.value && !changePlan.value.ok ? (
									<div style="color: var(--danger); font-size: 0.9rem;">
										{changePlan.value.message}
									</div>
								) : null}
							</div>
							{/* [/bd:subscriptions] */}

							{notice ? <div class="bd-empty">{notice}</div> : null}
							{notice
								? null
								: jobGroups(work?.jobs ?? []).map((group) => (
				<section class="account__section" key={group.title}>
					<h2 class="account__sectionTitle">{group.title}</h2>
					<ul class="account__list">
						{group.jobs.map((job) => (
							<li class="bd-card account-job" key={job.id}>
								<div class="account-job__head">
									<div>
										<h3>{jobName(job)}</h3>
										<p class="account-job__meta">{jobLine(job)}</p>
									</div>
									<span class={`bd-badge ${group.completed ? "" : "bd-badge--active"}`}>
										{group.completed ? "Completed" : "In progress"}
									</span>
								</div>
								<details class="account-job__review">
									<summary>★ Leave a review</summary>
									<ReviewForm jobId={job.id} />
								</details>
							</li>
						))}
					</ul>
				</section>
			))}
							<p style="font-size: 0.875rem;">
								<a
									href="/api/bd-auth/delete-account"
									style="color: var(--text-muted);"
								>
									Delete my account
								</a>
							</p>
						</div>
					)}
				</section>
			</main>
			<Footer />
		</>
	);
});

export const head: DocumentHead = {
	title: "My account — Your Business",
	meta: [
		{
			name: "description",
			content: "Customer portal: jobs, quotes, invoices, and reviews.",
		},
	],
};
