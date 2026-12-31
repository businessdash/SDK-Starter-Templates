// [bd-file:subscriptions]
import type { Metadata } from "next";
import Link from "next/link";
import { redirect } from "next/navigation";

import { BdFooter } from "@/app/_components/bd/Footer";
import { BdHeader } from "@/app/_components/bd/Header";
import { checkPaywall } from "@/server/lib/bd-portal";

export const metadata: Metadata = { title: "Members" };
export const dynamic = "force-dynamic";

/**
 * A page for customers with a plan. For one plan or unlock, put its key where
 * `null` is. Keep what's paid for in server components: what a "use client"
 * file says is in the site's JavaScript, where everyone can read it.
 */
export default async function MembersPage() {
	const access = await checkPaywall(null, "/members");
	if (!access.allowed) redirect(access.href);

	return (
		<>
			<BdHeader />
			<main className="bd-section bd-section--narrow">
				<div className="bd-section__lead">
					<h1 className="bd-section__title">Members</h1>
				</div>
				<p>
					Thank you for being a member. Only customers with a plan can see this
					page.
				</p>
				<p>
					You can see or cancel your plan in{" "}
					<Link href="/my-account">your account</Link>.
				</p>
			</main>
			<BdFooter />
		</>
	);
}
