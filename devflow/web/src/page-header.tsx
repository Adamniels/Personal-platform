// Dev flow's page header: PageHeader from @platform/ui, its title naming the browser tab and the
// page's `main`, its path going within the application, and directly under it what the frame puts
// under every page's header, the paused strip. A page of the menu has its header from src/app.tsx;
// a page deeper than the menu, a project's, its settings, a feature's and a card's, from that page,
// since only it knows its title. See "Page header" in section 2 of design/DESIGN.md and "The pages"
// in devflow/README.md.
import { PageHeader, type PageHeaderProps } from "@platform/ui";
import { createContext, type ReactNode, useContext } from "react";
import { navigate, plainClick } from "./address";
import { projectPath, SECTIONS } from "./sections";

/** What the browser tab says after the page's title. */
export const SITE = "Dev flow · Platform";

/** The page title's id, which names the page's `main`. */
export const TITLE_ID = "page-title";

/** What stands directly under every page's header, given by the frame: the
 * paused strip. Nothing outside the frame, as in a page's own tests. */
export const UnderHeader = createContext<ReactNode>(null);

/** The first step of every deeper page's path. */
const PROJECTS = SECTIONS.find((section) => section.key === "projects");

/** The path's first steps to a project's own pages: Projects, then the
 * project by its name once it is known. */
export function projectSteps(
	id: string,
	name: string | undefined,
): { label: string; href: string }[] {
	const steps = PROJECTS
		? [{ label: PROJECTS.label, href: PROJECTS.path }]
		: [];
	return name === undefined
		? steps
		: [...steps, { label: name, href: projectPath(id) }];
}

/** The header of every page of Dev flow's. Its path goes within the
 * application, or through `onNavigate` when the page asks first, as a
 * project's settings do while changes are not saved. */
export function DevflowHeader({
	onNavigate = (href) => navigate(href),
	...props
}: Omit<PageHeaderProps, "site" | "titleId" | "level">) {
	const under = useContext(UnderHeader);
	return (
		<>
			<PageHeader
				site={SITE}
				titleId={TITLE_ID}
				onNavigate={onNavigate}
				{...props}
			/>
			{under}
		</>
	);
}

/** A project's name from its repository's full name, "owner/name", as a
 * card's and a feature's story name it. */
export function nameOf(repository: string): string {
	return repository.slice(repository.lastIndexOf("/") + 1);
}

/** The way to a project's page from a page that names nothing in it, its
 * not found state. */
export function ToProject({
	project,
	className,
}: {
	project: string;
	className?: string;
}) {
	const href = projectPath(project);
	return (
		<a
			className={className}
			href={href}
			onClick={(event) => {
				if (plainClick(event)) {
					event.preventDefault();
					navigate(href);
				}
			}}
		>
			Go to the project
		</a>
	);
}
