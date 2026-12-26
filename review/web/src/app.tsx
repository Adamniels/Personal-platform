import { EmptyState, usePageArrival } from "@platform/ui";
import { type ReactNode, useEffect } from "react";
import { useMenuLinks, usePathname } from "./address";
import styles from "./app.module.css";
import { CardsSection } from "./cards/cards-section";
import { DecksSection } from "./decks/decks-section";
import { ReviewHeader, TITLE_ID } from "./page-header";
import { type Section, STUDY_SESSION_PATH, sectionAt } from "./sections";
import { StudySection } from "./study/study-section";

/** What each section shows, by its key. */
const CONTENT: Record<Section["key"], () => ReactNode> = {
	study: () => <StudySection />,
	cards: () => <CardsSection />,
	decks: () => <DecksSection />,
};

/** The line about review, on Study, its first page, and nowhere else. */
const STUDY_LEDE =
	"Cards that come back to you, so what you mark as worth remembering sticks.";

function SectionContent({ section }: { section: Section }) {
	return CONTENT[section.key]();
}

/** Review's frame: the section the address names, starting with its header,
 * its name in the menu, and its content. The menu is the way between the
 * sections; a study session, under Study, has the path back to it. The
 * page's `main` is named by its title. */
export function App() {
	const pathname = usePathname();
	const current = sectionAt(pathname);
	useMenuSection(current);
	useMenuLinks(isSection);
	usePageArrival(pathname);

	return (
		<main className="page" aria-labelledby={TITLE_ID}>
			{current === undefined ? (
				<NotFound />
			) : (
				<>
					<SectionHeader section={current} pathname={pathname} />
					<SectionContent section={current} />
				</>
			)}
		</main>
	);
}

/** A section's header, or a study session's, which is under Study. */
function SectionHeader({
	section,
	pathname,
}: {
	section: Section;
	pathname: string;
}) {
	if (pathname.replace(/(?<=.)\/+$/, "") === STUDY_SESSION_PATH) {
		return (
			<ReviewHeader
				path={[{ label: section.label, href: section.path }]}
				title="Session"
			/>
		);
	}
	return (
		<ReviewHeader
			title={section.label}
			lede={section.key === "study" ? STUDY_LEDE : undefined}
		/>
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

function NotFound() {
	return (
		<>
			<ReviewHeader title="Not found" />
			<EmptyState
				title="There is no such section"
				detail="The address names no part of review."
				action={
					<a className={styles.link} href="/review">
						Go to Study
					</a>
				}
			/>
		</>
	);
}
