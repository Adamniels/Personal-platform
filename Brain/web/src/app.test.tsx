import {
	act,
	cleanup,
	fireEvent,
	render,
	screen,
	waitFor,
	within,
} from "@testing-library/react";
import { afterEach, describe, expect, test } from "vitest";
import { createClient } from "./api/client";
import { App } from "./app";
import { Providers } from "./providers";
import { fakeBrain } from "./test/fake-brain";

function openAt(path: string) {
	window.history.pushState(null, "", path);
	render(
		<Providers client={createClient(fakeBrain().env)}>
			<App />
		</Providers>,
	);
}

/** The page's one h1. */
function title() {
	const titles = screen.getAllByRole("heading", { level: 1 });
	expect(titles).toHaveLength(1);
	return titles[0] as HTMLElement;
}

afterEach(cleanup);

const NAMES = ["About you", "Rules", "Knowledge", "History", "Activity"];
const PATHS = [
	"/brain",
	"/brain/rules",
	"/brain/knowledge",
	"/brain/history",
	"/brain/activity",
];

describe("the address decides the section, and the page starts with its name", () => {
	test("each section has its own h1 and no tabs", () => {
		NAMES.forEach((name, index) => {
			openAt(PATHS[index] as string);

			expect(title().textContent).toBe(name);
			// The page is named by its title, and has no path: it is in the menu.
			expect(screen.getByRole("main", { name })).toBeTruthy();
			expect(
				screen.queryByRole("navigation", { name: "Where you are" }),
			).toBeNull();
			// The menu is the way between the sections. Activity's who filter
			// is tabs within its page, and no other page has any.
			expect(screen.queryByRole("tablist", { name: "Memory sections" })).toBe(
				null,
			);
			if (name !== "Activity") expect(screen.queryAllByRole("tab")).toEqual([]);
			expect(document.title).toBe(`${name} · Memory · Platform`);
			cleanup();
		});
	});

	test("the line about the memory centre is on About you alone", () => {
		const line =
			"What the platform and its agents believe about you. Correct anything that is wrong.";
		openAt("/brain");
		expect(screen.getByText(line)).toBeTruthy();
		cleanup();

		openAt("/brain/rules");
		expect(screen.queryByText(line)).toBeNull();
	});

	test("/brain shows About you", async () => {
		openAt("/brain");

		expect(
			await within(screen.getByRole("main")).findByRole("region", {
				name: "Identity",
			}),
		).toBeTruthy();
	});

	test("/brain/knowledge shows Knowledge", async () => {
		openAt("/brain/knowledge");

		expect(
			await within(screen.getByRole("main")).findByRole("button", {
				name: "Add topic",
			}),
		).toBeTruthy();
	});

	test("a topic's page is under Knowledge, and nothing deeper is", async () => {
		openAt("/brain/knowledge/postgres");

		// The fake has no such topic, so the page says so.
		expect(
			await within(screen.getByRole("main")).findByText(
				"There is no such topic",
			),
		).toBeTruthy();
		cleanup();

		openAt("/brain/knowledge/postgres/deeper");
		expect(screen.getByText("There is no such section")).toBeTruthy();
	});

	test("an unknown section shows the not found state", () => {
		openAt("/brain/nonsense");

		expect(title().textContent).toBe("Not found");
		const notFound = screen.getByText("There is no such section");
		expect(notFound).toBeTruthy();
		const back = screen.getByRole("link", { name: "Go to About you" });
		expect(back.getAttribute("href")).toBe("/brain");
	});

	test("Now is no longer a section, and nothing forwards it", () => {
		openAt("/brain/now");

		expect(title().textContent).toBe("Not found");
		expect(window.location.pathname).toBe("/brain/now");
	});

	test("Ask is no longer a section, and nothing forwards it", () => {
		openAt("/brain/ask");

		expect(title().textContent).toBe("Not found");
		expect(window.location.pathname).toBe("/brain/ask");
	});

	test("Everything is no longer a section, nor its pages, and nothing forwards them", () => {
		for (const address of [
			"/brain/everything",
			"/brain/everything/0196f5a8-3c1e-7d2a-9b4f-5e6a7b8c9d0e",
		]) {
			openAt(address);

			expect(title().textContent).toBe("Not found");
			expect(window.location.pathname).toBe(address);
			cleanup();
		}
	});
});

