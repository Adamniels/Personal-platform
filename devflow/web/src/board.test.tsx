import { ToastProvider } from "@platform/ui";
import {
	act,
	cleanup,
	fireEvent,
	render,
	screen,
	within,
} from "@testing-library/react";
import { afterEach, describe, expect, test, vi } from "vitest";
import { EXPIRED, type LinkState, UNLINKED } from "./actions";
import { ApiError } from "./api/client";
import {
	type Board,
	type BoardActionsApi,
	type BoardCard,
	type BoardLane,
	BoardPanel,
	laneStatus,
	NO_CARDS,
	NOT_READ,
} from "./board";
import styles from "./board.module.css";
import css from "./board.module.css?raw";
import { STOPPED_PROJECT } from "./owner-actions";

// jsdom has HTMLDialogElement and its `open` attribute, but neither showModal
// nor close. These stand in for the browser's, as claude-login.test.tsx's do.
HTMLDialogElement.prototype.showModal ??= function (this: HTMLDialogElement) {
	this.open = true;
	this.querySelector("button")?.focus();
};
HTMLDialogElement.prototype.close ??= function (this: HTMLDialogElement) {
	if (!this.open) return;
	this.open = false;
	this.dispatchEvent(new Event("close"));
};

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
	whole_feature: false,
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

/** The board's actions as a test's own, each answering at once unless a
 * test says otherwise. */
const actions = (): BoardActionsApi & { reload: () => Promise<void> } => ({
	actOnBoard: vi.fn(() => Promise.resolve()),
	mergeCard: vi.fn(() => Promise.resolve()),
	sendBackCard: vi.fn(() => Promise.resolve()),
	reload: vi.fn(() => Promise.resolve()),
});

function renderBoard(
	board: Board | null | undefined = BOARD,
	api: ReturnType<typeof actions> = actions(),
	{
		link = "linked",
		stopped = false,
	}: { link?: LinkState; stopped?: boolean } = {},
) {
	const view = render(
		<ToastProvider>
			<BoardPanel
				project={ID}
				board={board}
				api={api}
				reload={api.reload}
				link={link}
				stopped={stopped}
			/>
		</ToastProvider>,
	);
	return {
		api,
		rerender: (next: Board) =>
			view.rerender(
				<ToastProvider>
					<BoardPanel
						project={ID}
						board={next}
						api={api}
						reload={api.reload}
						link={link}
						stopped={stopped}
					/>
				</ToastProvider>,
			),
	};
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
	test("a merged feature with my step still open stays among the lanes", () => {
		renderBoard({
			columns: COLUMNS([0, 0, 0, 1, 2]),
			lanes: [
				lane(
					516,
					"merged",
					[
						card(517, "done", "Merged · 2 Dec"),
						card(518, "needs_you", "Nothing blocks it", {
							tags: ["Your step"],
						}),
					],
					{ progress: { merged: 1, total: 2 }, merged_on: "2 Dec" },
				),
				lane(null, null, []),
			],
		});

		// Not folded into the finished features, but a lane of its own, its
		// step in Needs you rather than among its done cards.
		expect(screen.queryByText(/Finished features/)).toBeNull();
		const merged = laneOf("Feature #516");
		expect(within(cell(merged, "Needs you")).getByText("#518")).toBeTruthy();
		expect(within(cell(merged, "Done")).queryByText("#518")).toBeNull();
	});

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

		// A lane per feature with work left, in the route's order, then "On
		// their own"; the finished feature is in the list under them.
		const lanes = within(board())
			.getAllByRole("region")
			.map((each) => each.getAttribute("aria-label"));
		expect(lanes).toEqual(["Feature #540", "Feature #550", "On their own"]);
		expect(screen.getByText("Finished features (1)")).toBeTruthy();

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
		// every lane; the tabs that stand for the header on phone are not
		// drawn from 640px.
		expect(rule(".grid")).toMatch(
			/grid-template-columns:\s*repeat\(5,\s*minmax\(0,\s*1fr\)\)/,
		);
		expect(rule(".cell")).toMatch(/background:\s*var\(--surface-2\)/);
		expect(rule(".cell")).toMatch(/border-radius:\s*var\(--radius-md\)/);
		expect(rule(".cell")).toMatch(/padding:\s*var\(--space-2\)/);
		expect(rule(".cell")).toMatch(/gap:\s*var\(--space-2\)/);
		expect(rule('.tabs > [role="tablist"]')).toMatch(/display:\s*none/);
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

	test("the whole feature's card links to the feature's page", () => {
		const whole = (number: number, column: string, line: string) =>
			card(number, column, line, {
				title: "The whole feature",
				card: false,
				whole_feature: true,
			});
		renderBoard({
			columns: COLUMNS([1, 0, 0, 1, 2]),
			lanes: [
				lane(
					600,
					"waiting_for_owner",
					[
						card(601, "done", "Merged · 12 Dec"),
						card(602, "done", "Merged · 13 Dec"),
						whole(600, "needs_you", "Review rounds used up"),
					],
					{ progress: { merged: 2, total: 2 }, actions: ["review"] },
				),
				lane(610, "not_started", [
					whole(610, "backlog", "Waits for its cards"),
				]),
				lane(null, null, []),
			],
		});

		// Last in its lane, its line, and both its number and its title lead
		// to the feature's page.
		const feature = laneOf("Feature #600");
		const item = within(cell(feature, "Needs you")).getByRole("listitem");
		for (const name of ["Feature #600", "The whole feature"]) {
			expect(
				within(item).getByRole("link", { name }).getAttribute("href"),
			).toBe(`/devflow/projects/${ID}/features/600`);
		}
		expect(within(item).getByText("Review rounds used up")).toBeTruthy();

		// Told apart from a card, and still outlined when it needs the owner.
		expect(item.classList.contains(styles.wholeFeature as string)).toBe(true);
		expect(item.classList.contains(styles.needsYou as string)).toBe(true);
		expect(rule(".wholeFeature")).toMatch(
			/border-color:\s*var\(--border-strong\)/,
		);
		const built = within(cell(feature, "Done")).getAllByRole("listitem");
		for (const each of built) {
			expect(each.classList.contains(styles.wholeFeature as string)).toBe(
				false,
			);
		}

		// It offers nothing: no menu, no button, and it is not dragged. The
		// lane's own menu stays on its header.
		expect(within(item).queryByRole("button")).toBeNull();
		expect(item.getAttribute("draggable")).toBeNull();
		expect(
			within(feature).getAllByRole("button", { name: "Actions for #600" }),
		).toHaveLength(1);
		// The state beside the feature's title stays.
		expect(
			within(feature).getByText("Waiting for you", { selector: "span" }),
		).toBeTruthy();

		// A feature not started has no page yet: it leads to the parent on
		// GitHub.
		const notStarted = within(
			cell(laneOf("Feature #610"), "Backlog"),
		).getByRole("listitem");
		expect(
			within(notStarted)
				.getByRole("link", { name: "The whole feature" })
				.getAttribute("href"),
		).toBe(`${ISSUES}/610`);
		expect(within(notStarted).getByText("Waits for its cards")).toBeTruthy();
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
		const api = actions();
		render(
			<ToastProvider>
				<BoardPanel project={ID} api={api} reload={api.reload} link="linked" />
			</ToastProvider>,
		);
		expect(screen.queryByRole("region", { name: "Board" })).toBeNull();
		expect(screen.queryByRole("alert")).toBeNull();
	});
});

/** The board's tabs, which stand for its header row below 640px. */
const tabs = () => within(board()).getByRole("tablist", { name: "Columns" });
/** The tab of a column, by its name. */
const tab = (column: string) =>
	within(tabs()).getByRole("tab", { name: new RegExp(`^${column} \\d+$`) });

/** The columns whose cells a lane shows on phone, by their names: the cells
 * carrying the chosen mark, which the phone's rule alone shows. */
const shownOnPhone = (lane: HTMLElement): string[] =>
	within(lane)
		.queryAllByRole("group")
		.filter((each) => each.classList.contains(styles.chosen as string))
		.map((each) => each.getAttribute("aria-label") ?? "");

