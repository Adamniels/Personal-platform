// A feature's way to done, on its page: the steps from its first card to its last step, read from
// the feature's story, each done, current or to come, and the one button for what the owner can do
// now on the current step. The steps, in order: "Built", "Checked and reviewed", "Your decisions",
// left out when there never was one, "Merge into <default>", then each of the owner's own steps
// that comes after every card. The current step is the first not done; it is the owner's, an
// agent's, or stopped, by `StepHolder`. See "A feature's page" in devflow/README.md.
import {
	Button,
	Card as Panel,
	Status,
	type StatusTone,
	type StepHolder,
	StepList,
	StepListItem,
	type StepState,
} from "@platform/ui";
import type { ReactNode } from "react";
import { navigate } from "./address";
import cardStyles from "./card.module.css";
import { countsTowardItsFeature, stateWord } from "./cards";
import { type CiFailure, currentCiFailure, WhyCiFailed } from "./ci-failure";
import { decisionKey } from "./decision-page";
import { PageLink } from "./detail";
import type { FeatureStory } from "./feature";
import own from "./feature.module.css";
import { confirms } from "./feature-merge";
import { itemPath } from "./waiting";

type FeatureCard = FeatureStory["cards"][number];

/** What the current step's one button does: answer the first open decision,
 * merge the feature, or show one of the owner's steps. */
export type WayAction =
	| { kind: "answer"; path: string }
	| { kind: "merge" }
	| { kind: "show"; path: string };

/** One step of the way to done. */
export type WayStep = {
	/** Its key among the steps, stable as the feature moves on. */
	key: string;
	title: string;
	state: StepState;
	/** Who has it while it is current. */
	holder: StepHolder;
	/** What the step says, one line, or the step's content when current. */
	line: string;
	/** Its status label while it is current: who has it, in words. */
	status?: { word: string; tone: StatusTone };
	/** Its one button, only on the current step. */
	action?: WayAction;
	/** A link to the item that acts on what stopped it, or to what waits. */
	link?: { label: string; path: string };
	/** Why CI failed on the head, on the step it stopped. */
	failure?: CiFailure;
};

/** The words of an owner's step that waits for its feature's merge, as the
 * board says it, `OwnerSteps.WhenMerged`. */
export const WHEN_MERGED = "Can start when the feature is merged";

/** The states of a card that wait for the owner, beside his own step: those
 * the list under Needs you holds an item for. A held card is not among them,
 * since the list holds none for it. */
const HIS = ["needs_answers", "waiting_for_owner", "ready"];

/** The states of a feature in which an agent works on it. */
const RUNNING = ["building", "bringing_in", "resolving", "reviewing", "fixing"];

/** The states of a feature that are past its building, every card in. */
const PAST_BUILDING = ["reviewing", "fixing", "ready", "merged", "closed"];

/** The states of a card that stopped, which wait for him in the danger
 * colours. */
const STOPPED = ["stopped", "refused"];

const plural = (n: number, one: string, many = `${one}s`) =>
	`${n} ${n === 1 ? one : many}`;

/** The page of one of the owner's steps, under Needs you, with what to do. */
const stepPath = (project: string, number: number) =>
	itemPath(`step/${project}/${number}`);

/** The item under Needs you that acts on a card waiting for the owner, by
 * its state. */
function cardItem(project: string, card: FeatureCard): string {
	const kind =
		card.state === "needs_answers"
			? "questions"
			: card.state === "refused"
				? "refused"
				: "card";
	return itemPath(`${kind}/${project}/${card.number}`);
}

/** CI and the review of the whole feature in one sentence, such as "CI
 * passed, and the review approved it." */
export function checkedLine(story: FeatureStory): string {
	const failing = currentCiFailure(story.ci_failures);
	const ci =
		story.merge !== null || story.state === "merged"
			? "CI passed"
			: failing !== undefined
				? "CI failed on its head"
				: "CI has not passed on its head yet";
	const newest = story.reviews[0];
	const open =
		newest?.findings.filter((finding) => finding.blocking).length ?? 0;
	const review =
		newest === undefined
			? "the whole feature is not reviewed yet"
			: !newest.current
				? "the newest review is of an older commit"
				: newest.verdict === "approve"
					? "the review approved it"
					: `the review asked for changes, ${plural(open, "open finding")}`;
	return `${ci}, and ${review}.`;
}

/** Whether the newest review approved the head. */
const approved = (story: FeatureStory) =>
	story.reviews[0]?.verdict === "approve" && story.reviews[0].current;

