// What heads a decision wherever one is shown: the question the agent wrote, which the owner can
// answer without having read the code, or, for a decision from a report stored before decisions
// had one, what was chosen. Where the question heads it, what was chosen follows as "Chosen". See
// "A decision is a question" in devflow/README.md.

/** A decision as every page has it: what was chosen and its question, null
 * on one stored before decisions had one. */
type Asked = { question: string | null; chosen: string };

/** Whether the decision is headed by a question of its own. */
export function asked(decision: Asked): boolean {
	return (decision.question ?? "").trim() !== "";
}

/** What heads the decision: its question, or what was chosen without one. */
export function headingOf(decision: Asked): string {
	return asked(decision) ? (decision.question as string) : decision.chosen;
}
