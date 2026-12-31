import { createAuthHandler } from "@businessdash/sdk";
import { createFileRoute } from "@tanstack/solid-router";

/**
 * BD customer-auth handler (catch-all) for the org bound to BD_API_KEY.
 * Behind the sign-in screen on /my-account (`<BdSignIn>`): `customer/*`
 * (password, emailed codes) and `customer/oauth/*` ("Continue with Google /
 * Apple / GitHub / Discord"), all WorkOS underneath through BD. It sets the
 * `bd_session` httpOnly cookie on this domain; `me` and `sign-out` round it
 * out.
 *
 * Mounted as a splat server route so it serves every sub-route under
 * `/api/bd-auth/*`. The SDK's handler is framework-agnostic — each
 * method is `(request: Request) => Promise<Response>`, so we hand it the
 * incoming `request` and return its `Response` directly.
 *
 * Needs BD_API_KEY + BD_PACKAGE_API_BASE_URL; when unset, the route 503s
 * so the rest of the site keeps rendering. BD_AUTH_CALLBACK_URL is only
 * for the older hosted page (`sign-in` / `sign-up` redirects).
 * When set, prove its host once in Business Dash → Developer & API keys → Sign-in.
 */

function normalizeBaseUrl(input: string): string {
	const next = input.trim().replace(/\/+$/, "");
	if (next.endsWith("/api/package/v1")) return next;
	return `${next}/api/package/v1`;
}

const rawBaseUrl =
	process.env.VITE_BD_PACKAGE_API_BASE_URL ??
	process.env.BD_PACKAGE_API_BASE_URL ??
	"";
const apiKey = process.env.BD_API_KEY ?? "";
const callbackUrl = process.env.BD_AUTH_CALLBACK_URL ?? "";

const handler =
	rawBaseUrl && apiKey
		? createAuthHandler({
				baseUrl: normalizeBaseUrl(rawBaseUrl),
				apiKey,
				// For the logo in the header (`branding`).
				siteId: process.env.VITE_BD_SITE_ID ?? process.env.BD_SITE_ID,
				...(callbackUrl ? { callbackUrl } : {}),
				basePath: "/api/bd-auth",
				defaultReturnTo: "/my-account",
				signOutReturnTo: "/",
				// BD_OAUTH_PROVIDERS: the "Continue with …" buttons (google,apple,discord).
				// Unset or empty: email and password only.
				oauthProviders: process.env.BD_OAUTH_PROVIDERS ?? "",
				cookieName: "bd_session",
			})
		: null;

function unconfigured(): Response {
	return new Response(
		JSON.stringify({ ok: false, reason: "BD auth not configured" }),
		{ status: 503, headers: { "Content-Type": "application/json" } },
	);
}

export const Route = createFileRoute("/api/bd-auth/$")({
	server: {
		handlers: {
			GET: ({ request }) => (handler ? handler.GET(request) : unconfigured()),
			POST: ({ request }) => (handler ? handler.POST(request) : unconfigured()),
		},
	},
});
