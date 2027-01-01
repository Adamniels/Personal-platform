// A card's page starts with what matters, by its state, in plain words, with the technical parts
// folded under "Technical details" and nothing taken away; and a card that needs the owner has the
// actions its item under Needs you has. See "A card's page" in devflow/README.md.
import {
	cleanup,
	fireEvent,
	render,
	screen,
	waitFor,
	within,
} from "@testing-library/react";
import { afterEach, describe, expect, test, vi } from "vitest";
import type { ActionsApi } from "./actions";
import { App } from "./app";
import type { CardStory, Run } from "./card";
import type { LoadRunLog } from "./run-log";
import { cardPath } from "./sections";
import type { Status } from "./status";
import { HINT, HINT_NEEDED } from "./stopped-card";
import type {
	CardItem,
	QuestionCardItem,
	RefusedCardItem,
	StoppedCardItem,
	WaitingList,
} from "./waiting";

const PROJECT = "11111111-1111-1111-1111-111111111111";
const HEAD = `abc1234${"0".repeat(33)}`;
const TITLE = "Add the empty state";
const REASON =
	"Failed twice in a row with no new commit: The run failed: it reached the most turns, 200 turns";

function run(overrides: Partial<Run> = {}): Run {
	return {
		id: "01a3185c-5000-7000-8000-000000000001",
		kind: "build",
		worker: "fodr-worker",
		started_at: "2026-11-18T10:00:00+00:00",
		finished_at: "2026-11-18T10:03:04+00:00",
		duration_ms: 184213,
		result: "succeeded",
		reason: null,
		in_card: null,
		auth_method: "oauth_token",
		tokens: 24358,
		cache_reads: 512870,
		check: {
			exit_code: 0,
			output: "Tests: 12 passed",
			own_recipe: false,
			trial: null,
			failures: null,
		},
		head_commit: HEAD,
		stderr_tail: null,
		has_log: true,
		log_pruned: false,
		...overrides,
	};
}

function story(overrides: Partial<CardStory> = {}): CardStory {
	return {
		number: 4,
		repository: "Adamniels/Fodr",
		title: TITLE,
		web_url: "https://github.com/Adamniels/Fodr/issues/4",
		state: "waiting_for_owner",
		reason: "Waiting for you to merge it",
		pull_request: {
			number: 7,
			url: "https://github.com/Adamniels/Fodr/pull/7",
		},
		runs: [run()],
		report: {
			outcome: "done",
			stopped_reason: "",
			summary: "Added the empty state to the habits list.",
			tasks: [{ text: "Add the empty state", done: true }],
			decisions: [
				{
					question: "Does the empty state show on every list?",
					chosen: "Show it on every list",
					alternative: "Only on habits",
					why: "The lists look the same",
					for_owner: true,
				},
				{
					question: null,
					chosen: "Name it EmptyList",
					alternative: "",
					why: "",
					for_owner: false,
				},
			],
			tests: [{ what: "list.test.tsx", result: "passed" }],
			pages: [{ path: "/habits", why: "It shows there", looked: true }],
			pictures: [],
			installed: [],
			follow_ups: [],
			replies: [],
			handover: "",
		},
		reviews: [],
		screenshots: null,
		rounds: [],
		merge: null,
		feature: null,
		most_rounds: 3,
		reading: {
			outcome: "ready",
			questions: [],
			missing: [],
			read_at: "2026-11-18T09:00:00+00:00",
			commented: false,
			answered: false,
		},
		ci_reruns: [],
		ci_failures: [],
		earlier_readings: [],
		run_now: { outside_schedule: false, something_to_run: false, on: false },
		report_run_id: "01a3185c-5000-7000-8000-000000000001",
		owner_decisions: [
			{
				run_id: "01a3185c-5000-7000-8000-000000000001",
				position: 0,
				question: "Does the empty state show on every list?",
				chosen: "Show it on every list",
				alternative: "Only on habits",
				why: "The lists look the same",
				reviewer_view: null,
				answer: null,
			},
		],
		...overrides,
	};
}

function waitingCard(): CardItem {
	return {
		project_id: PROJECT,
		project_name: "Fodr",
		owner: "Adamniels",
		number: 4,
		title: TITLE,
		web_url: "https://github.com/Adamniels/Fodr/issues/4",
		pull_request_number: 7,
		pull_request_url: "https://github.com/Adamniels/Fodr/pull/7",
		head_commit: HEAD,
		base: "main",
		summary: "Added the empty state to the habits list.",
		decisions: [],
		other_decisions: 0,
		review: null,
		check: { command: "npm test", exit_code: 0, commit: HEAD },
		can_merge: true,
		changed_at: "2026-11-18T11:55:00+00:00",
		screenshots: null,
		reason: null,
		ci_passed: true,
		ci_failure: null,
	};
}

