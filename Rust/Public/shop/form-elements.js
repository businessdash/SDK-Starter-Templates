/**
 * A booking time in the visitor's own time zone. The server only knows UTC,
 * which is what shows without JavaScript.
 *
 * It draws in a shadow root, so a form that's redrawn around it (htmx's morph
 * swap) doesn't put the server's text back.
 */
class BdLocalTime extends HTMLElement {
	static observedAttributes = ["data-at"];

	connectedCallback() {
		this.#draw();
	}

	attributeChangedCallback() {
		this.#draw();
	}

	#draw() {
		const at = new Date(this.dataset.at ?? "");
		if (Number.isNaN(at.getTime())) return;
		const root = this.shadowRoot ?? this.attachShadow({ mode: "open" });
		root.textContent = at.toLocaleString(undefined, {
			weekday: "short",
			month: "short",
			day: "numeric",
			hour: "numeric",
			minute: "2-digit",
		});
	}
}

if (!customElements.get("bd-local-time")) customElements.define("bd-local-time", BdLocalTime);

// BD writes a booking's emails in the visitor's time zone.
document.addEventListener("htmx:configRequest", (event) => {
	const { parameters, path } = event.detail;
	if (path.startsWith("/forms/")) parameters._tz = Intl.DateTimeFormat().resolvedOptions().timeZone;
});

// Enter in the icon search looks for icons. Left alone, it would send the form.
document.addEventListener("keydown", (event) => {
	if (event.key === "Enter" && event.target.matches?.(".bd-iconselect__search")) event.preventDefault();
});
