// The quiet mark on an entry that came through an agent key: the package's Badge with the word
// "Agent", saying in full on hover and to a screen reader what it means. The brain knows only the
// key's id, so the key's name is not shown. Nothing about it is amber: the owner approved the
// change in the chat it came from.
import { Badge } from "@platform/ui";
import styles from "./entries.module.css";

export const THROUGH_AN_AGENT = "Came through an agent key";

/** The badge, where the entry has an agent key's id, and nothing where it
 * was made in the app. */
export function AgentBadge({ agentKeyId }: { agentKeyId: string | null }) {
	if (agentKeyId === null) return null;
	return (
		<Badge className={styles.agent} title={THROUGH_AN_AGENT}>
			<span aria-hidden="true">Agent</span>
			<span className={styles.hidden}>{THROUGH_AN_AGENT}</span>
		</Badge>
	);
}
