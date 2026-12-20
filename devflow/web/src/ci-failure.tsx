// "Why CI failed", shared by a card's page, a feature's page and "Waiting for you": the GitHub
// Actions jobs that failed for good on a head, as Dev flow read them from their logs, each a row
// with its name, "Open on GitHub" and its lines in the mono font, the first open and the others
// folded, and under a job the developer's answer to it when failed CI sent the card back. Every
// line is the log's own, scrubbed of the project's values, and shown as text. See
// "Failed CI is run again once" and "A card's page" in devflow/README.md.
import { useId, useState } from "react";
import type { components } from "./api/schema";
import cardStyles from "./card.module.css";
import styles from "./ci-failure.module.css";

/** Why CI failed for good on a head, as a story or an item answers it. */
export type CiFailure = components["schemas"]["CardCiFailure"];

type Job = CiFailure["jobs"][number];

/** What a job whose log held nothing Dev flow knows as a failure says above
 * its lines. */
export const NOT_RECOGNISED =
	"Dev flow did not recognise what failed; these are the log's last lines.";

/** Where a job's link may point: GitHub alone, as the server answers it. */
const GITHUB = "https://github.com/";

/** The section: its heading, unless the panel holding it carries the name,
 * and a row per job. */
export function WhyCiFailed({
	failure,
	titled = true,
}: {
	failure: CiFailure;
	/** Whether it says its own heading; a panel titled "Why CI failed" does
	 * not need it twice. */
	titled?: boolean;
}) {
	return (
		<section className={styles.section} aria-label="Why CI failed">
			{titled ? <h3 className={styles.heading}>Why CI failed</h3> : null}
			<ul className={styles.jobs}>
				{failure.jobs.map((job, at) => (
					<JobRow
						// A head's jobs keep their order; two may share a name.
						// biome-ignore lint/suspicious/noArrayIndexKey: the order is the key.
						key={`${failure.commit}-${at}`}
						job={job}
						open={at === 0}
					/>
				))}
			</ul>
		</section>
	);
}

/** A job: its name, which opens and folds its lines, its link, when
 * open its lines, said to be the log's last when nothing was recognised,
 * and the developer's answer to it, open or folded. */
function JobRow({ job, open }: { job: Job; open: boolean }) {
	const [showing, setShowing] = useState(open);
	const id = useId();
	return (
		<li className={styles.job}>
			<div className={styles.row}>
				<button
					type="button"
					className={styles.toggle}
					aria-expanded={showing}
					aria-controls={id}
					onClick={() => setShowing((shown) => !shown)}
				>
					<span className={styles.chevron} aria-hidden="true">
						{showing ? "▾" : "▸"}
					</span>
					<span className={styles.name}>{job.name}</span>
				</button>
				{job.url?.startsWith(GITHUB) ? (
					<a
						className={styles.open}
						href={job.url}
						target="_blank"
						rel="noreferrer"
					>
						Open on GitHub
					</a>
				) : null}
			</div>
			{showing ? (
				<div id={id} className={styles.body}>
					{job.recognised ? null : (
						<p className={styles.note}>{NOT_RECOGNISED}</p>
					)}
					<pre className={styles.lines}>{job.lines}</pre>
				</div>
			) : null}
			{job.answer ? (
				<div className={styles.answer}>
					<p className={styles.said}>The developer said</p>
					<p className={styles.words}>{job.answer}</p>
				</div>
			) : null}
		</li>
	);
}

/** The line a page's history says a head's failure with when it was not run
 * again: which jobs failed at which commit, its first seven characters. */
export function CiFailureLine({ failure }: { failure: CiFailure }) {
	return (
		<>
			CI failed on {failure.jobs.map((job) => job.name).join(", ")} at{" "}
			<code className={cardStyles.code}>{failure.commit.slice(0, 7)}</code>.
		</>
	);
}

/** A history line's "Show why CI failed", which opens the head's section
 * under it. */
export function ShowWhyCiFailed({ failure }: { failure: CiFailure }) {
	const [showing, setShowing] = useState(false);
	const id = useId();
	return (
		<div className={styles.shown}>
			<button
				type="button"
				className={cardStyles.show}
				aria-expanded={showing}
				aria-controls={id}
				onClick={() => setShowing((shown) => !shown)}
			>
				{showing ? "Hide why CI failed" : "Show why CI failed"}
			</button>
			{showing ? (
				<div id={id} className={styles.under}>
					<WhyCiFailed failure={failure} />
				</div>
			) : null}
		</div>
	);
}

/** Why CI failed on the head merging names, while it is the one that failed:
 * the newest of a story's that is current. */
export function currentCiFailure(failures: CiFailure[]): CiFailure | undefined {
	return [...failures].reverse().find((failure) => failure.current);
}
