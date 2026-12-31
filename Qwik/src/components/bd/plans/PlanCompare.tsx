// [bd-file:subscriptions]
import { component$ } from "@builder.io/qwik";
import type { PlanPage, PlanView } from "@businessdash/sdk/plans";

const isSoon = (plan: PlanView, text: string) =>
	plan.features.some((feature) => feature.text === text && feature.comingSoon);

/** What each plan includes, side by side. */
export const PlanCompare = component$<{
	plans: PlanView[];
	rows: PlanPage["comparison"];
}>(({ plans, rows }) => (
	<>
		<h2 class="plans__compare-title" id="compare-plans">
			Compare plans
		</h2>
		{/* Wide tables scroll in here, so the page never does. */}
		<div
			aria-labelledby="compare-plans"
			class="plan-compare"
			role="region"
			tabIndex={0}
		>
			<table>
				<thead>
					<tr>
						<th scope="col">What's included</th>
						{plans.map((plan) => (
							<th key={plan.id} scope="col">
								{plan.name}
							</th>
						))}
					</tr>
				</thead>
				<tbody>
					{rows.map((row) => (
						<tr key={row.text}>
							<th scope="row">{row.text}</th>
							{plans.map((plan, index) => (
								<td key={plan.id}>
									{!row.included[index] ? (
										<span aria-label="Not included" role="img">
											–
										</span>
									) : isSoon(plan, row.text) ? (
										<span class="plan__soon">Coming soon</span>
									) : (
										<span
											aria-label="Included"
											class="plan-compare__yes"
											role="img"
										>
											✓
										</span>
									)}
								</td>
							))}
						</tr>
					))}
				</tbody>
			</table>
		</div>
	</>
));
