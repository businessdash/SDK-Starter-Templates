/**
 * The booking pages' time zone. The first visit shows UTC, since only the
 * browser knows better: this asks for the page again in its own zone, once.
 * The server keeps the choice in a cookie after that.
 */
class BdTimeZone extends HTMLElement {
	connectedCallback() {
		const here = Intl.DateTimeFormat().resolvedOptions().timeZone;
		const address = new URL(location.href);
		if (!this.hasAttribute("data-guessed") || address.searchParams.has("tz") || !here) return;
		if (here === this.querySelector("select")?.value) return;
		address.searchParams.set("tz", here);
		location.replace(address);
	}
}

if (!customElements.get("bd-time-zone")) customElements.define("bd-time-zone", BdTimeZone);
