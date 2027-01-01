// A feature's page, /devflow/projects/{project}/features/{number}, under the Projects page, opened
// from the project's page and from each of its cards' pages: the feature's whole story so far, read
// from GET /devflow/api/projects/{id}/features/{number}, what Dev flow stored and never the code
// host. What the owner acts on comes first: its header, with its state, its caption, its reason
// and its links; the merge card, CI, the review of the whole feature and the decisions as tiles,
// "Merge into <default>" while it is offered, the page's one primary, and "Send the whole feature
// back" while it is ready or waits for him. Then the main column, the decisions its cards' latest
// reports marked for him, each a row that opens its page under Needs you, where it is answered,
// the one place it is; its cards in order as rows, "Send back" on each that
// has landed while the feature is open, and what he wrote under one he sent back; and every card's
// screenshots. Beside it the side column, stacking under it on phone: the branch with the command
// to check it out, the reviews and fix rounds of the whole feature, and its own runs. Every text
// came from the code host or an agent and is shown as text. See "A feature's page", "Sending a card
// back" and "Merging a feature" in devflow/README.md.
import { Badge, EmptyState, Card as Panel, Status } from "@platform/ui";
import { type ReactNode, useCallback, useEffect, useId, useState } from "react";
import {
	type Acting,
	pressed,
	SaidLine,
	SENDING_BACK,
	useActing,
} from "./acting";
import type { LinkState } from "./actions";
import { navigate, plainClick } from "./address";
import type { components } from "./api/schema";
import {
	KINDS,
	LAY,
	type LogSource,
	ReviewRow,
	RoundRow,
	RunLog,
	resultOf,
	tokensLine,
	took,
	verdictWord,
} from "./card";
import styles from "./card.module.css";
import { countsTowardItsFeature, StepsBar, stateWord } from "./cards";
import { type CiFailure, CiFailureLine, ShowWhyCiFailed } from "./ci-failure";
import { type CiRerun, CiRerunLine } from "./ci-rerun";
import { CommentBox } from "./comment-box";
import { headingOf } from "./decision";
import { decisionKey } from "./decision-page";
import { short } from "./detail";
import own from "./feature.module.css";
import { type FeatureMergeApi, MergeFeature } from "./feature-merge";
import { headline, WayToDone, wayOf } from "./feature-way";
import { Inline } from "./format";
import {
	linkHeld,
	SEND_BACK_PROMPT,
	SENT_BACK,
	SendBackButton,
	sentBack,
} from "./owner-actions";
import { DevflowHeader, nameOf, projectSteps, ToProject } from "./page-header";
import { Command } from "./project";
import { type RunAgainApi, RunFeatureAgain, STOPPED_BY_YOU } from "./run-again";
import type { LoadRunLog } from "./run-log";
import { RunNowAnyway, type RunNowApi } from "./run-now";
import { cardScreenshot, Screenshots } from "./screenshots";
import { cardPath } from "./sections";
import {
	canSendBackFeature,
	SendBack,
	type SendBackFeature,
} from "./send-back-feature";
import { TechnicalFold } from "./technical-fold";
import {
	TRY_READ_UP_EVERY_MS,
	type TryApi,
	TryIt,
	tryState,
	underWay,
	useReadWhile,
} from "./try-it";
import { itemPath, linkable } from "./waiting";

export type FeatureStory = components["schemas"]["FeatureStoryView"];
type FeatureCard = FeatureStory["cards"][number];
type Decision = FeatureCard["decisions"][number];
export type DecisionAnswer = components["schemas"]["DecisionAnswer"];

export const NOT_READ = "The feature could not be read. Try again.";

/** How the page reads a feature, answers a decision and merges the feature,
 * Dev flow's API in the page and a test's own in a test. */
