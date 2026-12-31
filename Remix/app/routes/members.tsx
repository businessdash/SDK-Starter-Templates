// [bd-file:subscriptions]
import { redirect } from "react-router";
import type {
	HeadersFunction,
	LoaderFunctionArgs,
	MetaFunction,
} from "react-router";
import { useLoaderData } from "react-router";

import { SiteHeader } from "~/components/SiteHeader";
import { checkPaywall } from "~/lib/bd-portal.server";

export const meta: MetaFunction = () => [{ title: "Members — Your Business" }];

export const headers: HeadersFunction = () => ({
	"Cache-Control": "private, no-store",
});

/**
 * A page for customers with a plan. For one plan or unlock, put its key where
 * `null` is. What's paid for is returned here, after the check: anything
 * written in the component is in the site's JavaScript, where everyone can
 * read it.
 */
export async function loader({ request }: LoaderFunctionArgs) {
	const access = await checkPaywall(request, null, "/members");
	if (!access.allowed) throw redirect(access.href);
	return {
		title: "Members",
		paragraphs: [
			"Thank you for being a member. Only customers with a plan can see this page.",
			"You can see or cancel your plan in your account.",
		],
	};
}

export default function MembersPage() {
	const { title, paragraphs } = useLoaderData<typeof loader>();
	return (
		<>
			<SiteHeader />
			<main>
				<section className="section">
					<h1 className="section__title">{title}</h1>
					{paragraphs.map((text) => (
						<p key={text}>{text}</p>
					))}
				</section>
			</main>
		</>
	);
}
