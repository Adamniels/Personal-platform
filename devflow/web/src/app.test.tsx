import {
	cleanup,
	fireEvent,
	render,
	screen,
	waitFor,
	within,
} from "@testing-library/react";
import { afterEach, describe, expect, test } from "vitest";
import { App, type PausesApi } from "./app";
import { path, pressMenu } from "./menu.testing";

const PROJECT = {
	id: "0190a8f0-0000-7000-8000-000000000001",
	installation_id: 41,
	repository_id: 9001,
	owner: "Adamniels",
	name: "Personal-platform",
	created_at: "2026-11-16T10:00:00+00:00",
	last_read_at: "2026-11-17T11:58:00+00:00",
	paused_at: null,
	summary: {
		cards: { needs_you: 0, in_progress: 0, queued: 0, done: 0 },
		workers: {
			count: 0,
			online: 0,
			working: false,
			problems: 0,
			held: null,
			cannot_run: null,
		},
		setting_up: null,
		feature: null,
	},
};

/** Nothing paused, as a new user's answer. */
const RUNS: PausesApi = {
	loadPaused: () => Promise.resolve({ paused: false, paused_at: null }),
	pauseAll: () => Promise.resolve(),
};

function openAt(path: string, pauses: PausesApi = RUNS) {
	window.history.pushState(null, "", path);
	// The frame alone: the banner's own tests are in banner.test.tsx.
	render(
		<App
			loadStatus={() => new Promise(() => {})}
			pauses={pauses}
			usage={{ loadUsage: () => new Promise(() => {}) }}
			project={{
				loadProjects: () => Promise.resolve([PROJECT]),
				pauseProject: () => Promise.resolve(),
				stopNow: () => Promise.resolve(0),
				loadWorkers: () =>
					Promise.resolve({
						recipe_version: null,
						workers: [],
						slots: [],
						held: null,
					}),
				loadMachines: () => Promise.resolve([]),
				loadPlacements: () => Promise.resolve([]),
				savePlacements: () => new Promise(() => {}),
				saveWorkerMemory: () => new Promise(() => {}),
				retrySlot: () => new Promise(() => {}),
				loadSettings: () => new Promise(() => {}),
				saveSettings: () => new Promise(() => {}),
				loadBoard: () => new Promise(() => {}),
				actOnBoard: () => Promise.resolve(),
				mergeCard: () => Promise.resolve(),
				sendBackCard: () => Promise.resolve(),
				loadSetup: () => new Promise(() => {}),
				checkAgain: () => Promise.resolve(),
				mergeSetup: () => Promise.resolve(),
				runSetupAgain: () => Promise.resolve(),
				sendSetupBack: () => Promise.resolve(),
				loadValues: () => new Promise(() => {}),
				giveValue: () => Promise.resolve(),
				removeValue: () => Promise.resolve(),
				loadSchedules: () => new Promise(() => {}),
				saveSchedules: () => new Promise(() => {}),
				saveTimeZone: () => new Promise(() => {}),
				loadApiKey: () => new Promise(() => {}),
				disconnect: () => Promise.resolve(),
			}}
			projects={{
				loadProjects: () => Promise.resolve([]),
				loadRepositories: () => new Promise(() => {}),
				connect: () => Promise.resolve(),
			}}
			waiting={{
				loadWaiting: () =>
					Promise.resolve({
						count: 0,
						needs_relink: false,
						stopped_cards: [],
						stopped_features: [],
						refused_cards: [],
						question_cards: [],
						failing_projects: [],
						setup_projects: [],
						setup_runs: [],
						feature_decisions: [],
						steps: [],
						later: [],
						features: [],
						items: [],
						projects: [],
						own_items: [],
						cards: [],
						decisions: [],
					}),
				refresh: () => Promise.resolve(),
			}}
			card={{
				loadCard: () => new Promise(() => {}),
				loadRunLog: () => new Promise(() => {}),
				runNow: () => Promise.resolve(),
				backToSchedule: () => Promise.resolve(),
			}}
			feature={{
				loadFeature: () => new Promise(() => {}),
				loadRunLog: () => new Promise(() => {}),
				runNow: () => Promise.resolve(),
				backToSchedule: () => Promise.resolve(),
				runFeatureAgain: () => Promise.resolve(),
				loadFeatureMerge: () => new Promise(() => {}),
				mergeFeature: () => Promise.resolve(),
				sendBack: () => Promise.resolve(),
				sendBackCard: () => Promise.resolve(),
				askForCopy: () => Promise.resolve(),
				closeCopy: () => Promise.resolve(),
				giveMoreTime: () => Promise.resolve(),
			}}
			running={{
				loadRunning: () => new Promise(() => {}),
				stopRun: () => Promise.resolve(),
				runNow: () => Promise.resolve(),
				closeCopy: () => Promise.resolve(),
				openEvents: () => ({
					addEventListener: () => {},
					close: () => {},
					readyState: 0,
				}),
			}}
		/>,
	);
}

