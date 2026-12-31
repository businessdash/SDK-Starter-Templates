// [bd-file:subscriptions]
import { planPage } from "@businessdash/sdk/plans";
import type { Metadata } from "next";
import Link from "next/link";

import { subscribeAction } from "@/app/_actions/plans";
import { PlanList } from "@/app/_components/bd/plans/PlanList";
import { listStorePlans } from "@/server/lib/bd-store";

export const metadata: Metadata = { title: "Plans" };
export const dynamic = "force-dynamic";

/** The plans page. `?billing=year` shows yearly prices. */
export default async function PlansPage({
	searchParams,
}: {
	searchParams: Promise<{ billing?: string | string[]; error?: string }>;
}) {
	const { billing, error } = await searchParams;
	const plans = await listStorePlans();
	const page = plans
		? planPage(plans, { period: [billing].flat()[0], locale: "en-US" })
		: null;

	return (
		<div>
			<div className="bd-section__lead">
				<h1 className="bd-section__title">Plans</h1>
				<p className="bd-section__sub">
					Pick the plan that suits you. You can cancel from your account.
				</p>
			</div>
			{error === "checkout" ? (
				<p className="bd-plans__note bd-plans__note--error" role="alert">
					We couldn&apos;t open the checkout. Please try again.
				</p>
			) : null}
			{!page ? (
				<p className="bd-plans__note bd-plans__note--error" role="alert">
					We couldn&apos;t load the plans just now. Please try again in a
					minute.
				</p>
			) : null}
			{page && page.periods.length > 0 ? (
				<nav aria-label="Billing" className="bd-plans__switch">
					{page.periods.map((period) => (
						<Link
							aria-current={period.selected ? "true" : undefined}
							href={`/store/subscriptions?billing=${period.id}`}
							key={period.id}
							scroll={false}
						>
							{period.label}
						</Link>
					))}
				</nav>
			) : null}
			{page ? (
				<PlanList
					buy={(plan, price, label) => (
						<form action={subscribeAction}>
							<input name="planId" type="hidden" value={plan.id} />
							<input name="priceId" type="hidden" value={price.id} />
							<input name="billing" type="hidden" value={page.period} />
							<button className="bd-btn" type="submit">
								{label}
							</button>
						</form>
					)}
					page={page}
				/>
			) : null}
		</div>
	);
}
