import {
	act,
	cleanup,
	fireEvent,
	screen,
	waitFor,
	within,
} from "@testing-library/react";
import { afterEach, describe, expect, test } from "vitest";
import { fakePlatform } from "./test/fake-platform";
import { openAt as openOver } from "./test/render";

/** The page at the path, for an owner with nothing in review yet. */
function openAt(path: string) {
	openOver(path, fakePlatform());
}

/** The page's one h1. */
function title() {
	const titles = screen.getAllByRole("heading", { level: 1 });
	expect(titles).toHaveLength(1);
	return titles[0] as HTMLElement;
}

/** Goes to a page as <platform-nav> does when one of its links is pressed. */
function fromMenu(path: string) {
	act(() => {
		window.dispatchEvent(
			new CustomEvent("platform-nav-go", {
				cancelable: true,
				detail: { path },
			}),
		);
	});
}

const STUDY_LINE =
	"Cards that come back to you, so what you mark as worth remembering sticks.";

afterEach(cleanup);

describe("the address decides the section, and the page starts with its name", () => {
	test("each section has its own h1 and no tabs", async () => {
		for (const [path, name, empty] of [
			["/review", "Study", "Nothing due"],
			["/review/cards", "Cards", "Make a deck first"],
			["/review/decks", "Decks", "No decks yet"],
			["/review/cards/", "Cards", "Make a deck first"],
		] as const) {
			openAt(path);

			expect(title().textContent).toBe(name);
			const main = screen.getByRole("main", { name });
			expect(await within(main).findByText(empty)).toBeTruthy();
			// The menu is the way between the sections: no tabs, and a page of
			// the menu has no path.
			expect(screen.queryAllByRole("tab")).toEqual([]);
			expect(screen.queryByRole("tablist")).toBeNull();
			expect(
				screen.queryByRole("navigation", { name: "Where you are" }),
			).toBeNull();
			expect(document.title).toBe(`${name} · Review · Platform`);
			// The line about review is on Study alone.
			expect(screen.queryByText(STUDY_LINE) !== null).toBe(name === "Study");
			cleanup();
		}
	});

	test("a study session is under Study, with the path back", async () => {
		openAt("/review/study");

		expect(title().textContent).toBe("Session");
		const path = within(
			screen.getByRole("navigation", { name: "Where you are" }),
		);
		const study = path.getByRole("link", { name: "Study" });
		expect(study.getAttribute("href")).toBe("/review");
		expect(path.getByRole("listitem", { current: "page" }).textContent).toBe(
			"/Session",
		);
		expect(screen.queryByText(STUDY_LINE)).toBeNull();
		expect(
			await within(screen.getByRole("main")).findByText("Nothing due"),
		).toBeTruthy();

		fireEvent.click(study);
		expect(window.location.pathname).toBe("/review");
		expect(title().textContent).toBe("Study");
	});

	test("the menu changes the address, the focus follows, and Back returns", async () => {
		openAt("/review/decks");

		fromMenu("/review/cards");
		expect(window.location.pathname).toBe("/review/cards");
		expect(document.activeElement).toBe(title());
		expect(title().textContent).toBe("Cards");

		fromMenu("/review");
		expect(title().textContent).toBe("Study");

		window.history.back();
		await waitFor(() => expect(window.location.pathname).toBe("/review/cards"));
		await waitFor(() => expect(title().textContent).toBe("Cards"));
		expect(document.activeElement).toBe(title());

		window.history.back();
		await waitFor(() => expect(window.location.pathname).toBe("/review/decks"));
		await waitFor(() => expect(title().textContent).toBe("Decks"));
	});

	test.each(["/review/nonsense", "/review/cards/deeper"])(
		"an unknown section, %s, shows the not found state",
		(path) => {
			openAt(path);

			expect(title().textContent).toBe("Not found");
			expect(screen.getByText("There is no such section")).toBeTruthy();
			const back = screen.getByRole("link", { name: "Go to Study" });
			expect(back.getAttribute("href")).toBe("/review");
		},
	);
});

describe("the menu names no crumb", () => {
	afterEach(() => {
		for (const nav of document.querySelectorAll("platform-nav")) nav.remove();
	});

	// The page's own path and title say where it is, so the menu is told
	// only which page to mark, never a name for a bar that is gone.
	test("no page sets a crumb on the menu", async () => {
		document.body.append(document.createElement("platform-nav"));
		openAt("/review");
		const nav = document.querySelector("platform-nav");

		expect(nav?.getAttribute("section")).toBe("/review");
		fromMenu("/review/cards");
		await waitFor(() =>
			expect(nav?.getAttribute("section")).toBe("/review/cards"),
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
		openAt("/review");

		expect(marked()).toBe("/review");
		expect(go("/review/decks")).toBe(true);
		await waitFor(() => expect(marked()).toBe("/review/decks"));
	});

	test("an unknown address takes the section away", () => {
		document.body.append(document.createElement("platform-nav"));
		document.querySelector("platform-nav")?.setAttribute("section", "/old");
		openAt("/review/nothing/here");

		expect(
			document.querySelector("platform-nav")?.hasAttribute("section"),
		).toBe(false);
	});

	test("a link to a section opens it without a reload", async () => {
		openAt("/review");

		expect(go("/review/decks")).toBe(true);
		expect(window.location.pathname).toBe("/review/decks");
		expect(
			await screen.findByRole("heading", { level: 1, name: "Decks" }),
		).toBeTruthy();
	});

	test("a link elsewhere is left to the browser", () => {
		openAt("/review");

		expect(go("/canary")).toBe(false);
		expect(go("/review/nothing/here")).toBe(false);
		expect(window.location.pathname).toBe("/review");
	});
});
