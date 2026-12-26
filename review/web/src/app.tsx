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
	useCrumb(current);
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

/** Names the section in the top bar: the crumb of the page's
 * `<platform-nav>`, which sits outside the React root in index.html, is
 * "Review / " and the section's name, a study session's being Study's. Where
 * the address names no section the attribute is removed, so the bar shows the
 * name of its link, "Review". See "Navigation" in
 * High-level/docs/platform-architecture.md. Its `section` is the section's
 * path, which marks the page in the menu, a page under a section marking the
 * section, and is removed with the crumb. */
function useCrumb(current: Section | undefined) {
	const label = current?.label;
	const path = current?.path;
	useEffect(() => {
		const nav = document.querySelector("platform-nav");
		if (!nav) return;
		if (label) nav.setAttribute("crumb", `Review / ${label}`);
		else nav.removeAttribute("crumb");
		if (path) nav.setAttribute("section", path);
		else nav.removeAttribute("section");
	}, [label, path]);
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
