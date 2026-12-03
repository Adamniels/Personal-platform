import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { useState } from "react";
import { afterEach, describe, expect, it, vi } from "vitest";
import {
	Menu,
	MenuGroup,
	MenuItem,
	MenuLink,
	MenuRadio,
	MenuSeparator,
} from "../index";

afterEach(cleanup);

/** A held card's menu, as the board gives it, with a priority to choose. */
function Harness({
	onSelect = () => {},
	busy = false,
}: {
	onSelect?: (name: string) => void;
	busy?: boolean;
}) {
	const [priority, setPriority] = useState("normal");
	return (
		<>
			<p>Outside</p>
			<Menu label="Actions for #560" busy={busy}>
				<MenuItem onSelect={() => onSelect("release")}>Release</MenuItem>
				<MenuItem onSelect={() => onSelect("backlog")}>
					Back to Backlog
				</MenuItem>
				<MenuSeparator />
				<MenuGroup label="Priority">
					{["high", "normal", "low"].map((each) => (
						<MenuRadio
							key={each}
							checked={priority === each}
							onSelect={() => setPriority(each)}
						>
							{each[0]?.toUpperCase() + each.slice(1)}
						</MenuRadio>
					))}
				</MenuGroup>
				<MenuSeparator />
				<MenuLink href="https://github.com/o/r/issues/560">
					Open on GitHub
				</MenuLink>
			</Menu>
		</>
	);
}

const trigger = () => screen.getByRole("button", { name: "Actions for #560" });
const menu = () => screen.queryByRole("menu");

function press(key: string) {
	const focused = document.activeElement;
	if (!focused) throw new Error("nothing is focused");
	fireEvent.keyDown(focused, { key });
}

describe("Menu opens, moves by arrow keys and closes on Escape", () => {
	it("is a button that says it opens a menu, and the menu its items", () => {
		render(<Harness />);

		const button = trigger();
		expect(button.getAttribute("aria-haspopup")).toBe("menu");
		expect(button.getAttribute("aria-expanded")).toBe("false");
		expect(button.getAttribute("type")).toBe("button");
		expect(menu()).toBeNull();

		fireEvent.click(button);
		expect(button.getAttribute("aria-expanded")).toBe("true");
		const opened = screen.getByRole("menu", { name: "Actions for #560" });
		expect(button.getAttribute("aria-controls")).toBe(opened.id);
		expect(
			screen.getAllByRole("menuitem").map((item) => item.textContent),
		).toEqual(["Release", "Back to Backlog", "Open on GitHub"]);
		// The link is a real link, opened beside the page.
		const link = screen.getByRole("menuitem", { name: "Open on GitHub" });
		expect(link.tagName).toBe("A");
		expect(link.getAttribute("href")).toBe("https://github.com/o/r/issues/560");
		// A group with its heading, of radio items, the chosen one checked.
		const group = screen.getByRole("group", { name: "Priority" });
		expect(group).toBeTruthy();
		const radios = screen.getAllByRole("menuitemradio");
		expect(radios.map((item) => item.textContent)).toEqual([
			"High",
			"Normal",
			"Low",
		]);
		expect(radios.map((item) => item.getAttribute("aria-checked"))).toEqual([
			"false",
			"true",
			"false",
		]);
		expect(screen.getAllByRole("separator")).toHaveLength(2);
	});

	it("moves focus with the arrow keys, Home and End, wrapping", () => {
		render(<Harness />);

		trigger().focus();
		fireEvent.click(trigger());
		const focused = () => document.activeElement?.textContent;
		// Opening focuses the first item.
		expect(focused()).toBe("Release");
		press("ArrowDown");
		expect(focused()).toBe("Back to Backlog");
		press("ArrowDown");
		expect(focused()).toBe("High");
		press("ArrowDown");
		press("ArrowDown");
		press("ArrowDown");
		expect(focused()).toBe("Open on GitHub");
		press("ArrowDown");
		expect(focused()).toBe("Release");
		press("ArrowUp");
		expect(focused()).toBe("Open on GitHub");
		press("Home");
		expect(focused()).toBe("Release");
		press("End");
		expect(focused()).toBe("Open on GitHub");
		// Only the focused item is in the tab order: every item is -1, so Tab
		// leaves the menu.
		for (const item of [
			...screen.getAllByRole("menuitem"),
			...screen.getAllByRole("menuitemradio"),
		]) {
			expect(item.getAttribute("tabindex")).toBe("-1");
		}
	});

	it("opens from the keyboard at either end", () => {
		render(<Harness />);

		trigger().focus();
		press("ArrowDown");
		expect(menu()).not.toBeNull();
		expect(document.activeElement?.textContent).toBe("Release");
		press("Escape");

		trigger().focus();
		press("ArrowUp");
		expect(document.activeElement?.textContent).toBe("Open on GitHub");
	});

	it("closes on Escape and gives focus back to its button", () => {
		render(<Harness />);

		trigger().focus();
		fireEvent.click(trigger());
		press("ArrowDown");
		press("Escape");
		expect(menu()).toBeNull();
		expect(trigger().getAttribute("aria-expanded")).toBe("false");
		expect(document.activeElement).toBe(trigger());
	});

	it("closes on choosing, calling the item, and gives focus back", () => {
		const onSelect = vi.fn();
		render(<Harness onSelect={onSelect} />);

		fireEvent.click(trigger());
		fireEvent.click(screen.getByRole("menuitem", { name: "Release" }));
		expect(onSelect).toHaveBeenCalledWith("release");
		expect(menu()).toBeNull();
		expect(document.activeElement).toBe(trigger());

		// A radio item is chosen the same way, and shows its check next time.
		fireEvent.click(trigger());
		fireEvent.click(screen.getByRole("menuitemradio", { name: "High" }));
		expect(menu()).toBeNull();
		fireEvent.click(trigger());
		expect(
			screen
				.getByRole("menuitemradio", { name: "High" })
				.getAttribute("aria-checked"),
		).toBe("true");
	});

	it("closes as its link is followed", () => {
		render(<Harness />);

		fireEvent.click(trigger());
		const link = screen.getByRole("menuitem", { name: "Open on GitHub" });
		// jsdom does not navigate; the page's own handler stops it anyway.
		link.addEventListener("click", (event) => event.preventDefault());
		fireEvent.click(link);
		expect(menu()).toBeNull();
		expect(document.activeElement).toBe(trigger());
	});

	it("closes on a click outside, leaving focus where it went", () => {
		render(<Harness />);

		fireEvent.click(trigger());
		expect(menu()).not.toBeNull();
		// A press inside keeps it open.
		fireEvent.pointerDown(screen.getByRole("menuitem", { name: "Release" }));
		expect(menu()).not.toBeNull();
		fireEvent.pointerDown(screen.getByText("Outside"));
		expect(menu()).toBeNull();
	});

	it("closes when Tab leaves it", () => {
		render(<Harness />);

		fireEvent.click(trigger());
		press("Tab");
		expect(menu()).toBeNull();
	});

	it("is disabled while busy, and says so", () => {
		render(<Harness busy />);

		const button = trigger();
		// Still focusable, so focus is not lost while the action runs.
		expect(button.getAttribute("aria-disabled")).toBe("true");
		expect(button.hasAttribute("disabled")).toBe(false);
		const said = button.getAttribute("aria-describedby");
		expect(said).toBeTruthy();
		expect(document.getElementById(said ?? "")?.textContent).toBe("Under way");
		fireEvent.click(button);
		expect(menu()).toBeNull();
		button.focus();
		press("ArrowDown");
		expect(menu()).toBeNull();
	});
});
