import { bd, el } from "../bd.js";

// [bd:!booking]
/** Without booking, the hero's button goes to the contact form. */
const CONTACT_CTA = {
	tagline: "Tell us what you need. We'll handle the rest.",
	ctaLabel: "Get in touch",
	ctaHref: "#contact",
};
// [/bd:!booking]

/**
 * Renders the hero into `target`. Reads the marketing bundle's
 * `hero` section if BD is configured; otherwise the local defaults
 * keep the page looking real.
 *
 * @param {HTMLElement} target
 */
export async function renderHero(target) {
	const defaults = {
		title: "Service that shows up — on time.",
		// [bd:!booking]
		...CONTACT_CTA,
		// [/bd:!booking]
		// [bd:booking]
		tagline: "Book in 60 seconds. We'll handle the rest.",
		ctaLabel: "Book a consult",
		ctaHref: "#booking",
		// [/bd:booking]
	};

	function paint(data) {
		target.replaceChildren(
			el("span", { class: "bd-badge" }, ["Open · Mon–Sat"]),
			el("h1", { class: "hero__title" }, [data.title]),
			el("p", { class: "hero__sub" }, [data.tagline]),
			el("a", { class: "bd-btn", href: data.ctaHref }, [data.ctaLabel]),
		);
	}

	paint(defaults);

	try {
		const bundle = await bd.marketing.getPageBundle({ pageKey: "home" });
		const raw = bundle?.sections?.hero;
		if (raw?.ok && raw.data) {
			paint({
				title: raw.data.headline ?? defaults.title,
				tagline: raw.data.subheadline ?? defaults.tagline,
				ctaLabel: raw.data.ctaText ?? defaults.ctaLabel,
				ctaHref: raw.data.ctaLink ?? defaults.ctaHref,
			});
		}
	} catch {
		// stay on defaults
	}
}