/** The way to done of a feature, from its story. */
export function wayOf(project: string, story: FeatureStory): WayStep[] {
	const into =
		story.merge?.into ?? story.default_branch ?? "the default branch";
	const after = story.owner_steps;
	const afterNumbers = new Set(after.map((step) => step.number));
	const counted = story.cards.filter(countsTowardItsFeature);
	const landed = counted.filter((card) => card.state === "done").length;
	// What holds the cards back: the first in their order that is not in, an
	// owner's step between them among them.
	const blocking = story.cards.find(
		(card) =>
			card.state !== "done" &&
			card.state !== "ignored" &&
			!afterNumbers.has(card.number),
	);
	const merged = story.state === "merged";
	const decisions = story.cards.flatMap((card) =>
		card.decisions.map((decision) => ({ card, decision })),
	);
	const open = decisions.filter(({ decision }) => decision.answer === null);
	const failing = currentCiFailure(story.ci_failures);

	const steps: WayStep[] = [];
	const inLine = `${landed} of ${counted.length} ${counted.length === 1 ? "card is" : "cards are"} in`;
	const builtDone =
		blocking === undefined ||
		PAST_BUILDING.includes(story.state) ||
		story.merge !== null;
	steps.push({
		key: "built",
		title: "Built",
		state: builtDone ? "done" : "current",
		// Done, it says how many are in and nothing of a card left behind.
		...(builtDone
			? { holder: "agent", line: inLine }
			: builtHolder(project, blocking, inLine)),
	});

	const checkedDone = merged || story.merge !== null;
	steps.push({
		key: "checked",
		title: "Checked and reviewed",
		state: checkedDone ? "done" : "to-come",
		holder:
			failing !== undefined
				? "stopped"
				: story.state === "waiting_for_owner"
					? "you"
					: "agent",
		line:
			story.state === "waiting_for_owner" &&
			failing === undefined &&
			story.reason !== null
				? `${checkedLine(story)} ${story.reason}`
				: checkedLine(story),
		status:
			failing !== undefined
				? { word: "CI failed", tone: "failed" }
				: story.state === "waiting_for_owner"
					? { word: "Needs you", tone: "needs-you" }
					: {
							word: RUNNING.includes(story.state)
								? stateWord(story.state).word
								: "Waits for CI",
							tone: "running",
						},
		failure: failing,
		link:
			failing !== undefined || story.state === "waiting_for_owner"
				? {
						label: "Open it under Needs you",
						path: itemPath(`feature/${project}/${story.number}`),
					}
				: undefined,
	});

	if (decisions.length > 0) {
		const first = open[0];
		steps.push({
			key: "decisions",
			title: "Your decisions",
			state: open.length === 0 || merged ? "done" : "to-come",
			holder: "you",
			line:
				open.length === 0
					? `All ${plural(decisions.length, "decision")} answered`
					: `${open.length} of ${decisions.length} ${open.length === 1 ? "is" : "are"} left`,
			status: { word: "Needs you", tone: "needs-you" },
			action:
				first === undefined
					? undefined
					: {
							kind: "answer",
							path: itemPath(
								decisionKey(
									project,
									first.card.number,
									first.decision.run_id,
									first.decision.position,
								),
							),
						},
		});
	}

	steps.push({
		key: "merge",
		title: `Merge into ${into}`,
		state: merged ? "done" : "to-come",
		holder:
			story.state === "closed"
				? "stopped"
				: story.merge !== null
					? "you"
					: "agent",
		line: merged
			? `Merged into ${into}`
			: story.state === "closed"
				? `Its pull request was closed without merging, so it is not in ${into}.`
				: story.merge !== null
					? `It is ready to merge into ${into}.`
					: "Merging is offered once CI passed on its head.",
		status:
			story.state === "closed"
				? { word: "Closed", tone: "failed" }
				: story.merge !== null
					? { word: "Needs you", tone: "needs-you" }
					: { word: "Waits for CI", tone: "running" },
		action: story.merge === null ? undefined : { kind: "merge" },
	});

	for (const step of after) {
		steps.push({
			key: `step/${step.number}`,
			title: step.title,
			state: step.done ? "done" : "to-come",
			holder: "you",
			line: step.done ? "Done" : merged ? "Your step" : WHEN_MERGED,
			status: { word: "Needs you", tone: "needs-you" },
			action: { kind: "show", path: stepPath(project, step.number) },
		});
	}

	// The first not done is current; only it keeps its button.
	const current = steps.findIndex((step) => step.state !== "done");
	return steps.map((step, at) => {
		if (at === current) {
			// A feature its owner stopped stands stopped wherever it is.
			return story.stopped_by_owner
				? {
						...step,
						state: "current",
						holder: "stopped",
						status: { word: "Stopped by you", tone: "failed" },
						link: {
							label: "Open it under Needs you",
							path: itemPath(`stopped-feature/${project}/${story.number}`),
						},
						action: undefined,
					}
				: story.state === "closed"
					? {
							...step,
							state: "current",
							holder: "stopped",
							line: `Its pull request was closed without merging, so it is not in ${into}.`,
							status: { word: "Closed", tone: "failed" },
							link: undefined,
							action: undefined,
							failure: undefined,
						}
					: { ...step, state: "current" };
		}
		const { action: _, failure: __, link: ___, ...rest } = step;
		return rest;
	});
}

/** Who has "Built" while it is current, by the card that holds it back, with
 * its line, its status, its link and its button. */
