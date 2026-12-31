// [bd-file:subscriptions]
import { useEffect } from "react";
import { bd } from "../lib/bd";
import { PageHead } from "./ui";
import { useApi } from "./use-api";

/**
 * A page for customers with a plan. What it says comes from the server
 * (`GET /api/bd/members` in server.ts), which only sends it to them: anything
 * written in this file is in the site's JavaScript, where everyone can read it.
 */
export function Members() {
	const { data, error } = useApi(() => bd.members.get());
	const elsewhere = data && !data.allowed ? data.href : null;
	useEffect(() => {
		if (elsewhere) window.location.replace(elsewhere);
	}, [elsewhere]);

	return (
		<main className="page">
			{error ? (
				<p className="bd-plans__note bd-plans__note--error" role="alert">
					We couldn't open this page just now. Please try again in a minute.
				</p>
			) : null}
			{data?.allowed ? (
				<>
					<PageHead title={data.title} />
					{data.paragraphs.map((text) => (
						<p key={text}>{text}</p>
					))}
				</>
			) : null}
			{!data && !error ? <p className="muted">Loading…</p> : null}
		</main>
	);
}
