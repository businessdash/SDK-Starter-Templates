// [bd-file:subscriptions]
import type { PlanPage, PlanView } from "@businessdash/sdk/plans";
import { For, Show } from "solid-js";

const isSoon = (plan: PlanView, text: string) =>
	plan.features.some((feature) => feature.text === text && feature.comingSoon);

/** What each plan includes, side by side. */
export function PlanCompare(props: {
	plans: PlanView[];
	rows: PlanPage["comparison"];
}) {
	return (
		<>
			<h2 class="plans__compare-title" id="compare-plans">
				Compare plans
			</h2>
			{/* Wide tables scroll in here, so the page never does. */}
			{/* biome-ignore lint/a11y/useSemanticElements: a named box to scroll, not a section of the page */}
			<div
				aria-labelledby="compare-plans"
				class="plan-compare"
				role="region"
				tabindex="0"
			>
				<table>
					<thead>
						<tr>
							<th scope="col">What's included</th>
							<For each={props.plans}>
								{(plan) => <th scope="col">{plan.name}</th>}
							</For>
						</tr>
					</thead>
					<tbody>
						<For each={props.rows}>
							{(row) => (
								<tr>
									<th scope="row">{row.text}</th>
									<For each={props.plans}>
										{(plan, index) => (
											<td>
												<Show
													when={row.included[index()]}
													fallback={
														<span aria-label="Not included" role="img">
															–
														</span>
													}
												>
													<Show
														when={isSoon(plan, row.text)}
														fallback={
															<span
																aria-label="Included"
																class="plan-compare__yes"
																role="img"
															>
																✓
															</span>
														}
													>
														<span class="plan__soon">Coming soon</span>
													</Show>
												</Show>
											</td>
										)}
									</For>
								</tr>
							)}
						</For>
					</tbody>
				</table>
			</div>
		</>
	);
}
