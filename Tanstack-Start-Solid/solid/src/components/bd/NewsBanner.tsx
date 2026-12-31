import { createSignal, For, Show } from "solid-js";

import type { BundleBanner } from "../../lib/bd";

/**
 * Dismissible announcement bar fed by `bundle.banner` (multi-message,
 * schedule-aware on the server). Renders nothing when there's no enabled
 * banner. Dismissal is client-side only (a signal); persisting it across
 * loads is left to the consumer.
 */
export function NewsBanner(props: { banner: BundleBanner | null }) {
	const [dismissed, setDismissed] = createSignal(false);

	return (
		<Show when={props.banner && !dismissed()}>
			<For each={props.banner?.messages ?? []}>
				{(msg) => (
					<div
						style={`background: ${
							msg.urgent ? "var(--danger)" : "var(--accent)"
						}; color: var(--on-accent); padding: 0.6rem 1.25rem; display: flex; align-items: center; justify-content: center; gap: 1rem; font-size: 0.9rem; font-weight: 600;`}
					>
						<span>{msg.text}</span>
						<Show when={msg.linkUrl && msg.buttonText}>
							<a
								href={msg.linkUrl}
								target={msg.openInNewTab ? "_blank" : undefined}
								rel={msg.openInNewTab ? "noreferrer" : undefined}
								style="display: inline-flex; align-items: center; min-height: 2.75rem; color: inherit; text-decoration: underline; font-weight: 700;"
							>
								{msg.buttonText}
							</a>
						</Show>
						<button
							type="button"
							aria-label="Dismiss"
							onClick={() => setDismissed(true)}
							style="background: transparent; border: none; color: inherit; font-size: 1.1rem; line-height: 1; min-width: 2.75rem; min-height: 2.75rem;"
						>
							×
						</button>
					</div>
				)}
			</For>
		</Show>
	);
}
