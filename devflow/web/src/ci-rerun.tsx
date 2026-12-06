import type { components } from "./api/schema";
import styles from "./card.module.css";

/** A re-run of failed CI on a head, as a card's or a feature's story answers
 * it. */
export type CiRerun = components["schemas"]["CardCiRerun"];

/** What follows the failed checks and the commit, by how the re-run came out.
 * See "Failed CI is run again once" in devflow/README.md. */
const ENDINGS: Record<string, string> = {
	passed:
		" and passed when Dev flow ran its failed jobs again: a check that fails only sometimes.",
	failed: ", and failed again when Dev flow ran its failed jobs again.",
	running: "; Dev flow is running its failed jobs again.",
	not_run: "; Dev flow could not run it again.",
};

/** The line a page says a re-run with: which checks failed at which commit,
 * its first seven characters, and how running them again came out. Plain,
 * whatever the outcome: what waits for the owner is the card's or the
 * feature's reason, not this history. */
export function CiRerunLine({ rerun }: { rerun: CiRerun }) {
	return (
		<>
			CI failed on {rerun.checks.join(", ")} at{" "}
			<code className={styles.code}>{rerun.commit.slice(0, 7)}</code>
			{ENDINGS[rerun.outcome] ?? "."}
		</>
	);
}
