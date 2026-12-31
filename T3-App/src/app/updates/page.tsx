import type { Metadata } from "next";

import { BdFooter } from "@/app/_components/bd/Footer";
import { BdHeader } from "@/app/_components/bd/Header";
import { Updates } from "@/app/_components/bd/Updates";
import {
	type BundleUpdateItem,
	getBdBundle,
	getUpdatesFromBundle,
	SiteUnavailableError,
} from "@/server/lib/bd";

export const dynamic = "force-dynamic";
export const metadata: Metadata = {
	title: "Updates",
	description: "News from the business.",
};

/** The business's Google Business posts, the same feed the home page shows. */
export default async function UpdatesPage() {
	let items: BundleUpdateItem[] = [];
	let unavailable = false;
	try {
		items = getUpdatesFromBundle(await getBdBundle("home"));
	} catch (err) {
		if (!(err instanceof SiteUnavailableError)) throw err;
		unavailable = true;
	}

	return (
		<>
			<BdHeader />
			<main>
				{items.length > 0 ? (
					<Updates heading="h1" items={items} />
				) : (
					<section className="bd-section">
						<div className="bd-section__lead">
							<span className="bd-section__eyebrow">News</span>
							<h1 className="bd-section__title">Latest updates</h1>
						</div>
						<div className="bd-empty">
							{unavailable
								? "Temporarily unavailable. Please check back soon."
								: "No updates yet. Posts from your Google Business profile appear here."}
						</div>
					</section>
				)}
			</main>
			<BdFooter />
		</>
	);
}
