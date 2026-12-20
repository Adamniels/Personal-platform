// A card of Dev flow's own whose pull request waits for the owner, as "Waiting for you" shows it
// under "Pull requests waiting", in the detail's frame: where it is, its title,
// the report's summary, the tiles of the check Dev flow ran, the reviewer's verdict on the commit
// and the decisions, then why it waits, each decision the agent marked for him, what the reviewer
// said and its pictures; and Merge, the owner's own merge, behind a confirmation, Send back, his
// comment posted as him on the pull request, which starts the card's fix, and Open on GitHub. The
// commit shown, the one the run built and the check passed on, travels with the merge, so a pull
// request that moved on is refused, never merged. Every text came from the code host or the agent
// and is shown as text. See "The pages" and "What waits" in devflow/README.md.
import { Button, Dialog, Status, TextArea, useToast } from "@platform/ui";
import { type FormEvent, useId, useState } from "react";
import {
	type ActionsApi,
	describe,
	EXPIRED,
	type LinkState,
	UNLINKED,
} from "./actions";
import { WhyCiFailed } from "./ci-failure";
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
import { askNavAgain } from "./nav-attention";
import { cardScreenshot, Screenshots } from "./screenshots";
import { type CardItem, Decisions, linkable } from "./waiting";
import styles from "./waiting.module.css";

export const STOPPED_PROJECT =
	"The project is stopped: resume it before you merge.";

export type WaitingCardProps = {
	card: CardItem;
	/** Whether Merge is the view's one primary button. */
	primary: boolean;
	link: LinkState;
	api: ActionsApi;
	/** Reads the list again. */
	reload: () => Promise<unknown>;
};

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

/** The confirmation before a card's merge, on "Waiting for you" and on the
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
 * Merge, while it is offered or only the project's stop hides it, Send back
 * and Open on GitHub. */
export function WaitingCard({
	card,
	primary,
	link,
	api,
	reload,
}: WaitingCardProps) {
	const toast = useToast();
	const lineId = useId();
	const [confirming, setConfirming] = useState(false);
	const [writing, setWriting] = useState(false);
	const [text, setText] = useState("");
	const [sending, setSending] = useState(false);
	const [refusal, setRefusal] = useState<string | null>(null);
	const linkLine =
		link === "none" ? UNLINKED : link === "needs_relink" ? EXPIRED : null;
	// Merge is shown while it is offered, and, disabled with its line, while only
	// the project's stop hides it; otherwise Send back is the first button.
	const mergeShown = card.can_merge || card.ci_passed;
	const line = card.can_merge || !mergeShown ? linkLine : STOPPED_PROJECT;

	async function merge() {
		try {
			await api.mergeCard(card.project_id, card.number, card.head_commit);
			setRefusal(null);
			toast.success(`Merged #${card.pull_request_number}`);
		} catch (error) {
			setRefusal(describe(error));
		}
		setConfirming(false);
		await reload();
		// Whatever it answered, a merge may change what needs the owner.
		askNavAgain();
	}

	async function send(event: FormEvent) {
		event.preventDefault();
		if (text.trim() === "") return;
		setSending(true);
		try {
			await api.sendBackCard(card.project_id, card.number, text);
			setRefusal(null);
			setWriting(false);
			setText("");
			toast.success(`Sent back #${card.pull_request_number}`);
		} catch (error) {
			setRefusal(describe(error));
		} finally {
			setSending(false);
		}
		await reload();
		askNavAgain();
	}

	function cancel() {
		setWriting(false);
		setText("");
	}

	return (
		<Detail
			title={card.title}
			where={[
				`${card.owner}/${card.project_name}`,
				`pull request #${card.pull_request_number}`,
				`${short(card.head_commit)} → ${card.base}`,
			]}
			status={<Status tone="needs-you">Waiting for you</Status>}
			needsYou
			lede={card.summary === "" ? null : <Inline text={card.summary} />}
			actions={
				<>
					{refusal === null ? null : (
						<p className={styles.refusal} role="alert">
							{refusal}
						</p>
					)}
					{writing ? (
						<form className={styles.comment} onSubmit={send}>
							<TextArea
								label="What should the developer change?"
								value={text}
								rows={4}
								onChange={(event) => setText(event.target.value)}
							/>
							<div className={styles.actions}>
								<Button type="submit" disabled={sending || text.trim() === ""}>
									Send
								</Button>
								<Button kind="ghost" onClick={cancel}>
									Cancel
								</Button>
							</div>
						</form>
					) : null}
					<div className={styles.actions}>
						{mergeShown ? (
							<Button
								kind={primary ? "primary" : "secondary"}
								disabled={line !== null || link !== "linked"}
								aria-describedby={line === null ? undefined : lineId}
								onClick={() => setConfirming(true)}
							>
								Merge
							</Button>
						) : null}
						{writing ? null : (
							<Button
								disabled={link !== "linked"}
								aria-describedby={linkLine === null ? undefined : lineId}
								onClick={() => setWriting(true)}
							>
								Send back
							</Button>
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
					{line === null ? null : (
						<p id={lineId} className={styles.why}>
							{line}
						</p>
					)}
					{/* Rendered only while asked for, so a card holds no hidden text. */}
					{confirming ? (
						<CardMergeDialog
							question={`Merge #${card.pull_request_number} into ${card.base}?`}
							title={card.title}
							headCommit={card.head_commit}
							decisions={card.decisions.length}
							onConfirm={merge}
							onCancel={() => setConfirming(false)}
						/>
					) : null}
				</>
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
