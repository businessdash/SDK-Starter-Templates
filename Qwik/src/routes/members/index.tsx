// [bd-file:subscriptions]
import { component$ } from "@builder.io/qwik";
import { type DocumentHead, routeLoader$ } from "@builder.io/qwik-city";

import { Footer } from "../../components/bd/Footer";
import { SiteHeader } from "../../components/bd/SiteHeader";
import { customerPaywall } from "../../lib/bd-portal";

/**
 * What this page shows. Put your own members-only content here rather than in
 * the component: the browser is only sent it once the check has passed. To ask
 * for one plan instead of any, name it in place of `null`.
 */
export const useMembersPage = routeLoader$(async ({ cookie, redirect }) => {
	const access = await customerPaywall(cookie, null, "/members");
	if (!access.allowed) throw redirect(302, access.href);
	return {
		title: "Members",
		body: "Thanks for being a customer. This page is only for customers with a plan.",
	};
});

/** A page for customers with a plan. */
export default component$(() => {
	const page = useMembersPage();
	return (
		<>
			<SiteHeader signedIn />
			<main>
				<section class="bd-section bd-section--narrow">
					<div class="bd-section__lead">
						<h1 class="bd-section__title">{page.value.title}</h1>
					</div>
					<div class="bd-card members">
						<p>{page.value.body}</p>
						<p>
							You can see or cancel your plan in{" "}
							<a href="/my-account">your account</a>.
						</p>
					</div>
				</section>
			</main>
			<Footer />
		</>
	);
});

export const head: DocumentHead = { title: "Members" };
