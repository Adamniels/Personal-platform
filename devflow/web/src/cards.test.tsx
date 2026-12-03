import { cleanup, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, test } from "vitest";
import { countsTowardItsFeature, StepsBar, stateWord } from "./cards";
import css from "./cards.module.css?raw";

afterEach(cleanup);

/** The rule a selector's block holds in the module's CSS, or "" without one. */
const rule = (selector: string): string => {
	const escaped = selector.replace(/[.*+?^${}()|[\]\\]/g, "\\$&");
	return css.match(new RegExp(`${escaped}\\s*\\{([^}]*)\\}`))?.[1] ?? "";
};

describe("a card's state", () => {
	test("every state has a word of its own", () => {
		const states = [
			"queued",
			"reading",
			"building",
			"checking",
			"reviewing",
			"fixing",
			"waiting_for_owner",
			"done",
			"stopped",
			"refused",
			"held",
			"ignored",
			"owner_step",
		];
		const words = states.map((state) => stateWord(state).word);
		expect(new Set(words).size).toBe(states.length);
		expect(stateWord("waiting_for_owner")).toEqual({
			word: "Waiting for you",
			tone: "needs-you",
		});
		// A card read before anything is built, and one read as too thin.
		expect(stateWord("reading")).toEqual({ word: "Reading", tone: "running" });
		expect(stateWord("refused")).toEqual({
			word: "Too thin to build",
			tone: "failed",
		});
		// A state a later Dev flow adds is shown as it is named.
		expect(stateWord("paused").word).toBe("paused");
	});

	test("a feature bringing the default branch in says so", () => {
		expect(stateWord("bringing_in")).toEqual({
			word: "Bringing in the default branch",
			tone: "running",
		});
	});

	test("a feature whose conflict an agent resolves says so", () => {
		expect(stateWord("resolving")).toEqual({
			word: "Resolving a conflict",
			tone: "running",
		});
	});
});

describe("a feature's steps", () => {
	test("one pill per step, landed in the accent, the current outlined, the rest on --surface-3", () => {
		render(
			<StepsBar label="1 of 3 merged" steps={["done", "current", "to-do"]} />,
		);

		const steps = screen.getByRole("img", { name: "1 of 3 merged" });
		expect(
			[...steps.children].map((step) => step.getAttribute("data-step")),
		).toEqual(["done", "current", "to-do"]);
		expect(rule(".step")).toMatch(/background:\s*var\(--surface-3\)/);
		expect(rule('.step[data-step="done"]')).toMatch(
			/background:\s*var\(--accent\)/,
		);
		expect(rule('.step[data-step="current"]')).toMatch(
			/background:\s*transparent/,
		);
		expect(rule('.step[data-step="current"]')).toMatch(
			/border:\s*1px solid var\(--accent-border\)/,
		);
	});

	test("the owner's step says Your step, Idle, and an ignored card and the owner's step count toward no feature", () => {
		expect(stateWord("owner_step")).toEqual({
			word: "Your step",
			tone: "idle",
		});
		expect(countsTowardItsFeature({ state: "owner_step" })).toBe(false);
		expect(countsTowardItsFeature({ state: "ignored" })).toBe(false);
		expect(countsTowardItsFeature({ state: "queued" })).toBe(true);
	});
});
