// A card's and a feature's state in words, and the steps bar, shared by the board, the card's
// page, the feature's page and the setup steps. See "Cards" and "Features" in devflow/README.md.
import type { StatusTone } from "@platform/ui";
import styles from "./cards.module.css";

const STATES: Record<string, { word: string; tone: StatusTone }> = {
	queued: { word: "Queued", tone: "idle" },
	reading: { word: "Reading", tone: "running" },
	needs_answers: { word: "Needs your answers", tone: "needs-you" },
	held: { word: "Held", tone: "idle" },
	owner_step: { word: "Your step", tone: "idle" },
	ignored: { word: "Ignored", tone: "failed" },
	building: { word: "Building", tone: "running" },
	bringing_in: { word: "Bringing in the default branch", tone: "running" },
	resolving: { word: "Resolving a conflict", tone: "running" },
	checking: { word: "Checking", tone: "running" },
	reviewing: { word: "Reviewing", tone: "running" },
	fixing: { word: "Fixing", tone: "running" },
	waiting_for_owner: { word: "Waiting for you", tone: "needs-you" },
	ready: { word: "Ready for you", tone: "needs-you" },
	done: { word: "Done", tone: "done" },
	merged: { word: "Merged", tone: "done" },
	closed: { word: "Closed", tone: "idle" },
	stopped: { word: "Stopped", tone: "failed" },
	refused: { word: "Too thin to build", tone: "failed" },
};

/** Whether a card of a feature counts in its "landed" steps: neither an
 * ignored card nor the owner's step, which never holds its feature back. */
export const countsTowardItsFeature = (card: { state: string }): boolean =>
	card.state !== "ignored" && card.state !== "owner_step";

/** A card's or a feature's state as a word and a tone; one the page does not
 * know yet is shown as it is named. */
export function stateWord(state: string): { word: string; tone: StatusTone } {
	return STATES[state] ?? { word: state, tone: "idle" };
}

/** Where a step of a steps bar is. */
export type StepMark = "done" | "current" | "to-do";

/** "Steps" of "Progress bar and meter" in section 4 of design/DESIGN.md: one
 * pill per step, an image named by `label`, which says the number. A
 * feature's cards and a project's setup steps are drawn with it. */
export function StepsBar({
	label,
	steps,
	className,
}: {
	label: string;
	steps: StepMark[];
	className?: string;
}) {
	return (
		<div
			className={[styles.steps, className].filter(Boolean).join(" ")}
			role="img"
			aria-label={label}
		>
			{steps.map((step, at) => (
				// The steps are drawn in their order and never move, so the
				// place is the key.
				// biome-ignore lint/suspicious/noArrayIndexKey: see above.
				<span key={at} className={styles.step} data-step={step} />
			))}
		</div>
	);
}
