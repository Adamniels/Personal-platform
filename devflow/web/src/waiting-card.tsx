// A card of Dev flow's own whose pull request waits for the owner, as "Needs you" shows it
// under "Pull requests waiting", in the detail's frame: where it is, its title,
// the report's summary, the tiles of the check Dev flow ran, the reviewer's verdict on the commit
// and the decisions, then why it waits, each decision the agent marked for him, what the reviewer
// said and its pictures; and Merge, the owner's own merge, behind a confirmation, Send back, his
// comment posted as him on the pull request, which starts the card's fix, and Open on GitHub. The
// commit shown, the one the run built and the check passed on, travels with the merge, so a pull
// request that moved on is refused, never merged. Every text came from the code host or the agent
// and is shown as text. See "The pages" and "What waits" in devflow/README.md.
import { Dialog, Status } from "@platform/ui";
import { useId, useState } from "react";
import {
	type Acting,
	MERGING,
	pressed,
	SaidLine,
	SENDING_BACK,
} from "./acting";
import type { ActionsApi, LinkState } from "./actions";
import { WhyCiFailed } from "./ci-failure";
import { CommentBox } from "./comment-box";
import {
	ActionNote,
	count,
	Detail,
	decisionsTile,
	reviewTile,
	short,
	type Tile,
	Tiles,
} from "./detail";
import { Inline } from "./format";
import {
	HeldLine,
	linkHeld,
	MergeButton,
	merged,
	mergeHeld,
	SEND_BACK_PROMPT,
	SendBackButton,
	sentBack,
} from "./owner-actions";
import { cardScreenshot, Screenshots } from "./screenshots";
import {
	type CardItem,
	Decisions,
	linkable,
	type WaitingList,
} from "./waiting";
import styles from "./waiting.module.css";

export type WaitingCardProps = {
	card: CardItem;
	/** Whether Merge is the view's one primary button. */
	primary: boolean;
	link: LinkState;
	api: ActionsApi;
	/** How the list acts, which keeps what is under way on the card while
	 * it goes from the list. */
	acting: Acting<WaitingList>;
};

/** The card's key on the list, its item's own. */
export const cardKey = (card: { project_id: string; number: number }) =>
	`card/${card.project_id}/${card.number}`;

/** Whether the list, as read, no longer holds the card: merged, or sent
 * back to be fixed. */
const gone = (key: string) => (list: WaitingList) =>
	!list.cards.some((each) => cardKey(each) === key);

/** The card's tiles: the check Dev flow ran, CI on the commit merging names,
 * the review of the commit, and the decisions. CI is Passed when Merge is
 * offered, or only the project's stop hides it. */
export function cardTiles(card: CardItem): Tile[] {
	const { check } = card;
	const passed = card.can_merge || card.ci_passed;
	return [
		{
			label: "The check",
			tone: check.exit_code === 0 ? "done" : "failed",
			status: check.exit_code === 0 ? "Passed" : "Failed",
			line: `${check.command ?? "the project's check"} · exit ${check.exit_code}`,
		},
		{
			label: "CI",
			tone: passed ? "done" : "failed",
			status: passed ? "Passed" : "Not passed",
			line: `on ${short(card.head_commit)}`,
		},
		reviewTile(card.review, "no review of this commit yet"),
		decisionsTile(card.decisions.length, card.other_decisions),
	];
}

/** "Merging confirms the 2 decisions", beside Merge. */
export const mergeConfirms = (decisions: number) =>
	`Merging confirms the ${count(decisions, "decision")}`;

/** The confirmation before a card's merge, on "Needs you" and on the
 * board: the question, the card's title and the commit merged, and how many
 * decisions merging confirms when that is known. */
export function CardMergeDialog({
	question,
	title,
	headCommit,
	decisions,
	busyLabel,
	onConfirm,
	onCancel,
}: {
	question: string;
	title: string;
	headCommit: string;
	decisions?: number;
	/** What Merge says while onConfirm is pending, such as "Merging…". */
	busyLabel?: string;
	onConfirm: () => Promise<void>;
	onCancel: () => void;
}) {
	return (
		<Dialog
			open
			title={question}
			confirmLabel="Merge"
			busyLabel={busyLabel}
			onConfirm={onConfirm}
			onCancel={onCancel}
		>
			<div className={styles.confirm}>
				<p className={styles.text}>{title}</p>
				<p className={styles.text}>
					<code className={styles.commit}>{short(headCommit)}</code>
				</p>
				{decisions !== undefined && decisions > 0 ? (
					<p className={styles.text}>
						This confirms {count(decisions, "decision")} the agent made.
					</p>
				) : null}
			</div>
		</Dialog>
	);
}

/** One waiting card: its frame, what the owner needs to judge it, and its
 * actions, `WaitingCardActions`. */
