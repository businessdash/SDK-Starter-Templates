// [bd-file:subscriptions]
"use client";

import { usePaywall } from "@businessdash/sdk/react";
import Link from "next/link";

/**
 * The way into the members page, or to the plans. `usePaywall` keeps one answer
 * for the whole site, so moving between pages doesn't ask again, and somebody
 * back from paying in another tab sees it change. `hasPlan` stands in until it
 * answers. This only draws a link: the server still checks who gets the page.
 */
export function MembersLink({ hasPlan }: { hasPlan: boolean }) {
	const access = usePaywall();
	const open =
		access && access.reason !== "unavailable" ? access.allowed : hasPlan;
	return open ? (
		<Link className="bd-btn" href="/members">
			Members page
		</Link>
	) : (
		<Link className="bd-btn" href="/store/subscriptions">
			See plans
		</Link>
	);
}
