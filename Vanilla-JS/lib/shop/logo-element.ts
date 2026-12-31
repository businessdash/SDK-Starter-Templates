/**
 * `<bd-logo>`: your logo from the Business Dash dashboard, in place of what's
 * inside. It's kept in the browser and current with the dashboard, so a new
 * one shows with no deploy.
 *
 *   <bd-logo kind="company">Your Business</bd-logo>
 *
 * `kind` is `app` (the square one), `company` or `website`. The logos come
 * from this server at /api/bd-auth/branding, which needs BD_SITE_ID.
 */
import { type BdLogoController, isBdLogoKind } from "@businessdash/sdk/logo";
import { mountBdLogo } from "@businessdash/sdk/vanilla";
import { define } from "./bd-dom";

class Logo extends HTMLElement {
	#logo: BdLogoController | null = null;

	connectedCallback(): void {
		const kind = this.getAttribute("kind");
		this.#logo = mountBdLogo(this, { kind: isBdLogoKind(kind) ? kind : "company" });
	}
	disconnectedCallback(): void {
		this.#logo?.destroy();
		this.#logo = null;
	}
}

define("bd-logo", Logo);
