// One of the owner's own steps on its page: what its issue says, with its numbered and task lists
// to tick and its code to copy, and "Mark as done", which closes its issue as the board's `done`
// does, followed as every action is. Its page under "Needs you", from the list, follows the list;
// its page under its project, a card's page in owner_step, follows the step itself. A step that
// cannot be done yet shows its text and what it waits for, with no button. Read from
// GET /devflow/api/projects/{id}/steps/{number}; its title and its text came from the code host
// and are shown as text, the text only while every account that wrote it is trusted. No runs, fix
// rounds or tokens: no agent works on a step. A feature's decision has its own page in
// src/decision-page.tsx. See "Your step" in devflow/README.md.
import { Card as Panel, Status } from "@platform/ui";
import { type ReactNode, useCallback, useEffect, useId, useState } from "react";
import { type Acting, pressed, type Said, SaidLine, useActing } from "./acting";
import type { components } from "./api/schema";
import { Detail } from "./detail";
import { MarkDoneButton } from "./owner-actions";
import { ToProject } from "./page-header";
import { RichText } from "./rich-text";
import { linkable, type WaitingList } from "./waiting";
import styles from "./waiting.module.css";

export type StepView = components["schemas"]["StepView"];

/** How a step's page reads it and marks it done, Dev flow's API in the
 * page and a test's own in a test. */
export type StepApi = {
	/** The step, null when the caller has no such step. */
	loadStep: (project: string, number: number) => Promise<StepView | null>;
	/** Closes its issue as the caller, the board's `done`. */
	markStepDone: (project: string, number: number) => Promise<void>;
};

/** What marking it done says until its request answers. */
export const CLOSING = "Closing…";

/** What a step is, before it is read, from the list. */
type Known = {
	project_id: string;
	project_name: string;
	owner: string;
	number: number;
	web_url: string;
	waits?: string | null;
};

/** "Mark as done" as a step's page has it: the primary, busy with what is
 * under way, and what its last press said. */
export type MarkDone = {
	press: () => void;
	busy: boolean;
	busyLabel?: string;
	locked: boolean;
	said: Said | null;
};

/** The step: where it is, its status, what it is, what its issue says, and
 * its actions. `step` is null while it is read, `failed` when it could not
 * be, and `markDone` null where it is not offered. */
export function StepBody({
	known,
	step,
	failed,
	markDone,
}: {
	known: Known;
	step: StepView | null | undefined;
	failed: boolean;
	markDone: MarkDone | null;
}) {
	const id = useId();
	const waits = step === null || step === undefined ? known.waits : step.waits;
	const done = step?.done ?? false;
	const url = step?.web_url ?? known.web_url;
	const github = linkable(url) ? url : null;
	const status = done ? (
		<Status tone="done">Done</Status>
	) : waits ? (
		<Status tone="idle">Later</Status>
	) : (
		<Status tone="needs-you">Do</Status>
	);
	const lede = done
		? "Your step, done: its issue is closed."
		: waits
			? `Your step, which only you can do. ${waits}.`
			: "Your step, which only you can do. Nothing holds it back now: tick off what you have done as you go, then mark it done.";

	let what: ReactNode = null;
	if (failed) {
		what = (
			<p className={styles.refusal} role="alert">
				What it says could not be read. Try again.
			</p>
		);
	} else if (step?.text) {
		what = (
			<section aria-labelledby={id} className={styles.block}>
				<h3 id={id} className={styles.label}>
					What to do
				</h3>
				<RichText
					text={step.text}
					tickKey={`${step.project_id}/${step.number}`}
					from={4}
				/>
				<p className={styles.note}>
					Your ticks are kept in this browser only, and nothing waits for them.
				</p>
			</section>
		);
	} else if (step?.not_trusted) {
		what = (
			<p className={styles.text}>
				This was written or edited by {step.not_trusted}, who is not a trusted
				account.{" "}
				{github === null ? (
					"Read it on GitHub."
				) : (
					<a href={github} target="_blank" rel="noreferrer">
						Read it on GitHub.
					</a>
				)}
			</p>
		);
	} else if (step && !done) {
		what = (
			<p className={styles.text}>
				What to do is written on its issue on GitHub.
			</p>
		);
	}

	const offered = markDone !== null && step && !done && !waits;
	return (
		<Detail
			where={[`${known.owner}/${known.project_name}`, `#${known.number}`]}
			status={status}
			needsYou={!done && !waits}
			lede={lede}
			actions={
				offered || github !== null ? (
					<>
						{offered ? (
							<MarkDoneButton
								kind="primary"
								busy={markDone.busy}
								busyLabel={markDone.busyLabel}
								locked={markDone.locked}
								onPress={markDone.press}
							/>
						) : null}
						{github === null ? null : (
							<a
								className={styles.open}
								href={github}
								target="_blank"
								rel="noreferrer"
							>
								Open the issue on GitHub
							</a>
						)}
						{offered ? <SaidLine said={markDone.said} /> : null}
					</>
				) : null
			}
		>
			{what}
		</Detail>
	);
}

