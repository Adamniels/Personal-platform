import { EmptyState, usePageArrival } from "@platform/ui";
import { useEffect } from "react";
import { useMenuLinks, usePathname } from "./address";
import styles from "./app.module.css";
import { Ask } from "./ask/ask";
import { Everything } from "./everything/everything";
import { History } from "./history/history";
import { Knowledge } from "./knowledge/knowledge";
import { MemoryHeader, TITLE_ID } from "./page-header";
import { AboutYou } from "./profile/profile";
import { Rules } from "./rules/rules";
import { pageAt, type Section, sectionAt } from "./sections";
import { TimelineSection } from "./timeline/timeline";

/** The line about the memory centre, on its first page and nowhere else. */
const ABOUT_LEDE =
	"What the platform and its agents believe about you. Correct anything that is wrong.";

/** The memory centre's frame: the section the address names, starting with
 * its header, its name in the menu, and its content. The menu is the way
 * between the sections; a page under one, a topic's, a decision's or an
 * item's, draws its own header, with the path back. The page's `main` is
 * named by its title. */
export function App() {
	const pathname = usePathname();
	const current = sectionAt(pathname);
	useMenuSection(current);
	useMenuLinks(isSection);
	usePageArrival(pathname);
	const under =
		current !== undefined && pageAt(current, pathname) !== undefined;

	return (
		<main className="page" aria-labelledby={TITLE_ID}>
			{current === undefined ? (
				<NotFound />
			) : (
				<>
					{under ? null : (
						<MemoryHeader
							title={current.label}
							lede={current.key === "about" ? ABOUT_LEDE : undefined}
						/>
					)}
					<SectionView section={current} />
				</>
			)}
		</main>
	);
}

/** Tells the menu which page to mark: the `section` of the page's
 * `<platform-nav>`, which sits outside the React root in index.html, is the
 * section's path, so a page under a section marks the section, and is removed
 * where the address names none. The page names itself in its own header, so
 * the menu is given no name. See "Navigation" in
 * High-level/docs/platform-architecture.md. */
function useMenuSection(current: Section | undefined) {
	const path = current?.path;
	useEffect(() => {
		const nav = document.querySelector("platform-nav");
		if (!nav) return;
		if (path) nav.setAttribute("section", path);
		else nav.removeAttribute("section");
	}, [path]);
}

/** Whether a path is one of the sections, which the menu's links then open
 * without a reload. */
function isSection(path: string): boolean {
	return sectionAt(path) !== undefined;
}

/** The section the address names. Until its slice lands, a section says it
 * is empty. */
function SectionView({ section }: { section: Section }) {
	if (section.key === "about") return <AboutYou />;
	if (section.key === "rules") return <Rules />;
	if (section.key === "knowledge") return <Knowledge />;
	if (section.key === "history") return <History />;
	if (section.key === "everything") return <Everything />;
	if (section.key === "timeline") return <TimelineSection />;
	if (section.key === "ask") return <Ask />;
	return (
		<EmptyState
			title={`Nothing in ${section.label} yet`}
			detail="This part of the memory centre is still being built."
		/>
	);
}

function NotFound() {
	return (
		<>
			<MemoryHeader title="Not found" />
			<EmptyState
				title="There is no such section"
				detail="The address names no part of the memory centre."
				action={
					<a className={styles.link} href="/brain">
						Go to About you
					</a>
				}
			/>
		</>
	);
}
