// A project's board, the Board tab of its page: one card, a header row of the five columns, each
// with its count, then a lane per feature and the cards on their own, a lane with work left first,
// each lane a row of the five columns' cells; and under them the finished features, merged or
// closed, as one folded list, "Finished features (<n>)", each a row with its title, opening its
// page, and its date. A lane's header has a chevron that hides its cards, its number, its title
// linking to the feature's page, its state and its steps. A card shows its number and title,
// linking to its page, its line and its tags. Each feature's lane ends with the card of its last
// job, "The whole feature", which leads to the feature's page and offers nothing. A Done cell of
// more than FOLDED_DONE cards shows the newest ones and "Show all <n>", and any other cell of more
// than FOLDED_CARDS its first ones and "Show <n> more", but never in In progress or Needs you;
// what is opened is the page's own state. Read from the board's route, which reads what Dev flow stored,
// never GitHub; every text from GitHub is shown as text. See "The board" and "A project's page"
// in devflow/README.md, and the design in devflow/docs/board/.
//
// Every card and every feature's header has a "…" menu of what it offers, from its `actions`, in
// the slice's order; a feature not started has "Start feature". Each action is posted as the
// owner and followed by src/follow.ts from the press until a read shows its result: the card's
// line, or the lane's state, says its words, "Closing…", "Merging…", "Sending back…" or
// "Saving…", until the request answers, then "Updating…", and the card offers nothing meanwhile;
// the board is read every second, for up to SHOWN_WITHIN_MS after it answered, then a note ends it.
// Done, Merge and Send back say so by a toast once shown. A card's start and Back to Backlog, and
// a feature's start, show at once: the card stands in its new column, its line "Starting…" or
// "Moving back…" throughout, the counts following it, and a lane says "Starting…". A certain
// refusal shows on the card, as read; "not offered", or GitHub not answering, reads the board
// again first, with no error when that read shows the result. See "Acting from the page" in
// devflow/README.md.
//
// Below 640px the board shows one column at a time: the header row gives way to the package's
// Tabs, one per column with its count, and each lane shows the chosen column's cell, or one line
// when it has nothing there. Which column is chosen is the page's own state; the layout is CSS
// alone, so nothing reads the window's width. A card that needs the owner carries its main action
// as a button, at every width.
//
// On desktop a card on its own is dragged between its lane's Backlog and
// Queued: Backlog to Queued starts it, Queued to Backlog takes it back, each
// only when its `actions` hold it. The cell it may drop into is marked while
// the drag is over it, and a drop acts through the same code as the menu.
// Below 640px nothing is dragged; the menu does it. Built on the element
// adapter of @atlaskit/pragmatic-drag-and-drop.
import {
	draggable,
	dropTargetForElements,
} from "@atlaskit/pragmatic-drag-and-drop/element/adapter";
import {
	Badge,
	Button,
	EmptyState,
	Menu,
	MenuGroup,
	MenuItem,
	MenuLink,
	MenuRadio,
	MenuSeparator,
	Status,
	type StatusTone,
	Tab,
	TabPanel,
	Tabs,
	useToast,
} from "@platform/ui";
import {
	createContext,
	type ReactNode,
	type RefObject,
	useContext,
	useEffect,
	useId,
	useLayoutEffect,
	useMemo,
	useRef,
	useState,
} from "react";
import { flushSync } from "react-dom";
import { describe, type LinkState } from "./actions";
import { navigate, plainClick } from "./address";
import type { components } from "./api/schema";
import styles from "./board.module.css";
import { type StepMark, StepsBar, stateWord } from "./cards";
import { CommentBox } from "./comment-box";
import { type Following, NOT_SHOWN, useFollow } from "./follow";
import { askNavAgain } from "./nav-attention";
import {
	canMerge,
	canSendBack,
	HeldLine,
	linkHeld,
	MarkDoneButton,
	MergeButton,
	merged,
	mergeHeld,
	SEND_BACK_PROMPT,
	SendBackButton,
	sentBack,
} from "./owner-actions";
import { cardPath, featurePath } from "./sections";
import { linkable } from "./waiting";
import { CardMergeDialog } from "./waiting-card";

export type Board = components["schemas"]["Board"];
export type BoardLane = Board["lanes"][number];
export type BoardCard = BoardLane["cards"][number];
/** What merging a card names and confirms, while it waits for the owner. */
type BoardMerge = NonNullable<BoardCard["merge"]>;
export type BoardColumn = Board["columns"][number];

export const NOT_READ = "The board could not be read. Try again.";
export const NO_CARDS =
	"Every open issue of the repository shows here once Dev flow has read it, and one with sub-issues as a feature.";

/** The five columns' names, by the route's keys, in their order. */
export const COLUMN_NAMES: Record<string, string> = {
	backlog: "Backlog",
	queued: "Queued",
	in_progress: "In progress",
	needs_you: "Needs you",
	done: "Done",
};
const COLUMN_KEYS = Object.keys(COLUMN_NAMES);

/** How many cards a cell shows folded; a cell with more shows these first,
 * then a button that shows the rest. */
export const FOLDED_CARDS = 10;

/** How many cards a Done cell shows folded: the newest, which the route
 * puts first, then "Show all <n>". */
export const FOLDED_DONE = 2;

/** The states of a feature that is finished, whose lane leaves the board
 * for the list under it. */
const FINISHED = ["merged", "closed"];

/** The board's lanes as the page draws them: those with work left first,
 * then the others, each in the route's order, the finished features left
 * out for the list under the board, but for one with something that needs
 * the owner, such as his own step after the merge, which is never hidden
 * there. The cards on their own keep their lane. */
export function arranged(board: Board): {
	lanes: BoardLane[];
	finished: BoardLane[];
} {
	const isFinished = (lane: BoardLane) =>
		lane.kind === "feature" &&
		FINISHED.includes(lane.state ?? "") &&
		!lane.cards.some((card) => card.column === "needs_you");
	const left = (lane: BoardLane) =>
		lane.cards.some((card) => card.column !== "done");
	const open = board.lanes.filter((lane) => !isFinished(lane));
	return {
		lanes: [...open.filter(left), ...open.filter((lane) => !left(lane))],
		finished: board.lanes.filter(isFinished),
	};
}

/** The columns whose cells never fold, so nothing that waits for the owner,
 * or is under way, is missed. */