describe("the board on the phone", () => {
	test("on phone the board shows the chosen column only", () => {
		renderBoard();

		// The tabs: the five columns, each with its count.
		expect(
			within(tabs())
				.getAllByRole("tab")
				.map((each) => each.textContent),
		).toEqual([
			"Backlog 2",
			"Queued 2",
			"In progress 1",
			"Needs you 2",
			"Done 3",
		]);
		// Below 640px the header row gives way to them, at the full width, as
		// the package draws them on phone.
		expect(rule(".columns", true)).toMatch(/display:\s*none/);
		expect(rule('.tabs > [role="tablist"]', true)).toMatch(/display:\s*flex/);
		// Each tab's count under its label, so the label has the tab's width.
		expect(rule('.tabs [role="tab"]', true)).toMatch(
			/flex-direction:\s*column/,
		);
		// They hold the lanes as the chosen tab's panel.
		const panel = within(board()).getByRole("tabpanel");
		expect(within(panel).getAllByRole("region")).toHaveLength(3);

		// Each lane shows only the chosen column's cell, here Needs you, in
		// one column; the phone's rule hides every other cell.
		expect(tab("Needs you").getAttribute("aria-selected")).toBe("true");
		expect(shownOnPhone(laneOf("Feature #540"))).toEqual(["Needs you"]);
		expect(shownOnPhone(laneOf("On their own"))).toEqual(["Needs you"]);
		expect(rule(".grid", true)).toMatch(
			/grid-template-columns:\s*minmax\(0,\s*1fr\)/,
		);
		expect(rule(".cell", true)).toMatch(/display:\s*none/);
		expect(rule(".chosen", true)).toMatch(/display:\s*flex/);
		// From 640px every cell shows, whichever tab is chosen.
		expect(rule(".chosen")).toBe("");

		// Choosing Queued shows the queued cards in every lane that has them.
		fireEvent.click(tab("Queued"));
		expect(tab("Queued").getAttribute("aria-selected")).toBe("true");
		expect(tab("Needs you").getAttribute("aria-selected")).toBe("false");
		const building = laneOf("Feature #540");
		expect(shownOnPhone(building)).toEqual(["Queued"]);
		expect(
			within(cell(building, "Queued")).getByRole("link", { name: "#545" }),
		).toBeTruthy();
		expect(shownOnPhone(laneOf("On their own"))).toEqual(["Queued"]);

		// The chosen tab is the page's own: a new read keeps it.
		const api = actions();
		cleanup();
		const { rerender } = renderBoard(BOARD, api);
		fireEvent.click(tab("Done"));
		rerender({ ...BOARD, columns: COLUMNS([2, 2, 1, 3, 3]) });
		expect(tab("Done").getAttribute("aria-selected")).toBe("true");
	});

	test("the first tab is the one that needs you", () => {
		// Needs you, while it has a card.
		renderBoard();
		expect(tab("Needs you").getAttribute("aria-selected")).toBe("true");
		cleanup();

		// Else the first column that has one, here Queued.
		renderBoard({
			columns: COLUMNS([0, 1, 1, 0, 1]),
			lanes: [
				lane(540, "building", [
					card(545, "queued", "Waits for #544"),
					card(544, "in_progress", "Review, round 2 of 3"),
					card(542, "done", "Merged · 1 Dec"),
				]),
				lane(null, null, []),
			],
		});
		expect(tab("Queued").getAttribute("aria-selected")).toBe("true");
		expect(tab("Needs you").getAttribute("aria-selected")).toBe("false");
		expect(shownOnPhone(laneOf("Feature #540"))).toEqual(["Queued"]);
		cleanup();

		// Until the owner chooses, it follows the board: a card that comes to
		// need him on a later read chooses Needs you.
		const quiet: Board = {
			columns: COLUMNS([1, 0, 0, 0, 0]),
			lanes: [lane(null, null, [card(570, "backlog", "Not started")])],
		};
		const { rerender } = renderBoard(quiet);
		expect(tab("Backlog").getAttribute("aria-selected")).toBe("true");
		rerender({
			columns: COLUMNS([1, 0, 0, 1, 0]),
			lanes: [
				lane(null, null, [
					card(570, "backlog", "Not started"),
					card(571, "needs_you", "Nothing blocks it", {
						tags: ["Your step"],
					}),
				]),
			],
		});
		expect(tab("Needs you").getAttribute("aria-selected")).toBe("true");
	});

	test("a lane with nothing in the column folds", () => {
		renderBoard();

		// Needs you is chosen; the feature not started has nothing there: one
		// line in its region, "<title> has nothing here".
		const notStarted = laneOf("Feature #550");
		const line = within(notStarted).getByText(
			"Feature title 550 has nothing here",
		);
		expect(line.classList.contains(styles.nothingHere as string)).toBe(true);
		expect(notStarted.classList.contains(styles.nothing as string)).toBe(true);
		// A lane with a card in the column does not fold.
		const building = laneOf("Feature #540");
		expect(building.classList.contains(styles.nothing as string)).toBe(false);
		expect(within(building).queryByText(/has nothing here$/)).toBeNull();

		// On phone the line alone shows, in a bordered --surface box, its
		// header and its cells hidden; from 640px the line is never drawn.
		expect(rule(".nothingHere")).toMatch(/display:\s*none/);
		expect(rule(".nothingHere", true)).toMatch(/display:\s*block/);
		expect(rule(".nothingHere", true)).toMatch(
			/border:\s*1px solid var\(--border\)/,
		);
		expect(rule(".nothingHere", true)).toMatch(
			/background:\s*var\(--surface\)/,
		);
		expect(rule(".nothing > header", true)).toMatch(/display:\s*none/);
		expect(rule(".nothing > .grid", true)).toMatch(/display:\s*none/);

		// Choosing Backlog unfolds it, and folds the cards on their own, which
		// have nothing there.
		fireEvent.click(tab("Backlog"));
		expect(
			within(laneOf("Feature #550")).queryByText(/has nothing here$/),
		).toBeNull();
		expect(
			within(laneOf("On their own")).getByText("On their own has nothing here"),
		).toBeTruthy();
	});

	test("the board offers no merge for a card that cannot be merged", async () => {
		const api = actions();
		const waiting: Board = {
			...ACTING,
			lanes: [
				...ACTING.lanes,
				lane(600, "building", [
					// Waiting for the owner, its CI failed for good: no merge offered.
					card(
						601,
						"needs_you",
						"CI failed: lint, again after Dev flow ran its failed jobs again",
						{ actions: ["review", "send_back"], merge: null },
					),
				]),
			],
		};
		renderBoard(waiting, api);

		const cellOf = within(cell(laneOf("Feature #600"), "Needs you"));
		expect(
			cellOf.getByText(
				"CI failed: lint, again after Dev flow ran its failed jobs again",
			),
		).toBeTruthy();
		expect(cellOf.queryByRole("button", { name: "Merge #601" })).toBeNull();
		expect(openMenu(601)).not.toContain("Merge");
		expect(api.mergeCard).not.toHaveBeenCalled();
	});

	test("a card that needs you has its button", async () => {
		const api = actions();
		const merging: Board = {
			...ACTING,
			lanes: [
				...ACTING.lanes,
				lane(600, "building", [
					card(601, "needs_you", "Approved. Waits for your merge", {
						actions: ["review", "merge", "send_back"],
						merge: {
							head_commit: "0123456789abcdef0123456789abcdef01234567",
							pull_request_number: 91,
							base: "main",
							decisions: 0,
						},
					}),
				]),
			],
		};
		renderBoard(merging, api);

		// A card waiting for the owner's merge: Merge, primary on the first
		// such card of the page, secondary after it, each beside Open.
		const first = within(cell(laneOf("Feature #540"), "Needs you"));
		const merge = first.getByRole("button", { name: "Merge #543" });
		expect(merge.textContent).toBe("Merge");
		expect(merge.className).toMatch(/primary/);
		const open = first.getByRole("button", { name: "Open #543" });
		expect(open.textContent).toBe("Open");
		expect(open.className).toMatch(/secondary/);
		const later = within(cell(laneOf("Feature #600"), "Needs you"));
		expect(later.getByRole("button", { name: "Merge #601" }).className).toMatch(
			/secondary/,
		);

		// A step of the owner: Done, secondary, beside Open.
		const own = within(cell(laneOf("On their own"), "Needs you"));
		const done = own.getByRole("button", { name: "Mark as done #564" });
		expect(done.textContent).toBe("Mark as done");
		expect(done.className).toMatch(/secondary/);
		expect(own.getByRole("button", { name: "Open #564" })).toBeTruthy();

		// A card that does not need the owner has none.
		const queued = within(cell(laneOf("On their own"), "Queued"));
		expect(queued.queryByRole("button", { name: /^(Merge|Done|Open) / })).toBe(
			null,
		);

		// They show at every width, wrapping within the column; on phone a
		// button is --control-h, 44px high, which test_board_on_the_phone
		// measures.
		expect(rule(".cardButtons")).toMatch(/display:\s*flex/);
		expect(rule(".cardButtons")).toMatch(/flex-wrap:\s*wrap/);
		expect(rule(".cardButtons", true)).toBe("");

		// Merge acts as the menu's: the same confirmation, then the merge of
		// the commit the board showed.
		fireEvent.click(merge);
		const dialog = screen.getByRole("dialog", {
			name: "Merge #90 into main?",
		});
		fireEvent.click(within(dialog).getByRole("button", { name: "Merge" }));
		await settled();
		expect(api.mergeCard).toHaveBeenCalledWith(
			ID,
			543,
			"abcdef0123456789abcdef0123456789abcdef01",
		);

		// Done acts as the menu's: posted on the board's route at once.
		fireEvent.click(done);
		await settled();
		expect(api.actOnBoard).toHaveBeenCalledWith(ID, 564, "done", undefined);
		expect(api.reload).toHaveBeenCalled();

		// Open opens the card's page, and an issue that is no card's on
		// GitHub.
		const pushed = vi.spyOn(window.history, "pushState");
		fireEvent.click(open);
		expect(pushed).toHaveBeenLastCalledWith(
			null,
			"",
			`/devflow/projects/${ID}/cards/543`,
		);
		pushed.mockRestore();
		const opened = vi.spyOn(window, "open").mockReturnValue(null);
		fireEvent.click(own.getByRole("button", { name: "Open #564" }));
		expect(opened).toHaveBeenCalledWith(
			`${ISSUES}/564`,
			"_blank",
			"noreferrer",
		);
		opened.mockRestore();
	});
});

/** The board with what each card and lane offers, as the route gives it in
 * its own order: a feature being built, one not started, and the cards on
 * their own, a held one among them. */
const ACTING: Board = {
	columns: COLUMNS([1, 2, 1, 1, 1]),
	lanes: [
		lane(
			540,
			"building",
			[
				card(544, "in_progress", "Review, round 2 of 3", {
					actions: ["unreview"],
				}),
				card(543, "needs_you", "Approved. Waits for your merge", {
					actions: ["review", "merge", "send_back"],
					merge: {
						head_commit: "abcdef0123456789abcdef0123456789abcdef01",
						pull_request_number: 90,
						base: "main",
						decisions: 2,
					},
				}),
				card(542, "done", "Merged · 1 Dec"),
			],
			{ actions: ["review"], progress: { merged: 1, total: 3 } },
		),
		lane(550, "not_started", [card(551, "backlog", "Not started")], {
			actions: ["start", "review"],
		}),
		lane(null, null, [
			card(560, "queued", "Held", {
				tags: ["Held", "Priority low"],
				actions: ["back_to_backlog", "release", "review", "priority"],
			}),
			card(561, "queued", "Queued", {
				actions: ["back_to_backlog", "hold", "review", "priority"],
			}),
			card(564, "needs_you", "Nothing blocks it", {
				card: false,
				tags: ["Your step"],
				actions: ["review", "priority", "done"],
			}),
		]),
	],
};

