import {
	BdSignIn,
	createPaywall, // [bd-line:subscriptions]
} from "@businessdash/sdk/solid";
import { createFileRoute } from "@tanstack/solid-router";
import { createSignal, For, Show } from "solid-js";
import {
	jobGroups,
	jobLine,
	jobName,
	jobsNotice,
	REVIEW_FAILED,
	REVIEW_THANKS,
	shortDate, // [bd-line:subscriptions]
} from "../lib/account-work";
import {
	changePlan, // [bd-line:subscriptions]
	getMyAccount,
	type MyAccountData,
	submitCustomerReview,
} from "../lib/bd-server-fns";

/** Where sign-in returns to: a path on this site. */
function safeNext(raw: unknown): string | undefined {
	return typeof raw === "string" &&
		raw.startsWith("/") &&
		!raw.startsWith("//") &&
		!raw.startsWith("/\\")
		? raw
		: undefined;
}

/**
 * Customer portal home. The loader reads the `bd_session` cookie via
 * `getTenantSession` and, when signed in, pulls the customer's work
 * bundle (`getWork()`). Signed out, it shows the business's own sign-in
 * screen (`<BdSignIn>`: name, logo and brand colours from BD; password,
 * emailed codes, and "Continue with Google / Apple / GitHub / Discord" —
 * WorkOS underneath, through the `/api/bd-auth/*` handler, which sets the
 * cookie). A signed-in customer can submit a review (lands pending for
 * moderation).
 */
export const Route = createFileRoute("/my-account")({
	component: MyAccount,
	validateSearch: (
		search: Record<string, unknown>,
	): { start?: "create"; next?: string } => {
		const next = safeNext(search.next);
		return {
			...(search.start === "create" ? { start: "create" as const } : {}),
			...(next ? { next } : {}),
		};
	},
	loader: () => getMyAccount(),
});

function MyAccount() {
	const data = Route.useLoaderData();
	const session = () => data().session;
	const work = () => data().work;
	const search = Route.useSearch();

	return (
		<main>
			<section class="bd-section bd-section--narrow">
				<div class="bd-section__lead">
					<span class="bd-section__eyebrow">Account</span>
					<h1 class="bd-section__title">My account</h1>
					<Show when={session()}>
						<p class="bd-section__sub">
							{session()?.firstName
								? `Welcome back, ${session()?.firstName}.`
								: "Your jobs, quotes, and invoices live here."}
						</p>
					</Show>
				</div>

				<Show
					when={data().configured}
					fallback={
						<div class="bd-empty">
							Customer accounts aren't connected yet. Set the BD API key and
							base URL in <code>.env</code>.
						</div>
					}
				>
					<Show
						when={session()}
						fallback={
							<div class="bd-card" style="padding: 2rem 1.25rem;">
								<BdSignIn
									start={
										search().start === "create" ? "createAccount" : "signIn"
									}
									redirectTo={search().next ?? "/my-account"}
									brand={{
										tagline: "Sign in to view your jobs, quotes, and invoices.",
									}}
								/>
							</div>
						}
					>
						<div
							class="bd-card"
							style="padding: 1.5rem; display: flex; flex-direction: column; gap: 1.25rem;"
						>
							<div style="display: flex; justify-content: space-between; align-items: center; gap: 1rem; flex-wrap: wrap;">
								<div>
									<div style="font-weight: 700; color: var(--title);">
										{[session()?.firstName, session()?.lastName]
											.filter(Boolean)
											.join(" ") ||
											session()?.email ||
											"Signed in"}
									</div>
									<Show when={session()?.email}>
										<div style="font-size: 0.85rem; color: var(--text-muted);">
											{session()?.email}
										</div>
									</Show>
								</div>
								<a class="bd-btn bd-btn--ghost" href="/api/bd-auth/sign-out">
									Sign out
								</a>
							</div>

							<WorkSummary work={work()} />
						</div>

						{/* [bd:subscriptions] */}
						<PlanCard plan={data().plan} />
						{/* [/bd:subscriptions] */}

						<Jobs work={work()} />

						<p style="margin-top: 2rem; font-size: 0.875rem;">
							<a
								href="/api/bd-auth/delete-account"
								style="color: var(--text-muted);"
							>
								Delete my account
							</a>
						</p>
					</Show>
				</Show>
			</section>
		</main>
	);
}

function WorkSummary(props: { work: MyAccountData["work"] }) {
	const w = () => props.work;
	return (
		<Show when={w() && !w()?.unlinked}>
			<div class="bd-grid-4">
				<Stat label="Open jobs" value={w()?.summary?.openJobCount ?? 0} />
				<Stat
					label="Pending quotes"
					value={w()?.summary?.pendingQuoteCount ?? 0}
				/>
				<Stat
					label="Unpaid invoices"
					value={w()?.summary?.unpaidInvoiceCount ?? 0}
				/>
				<Stat
					label="Awaiting signature"
					value={w()?.summary?.awaitingSignatureCount ?? 0}
				/>
			</div>
		</Show>
	);
}

function Stat(props: { label: string; value: number }) {
	return (
		<div class="bd-card" style="padding: 1rem; text-align: center;">
			<div style="font-size: 1.6rem; font-weight: 800; color: var(--accent);">
				{props.value}
			</div>
			<div style="font-size: 0.8rem; color: var(--text-muted);">
				{props.label}
			</div>
		</div>
	);
}