const NEVER_FOLDED = new Set(["in_progress", "needs_you"]);

/** How the board acts on a card or a lane: the board's route for every
 * action but merging and sending back, which keep the card's own routes, as
 * "Needs you" uses them. Dev flow's API in the page and a test's own in
 * a test. */
export type BoardActionsApi = {
	/** Posts `action` on a lane's parent or a card, with its priority for
	 * `priority`. */
	actOnBoard: (
		id: string,
		number: number,
		action: string,
		priority?: Priority,
	) => Promise<void>;
	/** Merges a card's pull request, naming the commit the board showed. */
	mergeCard: (id: string, number: number, headCommit: string) => Promise<void>;
	/** Sends a card back with the owner's comment. */
	sendBackCard: (id: string, number: number, comment: string) => Promise<void>;
};

export type Priority = "high" | "normal" | "low";

/** The menu's actions in the slice's order, by the route's names, each with
 * its item's words. The priority and "Open on GitHub" follow them. */
const MENU_ACTIONS: [action: string, words: string][] = [
	["start", "Start"],
	["release", "Release"],
	["hold", "Hold"],
	["back_to_backlog", "Back to Backlog"],
	["review", "Mark for my review"],
	["unreview", "Unmark"],
	["merge", "Merge"],
	["send_back", "Send back"],
	["done", "Done"],
];

const PRIORITIES: [Priority, string][] = [
	["high", "High"],
	["normal", "Normal"],
	["low", "Low"],
];

/** A card's priority, read from its tag, normal without one. */
export const priorityOf = (tags: string[]): Priority =>
	tags.includes("Priority high")
		? "high"
		: tags.includes("Priority low")
			? "low"
			: "normal";

/** A move a card makes by dragging: the column it ends in, by its key, and
 * the action that moves it there. */
export type Move = { to: string; action: "start" | "back_to_backlog" };

/** The move a card may make by dragging, the one rule the board drags by: a
 * card on its own goes from Backlog to Queued when its `actions` hold
 * `start`, and from Queued to Backlog when they hold `back_to_backlog`. A
 * card of a feature, and every other card, has none: a feature is started
 * from its header. */
export function moveOf(card: BoardCard, onItsOwn: boolean): Move | null {
	if (!onItsOwn) return null;
	if (card.column === "backlog" && card.actions.includes("start"))
		return { to: "queued", action: "start" };
	if (card.column === "queued" && card.actions.includes("back_to_backlog"))
		return { to: "backlog", action: "back_to_backlog" };
	return null;
}

/** Dragging is for a window this wide; below it the menu does the moves. */
const DRAG_WIDTH = "(min-width: 640px)";

/** What a dragged card carries, which a cell reads to know whether it may
 * drop there. */
type Dragged = { boardCard: true; number: number } & Move;

const isDragged = (data: Record<string | symbol, unknown>): boolean =>
	data.boardCard === true;

/** What an action on the board is, as it is followed until a read shows its
 * result: the route's name, its priority for `priority`, and whether it is
 * on a feature's lane, by its parent's number. */
type Doing = { action: string; priority?: Priority; lane: boolean };

/** What a card says from the press until the request answers, by action;
 * "Saving…" for every other. Start and Back to Backlog say theirs until a
 * read shows the result. */
const WORDS: Record<string, string> = {
	start: "Starting…",
	back_to_backlog: "Moving back…",
	done: "Closing…",
	merge: "Merging…",
	send_back: "Sending back…",
};
const SAVING = "Saving…";

/** The actions shown at once on a card: it stands in the column they move
 * it to, by its key, from the press. */
const MOVES_TO: Record<string, string> = {
	start: "queued",
	back_to_backlog: "backlog",
};

/** What the board says once a minute has passed without a read showing a
 * start or a move back; every other action says NOT_SHOWN. */
const NOT_SHOWN_MOVE: Record<string, string> = {
	start: "Not shown as started yet. Read the board again.",
	back_to_backlog: "Not shown as back in Backlog yet. Read the board again.",
};

/** What is said to a screen reader as an action on #number starts. */
function startSaid(number: number, action: string): string {
	switch (action) {
		case "start":
			return `Starting #${number}`;
		case "back_to_backlog":
			return `Moving #${number} back to Backlog`;
		case "done":
			return `Closing #${number}`;
		case "merge":
			return `Merging #${number}`;
		case "send_back":
			return `Sending back #${number}`;
		default:
			return `Saving #${number}`;
	}
}

/** The lane whose parent is #number, then the card with it, on the board,
 * as the route finds them. */
function findOn(
	board: Board,
	number: number,
): { lane: BoardLane; card: BoardCard | null } | null {
	const lane = board.lanes.find((each) => each.number === number);
	if (lane !== undefined) return { lane, card: null };
	for (const each of board.lanes) {
		const card = each.cards.find((one) => one.number === number);
		if (card !== undefined) return { lane: each, card };
	}
	return null;
}

/** Whether the board, as read, shows what an action on #number asked for,
 * or no longer holds it at all: a started card out of Backlog and a feature
 * past "Not started"; a card taken back in Backlog, and a feature no longer
 * offering it; a card done or merged in Done; one sent back out of Needs
 * you; a priority in its tags; and for Hold, Release, Mark for my review and
 * Unmark, the action no longer offered, as its opposite is then. */
export function shows(board: Board, number: number, doing: Doing): boolean {
	const found = findOn(board, number);
	if (found === null) return true;
	const { lane, card } = found;
	switch (doing.action) {
		case "start":
			return card === null
				? lane.state !== "not_started"
				: card.column !== "backlog";
		case "back_to_backlog":
			return card === null
				? !lane.actions.includes("back_to_backlog")
				: card.column === "backlog";
		case "done":
		case "merge":
			return card === null || card.column === "done";
		case "send_back":
			return card === null || card.column !== "needs_you";
		case "priority":
			return card === null || priorityOf(card.tags) === doing.priority;
		default:
			return !(card ?? lane).actions.includes(doing.action);
	}
}

/** The board as it is drawn: as read, with each card whose start or move
 * back is under way in the column it moves to, and the columns' counts
 * following it. */