/** The page's one title. */
function title() {
	const titles = screen.getAllByRole("heading", { level: 1 });
	expect(titles).toHaveLength(1);
	return titles[0] as HTMLElement;
}

const PROJECT_PAGE = `/devflow/projects/${PROJECT.id}`;

afterEach(cleanup);

describe("each page has its own name, and the menu is the way between them", () => {
	test.each([
		["/devflow", "Needs you"],
		["/devflow/running", "Running now"],
		["/devflow/projects", "Projects"],
		["/devflow/usage", "Usage"],
		["/devflow/machines", "Machines"],
	])("each section has its own h1 and no tabs: %s", (address, name) => {
		openAt(address);

		expect(title().textContent).toBe(name);
		// The page's main is named by it.
		expect(screen.getByRole("main", { name })).toBeTruthy();
		expect(screen.queryByRole("tablist")).toBeNull();
		expect(screen.queryByRole("tab")).toBeNull();
		expect(screen.queryByRole("tabpanel")).toBeNull();
		// A page of the menu has no path, and the old line is gone.
		expect(
			screen.queryByRole("navigation", { name: "Where you are" }),
		).toBeNull();
		expect(
			screen.queryByText("What your agents built, and what waits for you."),
		).toBeNull();
	});

	test.each([
		[
			"/devflow",
			"Needs you",
			"Nothing needs you",
			"Connect a repository under Projects to see what needs you.",
		],
		[
			"/devflow/",
			"Needs you",
			"Nothing needs you",
			"Connect a repository under Projects to see what needs you.",
		],
		[
			"/devflow/projects",
			"Projects",
			"No project connected yet",
			"Connect a repository to see what waits for you in it.",
		],
		[
			"/devflow/projects/",
			"Projects",
			"No project connected yet",
			"Connect a repository to see what waits for you in it.",
		],
	])("%s opens %s", async (address, name, empty, detail) => {
		openAt(address);

		expect(title().textContent).toBe(name);
		const page = within(screen.getByRole("main"));
		expect(await page.findByText(empty)).toBeTruthy();
		expect(page.getByText(detail)).toBeTruthy();
	});

	test("the menu changes the address, and Back returns to the previous one", async () => {
		openAt("/devflow");

		expect(pressMenu("/devflow/projects")).toBe(true);
		expect(window.location.pathname).toBe("/devflow/projects");
		expect(title().textContent).toBe("Projects");

		expect(pressMenu("/devflow")).toBe(true);
		expect(window.location.pathname).toBe("/devflow");
		expect(title().textContent).toBe("Needs you");

		window.history.back();
		await waitFor(() =>
			expect(window.location.pathname).toBe("/devflow/projects"),
		);
		await waitFor(() => expect(title().textContent).toBe("Projects"));

		window.history.back();
		await waitFor(() => expect(window.location.pathname).toBe("/devflow"));
		await waitFor(() => expect(title().textContent).toBe("Needs you"));
	});

	test.each(["/devflow/nonsense", "/devflow/projects/deeper"])(
		"an unknown section, %s, shows the not found state",
		(address) => {
			openAt(address);

			expect(title().textContent).toBe("Not found");
			expect(screen.getByText("There is no such section")).toBeTruthy();
			const back = screen.getByRole("link", { name: "Go to Needs you" });
			expect(back.getAttribute("href")).toBe("/devflow");
		},
	);
});

