<script lang="ts">
	import { BdSignIn } from '@businessdash/sdk/svelte';
	import { enhance } from '$app/forms';
	import { page } from '$app/state';
	import Header from '#lib/components/bd/Header.svelte';
	import Footer from '#lib/components/bd/Footer.svelte';
	import { jobGroups, jobLine, jobName, jobsNotice } from '#lib/account-work.ts';
	// [bd:subscriptions]
	import { createPaywall } from '@businessdash/sdk/svelte';
	import { shortDate } from '#lib/account-work.ts';
	// [/bd:subscriptions]
	import type { ActionData, PageData } from './$types';
	import type { ReviewState } from './+page.server';
	// [bd:subscriptions]
	import type { PlanChangeState } from './+page.server';
	// [/bd:subscriptions]

	let { data, form }: { data: PageData; form: ActionData } = $props();

	// SvelteKit's generated `ActionData` flattens the action's union; read the
	// review payload through the server-defined `ReviewState` so `fieldErrors`
	// narrows on `status`.
	const review = $derived(form?.review as ReviewState | undefined);
	const user = $derived(data.session?.user);
	const work = $derived(data.work);
	const notice = $derived(jobsNotice(work));
	const start = $derived(
		page.url.searchParams.get('start') === 'create' ? 'createAccount' : 'signIn'
	);
	// Where sign-in returns to: a path on this site, or the account page.
	const next = $derived.by(() => {
		const raw = page.url.searchParams.get('next') ?? '';
		return raw.startsWith('/') && !raw.startsWith('//') && !raw.startsWith('/\\')
			? raw
			: '/my-account';
	});
	// [bd:subscriptions]
	const planChange = $derived(form?.planChange as PlanChangeState | undefined);
	const plan = $derived(data.plan?.subscription ?? null);
	// One answer for the whole site, kept in the browser, and asked again when
	// the customer comes back from checkout.
	const access = createPaywall();
	const isMember = $derived($access?.allowed ?? plan?.hasAccess ?? false);
	// What just happened wins over the stored status, which lags until the
	// payment provider confirms.
	const cancelPending = $derived(
		planChange?.status === 'ok' ? planChange.cancelAtPeriodEnd : (plan?.cancelledButActive ?? false)
	);
	const accessUntil = $derived(
		(planChange?.status === 'ok' ? planChange.accessUntil : null) ?? plan?.expiresAt ?? null
	);
	// [/bd:subscriptions]
</script>

<svelte:head><title>My account</title></svelte:head>

<Header />