function withPending(
	board: Board,
	under: ReadonlyMap<number, Following<Doing>>,
): Board {
	const moved = new Map<number, string>();
	for (const [number, each] of under) {
		const to = MOVES_TO[each.what.action];
		if (!each.what.lane && to !== undefined) moved.set(number, to);
	}
	if (moved.size === 0) return board;
	const change = new Map<string, number>();
	const lanes = board.lanes.map((lane) => {
		if (!lane.cards.some((card) => moved.has(card.number))) return lane;
		return {
			...lane,
			cards: lane.cards.map((card) => {
				const to = moved.get(card.number);
				if (to === undefined || to === card.column) return card;
				change.set(card.column, (change.get(card.column) ?? 0) - 1);
				change.set(to, (change.get(to) ?? 0) + 1);
				return { ...card, column: to };
			}),
		};
	});
	return {
		...board,
		lanes,
		columns: board.columns.map((column) => ({
			...column,
			count: Math.max(0, column.count + (change.get(column.key) ?? 0)),
		})),
	};
}

/** How the page reads a project's board and acts on it, Dev flow's API in
 * the page and a test's own in a test. */
export type BoardApi = BoardActionsApi & {
	loadBoard: (id: string) => Promise<Board>;
};

/** How many cards a column holds across every lane, by its key. */
export const countOf = (board: Board, key: string): number =>
	board.columns.find((column) => column.key === key)?.count ?? 0;

/** The board's counts as the page's one summary line, "9 cards: 2 being
 * built, 2 need you, 2 queued, 1 in backlog, 2 done.", leaving out a column
 * with none. The cards are the lanes'; Needs you is the project's number in
 * the list of what needs the owner, which counts its decisions too, so it is
 * not added to them. */
export function boardSummary(board: Board): string {
	const [backlog, queued, inProgress, needsYou, done] = COLUMN_KEYS.map((key) =>
		countOf(board, key),
	) as [number, number, number, number, number];
	const total = board.lanes.reduce((sum, lane) => sum + lane.cards.length, 0);
	if (total === 0) return "No cards yet.";
	const parts = [
		inProgress > 0 ? `${inProgress} being built` : null,
		needsYou > 0
			? `${needsYou} ${needsYou === 1 ? "needs" : "need"} you`
			: null,
		queued > 0 ? `${queued} queued` : null,
		backlog > 0 ? `${backlog} in backlog` : null,
		done > 0 ? `${done} done` : null,
	].filter((part) => part !== null);
	return `${total} ${total === 1 ? "card" : "cards"}: ${parts.join(", ")}.`;
}

/** The tag a step of the owner's carries, which is drawn in the needs you
 * colours. */
const YOUR_STEP = "Your step";

/** The states of a feature being worked on, which its lane says as
 * running; amber is kept for what waits for the owner. */
const RUNNING = ["building", "bringing_in", "resolving", "reviewing", "fixing"];
const NEEDS_YOU = ["waiting_for_owner", "ready"];

/** A lane's state as a status label: in the words of a feature's page, in
 * the four tones the slice gives, running for a feature being worked on,
 * needs you when it waits for the owner, done when merged and idle for every
 * other, one not started among them. */
export function laneStatus(state: string): { word: string; tone: StatusTone } {
	const word = state === "not_started" ? "Not started" : stateWord(state).word;
	const tone: StatusTone = RUNNING.includes(state)
		? "running"
		: NEEDS_YOU.includes(state)
			? "needs-you"
			: state === "merged"
				? "done"
				: "idle";
	return { word, tone };
}

/** The column chosen on phone until the owner chooses one: Needs you while
 * it has a card, else the first column that has one, else Backlog. It follows
 * each read until he chooses. */
export function firstColumn(board: Board): string {
	// By its cards, not its count: Needs you counts the decisions too, which
	// are no card of the column.
	const holds = (key: string) =>
		board.lanes.some((lane) => lane.cards.some((card) => card.column === key));
	if (holds("needs_you")) return "needs_you";
	return COLUMN_KEYS.find(holds) ?? "backlog";
}

/** What merging a card names, when it waits for the owner's merge and
 * offers it; null otherwise. */
const mergeOf = (card: BoardCard): BoardMerge | null =>
	card.column === "needs_you" && card.actions.includes("merge")
		? card.merge
		: null;

/** The first card of the board, in its lanes' order, that offers its merge. */
function firstMerge(board: Board): number | null {
	for (const lane of board.lanes) {
		const card = lane.cards.find((each) => mergeOf(each) !== null);
		if (card !== undefined) return card.number;
	}
	return null;
}

/** The lane's name, its region's label and the chevron's subject. */
const laneName = (lane: BoardLane) =>
	lane.kind === "own" || lane.number === null
		? "On their own"
		: `Feature #${lane.number}`;

/** The board as the page read it: nothing before it answers, why when it
 * could not be read, and an empty state when it holds no card at all. A
 * region named "Board". */