/** ACTING read again once #561 is held: it offers Release in Hold's place. */
const HELD: Board = {
	...ACTING,
	lanes: ACTING.lanes.map((each) =>
		each.kind !== "own"
			? each
			: {
					...each,
					cards: each.cards.map((one) =>
						one.number === 561
							? {
									...one,
									line: "Held",
									tags: ["Held"],
									actions: ["back_to_backlog", "release", "review", "priority"],
								}
							: one,
					),
				},
	),
};

/** The "…" button of a card or a lane, by its number. */
const menuButton = (number: number) =>
	screen.getByRole("button", { name: `Actions for #${number}` });

/** Opens the menu of #number and answers what it lists, items and the
 * priority group's radios in their order. */
function openMenu(number: number): string[] {
	fireEvent.click(menuButton(number));
	const menu = screen.getByRole("menu", { name: `Actions for #${number}` });
	return itemsOf(menu).map((item) => item.textContent ?? "");
}

/** A menu's items, plain and radio, in their order. */
const itemsOf = (menu: HTMLElement): HTMLElement[] =>
	Array.from(menu.querySelectorAll<HTMLElement>('[role^="menuitem"]'));

/** Chooses an item in the open menu by its name. */
function choose(name: string) {
	const item = itemsOf(screen.getByRole("menu")).find(
		(each) => each.textContent === name,
	);
	if (item === undefined) throw new Error(`the menu has no ${name}`);
	fireEvent.click(item);
}

/** Waits for the promises an action chains to settle. */
const settled = () => new Promise((resolve) => setTimeout(resolve, 0));

