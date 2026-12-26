// A feature's decision on a page of its own under "Needs you", /devflow?item=decision/<project>/
// <card>/<run>/<position>: a main card with what the agent chose, why, the other option and the
// reviewer, a line to its card and its feature, and beside it "Your answer", in the needs you
// outline while it is open, with "Keep the agent's choice", which answers it fine, and "Send back"
// with what should change, which sends its card back. Answered, the answer says which it was and
// offers what comes next. It is the one place a feature's decision is answered; its feature's page
// links here. Every text is the agent's or the reviewer's, shown as text. See "Needs you" and "A
// decision's page" in devflow/README.md.
import { Button, Card as Panel, TextArea, useToast } from "@platform/ui";
import { type FormEvent, type ReactNode, useId, useState } from "react";
import { describe, EXPIRED, type LinkState, UNLINKED } from "./actions";
import styles from "./decision-page.module.css";
import { PageLink } from "./detail";
import { Inline } from "./format";
import { askNavAgain } from "./nav-attention";
import { TITLE_ID } from "./page-header";
import { cardPath, featurePath } from "./sections";

/** How a decision is answered, Dev flow's API in the page and a test's own
 * in a test. */
export type DecisionApi = {
	/** Answers it fine: the agent's choice is kept. */
	answerFine: (
		project: string,
		feature: number,
		run: string,
		position: number,
	) => Promise<unknown>;
	/** Sends its card back with the owner's words, the decision quoted above
	 * them, posted as him on the card's issue. */
	sendBackDecision: (
		project: string,
		feature: number,
		run: string,
		position: number,
		comment: string,
	) => Promise<void>;
};

/** A decision as its page shows it, from the list or from its feature. */
export type ShownDecision = {
	project_id: string;
	feature_number: number;
	feature_title: string;
	card_number: number;
	card_title: string;
	run_id: string;
	position: number;
	question: string | null;
	chosen: string;
	alternative: string | null;
	why: string | null;
	reviewer_view: string | null;
	/** Whether its card can be sent back now: it landed in the feature's
	 * branch. Before that it can only be kept, since the route would refuse. */
	can_send_back: boolean;
};

/** How it was answered: kept, sent back, or confirmed by merging its
 * feature. */
export type Answered = "fine" | "sent_back" | "merged";

/** What the answer card says once the decision is answered. */
export const ANSWERED: Record<Answered, string> = {
	fine: "You kept the agent's choice.",
	sent_back: "You sent it back. An agent fixes it.",
	merged: "It was kept when you merged the feature.",
};

/** The key that names a feature's decision in the address. */
export const decisionKey = (
	project: string,
	card: number,
	run: string,
	position: number,
) => `decision/${project}/${card}/${run}/${position}`;

/** A feature's decision's key read back, or null for any other key. A
 * `decision/` key with one part after it is a decision issue. */
export function decisionAt(
	key: string,
): { project: string; card: number; run: string; position: number } | null {
	const parts = key.split("/");
	if (parts.length !== 5 || parts[0] !== "decision") return null;
	const [, project, card, run, position] = parts as [
		string,
		string,
		string,
		string,
		string,
	];
	if (!/^\d+$/.test(card) || !/^\d+$/.test(position)) return null;
	return { project, card: Number(card), run, position: Number(position) };
}

/** The key the list used before, `decide/<project>/<run>/<position>`, read
 * back, so a link to it still opens its decision; null for any other key. */
export function oldDecisionAt(
	key: string,
): { project: string; run: string; position: number } | null {
	const parts = key.split("/");
	if (parts.length !== 4 || parts[0] !== "decide") return null;
	const [, project, run, position] = parts as [string, string, string, string];
	if (!/^\d+$/.test(position)) return null;
	return { project, run, position: Number(position) };
}

/** What the answer card says in place of "Send back" before the decision's
 * card has landed. */
export const NOT_LANDED =
	"It can be sent back once its card has landed in the feature's branch.";

const said = (text: string | null) =>
	text === null || text.trim() === "" ? null : text;

export type DecisionPageProps = {
	decision: ShownDecision;
	/** Its answer, null while it is open. */
	answered: Answered | null;
	/** Called once an answer was kept. */
	onAnswered: (answer: "fine" | "sent_back") => void;
	api: DecisionApi;
	/** The owner's GitHub link, which sending back as him needs; undefined
	 * until read. */
	link: LinkState;
	/** What comes after an answer: the button to the next item, or back to
	 * the list. */
	next: ReactNode;
};

/** The decision's page below its header. The page's title is its
 * question. */