function builtHolder(
	project: string,
	card: FeatureCard | undefined,
	inLine: string,
): Pick<WayStep, "holder" | "line" | "status" | "action" | "link"> {
	if (card === undefined) return { holder: "agent", line: inLine };
	const named = `#${card.number} ${card.title}`;
	if (card.state === "owner_step")
		return {
			holder: "you",
			line: `${inLine}. ${named} is your step before the next card.`,
			status: { word: "Needs you", tone: "needs-you" },
			action: { kind: "show", path: stepPath(project, card.number) },
		};
	if (STOPPED.includes(card.state))
		return {
			holder: "stopped",
			line: `${inLine}. ${named} stopped${card.reason === null ? "." : `: ${card.reason}`}`,
			status: { word: stateWord(card.state).word, tone: "failed" },
			link: { label: `Open #${card.number}`, path: cardItem(project, card) },
		};
	if (card.state === "held")
		return {
			holder: "agent",
			line: `${inLine}. ${named} is held${card.reason === null ? "." : `: ${card.reason}`}`,
			status: stateWord(card.state),
		};
	if (HIS.includes(card.state))
		return {
			holder: "you",
			line: `${inLine}. ${named} waits for you${card.reason === null ? "." : `: ${card.reason}`}`,
			status: { word: "Needs you", tone: "needs-you" },
			link: { label: `Open #${card.number}`, path: cardItem(project, card) },
		};
	return {
		holder: "agent",
		line: `${inLine}. ${stateWord(card.state).word}: ${named}.`,
		status: { word: stateWord(card.state).word, tone: "running" },
	};
}

/** The header's line: what the current step is about, such as "Built and
 * approved. 2 decisions are left before you can merge it." */
export function headline(story: FeatureStory, way: WayStep[]): string {
	const current = way.find((step) => step.state === "current");
	const into =
		story.merge?.into ?? story.default_branch ?? "the default branch";
	const built = `Built and ${approved(story) ? "approved" : "checked"}.`;
	if (current === undefined)
		return `Merged into ${into}, and every step is done.`;
	if (story.stopped_by_owner) return "Stopped by you.";
	if (story.state === "closed") return current.line;
	switch (current.key) {
		case "built":
			return current.holder === "agent"
				? `Being built. ${current.line}`
				: current.line;
		case "checked":
			return current.holder === "stopped"
				? "Built, but CI failed on its head."
				: current.holder === "you"
					? `Built, and it waits for you. ${current.line}`
					: `Built, and being checked. ${current.line}`;
		case "decisions": {
			const left = story.cards
				.flatMap((card) => card.decisions)
				.filter((decision) => decision.answer === null).length;
			return `${built} ${plural(left, "decision")} ${left === 1 ? "is" : "are"} left before you can merge it.`;
		}
		case "merge":
			return current.holder === "stopped"
				? current.line
				: current.holder === "you"
					? `${built} It is ready for you to merge into ${into}.`
					: `${built} ${current.line}`;
		default: {
			const left = way.filter(
				(step) => step.key.startsWith("step/") && step.state !== "done",
			).length;
			return `Merged into ${into}. ${left === 1 ? "One step is" : `${left} steps are`} left for you: ${current.title}.`;
		}
	}
}

/** The way to done as a step list in its panel. `merge` draws the merge
 * itself, the button with today's dialog and all its rules, primary on the
 * current step and secondary on the merge step while decisions are open. */
export function WayToDone({
	way,
	merge,
	unanswered,
}: {
	way: WayStep[];
	merge: (primary: boolean, after?: ReactNode) => ReactNode;
	unanswered: number;
}) {
	const current = way.find((step) => step.state === "current");
	return (
		<Panel title="The way to done">
			<StepList aria-label="The way to done" className={own.way}>
				{way.map((step) => {
					const now = step.state === "current";
					// Merging is offered with decisions open too: then the merge step
					// has it as a secondary, and "Your decisions" keeps the primary.
					const mergeBeside =
						!now &&
						step.key === "merge" &&
						current?.key === "decisions" &&
						current.holder !== "stopped";
					return (
						<StepListItem
							key={step.key}
							state={step.state}
							holder={step.holder}
							title={step.title}
							aside={
								now && step.status ? (
									<Status tone={step.status.tone}>{step.status.word}</Status>
								) : undefined
							}
						>
							<div className={own.stepBody}>
								<span>{step.line}</span>
								{now && step.failure ? (
									<WhyCiFailed failure={step.failure} />
								) : null}
								{now && step.link ? (
									<span>
										<PageLink href={step.link.path} className={cardStyles.link}>
											{step.link.label}
										</PageLink>
									</span>
								) : null}
								{now && step.action ? (
									<StepAction action={step.action} merge={merge} />
								) : null}
								{mergeBeside
									? merge(
											false,
											<span className={own.confirms}>
												{confirms(unanswered)}
											</span>,
										)
									: null}
							</div>
						</StepListItem>
					);
				})}
			</StepList>
		</Panel>
	);
}

/** The current step's one button. */
function StepAction({
	action,
	merge,
}: {
	action: WayAction;
	merge: (primary: boolean, after?: ReactNode) => ReactNode;
}) {
	if (action.kind === "merge") return <>{merge(true)}</>;
	const { path } = action;
	return (
		<div>
			<Button kind="primary" onClick={() => navigate(path)}>
				{action.kind === "answer" ? "Answer the next one" : "Show me how"}
			</Button>
		</div>
	);
}