export type FeatureApi = FeatureMergeApi &
	Pick<RunAgainApi, "runFeatureAgain"> &
	RunNowApi &
	TryApi & {
		/** The feature, or null when the caller has no such feature. */
		loadFeature: (
			project: string,
			number: number,
		) => Promise<FeatureStory | null>;
		/** Sends the whole feature back with the owner's comment, posted as him
		 * on its pull request. */
		sendBack: SendBackFeature;
		/** Sends a card that landed back with the owner's comment, posted as
		 * him on its issue. */
		sendBackCard: (
			project: string,
			card: number,
			comment: string,
		) => Promise<void>;
		/** Copies text to the clipboard, the browser's by default. */
		copy?: (text: string) => Promise<void>;
		/** Reads a page of a finished run's log. */
		loadRunLog: LoadRunLog;
	};

export type FeaturePageProps = FeatureApi & {
	project: string;
	number: number;
	/** The caller's GitHub link, which merging and commenting as him need;
	 * undefined until read. */
	link?: LinkState;
};

const DATE_TIME = new Intl.DateTimeFormat("en-GB", {
	dateStyle: "medium",
	timeStyle: "short",
});

const SHORT = new Intl.DateTimeFormat("en-GB", {
	day: "numeric",
	month: "short",
	hour: "2-digit",
	minute: "2-digit",
});

const clipboard = (text: string) => navigator.clipboard.writeText(text);

/** The command that checks the feature's branch out. */
export function checkout(branch: string): string {
	return `git fetch origin ${branch} && git switch ${branch}`;
}

/** The page: the way back, the feature's header and its panels, or a not
 * found state; nothing before the feature is read. */
