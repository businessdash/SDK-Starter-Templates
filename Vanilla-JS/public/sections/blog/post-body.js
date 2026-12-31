// [bd-file:blog]
import { el } from "/bd.js";
import { useProxyForms } from "/sections/contact-form.js";

/**
 * The post's text, with its forms where the author put them. `parts` come from
 * the server: HTML already rebuilt from an allowlist (`safePostHtml` in
 * lib/shop/blog.ts; don't pass other HTML), and forms. The source on each
 * submission is the post, so the lead says which one it came from.
 */
export function postBody(parts, slug) {
	return parts.map((part) => {
		if (part.kind === "form") return postForm(part, slug);
		const body = el("div", { class: "post__body" }, []);
		body.innerHTML = part.html;
		return body;
	});
}

function postForm(part, slug) {
	const place = el("div", { class: "post__form" }, [
		part.url ? el("a", { href: part.url }, [part.name]) : "",
	]);
	useProxyForms().then(
		() => {
			const form = el("bd-form", { slug: part.slug });
			form.submitOptions = { source: `blog:${slug}` };
			place.replaceChildren(form);
		},
		// The link stays when the form can't load.
		(err) => console.error("[bd] couldn't load the form", err),
	);
	return place;
}
