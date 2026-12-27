// Review's sections, in the order of their pages in the menu, each with its own address. What each
// one shows is in src/app.tsx.

export type Section = {
	/** The section's key. */
	key: "study" | "cards" | "decks";
	label: string;
	/** The section's own address, its page in the menu's. */
	path: string;
	/** Other addresses that show the section, as /review/study, a study
	 * session, shows Study. */
	aliases?: readonly string[];
};

/** A study session's address, a page under Study. */
export const STUDY_SESSION_PATH = "/review/study";

export const SECTIONS: readonly Section[] = [
	{
		key: "study",
		label: "Study",
		path: "/review",
		aliases: [STUDY_SESSION_PATH],
	},
	{
		key: "cards",
		label: "Cards",
		path: "/review/cards",
	},
	{
		key: "decks",
		label: "Decks",
		path: "/review/decks",
	},
];

/** The section an address names, a trailing slash aside, or undefined when
 * it names none. */
export function sectionAt(pathname: string): Section | undefined {
	const path = pathname.replace(/(?<=.)\/+$/, "");
	return SECTIONS.find(
		(section) => section.path === path || section.aliases?.includes(path),
	);
}
