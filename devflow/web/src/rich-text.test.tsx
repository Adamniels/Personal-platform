import {
	act,
	cleanup,
	fireEvent,
	render,
	screen,
	within,
} from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, test, vi } from "vitest";
import { RichText, ticksKey } from "./rich-text";

const STEP = [
	"# Rotate the keys",
	"",
	"Do this **before** Friday, see [the runbook](https://example.com/runbook).",
	"",
	"## What to do",
	"",
	"1. Open the vault",
	"2. Run `vault rotate`",
	"",
	"- [ ] Tell the team",
	"- [x] Book the room",
	"",
	"- a plain point",
	"- another",
	"",
	"```sh",
	"vault rotate --all",
	"vault status",
	"```",
].join("\n");

afterEach(() => {
	cleanup();
	localStorage.clear();
	vi.restoreAllMocks();
});

beforeEach(() => localStorage.clear());

describe("a step's text", () => {
	test("the text shows headings, lists, code and links", () => {
		const { container } = render(<RichText text={STEP} tickKey="p/12" />);

		// The headings, under the page's own, in order without a gap.
		expect(
			screen.getByRole("heading", { name: "Rotate the keys", level: 3 }),
		).toBeTruthy();
		expect(
			screen.getByRole("heading", { name: "What to do", level: 4 }),
		).toBeTruthy();

		// A paragraph with bold and a link that opens in a new tab.
		expect(container.querySelector("strong")?.textContent).toBe("before");
		const link = screen.getByRole("link", { name: "the runbook" });
		expect(link.getAttribute("href")).toBe("https://example.com/runbook");
		expect(link.getAttribute("target")).toBe("_blank");
		expect(link.getAttribute("rel")).toBe("noreferrer");

		// A numbered list and a task list, each item with a checkbox; a bullet
		// list without.
		const lists = screen.getAllByRole("list");
		expect(lists.map((list) => list.tagName)).toEqual(["OL", "UL", "UL"]);
		expect(
			within(lists[0] as HTMLElement).getAllByRole("checkbox"),
		).toHaveLength(2);
		expect(
			screen.getByRole("checkbox", { name: "Run vault rotate" }),
		).toBeTruthy();
		expect(container.querySelector("li code")?.textContent).toBe(
			"vault rotate",
		);
		const tasks = within(lists[1] as HTMLElement).getAllByRole("checkbox");
		expect(tasks.map((box) => (box as HTMLInputElement).checked)).toEqual([
			false,
			true,
		]);
		expect(within(lists[2] as HTMLElement).queryAllByRole("checkbox")).toEqual(
			[],
		);
		expect(
			within(lists[2] as HTMLElement).getAllByRole("listitem"),
		).toHaveLength(2);

		// A fenced block, as written.
		expect(container.querySelector("pre code")?.textContent).toBe(
			"vault rotate --all\nvault status",
		);
	});

	test("markup in the text stays text", () => {
		const text = [
			'<script>alert("x")</script>',
			"",
			"![a picture](https://example.com/x.png)",
			"",
			"[run me](javascript:alert(1)) and [plain](http://example.com)",
			"",
			'<img src="x" onerror="alert(1)">',
		].join("\n");
		const { container } = render(<RichText text={text} tickKey="p/12" />);

		expect(container.querySelector("script")).toBeNull();
		expect(container.querySelector("img")).toBeNull();
		expect(container.querySelectorAll("a")).toHaveLength(0);
		expect(container.textContent).toContain('<script>alert("x")</script>');
		expect(container.textContent).toContain(
			"![a picture](https://example.com/x.png)",
		);
		expect(container.textContent).toContain("[run me](javascript:alert(1))");
		expect(container.textContent).toContain("[plain](http://example.com)");
		expect(container.textContent).toContain('<img src="x" onerror="alert(1)">');
	});

	test("a code block can be copied", async () => {
		const writeText = vi.fn().mockResolvedValue(undefined);
		Object.defineProperty(navigator, "clipboard", {
			value: { writeText },
			configurable: true,
		});
		render(<RichText text={STEP} tickKey="p/12" />);

		await act(async () => {
			fireEvent.click(screen.getByRole("button", { name: "Copy" }));
		});
		expect(writeText).toHaveBeenCalledWith("vault rotate --all\nvault status");
		expect(screen.getByRole("button", { name: "Copied" })).toBeTruthy();
	});

	test("ticks are remembered in this browser", () => {
		const first = render(<RichText text={STEP} tickKey="p/12" />);
		fireEvent.click(screen.getByRole("checkbox", { name: "Open the vault" }));
		fireEvent.click(screen.getByRole("checkbox", { name: "Book the room" }));
		first.unmount();

		// Drawn again, as after a reload: the ticks are as they were left.
		const again = render(<RichText text={STEP} tickKey="p/12" />);
		const ticked = () =>
			screen
				.getAllByRole("checkbox")
				.map((box) => (box as HTMLInputElement).checked);
		expect(ticked()).toEqual([true, false, false, false]);
		expect(localStorage.getItem(ticksKey("p/12", STEP))).not.toBeNull();
		again.unmount();

		// Another step keeps its own, and an edited text starts over.
		render(<RichText text={STEP} tickKey="p/13" />);
		expect(ticked()).toEqual([false, false, false, true]);
		cleanup();
		render(<RichText text={`${STEP}\n`} tickKey="p/12" />);
		expect(ticked()).toEqual([false, false, false, true]);
	});
});
