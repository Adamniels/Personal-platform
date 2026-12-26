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

function selectedTab() {
	return screen
		.getAllByRole("tab")
		.find((tab) => tab.getAttribute("aria-selected") === "true");
}

afterEach(cleanup);

describe("the address decides the tab, and a tab changes the address", () => {
	test("the three tabs render, in order", () => {
		openAt("/review");

		expect(screen.getAllByRole("tab").map((tab) => tab.textContent)).toEqual([
			"Study",
			"Cards",
			"Decks",
		]);
	});

	test.each([
		["/review", "Study", "Nothing due"],
		["/review/study", "Study", "Nothing due"],
		["/review/cards", "Cards", "Make a deck first"],
		["/review/decks", "Decks", "No decks yet"],
		["/review/cards/", "Cards", "Make a deck first"],
	])("%s selects %s", async (path, tab, empty) => {
		openAt(path);

		expect(selectedTab()?.textContent).toBe(tab);
		expect(
			await within(screen.getByRole("tabpanel")).findByText(empty),
		).toBeTruthy();
	});

	test("a tab changes the address, and Back returns to the previous one", async () => {
		openAt("/review/decks");

		fireEvent.click(screen.getByRole("tab", { name: "Cards" }));

		expect(window.location.pathname).toBe("/review/cards");
		expect(selectedTab()?.textContent).toBe("Cards");

		fireEvent.click(screen.getByRole("tab", { name: "Study" }));

		expect(window.location.pathname).toBe("/review");
		expect(selectedTab()?.textContent).toBe("Study");

		window.history.back();

		await waitFor(() => expect(window.location.pathname).toBe("/review/cards"));
		await waitFor(() => expect(selectedTab()?.textContent).toBe("Cards"));

		window.history.back();

		await waitFor(() => expect(window.location.pathname).toBe("/review/decks"));
		await waitFor(() => expect(selectedTab()?.textContent).toBe("Decks"));
	});

	test.each(["/review/nonsense", "/review/cards/deeper"])(
		"an unknown section, %s, shows the not found state",
		(path) => {
			openAt(path);

			expect(selectedTab()).toBeUndefined();
			expect(screen.queryByRole("tabpanel")).toBeNull();
			expect(screen.getByText("There is no such section")).toBeTruthy();
			const back = screen.getByRole("link", { name: "Go to Study" });
			expect(back.getAttribute("href")).toBe("/review");
		},
	);

	test("the page names itself", () => {
		openAt("/review");

		expect(screen.getByRole("heading", { level: 1 }).textContent).toBe(
			"Review",
		);
		expect(
			screen.getByText(
				"Cards that come back to you, so what you mark as worth remembering sticks.",
			),
		).toBeTruthy();
	});
});

describe("the top bar names the section", () => {
	afterEach(() => {
		for (const nav of document.querySelectorAll("platform-nav")) nav.remove();
	});

	function crumb() {
		return document.querySelector("platform-nav")?.getAttribute("crumb");
	}

	function withNav() {
		document.body.append(document.createElement("platform-nav"));
	}

	test("the crumb is Review and the section, and follows a tab", async () => {
		withNav();
		openAt("/review");

		expect(crumb()).toBe("Review / Study");
		fireEvent.click(screen.getByRole("tab", { name: "Cards" }));
		await waitFor(() => expect(crumb()).toBe("Review / Cards"));
	});

	test("a study session is Study's", () => {
		withNav();
		openAt("/review/study?deck=1");

		expect(crumb()).toBe("Review / Study");
	});

	test("an unknown address leaves the bar to name Review", () => {
		withNav();
		document.querySelector("platform-nav")?.setAttribute("crumb", "Old");
		openAt("/review/nothing");

		expect(document.querySelector("platform-nav")?.hasAttribute("crumb")).toBe(
			false,
		);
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
		await waitFor(() =>
			expect(
				screen
					.getByRole("tab", { name: "Decks" })
					.getAttribute("aria-selected"),
			).toBe("true"),
		);
	});

	test("a link elsewhere is left to the browser", () => {
		openAt("/review");

		expect(go("/canary")).toBe(false);
		expect(go("/review/nothing/here")).toBe(false);
		expect(window.location.pathname).toBe("/review");
	});
});
