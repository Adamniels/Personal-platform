// The two kinds of item on "Needs you" that this list added, in the detail's frame beside the
// list: a feature's open decision, answered on its feature's page, and one of the owner's own
// steps that he can do now, done by closing its issue. Every text is the agent's, the reviewer's
// or the code host's, shown as text. See "What waits" in devflow/README.md.
import { Status } from "@platform/ui";
import { navigate, plainClick } from "./address";
import { headingOf } from "./decision";
import { Detail } from "./detail";
import { Inline } from "./format";
import { featurePath } from "./sections";
import {
	Decisions,
	type FeatureDecisionItem,
	linkable,
	type StepItem,
} from "./waiting";
import styles from "./waiting.module.css";

/** A feature's decision not answered yet: its question as its title, what
 * was chosen, what else was possible and why, the reviewer's view, and the
 * way to its feature's page, where it is answered. */
export function FeatureDecision({
	decision,
}: {
	decision: FeatureDecisionItem;
}) {
	const page = featurePath(decision.project_id, decision.feature_number);
	return (
		<Detail
			title={headingOf(decision)}
			where={[
				`${decision.owner}/${decision.project_name}`,
				`feature #${decision.feature_number}`,
				`card #${decision.card_number}`,
			]}
			status={<Status tone="needs-you">Decide</Status>}
			needsYou
			lede={
				<>
					A decision of <Inline text={decision.card_title} />, in{" "}
					<Inline text={decision.feature_title} />. It holds nothing up: answer
					it on the feature's page, where Fine as it is keeps it and Send back
					builds the card again.
				</>
			}
			actions={
				<a
					className={styles.open}
					href={page}
					onClick={(event) => {
						if (plainClick(event)) {
							event.preventDefault();
							navigate(page);
						}
					}}
				>
					Answer it on the feature's page
				</a>
			}
		>
			<Decisions
				decisions={[
					{
						question: decision.question,
						chosen: decision.chosen,
						alternative: decision.alternative,
						why: decision.why,
					},
				]}
				others={0}
			/>
			{decision.reviewer_view === null ? null : (
				<div className={styles.block}>
					<h3 className={styles.label}>The reviewer</h3>
					<p className={styles.text}>
						<Inline text={decision.reviewer_view} />
					</p>
				</div>
			)}
		</Detail>
	);
}

/** One of the owner's own steps that nothing holds back: where it is, and
 * its issue, which closing does it. */
export function Step({ step }: { step: StepItem }) {
	return (
		<Detail
			title={step.title}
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