export function BoardPanel({
	project,
	board,
	api,
	reload,
	link,
	stopped = false,
}: {
	project: string;
	board?: Board | null;
	api: BoardActionsApi;
	/** Reads the board again. */
	reload: () => Promise<unknown>;
	/** The caller's GitHub link, which merging needs, as Needs you reads it. */
	link: LinkState;
	/** Whether the project is stopped, which holds every merge back. */
	stopped?: boolean;
}) {
	// The column the owner chose on phone, null until he chooses one. Not
	// stored: a new read keeps it, a new visit starts again.
	const [picked, setPicked] = useState<string | null>(null);

	// What each refused action said, by its card's or lane's number, kept
	// with the board it was shown on, so the next read clears them all. A
	// note, which is no alert, is kept the same way.
	const shown = useRef(board);
	shown.current = board;
	const [refusals, setRefusals] = useState<{
		board: Board | null | undefined;
		said: ReadonlyMap<number, Said>;
	}>({ board: undefined, said: new Map() });
	const say = (number: number, words: string | null, alert = true) =>
		setRefusals((was) => {
			const said = new Map(was.board === shown.current ? was.said : []);
			if (words === null) said.delete(number);
			else said.set(number, { words, alert });
			return { board: shown.current, said };
		});

	// Every action under way, by its card's or lane's number, from the press
	// until a read shows its result; see src/follow.ts.
	const follow = useFollow<Board, Doing>(board, reload);
	const under = follow.under;
	const toast = useToast();
	// What the board last said to a screen reader as it acted.
	const [announced, announce] = useState("");
	// The card whose menu started its move, which keeps the focus on its
	// menu button as the card moves between cells.
	const focusFor = useRef<number | null>(null);
	const element = useRef<HTMLElement>(null);

	/** Follows an action on #number from the press until a read shows its
	 * result: the card's line, or the lane's state, says its words, then
	 * "Updating…", and the card offers nothing meanwhile. A start or a move
	 * back of a card stands in its new column from the press and says its
	 * words throughout. A refusal shows on the card, back as it was read;
	 * "not offered", or GitHub not answering, reads the board again first,
	 * and is no error when that read shows the result. Once shown, Done,
	 * Merge and Send back say so by a toast; after a minute without, a note.
	 * Answers, once the request has, whether it succeeded. */
	async function acted(
		number: number,
		doing: Doing,
		request: () => Promise<void>,
		toasted?: string,
	): Promise<boolean> {
		if (under.has(number)) return false;
		say(number, null);
		announce(startSaid(number, doing.action));
		const moves = MOVES_TO[doing.action] !== undefined;
		const words = WORDS[doing.action] ?? SAVING;
		const succeeded = await follow.start(number, {
			what: doing,
			words,
			updating: moves ? words : undefined,
			request,
			shows: (read) => shows(read, number, doing),
			shown: () => {
				if (toasted !== undefined) {
					toast.success(toasted);
					announce("");
				} else if (!moves) {
					announce(`Saved #${number}`);
				}
				askNavAgain();
			},
			refused: (error) => {
				say(number, `Error: ${describe(error)}`);
				announce("");
			},
			notShown: () => {
				const note = NOT_SHOWN_MOVE[doing.action] ?? NOT_SHOWN;
				say(number, note, false);
				announce(note);
			},
		});
		// Whatever it answered, an action may change what needs the owner.
		askNavAgain();
		return succeeded;
	}

	// The focus follows a card moved from its menu, which a move between
	// cells draws anew, to its menu button, once more when it moves back. On
	// phone the tab of the column it moved to is chosen, so it stays in view.
	const drawn = useMemo(
		() => (board ? withPending(board, under) : board),
		[board, under],
	);
	useLayoutEffect(() => {
		const number = focusFor.current;
		if (number === null || !drawn) return;
		const card = findOn(drawn, number)?.card;
		if (card && card.column !== (picked ?? firstColumn(drawn))) {
			setPicked(card.column);
			return;
		}
		const active = document.activeElement;
		if (active === null || active === document.body) {
			element.current
				?.querySelector<HTMLElement>(
					`button[aria-label="Actions for #${number}"]`,
				)
				?.focus();
		}
		if (!under.has(number)) focusFor.current = null;
	});

	// The card whose merge is being confirmed, and the one whose comment box
	// is open, at most one of each.
	const [confirming, setConfirming] = useState<{
		card: BoardCard;
		merge: BoardMerge;
	} | null>(null);
	const [writing, setWriting] = useState<number | null>(null);

	const acting: Acting = {
		primaryMerge: board ? firstMerge(board) : null,
		link,
		stopped,
		busy: (number) => under.has(number),
		pending: (number) => under.get(number)?.words ?? null,
		doing: (number) => under.get(number)?.what.action ?? null,
		refusal: (number) =>
			refusals.board === board ? (refusals.said.get(number) ?? null) : null,
		act: (number, action, priority, fromMenu = false) => {
			if (under.has(number)) return;
			const found = board ? findOn(board, number) : null;
			const lane = found !== null && found.card === null;
			if (fromMenu && !lane && MOVES_TO[action] !== undefined) {
				focusFor.current = number;
			}
			void acted(
				number,
				{ action, priority, lane },
				() => api.actOnBoard(project, number, action, priority),
				action === "done" ? `#${number} is done` : undefined,
			);
		},
		confirm: (card, merge) => {
			if (!under.has(card.number) && canMerge(link, stopped))
				setConfirming({ card, merge });
		},
		writing,
		write: setWriting,
		sendBack: async (number, comment) => {
			const found = board ? findOn(board, number)?.card : null;
			const sent = await acted(
				number,
				{ action: "send_back", lane: false },
				() => api.sendBackCard(project, number, comment),
				sentBack(found?.merge?.pull_request_number ?? number),
			);
			if (sent) setWriting(null);
			return sent;
		},
	};

	/** Merges a card: the dialog stays, saying "Merging…", until the request
	 * answers, and closes then, on a success and on a refusal. */
	async function merge(card: BoardCard, merging: BoardMerge) {
		await acted(
			card.number,
			{ action: "merge", lane: false },
			() => api.mergeCard(project, card.number, merging.head_commit),
			merged(merging.pull_request_number),
		);
		setConfirming(null);
	}

	if (board === undefined || drawn === undefined) return null;
	if (board === null || drawn === null) {
		return (
			<p className={styles.error} role="alert">
				{NOT_READ}
			</p>
		);
	}
	if (
		board.lanes.every((lane) => lane.cards.length === 0 && lane.kind === "own")
	) {
		return <EmptyState title="No cards yet" detail={NO_CARDS} />;
	}
	const { lanes, finished } = arranged(drawn);
	const chosen = picked ?? firstColumn({ ...drawn, lanes });
	return (
		<section ref={element} className={styles.board} aria-label="Board">
			{/* Its heading, for a screen reader alone, so the lanes' headings come
			    under one, the page's title being the h1. */}
			<h2 className={styles.hidden}>Board</h2>
			{/* What the board says as it starts or moves a card back; a refusal
			    is said by its own alert. */}
			<p className={styles.hidden} role="status">
				{announced}
			</p>
			<ul className={`${styles.grid} ${styles.columns}`} aria-label="Columns">
				{COLUMN_KEYS.map((key) => (
					<li key={key} className={styles.column}>
						<span className={styles.columnName}>{COLUMN_NAMES[key]}</span>
						<span className={styles.count}>{countOf(drawn, key)}</span>
					</li>
				))}
			</ul>
			{/* Below 640px the header row's place: a tab per column with its
			    count, the lanes the chosen tab's panel. From 640px CSS draws no
			    tabs, and every lane shows its five cells whichever is chosen. */}
			<Tabs
				label="Columns"
				value={chosen}
				onChange={setPicked}
				className={styles.tabs}
			>
				{COLUMN_KEYS.map((key) => (
					<Tab key={key} value={key} count={countOf(drawn, key)}>
						{COLUMN_NAMES[key]}
					</Tab>
				))}
				<TabPanel value={chosen} className={styles.lanes}>
					<ActingContext.Provider value={acting}>
						{lanes.map((lane) => (
							<Lane
								key={laneName(lane)}
								project={project}
								lane={lane}
								chosen={chosen}
							/>
						))}
					</ActingContext.Provider>
				</TabPanel>
			</Tabs>
			<FinishedFeatures project={project} lanes={finished} />
			{/* The same confirmation as a card's merge on "Needs you":
			    its pull request and base, the commit the board showed, and the
			    decisions merging confirms. Rendered only while asked for. */}
			{confirming === null ? null : (
				<CardMergeDialog
					question={`Merge #${confirming.merge.pull_request_number} into ${confirming.merge.base}?`}
					title={confirming.card.title}
					headCommit={confirming.merge.head_commit}
					decisions={confirming.merge.decisions}
					busyLabel={WORDS.merge}
					onConfirm={() => merge(confirming.card, confirming.merge)}
					onCancel={() => setConfirming(null)}
				/>
			)}
		</section>
	);
}

