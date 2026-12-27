// Dev flow's sections, in the order of their tabs, each with its own address, and each showing its
// own content; a project's page in three parts, its board, its workers and its settings, each at
// its own address; and a card's page and a feature's page under it, all under the Projects tab.
// The addresses the service answers with the page are in src/DevFlow/Pages/PageEndpoints.cs, and
// the two change together.

export type Section = {
	/** The tab's value. */
	key: string;
	label: string;
	/** The address a tab goes to. */
	path: string;
};

export const SECTIONS: readonly Section[] = [
	{
		key: "waiting",
		label: "Needs you",
		path: "/devflow",
	},
	{
		key: "running",
		label: "Running now",
		path: "/devflow/running",
	},
	{
		key: "projects",
		label: "Projects",
		path: "/devflow/projects",
	},
	{
		key: "usage",
		label: "Usage and history",
		path: "/devflow/usage",
	},
	{
		key: "machines",
		label: "Machines",
		path: "/devflow/machines",
	},
];

/** The section an address names, a trailing slash aside, or undefined when
 * it names none. */
export function sectionAt(pathname: string): Section | undefined {
	const path = pathname.replace(/(?<=.)\/+$/, "");
	return SECTIONS.find((section) => section.path === path);
}

const PROJECT_PAGE =
	/^\/devflow\/projects\/([0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})\/*$/i;

/** The id of the project whose page an address names, a trailing slash
 * aside, or undefined when it names none. */
export function projectAt(pathname: string): string | undefined {
	return PROJECT_PAGE.exec(pathname)?.[1]?.toLowerCase();
}

/** A project's page's address. */
export function projectPath(id: string): string {
	return `/devflow/projects/${encodeURIComponent(id)}`;
}

const SETTINGS_PAGE =
	/^\/devflow\/projects\/([0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})\/settings\/*$/i;

/** The id of the project whose settings page an address names, a trailing
 * slash aside, or undefined when it names none. */
export function settingsAt(pathname: string): string | undefined {
	return SETTINGS_PAGE.exec(pathname)?.[1]?.toLowerCase();
}

/** A project's settings page's address, under its project's. */
export function settingsPath(id: string): string {
	return `${projectPath(id)}/settings`;
}

const WORKERS_PAGE =
	/^\/devflow\/projects\/([0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})\/workers\/*$/i;

/** The id of the project whose workers an address names, a trailing slash
 * aside, or undefined when it names none. */
export function workersAt(pathname: string): string | undefined {
	return WORKERS_PAGE.exec(pathname)?.[1]?.toLowerCase();
}

/** A project's workers' address, under its project's. */
export function workersPath(id: string): string {
	return `${projectPath(id)}/workers`;
}

/** The three parts of a project's page, each a tab under its header with
 * its own address: the board at the project's own, its workers and its
 * settings under it. */
export type ProjectTab = "board" | "workers" | "settings";

export const PROJECT_TABS: readonly { key: ProjectTab; label: string }[] = [
	{ key: "board", label: "Board" },
	{ key: "workers", label: "Workers" },
	{ key: "settings", label: "Settings" },
];

/** The project and the part of its page an address names, or undefined when
 * it names none. */
export function projectTabAt(
	pathname: string,
): { id: string; tab: ProjectTab } | undefined {
	const board = projectAt(pathname);
	if (board) return { id: board, tab: "board" };
	const workers = workersAt(pathname);
	if (workers) return { id: workers, tab: "workers" };
	const settings = settingsAt(pathname);
	if (settings) return { id: settings, tab: "settings" };
	return undefined;
}

/** The address of a part of a project's page. */
export function projectTabPath(id: string, tab: ProjectTab): string {
	return tab === "board"
		? projectPath(id)
		: tab === "workers"
			? workersPath(id)
			: settingsPath(id);
}

const CARD_PAGE =
	/^\/devflow\/projects\/([0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})\/cards\/([1-9][0-9]{0,9})\/*$/i;

/** The project and the number of the card whose page an address names, a
 * trailing slash aside, or undefined when it names none. */
export function cardAt(
	pathname: string,
): { project: string; number: number } | undefined {
	const match = CARD_PAGE.exec(pathname);
	if (!match?.[1] || !match[2]) return undefined;
	const number = Number(match[2]);
	return number <= 2_147_483_647
		? { project: match[1].toLowerCase(), number }
		: undefined;
}

/** A card's page's address, under its project's. */
export function cardPath(project: string, number: number): string {
	return `${projectPath(project)}/cards/${number}`;
}

const FEATURE_PAGE =
	/^\/devflow\/projects\/([0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})\/features\/([1-9][0-9]{0,9})\/*$/i;

/** The project and the number of the feature whose page an address names, a
 * trailing slash aside, or undefined when it names none. */
export function featureAt(
	pathname: string,
): { project: string; number: number } | undefined {
	const match = FEATURE_PAGE.exec(pathname);
	if (!match?.[1] || !match[2]) return undefined;
	const number = Number(match[2]);
	return number <= 2_147_483_647
		? { project: match[1].toLowerCase(), number }
		: undefined;
}

/** A feature's page's address, under its project's. */
export function featurePath(project: string, number: number): string {
	return `${projectPath(project)}/features/${number}`;
}
