// https://nuxt.com/docs/api/configuration/nuxt-config
import tailwindcss from "@tailwindcss/vite"; // [bd-line:tailwind]

export default defineNuxtConfig({
	compatibilityDate: "2025-07-15",
	devtools: { enabled: true },
	/**
	 * Global stylesheets. `bd-tokens.css` is the site's own theme; the SDK's
	 * `bd-forms.css` styles the `<BdForm>` internals the tokens can't reach —
	 * the file-upload box, the multi-step progress header (steps + bar), and the
	 * availability/choice chips. Those are unstyled without it. The SDK omits the
	 * form container background on purpose (it's transparent) so the template owns
	 * the surface; don't add one in the SDK layer.
	 */
	css: [
		"~/assets/css/bd-tokens.css",
		"@businessdash/sdk/bd-forms.css",
		// [bd:store]
		"~/assets/css/bd-shop.css",
		// [/bd:store]
		// [bd:subscriptions]
		"~/assets/css/bd-plans.css",
		// [/bd:subscriptions]
		// [bd:blog]
		"~/assets/css/bd-blog.css",
		// [/bd:blog]
		"~/assets/css/bd-reviews.css",
		"~/assets/css/tailwind.css", // [bd-line:tailwind]
	],
	/**
	 * `@businessdash/sdk/vue` ships its `<BdForm>` binding as raw source (a `.vue`
	 * SFC + `.ts`), so Nuxt must run it through its own Vue/Vite pipeline rather
	 * than treating it as a pre-built node_modules dependency. `build.transpile`
	 * is what makes Nuxt compile the SFC; `optimizeDeps.exclude` keeps Vite's
	 * dep-pre-bundler from grabbing the `.vue` before `@vitejs/plugin-vue` does.
	 */
	build: { transpile: ["@businessdash/sdk"] },
	vite: {
		plugins: [tailwindcss()], // [bd-line:tailwind]
		optimizeDeps: { exclude: ["@businessdash/sdk"] },
	},
	/**
	 * BD env, consolidated here — the one idiomatic place Nuxt centralizes
	 * env, so the whole app reads it through `useRuntimeConfig()`. Each key
	 * prefers the canonical name shipped in `.env.example` (matching the T3
	 * starter + the SDK) and falls back to this starter's original `NUXT_*`
	 * name, so existing `.env` files keep working. The `??` chains capture the
	 * value from `.env` when the config loads; the `NUXT_*` twins additionally
	 * override at runtime (Nitro's built-in `runtimeConfig` env mapping).
	 * Server-only keys stay OUT of `public`, so the bearer key + secrets never
	 * reach the client bundle.
	 */
	runtimeConfig: {
		// Secret API key (`bd_…`) — server-only, never exposed to the browser.
		bdApiKey: process.env.BD_API_KEY ?? process.env.NUXT_BD_API_KEY ?? "",
		bdSiteId:
			process.env.NUXT_PUBLIC_BD_SITE_ID ??
			process.env.NUXT_BD_SITE_ID ??
			"",
		bdPackageApiBaseUrl:
			process.env.NUXT_PUBLIC_BD_PACKAGE_API_BASE_URL ??
			process.env.NUXT_BD_PACKAGE_API_BASE_URL ??
			"https://businessdash.us",
		// HMAC secret (`whsec_…`) for the revalidate webhook — server-only.
		bdRevalidationSecret:
			process.env.BD_REVALIDATION_SECRET ??
			process.env.NUXT_BD_REVALIDATION_SECRET ??
			"",
		// Public, fully-qualified URL of the auth handler's /callback route.
		// Required for sign-in / sign-up / customer portal.
		bdAuthCallbackUrl:
			process.env.BD_AUTH_CALLBACK_URL ??
			process.env.NUXT_BD_AUTH_CALLBACK_URL ??
			"",
		// The sign-in screen's "Continue with …" buttons: google,apple,discord.
		// Empty: email and password only. Server-only, like the key.
		bdOauthProviders:
			process.env.BD_OAUTH_PROVIDERS ??
			process.env.NUXT_BD_OAUTH_PROVIDERS ??
			"",
		/**
		 * Browser-exposed config. Unlike the keys above, `public.*` IS inlined into
		 * the client bundle — so only ever put browser-SAFE values here. The
		 * publishable token (`pk_…`) is origin-locked + rate-limited and scoped to
		 * `followers:self`, so it's safe to ship: it powers the newsletter Subscribe
		 * widget (followers) and the visitor analytics tracker (`app/app.vue`).
		 */
		public: {
			bdPublicKey:
				process.env.NUXT_PUBLIC_BD_PK ??
				process.env.NUXT_PUBLIC_BD_PUBLIC_KEY ??
				"",
			bdSiteId:
				process.env.NUXT_PUBLIC_BD_SITE_ID ??
				process.env.NUXT_PUBLIC_BD_SITE_ID ??
				"",
			bdPackageApiBaseUrl:
				process.env.NUXT_PUBLIC_BD_PACKAGE_API_BASE_URL ??
				process.env.NUXT_PUBLIC_BD_PACKAGE_API_BASE_URL ??
				"https://businessdash.us",
		},
	},
});
