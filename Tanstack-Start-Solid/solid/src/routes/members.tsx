// [bd-file:subscriptions]
import { createFileRoute, redirect } from "@tanstack/solid-router";

import { getMembersPage } from "../lib/members";

/** A page for customers with a plan. Its content is in src/lib/members.ts. */
export const Route = createFileRoute("/members")({
	loader: async () => {
		const page = await getMembersPage();
		if (!page.allowed) throw redirect({ href: page.href });
		return page;
	},
	head: () => ({ meta: [{ title: "Members" }] }),
	component: Members,
});

function Members() {
	const page = Route.useLoaderData();
	return (
		<main>
			<section class="bd-section bd-section--narrow">
				<div class="bd-section__lead">
					<h1 class="bd-section__title">{page().title}</h1>
				</div>
				<div class="bd-card members">
					<p>{page().body}</p>
					<p>
						You can see or cancel your plan in{" "}
						<a href="/my-account">your account</a>.
					</p>
				</div>
			</section>
		</main>
	);
}
