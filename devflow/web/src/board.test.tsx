import {
	cleanup,
	fireEvent,
	render,
	screen,
	within,
} from "@testing-library/react";
import { afterEach, describe, expect, test } from "vitest";
import {
	type Board,
	type BoardCard,
	type BoardLane,
	BoardPanel,
	laneStatus,
	NO_CARDS,
	NOT_READ,
} from "./board";
import styles from "./board.module.css";
import css from "./board.module.css?raw";

afterEach(cleanup);

const ID = "0190a8f0-0000-7000-8000-000000000001";
const ISSUES = "https://github.com/Adamniels/Personal-platform/issues";

const card = (
	number: number,
	column: string,
	line: string,
	more: Partial<BoardCard> = {},
): BoardCard => ({
	number,
	title: `Card ${number}`,
	web_url: `${ISSUES}/${number}`,
	card: true,
	column,
	line,
	tags: [],
	actions: [],
	merge: null,
	...more,
});

const lane = (
	number: number | null,
	state: string | null,
	cards: BoardCard[],
	more: Partial<BoardLane> = {},
): BoardLane => ({
	kind: number === null ? "own" : "feature",
	number,
	title: number === null ? "On their own" : `Feature title ${number}`,
	web_url: number === null ? null : `${ISSUES}/${number}`,
	state,
	progress: null,
	collapsed: false,
	merged_on: null,
	actions: [],
	cards,
	...more,
});

const COLUMNS = (counts: number[]): Board["columns"] =>
	["backlog", "queued", "in_progress", "needs_you", "done"].map((key, at) => ({
		key,
		count: counts[at] ?? 0,
	}));

/** A feature being built, a feature not started, a finished one and the
 * cards on their own, as the route orders them. */
const BOARD: Board = {
	columns: COLUMNS([2, 2, 1, 2, 3]),
	lanes: [
		lane(
			540,
			"building",
			[
				card(545, "queued", "Waits for #544"),
				card(544, "in_progress", "Review, round 2 of 3"),
				card(543, "needs_you", "Approved. Waits for your merge", {
					tags: ["For my review"],
				}),
				card(542, "done", "Merged · 1 Dec"),
			],
			{ progress: { merged: 2, total: 6 } },
		),
		lane(550, "not_started", [
			card(551, "backlog", "Not started", { card: false }),
			card(552, "backlog", "Waits for #551", { tags: ["Your step"] }),
		]),
		lane(516, "merged", [card(517, "done", "Merged · 2 Dec")], {
			progress: { merged: 1, total: 1 },
			collapsed: true,
			merged_on: "2 Dec",
		}),
		lane(null, null, [
			card(560, "queued", "Held", { tags: ["Held"] }),
			card(564, "needs_you", "Nothing blocks it", { tags: ["Your step"] }),
			card(558, "done", "Closed by hand · 29 Nov", { card: false }),
		]),
	],
};

function renderBoard(board: Board | null | undefined = BOARD) {
	render(<BoardPanel project={ID} board={board} />);
}

const board = () => screen.getByRole("region", { name: "Board" });
const laneOf = (name: string) => within(board()).getByRole("region", { name });
/** A lane's cell of one column, by the column's name. */
const cell = (lane: HTMLElement, column: string) =>
	within(lane).getByRole("group", { name: column });

/** The rule a selector's block holds in the board's CSS, outside any media
 * query when `phone` is false. */
const rule = (selector: string, phone = false): string => {
	const escaped = selector.replace(/[.*+?^${}()|[\]\\]/g, "\\$&");
	const phoneAt = css.indexOf("@media (max-width: 639.98px)");
	const source = phone ? css.slice(phoneAt) : css.slice(0, phoneAt);
	return source.match(new RegExp(`${escaped}\\s*\\{([^}]*)\\}`))?.[1] ?? "";
};

