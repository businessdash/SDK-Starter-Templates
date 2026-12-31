import { Link } from "../lib/router";
import { PageHead } from "./ui";

/** Any address the site doesn't have. The server answers every address with
 *  the same page, so search engines are told here not to list this one. */
export function NotFound() {
	return (
		<main className="page">
			<title>Page not found</title>
			<meta name="robots" content="noindex" />
			<PageHead
				title="Page not found"
				sub="The link may be out of date, or the page may have moved."
			/>
			<p>
				<Link to="/">Back to the home page</Link>
			</p>
		</main>
	);
}
