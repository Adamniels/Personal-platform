// "Try it", the card beside a feature's way to done, first in that column: a copy of the feature
// as it is now, with made up data, on one of the owner's machines, which he opens on his computer
// or his phone. Its states come with the feature's story, GET
// /devflow/api/projects/{id}/features/{number} as `try`, read every two seconds while a copy is
// under way; asking for one is POST .../copy and closing it DELETE /devflow/api/copy, each followed
// by src/acting.tsx until a read shows it. Not tried: what it is, and whether a worker of the
// project waits meanwhile, and "Try it", a secondary button, never the page's primary. Under way: a
// step list of three, what it waits for in words, how long it has taken and "Show the log". Up:
// "Open <feature>" in a new tab, its address, its login, which commit it is and when it closes,
// and "Close it". Failed: why, the last lines of its log, "Try again" and "Show the log". Every
// text came from the code host, the project or an agent and is shown as text. See "A feature's
// page" in devflow/README.md.
import {
	Button,
	Dialog,
	Card as Panel,
	Status,
	type StatusTone,
	StepList,
	StepListItem,
	type StepState,
} from "@platform/ui";
import { useEffect, useRef, useState } from "react";
import { type Acting, pressed, SaidLine } from "./acting";
import type { components } from "./api/schema";
import { type LogSource, RunLog, took } from "./card";
import styles from "./card.module.css";
import { short } from "./detail";
import own from "./try-it.module.css";

export type FeatureTry = components["schemas"]["FeatureTry"];
export type Copy = components["schemas"]["Copy"];

/** How the card asks for a copy and closes it, Dev flow's API in the page
 * and a test's own in a test. */
export type TryApi = {
	/** Asks for a copy of the feature, which closes any other the caller
	 * has. */
	askForCopy: (project: string, number: number) => Promise<void>;
	/** Closes the caller's copy. */
	closeCopy: () => Promise<void>;
	/** Keeps the caller's copy open two more hours, never past eight after
	 * it was up. */
	giveMoreTime: () => Promise<void>;
};

/** How often the page reads the feature again while a copy is under way. */
export const TRY_READ_EVERY_MS = 2_000;

/** How often it reads it while a copy is up: often enough to see within a
 * minute that it closed by itself, that its time runs out, or that its
 * branch has moved on. */
export const TRY_READ_UP_EVERY_MS = 30_000;

/** The card's own key among what is under way on the feature's page. */
export const TRYING = "try";

/** What the card says of the copy, by where it is. */
export type TryState =
	| "not_tried"
	| "waiting_for_worker"
	| "waiting_for_machine"
	| "building"
	| "starting"
	| "up"
	| "failed"
	| "closed";

/** Each state in words, the card's status label, and its tone. */
export const TRY_WORDS: Record<TryState, { word: string; tone: StatusTone }> = {
	not_tried: { word: "Not tried", tone: "idle" },
	waiting_for_worker: { word: "Waiting for a worker", tone: "running" },
	waiting_for_machine: { word: "Waiting for a machine", tone: "running" },
	building: { word: "Building", tone: "running" },
	starting: { word: "Starting", tone: "running" },
	up: { word: "Up", tone: "done" },
	failed: { word: "Failed", tone: "failed" },
	closed: { word: "Closed", tone: "idle" },
};

export const TRY_IT = "Try it";
export const WHAT_IT_IS = "Open this feature as it is now, with made up data.";
export const FIRST_START =
	"The first start takes a while; the next ones are faster.";
export const CLOSED = "Closed. Nothing in it was kept.";
export const MORE_TIME = "Keep it two more hours";
export const START_AGAIN = "Start again with it";

/** That the feature's branch has moved on from the copy, by `behind`
 * commits; the copy that is up stays as it is until he starts it again. */
export function newer(behind: number): string {
	return `There is a newer version, ${behind} ${behind === 1 ? "change" : "changes"} ahead.`;
}

/** How long before its end the card says the copy is closing. */
export const CLOSING_SOON_MS = 15 * 60_000;

/** Whether the copy that is up closes within CLOSING_SOON_MS of `at`. */
export function closingSoon(
	copy: Pick<Copy, "state" | "close_at"> | null | undefined,
	at: number,
): boolean {
	if (copy?.state !== "up" || !copy.close_at) return false;
	return Date.parse(copy.close_at) - at <= CLOSING_SOON_MS;
}

/** Whether its end can still be moved: it is up and closes before the latest
 * it may. */
export function moreTimeOffered(
	copy: Pick<Copy, "state" | "close_at" | "latest_close_at"> | null | undefined,
): boolean {
	if (copy?.state !== "up" || !copy.close_at || !copy.latest_close_at)
		return false;
	return Date.parse(copy.close_at) < Date.parse(copy.latest_close_at);
}