export function FeaturePage({
	project,
	number,
	loadFeature,
	loadFeatureMerge,
	mergeFeature,
	runFeatureAgain,
	runNow,
	backToSchedule,
	sendBack,
	sendBackCard,
	link,
	copy = clipboard,
	loadRunLog,
	askForCopy,
	closeCopy,
	giveMoreTime,
}: FeaturePageProps) {
	const [story, setStory] = useState<FeatureStory | null>();
	const [failed, setFailed] = useState(false);
	// Merging and sending back share the line saying why neither can be pressed.
	const linkLineId = useId();

	const load = useCallback(
		() =>
			loadFeature(project, number).then(
				(answer) => {
					setStory(answer);
					setFailed(false);
				},
				() => setFailed(true),
			),
		[project, number, loadFeature],
	);
	// Every merge and send back on the page, followed until a read of the
	// feature shows its result; see src/acting.tsx.
	const acting = useActing(story, load);
	// A copy on its way up is read every two seconds, until it is up or
	// failed, and one up every half minute, so the page sees its time run out
	// and its branch move on; see src/try-it.tsx.
	useReadWhile(underWay(tryState(story?.try?.copy)), load);
	useReadWhile(tryState(story?.try?.copy) === "up", load, TRY_READ_UP_EVERY_MS);

	useEffect(() => {
		let current = true;
		loadFeature(project, number).then(
			(answer) => {
				if (current) setStory(answer);
			},
			() => {
				if (current) setFailed(true);
			},
		);
		return () => {
			current = false;
		};
	}, [project, number, loadFeature]);

	const state = story ? stateWord(story.state) : undefined;
	// The header comes first in every state, so its title, where the focus
	// goes when the page opens, stays the same element as the feature loads.
	const header = (
		<DevflowHeader
			kind="item"
			path={projectSteps(project, story ? nameOf(story.repository) : undefined)}
			title={story?.title ?? `Feature #${number}`}
			status={
				state ? <Status tone={state.tone}>{state.word}</Status> : undefined
			}
			lede={story ? headline(story, wayOf(project, story)) : undefined}
		/>
	);

	if (failed && !story) {
		return (
			<>
				{header}
				<p className={styles.error} role="alert">
					{NOT_READ}
				</p>
			</>
		);
	}
	if (story === undefined) return header;
	if (story === null) {
		return (
			<>
				{header}
				<EmptyState
					title="There is no such feature"
					detail="Its label may have been taken off, or the project was disconnected."
					action={<ToProject project={project} className={styles.link} />}
				/>
			</>
		);
	}

	const decisions = story.cards.flatMap((card) =>
		card.decisions.map((decision) => ({ card, decision })),
	);
	const pictured = story.cards.filter(
		(card) =>
			card.screenshots !== null &&
			(card.screenshots.groups.length > 0 || card.screenshots.note !== null),
	);
	const unanswered = decisions.filter(
		({ decision }) => decision.answer === null,
	).length;
	const way = wayOf(project, story);
	const offer = story.merge;
	// The merge, with today's dialog and all its rules, where the way to done
	// offers it: primary on its own step, secondary beside open decisions.
	const merge = (primary: boolean, after?: ReactNode) =>
		offer === null ? null : (
			<MergeFeature
				project={project}
				number={number}
				offer={offer}
				link={link}
				api={{ loadFeatureMerge, mergeFeature }}
				reload={load}
				acting={acting}
				on={FEATURE}
				merged={(read: FeatureStory) => read.state === "merged"}
				primary={primary}
				lineId={linkLineId}
				after={after}
			/>
		);
	return (
		<>
			{header}
			<div className={styles.afterHeader}>
				{story.stopped_by_owner ? (
					// Held by the owner's stop: his line and his button, whatever the
					// reason says, since a read may have moved it while it was held.
					<div className={own.stopped}>
						<p className={own.lede}>
							{STOPPED_BY_YOU}. None of its jobs is handed out until you run it
							again.
						</p>
						<RunFeatureAgain
							projectId={project}
							number={number}
							run={runFeatureAgain}
							reload={load}
						/>
					</div>
				) : story.reason === null ? null : (
					<p className={own.lede}>{story.reason}</p>
				)}
				<RunNowAnyway
					projectId={project}
					kind="features"
					number={number}
					state={story.run_now}
					api={{ runNow, backToSchedule }}
					reload={load}
				/>
			</div>
			{/* The way to done, then beside it what it is made of, which stacks
			    under it on phone. */}
			<div className={styles.columns}>
				<div className={styles.main}>
					<WayToDone way={way} merge={merge} unanswered={unanswered} />
				</div>
				<div className={styles.side}>
					{tryable(story) && story.try ? (
						<TryIt
							of={{
								project,
								number,
								title: story.title,
								name: nameOf(story.repository),
							}}
							tried={story.try}
							api={{ askForCopy, closeCopy, giveMoreTime }}
							acting={acting}
							copy={copy}
							log={{ project, load: loadRunLog }}
						/>
					) : null}
					<CardsPanel
						project={project}
						cards={story.cards}
						link={link}
						sendBack={(card, comment) => sendBackCard(project, card, comment)}
						acting={acting}
					/>
					{decisions.length === 0 ? null : (
						<Panel
							title="What the agents want you to know"
							aside={
								<span className={styles.aside}>
									{unanswered} open · {decisions.length - unanswered} answered
								</span>
							}
							attention={unanswered > 0}
						>
							<ul className={own.decisions} aria-label="Decisions for you">
								{decisions.map(({ card, decision }) => (
									<DecisionRow
										key={`${decision.run_id}/${decision.position}`}
										project={project}
										card={card}
										decision={decision}
									/>
								))}
							</ul>
						</Panel>
					)}
					{pictured.length === 0 ? null : (
						<Panel
							title="Screenshots"
							aside={
								<span className={styles.aside}>
									{count(pictured.length, "card")} with pictures
								</span>
							}
						>
							<div className={own.shots}>
								{pictured.map((card) => (
									<section
										key={card.number}
										className={styles.section}
										aria-label={`Screenshots of #${card.number}`}
									>
										<h3 className={styles.label}>
											#{card.number} {card.title}
										</h3>
										<Screenshots
											titled={false}
											address={(name) =>
												cardScreenshot(project, card.number, name)
											}
											groups={card.screenshots?.groups ?? []}
											note={card.screenshots?.note ?? null}
										/>
									</section>
								))}
							</div>
						</Panel>
					)}
					{canSendBackFeature(
						story.state,
						story.pull_request?.number ?? null,
					) ? (
						<SendBack
							projectId={project}
							number={number}
							link={link}
							send={sendBack}
							acting={acting}
							on={FEATURE}
							kind="ghost"
							sentBack={(read: FeatureStory) =>
								!canSendBackFeature(
									read.state,
									read.pull_request?.number ?? null,
								)
							}
						/>
					) : null}
				</div>
			</div>
			<TechnicalDetails
				story={story}
				copy={copy}
				log={{ project, load: loadRunLog }}
			/>
		</>
	);
}

