/**
 * Gives every `<bd-form>` on the page its client: this site's own
 * `/api/bd/forms/[slug]`, so the key stays on the server. Import it before
 * creating a `<bd-form>`, which shows an error if it finds no client.
 */
import { setBdFormClient } from "@businessdash/sdk/element";
import type { FormSchema, FormSubmitResult } from "@businessdash/sdk";

// Same-origin proxy → /api/bd/forms/[slug]; the bearer key stays server-side.
setBdFormClient({
	forms: {
		async schema(slug: string): Promise<FormSchema> {
			const res = await fetch(`/api/bd/forms/${encodeURIComponent(slug)}`);
			if (!res.ok) throw new Error(`Failed to load form (${res.status}).`);
			return (await res.json()) as FormSchema;
		},
		async submit(
			slug: string,
			data: Record<string, unknown>,
			opts?: { submitterEmail?: string; submitterName?: string; source?: string },
		): Promise<FormSubmitResult> {
			const res = await fetch(`/api/bd/forms/${encodeURIComponent(slug)}`, {
				method: "POST",
				headers: { "Content-Type": "application/json" },
				body: JSON.stringify({
					data,
					submitterEmail: opts?.submitterEmail,
					submitterName: opts?.submitterName,
					source: opts?.source,
				}),
			});
			// A FormSubmitResult, or `{ error }` when the proxy itself failed.
			const body = (await res.json().catch(() => null)) as {
				ok?: unknown;
				error?: string;
			} | null;
			if (body && typeof body.ok === "boolean") return body as FormSubmitResult;
			if (res.ok) {
				return { ok: true, status: res.status } as FormSubmitResult;
			}
			return {
				ok: false,
				status: res.status,
				reason: "server_error",
				message: body?.error ?? `Submission failed (${res.status}).`,
			} as FormSubmitResult;
		},
	},
});