function stoppedCard(
	overrides: Partial<StoppedCardItem> = {},
): StoppedCardItem {
	return {
		project_id: PROJECT,
		project_name: "Fodr",
		owner: "Adamniels",
		number: 4,
		title: TITLE,
		web_url: "https://github.com/Adamniels/Fodr/issues/4",
		reason: REASON,
		stopped_at: "2026-11-18T11:50:00+00:00",
		pull_request_url: null,
		stopped_by_owner: false,
		feature_number: null,
		...overrides,
	};
}

function questionCard(): QuestionCardItem {
	return {
		id: "01a3185c-5000-7000-8000-0000000000c4",
		project_id: PROJECT,
		project_name: "Fodr",
		owner: "Adamniels",
		number: 4,
		title: TITLE,
		web_url: "https://github.com/Adamniels/Fodr/issues/4",
		feature: null,
		reading_id: "01a3185c-5000-7000-8000-0000000000d4",
		questions: [
			{
				question: "Is the list sorted by name or by date?",
				recommendation: "By date, newest first",
				why: "The page beside it sorts so",
			},
		],
		read_at: "2026-11-18T11:00:00+00:00",
	};
}

function refusedCard(): RefusedCardItem {
	return {
		project_id: PROJECT,
		project_name: "Fodr",
		owner: "Adamniels",
		number: 4,
		title: TITLE,
		web_url: "https://github.com/Adamniels/Fodr/issues/4",
		missing: ["Which page shows the list"],
		refused_at: "2026-11-18T11:00:00+00:00",
	};
}

function decisionIssue(
	overrides: Partial<WaitingList["decisions"][number]> = {},
): WaitingList["decisions"][number] {
	return {
		id: "01a3185c-5000-7000-8000-0000000000e1",
		project_id: PROJECT,
		project_name: "Fodr",
		owner: "Adamniels",
		card_number: 4,
		card_title: TITLE,
		card_url: "https://github.com/Adamniels/Fodr/issues/4",
		pull_request_number: 7,
		pull_request_url: "https://github.com/Adamniels/Fodr/pull/7",
		issue_number: 31,
		issue_url: "https://github.com/Adamniels/Fodr/issues/31",
		question: "Does the empty state show on every list?",
		chosen: "Show it on every list",
		alternative: "Only on habits",
		why: "The lists look the same",
		reviewer_view: null,
		opened_at: "2026-11-18T12:30:00+00:00",
		...overrides,
	};
}

function list(overrides: Partial<WaitingList> = {}): WaitingList {
	return {
		count: 1,
		needs_relink: false,
		features: [],
		projects: [
			{
				id: PROJECT,
				owner: "Adamniels",
				name: "Fodr",
				last_success_at: "2026-11-18T11:59:00+00:00",
				stale: false,
				failing: false,
			},
		],
		own_items: [],
		cards: [],
		stopped_cards: [],
		stopped_features: [],
		refused_cards: [],
		question_cards: [],
		failing_projects: [],
		setup_projects: [],
		setup_runs: [],
		feature_decisions: [],
		steps: [],
		later: [],
		decisions: [],
		...overrides,
	};
}

function status(): Status {
	return {
		code_host: "fake",
		github: { state: "linked", login: "octo-owner" },
	};
}

/** The app at `path`, with the card's story and the list of what needs
 * the owner; what each action was called with. */