/** What a card or a lane needs to act, from the board that holds it. */
type Acting = {
	/** The card whose Merge button is primary on phone, the first one of the
	 * page, since a page has at most one primary button; null when none. */
	primaryMerge: number | null;
	/** The caller's GitHub link and whether the project is stopped, which
	 * hold a merge back, by `mergeHeld`. */
	link: LinkState;
	stopped: boolean;
	/** Whether an action on #number is under way. */
	busy: (number: number) => boolean;
	/** The line a card shows, or the state a lane says, while an action on
	 * it is under way, such as "Closing…" or "Updating…"; null when none is. */
	pending: (number: number) => string | null;
	/** The action under way on #number, by the route's name; null when none
	 * is. */
	doing: (number: number) => string | null;
	/** What the last action on #number was refused with, or a note, until
	 * the next read; null when nothing was. */
	refusal: (number: number) => Said | null;
	/** Posts an action on #number, chosen from its menu when `fromMenu`. */
	act: (
		number: number,
		action: string,
		priority?: Priority,
		fromMenu?: boolean,
	) => void;
	/** Opens the confirmation of a card's merge, with what it names. */
	confirm: (card: BoardCard, merge: BoardMerge) => void;
	/** The card whose comment box is open, null when none is. */
	writing: number | null;
	/** Opens a card's comment box, or closes it with null. */
	write: (number: number | null) => void;
	/** Sends #number back with the owner's comment, answering whether it was
	 * sent. */
	sendBack: (number: number, comment: string) => Promise<boolean>;
};

/** What the board says on a card or under a lane's header until the next
 * read: a refusal, an alert, or a note, which is not. */
type Said = { words: string; alert: boolean };

const ActingContext = createContext<Acting | null>(null);

function useActing(): Acting {
	const acting = useContext(ActingContext);
	if (acting === null) throw new Error("A card acts only inside its board.");
	return acting;
}

/** The "…" menu of a card or a lane: the actions it offers in the slice's
 * order, its priority as a group of three when it offers one, and "Open on
 * GitHub" last, when its address is https. Nothing when it would be empty. */
function BoardMenu({
	number,
	actions,
	tags,
	webUrl,
	merge,
}: {
	number: number;
	actions: string[];
	tags: string[];
	webUrl: string | null;
	/** Opens the confirmation of its merge, for a card that has one. */
	merge?: () => void;
}) {
	const acting = useActing();
	const offered = MENU_ACTIONS.filter(
		([action]) =>
			actions.includes(action) &&
			(action !== "merge" || merge !== undefined) &&
			(action !== "send_back" || canSendBack(acting.link)),
	);
	const choose = (action: string) => {
		if (action === "merge") merge?.();
		else if (action === "send_back") acting.write(number);
		else acting.act(number, action, undefined, true);
	};
	const priority = actions.includes("priority");
	const link = webUrl !== null && linkable(webUrl);
	if (offered.length === 0 && !priority && !link) return null;
	const current = priorityOf(tags);
	return (
		<Menu
			label={`Actions for #${number}`}
			busy={acting.busy(number)}
			className={styles.menu}
		>
			{offered.map(([action, words]) => (
				<MenuItem key={action} onSelect={() => choose(action)}>
					{words}
				</MenuItem>
			))}
			{priority ? (
				<>
					{offered.length > 0 ? <MenuSeparator /> : null}
					<MenuGroup label="Priority">
						{PRIORITIES.map(([value, words]) => (
							<MenuRadio
								key={value}
								checked={value === current}
								onSelect={() => {
									if (value !== current) acting.act(number, "priority", value);
								}}
							>
								{words}
							</MenuRadio>
						))}
					</MenuGroup>
				</>
			) : null}
			{link ? (
				<>
					{offered.length > 0 || priority ? <MenuSeparator /> : null}
					<MenuLink href={webUrl} target="_blank" rel="noreferrer">
						Open on GitHub
					</MenuLink>
				</>
			) : null}
		</Menu>
	);
}

/** A lane: its header, then, unless collapsed, its five cells, of which
 * the phone shows the chosen column's alone. Whether it is collapsed is the
 * page's own state and is not stored; a finished feature starts collapsed,
 * every other lane open. */
