// A project's board, on its page in place of the feature panels and the cards table: one card,
// a header row of the five columns, each with its count, then a lane per feature and the cards on
// their own last, each lane a row of the five columns' cells. A lane's header has a chevron that
// hides its cards, its number, its title linking to the feature's page, its state and its steps;
// a finished feature starts folded to one line. A card shows its number and title, linking to its
// page, its line and its tags. Read from the board's route, which reads what Dev flow stored,
// never GitHub; every text from GitHub is shown as text. See "The board" and "A project's page"
// in devflow/README.md, and the design in devflow/docs/board/.
import { Badge, EmptyState, Status, type StatusTone } from "@platform/ui";
import { type ReactNode, useId, useState } from "react";
import { navigate, plainClick } from "./address";
import type { components } from "./api/schema";
import styles from "./board.module.css";
import { type StepMark, StepsBar, stateWord } from "./cards";
import { cardPath, featurePath } from "./sections";
import { linkable } from "./waiting";

export type Board = components["schemas"]["Board"];
export type BoardLane = Board["lanes"][number];
export type BoardCard = BoardLane["cards"][number];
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

/** How the page reads a project's board, Dev flow's API in the page and a
 * test's own in a test. */
export type BoardApi = {
	loadBoard: (id: string) => Promise<Board>;
};

/** How many cards a column holds across every lane, by its key. */
export const countOf = (board: Board, key: string): number =>
	board.columns.find((column) => column.key === key)?.count ?? 0;

/** The board's counts as the page's one summary line, "9 cards: 2 being
 * built, 2 need you, 2 queued, 1 in backlog, 2 done.", leaving out a column
 * with none. */
export function boardSummary(board: Board): string {
	const [backlog, queued, inProgress, needsYou, done] = COLUMN_KEYS.map((key) =>
		countOf(board, key),
	) as [number, number, number, number, number];
	const total = backlog + queued + inProgress + needsYou + done;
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
}: {
	project: string;
	board?: Board | null;
}) {
	if (board === undefined) return null;
	if (board === null) {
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
	return (
		<section className={styles.board} aria-label="Board">
			<ul className={`${styles.grid} ${styles.columns}`} aria-label="Columns">
				{COLUMN_KEYS.map((key) => (
					<li key={key} className={styles.column}>
						<span className={styles.columnName}>{COLUMN_NAMES[key]}</span>
						<span className={styles.count}>
							{board.columns.find((column) => column.key === key)?.count ?? 0}
						</span>
					</li>
				))}
			</ul>
			{board.lanes.map((lane) => (
				<Lane key={laneName(lane)} project={project} lane={lane} />
			))}
		</section>
	);
}

/** A lane: its header, then, unless collapsed, its five cells. Whether it
 * is collapsed is the page's own state and is not stored; a finished
 * feature starts collapsed, every other lane open. */
function Lane({ project, lane }: { project: string; lane: BoardLane }) {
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
	// A finished feature folded: one line, its title, Merged and its date.
	const folded = !open && lane.state === "merged";
	return (
		<section className={styles.lane} aria-label={name}>
			{folded ? (
				<header className={`${styles.laneHeader} ${styles.folded}`}>
					{chevron}
					<span className={styles.laneNumber}>{name}</span>
					<LaneTitle
						project={project}
						lane={lane}
						className={styles.foldedTitle}
					/>
					<span className={styles.mergedOn}>
						{lane.merged_on === null ? "Merged" : `Merged · ${lane.merged_on}`}
					</span>
				</header>
			) : (
				<LaneHeader project={project} lane={lane} chevron={chevron} />
			)}
			{open ? (
				<div id={cells} className={styles.grid}>
					{COLUMN_KEYS.map((key) => (
						<Cell
							key={key}
							project={project}
							name={COLUMN_NAMES[key] ?? key}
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
 * alone. Actions on it come in a later slice. */
function LaneHeader({
	project,
	lane,
	chevron,
}: {
	project: string;
	lane: BoardLane;
	chevron: ReactNode;
}) {
	if (lane.kind === "own" || lane.number === null || lane.state === null) {
		return (
			<header className={styles.laneHeader}>
				{chevron}
				<h3 className={styles.laneTitle}>{lane.title}</h3>
			</header>
		);
	}
	const { word, tone } = laneStatus(lane.state);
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
		</header>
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

/** One column's cell in a lane: its name, shown on phone where the cells
 * stack, and its cards in their order. A group named by its column. */
function Cell({
	project,
	name,
	cards,
}: {
	project: string;
	name: string;
	cards: BoardCard[];
}) {
	return (
		// A group of cards, not of form controls, which a fieldset is for.
		// biome-ignore lint/a11y/useSemanticElements: see above.
		<div className={styles.cell} role="group" aria-label={name}>
			<p className={styles.cellName} aria-hidden="true">
				{name}
			</p>
			{cards.length === 0 ? null : (
				<ul className={styles.cards}>
					{cards.map((card) => (
						<CardItem key={card.number} project={project} card={card} />
					))}
				</ul>
			)}
		</div>
	);
}

/** A card, by "Kanban column and card": its number in mono and its title,
 * both linking to its page, its line, and its tags as badges, "Your step" in
 * the needs you colours. One in Needs you takes the accent outline. The "…"
 * menu comes in a later slice. */
function CardItem({ project, card }: { project: string; card: BoardCard }) {
	const classes = [styles.card, card.column === "needs_you" && styles.needsYou]
		.filter(Boolean)
		.join(" ");
	return (
		<li className={classes}>
			<CardLink project={project} card={card} className={styles.number}>
				{`#${card.number}`}
			</CardLink>
			<CardLink project={project} card={card} className={styles.cardTitle}>
				{card.title}
			</CardLink>
			<p className={styles.line}>{card.line}</p>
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
		</li>
	);
}

/** Where a card's number and title lead: its page for a card; for an issue
 * that is no card, which has no page, the issue on GitHub when its address
 * is https, and plain text otherwise. */
function CardLink({
	project,
	card,
	className,
	children,
}: {
	project: string;
	card: BoardCard;
	className?: string;
	children: string;
}) {
	if (card.card) {
		return (
			<PageLink className={className} href={cardPath(project, card.number)}>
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
	children,
}: {
	href: string;
	className?: string;
	children: string;
}) {
	return (
		<a
			className={className}
			href={href}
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
