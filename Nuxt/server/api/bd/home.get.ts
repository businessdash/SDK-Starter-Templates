/**
 * GET /api/bd/home
 *
 * Aggregates every static surface the home page renders into one
 * round-trip. Called from `app/pages/index.vue` via `useFetch`,
 * which runs server-side during SSR and hydrates the resulting
 * payload — no re-fetch on the client.
 */

export type HeroData = {
	title: string;
	tagline: string;
	ctaLabel: string;
	ctaHref: string;
};

export type Service = {
	id: string;
	title: string;
	description: string;
	basePrice?: number;
	priceType?: string;
};

export type GalleryItem = {
	id: string;
	src?: string | null;
	title?: string | null;
	category?: string | null;
	blurDataURL?: string | null;
};

export type EventType = {
	id: string;
	name: string;
	slug: string;
	durationMinutes: number;
};

export type BlogPost = {
	id: string;
	slug: string;
	title: string;
	excerpt?: string | null;
	publishedAt?: string | null;
};

// Use the SDK's own form types so the prefetched schema flows straight into
// <BdForm> (which renders the full nested tree, not just these flat fields).
// `FormSchema` is the full published shape (settings, orgIcon, nested fields);
// `FormFieldDef` is the flat per-field view, re-exported as `FieldDef` for the
// existing local references.
import type { FormSchema } from "@businessdash/sdk/forms";
export type { FormFieldDef as FieldDef, FormSchema } from "@businessdash/sdk/forms";

/**
 * News banner (`bundle.banner`) — a multi-message, schedule-aware
 * announcement bar. At 0.9.5 the SDK ships it as an untyped passthrough,
 * so we mirror the contract locally and read it defensively (same
 * pattern DGP uses in `getBannerFromBundle`).
 */
export type BannerMessage = {
	id: string;
	text: string;
	linkUrl?: string | null;
	buttonText?: string | null;
	openInNewTab?: boolean;
	urgent?: boolean;
};

/** Updates feed (`bundle.updates`) — Google-Business-style posts. */
export type UpdateItem = {
	id: string;
	title?: string | null;
	body: string;
	link?: string | null;
	imageUrl?: string | null;
	postedAt?: string | null;
};

/** Minimal company profile for JSON-LD (resolved from the bundle). */
export type CompanyInfo = {
	name?: string | null;
	phone?: string | null;
	email?: string | null;
	city?: string | null;
};

export type HomeData = {
	hero: HeroData;
	about: string;
	aboutHeading?: string;
	servicesHeading?: string;
	services: Service[];
	gallery: GalleryItem[];
	// [bd:booking]
	eventTypes: EventType[];
	// [/bd:booking]
	// [bd:blog]
	blogPosts: BlogPost[];
	// [/bd:blog]
	formSchema: FormSchema;
	formSlug: string;
	banner: BannerMessage[];
	updates: UpdateItem[];
	company: CompanyInfo;
};

// [bd:!booking]
/** Without booking, the hero's button goes to the contact form. */
const CONTACT_CTA = {
	tagline: "Tell us what you need. We'll handle the rest.",
	ctaLabel: "Get in touch",
	ctaHref: "#contact",
};
// [/bd:!booking]

const HERO_DEFAULTS: HeroData = {
	// [bd:!booking]
	...CONTACT_CTA,
	// [/bd:!booking]
	title: "Service that shows up — on time.",
	// [bd:booking]
	tagline: "Book in 60 seconds. We'll handle the rest.",
	ctaLabel: "Book a consult",
	ctaHref: "#booking",
	// [/bd:booking]
};

const ABOUT_FALLBACK =
	"We're a small team that takes pride in being available. Real schedule, real reviews, real follow-up — no automated runaround. Book a slot below or send us a note and we'll get right back to you.";

const SERVICES_FALLBACK: Service[] = [
	{
		id: "f1",
		title: "Standard Service Call",
		description: "Initial visit, diagnosis, and a written estimate.",
		basePrice: 95,
		priceType: "flat",
	},
	{
		id: "f2",
		title: "Tune-up + Inspection",
		description: "Annual maintenance with a 14-point checklist.",
		basePrice: 149,
		priceType: "flat",
	},
	{
		id: "f3",
		title: "Emergency Visit",
		description: "Same-day arrival for urgent issues.",
		basePrice: 225,
		priceType: "starting",
	},
];

const FORM_SLUG = "general-inquiry";

const FORM_FALLBACK: FormSchema = {
	id: "fallback",
	slug: FORM_SLUG,
	title: "Get in touch",
	description: "We'll get back within one business day.",
	fields: [
		{ id: "name", label: "Name", type: "text", required: true },
		{ id: "email", label: "Email", type: "email", required: true },
		{ id: "message", label: "Message", type: "textarea", required: true },
	],
};

const GALLERY_FIELDS = ["id", "src", "title", "category", "blurDataURL"] as const;