/** "Technical details", folded and closed as the page opens: the issue and
 * the pull request, the head and the feature's own tokens, then the branch
 * with its command, the reviews and rounds, and its own runs with their logs
 * and why CI failed on older heads. Nothing in it is taken away from the page;
 * it is only out of the way. */
function TechnicalDetails({
	story,
	copy,
	log,
}: {
	story: FeatureStory;
	copy: (text: string) => Promise<void>;
	log: LogSource;
}) {
	const head = headOf(story);
	return (
		<TechnicalFold className={own.technical}>
			<Panel title="Issue, pull request and head">
				<dl className={styles.facts}>
					<div className={styles.fact}>
						<dt>Issue</dt>
						<dd>
							<Link url={story.web_url} label={`Issue #${story.number}`} />
						</dd>
					</div>
					{story.pull_request === null ? null : (
						<div className={styles.fact}>
							<dt>Pull request</dt>
							<dd>
								<Link
									url={story.pull_request.url}
									label={`Pull request #${story.pull_request.number}`}
								/>
							</dd>
						</div>
					)}
					{head === null ? null : (
						<div className={styles.fact}>
							<dt>Head</dt>
							<dd>
								<code className={styles.code}>{short(head)}</code>
							</dd>
						</div>
					)}
					<div className={styles.fact}>
						<dt>Tokens of its own runs</dt>
						<dd>
							{tokensLine({
								tokens: story.tokens,
								cache_reads: story.cache_reads,
							}) ?? "None yet"}
						</dd>
					</div>
				</dl>
			</Panel>
			<div className={styles.columns}>
				<div className={styles.main}>
					<ReviewsAndRounds story={story} />
					{story.runs.length === 0 &&
					story.ci_reruns.length === 0 &&
					story.ci_failures.length === 0 ? null : (
						<OwnRuns
							runs={story.runs}
							reruns={story.ci_reruns}
							failures={story.ci_failures}
							log={log}
						/>
					)}
				</div>
				<div className={styles.side}>
					<TheBranch story={story} copy={copy} />
				</div>
			</div>
		</TechnicalFold>
	);
}

/** The feature's own key among what is under way on its page; each card's
 * is cardUnderWay's. */
const FEATURE = "feature";

/** A card's key among what is under way on the feature's page, which its
 * decisions' send backs share. */
const cardUnderWay = (number: number) => `card/${number}`;

/** "n things", or "1 thing". */
function count(n: number, one: string, many = `${one}s`): string {
	return `${n} ${n === 1 ? one : many}`;
}

/** The head the merge card names: the one the merge would name while it is
 * offered, otherwise the commit its branch is at; null without either. */
function headOf(story: FeatureStory): string | null {
	return story.merge?.head_commit ?? story.branch?.commit ?? null;
}

/** The branch: its name in mono, when it is watched and the command that
 * checks it out with "Copy the command"; before it is made, or once the
 * feature is merged, a line saying so. */
function TheBranch({
	story,
	copy,
}: {
	story: FeatureStory;
	copy: (text: string) => Promise<void>;
}) {
	const into = story.default_branch ?? "the default branch";
	return (
		<Panel title="The branch">
			<div className={styles.body}>
				{story.branch === null ? (
					<p className={styles.muted}>
						Its branch is made when its first card starts.
					</p>
				) : story.state === "merged" ? (
					<p className={styles.text}>
						The feature is merged, and its branch is no longer watched.
					</p>
				) : (
					<>
						<p className={own.branchName}>{story.branch.name}</p>
						<p className={styles.muted}>
							{story.state === "closed"
								? `Its pull request was closed without merging, so the feature is not in ${into}. Check it out to try it yourself:`
								: "Watched while the feature is open. Check it out to try it yourself:"}
						</p>
						<Command
							label="Check out the branch"
							copyLabel="Copy the command"
							text={checkout(story.branch.name)}
							copy={copy}
						/>
					</>
				)}
			</div>
		</Panel>
	);
}

