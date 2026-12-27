// Review's page header: PageHeader from @platform/ui, its title naming the browser tab and the
// page's `main`, and its path going within the application. Every page of review starts with it,
// from src/app.tsx. See "Page header" in section 2 of design/DESIGN.md.
import { PageHeader, type PageHeaderProps } from "@platform/ui";
import { navigate } from "./address";

/** What the browser tab says after the page's title. */
export const SITE = "Review · Platform";

/** The page title's id, which names the page's `main`. */
export const TITLE_ID = "page-title";

export function ReviewHeader(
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
