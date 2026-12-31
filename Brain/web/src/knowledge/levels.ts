// A topic's level and focus as words, never as a number, from "How level is represented" in
// Brain/docs/knowledge-model.md: four ordered levels, each with the line that says what it means,
// and three focus values, each shown as a status label.
import type { StatusTone } from "@platform/ui";
import type { components } from "../api/schema";

type KnowledgeRow = components["schemas"]["KnowledgeRow"];

export type Level = "shallow" | "working" | "solid" | "deep";
export type Focus = "learning" | "steady" | "not_pursuing";

/** The levels in their order, shallowest first, each with the line that
 * says what it means. */
export const LEVELS: readonly {
	value: Level;
	word: string;
	meaning: string;
}[] = [
	{ value: "shallow", word: "Shallow", meaning: "Knows the words" },
	{ value: "working", word: "Working", meaning: "Can use it with help" },
	{
		value: "solid",
		word: "Solid",
		meaning: "Can use it alone and explain it",
	},
	{
		value: "deep",
		word: "Deep",
		meaning: "Knows the insides and could teach it",
	},
];

/** The focus values, each with the status label it is shown as: Learning
 * as Running, since he is at it, Steady as Done, Not pursuing as Idle. */
export const FOCUSES: readonly {
	value: Focus;
	word: string;
	tone: StatusTone;
}[] = [
	{ value: "learning", word: "Learning", tone: "running" },
	{ value: "steady", word: "Steady", tone: "done" },
	{ value: "not_pursuing", word: "Not pursuing", tone: "idle" },
];

/** What a topic with no level or no focus shows. */
export const NOT_SET = "Not set";

export function levelWord(value: string | null | undefined): string {
	return LEVELS.find((level) => level.value === value)?.word ?? NOT_SET;
}

export function focusWord(value: string | null | undefined): string {
	return FOCUSES.find((focus) => focus.value === value)?.word ?? NOT_SET;
}

export function focusTone(value: string): StatusTone {
	return FOCUSES.find((focus) => focus.value === value)?.tone ?? "idle";
}

export function levelMeaning(value: string): string | undefined {
	return LEVELS.find((level) => level.value === value)?.meaning;
}

/** Where a level sits in the order, or undefined when it is not set. */
export function levelRank(
	value: string | null | undefined,
): number | undefined {
	const index = LEVELS.findIndex((level) => level.value === value);
	return index === -1 ? undefined : index;
}

/** When a topic's level or focus was last set, the later of the two, or
 * undefined when it has neither. */
export function lastSet(row: KnowledgeRow): string | undefined {
	const times = [row.level?.set_at, row.focus?.set_at].filter(
		(time): time is string => time !== undefined,
	);
	return times.sort((a, b) => Date.parse(a) - Date.parse(b)).at(-1);
}