/** A review or a fix round of the whole feature, with when it happened, so
 * the two are told newest first together. */
type Moment =
	| { kind: "review"; at: string; review: FeatureStory["reviews"][number] }
	| { kind: "round"; at: string; round: FeatureStory["rounds"][number] };

/** How many of the newest reviews and rounds the panel shows before "Read
 * every review and round". */
const LATEST = 3;

/** Reviews and rounds: the fix rounds used of the project's as a steps bar,
 * then the newest three reviews and rounds as insets, newest first, and
 * "Read every review and round", which opens them all in place, each in
 * full as a card's page shows it. */
function ReviewsAndRounds({ story }: { story: FeatureStory }) {
	const [every, setEvery] = useState(false);
	const listId = useId();
	const used = story.fix_rounds;
	const most = story.most_rounds;
	const running = story.rounds.some(
		(round) => round.round === used && round.result === null,
	);
	const started = new Map(story.runs.map((run) => [run.id, run.started_at]));
	// A round is when its run started; one whose run is not among the
	// feature's own is told after every review.
	const moments: Moment[] = [
		...story.reviews.map(
			(review): Moment => ({ kind: "review", at: review.reviewed_at, review }),
		),
		...story.rounds.map(
			(round): Moment => ({
				kind: "round",
				at: started.get(round.run_id) ?? "",
				round,
			}),
		),
	].sort((one, other) => other.at.localeCompare(one.at));
	return (
		<Panel title="Reviews and rounds">
			<div className={styles.body}>
				<div className={own.roundsLine}>
					<span className={styles.muted}>Fix rounds</span>
					<span className={own.mono}>
						{used} of {most} used
					</span>
				</div>
				<StepsBar
					label={`Fix rounds: ${used} of ${most} used`}
					className={styles.steps}
					steps={Array.from({ length: most }, (_, index) => {
						const step = index + 1;
						return step < used || (step === used && !running)
							? "done"
							: step === used
								? "current"
								: "to-do";
					})}
				/>
				{moments.length === 0 ? (
					<p className={styles.muted}>
						The whole feature has not been reviewed yet.
					</p>
				) : every ? (
					<ul
						id={listId}
						className={styles.runs}
						aria-label="Every review and round"
					>
						{moments.map((moment) =>
							moment.kind === "review" ? (
								<ReviewRow key={moment.review.run_id} review={moment.review} />
							) : (
								<RoundRow
									key={moment.round.run_id}
									round={moment.round}
									reviews={story.reviews}
									most={most}
								/>
							),
						)}
					</ul>
				) : (
					<ul
						id={listId}
						className={styles.runs}
						aria-label="The latest reviews and rounds"
					>
						{moments.slice(0, LATEST).map((moment) => (
							<MomentRow
								key={
									moment.kind === "review"
										? moment.review.run_id
										: moment.round.run_id
								}
								moment={moment}
								most={most}
							/>
						))}
					</ul>
				)}
				{moments.length === 0 ? null : (
					<button
						type="button"
						className={styles.show}
						aria-expanded={every}
						aria-controls={listId}
						onClick={() => setEvery((shown) => !shown)}
					>
						{every ? "Show the latest only" : "Read every review and round"}
					</button>
				)}
			</div>
		</Panel>
	);
}

/** A review or a round in short, on an inset: what it is with its status
 * label, then when and what it found or left, in mono. */
