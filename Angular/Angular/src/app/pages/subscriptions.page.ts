// [bd-file:subscriptions]
import {
	ChangeDetectionStrategy,
	Component,
	PLATFORM_ID,
	computed,
	inject,
	signal,
} from "@angular/core";
import { isPlatformBrowser } from "@angular/common";
import { takeUntilDestroyed, toSignal } from "@angular/core/rxjs-interop";
import { Title } from "@angular/platform-browser";
import { ActivatedRoute, RouterLink } from "@angular/router";
import { bdApi, type PlansPayload } from "../lib/bd-api.client";
import { PlanCardComponent } from "../sections/plans/plan-card.component";
import { PlanCompareComponent } from "../sections/plans/plan-compare.component";
import { StoreNavComponent } from "../sections/store-nav.component";

/**
 * The plans page: every plan with every way to pay, and what each includes.
 * `?billing=year` shows yearly prices. Choosing a plan opens Stripe's checkout
 * for a signed-in customer; anyone else signs in first and comes back here.
 */
@Component({
	selector: "bd-subscriptions-page",
	changeDetection: ChangeDetectionStrategy.OnPush,
	imports: [PlanCardComponent, PlanCompareComponent, RouterLink, StoreNavComponent],
	template: `
		<bd-store-nav />
		<div class="bd-page">
			<div class="bd-section__lead plans__lead">
				<span class="bd-section__eyebrow">Plans</span>
				<h1 class="bd-section__title">Choose your plan</h1>
				<p class="bd-section__sub">You can see or cancel your plan in your account at any time.</p>
			</div>
			@if (justPaid()) {
				<p class="plans__note">
					Thank you. Your plan is in <a href="/my-account">your account</a>.
				</p>
			}
			@if (loading()) {
				<p class="bd-loading">Loading plans…</p>
			} @else if (page(); as p) {
				@if (p.isSample) {
					<p class="plans__note plans__note--sample">
						These are sample plans. Publish yours in Business Dash under Store, then Plans, and they
						appear here.
					</p>
				}
				@if (p.periods.length) {
					<nav aria-label="How often to pay" class="plans__switch">
						@for (period of p.periods; track period.id) {
							<a
								class="plans__period"
								routerLink="/subscriptions"
								[attr.aria-current]="period.selected ? 'true' : null"
								[class.plans__period--on]="period.selected"
								[queryParams]="period.id === 'year' ? { billing: 'year' } : {}"
								>{{ period.label }}</a
							>
						}
					</nav>
				}
				@if (error(); as message) {
					<p class="plans__error" role="alert">{{ message }}</p>
				}
				<div class="plans">
					@for (plan of p.plans; track plan.id) {
						<article
							bd-plan-card
							[busy]="busy()"
							[isSample]="p.isSample"
							[plan]="plan"
							[signIn]="signIn()"
							(choose)="choose(plan.id, $event)"
						></article>
					}
				</div>
				@if (canCompare()) {
					<bd-plan-compare [plans]="p.plans" [rows]="p.comparison" />
				}
			} @else {
				<div class="bd-empty">
					We couldn't load our plans just now. Please try again in a few minutes.
				</div>
			}
		</div>
	`,
})
export class SubscriptionsPage {
	private readonly query = toSignal(inject(ActivatedRoute).queryParamMap);
	private readonly data = signal<PlansPayload | null>(null);
	private loadSeq = 0;

	readonly loading = signal(true);
	readonly busy = signal(false);
	readonly error = signal<string | null>(null);
	readonly page = computed(() => this.data()?.page ?? null);
	// Stripe sends the customer back with the checkout session id.
	readonly justPaid = computed(() => this.query()?.has("session_id") ?? false);
	readonly canCompare = computed(
		() => (this.page()?.plans.filter((plan) => plan.features.length) ?? []).length > 1,
	);
	/** Where to sign in first; null when the customer already has. */
	readonly signIn = computed(() => {
		if (this.data()?.signedIn) return null;
		const here =
			this.page()?.period === "year" ? "/subscriptions?billing=year" : "/subscriptions";
		return `/my-account?next=${encodeURIComponent(here)}`;
	});

	constructor() {
		inject(Title).setTitle("Plans");
		const browser = isPlatformBrowser(inject(PLATFORM_ID));
		inject(ActivatedRoute)
			.queryParamMap.pipe(takeUntilDestroyed())
			.subscribe((params) => {
				if (browser) void this.load(params.get("billing") === "year");
			});
	}

	private async load(yearly: boolean) {
		const seq = ++this.loadSeq;
		const data = await bdApi.plans(yearly);
		if (seq !== this.loadSeq) return;
		this.data.set(data);
		this.loading.set(false);
	}

	async choose(planId: string, priceId: string) {
		this.busy.set(true);
		this.error.set(null);
		const res = await bdApi.choosePlan(planId, priceId, this.page()?.period ?? null);
		this.busy.set(false);
		const target = res?.url ?? res?.signIn;
		if (target) window.location.href = target;
		else {
			this.error.set(
				res?.error ?? "We couldn't open the checkout. Please try again in a minute.",
			);
		}
	}
}