export default defineEventHandler(async (): Promise<HomeData> => {
	const bd = getBd();
	if (!bd) {
		return {
			hero: HERO_DEFAULTS,
			about: ABOUT_FALLBACK,
			services: SERVICES_FALLBACK,
			gallery: [],
			// [bd:booking]
			eventTypes: [],
			// [/bd:booking]
			// [bd:blog]
			blogPosts: [],
			// [/bd:blog]
			formSchema: FORM_FALLBACK,
			formSlug: FORM_SLUG,
			banner: [],
			updates: [],
			company: {},
		};
	}

	// Started together with the calls below, so the page waits for the slowest.
	// [bd:booking]
	const eventTypesCall = bd.scheduling
		.listEventTypes()
		.catch(() => []) as Promise<EventType[]>;
	// [/bd:booking]
	// [bd:blog]
	const blogCall = bd.blog
		.listPosts({ limit: 6 })
		.then((page): BlogPost[] => page.items)
		.catch((): BlogPost[] => []);
	// [/bd:blog]
	const [bundle, gallery, formSchema] = await Promise.all([
		bd.marketing
			.getPageBundle({ pageKey: "home", locale: "en" })
			.catch(() => null),
		bd.gallery
			.list({ limit: 12, fields: GALLERY_FIELDS })
			.catch(() => []) as Promise<GalleryItem[]>,
		bd.forms.schema(FORM_SLUG).catch(() => FORM_FALLBACK),
	]);

	function readSection(name: string): Record<string, unknown> | null {
		const raw = (bundle as { sections?: Record<string, unknown> })?.sections?.[
			name
		];
		if (
			raw &&
			typeof raw === "object" &&
			"ok" in raw &&
			(raw as { ok: boolean }).ok
		) {
			return (raw as unknown as { data: Record<string, unknown> }).data;
		}
		return null;
	}

	const heroSection = readSection("hero");
	const aboutSection = readSection("about");
	const servicesSection = readSection("services");
	const companySection = readSection("companyInfo");

	// `bundle.banner` / `bundle.updates` are untyped passthroughs at 0.9.5;
	// read them defensively, exactly like DGP's getBannerFromBundle/getUpdatesFromBundle.
	const rawBanner = (bundle as { banner?: { enabled?: boolean; messages?: unknown[] } } | null)
		?.banner;
	const banner: BannerMessage[] =
		rawBanner?.enabled && Array.isArray(rawBanner.messages)
			? (rawBanner.messages as Record<string, unknown>[])
					.filter((m) => m && m.enabled !== false && typeof m.text === "string")
					.map((m) => ({
						id: String(m.id ?? ""),
						text: String(m.text ?? ""),
						linkUrl: (m.linkUrl as string) ?? null,
						buttonText: (m.buttonText as string) ?? null,
						openInNewTab: m.openInNewTab === true,
						urgent: m.urgent === true,
					}))
			: [];

	const rawUpdates = (bundle as { updates?: { items?: unknown[] } } | null)?.updates;
	const updates: UpdateItem[] = Array.isArray(rawUpdates?.items)
		? (rawUpdates.items as Record<string, unknown>[]).map((u) => ({
				id: String(u.id ?? ""),
				title: (u.title as string) ?? null,
				body: String(u.body ?? ""),
				link: (u.link as string) ?? null,
				imageUrl: (u.imageUrl as string) ?? null,
				postedAt: (u.postedAt as string) ?? null,
			}))
		: [];

	// Company profile for JSON-LD. Prefer the native `bundle.company.profile`,
	// then the editable `companyInfo` section, so SEO works either way.
	const companyProfile = (
		bundle as { company?: { profile?: Record<string, unknown> | null } } | null
	)?.company?.profile;
	const company: CompanyInfo = {
		name:
			(companyProfile?.name as string) ??
			(companySection?.name as string) ??
			null,
		phone:
			(companyProfile?.phone as string) ??
			(companySection?.phone as string) ??
			null,
		email:
			(companyProfile?.email as string) ??
			(companySection?.email as string) ??
			null,
		city:
			(companyProfile?.city as string) ??
			(companySection?.city as string) ??
			null,
	};

	return {
		hero: {
			title: (heroSection?.headline as string) ?? HERO_DEFAULTS.title,
			tagline: (heroSection?.subheadline as string) ?? HERO_DEFAULTS.tagline,
			ctaLabel: (heroSection?.ctaText as string) ?? HERO_DEFAULTS.ctaLabel,
			ctaHref: (heroSection?.ctaLink as string) ?? HERO_DEFAULTS.ctaHref,
		},
		about:
			typeof aboutSection?.body === "string"
				? aboutSection.body
				: ABOUT_FALLBACK,
		aboutHeading: aboutSection?.heading as string | undefined,
		servicesHeading: servicesSection?.heading as string | undefined,
		services:
			Array.isArray(servicesSection?.items) && servicesSection.items.length > 0
				? (servicesSection.items as { type: string; description: string }[]).map(
						(item, index): Service => ({
							id: `service-${index}`,
							title: item.type,
							description: item.description,
						}),
					)
				: SERVICES_FALLBACK,
		gallery,
		// [bd:booking]
		eventTypes: await eventTypesCall,
		// [/bd:booking]
		// [bd:blog]
		blogPosts: await blogCall,
		// [/bd:blog]
		formSchema,
		formSlug: FORM_SLUG,
		banner,
		updates,
		company,
	};
});