function MomentRow({ moment, most }: { moment: Moment; most: number }) {
	if (moment.kind === "review") {
		const { review } = moment;
		const verdict = verdictWord(review.verdict);
		return (
			<li className={styles.run}>
				<span className={own.momentHead}>
					<span className={styles.kind}>
						Review of{" "}
						<code className={styles.code}>{short(review.commit)}</code>
					</span>
					<Status tone={verdict.tone}>{verdict.word}</Status>
				</span>
				<span className={styles.meta}>
					<span>
						<time dateTime={review.reviewed_at}>
							{SHORT.format(new Date(review.reviewed_at))}
						</time>{" "}
						·{" "}
						{review.current
							? "covers the head"
							: `${count(review.findings.length, "finding")}, older commit`}
					</span>
				</span>
			</li>
		);
	}
	const { round } = moment;
	const result = resultOf(round.result);
	return (
		<li className={styles.run}>
			<span className={own.momentHead}>
				<span className={styles.kind}>
					{round.round === null
						? "Your comment"
						: `Round ${round.round} of ${most}`}
				</span>
				<Status tone={result.tone}>{result.word}</Status>
			</span>
			<span className={styles.meta}>
				<span>
					{moment.at === "" ? null : (
						<>
							<time dateTime={moment.at}>
								{SHORT.format(new Date(moment.at))}
							</time>
							{round.fixed_commit === null ? null : " · "}
						</>
					)}
					{round.fixed_commit === null
						? null
						: `left ${short(round.fixed_commit)}`}
				</span>
			</span>
		</li>
	);
}

/** Its own runs, a label and a value each: its kind, then its result and how
 * long it took, for a failure why and where it lay, and its log; and among
 * them, by when it was asked for, each re-run of failed CI on its head as a
 * line, newest first as the runs are. */
function OwnRuns({
	runs,
	reruns,
	failures,
	log,
}: {
	runs: FeatureStory["runs"];
	reruns: CiRerun[];
	failures: CiFailure[];
	log: LogSource;
}) {
	type Row =
		| { at: string; run: FeatureStory["runs"][number] }
		| { at: string; rerun: CiRerun }
		| { at: string; failure: CiFailure };
	const failed = new Map(failures.map((each) => [each.commit, each]));
	const rerunHeads = new Set(reruns.map((each) => each.commit));
	// Newest first; the sort is stable, so equal times keep the story's order.
	const rows: Row[] = [
		...runs.map((run): Row => ({ at: run.started_at, run })),
		...reruns.map((rerun): Row => ({ at: rerun.requested_at, rerun })),
		...failures
			.filter((failure) => !rerunHeads.has(failure.commit))
			.map((failure): Row => ({ at: failure.read_at, failure })),
	].sort((one, other) => Date.parse(other.at) - Date.parse(one.at));
	return (
		<Panel title="Its own runs">
			<dl className={styles.facts}>
				{rows.map((row) => {
					if ("failure" in row) {
						return (
							<div
								key={`ci-failure-${row.failure.commit}`}
								className={styles.fact}
							>
								<dt>CI failed</dt>
								<dd className={own.rerunLine}>
									<CiFailureLine failure={row.failure} />
									{row.failure.current ? null : (
										<ShowWhyCiFailed failure={row.failure} />
									)}
								</dd>
							</div>
						);
					}
					if ("rerun" in row) {
						const failure = failed.get(row.rerun.commit);
						return (
							<div key={`ci-rerun-${row.rerun.commit}`} className={styles.fact}>
								<dt>CI run again</dt>
								<dd className={own.rerunLine}>
									<CiRerunLine rerun={row.rerun} />
									{failure === undefined || failure.current ? null : (
										<ShowWhyCiFailed failure={failure} />
									)}
								</dd>
							</div>
						);
					}
					const { run } = row;
					const { word } = resultOf(run.result);
					return (
						<div key={run.id} className={styles.fact}>
							<dt>{KINDS[run.kind] ?? run.kind}</dt>
							<dd>
								{[
									word,
									run.duration_ms === null ? null : took(run.duration_ms),
									tokensLine(run),
								]
									.filter((part) => part !== null)
									.join(" · ")}
							</dd>
							{run.reason === null ? null : (
								<dd className={own.runReason}>
									{run.reason}
									{run.in_card === null
										? null
										: run.in_card
											? LAY.feature.in
											: LAY.feature.outside}
								</dd>
							)}
							{!run.has_log && !run.log_pruned ? null : (
								<dd className={own.runLog}>
									<RunLog
										run={run}
										title={KINDS[run.kind] ?? run.kind}
										source={log}
									/>
								</dd>
							)}
						</div>
					);
				})}
			</dl>
		</Panel>
	);
}

