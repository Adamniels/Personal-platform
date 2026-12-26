import { EmptyState, Tab, TabPanel, Tabs } from "@platform/ui";
import { useEffect } from "react";
import { navigate, useMenuLinks, usePathname } from "./address";
import styles from "./app.module.css";
import { Ask } from "./ask/ask";
import { Everything } from "./everything/everything";
import { History } from "./history/history";
import { Knowledge } from "./knowledge/knowledge";
import { Now } from "./now/now";
import { Profile } from "./profile/profile";
import { Rules } from "./rules/rules";
import { SECTIONS, type Section, sectionAt } from "./sections";
import { TimelineSection } from "./timeline/timeline";

/** The memory centre's frame: the page's heading, a tab per section, tied to
 * the address, and the section the address names. */
export function App() {
	const current = sectionAt(usePathname());
	useCrumb(current);
	useMenuLinks(isSection);

	return (
		<main className="page">
			<header className={styles.header}>
				<h1 className={styles.title}>Memory</h1>
				<p className={styles.lede}>
					What the platform knows about you. Correct anything that is wrong.
				</p>
			</header>
			<Tabs
				label="Memory sections"
				value={current?.key ?? ""}
				onChange={(key) => {
					const next = SECTIONS.find((section) => section.key === key);
					if (next) navigate(next.path);
				}}
			>
				{SECTIONS.map((section) => (
					<Tab key={section.key} value={section.key}>
						{section.label}
					</Tab>
				))}
				{SECTIONS.map((section) => (
					<TabPanel key={section.key} value={section.key}>
						{section === current ? <SectionView section={section} /> : null}
					</TabPanel>
				))}
			</Tabs>
			{current ? null : <NotFound />}
		</main>
	);
}

/** Names the section in the top bar: the crumb of the page's
 * `<platform-nav>`, which sits outside the React root in index.html, is
 * "Memory / " and the section's name, on a section's sub page too. Where the
 * address names no section the attribute is removed, so the bar shows the
 * name of its link, "Memory". See "Navigation" in
 * High-level/docs/platform-architecture.md. Its `section` is the section's
 * path, which marks the page in the menu, a page under a section marking the
 * section, and is removed with the crumb. */
function useCrumb(current: Section | undefined) {
	const label = current?.label;
	const path = current?.path;
	useEffect(() => {
		const nav = document.querySelector("platform-nav");
		if (!nav) return;
		if (label) nav.setAttribute("crumb", `Memory / ${label}`);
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

/** The section the address names. Until its slice lands, a section says it
 * is empty. */
function SectionView({ section }: { section: Section }) {
	if (section.key === "profile") return <Profile />;
	if (section.key === "rules") return <Rules />;
	if (section.key === "knowledge") return <Knowledge />;
	if (section.key === "now") return <Now />;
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
		<EmptyState
			className={styles.missing}
			title="There is no such section"
			detail="The address names no part of the memory centre."
			action={
				<a className={styles.link} href="/brain">
					Go to Profile
				</a>
			}
		/>
	);
}