describe("acting from the board", () => {
	test("the menu offers exactly the card's actions", () => {
		renderBoard(ACTING);

		// A held card on its own: Release, Back to Backlog, Mark for my review,
		// its priority and Open on GitHub, in the slice's order, not the
		// route's.
		expect(openMenu(560)).toEqual([
			"Release",
			"Back to Backlog",
			"Mark for my review",
			"High",
			"Normal",
			"Low",
			"Open on GitHub",
		]);
		const menu = screen.getByRole("menu");
		expect(within(menu).getByRole("group", { name: "Priority" })).toBeTruthy();
		// Its priority, read from its tag, is the checked one.
		expect(
			within(menu)
				.getAllByRole("menuitemradio")
				.map((item) => item.getAttribute("aria-checked")),
		).toEqual(["false", "false", "true"]);
		const github = within(menu).getByRole("menuitem", {
			name: "Open on GitHub",
		});
		expect(github.getAttribute("href")).toBe(`${ISSUES}/560`);
		expect(github.getAttribute("target")).toBe("_blank");
		fireEvent.keyDown(menu, { key: "Escape" });

		// A queued card offers Hold in Release's place.
		expect(openMenu(561)).toEqual([
			"Hold",
			"Back to Backlog",
			"Mark for my review",
			"High",
			"Normal",
			"Low",
			"Open on GitHub",
		]);
		fireEvent.keyDown(screen.getByRole("menu"), { key: "Escape" });

		// A card that has started offers only what it is offered.
		expect(openMenu(544)).toEqual(["Unmark", "Open on GitHub"]);
		fireEvent.keyDown(screen.getByRole("menu"), { key: "Escape" });
		expect(openMenu(543)).toEqual([
			"Mark for my review",
			"Merge",
			"Send back",
			"Open on GitHub",
		]);
		fireEvent.keyDown(screen.getByRole("menu"), { key: "Escape" });
		// The owner's step: Done before its priority.
		expect(openMenu(564)).toEqual([
			"Mark for my review",
			"Done",
			"High",
			"Normal",
			"Low",
			"Open on GitHub",
		]);
		fireEvent.keyDown(screen.getByRole("menu"), { key: "Escape" });
		// Nothing in Done but its link.
		expect(openMenu(542)).toEqual(["Open on GitHub"]);
		fireEvent.keyDown(screen.getByRole("menu"), { key: "Escape" });

		// A lane's menu lists its own actions the same way, and a lane not
		// started has "Start feature" on its header, a secondary button.
		expect(openMenu(550)).toEqual([
			"Start",
			"Mark for my review",
			"Open on GitHub",
		]);
		fireEvent.keyDown(screen.getByRole("menu"), { key: "Escape" });
		const start = within(laneOf("Feature #550")).getByRole("button", {
			name: "Start feature",
		});
		expect(start.className).not.toMatch(/primary/);
		expect(openMenu(540)).toEqual(["Mark for my review", "Open on GitHub"]);
		fireEvent.keyDown(screen.getByRole("menu"), { key: "Escape" });
		expect(
			within(laneOf("Feature #540")).queryByRole("button", {
				name: "Start feature",
			}),
		).toBeNull();
		// The cards on their own have no menu of their own on their header.
		const ownHeader = laneOf("On their own").querySelector("header");
		if (ownHeader === null) throw new Error("the lane has no header");
		expect(
			within(ownHeader).queryByRole("button", { name: /^Actions for #/ }),
		).toBeNull();
	});

	test("an action posts and the board reads again", async () => {
		const api = actions();
		let finish = () => {};
		vi.mocked(api.actOnBoard).mockImplementationOnce(
			() =>
				new Promise<void>((resolve) => {
					finish = resolve;
				}),
		);
		const { rerender } = renderBoard(ACTING, api);

		openMenu(561);
		choose("Hold");
		expect(api.actOnBoard).toHaveBeenCalledWith(ID, 561, "hold", undefined);
		// While it is under way the card's menu button is disabled, and says
		// so; the board is not read yet.
		expect(menuButton(561).getAttribute("aria-disabled")).toBe("true");
		expect(api.reload).not.toHaveBeenCalled();
		finish();
		await settled();
		expect(api.reload).toHaveBeenCalledTimes(1);
		// Until a read shows it held, the card still offers nothing.
		expect(menuButton(561).getAttribute("aria-disabled")).toBe("true");
		rerender(HELD);
		expect(menuButton(561).getAttribute("aria-disabled")).toBeNull();

		// A priority is posted with its value.
		openMenu(560);
		choose("High");
		expect(api.actOnBoard).toHaveBeenLastCalledWith(
			ID,
			560,
			"priority",
			"high",
		);
		await settled();

		// Done asks nothing.
		openMenu(564);
		choose("Done");
		expect(api.actOnBoard).toHaveBeenLastCalledWith(ID, 564, "done", undefined);
		await settled();

		// "Start feature" starts the lane's parent.
		fireEvent.click(
			within(laneOf("Feature #550")).getByRole("button", {
				name: "Start feature",
			}),
		);
		expect(api.actOnBoard).toHaveBeenLastCalledWith(
			ID,
			550,
			"start",
			undefined,
		);
		await settled();
		expect(api.reload).toHaveBeenCalledTimes(4);
	});

	test("Merge confirms with the card's commit and Send back takes a comment", async () => {
		const api = actions();
		renderBoard(ACTING, api);

		// Merge opens the confirmation "Needs you" has: the pull request
		// and its base, the commit the board showed, and the decisions merging
		// confirms.
		openMenu(543);
		choose("Merge");
		const dialog = screen.getByRole("dialog", {
			name: "Merge #90 into main?",
		});
		expect(within(dialog).getByText("Card 543")).toBeTruthy();
		expect(within(dialog).getByText("abcdef0")).toBeTruthy();
		expect(
			within(dialog).getByText("This confirms 2 decisions the agent made."),
		).toBeTruthy();
		expect(api.mergeCard).not.toHaveBeenCalled();
		fireEvent.click(within(dialog).getByRole("button", { name: "Merge" }));
		expect(api.mergeCard).toHaveBeenCalledWith(
			ID,
			543,
			"abcdef0123456789abcdef0123456789abcdef01",
		);
		await settled();
		expect(api.reload).toHaveBeenCalledTimes(1);
		expect(screen.queryByRole("dialog")).toBeNull();

		// Send back opens the comment box on the card, and sends its words,
		// on a board where no merge is under way.
		cleanup();
		renderBoard(ACTING, api);
		openMenu(543);
		choose("Send back");
		const box = screen.getByRole("textbox", {
			name: "What should the developer change?",
		});
		fireEvent.change(box, { target: { value: "Show it on every list." } });
		fireEvent.click(screen.getByRole("button", { name: "Send" }));
		expect(api.sendBackCard).toHaveBeenCalledWith(
			ID,
			543,
			"Show it on every list.",
		);
		await settled();
		expect(api.reload).toHaveBeenCalledTimes(2);
		expect(screen.queryByRole("textbox")).toBeNull();
	});

	test("a refusal shows on the card", async () => {
		const api = actions();
		vi.mocked(api.actOnBoard).mockRejectedValueOnce(
			new ApiError({
				status: 409,
				title: "Your GitHub link has expired",
				detail: "Link it again on the Projects page.",
			}),
		);
		const { rerender } = renderBoard(ACTING, api);

		openMenu(561);
		choose("Hold");
		await settled();

		// Under the card's line, starting "Error:", the title and the detail.
		const own = laneOf("On their own");
		const item = within(cell(own, "Queued"))
			.getAllByRole("listitem")
			.find((each) => within(each).queryByRole("link", { name: "#561" }));
		if (item === undefined) throw new Error("#561 is not queued");
		const refusal = within(item).getByRole("alert");
		expect(refusal.textContent).toBe(
			"Error: Your GitHub link has expired. Link it again on the Projects page.",
		);
		expect(refusal.previousElementSibling?.textContent).toBe("Queued");
		expect(refusal.classList.contains(styles.refusal as string)).toBe(true);
		expect(rule(".refusal")).toMatch(/color:\s*var\(--danger\)/);
		expect(rule(".refusal")).toMatch(/font-weight:\s*500/);
		// Nothing moves: the board is not read again, and the button is back.
		expect(api.reload).not.toHaveBeenCalled();
		expect(menuButton(561).getAttribute("aria-disabled")).toBeNull();

		// Until the next read.
		rerender({ ...ACTING });
		expect(within(laneOf("On their own")).queryByRole("alert")).toBeNull();
	});
});

/** The board with cards that may and may not be dragged: on their own an
 * issue not started in Backlog, a queued card and a held one, and one that
 * has started; a feature being built with a queued card and a started one,
 * and a feature not started with its sub-issue in Backlog. */
const DRAGGING: Board = {
	columns: COLUMNS([2, 3, 2, 0, 0]),
	lanes: [
		lane(
			540,
			"building",
			[
				card(545, "queued", "Waits for #544", { actions: ["hold", "review"] }),
				card(544, "in_progress", "Building", { actions: ["review"] }),
			],
			{ actions: ["review"] },
		),
		lane(550, "not_started", [card(551, "backlog", "Not started")], {
			actions: ["start", "review"],
		}),
		lane(null, null, [
			card(570, "backlog", "Not started", {
				card: false,
				actions: ["start", "review", "priority"],
			}),
			card(560, "queued", "Held", {
				tags: ["Held"],
				actions: ["back_to_backlog", "release", "review", "priority"],
			}),
			card(561, "queued", "Queued", {
				actions: ["back_to_backlog", "hold", "review", "priority"],
			}),
			card(562, "in_progress", "Building", { actions: ["review"] }),
		]),
	],
};

/** The list item of #number on the board, wherever it is. */
function cardItem(number: number): HTMLElement {
	const item = within(board())
		.getAllByRole("listitem")
		.find((each) => within(each).queryByRole("link", { name: `#${number}` }));
	if (item === undefined) throw new Error(`#${number} is not on the board`);
	return item;
}

/** What a drag event carries, as a browser's would: jsdom has no
 * DataTransfer. */
const transfer = () => {
	const types: string[] = [];
	return {
		types,
		setData: (type: string) => {
			types.push(type);
		},
		getData: () => "",
		clearData: () => {},
		setDragImage: () => {},
		dropEffect: "none",
		effectAllowed: "all",
		items: [],
		files: [],
	};
};

/** The window as wide as a desktop's, or below 640px with `wide` false:
 * jsdom has no matchMedia. */
function windowWide(wide: boolean) {
	window.matchMedia = ((query: string) => ({
		matches: query === "(min-width: 640px)" ? wide : false,
		media: query,
		onchange: null,
		addListener: () => {},
		removeListener: () => {},
		addEventListener: () => {},
		removeEventListener: () => {},
		dispatchEvent: () => false,
	})) as typeof window.matchMedia;
}

/** Waits a frame, the one the library starts a drag in. */
const frame = () =>
	new Promise((resolve) => requestAnimationFrame(() => resolve(null)));

/** Starts dragging #number, as a browser does once the pointer moves. */
async function dragStart(number: number) {
	fireEvent.dragStart(cardItem(number), { dataTransfer: transfer() });
	await frame();
}

/** Moves the drag over an element. */
function dragOver(target: HTMLElement) {
	fireEvent.dragEnter(target, { dataTransfer: transfer() });
	fireEvent.dragOver(target, { dataTransfer: transfer() });
}

/** The cells marked as where the drag may drop. */
const marked = () =>
	Array.from(
		board().querySelectorAll<HTMLElement>(`.${styles.dropTarget as string}`),
	);

describe("dragging on the board", () => {
	afterEach(() => {
		// A drag a test left under way would stop the next from starting.
		fireEvent.dragEnd(document.body, { dataTransfer: transfer() });
	});

	test("only cards that offer start or back to backlog can be dragged", async () => {
		windowWide(true);
		renderBoard(DRAGGING);
		// On their own, the issue not started in Backlog and the queued and
		// held cards in Queued.
		for (const number of [570, 560, 561]) {
			expect(cardItem(number).getAttribute("draggable")).toBe("true");
		}
		// A card of a feature, in Backlog or Queued, and a card that has
		// started, wherever it is, are not.
		for (const number of [551, 545, 544, 562]) {
			expect(cardItem(number).getAttribute("draggable")).not.toBe("true");
		}
		// A card dragged by its title drags the card, never the link.
		for (const link of within(cardItem(570)).getAllByRole("link")) {
			expect(link.getAttribute("draggable")).toBe("false");
		}

		// The cell it may drop into is marked while the drag is over it, by
		// the style the slice gives.
		await dragStart(570);
		const own = laneOf("On their own");
		expect(marked()).toEqual([]);
		dragOver(cell(own, "Queued"));
		expect(marked()).toEqual([cell(own, "Queued")]);
		expect(rule(".dropTarget")).toMatch(/background:\s*var\(--info-soft\)/);
		expect(rule(".dropTarget")).toMatch(/outline:\s*2px dashed var\(--info\)/);
		expect(rule(".dropTarget")).toMatch(/outline-offset:\s*-2px/);
		// The card dragged leaves a faded copy at its place.
		expect(cardItem(570).classList.contains(styles.dragging as string)).toBe(
			true,
		);
		expect(rule(".dragging")).toMatch(/opacity:/);
		expect(rule(".lifted")).toMatch(/box-shadow:\s*var\(--shadow-1\)/);
		expect(rule(".lifted")).toMatch(/outline:\s*2px solid var\(--focus\)/);
		fireEvent.dragEnd(cardItem(570), { dataTransfer: transfer() });
		expect(marked()).toEqual([]);
		expect(cardItem(570).classList.contains(styles.dragging as string)).toBe(
			false,
		);
	});

	test("below 640px no card is dragged", async () => {
		windowWide(false);
		const { api } = renderBoard(DRAGGING);
		const own = laneOf("On their own");
		await dragStart(570);
		dragOver(cell(own, "Queued"));
		fireEvent.drop(cell(own, "Queued"), { dataTransfer: transfer() });
		await settled();
		expect(marked()).toEqual([]);
		expect(api.actOnBoard).not.toHaveBeenCalled();
	});

	test("a drop posts the action the move means", async () => {
		windowWide(true);
		const { api } = renderBoard(DRAGGING);
		const own = laneOf("On their own");

		// Backlog to Queued starts it.
		await dragStart(570);
		dragOver(cell(own, "Queued"));
		fireEvent.drop(cell(own, "Queued"), { dataTransfer: transfer() });
		expect(api.actOnBoard).toHaveBeenCalledWith(ID, 570, "start", undefined);
		await settled();
		expect(api.reload).toHaveBeenCalledTimes(1);
		expect(marked()).toEqual([]);

		// Queued to Backlog takes it back, the held card too.
		for (const number of [561, 560]) {
			await dragStart(number);
			dragOver(cell(own, "Backlog"));
			expect(marked()).toEqual([cell(own, "Backlog")]);
			fireEvent.drop(cell(own, "Backlog"), { dataTransfer: transfer() });
			expect(api.actOnBoard).toHaveBeenLastCalledWith(
				ID,
				number,
				"back_to_backlog",
				undefined,
			);
			await settled();
		}
		expect(api.reload).toHaveBeenCalledTimes(3);
	});

	test("a drop that is refused shows on the card, as the menu's does", async () => {
		windowWide(true);
		const api = actions();
		vi.mocked(api.actOnBoard).mockRejectedValueOnce(
			new ApiError({
				status: 409,
				title: "Your GitHub link has expired",
				detail: "Link it again on the Projects page.",
			}),
		);
		renderBoard(DRAGGING, api);
		const own = laneOf("On their own");
		await dragStart(561);
		dragOver(cell(own, "Backlog"));
		fireEvent.drop(cell(own, "Backlog"), { dataTransfer: transfer() });
		await settled();
		expect(within(cardItem(561)).getByRole("alert").textContent).toBe(
			"Error: Your GitHub link has expired. Link it again on the Projects page.",
		);
		expect(api.reload).not.toHaveBeenCalled();
	});

	test("a drop anywhere else does nothing", async () => {
		windowWide(true);
		const { api } = renderBoard(DRAGGING);
		const own = laneOf("On their own");
		await dragStart(570);
		// Another column of its lane, its own cell, and another lane's
		// Queued: nothing is marked.
		for (const target of [
			cell(own, "In progress"),
			cell(own, "Backlog"),
			cell(laneOf("Feature #540"), "Queued"),
			cell(laneOf("Feature #550"), "Queued"),
		]) {
			dragOver(target);
			expect(marked()).toEqual([]);
		}
		fireEvent.drop(cell(laneOf("Feature #540"), "Queued"), {
			dataTransfer: transfer(),
		});
		fireEvent.dragEnd(cardItem(570), { dataTransfer: transfer() });
		await settled();

		// A queued card dropped on another column of its lane.
		await dragStart(561);
		dragOver(cell(own, "Done"));
		expect(marked()).toEqual([]);
		fireEvent.drop(cell(own, "Done"), { dataTransfer: transfer() });
		fireEvent.dragEnd(cardItem(561), { dataTransfer: transfer() });
		await settled();

		expect(api.actOnBoard).not.toHaveBeenCalled();
		expect(api.reload).not.toHaveBeenCalled();
	});
});

/** `count` cards of one column, numbered from `from`. */
const many = (
	from: number,
	count: number,
	column: string,
	more: Partial<BoardCard> = {},
): BoardCard[] =>
	Array.from({ length: count }, (_, at) =>
		card(from + at, column, "A line", more),
	);

/** The cards a cell shows, by number. */
const shownIn = (each: HTMLElement): number[] =>
	within(each)
		.queryAllByRole("link")
		.map((link) => link.textContent ?? "")
		.filter((text) => text.startsWith("#"))
		.map((text) => Number(text.slice(1)));

/** A feature with ten cards in Backlog and eleven in Queued, and the cards on
 * their own with eleven in each of Needs you, In progress and Done. */
const FULL: Board = {
	columns: COLUMNS([10, 11, 11, 11, 11]),
	lanes: [
		lane(700, "building", [
			...many(701, 10, "backlog"),
			...many(711, 11, "queued"),
		]),
		lane(null, null, [
			...many(800, 11, "in_progress"),
			...many(820, 11, "needs_you"),
			...many(840, 11, "done"),
		]),
	],
};

describe("Done and finished features folded", () => {
	/** A feature being built with three cards done, one with two, the cards
	 * on their own with four done, and two finished features, a merged and a
	 * closed one, as the route orders them: the newest done first. */
	const DONE: Board = {
		columns: COLUMNS([0, 1, 1, 0, 9]),
		lanes: [
			lane(600, "building", [
				card(604, "in_progress", "Building"),
				...many(603, 1, "done"),
				...many(602, 1, "done"),
				...many(601, 1, "done"),
			]),
			lane(610, "building", many(611, 2, "done")),
			lane(620, "merged", [card(621, "done", "Merged · 3 Dec")], {
				collapsed: true,
				merged_on: "3 Dec",
			}),
			lane(630, "closed", [card(631, "done", "Closed · 1 Dec")], {
				collapsed: true,
				merged_on: null,
			}),
			lane(null, null, [
				card(650, "queued", "Queued"),
				...many(640, 4, "done"),
			]),
		],
	};

	test("done cards are folded to two in each lane", () => {
		renderBoard(DONE);

		// The two newest in each lane's Done, then "Show all <n>".
		const building = cell(laneOf("Feature #600"), "Done");
		expect(shownIn(building)).toEqual([603, 602]);
		const all = within(building).getByRole("button", {
			name: "Show all 3 in Done, Feature #600",
		});
		expect(all.textContent).toBe("Show all 3");
		expect(all.getAttribute("aria-expanded")).toBe("false");
		const own = cell(laneOf("On their own"), "Done");
		expect(shownIn(own)).toEqual([640, 641]);
		expect(
			within(own).getByRole("button", {
				name: "Show all 4 in Done, On their own",
			}),
		).toBeTruthy();

		// Two are shown whole, with no button.
		const two = cell(laneOf("Feature #610"), "Done");
		expect(shownIn(two)).toEqual([611, 612]);
		expect(within(two).queryByRole("button", { name: /^Show / })).toBeNull();
		// The count is every card still.
		expect(
			within(within(board()).getByRole("list", { name: "Columns" }))
				.getAllByRole("listitem")
				.map((column) => column.textContent)
				.at(-1),
		).toBe("Done9");
	});

	test("show all shows the rest", () => {
		renderBoard(DONE);
		const done = cell(laneOf("On their own"), "Done");

		fireEvent.click(
			within(done).getByRole("button", {
				name: "Show all 4 in Done, On their own",
			}),
		);
		expect(shownIn(done)).toEqual([640, 641, 642, 643]);
		const fewer = within(done).getByRole("button", {
			name: "Show less in Done, On their own",
		});
		expect(fewer.getAttribute("aria-expanded")).toBe("true");
		fireEvent.click(fewer);
		expect(shownIn(done)).toEqual([640, 641]);
	});

	test("finished features are one folded list", () => {
		renderBoard(DONE);

		// A lane with work left comes first, then the others, and the finished
		// features leave the lanes; the cards on their own keep theirs.
		expect(
			within(board())
				.getAllByRole("region")
				.map((each) => each.getAttribute("aria-label")),
		).toEqual(["Feature #600", "On their own", "Feature #610"]);

		// Under the board, one list, folded: "Finished features (2)".
		const finished = screen
			.getByText("Finished features (2)")
			.closest("details") as HTMLDetailsElement;
		expect(finished.open).toBe(false);
		expect(board().contains(finished)).toBe(true);
		const rows = within(
			within(finished).getByRole("list", {
				name: "Finished features",
				hidden: true,
			}),
		).getAllByRole("listitem", { hidden: true });
		expect(rows.map((row) => row.textContent)).toEqual([
			"Feature title 620Merged · 3 Dec",
			"Feature title 630Closed",
		]);
		// Each row opens its feature's page.
		const link = within(rows[0] as HTMLElement).getByRole("link", {
			name: "Feature title 620",
			hidden: true,
		});
		expect(link.getAttribute("href")).toBe(
			`/devflow/projects/${ID}/features/620`,
		);
		fireEvent.click(link);
		expect(window.location.pathname).toBe(
			`/devflow/projects/${ID}/features/620`,
		);
		// Their cards are in no lane.
		expect(within(board()).queryByRole("link", { name: "#621" })).toBeNull();
	});

	test("with nothing finished there is no list", () => {
		renderBoard({
			...DONE,
			lanes: DONE.lanes.filter(
				(each) => each.state !== "merged" && each.state !== "closed",
			),
		});
		expect(screen.queryByText(/^Finished features/)).toBeNull();
	});
});

describe("a cell folded to ten cards", () => {
	test("a cell with ten cards shows them all, one with eleven ten and a button", () => {
		renderBoard(FULL);
		const feature = laneOf("Feature #700");

		expect(shownIn(cell(feature, "Backlog"))).toHaveLength(10);
		expect(
			within(cell(feature, "Backlog")).queryByRole("button", {
				name: /^Show /,
			}),
		).toBeNull();

		const queued = cell(feature, "Queued");
		expect(shownIn(queued)).toEqual(
			Array.from({ length: 10 }, (_, at) => 711 + at),
		);
		const more = within(queued).getByRole("button", {
			name: "Show 1 more in Queued, Feature #700",
		});
		expect(more.textContent).toBe("Show 1 more");
		expect(more.getAttribute("aria-expanded")).toBe("false");
		expect(rule(".more")).toMatch(/align-self:/);
	});

	test("Show more shows every card, and Show less folds back to the first ten", () => {
		const scrolled = vi.fn();
		Element.prototype.scrollIntoView = scrolled;
		renderBoard(FULL);
		const feature = laneOf("Feature #700");
		const done = cell(feature, "Queued");

		fireEvent.click(
			within(done).getByRole("button", {
				name: "Show 1 more in Queued, Feature #700",
			}),
		);
		expect(shownIn(done)).toHaveLength(11);
		const less = within(done).getByRole("button", {
			name: "Show less in Queued, Feature #700",
		});
		expect(less.textContent).toBe("Show less");
		expect(less.getAttribute("aria-expanded")).toBe("true");

		less.focus();
		fireEvent.click(less);
		expect(shownIn(done)).toEqual(
			Array.from({ length: 10 }, (_, at) => 711 + at),
		);
		// The same button keeps the focus, and is brought into view.
		const folded = within(done).getByRole("button", {
			name: "Show 1 more in Queued, Feature #700",
		});
		expect(folded).toBe(less);
		expect(document.activeElement).toBe(folded);
		expect(scrolled).toHaveBeenCalledWith({ block: "nearest" });
		// jsdom has no scrollIntoView; this test gave it one.
		Reflect.deleteProperty(Element.prototype, "scrollIntoView");
	});

	test("Needs you and In progress never hide a card", () => {
		renderBoard(FULL);
		const own = laneOf("On their own");
		for (const column of ["Needs you", "In progress"]) {
			expect(shownIn(cell(own, column))).toHaveLength(11);
			expect(
				within(cell(own, column)).queryByRole("button", { name: /^Show / }),
			).toBeNull();
		}
	});

	test("the column's count is the total, folded and open", () => {
		renderBoard(FULL);
		const counts = () =>
			within(within(board()).getByRole("list", { name: "Columns" }))
				.getAllByRole("listitem")
				.map((column) => column.textContent);
		const tabCounts = () =>
			within(tabs())
				.getAllByRole("tab")
				.map((each) => each.textContent);
		const folded = [counts(), tabCounts()];
		expect(folded[0]).toEqual([
			"Backlog10",
			"Queued11",
			"In progress11",
			"Needs you11",
			"Done11",
		]);

		fireEvent.click(
			within(cell(laneOf("Feature #700"), "Queued")).getByRole("button", {
				name: /^Show /,
			}),
		);
		expect([counts(), tabCounts()]).toEqual(folded);
	});

	test("a cell opened stays open when the board is read again", () => {
		const { rerender } = renderBoard(FULL);
		fireEvent.click(
			within(cell(laneOf("Feature #700"), "Queued")).getByRole("button", {
				name: /^Show /,
			}),
		);

		// The next read, with one more card in the cell.
		const [feature, own] = FULL.lanes as [BoardLane, BoardLane];
		rerender({
			...FULL,
			lanes: [
				{ ...feature, cards: [...feature.cards, card(799, "queued", "New")] },
				own,
			],
		});
		const queued = cell(laneOf("Feature #700"), "Queued");
		expect(shownIn(queued)).toHaveLength(12);
		expect(
			within(queued).getByRole("button", {
				name: "Show less in Queued, Feature #700",
			}),
		).toBeTruthy();
	});

	test("on phone the chosen column's cell folds the same", () => {
		renderBoard(FULL);
		fireEvent.click(tab("Done"));
		const done = cell(laneOf("On their own"), "Done");
		expect(shownOnPhone(laneOf("On their own"))).toEqual(["Done"]);
		expect(shownIn(done)).toHaveLength(2);
		fireEvent.click(within(done).getByRole("button", { name: /^Show / }));
		expect(shownIn(done)).toHaveLength(11);
	});

	test("a card dropped in a folded Queued is started", async () => {
		windowWide(true);
		const { api } = renderBoard({
			columns: COLUMNS([1, 11, 0, 0, 0]),
			lanes: [
				lane(null, null, [
					card(900, "backlog", "Not started", { actions: ["start"] }),
					...many(901, 11, "queued", { actions: ["back_to_backlog"] }),
				]),
			],
		});
		const queued = cell(laneOf("On their own"), "Queued");
		expect(shownIn(queued)).toHaveLength(10);

		await dragStart(900);
		dragOver(queued);
		fireEvent.drop(queued, { dataTransfer: transfer() });
		expect(api.actOnBoard).toHaveBeenCalledWith(ID, 900, "start", undefined);
		fireEvent.dragEnd(document.body, { dataTransfer: transfer() });
		await settled();
	});
});

/** An action that answers when the test says: `answer` resolves it,
 * `refuse` rejects it with the error given. */
function slow(
	api: ReturnType<typeof actions>,
	which: "actOnBoard" | "mergeCard" | "sendBackCard" = "actOnBoard",
) {
	let answer = () => {};
	let refuse: (error: unknown) => void = () => {};
	vi.mocked(api[which]).mockImplementationOnce(
		() =>
			new Promise<void>((resolve, reject) => {
				answer = resolve;
				refuse = reject;
			}),
	);
	return { answer: () => answer(), refuse: (error: unknown) => refuse(error) };
}

/** DRAGGING read again once #570 has been started: it stands in Queued,
 * offering what a queued card offers. */
const STARTED: Board = {
	...DRAGGING,
	columns: COLUMNS([1, 4, 2, 0, 0]),
	lanes: DRAGGING.lanes.map((each) =>
		each.kind !== "own"
			? each
			: {
					...each,
					cards: each.cards.map((one) =>
						one.number === 570
							? {
									...one,
									column: "queued",
									line: "Queued",
									actions: ["back_to_backlog", "hold", "review", "priority"],
								}
							: one,
					),
				},
	),
};

/** The column counts of the header row, by name. */
const counts = () =>
	within(within(board()).getByRole("list", { name: "Columns" }))
		.getAllByRole("listitem")
		.map((column) => column.textContent);

/** What the board says to a screen reader as it acts. */
const announced = () =>
	within(board()).getByRole("status", { name: "" }).textContent ?? "";

/** Drops #number in the cell of the cards on their own, by its column. */
async function drop(number: number, column: string) {
	await dragStart(number);
	const target = cell(laneOf("On their own"), column);
	dragOver(target);
	fireEvent.drop(target, { dataTransfer: transfer() });
	fireEvent.dragEnd(document.body, { dataTransfer: transfer() });
}

describe("a move shown at once", () => {
	afterEach(() => {
		fireEvent.dragEnd(document.body, { dataTransfer: transfer() });
		vi.useRealTimers();
	});

	test("a card dropped in Queued stands there at once, and after every read that follows", async () => {
		windowWide(true);
		const api = actions();
		const request = slow(api);
		const { rerender } = renderBoard(DRAGGING, api);
		const own = laneOf("On their own");

		await drop(570, "Queued");
		expect(api.actOnBoard).toHaveBeenCalledWith(ID, 570, "start", undefined);
		// At once, before anything answers: in Queued with the line
		// "Starting…", gone from Backlog, the counts following it.
		expect(shownIn(cell(own, "Queued"))).toContain(570);
		expect(shownIn(cell(own, "Backlog"))).not.toContain(570);
		expect(within(cardItem(570)).getByText("Starting…")).toBeTruthy();
		expect(within(cardItem(570)).queryByText("Not started")).toBeNull();
		expect(counts()).toEqual([
			"Backlog1",
			"Queued4",
			"In progress2",
			"Needs you0",
			"Done0",
		]);
		expect(announced()).toBe("Starting #570");

		// A read in the background that still shows it in Backlog does not
		// move it back.
		rerender({ ...DRAGGING });
		expect(shownIn(cell(laneOf("On their own"), "Queued"))).toContain(570);
		expect(within(cardItem(570)).getByText("Starting…")).toBeTruthy();

		// The request answers and the board is read again, still showing the
		// old column: it stays where it was put.
		request.answer();
		await act(settled);
		expect(api.reload).toHaveBeenCalledTimes(1);
		rerender({ ...DRAGGING });
		expect(shownIn(cell(laneOf("On their own"), "Queued"))).toContain(570);
		expect(within(cardItem(570)).getByText("Starting…")).toBeTruthy();
		expect(menuButton(570).getAttribute("aria-disabled")).toBe("true");

		// It ends once a read shows it there.
		rerender(STARTED);
		expect(shownIn(cell(laneOf("On their own"), "Queued"))).toContain(570);
		expect(within(cardItem(570)).queryByText("Starting…")).toBeNull();
		expect(within(cardItem(570)).getByText("Queued")).toBeTruthy();
		expect(menuButton(570).getAttribute("aria-disabled")).toBeNull();
		expect(within(board()).queryByRole("alert")).toBeNull();
		rerender({ ...STARTED });
		expect(shownIn(cell(laneOf("On their own"), "Queued"))).toContain(570);
	});

	test("a second drag or menu choice while one is under way does nothing", async () => {
		windowWide(true);
		const api = actions();
		const request = slow(api);
		renderBoard(DRAGGING, api);

		openMenu(570);
		choose("Start");
		expect(within(cardItem(570)).getByText("Starting…")).toBeTruthy();
		// Its menu does not open, and it cannot be dragged back or again.
		expect(menuButton(570).getAttribute("aria-disabled")).toBe("true");
		fireEvent.click(menuButton(570));
		expect(screen.queryByRole("menu")).toBeNull();
		expect(cardItem(570).getAttribute("draggable")).not.toBe("true");
		await drop(570, "Backlog");
		await drop(570, "Queued");
		expect(api.actOnBoard).toHaveBeenCalledTimes(1);
		expect(within(board()).queryByRole("alert")).toBeNull();

		request.answer();
		await act(settled);
		expect(within(board()).queryByRole("alert")).toBeNull();
	});

	test("a failed request moves the card back with the reason", async () => {
		windowWide(true);
		const api = actions();
		const request = slow(api);
		renderBoard(DRAGGING, api);

		await drop(570, "Queued");
		expect(shownIn(cell(laneOf("On their own"), "Queued"))).toContain(570);
		request.refuse(
			new ApiError({
				status: 409,
				title: "GitHub refused the change",
				detail: "GitHub answered 403: Resource not accessible.",
			}),
		);
		await act(settled);
		const own = laneOf("On their own");
		expect(shownIn(cell(own, "Backlog"))).toContain(570);
		expect(shownIn(cell(own, "Queued"))).not.toContain(570);
		expect(within(cardItem(570)).getByRole("alert").textContent).toBe(
			"Error: GitHub refused the change. GitHub answered 403: Resource not accessible.",
		);
		expect(within(cardItem(570)).queryByText("Starting…")).toBeNull();
		expect(counts()[0]).toBe("Backlog2");
		expect(counts()[1]).toBe("Queued3");
		// A refusal that is certain is not read again.
		expect(api.reload).not.toHaveBeenCalled();
		expect(menuButton(570).getAttribute("aria-disabled")).toBeNull();
	});

	test("a card already started elsewhere shows in Queued without an error", async () => {
		windowWide(true);
		const api = actions();
		const request = slow(api);
		const { rerender } = renderBoard(DRAGGING, api);
		// The read after the refusal shows it started, as another tab did.
		vi.mocked(api.reload).mockImplementationOnce(async () => {
			rerender(STARTED);
		});

		await drop(570, "Queued");
		request.refuse(
			new ApiError({
				status: 409,
				title: "This is not offered for #570",
				detail:
					"The board, as Dev flow last read it, does not offer it. Read the board again.",
			}),
		);
		await act(settled);
		await act(settled);
		expect(api.reload).toHaveBeenCalledTimes(1);
		expect(shownIn(cell(laneOf("On their own"), "Queued"))).toContain(570);
		expect(within(cardItem(570)).queryByText("Starting…")).toBeNull();
		expect(within(board()).queryByRole("alert")).toBeNull();
	});

	test("a refusal for anything else than already done shows as before", async () => {
		windowWide(true);
		const api = actions();
		const request = slow(api);
		renderBoard(DRAGGING, api);

		// Not offered, and the read after it still shows it in Backlog: the
		// refusal shows on the card, back in its column.
		await drop(570, "Queued");
		request.refuse(
			new ApiError({
				status: 409,
				title: "This is not offered for #570",
				detail:
					"The board, as Dev flow last read it, does not offer it. Read the board again.",
			}),
		);
		await act(settled);
		await act(settled);
		expect(api.reload).toHaveBeenCalledTimes(1);
		expect(shownIn(cell(laneOf("On their own"), "Backlog"))).toContain(570);
		expect(within(cardItem(570)).getByRole("alert").textContent).toBe(
			"Error: This is not offered for #570. The board, as Dev flow last read it, does not offer it. Read the board again.",
		);
	});

	test("GitHub not answering, and a read that shows it started, is no error", async () => {
		windowWide(true);
		const api = actions();
		const request = slow(api);
		const { rerender } = renderBoard(DRAGGING, api);
		vi.mocked(api.reload).mockImplementationOnce(async () => {
			rerender(STARTED);
		});

		await drop(570, "Queued");
		request.refuse(
			new ApiError({
				status: 503,
				title: "GitHub did not answer",
				detail:
					"It is not known whether the change was made; the project was read again.",
			}),
		);
		await act(settled);
		await act(settled);
		// The read put it in Queued, where it stays: it was started, so the
		// refusal counts as success.
		expect(api.reload).toHaveBeenCalledTimes(1);
		expect(shownIn(cell(laneOf("On their own"), "Queued"))).toContain(570);
		expect(within(cardItem(570)).queryByText("Starting…")).toBeNull();
		expect(within(board()).queryByRole("alert")).toBeNull();
	});

	test("GitHub not answering, and a read that still shows it in Backlog, moves it back with the reason", async () => {
		windowWide(true);
		const api = actions();
		const request = slow(api);
		renderBoard(DRAGGING, api);

		await drop(570, "Queued");
		request.refuse(
			new ApiError({
				status: 503,
				title: "GitHub did not answer",
				detail:
					"It is not known whether the change was made; the project was read again.",
			}),
		);
		await act(settled);
		await act(settled);
		expect(api.reload).toHaveBeenCalledTimes(1);
		expect(shownIn(cell(laneOf("On their own"), "Backlog"))).toContain(570);
		expect(within(cardItem(570)).getByRole("alert").textContent).toBe(
			"Error: GitHub did not answer. It is not known whether the change was made; the project was read again.",
		);
	});

	test("a card never shown as started goes back after a minute, without an error", async () => {
		vi.useFakeTimers({ toFake: ["setTimeout", "clearTimeout", "Date"] });
		windowWide(true);
		const api = actions();
		const { rerender } = renderBoard(DRAGGING, api);

		openMenu(570);
		choose("Start");
		await vi.advanceTimersByTimeAsync(0);
		expect(api.reload).toHaveBeenCalledTimes(1);
		rerender({ ...DRAGGING });
		await vi.advanceTimersByTimeAsync(59_000);
		expect(within(cardItem(570)).getByText("Starting…")).toBeTruthy();
		expect(shownIn(cell(laneOf("On their own"), "Queued"))).toContain(570);

		await act(() => vi.advanceTimersByTimeAsync(1_000));
		expect(shownIn(cell(laneOf("On their own"), "Backlog"))).toContain(570);
		expect(within(cardItem(570)).queryByText("Starting…")).toBeNull();
		expect(
			within(cardItem(570)).getByText(
				"Not shown as started yet. Read the board again.",
			),
		).toBeTruthy();
		expect(within(board()).queryByRole("alert")).toBeNull();
		expect(menuButton(570).getAttribute("aria-disabled")).toBeNull();
	});

	test("Back to Backlog from the menu moves at once, the focus on its menu button", async () => {
		windowWide(false);
		const api = actions();
		const request = slow(api);
		renderBoard(DRAGGING, api);
		fireEvent.click(tab("Queued"));

		menuButton(561).focus();
		openMenu(561);
		choose("Back to Backlog");
		expect(api.actOnBoard).toHaveBeenCalledWith(
			ID,
			561,
			"back_to_backlog",
			undefined,
		);
		const own = laneOf("On their own");
		expect(shownIn(cell(own, "Backlog"))).toContain(561);
		expect(within(cardItem(561)).getByText("Moving back…")).toBeTruthy();
		expect(document.activeElement).toBe(menuButton(561));
		expect(announced()).toBe("Moving #561 back to Backlog");
		// On phone its column's tab is chosen, and the tabs' counts follow it.
		expect(tab("Backlog").getAttribute("aria-selected")).toBe("true");
		expect(tab("Backlog").textContent).toBe("Backlog 3");
		expect(tab("Queued").textContent).toBe("Queued 2");

		// Refused, it goes back, and the focus with it.
		request.refuse(
			new ApiError({ status: 404, title: "No such issue", detail: null }),
		);
		await act(settled);
		expect(shownIn(cell(laneOf("On their own"), "Queued"))).toContain(561);
		expect(tab("Queued").getAttribute("aria-selected")).toBe("true");
		expect(document.activeElement).toBe(menuButton(561));
		expect(within(cardItem(561)).getByRole("alert").textContent).toBe(
			"Error: No such issue",
		);
	});

	test("Start feature says Starting… until the lane shows its new state", async () => {
		const api = actions();
		const request = slow(api);
		const { rerender } = renderBoard(DRAGGING, api);
		const header = () =>
			laneOf("Feature #550").querySelector("header") as HTMLElement;
		const button = () =>
			within(header()).getByRole("button", { name: "Start feature" });

		fireEvent.click(button());
		expect(api.actOnBoard).toHaveBeenCalledWith(ID, 550, "start", undefined);
		expect(within(header()).getByText("Starting…")).toBeTruthy();
		expect(within(header()).queryByText("Not started")).toBeNull();
		expect((button() as HTMLButtonElement).disabled).toBe(true);
		expect(announced()).toBe("Starting #550");

		request.answer();
		await act(settled);
		rerender({ ...DRAGGING });
		expect(within(header()).getByText("Starting…")).toBeTruthy();
		expect((button() as HTMLButtonElement).disabled).toBe(true);

		rerender({
			...DRAGGING,
			lanes: DRAGGING.lanes.map((each) =>
				each.number === 550
					? { ...each, state: "building", actions: ["review"] }
					: each,
			),
		});
		expect(within(header()).queryByText("Starting…")).toBeNull();
		expect(
			within(header()).getByText(laneStatus("building").word),
		).toBeTruthy();
	});

	test("a card moved to a folded Queued shows there while it starts", async () => {
		windowWide(true);
		const api = actions();
		slow(api);
		renderBoard(
			{
				columns: COLUMNS([1, 11, 0, 0, 0]),
				lanes: [
					lane(null, null, [
						...many(901, 11, "queued", { actions: ["back_to_backlog"] }),
						card(900, "backlog", "Not started", { actions: ["start"] }),
					]),
				],
			},
			api,
		);
		const queued = () => cell(laneOf("On their own"), "Queued");
		await drop(900, "Queued");
		expect(shownIn(queued())).toContain(900);
		expect(within(cardItem(900)).getByText("Starting…")).toBeTruthy();
		expect(counts()[1]).toBe("Queued12");
		expect(
			within(queued()).getByRole("button", { name: /^Show 1 more/ }),
		).toBeTruthy();
	});
});

/** ACTING read again with #number in Done, as the route gives it once it is
 * closed or merged. */
const inDone = (number: number): Board => ({
	...ACTING,
	lanes: ACTING.lanes.map((each) => ({
		...each,
		cards: each.cards.map((one) =>
			one.number === number
				? { ...one, column: "done", line: "Closed", actions: [], merge: null }
				: one,
		),
	})),
});

/** The list item of #number, its line and its Done or Merge button. */
const lineOf = (number: number) =>
	cardItem(number).querySelector(`.${styles.line as string}`)?.textContent;

describe("an action followed until the board shows it", () => {
	afterEach(() => {
		vi.useRealTimers();
	});

	test("done says it is closing the step until the board shows it done", async () => {
		const api = actions();
		const request = slow(api);
		const { rerender } = renderBoard(ACTING, api);
		const done = within(cardItem(564)).getByRole("button", {
			name: "Mark as done #564",
		});

		// From the press until the request answers: "Closing…" on its line
		// and on the button, which is busy, and said to a screen reader.
		fireEvent.click(done);
		expect(api.actOnBoard).toHaveBeenCalledWith(ID, 564, "done", undefined);
		expect(lineOf(564)).toBe("Closing…");
		expect(done.textContent).toBe("Closing…");
		expect(done.getAttribute("aria-busy")).toBe("true");
		expect(done.getAttribute("aria-disabled")).toBe("true");
		expect(announced()).toBe("Closing #564");
		// It does not move before a read does.
		expect(shownIn(cell(laneOf("On their own"), "Needs you"))).toContain(564);

		// Answered: "Updating…" while the reads still show it in Needs you.
		request.answer();
		await act(settled);
		expect(api.reload).toHaveBeenCalledTimes(1);
		rerender({ ...ACTING });
		expect(lineOf(564)).toBe("Updating…");
		expect(done.textContent).toBe("Updating…");
		expect(done.getAttribute("aria-disabled")).toBe("true");
		expect(screen.queryByText("#564 is done")).toBeNull();

		// A read that shows it in Done ends it, with the toast.
		rerender(inDone(564));
		expect(shownIn(cell(laneOf("On their own"), "Done"))).toContain(564);
		expect(lineOf(564)).toBe("Closed");
		expect(screen.getByText("#564 is done")).toBeTruthy();
		expect(within(board()).queryByRole("alert")).toBeNull();
	});

	test("a merge is locked until the board shows it", async () => {
		const api = actions();
		const request = slow(api, "mergeCard");
		const { rerender } = renderBoard(ACTING, api);
		const merge = within(cardItem(543)).getByRole("button", {
			name: "Merge #543",
		});

		fireEvent.click(merge);
		const dialog = screen.getByRole("dialog", {
			name: "Merge #90 into main?",
		});
		fireEvent.click(within(dialog).getByRole("button", { name: "Merge" }));
		expect(api.mergeCard).toHaveBeenCalledTimes(1);
		// The dialog stays, saying "Merging…", and Cancel and Escape do not
		// close it; the card says it too.
		await act(settled);
		const busy = within(dialog).getByRole("button", { name: "Merging…" });
		expect(busy.getAttribute("aria-busy")).toBe("true");
		fireEvent.click(within(dialog).getByRole("button", { name: "Cancel" }));
		fireEvent(dialog, new Event("cancel", { cancelable: true }));
		expect(screen.getByRole("dialog")).toBe(dialog);
		expect(lineOf(543)).toBe("Merging…");
		expect(merge.textContent).toBe("Merging…");
		expect(announced()).toBe("Merging #543");

		// Answered, the dialog closes and the card says "Updating…" while
		// the reads still show it waiting.
		request.answer();
		await act(settled);
		expect(screen.queryByRole("dialog")).toBeNull();
		rerender({ ...ACTING });
		expect(lineOf(543)).toBe("Updating…");
		expect(merge.textContent).toBe("Updating…");
		expect(menuButton(543).getAttribute("aria-disabled")).toBe("true");

		// Shown merged: the toast names the pull request.
		rerender(inDone(543));
		expect(screen.getByText("Merged #90")).toBeTruthy();
		expect(shownIn(cell(laneOf("Feature #540"), "Done"))).toContain(543);
	});

	test("an action under way cannot be started twice", async () => {
		const api = actions();
		const request = slow(api);
		const { rerender } = renderBoard(ACTING, api);
		const done = within(cardItem(564)).getByRole("button", {
			name: "Mark as done #564",
		});

		fireEvent.click(done);
		// Again from the button, and from the menu, which does not open.
		fireEvent.click(done);
		fireEvent.click(menuButton(564));
		expect(screen.queryByRole("menu")).toBeNull();
		request.answer();
		await act(settled);
		rerender({ ...ACTING });
		// Still under way while it shows as before: nothing more is posted.
		fireEvent.click(done);
		fireEvent.click(menuButton(564));
		expect(screen.queryByRole("menu")).toBeNull();
		expect(api.actOnBoard).toHaveBeenCalledTimes(1);

		// A merge under way does not open its confirmation again.
		const merging = slow(api, "mergeCard");
		const merge = within(cardItem(543)).getByRole("button", {
			name: "Merge #543",
		});
		fireEvent.click(merge);
		fireEvent.click(
			within(screen.getByRole("dialog")).getByRole("button", { name: "Merge" }),
		);
		merging.answer();
		await act(settled);
		expect(screen.queryByRole("dialog")).toBeNull();
		fireEvent.click(merge);
		expect(screen.queryByRole("dialog")).toBeNull();
		expect(api.mergeCard).toHaveBeenCalledTimes(1);
	});

	test("the board is read every second while an action waits to show", async () => {
		vi.useFakeTimers({ toFake: ["setTimeout", "clearTimeout", "Date"] });
		const api = actions();
		const { rerender } = renderBoard(ACTING, api);

		openMenu(561);
		choose("Hold");
		expect(lineOf(561)).toBe("Saving…");
		expect(announced()).toBe("Saving #561");
		await act(() => vi.advanceTimersByTimeAsync(0));
		// Read once as it answers, then each second, one read at a time.
		expect(api.reload).toHaveBeenCalledTimes(1);
		expect(lineOf(561)).toBe("Updating…");
		await act(() => vi.advanceTimersByTimeAsync(1_000));
		expect(api.reload).toHaveBeenCalledTimes(2);
		await act(() => vi.advanceTimersByTimeAsync(1_000));
		expect(api.reload).toHaveBeenCalledTimes(3);

		// Not while the page is hidden.
		Object.defineProperty(document, "hidden", {
			configurable: true,
			get: () => true,
		});
		await act(() => vi.advanceTimersByTimeAsync(3_000));
		expect(api.reload).toHaveBeenCalledTimes(3);
		Object.defineProperty(document, "hidden", {
			configurable: true,
			get: () => false,
		});
		await act(() => vi.advanceTimersByTimeAsync(1_000));
		expect(api.reload).toHaveBeenCalledTimes(4);

		// Shown held: no read more, and no toast, the card shows it.
		rerender(HELD);
		expect(lineOf(561)).toBe("Held");
		expect(announced()).toBe("Saved #561");
		await act(() => vi.advanceTimersByTimeAsync(5_000));
		expect(api.reload).toHaveBeenCalledTimes(4);
		expect(menuButton(561).getAttribute("aria-disabled")).toBeNull();
	});

	test("an action not shown within a minute ends with a note", async () => {
		vi.useFakeTimers({ toFake: ["setTimeout", "clearTimeout", "Date"] });
		const api = actions();
		renderBoard(ACTING, api);
		const done = within(cardItem(564)).getByRole("button", {
			name: "Mark as done #564",
		});

		fireEvent.click(done);
		await act(() => vi.advanceTimersByTimeAsync(59_000));
		expect(lineOf(564)).toBe("Updating…");
		await act(() => vi.advanceTimersByTimeAsync(1_000));

		// The note, in --text-2 and no alert; the card as read, usable again.
		const note = within(cardItem(564)).getByText(
			"Done on GitHub, but not shown here yet. Read the page again.",
		);
		expect(note.classList.contains(styles.note as string)).toBe(true);
		expect(css.match(/\.note\s*\{([^}]*)\}/)?.[1]).toMatch(
			/color:\s*var\(--text-2\)/,
		);
		expect(within(board()).queryByRole("alert")).toBeNull();
		expect(lineOf(564)).toBe("Nothing blocks it");
		expect(done.textContent).toBe("Mark as done");
		expect(done.getAttribute("aria-disabled")).toBeNull();
		expect(menuButton(564).getAttribute("aria-disabled")).toBeNull();
		const reads = vi.mocked(api.reload).mock.calls.length;
		await act(() => vi.advanceTimersByTimeAsync(5_000));
		expect(api.reload).toHaveBeenCalledTimes(reads);
		fireEvent.click(done);
		expect(api.actOnBoard).toHaveBeenCalledTimes(2);
	});

	test("a refused action gives the card back with the reason", async () => {
		const api = actions();
		const request = slow(api);
		renderBoard(ACTING, api);
		const done = within(cardItem(564)).getByRole("button", {
			name: "Mark as done #564",
		});

		fireEvent.click(done);
		request.refuse(
			new ApiError({
				status: 409,
				title: "GitHub refused the change",
				detail: "GitHub answered 403: Resource not accessible.",
			}),
		);
		await act(settled);
		expect(within(cardItem(564)).getByRole("alert").textContent).toBe(
			"Error: GitHub refused the change. GitHub answered 403: Resource not accessible.",
		);
		expect(lineOf(564)).toBe("Nothing blocks it");
		expect(done.textContent).toBe("Mark as done");
		expect(done.getAttribute("aria-disabled")).toBeNull();
		expect(announced()).toBe("");
		expect(api.reload).not.toHaveBeenCalled();

		// A refused Send back keeps the box open with the words written; while
		// it is under way Send says "Sending back…", and the words and Cancel
		// are locked.
		const sending = slow(api, "sendBackCard");
		openMenu(543);
		choose("Send back");
		const box = screen.getByRole("textbox", {
			name: "What should the developer change?",
		}) as HTMLTextAreaElement;
		fireEvent.change(box, { target: { value: "Show it on every list." } });
		fireEvent.click(screen.getByRole("button", { name: "Send" }));
		await act(settled);
		expect(
			screen
				.getByRole("button", { name: "Sending back…" })
				.getAttribute("aria-busy"),
		).toBe("true");
		expect(box.readOnly).toBe(true);
		expect(lineOf(543)).toBe("Sending back…");
		expect(announced()).toBe("Sending back #543");
		fireEvent.click(screen.getByRole("button", { name: "Cancel" }));
		expect(screen.getByRole("textbox")).toBe(box);
		sending.refuse(
			new ApiError({
				status: 409,
				title: "Your GitHub link has expired",
				detail: "Link it again on the Projects page.",
			}),
		);
		await act(settled);
		expect(screen.getByRole("textbox")).toBe(box);
		expect(box.value).toBe("Show it on every list.");
		expect(box.readOnly).toBe(false);
		expect(within(cardItem(543)).getByRole("alert").textContent).toBe(
			"Error: Your GitHub link has expired. Link it again on the Projects page.",
		);
		expect(api.sendBackCard).toHaveBeenCalledTimes(1);
	});

	test("Merge on the board holds back by the same rules and words as on Needs you", async () => {
		const merge = () =>
			within(cell(laneOf("Feature #540"), "Needs you")).getByRole("button", {
				name: "Merge #543",
			});
		const why = () =>
			document.getElementById(merge().getAttribute("aria-describedby") ?? "")
				?.textContent;
		for (const [link, stopped, line] of [
			["none", false, UNLINKED],
			["needs_relink", false, EXPIRED],
			["linked", true, STOPPED_PROJECT],
		] as const) {
			const api = actions();
			renderBoard(ACTING, api, { link, stopped });
			expect((merge() as HTMLButtonElement).disabled).toBe(true);
			expect(why()).toBe(line);
			// Nor does the menu offer it.
			openMenu(543);
			expect(screen.queryByRole("menuitem", { name: "Merge" })).toBeNull();
			fireEvent.click(merge());
			expect(screen.queryByRole("dialog")).toBeNull();
			expect(api.mergeCard).not.toHaveBeenCalled();
			cleanup();
		}

		// Linked, with the project running: offered, with nothing under it.
		renderBoard(ACTING);
		expect((merge() as HTMLButtonElement).disabled).toBe(false);
		expect(merge().getAttribute("aria-describedby")).toBeNull();
	});

	test("Send back on the board holds back by the same rules and words as on Needs you", async () => {
		const sendBack = () =>
			within(cell(laneOf("Feature #540"), "Needs you")).getByRole("button", {
				name: "Send back #543",
			});
		const why = () =>
			document.getElementById(sendBack().getAttribute("aria-describedby") ?? "")
				?.textContent;
		for (const [link, line] of [
			["none", UNLINKED],
			["needs_relink", EXPIRED],
		] as const) {
			const api = actions();
			renderBoard(ACTING, api, { link });
			expect((sendBack() as HTMLButtonElement).disabled).toBe(true);
			expect(why()).toBe(line);
			// Nor does the menu offer it.
			openMenu(543);
			expect(screen.queryByRole("menuitem", { name: "Send back" })).toBeNull();
			fireEvent.keyDown(screen.getByRole("menu"), { key: "Escape" });
			fireEvent.click(sendBack());
			expect(screen.queryByRole("textbox")).toBeNull();
			expect(api.sendBackCard).not.toHaveBeenCalled();
			cleanup();
		}

		// Linked: offered, with nothing under it, and it opens the box.
		renderBoard(ACTING);
		expect((sendBack() as HTMLButtonElement).disabled).toBe(false);
		expect(sendBack().getAttribute("aria-describedby")).toBeNull();
		fireEvent.click(sendBack());
		expect(
			screen.getByRole("textbox", {
				name: "What should the developer change?",
			}),
		).toBeTruthy();
	});

	test("a send back closes its box once it answered, and says so once the card leaves Needs you", async () => {
		const api = actions();
		const { rerender } = renderBoard(ACTING, api);

		openMenu(543);
		choose("Send back");
		fireEvent.change(screen.getByRole("textbox"), {
			target: { value: "Show it on every list." },
		});
		fireEvent.click(screen.getByRole("button", { name: "Send" }));
		await act(settled);
		expect(screen.queryByRole("textbox")).toBeNull();
		expect(lineOf(543)).toBe("Updating…");
		rerender({
			...ACTING,
			lanes: ACTING.lanes.map((each) => ({
				...each,
				cards: each.cards.map((one) =>
					one.number === 543
						? { ...one, column: "in_progress", line: "Fixing" }
						: one,
				),
			})),
		});
		expect(lineOf(543)).toBe("Fixing");
		// Said by its pull request, as Needs you says it.
		expect(screen.getByText("Sent back #90")).toBeTruthy();
	});

	test("GitHub not answering reads the board first, and a read that shows the result is success", async () => {
		const api = actions();
		const request = slow(api);
		const { rerender } = renderBoard(ACTING, api);
		vi.mocked(api.reload).mockImplementationOnce(async () => {
			rerender(HELD);
		});

		openMenu(561);
		choose("Hold");
		request.refuse(
			new ApiError({
				status: 503,
				title: "GitHub did not answer",
				detail:
					"It is not known whether the change was made; the project was read again.",
			}),
		);
		await act(settled);
		await act(settled);
		expect(api.reload).toHaveBeenCalledTimes(1);
		expect(lineOf(561)).toBe("Held");
		expect(within(board()).queryByRole("alert")).toBeNull();
		expect(menuButton(561).getAttribute("aria-disabled")).toBeNull();
	});
});