/** Where the copy is, in the card's words. */
export function tryState(
	copy: Pick<Copy, "state" | "waits_for_place"> | null | undefined,
): TryState {
	if (!copy) return "not_tried";
	switch (copy.state) {
		case "waiting":
			return copy.waits_for_place
				? "waiting_for_worker"
				: "waiting_for_machine";
		case "building":
		case "starting":
		case "up":
		case "failed":
			return copy.state;
		default:
			return "closed";
	}
}

/** Whether the copy is on its way up, so the page reads it again. */
export function underWay(state: TryState): boolean {
	return (
		state === "waiting_for_worker" ||
		state === "waiting_for_machine" ||
		state === "building" ||
		state === "starting"
	);
}

/** Whether an address is the copy's own on the owner's Tailscale network,
 * so the page links to it: https, a host of .ts.net and no port. Anything
 * else is shown as text, never opened, since it came from a machine. */
export function ours(address: string): boolean {
	try {
		const url = new URL(address);
		return (
			url.protocol === "https:" &&
			url.port === "" &&
			url.username === "" &&
			url.password === "" &&
			url.hostname.endsWith(".ts.net")
		);
	} catch {
		return false;
	}
}

/** Reads the page's data again every `every` milliseconds, TRY_READ_EVERY_MS
 * unless given, while `on`, one read at a time and only while the page is
 * visible, as other actions are followed. */
export function useReadWhile(
	on: boolean,
	read: () => Promise<unknown>,
	every: number = TRY_READ_EVERY_MS,
) {
	const reading = useRef(read);
	reading.current = read;
	useEffect(() => {
		if (!on) return;
		let alive = true;
		let timer: ReturnType<typeof setTimeout> | undefined;
		const next = () => {
			timer = setTimeout(async () => {
				if (!alive) return;
				if (!document.hidden) {
					try {
						await reading.current();
					} catch {
						// A read that fails is tried again at the next.
					}
				}
				if (alive) next();
			}, every);
		};
		next();
		return () => {
			alive = false;
			clearTimeout(timer);
		};
	}, [on, every]);
}

const CLOCK = new Intl.DateTimeFormat("en-GB", {
	hour: "2-digit",
	minute: "2-digit",
});

/** How long ago, in words, from `ms` milliseconds. */
export function ago(ms: number): string {
	const minutes = Math.floor(Math.max(ms, 0) / 60_000);
	if (minutes < 1) return "just now";
	if (minutes < 60) return `${minutes} min ago`;
	const hours = Math.floor(minutes / 60);
	if (hours < 48) return `${hours} h ago`;
	return `${Math.floor(hours / 24)} days ago`;
}

/** The feature whose card it is, as the card names it. */
type Of = { project: string; number: number; title: string; name: string };

/**
 * The card "Try it". `on` is the feature, `name` its project's repository's
 * name; `acting` follows asking and closing until a read of the feature shows
 * them; `log` reads the copy's run's log.
 */
