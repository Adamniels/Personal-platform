// One of the owner's own steps that he can do now, on its page under "Needs you", done by closing
// its issue. Its title came from the code host and is shown as text. A feature's decision, the
// other kind the list added, has its own page in src/decision-page.tsx. See "Needs you" in
// devflow/README.md.
import { Status } from "@platform/ui";
import { Detail } from "./detail";
import { linkable, type StepItem } from "./waiting";
import styles from "./waiting.module.css";

/** One of the owner's own steps that nothing holds back: where it is, and
 * its issue, which closing does it. */
export function Step({ step }: { step: StepItem }) {
	return (
		<Detail
			where={[`${step.owner}/${step.project_name}`, `#${step.number}`]}
			status={<Status tone="needs-you">Do</Status>}
			needsYou
			lede="Your step, which only you can do. Nothing holds it back now; it is done when you close its issue."
			actions={
				linkable(step.web_url) ? (
					<a
						className={styles.open}
						href={step.web_url}
						target="_blank"
						rel="noreferrer"
					>
						Open the issue on GitHub
					</a>
				) : null
			}
		/>
	);
}