describe("a page deeper than the menu has its path", () => {
	test.each([
		PROJECT_PAGE,
		"/devflow/projects/0190A8F0-0000-7000-8000-000000000001/",
	])(
		"a project's address, %s, opens its page with its path",
		async (address) => {
			openAt(address);

			expect(
				await screen.findByRole("heading", {
					level: 1,
					name: "Personal-platform",
				}),
			).toBeTruthy();
			expect(path()).toEqual([
				["Projects", "/devflow/projects"],
				["Personal-platform", null],
			]);
			// It opens on its board, its workers and settings one press away.
			expect(screen.getByRole("tabpanel", { name: "Board" })).toBeTruthy();
			expect(screen.queryByRole("article", { name: "Workers" })).toBeNull();
			expect(screen.queryByText("No project connected yet")).toBeNull();
		},
	);

	test("a project's settings have the project's path and title, and Board goes to its board", async () => {
		openAt(`${PROJECT_PAGE}/settings`);

		expect(
			await screen.findByRole("heading", {
				level: 1,
				name: "Personal-platform",
			}),
		).toBeTruthy();
		expect(path()).toEqual([
			["Projects", "/devflow/projects"],
			["Personal-platform", null],
		]);
		fireEvent.click(screen.getByRole("tab", { name: "Board" }));
		expect(window.location.pathname).toBe(PROJECT_PAGE);
		expect(await screen.findByRole("tabpanel", { name: "Board" })).toBeTruthy();
	});

	test("Projects in a project's path goes to Projects", async () => {
		openAt(PROJECT_PAGE);

		const where = await screen.findByRole("navigation", {
			name: "Where you are",
		});
		fireEvent.click(within(where).getByRole("link", { name: "Projects" }));

		expect(window.location.pathname).toBe("/devflow/projects");
		expect(await screen.findByText("No project connected yet")).toBeTruthy();
		expect(title().textContent).toBe("Projects");
	});

	test("the ways back are the path: no Back to the project and no arrow", async () => {
		for (const address of [
			PROJECT_PAGE,
			`${PROJECT_PAGE}/settings`,
			`${PROJECT_PAGE}/cards/4`,
			`${PROJECT_PAGE}/features/2`,
		]) {
			openAt(address);
			await screen.findByRole("navigation", { name: "Where you are" });
			expect(screen.queryByText("Back to the project")).toBeNull();
			// Projects is only in the path.
			expect(screen.getAllByRole("link", { name: "Projects" })).toHaveLength(1);
			cleanup();
		}
	});
});

