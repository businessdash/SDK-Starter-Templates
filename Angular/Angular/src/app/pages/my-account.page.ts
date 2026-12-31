import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from "@angular/core";
import { ActivatedRoute } from "@angular/router";
import { BdSignInComponent } from "@businessdash/sdk/angular";
import { JobReviewFormComponent } from "../components/job-review-form.component";
import { jobGroups, jobLine, jobName, jobsNotice } from "../lib/account-work";
// [bd:subscriptions]
import { DestroyRef } from "@angular/core";
import { createPaywall } from "@businessdash/sdk/angular";
import { shortDate } from "../lib/account-work";
// [/bd:subscriptions]
import { bdApi, type PortalMe } from "../lib/bd-api.client";

/** Where sign-in returns to: a path on this site, or the account page. */
function safeNext(raw: string | null): string {
	return raw?.startsWith("/") && !raw.startsWith("//") && !raw.startsWith("/\\")
		? raw
		: "/my-account";
}

/**
 * Customer portal. The auth handler (mounted at /api/bd-auth/*) sets an
 * httpOnly session cookie; the server reads it and returns the signed-in
 * user plus their work bundle (open jobs etc.) from `/api/bd/portal/me`.
 * Signed-out visitors get the business's own sign-in screen (<bd-sign-in>:
 * name, logo and brand colours from BD; password, emailed codes, and
 * "Continue with Google / Apple / GitHub / Discord" — WorkOS underneath,
 * through the handler). Signed-in customers can review each of their jobs.
 */
@Component({
	selector: "bd-my-account-page",
	changeDetection: ChangeDetectionStrategy.OnPush,
	imports: [BdSignInComponent, JobReviewFormComponent],
	template: `
		<section class="section">
			<h1 class="section__title">My account</h1>

			@if (state() === "loading") {
				<p class="muted">Loading…</p>
			} @else if (!me()?.signedIn) {
				<bd-sign-in
					[start]="start"
					[redirectTo]="next"
					[brand]="{ tagline: 'Sign in to see your jobs, quotes, and invoices.' }"
				/>
			} @else if (me(); as m) {
				<p>
					{{
						m.user?.firstName
							? "Welcome back, " + m.user?.firstName + "."
							: "Your jobs, quotes, and invoices live here."
					}}
					· <a href="/api/bd-auth/sign-out">Sign out</a>
					· <a href="/api/bd-auth/delete-account">Delete my account</a>
				</p>

				@if (m.work; as work) {
					@if (work.unlinked ? null : work.summary; as s) {
						<p class="muted">
							{{ s.openJobCount }} open jobs · {{ s.pendingQuoteCount }} quotes ·
							{{ s.unpaidInvoiceCount }} unpaid invoices
						</p>
					}
				}

				<!-- [bd:subscriptions] -->
				<h2 class="section__subtitle">Your plan</h2>
				@if (m.plan?.hasAccess) {
					<p>
						<strong>{{ m.plan?.plan?.name || "Subscription" }}</strong>
						<span class="muted"> · {{ cancelPending() ? "Cancelled" : "Active" }}</span>
					</p>
					@if (m.plan?.type === "lifetime") {
						<p class="muted">Yours for good. Nothing renews.</p>
					} @else {
						<p class="muted">{{ planLine() }}</p>
						<button class="bd-btn" type="button" [disabled]="planBusy()" (click)="togglePlan()">
							{{ cancelPending() ? "Keep my plan" : "Cancel plan" }}
						</button>
					}
				} @else {
					<p class="muted">You don't have a plan yet.</p>
				}
				<p>
					@if (isMember()) {
						<a class="bd-btn bd-btn--ghost" href="/members">Members</a>
					} @else {
						<a class="bd-btn" href="/subscriptions">See plans</a>
					}
				</p>
				@if (planFailed()) {
					<p class="error">We couldn't change your plan. Please try again.</p>
				}
				<!-- [/bd:subscriptions] -->

				@if (notice(); as text) {
					<div class="bd-empty account__section">{{ text }}</div>
				} @else {
					@for (group of groups(); track group.title) {
						<section class="account__section">
							<h2 class="account__sectionTitle">{{ group.title }}</h2>
							<ul class="account__list">
								@for (job of group.jobs; track job.id) {
									<li class="bd-card account-job">
										<div class="account-job__head">
											<div>
												<h3>{{ jobName(job) }}</h3>
												<p class="account-job__meta">{{ jobLine(job) }}</p>
											</div>
											<span class="bd-badge" [class.bd-badge--active]="!group.completed">
												{{ group.completed ? "Completed" : "In progress" }}
											</span>
										</div>
										<details class="account-job__review">
											<summary>★ Leave a review</summary>
											<bd-job-review-form [jobId]="job.id" />
										</details>
									</li>
								}
							</ul>
						</section>
					}
				}
			}
		</section>
	`,
})
export class MyAccountPage implements OnInit {
	readonly me = signal<PortalMe | null>(null);
	private readonly query = inject(ActivatedRoute).snapshot.queryParamMap;
	readonly start =
		this.query.get("start") === "create"
			? ("createAccount" as const)
			: ("signIn" as const);
	readonly next = safeNext(this.query.get("next"));
	readonly state = signal<"loading" | "ready">("loading");
	readonly notice = computed(() => jobsNotice(this.me()?.work));
	readonly groups = computed(() => jobGroups(this.me()?.work?.jobs ?? []));
	readonly jobName = jobName;
	readonly jobLine = jobLine;

	async ngOnInit() {
		this.me.set(await bdApi.portalMe());
		this.state.set("ready");
	}

	// [bd:subscriptions]
	// One answer for the whole site, kept in the browser, and asked again when
	// the customer comes back from checkout.
	private readonly paywall = createPaywall();
	private readonly stopPaywall = inject(DestroyRef).onDestroy(() => this.paywall.destroy());
	readonly isMember = computed(
		() => this.paywall.access()?.allowed ?? this.me()?.plan?.hasAccess ?? false,
	);
	// What just happened wins over the stored status, which lags until the
	// payment provider confirms.
	readonly planChange = signal<{ cancelAtPeriodEnd: boolean; accessUntil: string | null } | null>(
		null,
	);
	readonly planBusy = signal(false);
	readonly planFailed = signal(false);
	readonly cancelPending = computed(
		() => this.planChange()?.cancelAtPeriodEnd ?? this.me()?.plan?.cancelledButActive ?? false,
	);
	readonly planLine = computed(() => {
		const until = this.planChange()?.accessUntil ?? this.me()?.plan?.expiresAt ?? null;
		const date = shortDate(until);
		if (this.cancelPending()) {
			return `It won't renew. You keep everything${date ? ` until ${date}` : ""}.`;
		}
		return date ? `Renews ${date}.` : "Renews automatically.";
	});

	async togglePlan() {
		this.planBusy.set(true);
		this.planFailed.set(false);
		const res = await bdApi.changePlan(this.cancelPending() ? "resume" : "cancel");
		this.planBusy.set(false);
		if (res) this.planChange.set(res);
		else this.planFailed.set(true);
	}
	// [/bd:subscriptions]
}