export function WaitingCard({
	card,
	primary,
	link,
	api,
	acting,
}: WaitingCardProps) {
	return (
		<Detail
			where={[
				`${card.owner}/${card.project_name}`,
				`pull request #${card.pull_request_number}`,
				`${short(card.head_commit)} → ${card.base}`,
			]}
			status={<Status tone="needs-you">Waiting for you</Status>}
			needsYou
			lede={card.summary === "" ? null : <Inline text={card.summary} />}
			actions={
				<WaitingCardActions
					card={card}
					primary={primary}
					link={link}
					api={api}
					acting={acting}
				/>
			}
		>
			<Tiles tiles={cardTiles(card)} />
			{card.reason === null ? null : (
				<div className={styles.block}>
					<h3 className={styles.label}>Why it waits</h3>
					<p className={styles.text}>{card.reason}</p>
				</div>
			)}
			{card.ci_failure === null ? null : (
				<WhyCiFailed failure={card.ci_failure} />
			)}
			{card.decisions.length > 0 ? (
				<Decisions decisions={card.decisions} others={card.other_decisions} />
			) : null}
			{card.review === null || card.review.summary === "" ? null : (
				<div className={styles.block}>
					<h3 className={styles.label}>The reviewer</h3>
					<p className={styles.text}>
						<Inline text={card.review.summary} />
					</p>
				</div>
			)}
			{card.screenshots === null ? null : (
				<Screenshots
					address={(name) => cardScreenshot(card.project_id, card.number, name)}
					groups={card.screenshots.groups}
					note={card.screenshots.note}
				/>
			)}
		</Detail>
	);
}

/** What the owner can do with a waiting card, on its item and on its own
 * page alike, so the two cannot differ: Merge, while it is offered or only
 * the project's stop hides it, Send back and Open on GitHub. */
export function WaitingCardActions({
	card,
	primary,
	link,
	api,
	acting,
}: WaitingCardProps) {
	const lineId = useId();
	const sendLineId = useId();
	const on = cardKey(card);
	const [confirming, setConfirming] = useState(false);
	const [writing, setWriting] = useState(false);
	// While one of its actions is under way, the button pressed says so and
	// the other is locked.
	const doing = acting.doing(on);
	const merging = pressed(doing, "merge");
	const sendingBack = pressed(doing, "send-back");
	const linkLine = linkHeld(link);
	// Merge is shown while it is offered, and, disabled with its line, while only
	// the project's stop hides it; otherwise Send back is the first button.
	const mergeShown = card.can_merge || card.ci_passed;
	const stopped = mergeShown && !card.can_merge;
	const line = mergeShown ? mergeHeld(link, stopped) : linkLine;
	// Send back is held only by the link: when Merge is held for another
	// reason, its own line says why, as on the board.
	const sendLine = linkLine === line ? null : linkLine;

	/** Merges the card: the dialog stays, saying "Merging…", until the
	 * request answers, then closes; Merge says "Updating…" until the list no
	 * longer holds the card. */
	async function merge() {
		acting.forget(on, "send-back");
		await acting.act(on, {
			what: "merge",
			number: card.number,
			words: MERGING,
			request: () =>
				api.mergeCard(card.project_id, card.number, card.head_commit),
			shows: gone(on),
			toast: merged(card.pull_request_number),
		});
		setConfirming(false);
	}

	/** Sends the card back with the owner's words: the box stays, locked,
	 * until the request answers, and closes on a success. */
	async function send(comment: string): Promise<boolean> {
		acting.forget(on, "merge");
		const sent = await acting.act(on, {
			what: "send-back",
			number: card.number,
			words: SENDING_BACK,
			request: () => api.sendBackCard(card.project_id, card.number, comment),
			shows: gone(on),
			toast: sentBack(card.pull_request_number),
		});
		if (sent) setWriting(false);
		return sent;
	}

	return (
		<>
			<SaidLine said={acting.said(on, "merge")} />
			<SaidLine said={acting.said(on, "send-back")} />
			{writing ? (
				<CommentBox
					label={SEND_BACK_PROMPT}
					send={send}
					busyLabel={SENDING_BACK}
					locked={sendingBack.locked}
					cancel={() => setWriting(false)}
				/>
			) : null}
			<div className={styles.actions}>
				{mergeShown ? (
					<MergeButton
						primary={primary}
						link={link}
						stopped={stopped}
						heldId={lineId}
						busy={merging.busy}
						busyLabel={merging.busyLabel}
						locked={merging.locked}
						onPress={() => setConfirming(true)}
					/>
				) : null}
				{writing ? null : (
					<SendBackButton
						link={link}
						heldId={sendLine === null ? lineId : sendLineId}
						busy={sendingBack.busy}
						busyLabel={sendingBack.busyLabel}
						locked={sendingBack.locked}
						onPress={() => setWriting(true)}
					/>
				)}
				{linkable(card.pull_request_url) ? (
					<a
						className={styles.open}
						href={card.pull_request_url}
						target="_blank"
						rel="noreferrer"
					>
						Open on GitHub
					</a>
				) : null}
				{mergeShown && card.decisions.length > 0 ? (
					<ActionNote>{mergeConfirms(card.decisions.length)}</ActionNote>
				) : null}
			</div>
			<HeldLine id={lineId} line={line} />
			<HeldLine id={sendLineId} line={sendLine} />
			{/* Rendered only while asked for, so a card holds no hidden text. */}
			{confirming ? (
				<CardMergeDialog
					question={`Merge #${card.pull_request_number} into ${card.base}?`}
					title={card.title}
					headCommit={card.head_commit}
					decisions={card.decisions.length}
					busyLabel={MERGING}
					onConfirm={merge}
					onCancel={() => setConfirming(false)}
				/>
			) : null}
		</>
	);
}