describe("a project's page in three parts", () => {
	test("a project has a board, workers and settings, each with its address", async () => {
		openAt(PROJECT_PAGE);

		// One header on all three, the project's name its title and Projects
		// its path, then the three tabs under it.
		const tabs = await screen.findByRole("tablist", { name: "Project" });
		expect(
			within(tabs)
				.getAllByRole("tab")
				.map((tab) => tab.textContent),
		).toEqual(["Board", "Workers", "Settings"]);
		const selected = () =>
			within(tabs)
				.getAllByRole("tab")
				.filter((tab) => tab.getAttribute("aria-selected") === "true")
				.map((tab) => tab.textContent);
		expect(selected()).toEqual(["Board"]);

		for (const [name, address] of [
			["Workers", `${PROJECT_PAGE}/workers`],
			["Settings", `${PROJECT_PAGE}/settings`],
			["Board", PROJECT_PAGE],
		] as const) {
			fireEvent.click(within(tabs).getByRole("tab", { name }));
			expect(window.location.pathname).toBe(address);
			await waitFor(() => expect(selected()).toEqual([name]));
			expect(title().textContent).toBe("Personal-platform");
			expect(path()).toEqual([
				["Projects", "/devflow/projects"],
				["Personal-platform", null],
			]);
		}

		// Each address opens its own part, a trailing slash and the id's case
		// aside, and Projects is marked in the menu on each.
		for (const [address, name] of [
			[`${PROJECT_PAGE}/workers`, "Workers"],
			[`${PROJECT_PAGE}/workers/`, "Workers"],
			[
				`${PROJECT_PAGE.toUpperCase().replace("/DEVFLOW/PROJECTS", "/devflow/projects")}/settings`,
				"Settings",
			],
			[`${PROJECT_PAGE}/`, "Board"],
		] as const) {
			cleanup();
			openAt(address);
			const again = await screen.findByRole("tablist", { name: "Project" });
			expect(
				within(again)
					.getAllByRole("tab")
					.filter((tab) => tab.getAttribute("aria-selected") === "true")
					.map((tab) => tab.textContent),
				address,
			).toEqual([name]);
			expect(screen.getByRole("tabpanel", { name })).toBeTruthy();
		}

		// An arrow key moves between the tabs and keeps the focus on them:
		// a tab is a part of the project's page, not a page of its own, so it
		// neither scrolls to the top nor moves the focus to the title.
		cleanup();
		openAt(PROJECT_PAGE);
		const keyed = await screen.findByRole("tablist", { name: "Project" });
		const board = within(keyed).getByRole("tab", { name: "Board" });
		board.focus();
		fireEvent.keyDown(board, { key: "ArrowRight" });
		await waitFor(() =>
			expect(window.location.pathname).toBe(`${PROJECT_PAGE}/workers`),
		);
		await waitFor(() =>
			expect(document.activeElement).toBe(
				within(keyed).getByRole("tab", { name: "Workers" }),
			),
		);
		expect(document.activeElement).not.toBe(title());

		// And Back returns to the part before.
		cleanup();
		openAt(PROJECT_PAGE);
		const last = await screen.findByRole("tablist", { name: "Project" });
		fireEvent.click(within(last).getByRole("tab", { name: "Workers" }));
		expect(window.location.pathname).toBe(`${PROJECT_PAGE}/workers`);
		window.history.back();
		await waitFor(() => expect(window.location.pathname).toBe(PROJECT_PAGE));
		await waitFor(() =>
			expect(
				within(last)
					.getByRole("tab", { name: "Board" })
					.getAttribute("aria-selected"),
			).toBe("true"),
		);
	});
});

describe("everything paused", () => {
	const STRIP = "Everything is paused. Nothing new starts in any project.";

	test("the paused strip shows on every page", async () => {
		const pauses: PausesApi = {
			loadPaused: () =>
				Promise.resolve({
					paused: true,
					paused_at: "2026-11-17T12:00:00+00:00",
				}),
			pauseAll: () => Promise.resolve(),
		};

		// On every page, directly under its header.
		for (const address of [
			"/devflow",
			"/devflow/running",
			"/devflow/projects",
			"/devflow/usage",
			"/devflow/machines",
			PROJECT_PAGE,
			`${PROJECT_PAGE}/settings`,
			`${PROJECT_PAGE}/cards/4`,
			`${PROJECT_PAGE}/features/2`,
			"/devflow/nothing",
		]) {
			openAt(address, pauses);
			const strip = (await screen.findByText(STRIP)).closest(
				"[role=status]",
			) as HTMLElement;
			const header = title().closest("header");
			expect(header?.nextElementSibling, address).toBe(strip);
			cleanup();
		}
	});

	test("Continue everything continues, and the strip goes", async () => {
		let paused = true;
		const asked: boolean[] = [];
		const pauses: PausesApi = {
			loadPaused: () =>
				Promise.resolve({
					paused,
					paused_at: paused ? "2026-11-17T12:00:00+00:00" : null,
				}),
			pauseAll: (value) => {
				asked.push(value);
				paused = value;
				return Promise.resolve();
			},
		};

		openAt("/devflow", pauses);
		await screen.findByText(STRIP);
		fireEvent.click(
			screen.getByRole("button", { name: "Continue everything" }),
		);
		await waitFor(() => expect(screen.queryByText(STRIP)).toBe(null));
		expect(asked).toEqual([false]);
	});

	test("nothing paused shows no strip", async () => {
		openAt("/devflow");
		await screen.findByText("Nothing needs you");
		await waitFor(() =>
			expect(screen.queryByText(/Everything is paused/)).toBe(null),
		);
	});
});

