// A card of Dev flow's own that stopped, a feature the owner stopped, and a project whose runs keep
// failing outside their cards, as "Needs you" shows them under Stopped. A card Dev flow
// stopped says why, with "A hint for the agent, if you have one" and "Run again", which posts the
// hint as the owner's comment on the card's issue, the comment that runs it again, and "Open on
// GitHub", and no Merge, as part 1 does for the runner's stopped items. A card the owner stopped
// says so, with "Run again" and, for a card on its own, "Drop the card", behind a dialog, and no
// hint, since nothing went wrong in it; a feature he stopped says so, with "Run again". What a
// stopped card offers is `StoppedCardActions`, which its own page under Projects draws too, so the
// two cannot differ. A failing project says Dev flow cannot run its cards, and why, so a broken
// machine is not silent. Every text in any of them came from the code host, a worker or an agent,
// and is shown as text. See "Stops" in devflow/README.md.
import { Button, Dialog, Status, TextArea, useToast } from "@platform/ui";
import { type FormEvent, useId, useState } from "react";
import { type Acting, pressed, SaidLine } from "./acting";
import {
	type ActionsApi,
	describe,
	EXPIRED,
	type LinkState,
	UNLINKED,
} from "./actions";
import { ArrowLink, Detail } from "./detail";
import { Inline } from "./format";
import { askNavAgain } from "./nav-attention";
import { RunFeatureAgain, STOPPED_BY_YOU } from "./run-again";
import { featurePath } from "./sections";
import type {
	FailingProjectItem,
	StoppedCardItem,
	StoppedFeatureItem,
	WaitingList,
} from "./waiting";
import styles from "./waiting.module.css";

const DATE_TIME = new Intl.DateTimeFormat("en-GB", {
	dateStyle: "medium",
	timeStyle: "short",
});

/** The primary of a stopped card, whoever stopped it. */
export const RUN_AGAIN = "Run again";

/** The field of a card Dev flow stopped, whose words are posted as the
 * owner's comment, the comment that runs it again. */
export const HINT = "A hint for the agent, if you have one";

/** Why Run again waits on a card Dev flow stopped while the hint is
 * empty: the route runs it again only on a comment. */
export const HINT_NEEDED =
	"Dev flow runs it again on your comment, so Run again waits for a hint.";

/** Drop, on a card the owner stopped that is on its own. */
export const DROP = "Drop the card";

export type StoppedCardProps = {
	card: StoppedCardItem;
	link: LinkState;
	api: ActionsApi;
	/** Reads again what shows the card. */
	reload: () => Promise<unknown>;
	/** Whether a link is safe to make of the code host's address. */
	linkable: (address: string) => boolean;
	/** How the page acts, which follows a comment that runs the card again
	 * until the list no longer holds it. */
	acting: Acting<WaitingList>;
};

/** One stopped card: one the owner stopped, with Run again and Drop, or one
 * Dev flow stopped, with why and the hint that runs it again; and its issue
 * on GitHub. */
export function StoppedCard(props: StoppedCardProps) {
	const { card } = props;
	return card.stopped_by_owner ? (
		<Detail
			where={[`${card.owner}/${card.project_name}`, `card #${card.number}`]}
			status={<Status tone="needs-you">{STOPPED_BY_YOU}</Status>}
			needsYou
			lede={
				<>
					You stopped it{" "}
					<time dateTime={card.stopped_at}>
						{DATE_TIME.format(new Date(card.stopped_at))}
					</time>
					. Run it again where it was, or drop it from Dev flow.
				</>
			}
			actions={<StoppedCardActions {...props} />}
		/>
	) : (
		<Detail
			where={[`${card.owner}/${card.project_name}`, `card #${card.number}`]}
			status={<Status tone="failed">Stopped</Status>}
			needsYou={false}
			lede={
				<>
					Stopped{" "}
					<time dateTime={card.stopped_at}>
						{DATE_TIME.format(new Date(card.stopped_at))}
					</time>
					. Nothing more runs on it until you run it again.
				</>
			}
			actions={<StoppedCardActions {...props} />}
		>
			<div className={`${styles.block} ${styles.danger}`}>
				<h3 className={styles.label}>Why it stopped</h3>
				<p className={styles.text}>
					<Inline text={card.reason} />
				</p>
			</div>
		</Detail>
	);
}

