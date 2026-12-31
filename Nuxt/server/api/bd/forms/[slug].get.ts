/** GET /api/bd/forms/[slug]: a form's schema. The ones in blog posts load theirs with it. */
export default defineEventHandler(async (event) => {
	const bd = getBd();
	if (!bd) {
		throw createError({ statusCode: 503, statusMessage: "BD not configured." });
	}
	const slug = getRouterParam(event, "slug");
	if (!slug) {
		throw createError({ statusCode: 400, statusMessage: "slug required" });
	}
	try {
		return await bd.forms.schema(slug);
	} catch {
		throw createError({ statusCode: 404, statusMessage: "Form not found." });
	}
});
