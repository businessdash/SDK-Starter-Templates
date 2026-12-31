// [bd-file:subscriptions]
import { planPage } from "@businessdash/sdk/plans";
import { useState } from "react";
import { PlanList } from "../components/plans/PlanList";
import { StoreNav } from "../components/StoreNav";
import { bd } from "../lib/bd";
import { useSearchParams } from "../lib/route";
import { Link } from "../lib/router";
import { PageHead } from "./ui";
import { useApi } from "./use-api";

/** The plans page, under the store bar. `?billing=year` shows yearly prices. */
export function Subscriptions() {
	return (
		<>
			<StoreNav />
			<SubscriptionsBody />
		</>
	);
}

function SubscriptionsBody() {
	const { data, error, loading } = useApi(() => bd.subscriptions.list());
	const params = useSearchParams();
	const [busyId, setBusyId] = useState<string | null>(null);
	const [failed, setFailed] = useState(false);
	const page = data
		? planPage(data.items, { period: params.get("billing"), locale: "en-US" })
		: null;

	// The server answers with the checkout page, or with sign-in and back here.
	const choose = async (planId: string, priceId: string) => {
		setBusyId(priceId);
		setFailed(false);
		try {
			const { url } = await bd.subscriptions.checkout({ planId, priceId, billing: page?.period });
			window.location.assign(url);
		} catch {
			setFailed(true);
			setBusyId(null);
		}
	};

	return (
		<main className="page">
			<PageHead title="Plans" sub="Pick the plan that suits you. You can cancel from your account." />
			{params.has("session_id") ? (
				<p className="bd-plans__note" role="status">
					Thank you. Your plan is in <Link to="/my-account">your account</Link>.
				</p>
			) : null}
			{failed ? (
				<p className="bd-plans__note bd-plans__note--error" role="alert">
					We couldn't open the checkout. Please try again.
				</p>
			) : null}
			{loading ? <p className="muted">Loading…</p> : null}
			{error ? (
				<p className="bd-plans__note bd-plans__note--error" role="alert">
					We couldn't load the plans just now. Please try again in a minute.
				</p>
			) : null}
			{page && page.periods.length > 0 ? (
				<nav aria-label="Billing" className="bd-plans__switch">
					{page.periods.map((period) => (
						<Link
							aria-current={period.selected ? "true" : undefined}
							keepScroll
							key={period.id}
							to={`/subscriptions?billing=${period.id}`}
						>
							{period.label}
						</Link>
					))}
				</nav>
			) : null}
			{page ? (
				<PlanList
					buy={(plan, price, label) => (
						<button
							className="bd-btn"
							disabled={busyId !== null}
							onClick={() => choose(plan.id, price.id)}
							type="button"
						>
							{busyId === price.id ? "One moment…" : label}
						</button>
					)}
					page={page}
				/>
			) : null}
		</main>
	);
}