/** What the owner can do with a stopped card, on its item and on its own
 * page alike: for one he stopped, Run again and Drop the card; for one Dev
 * flow stopped, the hint and Run again. */
export function StoppedCardActions(props: StoppedCardProps) {
	return props.card.stopped_by_owner ? (
		<RunAgainOrDrop {...props} />
	) : (
		<HintAndRunAgain {...props} />
	);
}

/** A card the owner stopped: Run again, the view's primary, and Drop the
 * card, for a card on its own, which asks first; no hint, since nothing went
 * wrong in it and its route takes no comment. */
function RunAgainOrDrop({
	card,
	link,
	api,
	reload,
	linkable,
}: StoppedCardProps) {
	const toast = useToast();
	const lineId = useId();
	const [busy, setBusy] = useState(false);
	const [confirming, setConfirming] = useState(false);
	const [refusal, setRefusal] = useState<string | null>(null);
	const linked = link === "linked";
	// A card of a feature is picked by its feature's label, so it has none to
	// take off.
	const droppable = card.feature_number === null;
	// Nothing to say while the link's state is still being read.
	const line = !droppable
		? null
		: link === "none"
			? UNLINKED
			: link === "needs_relink"
				? EXPIRED
				: null;

	async function act(what: () => Promise<void>, done: string) {
		setBusy(true);
		try {
			await what();
			setRefusal(null);
			toast.success(done);
		} catch (error) {
			setRefusal(describe(error));
		} finally {
			setBusy(false);
			setConfirming(false);
		}
		await reload();
		askNavAgain();
	}

	return (
		<>
			{refusal === null ? null : (
				<p className={styles.refusal} role="alert">
					{refusal}
				</p>
			)}
			<div className={styles.actions}>
				<Button
					kind="primary"
					disabled={busy}
					onClick={() =>
						act(
							() => api.runCardAgain(card.project_id, card.number),
							`Running #${card.number} again`,
						)
					}
				>
					{RUN_AGAIN}
				</Button>
				{droppable ? (
					<Button
						kind="secondary"
						disabled={busy || !linked}
						aria-describedby={line === null ? undefined : lineId}
						onClick={() => setConfirming(true)}
					>
						{DROP}
					</Button>
				) : null}
				{linkable(card.web_url) ? (
					<a
						className={styles.open}
						href={card.web_url}
						target="_blank"
						rel="noreferrer"
					>
						Open on GitHub
					</a>
				) : null}
			</div>
			{line === null ? null : (
				<p id={lineId} className={styles.why}>
					{line}
				</p>
			)}
			{confirming ? (
				<Dialog
					open
					title={`Drop #${card.number}?`}
					kind="destructive"
					confirmLabel="Drop"
					onConfirm={() =>
						act(
							() => api.dropCard(card.project_id, card.number),
							`Dropped #${card.number}`,
						)
					}
					onCancel={() => setConfirming(false)}
				>
					<p className={styles.text}>
						Dev flow takes its label off and leaves its branch.
					</p>
				</Dialog>
			) : null}
		</>
	);
}

/** A card Dev flow stopped: the hint, Run again, which posts it as the
 * owner's comment on the card's issue, the comment that runs it again, and
 * so waits for words, saying so, and its issue on GitHub. */