/** The review form in a job's card. */
function ReviewForm(props: { jobId: string }) {
	const [busy, setBusy] = createSignal(false);
	const [done, setDone] = createSignal(false);
	const [error, setError] = createSignal<string | null>(null);

	async function submit(event: SubmitEvent) {
		event.preventDefault();
		const form = new FormData(event.currentTarget as HTMLFormElement);
		setBusy(true);
		setError(null);
		const res = await submitCustomerReview({
			data: {
				rating: Number(form.get("rating")),
				title: String(form.get("title") ?? "") || undefined,
				body: String(form.get("body") ?? ""),
				jobId: props.jobId,
			},
		}).catch(() => ({ ok: false as const, error: REVIEW_FAILED }));
		setBusy(false);
		if (res.ok) setDone(true);
		else setError(res.error);
	}

	return (
		<Show
			when={!done()}
			fallback={<p class="account-job__sent">{REVIEW_THANKS}</p>}
		>
			<form class="account-job__form" onSubmit={submit}>
				<label>
					<span class="bd-label">Rating</span>
					<select class="bd-select" name="rating">
						<For each={[5, 4, 3, 2, 1]}>
							{(n) => (
								<option value={n}>
									{"★".repeat(n)} ({n})
								</option>
							)}
						</For>
					</select>
				</label>
				<label>
					<span class="bd-label">Title (optional)</span>
					<input class="bd-input" maxlength={200} name="title" />
				</label>
				<label>
					<span class="bd-label">Your review</span>
					<textarea class="bd-textarea" maxlength={5000} name="body" required />
				</label>
				<button class="bd-btn" disabled={busy()} type="submit">
					{busy() ? "Submitting…" : "Submit review"}
				</button>
				<Show when={error()}>
					<p class="account-job__error">{error()}</p>
				</Show>
			</form>
		</Show>
	);
}

/** Their current and past jobs, or why there are none to list. */
function Jobs(props: { work: MyAccountData["work"] }) {
	return (
		<Show
			when={!jobsNotice(props.work)}
			fallback={
				<div class="bd-empty account__section">{jobsNotice(props.work)}</div>
			}
		>
			<For each={jobGroups(props.work?.jobs ?? [])}>
				{(group) => (
					<section class="account__section">
						<h2 class="account__sectionTitle">{group.title}</h2>
						<ul class="account__list">
							<For each={group.jobs}>
								{(job) => (
									<li class="bd-card account-job">
										<div class="account-job__head">
											<div>
												<h3>{jobName(job)}</h3>
												<p class="account-job__meta">{jobLine(job)}</p>
											</div>
											<span
												class={`bd-badge ${group.completed ? "" : "bd-badge--active"}`}
											>
												{group.completed ? "Completed" : "In progress"}
											</span>
										</div>
										<details class="account-job__review">
											<summary>★ Leave a review</summary>
											<ReviewForm jobId={job.id} />
										</details>
									</li>
								)}
							</For>
						</ul>
					</section>
				)}
			</For>
		</Show>
	);
}

// [bd:subscriptions]

/** The customer's plan, with Cancel, or Keep my plan while a cancel is pending. */
function PlanCard(props: { plan: MyAccountData["plan"] }) {
	// What just happened wins over the stored status, which lags until the
	// payment provider confirms.
	const [change, setChange] = createSignal<{
		cancelAtPeriodEnd: boolean;
		accessUntil: string | null;
	} | null>(null);
	const [busy, setBusy] = createSignal(false);
	const [error, setError] = createSignal<string | null>(null);
	const cancelPending = () =>
		change()?.cancelAtPeriodEnd ?? props.plan?.cancelledButActive ?? false;
	// One answer for the whole site, kept in the browser, and asked again when
	// the customer comes back from checkout.
	const access = createPaywall();
	const isMember = () => access()?.allowed ?? props.plan?.hasAccess ?? false;
	const until = () => change()?.accessUntil ?? props.plan?.expiresAt ?? null;

	async function toggle() {
		setBusy(true);
		setError(null);
		const res = await changePlan({ data: { cancel: !cancelPending() } });
		setBusy(false);
		if (res.ok) {
			setChange({
				cancelAtPeriodEnd: res.cancelAtPeriodEnd,
				accessUntil: res.accessUntil,
			});
		} else {
			setError(res.error);
		}
	}

	return (
		<div
			class="bd-card"
			style="padding: 1.5rem; margin-top: 1.5rem; display: flex; flex-direction: column; gap: 0.75rem; align-items: flex-start;"
		>
			<h2 style="font-size: 1.15rem;">Your plan</h2>
			<Show
				when={props.plan?.hasAccess}
				fallback={
					<p style="color: var(--text-muted);">You don't have a plan yet.</p>
				}
			>
				<div style="font-weight: 700; color: var(--title);">
					{props.plan?.plan?.name ?? "Subscription"}{" "}
					<span class="bd-badge">
						{cancelPending() ? "Cancelled" : "Active"}
					</span>
				</div>
				<Show
					when={props.plan?.type !== "lifetime"}
					fallback={
						<p style="color: var(--text-muted);">
							Yours for good. Nothing renews.
						</p>
					}
				>
					<p style="color: var(--text-muted);">
						{cancelPending()
							? `It won't renew. You keep everything${until() ? ` until ${shortDate(until())}` : ""}.`
							: until()
								? `Renews ${shortDate(until())}.`
								: "Renews automatically."}
					</p>
					<button
						type="button"
						class={cancelPending() ? "bd-btn" : "bd-btn bd-btn--ghost"}
						disabled={busy()}
						onClick={toggle}
					>
						{cancelPending() ? "Keep my plan" : "Cancel plan"}
					</button>
				</Show>
			</Show>
			<Show
				when={isMember()}
				fallback={
					<a class="bd-btn" href="/subscriptions">
						See plans
					</a>
				}
			>
				<a class="bd-btn bd-btn--ghost" href="/members">
					Members
				</a>
			</Show>
			<Show when={error()}>
				<div style="color: var(--danger); font-size: 0.9rem;">{error()}</div>
			</Show>
		</div>
	);
}
// [/bd:subscriptions]
