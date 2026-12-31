import "@/styles/globals.css";
// SDK form styles — file-upload box, multi-step progress header, and
// availability/choice chips are unstyled without this. The container
// background is intentionally transparent; the template owns it.
import "@businessdash/sdk/bd-forms.css";
// The shop's and the blog's styles (product list and page, wishlist, compare,
// posts, likes and comments).
import "@/styles/bd-shop.css"; // [bd-line:store]
import "@/styles/bd-plans.css"; // [bd-line:subscriptions]
import "@/styles/bd-blog.css"; // [bd-line:blog]
import "@/styles/bd-reviews.css";
import "@/styles/tailwind.css"; // [bd-line:tailwind]

import { BDAnalytics } from "@businessdash/sdk/react-analytics";
import type { Metadata } from "next";
import { Geist } from "next/font/google";

import { SdkSetupBanner } from "@/app/_components/bd/SdkSetupBanner";
import { TRPCReactProvider } from "@/trpc/react";

// SITE_ID + base URL aren't secret — prefer the canonical NEXT_PUBLIC_ vars,
// falling back to the legacy names so older setups keep working.
const BD_SITE_ID = process.env.NEXT_PUBLIC_BD_SITE_ID ?? process.env.BD_SITE_ID;
const BD_BASE_URL =
	process.env.NEXT_PUBLIC_BD_PACKAGE_API_BASE_URL ??
	process.env.BD_PACKAGE_API_BASE_URL;
// Analytics runs in the browser, so it uses the publishable token
// (NEXT_PUBLIC_BD_PK). Fall back to the old NEXT_PUBLIC_BD_PUBLIC_KEY name.
const BD_PUBLIC_KEY =
	process.env.NEXT_PUBLIC_BD_PK ?? process.env.NEXT_PUBLIC_BD_PUBLIC_KEY;

export const metadata: Metadata = {
	title: "Your Business",
	description: "What we do, and how to book, buy or get in touch.",
	icons: [{ rel: "icon", url: "/favicon.ico" }],
};

const geist = Geist({
	subsets: ["latin"],
	variable: "--font-geist-sans",
});

export default function RootLayout({
	children,
}: Readonly<{ children: React.ReactNode }>) {
	return (
		<html className={`${geist.variable}`} lang="en">
			<body>
				<TRPCReactProvider>{children}</TRPCReactProvider>
				<SdkSetupBanner />
				{BD_SITE_ID && BD_BASE_URL && BD_PUBLIC_KEY ? (
					<BDAnalytics
						apiKey={BD_PUBLIC_KEY}
						baseUrl={BD_BASE_URL}
						siteId={BD_SITE_ID}
					/>
				) : null}
			</body>
		</html>
	);
}
