import { fail } from '@sveltejs/kit';
import { createBdApiClient } from '@businessdash/sdk';

import { BD_API_KEY, BD_SITE_ID, BD_PACKAGE_API_BASE_URL } from '$app/env/private';
import { PUBLIC_BD_SITE_ID, PUBLIC_BD_PACKAGE_API_BASE_URL } from '$app/env/public';
import { bd } from '#lib/server/bd.ts';
import { getCustomerSession } from '#lib/server/bd-portal.ts';

import type { Actions, PageServerLoad } from './$types';

import {
	TODOS_OBJECT_ID,
	TODO_IMAGES_OBJECT_ID,
	TODO_FORM_SLUG
} from '../../../bd.data-model.config';

/**
 * Todos — the relational custom-collections demo (`bd.data-model.config.ts`).
 *
 * READ (load): the SDK's documented custom-database read path —
 * `dataModel.listRecords({ object })` — for both collections, joined here.
 * Relations come back as LINKS (`relations.todo` on each image is
 * `[{ recordId, object }]`, not an embedded row), so the join is: list both
 * objects, then group images by the todo record they point at.
 *
 * WRITE (action): submitting the generated "Todo Form" (slug `todo-form`)
 * via `bd.forms.submit(...)` — forms are the SDK's documented create path
 * for custom collections; there is no direct row-write surface.
 *
 * Both tables use row-level security (`rlsPolicies` in the config): each
 * signed-in customer reads only their own todos, so the read goes out with
 * their session (`withSession`), and the form stamps them as the owner.
 * Signed-out visitors are asked to sign in. Needs `metadata:read_records` on
 * the secret key + the org's custom-objects entitlement.
 */

export type TodoImage = { url: string; alt: string | null; label: string | null };

export type TodoItem = {
	id: string;
	title: string;
	done: boolean;
	notes: string | null;
	createdAt: string;
	images: TodoImage[];
};

function normalizeBaseUrl(input: string): string {
	const next = input.trim().replace(/\/+$/, '');
	if (next.endsWith('/api/package/v1')) return next;
	return `${next}/api/package/v1`;
}

function getDataModel(sessionToken: string) {
	const apiKey = BD_API_KEY;
	const siteId = PUBLIC_BD_SITE_ID ?? BD_SITE_ID;
	const rawBaseUrl = PUBLIC_BD_PACKAGE_API_BASE_URL ?? BD_PACKAGE_API_BASE_URL;

	if (!apiKey || !siteId || !rawBaseUrl) return null;
	// Read AS the customer: without the session, the secret key would read
	// every customer's todos.
	return createBdApiClient({ apiKey, baseUrl: normalizeBaseUrl(rawBaseUrl) })
		.site(siteId)
		.dataModel.withSession(sessionToken);
}

function asOptionalText(value: unknown): string | null {
	return typeof value === 'string' && value.length > 0 ? value : null;
}

export const load: PageServerLoad = async ({ cookies }) => {
	const session = await getCustomerSession(cookies.get('bd_session')).catch(() => null);
	if (!session) {
		return {
			available: false as const,
			signedOut: true as const,
			reason: null,
			todos: [] as TodoItem[]
		};
	}
	const dataModel = getDataModel(session.token);
	if (!dataModel) {
		return {
			available: false as const,
			reason: "BD isn't configured — see .env.example.",
			todos: [] as TodoItem[]
		};
	}

	try {
		const [todosRes, imagesRes] = await Promise.all([
			dataModel.listRecords({ object: TODOS_OBJECT_ID, limit: 50 }),
			dataModel.listRecords({ object: TODO_IMAGES_OBJECT_ID, limit: 200 })
		]);
		if (!todosRes.available || !imagesRes.available) {
			return {
				available: false as const,
				reason:
					"Custom objects aren't available on this org's plan, or the model hasn't been promoted yet.",
				todos: [] as TodoItem[]
			};
		}

		// Group images by the todo each one's RELATION field links to.
		const imagesByTodo = new Map<string, TodoImage[]>();
		for (const record of imagesRes.records) {
			const url = record.fields['url'];
			if (typeof url !== 'string' || url.length === 0) continue;
			const image: TodoImage = {
				url,
				alt: asOptionalText(record.fields['alt']),
				label: asOptionalText(record.fields['label'])
			};
			for (const link of record.relations['todo'] ?? []) {
				const bucket = imagesByTodo.get(link.recordId) ?? [];
				bucket.push(image);
				imagesByTodo.set(link.recordId, bucket);
			}
		}

		return {
			available: true as const,
			reason: null,
			todos: todosRes.records.map((record): TodoItem => ({
				id: record.id,
				title: typeof record.fields['title'] === 'string' ? record.fields['title'] : '(untitled)',
				done: record.fields['done'] === true,
				notes: asOptionalText(record.fields['notes']),
				createdAt: String(record.createdAt),
				images: imagesByTodo.get(record.id) ?? []
			}))
		};
	} catch (err) {
		return {
			available: false as const,
			reason: err instanceof Error ? err.message : "Couldn't read todos.",
			todos: [] as TodoItem[]
		};
	}
};

export const actions: Actions = {
	/** Create a todo by submitting the generated "Todo Form". */
	default: async ({ request, cookies }) => {
		if (!bd) {
			return fail(503, { message: "BD isn't configured — see .env.example." });
		}
		const form = await request.formData();
		const title = String(form.get('title') ?? '').trim();
		const notes = String(form.get('notes') ?? '').trim();
		if (!title) {
			return fail(400, { message: 'Title is required.' });
		}
		// Keyed by each field's output key — `validateFormSubmission` accepts
		// output keys (preferred) or legacy field ids.
		// The signed-in customer owns the new todo (row-level security).
		const result = await bd.forms.submit(
			TODO_FORM_SLUG,
			{ title, ...(notes ? { notes } : {}) },
			{ sessionToken: cookies.get('bd_session') }
		);

		if (!result.ok) {
			return fail(result.status >= 400 ? result.status : 400, {
				message:
					result.reason === 'not_found'
						? 'Couldn\'t add that todo — is the generated "Todo Form" Live?'
						: result.message
			});
		}
		return { added: true as const };
	}
};