export function DecisionPage({
	decision,
	answered,
	onAnswered,
	api,
	link,
	next,
}: DecisionPageProps) {
	const alternative = said(decision.alternative);
	const why = said(decision.why);
	const reviewer = said(decision.reviewer_view);
	const card = cardPath(decision.project_id, decision.card_number);
	const feature = featurePath(decision.project_id, decision.feature_number);
	return (
		<article aria-labelledby={TITLE_ID} className={styles.page}>
			<Panel title="The decision" className={styles.main}>
				<div className={styles.body}>
					<Part label="What the agent chose">
						<Inline text={decision.chosen} />
					</Part>
					<Part label="Why">
						{why === null ? (
							<span className={styles.none}>The agent wrote no reason.</span>
						) : (
							<Inline text={why} />
						)}
					</Part>
					<Part label="The other option">
						{alternative === null ? (
							<span className={styles.none}>The agent wrote none.</span>
						) : (
							<Inline text={alternative} />
						)}
					</Part>
					<Part label="The reviewer">
						{reviewer === null ? (
							<span className={styles.none}>
								The reviewer gave no view on it.
							</span>
						) : (
							<Inline text={reviewer} />
						)}
					</Part>
					<p className={styles.from}>
						From card{" "}
						<PageLink href={card} className={styles.link}>
							#{decision.card_number} {decision.card_title}
						</PageLink>
						, in the feature{" "}
						<PageLink href={feature} className={styles.link}>
							{decision.feature_title}
						</PageLink>
					</p>
				</div>
			</Panel>
			{answered === null ? (
				<YourAnswer
					decision={decision}
					onAnswered={onAnswered}
					api={api}
					link={link}
				/>
			) : (
				<Panel title="Your answer" className={styles.answer}>
					<div className={styles.body}>
						<p className={styles.answered} role="status">
							{ANSWERED[answered]}
						</p>
						<div className={styles.next}>{next}</div>
					</div>
				</Panel>
			)}
		</article>
	);
}

/** One part of the main card: its label over what it says. */
function Part({ label, children }: { label: string; children: ReactNode }) {
	const id = useId();
	return (
		<section aria-labelledby={id} className={styles.part}>
			<h3 id={id} className={styles.label}>
				{label}
			</h3>
			<p className={styles.text}>{children}</p>
		</section>
	);
}

/** The answer card while the decision is open, in the needs you outline:
 * "Keep the agent's choice", the primary, then "Or say what should change",
 * and "Send back", which can be pressed once something is written. Before its
 * card has landed, a line says when it can be sent back in their place. */
function YourAnswer({
	decision,
	onAnswered,
	api,
	link,
}: {
	decision: ShownDecision;
	onAnswered: (answer: "fine" | "sent_back") => void;
	api: DecisionApi;
	link: LinkState;
}) {
	const toast = useToast();
	const lineId = useId();
	const [text, setText] = useState("");
	const [doing, setDoing] = useState<"fine" | "sent_back" | null>(null);
	const [refused, setRefused] = useState<string | null>(null);
	const line =
		link === "none" ? UNLINKED : link === "needs_relink" ? EXPIRED : null;
	const of = [
		decision.project_id,
		decision.feature_number,
		decision.run_id,
		decision.position,
	] as const;

	async function answer(
		kind: "fine" | "sent_back",
		request: () => Promise<unknown>,
	) {
		if (doing !== null) return;
		setDoing(kind);
		setRefused(null);
		try {
			await request();
		} catch (error) {
			setRefused(describe(error));
			setDoing(null);
			askNavAgain();
			return;
		}
		setDoing(null);
		toast.success(
			kind === "fine"
				? "Kept the agent's choice"
				: `Sent back #${decision.card_number}`,
		);
		askNavAgain();
		onAnswered(kind);
	}

	function sendBack(event: FormEvent) {
		event.preventDefault();
		if (text.trim() === "" || link !== "linked") return;
		void answer("sent_back", () => api.sendBackDecision(...of, text));
	}

	return (
		<Panel title="Your answer" attention className={styles.answer}>
			<div className={styles.body}>
				<Button
					kind="primary"
					busy={doing === "fine"}
					busyLabel="Keeping…"
					disabled={doing === "sent_back"}
					onClick={() => void answer("fine", () => api.answerFine(...of))}
				>
					Keep the agent's choice
				</Button>
				{decision.can_send_back ? null : (
					<p className={styles.none}>{NOT_LANDED}</p>
				)}
				{!decision.can_send_back ? null : (
					<form className={styles.change} onSubmit={sendBack}>
						<TextArea
							label="Or say what should change"
							value={text}
							rows={4}
							readOnly={doing === "sent_back"}
							onChange={(event) => setText(event.target.value)}
						/>
						<Button
							type="submit"
							kind="secondary"
							busy={doing === "sent_back"}
							busyLabel="Sending back…"
							disabled={
								doing === "fine" || text.trim() === "" || link !== "linked"
							}
							aria-describedby={line === null ? undefined : lineId}
						>
							Send back
						</Button>
						{line === null ? null : (
							<p id={lineId} className={styles.none}>
								{line}
							</p>
						)}
					</form>
				)}
				{refused === null ? null : (
					<p className={styles.refusal} role="alert">
						{refused}
					</p>
				)}
			</div>
		</Panel>
	);
}