/** A card's title, linking to its page. */
function CardLink({ project, card }: { project: string; card: FeatureCard }) {
	const page = cardPath(project, card.number);
	return (
		<a
			className={own.card}
			href={page}
			onClick={(event) => {
				if (plainClick(event)) {
					event.preventDefault();
					navigate(page);
				}
			}}
		>
			{card.title}
		</a>
	);
}

/** One decision, a row that opens its page under Needs you, the one place
 * it is answered: its card's number and title in mono, its question, or what
 * was chosen for one stored without, and on the right Decide while it is
 * open, or its answer and when. Open, an inset; answered, a plain row. */
function DecisionRow({
	project,
	card,
	decision,
}: {
	project: string;
	card: FeatureCard;
	decision: Decision;
}) {
	const page = itemPath(
		decisionKey(project, card.number, decision.run_id, decision.position),
	);
	const answer = decision.answer;
	return (
		<li>
			<a
				className={answer === null ? own.decision : own.answered}
				href={page}
				onClick={(event) => {
					if (plainClick(event)) {
						event.preventDefault();
						navigate(page);
					}
				}}
			>
				<span className={own.cardLine}>
					#{card.number} · {card.title}
				</span>
				<span className={own.answeredLine}>
					<span className={answer === null ? own.chosen : own.answeredChosen}>
						<Inline text={headingOf(decision)} />
					</span>
					{answer === null ? (
						<Status tone="needs-you">Decide</Status>
					) : (
						<>
							<Status tone="done">
								{ANSWER_WORDS[answer.answer] ?? "Kept"}
							</Status>
							<span className={own.when}>
								answered{" "}
								<time dateTime={answer.answered_at}>
									{DATE_TIME.format(new Date(answer.answered_at))}
								</time>
							</span>
						</>
					)}
				</span>
			</a>
		</li>
	);
}

/** An answer's word on its row. */
const ANSWER_WORDS: Record<string, string> = {
	fine: "Kept",
	sent_back: "Sent back",
	merged: "Confirmed by merging",
};

/**
 * The Cards panel: how many landed of those counted, an ignored card and the
 * owner's step in neither, in mono and as a steps bar, one step per card; then each card in
 * its order as a row, "Send back" as a ghost on each that can be sent back,
 * which opens the comment box under its row, and under a card sent back what
 * you wrote.
 */
function CardsPanel({
	project,
	cards,
	link,
	sendBack,
	acting,
}: {
	project: string;
	cards: FeatureCard[];
	link: LinkState;
	sendBack: (card: number, comment: string) => Promise<void>;
	/** How the page acts, which follows a send back until the card can no
	 * longer be sent back. */
	acting: Acting<FeatureStory>;
}) {
	const lineId = useId();
	const [writing, setWriting] = useState<number | null>(null);
	const line = linkHeld(link);
	const counted = cards.filter(countsTowardItsFeature);
	const landed = counted.filter((card) => card.state === "done").length;
	const progress = `${landed} of ${counted.length} landed`;
	// A feature's cards are built one at a time, in order: the first not
	// landed is the current one.
	const current = counted.findIndex((card) => card.state !== "done");
	return (
		<Panel
			title="Cards"
			aside={<span className={styles.aside}>{progress}</span>}
		>
			<div className={styles.body}>
				{counted.length === 0 ? null : (
					<StepsBar
						label={`Cards: ${progress}`}
						steps={counted.map((card, at) =>
							card.state === "done"
								? "done"
								: at === current
									? "current"
									: "to-do",
						)}
					/>
				)}
				{cards.some((card) => card.can_send_back) && line !== null ? (
					<p id={lineId} className={styles.muted}>
						{line}
					</p>
				) : null}
				<ol className={own.rows} aria-label="Cards of the feature">
					{cards.map((card) => {
						const on = cardUnderWay(card.number);
						const mine = pressed(acting.doing(on), "send-back");
						return (
							<CardRow
								key={card.number}
								project={project}
								card={card}
								link={link}
								heldId={lineId}
								busy={mine.busy && writing !== card.number}
								busyLabel={mine.busyLabel}
								locked={writing === card.number || mine.locked}
								open={() => {
									acting.forget(on, "send-back");
									setWriting(card.number);
								}}
							>
								<SaidLine said={acting.said(on, "send-back")} />
								{writing !== card.number ? null : (
									<CommentBox
										label={SEND_BACK_PROMPT}
										busyLabel={SENDING_BACK}
										locked={mine.locked}
										cancel={() => setWriting(null)}
										send={async (comment) => {
											const sent = await acting.act(on, {
												what: "send-back",
												number: card.number,
												words: SENDING_BACK,
												request: () => sendBack(card.number, comment),
												shows: (read) =>
													!read.cards.some(
														(each) =>
															each.number === card.number && each.can_send_back,
													),
												// A card offered for send back has landed in a pull
												// request; should one ever lack it, the toast names
												// no number rather than the card's as if it were one.
												toast: card.pull_request
													? sentBack(card.pull_request.number)
													: SENT_BACK,
											});
											if (sent) setWriting(null);
											return sent;
										}}
									/>
								)}
							</CardRow>
						);
					})}
				</ol>
			</div>
		</Panel>
	);
}