describe("the menu names no crumb", () => {
	afterEach(() => {
		for (const nav of document.querySelectorAll("platform-nav")) nav.remove();
	});

	// The page's own path and title say where it is, so the menu is told
	// only which page to mark, never a name for a bar that is gone.
	test("no page sets a crumb on the menu", async () => {
		document.body.append(document.createElement("platform-nav"));
		openAt("/devflow");
		const nav = document.querySelector("platform-nav");

		expect(nav?.getAttribute("section")).toBe("/devflow");
		pressMenu("/devflow/projects");
		await waitFor(() =>
			expect(nav?.getAttribute("section")).toBe("/devflow/projects"),
		);
		expect(nav?.hasAttribute("crumb")).toBe(false);
	});

	test("no code sets a crumb attribute", () => {
		const sources = import.meta.glob(
			["./**/*.{ts,tsx}", "!./**/*.test.{ts,tsx}"],
			{ query: "?raw", import: "default", eager: true },
		) as Record<string, string>;

		expect(Object.keys(sources).length).toBeGreaterThan(0);
		const naming = Object.entries(sources)
			.filter(([, source]) => /["'`]crumb["'`]/.test(source))
			.map(([file]) => file);
		expect(naming).toEqual([]);
	});
});

describe("the menu marks the section and opens it", () => {
	afterEach(() => {
		for (const nav of document.querySelectorAll("platform-nav")) nav.remove();
	});

	function marked() {
		return document.querySelector("platform-nav")?.getAttribute("section");
	}

	test("the section is the path of the one the address names", async () => {
		document.body.append(document.createElement("platform-nav"));
		openAt("/devflow");

		expect(marked()).toBe("/devflow");
		expect(pressMenu("/devflow/machines")).toBe(true);
		await waitFor(() => expect(marked()).toBe("/devflow/machines"));
	});

	test("Projects is marked on a project, its workers, its settings, a feature and a card", () => {
		for (const address of [
			PROJECT_PAGE,
			`${PROJECT_PAGE}/workers`,
			`${PROJECT_PAGE}/settings`,
			`${PROJECT_PAGE}/features/2`,
			`${PROJECT_PAGE}/cards/4`,
		]) {
			document.body.append(document.createElement("platform-nav"));
			openAt(address);
			expect(marked(), address).toBe("/devflow/projects");
			cleanup();
			for (const nav of document.querySelectorAll("platform-nav")) nav.remove();
		}
	});

	test("an unknown address takes the section away", () => {
		document.body.append(document.createElement("platform-nav"));
		document.querySelector("platform-nav")?.setAttribute("section", "/old");
		openAt("/devflow/nothing/here");

		expect(
			document.querySelector("platform-nav")?.hasAttribute("section"),
		).toBe(false);
	});

	test("a link to a section opens it without a reload", async () => {
		openAt("/devflow");

		expect(pressMenu("/devflow/machines")).toBe(true);
		expect(window.location.pathname).toBe("/devflow/machines");
		await waitFor(() => expect(title().textContent).toBe("Machines"));
	});

	test("a link elsewhere is left to the browser", () => {
		openAt("/devflow");

		expect(pressMenu("/canary")).toBe(false);
		expect(pressMenu("/devflow/nothing/here")).toBe(false);
		expect(window.location.pathname).toBe("/devflow");
	});
});
