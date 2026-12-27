// The memory centre's page header: PageHeader from @platform/ui, its title naming the browser tab
// and the page's `main`, and its path going within the application. Every page of the memory
// centre starts with it, a section's from src/app.tsx, and a page under a section, a topic's, a
// decision's or an item's, from that page, since only it knows its title. See "Page header" in
// section 2 of design/DESIGN.md.
import { PageHeader, type PageHeaderProps } from "@platform/ui";
import { navigate } from "./address";

/** What the browser tab says after the page's title. */
export const SITE = "Memory · Platform";

/** The page title's id, which names the page's `main`. */
export const TITLE_ID = "page-title";

export function MemoryHeader(
	props: Omit<PageHeaderProps, "site" | "titleId" | "onNavigate" | "level">,
) {
	return (
		<PageHeader
			site={SITE}
			titleId={TITLE_ID}
			onNavigate={(href) => navigate(href)}
			{...props}
		/>
	);
}
