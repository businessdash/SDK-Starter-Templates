import type { APIRoute } from "astro";

import { bd } from "../../../../lib/bd";

export const prerender = false;

/**
 * GET /api/bd/forms/[slug]
 *
 * Returns the form schema for the `<BdForm>` React island (see
 * `src/components/ContactForm.tsx`) to render against. Server-only — the SDK
 * uses the secret key here, never the browser.
 */
export const GET: APIRoute = async ({ params }) => {
	if (!bd) {
		return Response.json(
			{ error: "BD not configured. See .env.example." },
			{ status: 503 },
		);
	}
	const slug = params.slug;
	if (!slug) {
		return Response.json({ error: "slug required" }, { status: 400 });
	}
	try {
		return Response.json(await bd.forms.schema(slug));
	} catch (err) {
		const message = err instanceof Error ? err.message : "Couldn't load form.";
		return Response.json({ error: message }, { status: 502 });
	}
};

/**
 * POST /api/bd/forms/[slug]
 *
 * Forwards a form submission to `bd.forms.submit(slug, data, ...)`.
 * The SDK runs `validateFormSubmission` against the live schema so
 * a missing required field returns a 400 from this route — no DB
 * write happens.
 */
export const POST: APIRoute = async ({ params, request, cookies }) => {
	if (!bd) {
		return Response.json(
			{ error: "BD not configured. See .env.example." },
			{ status: 503 },
		);
	}
	const slug = params.slug;
	if (!slug) {
		return Response.json({ error: "slug required" }, { status: 400 });
	}
	try {
		const body = (await request.json()) as {
			data: Record<string, unknown>;
			submitterEmail?: string;
			submitterName?: string;
			dryRun?: boolean;
			source?: string;
			referrer?: string;
			metadata?: Record<string, unknown>;
		};
		const result = await bd.forms.submit(slug, body.data, {
			submitterEmail: body.submitterEmail,
			submitterName: body.submitterName,
			// The signed-in customer, if any: rows this form adds to a table with
			// an owner policy (the todos) become theirs.
			sessionToken: cookies.get("bd_session")?.value,
			dryRun: body.dryRun,
			source: body.source,
			referrer: body.referrer,
			metadata: body.metadata,
		});
		return Response.json(result);
	} catch (err) {
		const message = err instanceof Error ? err.message : "Couldn't submit.";
		return Response.json({ error: message }, { status: 400 });
	}
};
