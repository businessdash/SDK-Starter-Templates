// [bd-file:subscriptions]
import { NgTemplateOutlet } from "@angular/common";
import { ChangeDetectionStrategy, Component, input, output } from "@angular/core";
import type { PlanView } from "@businessdash/sdk/plans";

/**
 * One plan: its price, what it includes, and a button for each way to pay.
 * `(choose)` gives the id of the price that was picked.
 */
@Component({
	selector: "article[bd-plan-card]",
	changeDetection: ChangeDetectionStrategy.OnPush,
	imports: [NgTemplateOutlet],
	host: { class: "bd-card plan", "[class.plan--featured]": "plan().isFeatured" },
	template: `
		@let p = plan();
		@if (p.isFeatured) {
			<span class="bd-badge plan__badge">Recommended</span>
		}
		@if (p.imageUrl) {
			<img alt="" class="plan__img" loading="lazy" [src]="p.imageUrl" />
		}
		<h2 class="plan__name">{{ p.name }}</h2>
		@if (p.tagline) {
			<p class="plan__muted">{{ p.tagline }}</p>
		}
		@if (p.price; as price) {
			<p class="plan__price">
				<strong>{{ price.amount }}</strong
				>{{ price.per }}
			</p>
			@if (p.perPerson) {
				<p class="plan__muted">{{ p.perPerson }}</p>
			}
			@if (price.promotion) {
				<p class="plan__promotion">{{ price.promotion }}</p>
			}
			@if (p.trial) {
				<p class="plan__muted">{{ p.trial }}</p>
			}
			<ng-container
				[ngTemplateOutlet]="buy"
				[ngTemplateOutletContext]="{ id: price.id, label: 'Choose ' + p.name, ghost: false }"
			/>
		}
		@if (p.description) {
			<p>{{ p.description }}</p>
		}
		@if (p.features.length) {
			<ul class="plan__features">
				@for (feature of p.features; track feature.text) {
					<li>
						{{ feature.text }}
						@if (feature.comingSoon) {
							<span class="plan__soon">(Coming soon)</span>
						}
					</li>
				}
			</ul>
		}
		@for (price of p.otherPrices; track price.id) {
			<div class="plan__other">
				<p>
					{{ price.label }}: <strong>{{ price.amount }}</strong
					>{{ price.per }}
				</p>
				@if (price.promotion) {
					<p class="plan__promotion">{{ price.promotion }}</p>
				}
				<ng-container
					[ngTemplateOutlet]="buy"
					[ngTemplateOutletContext]="{
						id: price.id,
						label: 'Choose ' + p.name + ', ' + price.label,
						ghost: true,
					}"
				/>
			</div>
		}

		<ng-template #buy let-ghost="ghost" let-id="id" let-label="label">
			@if (isSample()) {
				<!-- Made up, so there's nothing to buy. -->
				<button class="bd-btn bd-btn--ghost" disabled type="button">Sample</button>
			} @else if (signIn(); as href) {
				<a class="bd-btn" [class.bd-btn--ghost]="ghost" [href]="href">{{ label }}</a>
			} @else {
				<button
					class="bd-btn"
					type="button"
					[class.bd-btn--ghost]="ghost"
					[disabled]="busy()"
					(click)="choose.emit(id)"
				>
					{{ label }}
				</button>
			}
		</ng-template>
	`,
})
export class PlanCardComponent {
	readonly plan = input.required<PlanView>();
	readonly isSample = input(false);
	/** Where to sign in first; null when the customer already has. */
	readonly signIn = input<string | null>(null);
	readonly busy = input(false);
	readonly choose = output<string>();
}