function open(
	path: string,
	shown: CardStory,
	waiting: WaitingList = list(),
	after: WaitingList = waiting,
	loadRunLog: LoadRunLog = () => new Promise(() => {}),
) {
	window.history.pushState(null, "", path);
	let current = waiting;
	const done = async () => {
		current = after;
	};
	const actions: ActionsApi = {
		resume: () => Promise.resolve(),
		runCardAgain: vi.fn(done),
		dropCard: vi.fn(done),
		runFeatureAgain: vi.fn(done),
		mergeCard: vi.fn(done),
		sendBackCard: vi.fn(done),
		loadFeatureMerge: () => Promise.reject(new Error("not offered")),
		mergeFeature: () => Promise.resolve(),
		sendBackFeature: () => Promise.resolve(),
		answerCard: vi.fn(done),
	};
	const loadCard = vi.fn(() => Promise.resolve(shown));
	render(
		<App
			loadStatus={() => Promise.resolve(status())}
			waiting={{
				loadWaiting: () => Promise.resolve(current),
				refresh: () => Promise.resolve(),
			}}
			actions={actions}
			card={{
				loadCard,
				loadRunLog,
				runNow: () => Promise.resolve(),
				backToSchedule: () => Promise.resolve(),
			}}
			steps={{
				loadStep: () => new Promise(() => {}),
				markStepDone: () => Promise.resolve(),
			}}
			now={() => Date.parse("2026-11-18T12:00:00Z")}
		/>,
	);
	return { actions, loadCard };
}

const page = () => cardPath(PROJECT, 4);

/** The page's panels in the order shown, by their titles. */
async function panels(): Promise<string[]> {
	await screen.findByRole("heading", { level: 1, name: TITLE });
	return within(screen.getByRole("main"))
		.getAllByRole("article")
		.map((each) => each.getAttribute("aria-label") ?? labelOf(each));
}

function labelOf(article: HTMLElement): string {
	const id = article.getAttribute("aria-labelledby");
	return (id && document.getElementById(id)?.textContent) || "";
}

/** The main column's first panel. */
async function first(): Promise<HTMLElement> {
	await screen.findByRole("heading", { level: 1, name: TITLE });
	const [one] = within(screen.getByRole("main")).getAllByRole("article");
	if (one === undefined) throw new Error("no panel");
	return one;
}

/** What the page shows outside every fold. */
function unfolded(): string {
	const copy = screen.getByRole("main").cloneNode(true) as HTMLElement;
	for (const fold of copy.querySelectorAll("details")) fold.remove();
	return copy.textContent ?? "";
}

/** The names of the buttons and links in `where`, in order. */
function controls(where: HTMLElement): string[] {
	return [...where.querySelectorAll<HTMLElement>("button, a[href]")].map(
		(each) =>
			`${each.tagName === "A" ? "link" : "button"}:${each.textContent ?? ""}`,
	);
}

/** Whether each control in `where` is enabled, by its name. */
function enabled(where: HTMLElement): Record<string, boolean> {
	return Object.fromEntries(
		within(where)
			.queryAllByRole("button")
			.map((each) => [
				each.textContent ?? "",
				!(each as HTMLButtonElement).disabled,
			]),
	);
}

// jsdom has HTMLDialogElement and its `open` attribute, but neither showModal
// nor close. These stand in for the browser's, as claude-login.test.tsx's do.
HTMLDialogElement.prototype.showModal ??= function (this: HTMLDialogElement) {
	this.open = true;
};
HTMLDialogElement.prototype.close ??= function (this: HTMLDialogElement) {
	if (!this.open) return;
	this.open = false;
	this.dispatchEvent(new Event("close"));
};

afterEach(cleanup);