function HintAndRunAgain({
	card,
	link,
	api,
	linkable,
	acting,
}: StoppedCardProps) {
	const linkId = useId();
	const waitsId = useId();
	const [text, setText] = useState("");
	const on = `card/${card.project_id}/${card.number}`;
	const mine = pressed(acting.doing(on), "comment");
	const linked = link === "linked";
	// Nothing to say while the link's state is still being read.
	const line =
		link === "none" ? UNLINKED : link === "needs_relink" ? EXPIRED : null;
	const empty = text.trim() === "";
	const sending = mine.busy;

	async function send(event: FormEvent) {
		event.preventDefault();
		if (empty || !linked || sending) return;
		// Followed until the list no longer holds the card, which says it then.
		const sent = await acting.act(on, {
			what: "comment",
			number: card.number,
			words: "Sending…",
			request: () => api.sendBackCard(card.project_id, card.number, text),
			shows: (list) =>
				!list.stopped_cards.some(
					(each) =>
						each.project_id === card.project_id && each.number === card.number,
				),
			toast: `Commented on #${card.number}; it runs again`,
		});
		if (sent) setText("");
	}

	const described = [
		line === null ? null : linkId,
		empty ? waitsId : null,
	].filter((id) => id !== null);
	return (
		<>
			<SaidLine said={acting.said(on, "comment")} />
			<form className={styles.comment} onSubmit={send}>
				<TextArea
					label={HINT}
					value={text}
					rows={3}
					readOnly={sending}
					onChange={(event) => setText(event.target.value)}
				/>
				<div className={styles.actions}>
					<Button
						type="submit"
						kind="primary"
						busy={mine.busy}
						busyLabel={mine.busyLabel}
						disabled={!sending && (!linked || empty || mine.locked)}
						aria-describedby={
							described.length === 0 ? undefined : described.join(" ")
						}
					>
						{RUN_AGAIN}
					</Button>
					{linkable(card.web_url) ? (
						<a
							className={styles.open}
							href={card.web_url}
							target="_blank"
							rel="noreferrer"
						>
							Open on GitHub
						</a>
					) : null}
				</div>
			</form>
			{empty ? (
				<p id={waitsId} className={styles.why}>
					{HINT_NEEDED}
				</p>
			) : null}
			{line === null ? null : (
				<p id={linkId} className={styles.why}>
					{line}
				</p>
			)}
		</>
	);
}

export type StoppedFeatureProps = {
	feature: StoppedFeatureItem;
	run: (projectId: string, number: number) => Promise<void>;
	/** Reads the list again. */
	reload: () => Promise<unknown>;
	/** Whether a link is safe to make of the code host's address. */
	linkable: (address: string) => boolean;
};

/** What each state a feature is held in was doing when the owner stopped
 * it. */
const HELD_AT: Record<string, string> = {
	reviewing: "its review",
	fixing: "its fix",
	resolving: "its conflict",
};

/** A feature the owner stopped: that none of its jobs is handed out, Run
 * again, the view's primary, its page and its issue on GitHub. */
export function StoppedFeature({
	feature,
	run,
	reload,
	linkable,
}: StoppedFeatureProps) {
	return (
		<Detail
			where={[
				`${feature.owner}/${feature.project_name}`,
				`feature #${feature.number}`,
			]}
			status={<Status tone="needs-you">{STOPPED_BY_YOU}</Status>}
			needsYou
			lede={
				<>
					You stopped {HELD_AT[feature.state] ?? "it"}{" "}
					<time dateTime={feature.stopped_at}>
						{DATE_TIME.format(new Date(feature.stopped_at))}
					</time>
					. None of its jobs is handed out until you run it again.
				</>
			}
			actions={
				<RunFeatureAgain
					projectId={feature.project_id}
					number={feature.number}
					run={run}
					reload={reload}
					after={
						linkable(feature.web_url) ? (
							<a
								className={styles.open}
								href={feature.web_url}
								target="_blank"
								rel="noreferrer"
							>
								Open on GitHub
							</a>
						) : null
					}
				/>
			}
		>
			<ArrowLink href={featurePath(feature.project_id, feature.number)}>
				Open the feature
			</ArrowLink>
		</Detail>
	);
}

/** A project whose runs keep failing outside their cards: that Dev flow
 * cannot run its cards, the last reason, and when it tries again. */
export function FailingProject({ project }: { project: FailingProjectItem }) {
	return (
		<Detail
			where={[`${project.owner}/${project.project_name}`]}
			status={<Status tone="failed">Cannot run</Status>}
			needsYou={false}
			lede={
				<>
					{project.failures} runs in a row failed outside their cards, the first{" "}
					<time dateTime={project.since}>
						{DATE_TIME.format(new Date(project.since))}
					</time>
					. Nothing is counted against the cards: Dev flow tries again at{" "}
					<time dateTime={project.wait_until}>
						{DATE_TIME.format(new Date(project.wait_until))}
					</time>
					, and this goes once a run succeeds.
				</>
			}
		>
			<div className={styles.block}>
				<h3 className={styles.label}>The last reason</h3>
				<p className={styles.text}>
					<Inline text={project.reason} />
				</p>
			</div>
		</Detail>
	);
}