/** A card as a row: its number in mono, its title linked to its page, a
 * badge with its open decisions, its state, "Landed" once done, and "Send
 * back" as a ghost while it can be sent back; on phone the state and Send
 * back drop under the title. Under the row, what it holds, the comment box
 * among them, and, for a card sent back, what you wrote, as you wrote it. */
function CardRow({
	project,
	card,
	link,
	heldId,
	busy,
	busyLabel,
	locked,
	open,
	children,
}: {
	project: string;
	card: FeatureCard;
	/** The owner's GitHub link, which Send back needs. */
	link: LinkState;
	/** The line saying why Send back cannot be pressed. */
	heldId: string;
	/** Whether its send back is under way, and what Send back says then,
	 * such as "Updating…". */
	busy: boolean;
	busyLabel?: string;
	/** Whether another action holds Send back, or its box is open. */
	locked: boolean;
	/** Opens the comment box under the row. */
	open: () => void;
	children?: ReactNode;
}) {
	const { word, tone } =
		card.state === "done"
			? { word: "Landed", tone: stateWord(card.state).tone }
			: stateWord(card.state);
	const waiting = card.decisions.filter(
		(decision) => decision.answer === null,
	).length;
	const sent = card.sent_back;
	return (
		<li className={own.row}>
			<div className={own.rowHead}>
				<span className={own.number}>#{card.number}</span>
				<span className={own.rowTitle}>
					<CardLink project={project} card={card} />
					{waiting === 0 ? null : <Badge>{count(waiting, "decision")}</Badge>}
				</span>
				<span className={own.rowEnd}>
					<Status tone={tone}>{word}</Status>
					{card.can_send_back ? (
						<SendBackButton
							kind="ghost"
							link={link}
							heldId={heldId}
							label={`Send back #${card.number}`}
							busy={busy}
							busyLabel={busyLabel}
							locked={locked}
							onPress={open}
						/>
					) : null}
				</span>
			</div>
			{children}
			{sent === null ? null : (
				<div className={own.sentBack}>
					<p className={styles.muted}>
						You sent it back {sent.times === 1 ? "once" : `${sent.times} times`}
						, from pull request #{sent.pull_request.number}:
					</p>
					{sent.comments.map((comment, at) => (
						// The same words may be written twice, so their place keys them.
						// biome-ignore lint/suspicious/noArrayIndexKey: comments have no id
						<p key={at} className={own.said}>
							{comment}
						</p>
					))}
				</div>
			)}
		</li>
	);
}

/** A link to the code host, in a new tab, when its address is https; the
 * words alone otherwise, since the address is data. */
function Link({ url, label }: { url: string; label: string }) {
	return linkable(url) ? (
		<a className={styles.link} href={url} target="_blank" rel="noreferrer">
			{label}
		</a>
	) : (
		<span>{label}</span>
	);
}

/** Whether the feature's page shows "Try it": a feature that can be tried,
 * one with a branch with something on it that is neither merged nor closed,
 * or one whose copy has not ended. */
function tryable(story: FeatureStory): boolean {
	const tried = story.try;
	if (!tried) return false;
	return tried.offered || (tried.copy ? tried.copy.ended_at === null : false);
}