function Lane({
	project,
	lane,
	chosen,
}: {
	project: string;
	lane: BoardLane;
	/** The column chosen on phone, by its key. */
	chosen: string;
}) {
	const [open, setOpen] = useState(!lane.collapsed);
	const cells = useId();
	const name = laneName(lane);
	const subject =
		lane.kind === "own" ? "the cards on their own" : `the cards of ${name}`;
	const chevron = (
		<button
			type="button"
			className={styles.chevron}
			aria-expanded={open}
			aria-controls={open ? cells : undefined}
			aria-label={`${open ? "Hide" : "Show"} ${subject}`}
			onClick={() => setOpen(!open)}
		>
			<svg viewBox="0 0 24 24" width="16" height="16" aria-hidden="true">
				<path d={open ? "m6 9 6 6 6-6" : "m9 18 6-6-6-6"} />
			</svg>
		</button>
	);
	// With no card in the chosen column, the phone shows the lane as one
	// line in place of its header and its cells.
	const nothing = !lane.cards.some((card) => card.column === chosen);
	const classes = [styles.lane, nothing && styles.nothing]
		.filter(Boolean)
		.join(" ");
	return (
		<section className={classes} aria-label={name}>
			<LaneHeader project={project} lane={lane} chevron={chevron} />
			{nothing ? (
				<p className={styles.nothingHere}>{`${lane.title} has nothing here`}</p>
			) : null}
			{lane.number === null ? null : <Refusal number={lane.number} />}
			{open ? (
				<div id={cells} className={styles.grid}>
					{COLUMN_KEYS.map((key) => (
						<Cell
							key={key}
							project={project}
							column={key}
							laneName={name}
							chosen={key === chosen}
							onItsOwn={lane.kind === "own"}
							featurePage={
								lane.kind === "feature" && lane.state !== "not_started"
							}
							cards={lane.cards.filter((card) => card.column === key)}
						/>
					))}
				</div>
			) : null}
		</section>
	);
}

/** A lane's header open: the chevron, then for a feature its mono number,
 * its title, its state and its steps; for the cards on their own, the title
 * alone. A feature's ends with its "…" menu. */
function LaneHeader({
	project,
	lane,
	chevron,
}: {
	project: string;
	lane: BoardLane;
	chevron: ReactNode;
}) {
	const acting = useActing();
	if (lane.kind === "own" || lane.number === null || lane.state === null) {
		return (
			<header className={styles.laneHeader}>
				{chevron}
				<h3 className={styles.laneTitle}>{lane.title}</h3>
			</header>
		);
	}
	const starting = acting.pending(lane.number);
	const { word, tone } =
		starting === null
			? laneStatus(lane.state)
			: { word: starting, tone: "running" as const };
	const progress = lane.progress;
	const counted =
		progress === null || progress.total === 0
			? null
			: `${progress.merged} of ${progress.total} merged`;
	return (
		<header className={styles.laneHeader}>
			{chevron}
			<span className={styles.laneNumber}>Feature #{lane.number}</span>
			<h3 className={styles.heading}>
				<LaneTitle project={project} lane={lane} className={styles.laneTitle} />
			</h3>
			<Status tone={tone}>{word}</Status>
			{progress === null || counted === null ? null : (
				<span className={styles.progress}>
					<StepsBar
						className={styles.steps}
						label={counted}
						steps={Array.from(
							{ length: progress.total },
							(_, at): StepMark =>
								at < progress.merged
									? "done"
									: at === progress.merged && tone === "running"
										? "current"
										: "to-do",
						)}
					/>
					<span className={styles.counted}>{counted}</span>
				</span>
			)}
			<span className={styles.laneEnd}>
				{lane.actions.includes("start") ? (
					<StartFeature number={lane.number} />
				) : null}
				<BoardMenu
					number={lane.number}
					actions={lane.actions}
					tags={[]}
					webUrl={lane.web_url}
				/>
			</span>
		</header>
	);
}

/** "Finished features (<n>)", folded and closed, under the lanes: each
 * merged or closed feature a row, its title opening its page, and when it
 * merged. Nothing when none is. */
function FinishedFeatures({
	project,
	lanes,
}: {
	project: string;
	lanes: BoardLane[];
}) {
	if (lanes.length === 0) return null;
	return (
		<details className={styles.finished}>
			<summary className={styles.finishedSummary}>
				Finished features ({lanes.length})
			</summary>
			<ul className={styles.finishedList} aria-label="Finished features">
				{lanes.map((lane) => (
					<li key={lane.number} className={styles.finishedRow}>
						<LaneTitle
							project={project}
							lane={lane}
							className={styles.finishedTitle}
						/>
						<span className={styles.mergedOn}>
							{lane.state === "closed"
								? "Closed"
								: lane.merged_on === null
									? "Merged"
									: `Merged · ${lane.merged_on}`}
						</span>
					</li>
				))}
			</ul>
		</details>
	);
}

/** A feature's title, linking to the feature's page. */
function LaneTitle({
	project,
	lane,
	className,
}: {
	project: string;
	lane: BoardLane;
	className?: string;
}) {
	if (lane.number === null)
		return <span className={className}>{lane.title}</span>;
	return (
		<PageLink className={className} href={featurePath(project, lane.number)}>
			{lane.title}
		</PageLink>
	);
}

/** One column's cell in a lane: its cards in their order. A group named by
 * its column, marked when its column is the one chosen, which the phone
 * shows alone. In "On their own" Backlog and Queued are where a dragged card
 * may drop, each taking only the move that ends in it, and each is marked
 * while such a drag is over it. */