export function TryIt({
	of,
	tried,
	api,
	acting,
	copy: clipboard,
	log,
	now = Date.now,
}: {
	of: Of;
	tried: FeatureTry;
	api: TryApi;
	acting: Acting<{ try?: FeatureTry | null }>;
	copy: (text: string) => Promise<void>;
	log: LogSource;
	now?: () => number;
}) {
	const [confirming, setConfirming] = useState(false);
	const copy = tried.copy ?? null;
	const state = tryState(copy);
	const soon = closingSoon(copy, now());
	// From fifteen minutes before its end it says so in the needs you colours,
	// on the card only: it is no item under Needs you and in no count.
	const { word, tone } = soon
		? { word: "Closing soon", tone: "needs-you" as const }
		: TRY_WORDS[state];
	const doing = acting.doing(TRYING);
	const asking = pressed(doing, "ask");
	const closing = pressed(doing, "close");
	const keeping = pressed(doing, "more");

	const ask = () =>
		acting.act(TRYING, {
			what: "ask",
			number: of.number,
			words: "Asking…",
			request: () => api.askForCopy(of.project, of.number),
			shows: (read) => {
				const next = read.try?.copy;
				return next !== null && next !== undefined && next.ended_at === null;
			},
			toast: `Trying ${of.title}`,
		});
	const close = () =>
		acting.act(TRYING, {
			what: "close",
			number: of.number,
			words: "Closing…",
			request: () => api.closeCopy(),
			shows: (read) => {
				const next = read.try?.copy;
				return !next || next.ended_at !== null;
			},
			toast: `Closed ${of.title}`,
		});
	// One copy at a time: with another, the dialog names it first.
	const tryIt = () => {
		if (tried.other) setConfirming(true);
		else void ask();
	};

	const tryButton = (label: string) => (
		<Button
			kind="secondary"
			busy={asking.busy}
			busyLabel={asking.busyLabel}
			disabled={asking.locked}
			onClick={tryIt}
		>
			{label}
		</Button>
	);
	const more = () =>
		acting.act(TRYING, {
			what: "more",
			number: of.number,
			words: "Keeping…",
			request: () => api.giveMoreTime(),
			shows: (read) => {
				const next = read.try?.copy;
				return !next || next.close_at !== copy?.close_at;
			},
			toast: `Two more hours for ${of.title}`,
		});
	const moreButton = moreTimeOffered(copy) ? (
		<Button
			kind="secondary"
			busy={keeping.busy}
			busyLabel={keeping.busyLabel}
			disabled={keeping.locked}
			onClick={() => void more()}
		>
			{MORE_TIME}
		</Button>
	) : null;
	const closeButton = (
		<Button
			kind="secondary"
			busy={closing.busy}
			busyLabel={closing.busyLabel}
			disabled={closing.locked}
			onClick={() => void close()}
		>
			Close it
		</Button>
	);

	return (
		<Panel
			title="Try it"
			aside={<Status tone={tone}>{word}</Status>}
			className={own.card}
		>
			<div className={styles.body}>
				{state === "not_tried" || state === "closed" ? (
					<>
						{state === "closed" ? (
							<>
								<p className={styles.text}>{CLOSED}</p>
								{copy?.problem ? (
									<p className={styles.muted}>{`${copy.problem}.`}</p>
								) : null}
							</>
						) : null}
						<NotTried of={of} tried={tried} />
						<div className={own.actions}>{tryButton(TRY_IT)}</div>
					</>
				) : underWay(state) && copy ? (
					<>
						<UnderWay
							of={of}
							tried={tried}
							copy={copy}
							state={state}
							now={now}
						/>
						<CopyLog tried={tried} copy={copy} log={log} />
						<div className={own.actions}>{closeButton}</div>
					</>
				) : state === "up" && copy ? (
					<>
						{soon && copy.close_at ? (
							<ClosingSoon closeAt={copy.close_at} now={now} />
						) : null}
						{tried.behind ? (
							<section className={own.newer} aria-label="A newer version">
								<p className={styles.text}>{newer(tried.behind)}</p>
								<div className={own.actions}>{tryButton(START_AGAIN)}</div>
							</section>
						) : null}
						<Up of={of} copy={copy} clipboard={clipboard} now={now} />
						<div className={own.actions}>
							{moreButton}
							{closeButton}
						</div>
					</>
				) : copy ? (
					<>
						<p className={own.problem}>{copy.problem ?? "It did not start."}</p>
						{tried.log_tail.length === 0 ? null : (
							<section aria-label="The last lines of its log">
								<pre className={own.tail}>{tried.log_tail.join("\n")}</pre>
							</section>
						)}
						<div className={own.actions}>{tryButton("Try again")}</div>
						<CopyLog tried={tried} copy={copy} log={log} />
					</>
				) : null}
				<SaidLine said={acting.said(TRYING, "ask")} />
				<SaidLine said={acting.said(TRYING, "close")} />
				<SaidLine said={acting.said(TRYING, "more")} />
			</div>
			<Dialog
				open={confirming}
				title={`Close ${tried.other?.feature_title ?? "the other feature"} and try this one?`}
				confirmLabel="Close and try"
				onCancel={() => setConfirming(false)}
				onConfirm={() => {
					setConfirming(false);
					void ask();
				}}
			>
				<p className={styles.text}>
					One copy runs at a time. Your copy of{" "}
					{tried.other?.feature_title ?? "the other feature"}, in{" "}
					{tried.other?.project ?? "its project"}, closes, and this one starts.
				</p>
			</Dialog>
		</Panel>
	);
}

/** What trying it is, and whether one of the project's workers waits. */
function NotTried({ of, tried }: { of: Of; tried: FeatureTry }) {
	return (
		<>
			<p className={styles.text}>{WHAT_IT_IS}</p>
			{tried.borrows ? (
				<p className={styles.muted}>
					Building in {of.name} waits while you try it.
				</p>
			) : null}
		</>
	);
}

/** The steps on the way up, with what the current one waits for, how long
 * it has taken, and the first start's line. */
