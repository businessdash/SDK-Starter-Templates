// [bd-file:subscriptions]
import { ChangeDetectionStrategy, Component, input } from "@angular/core";
import type { PlanPage, PlanView } from "@businessdash/sdk/plans";

/** What each plan includes, side by side. */
@Component({
	selector: "bd-plan-compare",
	changeDetection: ChangeDetectionStrategy.OnPush,
	template: `
		<h2 class="plans__compare-title" id="compare-plans">Compare plans</h2>
		<!-- Wide tables scroll in here, so the page never does. -->
		<div aria-labelledby="compare-plans" class="plan-compare" role="region" tabindex="0">
			<table>
				<thead>
					<tr>
						<th scope="col">What's included</th>
						@for (plan of plans(); track plan.id) {
							<th scope="col">{{ plan.name }}</th>
						}
					</tr>
				</thead>
				<tbody>
					@for (row of rows(); track row.text) {
						<tr>
							<th scope="row">{{ row.text }}</th>
							@for (plan of plans(); track plan.id; let i = $index) {
								<td>
									@if (!row.included[i]) {
										<span aria-label="Not included" role="img">–</span>
									} @else if (isSoon(plan, row.text)) {
										<span class="plan__soon">Coming soon</span>
									} @else {
										<span aria-label="Included" class="plan-compare__yes" role="img">✓</span>
									}
								</td>
							}
						</tr>
					}
				</tbody>
			</table>
		</div>
	`,
})
export class PlanCompareComponent {
	readonly plans = input.required<PlanView[]>();
	readonly rows = input.required<PlanPage["comparison"]>();

	isSoon(plan: PlanView, text: string): boolean {
		return plan.features.some((feature) => feature.text === text && feature.comingSoon);
	}
}