describe("a card's page starts with what matters", () => {
	test("a done card starts with what the agent did", async () => {
		open(
			page(),
			story({
				state: "done",
				reason: null,
				merge: {
					commit: `fed8765${"0".repeat(33)}`,
					approved: HEAD,
					base: "main",
					merged_at: "2026-11-18T11:00:00+00:00",
				},
			}),
		);

		const did = await first();
		expect(labelOf(did)).toBe("What the agent did");
		expect(did.textContent).toContain(
			"Added the empty state to the habits list.",
		);
		// Nothing is asked of the owner, and no banner sends him elsewhere.
		expect(await panels()).not.toContain("What is asked of you");
		expect(screen.queryByText(/Decide in/)).toBeNull();
		expect(screen.queryByRole("button", { name: "Merge" })).toBeNull();
	});

	test("a stopped card starts with why, what was tried and what to do", async () => {
		open(
			page(),
			story({
				state: "stopped",
				reason: REASON,
				runs: [
					run({
						id: "f2",
						kind: "fix",
						result: "failed_in_card",
						reason: "The run failed: it reached the most turns, 200 turns",
						started_at: "2026-11-18T11:30:00+00:00",
						check: null,
					}),
					run({
						id: "f1",
						kind: "fix",
						result: "failed_in_card",
						reason: "The run failed: it reached the most turns, 200 turns",
						started_at: "2026-11-18T11:00:00+00:00",
						check: null,
					}),
					run(),
				],
			}),
			list({ stopped_cards: [stoppedCard()] }),
		);

		const why = await first();
		expect(labelOf(why)).toBe("Why it stopped");
		expect(why.textContent).toContain(`${REASON}.`);
		expect(
			within(why).getAllByRole("listitem", { name: undefined }).length,
		).toBe(2);
		expect(
			within(why).getByRole("list", { name: "What was tried" }),
		).toBeTruthy();

		// Beside it, what he can do: the hint, Run again, which waits for it.
		const now = await screen.findByRole("article", { name: "What now?" });
		const hint = await within(now).findByLabelText(HINT);
		const again = within(now).getByRole("button", { name: "Run again" });
		await waitFor(() =>
			expect(within(now).getByText(HINT_NEEDED)).toBeTruthy(),
		);
		expect((again as HTMLButtonElement).disabled).toBe(true);
		expect(again.getAttribute("aria-describedby")).toBe(
			within(now).getByText(HINT_NEEDED).id,
		);
		fireEvent.change(hint, { target: { value: "Leave the sorting out." } });
		expect((again as HTMLButtonElement).disabled).toBe(false);
		expect(within(now).queryByText(HINT_NEEDED)).toBeNull();
		// The order: why first, what now beside it, so on a phone right under
		// it, then how it got here.
		const order = await panels();
		expect(order.indexOf("Why it stopped")).toBe(0);
		expect(order.indexOf("What now?")).toBe(1);
		expect(order.indexOf("How it got here")).toBeGreaterThan(1);
	});

	test("what was tried is one row per run, in words", async () => {
		open(
			page(),
			story({
				state: "stopped",
				reason: REASON,
				runs: [
					run({
						id: "f2",
						kind: "fix",
						result: "check_failed",
						reason: "The check failed with exit code 2",
						started_at: "2026-11-18T11:30:00+00:00",
					}),
					run({
						id: "b3",
						kind: "build",
						result: "lost",
						reason: "Its worker stopped answering",
						started_at: "2026-11-18T11:00:00+00:00",
						check: null,
					}),
					// It last succeeded here: nothing before it was tried since.
					run({ id: "b2", started_at: "2026-11-18T10:00:00+00:00" }),
					run({
						id: "b1",
						result: "failed_outside_card",
						reason: "Claude's API did not answer",
						started_at: "2026-11-18T09:00:00+00:00",
						check: null,
					}),
				],
			}),
			list({ stopped_cards: [stoppedCard()] }),
		);

		const tried = within(
			await screen.findByRole("list", { name: "What was tried" }),
		);
		const rows = tried.getAllByRole("listitem");
		expect(rows.map((row) => row.textContent)).toEqual([
			"Built itLost18 Nov 2026, 11:00Its worker stopped answering.",
			"Fixed what the review foundCheck failed18 Nov 2026, 11:30The check failed with exit code 2.",
		]);
		// Each says when as a time, and nothing of the runs before it last
		// succeeded.
		expect(rows[0]?.querySelector("time")?.getAttribute("dateTime")).toBe(
			"2026-11-18T11:00:00+00:00",
		);
		expect(
			screen.getByRole("list", { name: "What was tried" }).textContent,
		).not.toContain("Claude's API");
		cleanup();

		// A card that never succeeded: every run since it started.
		open(
			page(),
			story({
				state: "stopped",
				reason: REASON,
				runs: [
					run({
						id: "b2",
						result: "failed_in_card",
						reason: "The run failed",
						started_at: "2026-11-18T10:00:00+00:00",
						check: null,
					}),
					run({
						id: "b1",
						result: "failed_in_card",
						reason: "The run failed",
						started_at: "2026-11-18T09:00:00+00:00",
						check: null,
					}),
				],
			}),
			list({ stopped_cards: [stoppedCard()] }),
		);
		expect(
			within(
				await screen.findByRole("list", { name: "What was tried" }),
			).getAllByRole("listitem"),
		).toHaveLength(2);
	});

	test("the technical parts are folded and nothing is lost", async () => {
		const failed = run({
			id: "f1",
			kind: "fix",
			result: "check_failed",
			reason: "The check failed with exit code 2",
			started_at: "2026-11-18T11:00:00+00:00",
			check: {
				exit_code: 2,
				output: "FAIL list.test.tsx",
				own_recipe: false,
				trial: null,
				failures: null,
			},
			head_commit: `def5678${"0".repeat(33)}`,
			stderr_tail: "Error: the turn limit",
		});
		open(
			page(),
			story({
				state: "fixing",
				reason: "Round 2 of 3: the developer is fixing it",
				runs: [failed, run()],
			}),
		);
		await first();

		// The fold, closed as the page opens.
		const fold = screen
			.getByText("Technical details")
			.closest("details") as HTMLDetailsElement;
		expect(fold.open).toBe(false);
		const technical = within(fold);
		// The reading, the tasks and tests, the check with its output, its
		// commit, the fix rounds and the tokens with their cache reads.
		expect(
			technical.getByRole("article", { name: "The reading" }),
		).toBeTruthy();
		expect(technical.getByRole("list", { name: "Tests" }).textContent).toBe(
			"list.test.tsxpassed",
		);
		expect(technical.getByRole("list", { name: "Tasks" })).toBeTruthy();
		const glance = within(
			technical.getByRole("article", { name: "At a glance" }),
		);
		expect(glance.getByText(/^exit 0/)).toBeTruthy();
		expect(glance.getByText("abc1234").tagName).toBe("CODE");
		expect(glance.getByText(/48,716 · 1,025,740 cache reads/)).toBeTruthy();
		expect(glance.getByRole("img", { name: /^Fix rounds/ })).toBeTruthy();
		fireEvent.click(
			glance.getByRole("button", { name: "Show the check's output" }),
		);
		expect(glance.getByText("Tests: 12 passed")).toBeTruthy();

		// Every run's log and error output, and its check's output, in its
		// line's details, closed in place.
		const timeline = screen.getByRole("list", { name: "How it got here" });
		const lines = [...timeline.children].filter(
			(child): child is HTMLElement => child.tagName === "LI",
		);
		const [built, fixed] = lines.map((line) => within(line));
		for (const line of [built, fixed]) {
			const details = line?.getByText("Details").closest("details");
			expect(details?.open).toBe(false);
			expect(line?.getByRole("button", { name: "Log" })).toBeTruthy();
			expect(line?.getByRole("button", { name: "Show output" })).toBeTruthy();
		}
		fireEvent.click(
			fixed?.getByRole("button", {
				name: "Show Claude Code's error output",
			}) as HTMLElement,
		);
		expect(fixed?.getByText("Error: the turn limit")).toBeTruthy();
		expect(fixed?.getByText(/Check failed on/)).toBeTruthy();
		expect(lines[1]?.textContent).toContain(
			"24,358 tokens · 512,870 cache reads",
		);

		// Outside the folds, no exit code, tokens or cache reads: Passed and
		// Failed in words.
		const shown = unfolded();
		expect(shown).not.toMatch(/exit \d/);
		expect(shown).not.toContain("cache reads");
		expect(shown).not.toContain("tokens");
		expect(shown).toContain("Check failed");
		expect(shown).toContain("Fixing.");
		// One line per run, with its result and date.
		expect(lines[0]?.textContent).toMatch(/^18 Nov, 10:00/);
	});
});