function UnderWay({
	of,
	tried,
	copy,
	state,
	now,
}: {
	of: Of;
	tried: FeatureTry;
	copy: Copy;
	state: TryState;
	now: () => number;
}) {
	const at = state === "building" ? 1 : state === "starting" ? 2 : 0;
	const step = (index: number): StepState =>
		index < at ? "done" : index === at ? "current" : "to-come";
	const waits =
		state === "waiting_for_worker"
			? tried.waits_for
				? `Waits for ${tried.waits_for} to finish`
				: `Waits for a worker of ${of.name} to finish its card`
			: `Waits for ${copy.machine ?? "its machine"} to begin it`;
	return (
		<>
			<StepList aria-label="Starting the copy" className={own.steps}>
				<StepListItem state={step(0)} holder="agent" title="Finding a place">
					{at === 0 ? <p className={styles.text}>{waits}</p> : null}
				</StepListItem>
				<StepListItem state={step(1)} holder="agent" title="Building">
					{at === 1 ? (
						<p className={styles.text}>
							{copy.machine ?? "Its machine"} builds the feature's branch.
						</p>
					) : null}
				</StepListItem>
				<StepListItem state={step(2)} holder="agent" title="Starting">
					{at === 2 ? (
						<p className={styles.text}>The project starts with made up data.</p>
					) : null}
				</StepListItem>
			</StepList>
			<p className={own.mono}>
				{took(Math.max(now() - Date.parse(copy.asked_at), 0))} so far
			</p>
			{tried.first ? <p className={styles.muted}>{FIRST_START}</p> : null}
		</>
	);
}

/** "Show the log", once the copy's run has one. */
function CopyLog({
	tried,
	copy,
	log,
}: {
	tried: FeatureTry;
	copy: Copy;
	log: LogSource;
}) {
	if (!tried.run) return null;
	return (
		<RunLog
			run={tried.run}
			title={`the copy of ${copy.feature_title}`}
			source={log}
			show="Show the log"
			hide="Hide the log"
			always
		/>
	);
}

/** That it closes soon, and when, in the needs you colours. */
function ClosingSoon({ closeAt, now }: { closeAt: string; now: () => number }) {
	const left = Date.parse(closeAt) - now();
	const minutes = Math.ceil(left / 60_000);
	const when = minutes <= 1 ? "in less than a minute" : `in ${minutes} min`;
	return (
		<p className={own.soon}>
			It closes by itself {when}, at{" "}
			<time dateTime={closeAt}>{CLOCK.format(new Date(closeAt))}</time>.
		</p>
	);
}

/** The copy up: its link, its address, its login, its commit and when it
 * closes. */
function Up({
	of,
	copy,
	clipboard,
	now,
}: {
	of: Of;
	copy: Copy;
	clipboard: (text: string) => Promise<void>;
	now: () => number;
}) {
	const address = copy.address ?? "";
	const linked = ours(address);
	const login = copy.login ?? null;
	return (
		<>
			{linked ? (
				<a className={own.open} href={address} target="_blank" rel="noreferrer">
					Open {of.title}
				</a>
			) : (
				<p className={styles.error}>
					Its address is not one of your Tailscale network's, so it is not
					opened from here.
				</p>
			)}
			<dl className={own.facts}>
				<CopyLine
					label="Address"
					value={address}
					clipboard={clipboard}
					noun="the address"
				/>
				{login === null ? null : (
					<>
						<CopyLine
							label="User"
							value={login.user}
							clipboard={clipboard}
							noun="the user"
						/>
						<CopyLine
							label="Password"
							value={login.password}
							clipboard={clipboard}
							noun="the password"
						/>
					</>
				)}
				<div className={own.fact}>
					<dt>Commit</dt>
					<dd className={own.value}>
						<span className={own.commitTitle}>
							{copy.commit_title ?? short(copy.commit)}
						</span>
						{copy.commit_at ? (
							<span className={styles.muted}>
								{" "}
								· {ago(now() - Date.parse(copy.commit_at))}
							</span>
						) : null}
					</dd>
				</div>
				{copy.close_at ? (
					<div className={own.fact}>
						<dt>Closes</dt>
						<dd className={own.value}>
							by itself at{" "}
							<time dateTime={copy.close_at}>
								{CLOCK.format(new Date(copy.close_at))}
							</time>
						</dd>
					</div>
				) : null}
			</dl>
		</>
	);
}

/** A value in mono with "Copy" beside it, which says "Copied" once it
 * did. */
function CopyLine({
	label,
	value,
	clipboard,
	noun,
}: {
	label: string;
	value: string;
	clipboard: (text: string) => Promise<void>;
	/** What it is, in the button's name: "Copy the password". */
	noun: string;
}) {
	const [copied, setCopied] = useState(false);
	const [failed, setFailed] = useState(false);
	return (
		<div className={own.fact}>
			<dt>{label}</dt>
			<dd className={own.copyLine}>
				<code className={own.mono}>{value}</code>
				<Button
					kind="ghost"
					aria-label={`${copied ? "Copied" : "Copy"} ${noun}`}
					onClick={async () => {
						try {
							await clipboard(value);
							setCopied(true);
							setFailed(false);
						} catch {
							setFailed(true);
						}
					}}
				>
					{copied ? "Copied" : "Copy"}
				</Button>
				{failed ? (
					<span className={styles.error} role="alert">
						It could not be copied. Select it and copy it yourself.
					</span>
				) : null}
			</dd>
		</div>
	);
}