function Cell({
	project,
	column,
	laneName,
	chosen,
	onItsOwn,
	featurePage,
	cards,
}: {
	project: string;
	/** Its column's key. */
	column: string;
	/** Its lane's name, which its button says. */
	laneName: string;
	chosen: boolean;
	onItsOwn: boolean;
	/** Whether its lane is a feature with a page, which the whole
	 * feature's card leads to. */
	featurePage: boolean;
	cards: BoardCard[];
}) {
	const element = useRef<HTMLDivElement>(null);
	const [over, setOver] = useState(false);
	// Whether it shows every card past the first FOLDED_CARDS: the page's own
	// state, kept across reads since the cell keeps its key.
	const [unfolded, setUnfolded] = useState(false);
	const toggle = useRef<HTMLButtonElement>(null);
	const list = useId();
	// Read at the drop, so the effect is not made again each render.
	const acting = useActing();
	const act = useRef(acting.act);
	act.current = acting.act;
	const target = onItsOwn && (column === "backlog" || column === "queued");
	useEffect(() => {
		const cell = element.current;
		if (!target || cell === null) return;
		return dropTargetForElements({
			element: cell,
			canDrop: ({ source }) =>
				isDragged(source.data) && (source.data as Dragged).to === column,
			onDragEnter: () => setOver(true),
			onDragLeave: () => setOver(false),
			// Posted as the menu posts it: the board reads again once done,
			// and a refusal shows on the card.
			onDrop: ({ source }) => {
				setOver(false);
				const dragged = source.data as Dragged;
				act.current(dragged.number, dragged.action);
			},
		});
	}, [target, column]);
	const classes = [
		styles.cell,
		chosen && styles.chosen,
		over && styles.dropTarget,
	]
		.filter(Boolean)
		.join(" ");
	// Done shows its newest two, any other cell that folds its first ten.
	const most = column === "done" ? FOLDED_DONE : FOLDED_CARDS;
	const folds = !NEVER_FOLDED.has(column) && cards.length > most;
	// Folded, a card past the first ones still shows while its start or move
	// back is shown at once, so it never seems to vanish.
	const shown =
		folds && !unfolded
			? cards.filter(
					(card, at) => at < most || acting.pending(card.number) !== null,
				)
			: cards;
	const words = unfolded
		? "Show less"
		: column === "done"
			? `Show all ${cards.length}`
			: `Show ${cards.length - shown.length} more`;
	const fold = () => {
		// Drawn at once, so the button, which keeps the focus, is brought into
		// view where the folded cell leaves it.
		flushSync(() => setUnfolded(!unfolded));
		if (unfolded) toggle.current?.scrollIntoView?.({ block: "nearest" });
	};
	return (
		// A group of cards, not of form controls, which a fieldset is for.
		// biome-ignore lint/a11y/useSemanticElements: see above.
		<div
			ref={element}
			className={classes}
			role="group"
			aria-label={COLUMN_NAMES[column] ?? column}
		>
			{cards.length === 0 ? null : (
				<ul id={list} className={styles.cards}>
					{shown.map((card) =>
						card.whole_feature ? (
							<WholeFeatureItem
								key={card.number}
								project={project}
								card={card}
								page={featurePage}
							/>
						) : (
							<CardItem
								key={card.number}
								project={project}
								card={card}
								move={moveOf(card, onItsOwn)}
							/>
						),
					)}
				</ul>
			)}
			{folds ? (
				<Button
					ref={toggle}
					kind="ghost"
					className={styles.more}
					aria-expanded={unfolded}
					aria-controls={list}
					aria-label={`${words} in ${COLUMN_NAMES[column] ?? column}, ${laneName}`}
					onClick={fold}
				>
					{words}
				</Button>
			) : null}
		</div>
	);
}

/** The card of a feature's last job, the review and landing of the whole
 * feature, last in its lane: "Feature #<n>" in mono and its title, both
 * leading to the feature's page, or to the parent on GitHub while the
 * feature is not started and has no page, and its line. Told apart from the
 * cards by its stronger border; one in Needs you still takes the accent
 * outline. It offers nothing, so it has no menu and is never dragged: the
 * owner merges a feature from "Needs you" or its page. */
function WholeFeatureItem({
	project,
	card,
	page,
}: {
	project: string;
	card: BoardCard;
	/** Whether the feature has a page, which it is not before it started. */
	page: boolean;
}) {
	const classes = [
		styles.card,
		styles.wholeFeature,
		card.column === "needs_you" && styles.needsYou,
	]
		.filter(Boolean)
		.join(" ");
	const link = (className: string | undefined, children: string) =>
		page ? (
			<PageLink className={className} href={featurePath(project, card.number)}>
				{children}
			</PageLink>
		) : linkable(card.web_url) ? (
			<a
				className={className}
				href={card.web_url}
				target="_blank"
				rel="noreferrer"
			>
				{children}
			</a>
		) : (
			<span className={className}>{children}</span>
		);
	return (
		<li className={classes}>
			<div className={styles.cardTop}>
				{link(styles.number, `Feature #${card.number}`)}
			</div>
			{link(styles.cardTitle, card.title)}
			<p className={styles.line}>{card.line}</p>
		</li>
	);
}

/** A card, by "Kanban column and card": its number in mono and its title,
 * both linking to its page, its line, and its tags as badges, "Your step" in
 * the needs you colours. One in Needs you takes the accent outline. Its "…"
 * menu sits beside its number. */
function CardItem({
	project,
	card,
	move,
}: {
	project: string;
	card: BoardCard;
	/** The move it may make by dragging, null when it is not dragged. */
	move: Move | null;
}) {
	const acting = useActing();
	const { merge } = card;
	const drag = useDrag(card.number, move);
	const classes = [
		styles.card,
		card.column === "needs_you" && styles.needsYou,
		drag.state === "lifted" && styles.lifted,
		drag.state === "dragging" && styles.dragging,
	]
		.filter(Boolean)
		.join(" ");
	// Dragged by its title, a movable card drags itself, never its link.
	const fixed = move === null ? undefined : false;
	return (
		<li ref={drag.ref} className={classes}>
			<div className={styles.cardTop}>
				<CardLink
					project={project}
					card={card}
					className={styles.number}
					draggable={fixed}
				>
					{`#${card.number}`}
				</CardLink>
				<BoardMenu
					number={card.number}
					actions={card.actions}
					tags={card.tags}
					webUrl={card.web_url}
					merge={
						merge === null || !canMerge(acting.link, acting.stopped)
							? undefined
							: () => acting.confirm(card, merge)
					}
				/>
			</div>
			<CardLink
				project={project}
				card={card}
				className={styles.cardTitle}
				draggable={fixed}
			>
				{card.title}
			</CardLink>
			<p className={styles.line}>{acting.pending(card.number) ?? card.line}</p>
			<Refusal number={card.number} />
			{card.tags.length === 0 ? null : (
				<span className={styles.tags}>
					{card.tags.map((tag) => (
						<Badge
							key={tag}
							className={tag === YOUR_STEP ? styles.yourStep : undefined}
						>
							{tag}
						</Badge>
					))}
				</span>
			)}
			<CardButtons project={project} card={card} />
			{acting.writing === card.number ? (
				<CommentBox
					label={SEND_BACK_PROMPT}
					busyLabel={WORDS.send_back}
					cancel={() => acting.write(null)}
					send={(comment) => acting.sendBack(card.number, comment)}
				/>
			) : null}
		</li>
	);
}

/** Makes a movable card draggable, while the window is 640px wide or more
 * and no action on it is under way. Its state: `lifted` while the browser
 * takes its picture, which the pointer then carries, with `--shadow-1` and
 * the focus outline; `dragging` while the drag goes on, its place showing a
 * faded copy; `idle` otherwise. */