describe("a check on the card's own recipe", () => {
	const TRIAL_RUN = "01a3185c-5000-7000-8000-0000000000f1";

	test("a check on its own recipe links its trial's log", async () => {
		const failed = run({
			result: "check_failed",
			reason: "The check failed with exit code 137",
			check: {
				exit_code: 137,
				output: "> make check\nKilled",
				own_recipe: true,
				trial: { run_id: TRIAL_RUN, state: "failed", has_log: true },
				failures: "",
			},
		});
		const loadRunLog = vi.fn<LoadRunLog>(() =>
			Promise.resolve({
				lines: [
					{
						seq: 1,
						at: "2026-11-18T10:04:00+00:00",
						kind: "check",
						text: "tests/test_devflow.py::test_board PASSED",
					},
				],
				more: false,
			}),
		);
		open(
			page(),
			story({ state: "queued", reason: null, runs: [failed] }),
			list(),
			list(),
			loadRunLog,
		);
		await first();
		const timeline = screen.getByRole("list", { name: "How it got here" });
		const line = within(timeline);

		// The check says it ran on its own recipe, the trial's exit code and
		// its run, and its last lines behind Show output.
		expect(line.getByText(/Check failed on/).textContent).toContain(
			"Checked on its own recipe",
		);
		const trial = line.getByText(/^Its trial/);
		expect(trial.textContent).toBe(
			`Its trial, run ${TRIAL_RUN.slice(0, 8)}, exited with 137.`,
		);
		fireEvent.click(line.getByRole("button", { name: "Show output" }));
		expect(line.getByText(/Killed/).textContent).toBe("> make check\nKilled");

		// The trial run's whole log opens under it, read as any run's.
		fireEvent.click(line.getByRole("button", { name: "The trial's log" }));
		const log = await line.findByRole("log", { name: "Log of the trial" });
		await waitFor(() =>
			expect(log.textContent).toContain(
				"tests/test_devflow.py::test_board PASSED",
			),
		);
		expect(loadRunLog).toHaveBeenCalledWith(PROJECT, TRIAL_RUN, 0);
	});

	test("a trial that never ran its check says it has no log", async () => {
		const failed = run({
			result: "check_failed",
			reason:
				"No worker could be built from its own recipe, so the check did not run",
			check: {
				exit_code: null,
				output: "ERROR: process did not complete successfully",
				own_recipe: true,
				trial: { run_id: null, state: "failed", has_log: false },
				failures: null,
			},
		});
		open(page(), story({ state: "queued", reason: null, runs: [failed] }));
		await first();
		const line = within(screen.getByRole("list", { name: "How it got here" }));
		expect(line.getByText(/^Check did not run on/)).toBeTruthy();
		expect(line.getByText(/^Its trial/).textContent).toBe(
			"Its trial, failed before its check ran, and has no log.",
		);
		expect(line.queryByRole("button", { name: "The trial's log" })).toBeNull();
		fireEvent.click(line.getByRole("button", { name: "Show output" }));
		expect(
			line.getByText("ERROR: process did not complete successfully"),
		).toBeTruthy();
	});
});

