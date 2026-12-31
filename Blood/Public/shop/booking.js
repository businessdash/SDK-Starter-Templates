/**
 * Tells the server which time zone this browser is in, so /book can sort open
 * times into the visitor's own days. The first visit loads once more with the
 * right days; without JavaScript the page has a menu instead.
 */
const zone = Intl.DateTimeFormat().resolvedOptions().timeZone;
const line = `bd_tz=${encodeURIComponent(zone)}`;

if (zone && !document.cookie.split("; ").includes(line)) {
	document.cookie = `${line}; path=/; max-age=31536000; SameSite=Lax`;
	const kept = document.cookie.split("; ").includes(line);
	// Never while somebody is filling in their details.
	if (kept && document.querySelector("#booking .zone")) location.reload();
}