describe("the board", () => {
	test("board shows five columns and a lane per feature", () => {
		renderBoard();

		// One card: a header row of the five columns, each with its count.
		const header = within(board()).getByRole("list", { name: "Columns" });
		expect(
			within(header)
				.getAllByRole("listitem")
				.map((column) => column.textContent),
		).toEqual(["Backlog2", "Queued2", "In progress1", "Needs you2", "Done3"]);
		expect(rule(".columnName")).toMatch(/font-weight:\s*600/);
		expect(rule(".columnName")).toMatch(/color:\s*var\(--text-2\)/);
		expect(rule(".count")).toMatch(/font-family:\s*var\(--font-mono\)/);

		// A lane per feature, in the route's order, "On their own" last.
		const lanes = within(board())
			.getAllByRole("region")
			.map((each) => each.getAttribute("aria-label"));
		expect(lanes).toEqual([
			"Feature #540",
			"Feature #550",
			"Feature #516",
			"On their own",
		]);

		// A feature's header: its number, its title linking to its page, its
		// state and its steps.
		const building = laneOf("Feature #540");
		expect(within(building).getByText("Feature #540")).toBeTruthy();
		const title = within(building).getByRole("link", {
			name: "Feature title 540",
		});
		expect(title.getAttribute("href")).toBe(
			`/devflow/projects/${ID}/features/540`,
		);
		expect(title.classList.contains(styles.laneTitle as string)).toBe(true);
		expect(rule(".laneTitle")).toMatch(/font-size:\s*var\(--text-h2-size\)/);
		expect(within(building).getByText("Building")).toBeTruthy();
		expect(
			within(building).getByRole("img", { name: "2 of 6 merged" }),
		).toBeTruthy();
		expect(within(building).getByText("2 of 6 merged")).toBeTruthy();
		const notStarted = laneOf("Feature #550");
		expect(
			within(notStarted).getByText("Not started", { selector: "span" }),
		).toBeTruthy();
		// No steps for a feature with no cards counted.
		expect(within(notStarted).queryByRole("img")).toBeNull();

		// Every lane has the five cells, each named by its column, holding
		// its cards in their order.
		expect(within(building).getAllByRole("group")).toHaveLength(5);
		expect(
			within(cell(building, "Queued")).getByRole("link", { name: "#545" }),
		).toBeTruthy();
		expect(
			within(cell(building, "In progress")).getByRole("link", {
				name: "#544",
			}),
		).toBeTruthy();
		expect(
			within(cell(building, "Backlog")).queryAllByRole("listitem"),
		).toEqual([]);

		// The five columns share the width equally, in the header and in
		// every lane; on phone each lane's cells stack, each with its name.
		expect(rule(".grid")).toMatch(
			/grid-template-columns:\s*repeat\(5,\s*minmax\(0,\s*1fr\)\)/,
		);
		expect(rule(".cell")).toMatch(/background:\s*var\(--surface-2\)/);
		expect(rule(".cell")).toMatch(/border-radius:\s*var\(--radius-md\)/);
		expect(rule(".cell")).toMatch(/padding:\s*var\(--space-2\)/);
		expect(rule(".cell")).toMatch(/gap:\s*var\(--space-2\)/);
		expect(rule(".cellName")).toMatch(/display:\s*none/);
		expect(rule(".grid", true)).toMatch(
			/grid-template-columns:\s*minmax\(0,\s*1fr\)/,
		);
		expect(rule(".columns", true)).toMatch(/display:\s*none/);
		expect(rule(".cellName", true)).toMatch(/display:\s*block/);
	});

	test("each lane's state is said in the feature's words, in the four tones the slice gives", () => {
		expect(laneStatus("building")).toEqual({
			word: "Building",
			tone: "running",
		});
		expect(laneStatus("fixing")).toEqual({ word: "Fixing", tone: "running" });
		expect(laneStatus("waiting_for_owner")).toEqual({
			word: "Waiting for you",
			tone: "needs-you",
		});
		expect(laneStatus("ready")).toEqual({
			word: "Ready for you",
			tone: "needs-you",
		});
		expect(laneStatus("merged")).toEqual({ word: "Merged", tone: "done" });
		expect(laneStatus("not_started")).toEqual({
			word: "Not started",
			tone: "idle",
		});
		expect(laneStatus("queued")).toEqual({ word: "Queued", tone: "idle" });
		expect(laneStatus("ignored")).toEqual({ word: "Ignored", tone: "idle" });
	});

	test("a card links to its page and shows its line and tags", () => {
		renderBoard({
			...BOARD,
			lanes: [
				...BOARD.lanes.slice(0, 3),
				lane(null, null, [
					...(BOARD.lanes[3]?.cards ?? []),
					card(570, "backlog", "Not started", {
						title: "<b>Not bold</b>",
						web_url: "javascript:alert(1)",
						card: false,
					}),
				]),
			],
		});

		// The number in mono and the title, both linking to the card's page.
		const needsYou = within(cell(laneOf("Feature #540"), "Needs you"));
		const item = needsYou.getByRole("listitem");
		const number = within(item).getByRole("link", { name: "#543" });
		expect(number.getAttribute("href")).toBe(
			`/devflow/projects/${ID}/cards/543`,
		);
		expect(number.classList.contains(styles.number as string)).toBe(true);
		expect(rule(".number")).toMatch(/font-family:\s*var\(--font-mono\)/);
		const title = within(item).getByRole("link", { name: "Card 543" });
		expect(title.getAttribute("href")).toBe(
			`/devflow/projects/${ID}/cards/543`,
		);
		expect(rule(".cardTitle")).toMatch(/font-weight:\s*500/);

		// Its line, small and --text-2, and its tags as badges.
		const line = within(item).getByText("Approved. Waits for your merge");
		expect(line.classList.contains(styles.line as string)).toBe(true);
		expect(rule(".line")).toMatch(/color:\s*var\(--text-2\)/);
		expect(within(item).getByText("For my review")).toBeTruthy();

		// A card that needs the owner has the accent outline; one that does not
		// has none.
		expect(item.classList.contains(styles.needsYou as string)).toBe(true);
		expect(rule(".needsYou")).toMatch(/border-color:\s*var\(--accent-border\)/);
		const queued = within(cell(laneOf("Feature #540"), "Queued")).getByRole(
			"listitem",
		);
		expect(queued.classList.contains(styles.needsYou as string)).toBe(false);

		// "Your step" in the needs you colours, other tags neutral.
		const own = laneOf("On their own");
		const step = within(cell(own, "Needs you")).getByText("Your step");
		expect(step.classList.contains(styles.yourStep as string)).toBe(true);
		expect(rule(".yourStep")).toMatch(/background:\s*var\(--accent-soft\)/);
		expect(rule(".yourStep")).toMatch(/color:\s*var\(--accent-text\)/);
		const held = within(cell(own, "Queued")).getByText("Held", {
			selector: "span",
		});
		expect(held.classList.contains(styles.yourStep as string)).toBe(false);

		// An issue that is no card has no card's page: it links to the issue on
		// GitHub, and an address that is not https is no link at all.
		const closed = within(cell(own, "Done")).getByRole("link", {
			name: "#558",
		});
		expect(closed.getAttribute("href")).toBe(`${ISSUES}/558`);
		const backlog = within(cell(own, "Backlog"));
		expect(backlog.queryByRole("link")).toBeNull();
		expect(backlog.getByText("#570")).toBeTruthy();
		// A title from GitHub is shown as text.
		expect(backlog.getByText("<b>Not bold</b>")).toBeTruthy();
	});

	test("a lane collapses and expands", () => {
		renderBoard();

		// The chevron hides a lane's cards and says which in its label.
		const building = laneOf("Feature #540");
		const hide = within(building).getByRole("button", {
			name: "Hide the cards of Feature #540",
		});
		expect(hide.getAttribute("aria-expanded")).toBe("true");
		fireEvent.click(hide);
		expect(within(building).queryAllByRole("group")).toEqual([]);
		expect(within(building).queryByRole("link", { name: "#544" })).toBeNull();
		const show = within(building).getByRole("button", {
			name: "Show the cards of Feature #540",
		});
		expect(show.getAttribute("aria-expanded")).toBe("false");
		// Its header stays.
		expect(
			within(building).getByRole("link", { name: "Feature title 540" }),
		).toBeTruthy();
		fireEvent.click(show);
		expect(within(building).getAllByRole("group")).toHaveLength(5);

		// The cards on their own collapse too.
		fireEvent.click(
			within(laneOf("On their own")).getByRole("button", {
				name: "Hide the cards on their own",
			}),
		);
		expect(within(laneOf("On their own")).queryAllByRole("group")).toEqual([]);

		// A finished feature starts collapsed, one line: its title, Merged and
		// its date.
		const finished = laneOf("Feature #516");
		expect(within(finished).queryAllByRole("group")).toEqual([]);
		expect(
			within(finished).getByRole("button", {
				name: "Show the cards of Feature #516",
			}),
		).toBeTruthy();
		expect(within(finished).getByText("Feature title 516")).toBeTruthy();
		expect(within(finished).getByText("Merged · 2 Dec")).toBeTruthy();
		expect(within(finished).queryByRole("img")).toBeNull();
		fireEvent.click(
			within(finished).getByRole("button", {
				name: "Show the cards of Feature #516",
			}),
		);
		expect(within(finished).getAllByRole("group")).toHaveLength(5);
		expect(within(finished).getByRole("link", { name: "#517" })).toBeTruthy();
	});

	test("says why there is no board", () => {
		renderBoard(null);
		expect(screen.getByRole("alert").textContent).toBe(NOT_READ);
		cleanup();

		renderBoard({ columns: COLUMNS([]), lanes: [lane(null, null, [])] });
		expect(screen.getByText("No cards yet")).toBeTruthy();
		expect(screen.getByText(NO_CARDS)).toBeTruthy();
		cleanup();

		// Nothing before the board answers.
		render(<BoardPanel project={ID} />);
		expect(screen.queryByRole("region", { name: "Board" })).toBeNull();
		expect(screen.queryByRole("alert")).toBeNull();
	});
});