/** Reads the step as its page opens, and again when `reload` is called:
 * undefined while it is read, null when there is no such step. */
function useStep(api: StepApi, project: string, number: number) {
	const [step, setStep] = useState<StepView | null>();
	const [failed, setFailed] = useState(false);
	const load = useCallback(
		() =>
			api.loadStep(project, number).then(
				(answer) => {
					setStep(answer);
					setFailed(false);
				},
				() => setFailed(true),
			),
		[api, project, number],
	);
	useEffect(() => {
		void load();
	}, [load]);
	return { step, failed, load };
}

/** Whether the list, as read, no longer holds the step. */
const leftTheList = (list: WaitingList, known: Known) =>
	![...list.steps, ...list.later].some(
		(each) =>
			each.project_id === known.project_id && each.number === known.number,
	);

/** One of the owner's steps on its page under "Needs you", from the list:
 * "Mark as done" is followed by the list, which the step leaves once it is
 * read as closed, and the page then says so and offers the next. */
export function StepItem({
	itemKey,
	known,
	api,
	acting,
}: {
	itemKey: string;
	known: Known;
	api: StepApi;
	acting: Acting<WaitingList>;
}) {
	const { step, failed } = useStep(api, known.project_id, known.number);
	const doing = acting.doing(itemKey);
	const { busy, busyLabel, locked } = pressed(doing, "done");
	return (
		<StepBody
			known={known}
			step={step}
			failed={failed}
			markDone={{
				press: () =>
					void acting.act(itemKey, {
						what: "done",
						number: known.number,
						words: CLOSING,
						request: () => api.markStepDone(known.project_id, known.number),
						shows: (list) => leftTheList(list, known),
						toast: `#${known.number} is done`,
					}),
				busy,
				busyLabel,
				locked,
				said: acting.said(itemKey, "done"),
			}}
		/>
	);
}

/** One of the owner's steps on its page under its project, a card's page in
 * owner_step: "Mark as done" is followed by the step, until it is read as
 * done or gone, and the page then says it is done. */
export function StepOfCard({
	project,
	number,
	title,
	webUrl,
	owner,
	name,
	api,
}: {
	project: string;
	number: number;
	title: string;
	webUrl: string;
	owner: string;
	name: string;
	api: StepApi;
}) {
	const { step, failed, load } = useStep(api, project, number);
	// Wrapped, so a step gone after it was marked done is still data the
	// follow reads.
	const data = step === undefined ? undefined : { step };
	const acting = useActing(data, load);
	const key = `step/${project}/${number}`;
	const doing = acting.doing(key);
	const { busy, busyLabel, locked } = pressed(doing, "done");
	const known: Known = {
		project_id: project,
		project_name: name,
		owner,
		number,
		web_url: webUrl,
	};

	if (step === null || step?.done) {
		return (
			<Panel title="Done">
				<div className={styles.gone}>
					<p className={styles.text} role="status">
						{title} is done.
					</p>
					<div>
						<ToProject project={project} className={styles.open} />
					</div>
				</div>
			</Panel>
		);
	}
	return (
		<StepBody
			known={known}
			step={step}
			failed={failed}
			markDone={{
				press: () =>
					void acting.act(key, {
						what: "done",
						number,
						words: CLOSING,
						request: () => api.markStepDone(project, number),
						shows: (read) => read.step === null || read.step.done,
						toast: `#${number} is done`,
					}),
				busy,
				busyLabel,
				locked,
				said: acting.said(key, "done"),
			}}
		/>
	);
}