describe("a topic, a decision and an item have a path back", () => {
	function path() {
		return within(screen.getByRole("navigation", { name: "Where you are" }));
	}

	test("a topic, a decision and an item have a path back", async () => {
		const brain = fakeBrain();
		brain.topic("Postgres");
		const decision = brain.decided("Use one Postgres", {
			reasoning: "Fewer moving parts",
		});
		const item = brain.add("rule", "Be concise");

		for (const [address, section, href, name] of [
			[
				"/brain/knowledge/postgres",
				"Knowledge",
				"/brain/knowledge",
				"Postgres",
			],
			[
				`/brain/history/${decision.id}`,
				"History",
				"/brain/history",
				"Use one Postgres",
			],
			[
				`/brain/activity/${item.id}?kind=rule`,
				"Activity",
				"/brain/activity?kind=rule",
				"Be concise",
			],
		] as const) {
			window.history.pushState(null, "", address);
			render(
				<Providers client={createClient(brain.env)}>
					<App />
				</Providers>,
			);

			// What was an h2 there is the page's one h1, as written.
			expect(
				await screen.findByRole("heading", { level: 1, name }),
			).toBeTruthy();
			expect(title().textContent).toBe(name);
			const back = path().getByRole("link", { name: section });
			expect(back.getAttribute("href")).toBe(href);
			expect(
				path().getByRole("listitem", { current: "page" }).textContent,
			).toBe(`/${name}`);
			expect(document.title).toBe(`${name} · Memory · Platform`);

			// The path goes back within the application.
			fireEvent.click(back);
			expect(window.location.pathname + window.location.search).toBe(href);
			expect(
				await screen.findByRole("heading", { level: 1, name: section }),
			).toBeTruthy();
			cleanup();
		}
	});

	test("going to another page moves the focus to its title, and Back returns", async () => {
		const brain = fakeBrain();
		brain.topic("Postgres");
		window.history.pushState(null, "", "/brain/knowledge");
		render(
			<Providers client={createClient(brain.env)}>
				<App />
			</Providers>,
		);

		fireEvent.click(await screen.findByRole("link", { name: "Postgres" }));

		const topic = await screen.findByRole("heading", {
			level: 1,
			name: "Postgres",
		});
		expect(document.activeElement).toBe(topic);

		window.history.back();
		const knowledge = await screen.findByRole("heading", {
			level: 1,
			name: "Knowledge",
		});
		await waitFor(() => expect(document.activeElement).toBe(knowledge));
	});
});

/** A press on a page of the menu, as <platform-nav> dispatches it. */
function goFromMenu(path: string) {
	act(() => {
		window.dispatchEvent(
			new CustomEvent("platform-nav-go", {
				cancelable: true,
				detail: { path },
			}),
		);
	});
}

describe("the menu names no crumb", () => {
	afterEach(() => {
		for (const nav of document.querySelectorAll("platform-nav")) nav.remove();
	});

	// The page's own path and title say where it is, so the menu is told
	// only which page to mark, never a name for a bar that is gone.
	test("no page sets a crumb on the menu", async () => {
		document.body.append(document.createElement("platform-nav"));
		openAt("/brain");
		const nav = document.querySelector("platform-nav");

		expect(nav?.getAttribute("section")).toBe("/brain");
		goFromMenu("/brain/rules");
		await waitFor(() =>
			expect(nav?.getAttribute("section")).toBe("/brain/rules"),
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

	// What <platform-nav> does when one of its links to a page is pressed:
	// answers whether the page took it.
	function go(path: string) {
		const event = new CustomEvent("platform-nav-go", {
			cancelable: true,
			detail: { path },
		});
		act(() => {
			window.dispatchEvent(event);
		});
		return event.defaultPrevented;
	}

	test("the section is the path of the one the address names", async () => {
		document.body.append(document.createElement("platform-nav"));
		openAt("/brain");

		expect(marked()).toBe("/brain");
		expect(go("/brain/rules")).toBe(true);
		await waitFor(() => expect(marked()).toBe("/brain/rules"));
	});

	test("an unknown address takes the section away", () => {
		document.body.append(document.createElement("platform-nav"));
		document.querySelector("platform-nav")?.setAttribute("section", "/old");
		openAt("/brain/nothing/here");

		expect(
			document.querySelector("platform-nav")?.hasAttribute("section"),
		).toBe(false);
	});

	test("a link to a section opens it without a reload", async () => {
		openAt("/brain");

		expect(go("/brain/rules")).toBe(true);
		expect(window.location.pathname).toBe("/brain/rules");
		expect(
			await screen.findByRole("heading", { level: 1, name: "Rules" }),
		).toBeTruthy();
	});

	test("a link elsewhere is left to the browser", () => {
		openAt("/brain");

		expect(go("/canary")).toBe(false);
		expect(go("/brain/nothing/here")).toBe(false);
		expect(window.location.pathname).toBe("/brain");
	});
});