<main class="bd-section bd-section--narrow">
	{#if !data.configured}
		<div class="bd-empty">
			Customer accounts aren't configured. Set the BD API key and base URL to enable sign-in.
		</div>
	{:else if !data.session}
		<!--
			The business's own sign-in screen (name, logo and brand colours from BD):
			password, emailed codes, and "Continue with Google / Apple / GitHub /
			Discord" — WorkOS underneath, through /api/bd-auth, which sets the cookie.
		-->
		<div class="bd-card account-signin">
			{#key start}
				<BdSignIn
					{start}
					redirectTo={next}
					brand={{
						tagline: 'Sign in to view your jobs, quotes and invoices, and to leave a review.'
					}}
				/>
			{/key}
		</div>
	{:else}
		<div class="bd-section__lead" style="text-align: left;">
			<span class="bd-section__eyebrow">Account</span>
			<h1 class="bd-section__title">My account</h1>
			<p class="bd-section__sub" style="margin: 0;">
				{user?.firstName
					? `Welcome back, ${user.firstName}.`
					: 'Your jobs, quotes, and invoices live here.'}
			</p>
		</div>

		<div class="bd-card account-card">
			<div class="account-card__head">
				<div>
					<strong>{user?.email ?? 'Signed in'}</strong>
					{#if data.session.role}
						<span class="bd-badge">{data.session.role}</span>
					{/if}
				</div>
				<a class="bd-btn bd-btn--ghost" href="/api/bd-auth/sign-out">Sign out</a>
			</div>

			{#if work && !work.unlinked}
				<div class="account-stats">
					<div><span>{work.summary.openJobCount}</span>Open jobs</div>
					<div><span>{work.summary.pendingQuoteCount}</span>Pending quotes</div>
					<div><span>{work.summary.unpaidInvoiceCount}</span>Unpaid invoices</div>
					<div><span>{work.summary.awaitingSignatureCount}</span>Awaiting signature</div>
				</div>
			{/if}
		</div>

		<!-- [bd:subscriptions] -->
		<div class="bd-card account-card">
			<h3>Your plan</h3>
			{#if plan?.hasAccess}
				<div>
					<strong>{plan.plan?.name ?? 'Subscription'}</strong>
					<span class="bd-badge">{cancelPending ? 'Cancelled' : 'Active'}</span>
				</div>
				{#if plan.type === 'lifetime'}
					<p class="account-note">Yours for good. Nothing renews.</p>
				{:else if cancelPending}
					<p class="account-note">
						It won't renew. You keep everything{accessUntil
							? ` until ${shortDate(accessUntil)}`
							: ''}.
					</p>
					<form method="POST" action="?/resumePlan" use:enhance>
						<button class="bd-btn" type="submit">Keep my plan</button>
					</form>
				{:else}
					<p class="account-note">
						{accessUntil ? `Renews ${shortDate(accessUntil)}.` : 'Renews automatically.'}
					</p>
					<form method="POST" action="?/cancelPlan" use:enhance>
						<button class="bd-btn bd-btn--ghost" type="submit">Cancel plan</button>
					</form>
				{/if}
			{:else}
				<p class="account-note">You don't have a plan yet.</p>
			{/if}
			{#if isMember}
				<a class="bd-btn bd-btn--ghost" href="/members" style="align-self: flex-start;">Members</a>
			{:else}
				<a class="bd-btn" href="/store/subscriptions" style="align-self: flex-start;">See plans</a>
			{/if}
			{#if planChange?.status === 'error'}
				<div class="account-msg account-msg--err">{planChange.message}</div>
			{/if}
		</div>
		<!-- [/bd:subscriptions] -->

		{#if notice}
			<div class="bd-empty">{notice}</div>
		{:else}
			{#each jobGroups(work?.jobs ?? []) as group (group.title)}
				<section class="account__section">
					<h2 class="account__sectionTitle">{group.title}</h2>
					<ul class="account__list">
						{#each group.jobs as job (job.id)}
							{@const answer = review?.jobId === job.id ? review : undefined}
							<li class="bd-card account-job">
								<div class="account-job__head">
									<div>
										<h3>{jobName(job)}</h3>
										<p class="account-job__meta">{jobLine(job)}</p>
									</div>
									<span class={['bd-badge', !group.completed && 'bd-badge--active']}>
										{group.completed ? 'Completed' : 'In progress'}
									</span>
								</div>
								<details class="account-job__review" open={answer !== undefined}>
									<summary>★ Leave a review</summary>
									{#if answer?.status === 'success'}
										<p class="account-job__sent">{answer.message}</p>
									{:else}
										<form
											method="POST"
											action="?/submitReview"
											use:enhance
											class="account-job__form"
										>
											<input name="jobId" type="hidden" value={job.id} />
											<label>
												<span class="bd-label">Rating</span>
												<select class="bd-select" name="rating">
													{#each [5, 4, 3, 2, 1] as n (n)}
														<option value={n}>{'★'.repeat(n)} ({n})</option>
													{/each}
												</select>
											</label>
											<label>
												<span class="bd-label">Title (optional)</span>
												<input class="bd-input" name="title" maxlength="200" />
											</label>
											<label>
												<span class="bd-label">Your review</span>
												<textarea class="bd-textarea" name="body" maxlength="5000" required
												></textarea>
											</label>
											<button class="bd-btn" type="submit">Submit review</button>
											{#if answer}
												<p class="account-job__error">
													{answer.fieldErrors.rating ?? answer.fieldErrors.body ?? answer.message}
												</p>
											{/if}
										</form>
									{/if}
								</details>
							</li>
						{/each}
					</ul>
				</section>
			{/each}
		{/if}
		<p class="account-delete">
			<a href="/api/bd-auth/delete-account">Delete my account</a>
		</p>
	{/if}
</main>

<Footer />

<style>
	.account-delete {
		margin-top: 2rem;
		font-size: 0.875rem;
	}
	.account-delete a {
		color: var(--text-muted);
	}
	.account-signin,
	.account-card {
		padding: 2rem;
		display: flex;
		flex-direction: column;
		gap: 1.25rem;
		margin-bottom: 1.5rem;
	}
	.account-card__head {
		display: flex;
		align-items: center;
		justify-content: space-between;
		gap: 1rem;
		flex-wrap: wrap;
	}
	.account-card__head .bd-badge {
		margin-left: 0.5rem;
	}
	.account-note {
		color: var(--text-muted);
	}
	.account-stats {
		display: grid;
		grid-template-columns: repeat(auto-fit, minmax(8rem, 1fr));
		gap: 1rem;
	}
	.account-stats div {
		display: flex;
		flex-direction: column;
		gap: 0.25rem;
		padding: 1rem;
		border: 1px solid var(--border);
		border-radius: 0.75rem;
		font-size: 0.85rem;
		color: var(--text-muted);
	}
	.account-stats span {
		font-size: 1.5rem;
		font-weight: 800;
		color: var(--title);
	}
	.account-msg {
		padding: 0.75rem 1rem;
		border-radius: 0.5rem;
		font-size: 0.9rem;
	}
	.account-msg--err {
		background: var(--danger-bg);
		color: var(--danger);
	}
</style>