function useDrag(
	number: number,
	move: Move | null,
): {
	ref: RefObject<HTMLLIElement | null>;
	state: "idle" | "lifted" | "dragging";
} {
	const acting = useActing();
	const ref = useRef<HTMLLIElement>(null);
	const [state, setState] = useState<"idle" | "lifted" | "dragging">("idle");
	// Read when a drag starts, so the effect is not made again each render.
	const busy = useRef(acting.busy);
	busy.current = acting.busy;
	const to = move?.to ?? null;
	const action = move?.action ?? null;
	useEffect(() => {
		const element = ref.current;
		if (to === null || action === null || element === null) return;
		return draggable({
			element,
			getInitialData: (): Dragged => ({
				boardCard: true,
				number,
				to,
				action,
			}),
			canDrag: () =>
				window.matchMedia(DRAG_WIDTH).matches && !busy.current(number),
			// The browser takes the drag's picture once this returns, so the
			// lifted style is drawn at once rather than at React's next turn.
			onGenerateDragPreview: () => flushSync(() => setState("lifted")),
			onDragStart: () => setState("dragging"),
			onDrop: () => setState("idle"),
		});
	}, [number, to, action]);
	return { ref, state };
}

/** A card that needs the owner's main action as a button, at every width:
 * Merge, primary on the first such card of the page and secondary after it,
 * held with why under it by the rules Needs you holds it by, or Mark as
 * done for a step of the owner, secondary; then Send back, secondary, for a
 * card that can be sent back, held with why under it while the owner's
 * GitHub link is missing or expired, and gone while its box is open; each
 * beside a secondary Open. They are the components Needs you, a card's page,
 * a feature's page and a step's page draw.
 * Both act through the same code as the menu. While Merge or Done is under
 * way, from the button or the menu, its button is busy and says what the
 * card's line says, "Merging…" or "Closing…", then "Updating…"; while any
 * other action is, they are disabled. Nothing for any other card. */
function CardButtons({ project, card }: { project: string; card: BoardCard }) {
	const acting = useActing();
	const heldId = useId();
	const sendHeldId = useId();
	if (card.column !== "needs_you") return null;
	const merge = mergeOf(card);
	const done = card.actions.includes("done");
	const sendBack = card.actions.includes("send_back");
	if (merge === null && !done && !sendBack) return null;
	const busy = acting.busy(card.number);
	const doing = acting.doing(card.number);
	const words = acting.pending(card.number) ?? undefined;
	// Why each is held; one line when both are held for the same reason.
	const mergeLine =
		merge === null ? null : mergeHeld(acting.link, acting.stopped);
	const sendLine = sendBack ? linkHeld(acting.link) : null;
	const open = card.card
		? () => navigate(cardPath(project, card.number))
		: linkable(card.web_url)
			? () => window.open(card.web_url, "_blank", "noreferrer")
			: null;
	return (
		<>
			<div className={styles.cardButtons}>
				{merge === null ? null : (
					<MergeButton
						primary={acting.primaryMerge === card.number}
						link={acting.link}
						stopped={acting.stopped}
						heldId={heldId}
						label={`Merge #${card.number}`}
						busy={doing === "merge"}
						busyLabel={words}
						locked={busy && doing !== "merge"}
						onPress={() => acting.confirm(card, merge)}
					/>
				)}
				{sendBack && acting.writing !== card.number ? (
					<SendBackButton
						link={acting.link}
						heldId={sendLine === mergeLine ? heldId : sendHeldId}
						label={`Send back #${card.number}`}
						busy={doing === "send_back"}
						busyLabel={words}
						locked={busy && doing !== "send_back"}
						onPress={() => acting.write(card.number)}
					/>
				) : null}
				{done ? (
					<MarkDoneButton
						kind="secondary"
						label={`Mark as done #${card.number}`}
						busy={doing === "done"}
						busyLabel={words}
						locked={busy && doing !== "done"}
						onPress={() => acting.act(card.number, "done")}
					/>
				) : null}
				{open === null ? null : (
					<Button
						kind="secondary"
						aria-label={`Open #${card.number}`}
						onClick={open}
					>
						Open
					</Button>
				)}
			</div>
			<HeldLine id={heldId} line={mergeLine} />
			{sendLine === mergeLine ? null : (
				<HeldLine id={sendHeldId} line={sendLine} />
			)}
		</>
	);
}

/** What an action on #number was refused with, under its card's line or
 * its lane's header, until the next read. */
function Refusal({ number }: { number: number }) {
	const said = useActing().refusal(number);
	if (said === null) return null;
	return said.alert ? (
		<p className={styles.refusal} role="alert">
			{said.words}
		</p>
	) : (
		<p className={styles.note}>{said.words}</p>
	);
}

/** "Start feature", a secondary button on the header of a lane not
 * started, which puts the pick-up label on its parent. */
function StartFeature({ number }: { number: number }) {
	const acting = useActing();
	return (
		<Button
			kind="secondary"
			disabled={acting.busy(number)}
			onClick={() => acting.act(number, "start")}
		>
			Start feature
		</Button>
	);
}

/** Where a card's number and title lead: its page for a card; for an issue
 * that is no card, which has no page, the issue on GitHub when its address
 * is https, and plain text otherwise. */
function CardLink({
	project,
	card,
	className,
	draggable,
	children,
}: {
	project: string;
	card: BoardCard;
	className?: string;
	/** False in a card that is dragged, so the card moves and not the link. */
	draggable?: false;
	children: string;
}) {
	if (card.card) {
		return (
			<PageLink
				className={className}
				href={cardPath(project, card.number)}
				draggable={draggable}
			>
				{children}
			</PageLink>
		);
	}
	return linkable(card.web_url) ? (
		<a
			className={className}
			href={card.web_url}
			target="_blank"
			rel="noreferrer"
			draggable={draggable}
		>
			{children}
		</a>
	) : (
		<span className={className}>{children}</span>
	);
}

/** A link to a page of Dev flow's own, followed without a reload. */
function PageLink({
	href,
	className,
	draggable,
	children,
}: {
	href: string;
	className?: string;
	draggable?: false;
	children: string;
}) {
	return (
		<a
			className={className}
			href={href}
			draggable={draggable}
			onClick={(event) => {
				if (plainClick(event)) {
					event.preventDefault();
					navigate(href);
				}
			}}
		>
			{children}
		</a>
	);
}