describe("a card that needs the owner acts as its item does", () => {
	/** Each state that needs him, with its item on the list, its key and
	 * the panel on the card's page that holds its actions. */
	const needs: {
		name: string;
		state: string;
		waiting: WaitingList;
		key: string;
		panel: string;
	}[] = [
		{
			name: "waiting for the owner",
			state: "waiting_for_owner",
			waiting: list({ cards: [waitingCard()] }),
			key: `card/${PROJECT}/4`,
			panel: "What is asked of you",
		},
		{
			name: "stopped by Dev flow",
			state: "stopped",
			waiting: list({ stopped_cards: [stoppedCard()] }),
			key: `card/${PROJECT}/4`,
			panel: "What now?",
		},
		{
			name: "stopped by the owner",
			state: "stopped",
			waiting: list({
				stopped_cards: [
					stoppedCard({ stopped_by_owner: true, reason: "Stopped by you" }),
				],
			}),
			key: `card/${PROJECT}/4`,
			panel: "What now?",
		},
		{
			name: "with questions",
			state: "needs_answers",
			waiting: list({ question_cards: [questionCard()] }),
			key: `questions/${PROJECT}/4`,
			panel: "What is asked of you",
		},
		{
			name: "too thin",
			state: "refused",
			waiting: list({ refused_cards: [refusedCard()] }),
			key: `refused/${PROJECT}/4`,
			panel: "What is asked of you",
		},
	];

	test.each(needs)(
		"a card that needs the owner has the same buttons as its item: $name",
		async ({ state, waiting, key, panel }) => {
			// Its item under Needs you: the buttons and links of its actions.
			open(`/devflow?item=${key}`, story({ state }), waiting);
			const item = await screen.findByRole("article", { name: TITLE });
			// Once the link is read, which some of them wait for.
			await screen.findByText(/Fake GitHub/);
			await waitFor(() => expect(controls(item).length).toBeGreaterThan(0));
			const want = controls(item);
			const wantEnabled = enabled(item);
			cleanup();

			// The card's page: the same, in the same order and state.
			open(page(), story({ state }), waiting);
			const there = await screen.findByRole("article", { name: panel });
			await waitFor(() => expect(controls(there)).toEqual(want));
			await waitFor(() => expect(enabled(there)).toEqual(wantEnabled));
			// No banner sends him to Needs you to act.
			expect(screen.queryByText(/Decide in/)).toBeNull();
		},
	);

	test("Run again posts the hint as his comment, and Drop asks first", async () => {
		const { actions } = open(
			page(),
			story({ state: "stopped", reason: REASON }),
			list({ stopped_cards: [stoppedCard()] }),
			list(),
		);
		const now = await screen.findByRole("article", { name: "What now?" });
		fireEvent.change(await within(now).findByLabelText(HINT), {
			target: { value: "Leave the sorting out." },
		});
		const again = within(now).getByRole("button", { name: "Run again" });
		await waitFor(() =>
			expect((again as HTMLButtonElement).disabled).toBe(false),
		);
		fireEvent.click(again);
		await waitFor(() =>
			expect(actions.sendBackCard).toHaveBeenCalledWith(
				PROJECT,
				4,
				"Leave the sorting out.",
			),
		);
		expect(
			await screen.findByText("Commented on #4; it runs again"),
		).toBeTruthy();
		cleanup();

		const mine = open(
			page(),
			story({ state: "stopped", reason: "Stopped by you" }),
			list({
				stopped_cards: [
					stoppedCard({ stopped_by_owner: true, reason: "Stopped by you" }),
				],
			}),
			list(),
		);
		const what = await screen.findByRole("article", { name: "What now?" });
		const drop = await within(what).findByRole("button", {
			name: "Drop the card",
		});
		expect(within(what).queryByLabelText(HINT)).toBeNull();
		await waitFor(() =>
			expect((drop as HTMLButtonElement).disabled).toBe(false),
		);
		fireEvent.click(drop);
		const dialog = within(screen.getByRole("dialog", { name: "Drop #4?" }));
		expect(mine.actions.dropCard).not.toHaveBeenCalled();
		fireEvent.click(dialog.getByRole("button", { name: "Drop" }));
		await waitFor(() =>
			expect(mine.actions.dropCard).toHaveBeenCalledWith(PROJECT, 4),
		);
		// The page is read again after it.
		await waitFor(() =>
			expect(mine.loadCard.mock.calls.length).toBeGreaterThan(1),
		);
	});

	test("the card is read after the list, so a run again it shows is not missed", async () => {
		// The service stores the run again while its list is being read, as
		// the project's read it asks for ends: a card read beside that list
		// could still say Stopped once the list no longer holds it.
		window.history.pushState(null, "", page());
		let sent = false;
		let stored = false;
		const stopped = list({ stopped_cards: [stoppedCard()] });
		const actions: ActionsApi = {
			resume: () => Promise.resolve(),
			runCardAgain: () => Promise.resolve(),
			dropCard: () => Promise.resolve(),
			runFeatureAgain: () => Promise.resolve(),
			mergeCard: () => Promise.resolve(),
			sendBackCard: vi.fn(async () => {
				sent = true;
			}),
			loadFeatureMerge: () => Promise.reject(new Error("not offered")),
			mergeFeature: () => Promise.resolve(),
			sendBackFeature: () => Promise.resolve(),
			answerCard: () => Promise.resolve(),
		};
		const loadCard = vi.fn(() =>
			Promise.resolve(
				stored
					? story({ state: "queued", reason: "Commented again" })
					: story({ state: "stopped", reason: REASON }),
			),
		);
		render(
			<App
				loadStatus={() => Promise.resolve(status())}
				waiting={{
					loadWaiting: () =>
						new Promise((resolve) =>
							setTimeout(() => {
								if (sent) stored = true;
								resolve(stored ? list() : stopped);
							}, 5),
						),
					refresh: () => Promise.resolve(),
				}}
				actions={actions}
				card={{
					loadCard,
					loadRunLog: () => new Promise(() => {}),
					runNow: () => Promise.resolve(),
					backToSchedule: () => Promise.resolve(),
				}}
				now={() => Date.parse("2026-11-18T12:00:00Z")}
			/>,
		);
		const now = await screen.findByRole("article", { name: "What now?" });
		fireEvent.change(await within(now).findByLabelText(HINT), {
			target: { value: "Leave the sorting out." },
		});
		const again = within(now).getByRole("button", { name: "Run again" });
		await waitFor(() =>
			expect((again as HTMLButtonElement).disabled).toBe(false),
		);
		fireEvent.click(again);
		expect(
			await screen.findByText("Commented on #4; it runs again"),
		).toBeTruthy();
		await waitFor(() =>
			expect(screen.queryByRole("article", { name: "What now?" })).toBeNull(),
		);
		expect(screen.getAllByText("Queued").length).toBeGreaterThan(0);
	});

	test("a decision for him of an earlier report stays beside the latest report's, each opening its page", async () => {
		const build = "01a3185c-5000-7000-8000-00000000000b";
		open(
			page(),
			story({
				state: "done",
				feature: { number: 10, title: "Habits" },
				owner_decisions: [
					{
						run_id: build,
						position: 1,
						question: "Should the count leave out closed habits?",
						chosen: "Count only the open habits",
						alternative: "Count every habit",
						why: "The closed ones are done",
						reviewer_view: null,
						answer: null,
					},
					...story().owner_decisions,
				],
			}),
		);
		const did = await screen.findByRole("article", {
			name: "What the agent did",
		});
		expect(did.textContent).toContain("2 for you · 1 more");
		expect(
			within(did)
				.getByRole("link", {
					name: "Should the count leave out closed habits?",
				})
				.getAttribute("href"),
		).toBe(`/devflow?item=decision/${PROJECT}/4/${build}/1`);
		expect(
			within(did)
				.getByRole("link", { name: "Does the empty state show on every list?" })
				.getAttribute("href"),
		).toBe(
			`/devflow?item=decision/${PROJECT}/4/01a3185c-5000-7000-8000-000000000001/0`,
		);
	});

	test("what is asked of him is said by the state, and a decision for him opens its page", async () => {
		open(
			page(),
			story(),
			list({
				cards: [
					{
						...waitingCard(),
						decisions: [
							{
								question: "Does the empty state show on every list?",
								chosen: "Show it on every list",
								alternative: "Only on habits",
								why: "The lists look the same",
							},
						],
					},
				],
			}),
		);
		const asked = await first();
		expect(labelOf(asked)).toBe("What is asked of you");
		expect(asked.textContent).toContain(
			"It passed its check and its review, and waits for you.",
		);
		expect(asked.textContent).toContain("Merging confirms the 1 decision");
		// Said once, beside Merge, not again above it.
		expect(asked.textContent?.split("Merging confirms").length).toBe(2);
		// A card on its own: its decisions are confirmed by merging it, on its
		// item.
		const did = screen.getByRole("article", { name: "What the agent did" });
		expect(
			within(did)
				.getByRole("link", { name: "Does the empty state show on every list?" })
				.getAttribute("href"),
		).toBe(`/devflow?item=card/${PROJECT}/4`);
		// The one it did not need him for is behind the count, and no link.
		expect(within(did).queryByText("Name it EmptyList")).toBeNull();
		cleanup();

		// A card of a feature: each on its own page under Needs you.
		open(
			page(),
			story({ state: "done", feature: { number: 10, title: "Habits" } }),
		);
		const feature = await screen.findByRole("article", {
			name: "What the agent did",
		});
		expect(
			within(feature)
				.getByRole("link", { name: "Does the empty state show on every list?" })
				.getAttribute("href"),
		).toBe(
			`/devflow?item=decision/${PROJECT}/4/01a3185c-5000-7000-8000-000000000001/0`,
		);
		cleanup();

		// A card on its own once merged: its decision issue's page under Needs
		// you while the issue is open, found by its pull request and its choice.
		const merged = story({ state: "done" });
		open(
			page(),
			merged,
			list({
				decisions: [
					decisionIssue({ card_number: 9 }),
					decisionIssue({ pull_request_number: 8 }),
					decisionIssue({
						id: "01a3185c-5000-7000-8000-0000000000e2",
						chosen: "  show it on every LIST ",
					}),
				],
			}),
		);
		const own = await screen.findByRole("article", {
			name: "What the agent did",
		});
		expect(
			within(own)
				.getByRole("link", { name: "Does the empty state show on every list?" })
				.getAttribute("href"),
		).toBe("/devflow?item=decision/01a3185c-5000-7000-8000-0000000000e2");
		cleanup();

		// Once its issue is closed it needs him no more, and the row is plain.
		open(page(), merged, list());
		const closed = await screen.findByRole("article", {
			name: "What the agent did",
		});
		expect(within(closed).queryByRole("link")).toBeNull();
		expect(
			within(closed).getByText("Does the empty state show on every list?"),
		).toBeTruthy();
		cleanup();

		const building = run({ id: "b2", result: null, finished_at: null });
		for (const [state, title, words] of [
			["building", "What is done now", "Building since 18 Nov 2026, 10:00."],
			["queued", "What it waits for", "Waiting for you to merge it."],
			["refused", "What is asked of you", "It is too thin to build."],
		] as const) {
			open(
				page(),
				story({
					state,
					runs: state === "building" ? [building, run()] : [run()],
				}),
				list({ refused_cards: [refusedCard()] }),
			);
			const one = await first();
			expect(labelOf(one)).toBe(title);
			expect(one.textContent).toContain(words);
			cleanup();
		}
	});
});
