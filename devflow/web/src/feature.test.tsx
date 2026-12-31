import {
	act,
	cleanup,
	fireEvent,
	render,
	screen,
	waitFor,
	within,
} from "@testing-library/react";
import { afterEach, describe, expect, test, vi } from "vitest";
import { ApiError } from "./api/client";
import { App } from "./app";
import type { FeatureApi, FeatureStory } from "./feature";
import { checkout } from "./feature";
import own from "./feature.module.css";
import type { FeatureMergeConfirmation } from "./feature-merge";
import { path } from "./menu.testing";
import { SENT_BACK, sentBack } from "./owner-actions";
import type { RunLogPage } from "./run-log";
import { cardPath, featureAt, featurePath } from "./sections";
import type { Status } from "./status";
import waitingStyles from "./waiting.module.css";
import waitingCss from "./waiting.module.css?raw";

const PROJECT = "11111111-1111-1111-1111-111111111111";
const BRANCH = "feature-38-feeding-plan-v2";
const COMMIT = `abc1234${"0".repeat(33)}`;
const RUN = "01a3185c-5000-7000-8000-000000000002";

function story(overrides: Partial<FeatureStory> = {}): FeatureStory {
	return {
		number: 38,
		repository: "Adamniels/Fodr",
		default_branch: "main",
		title: "Feeding plan, version 2",
		web_url: "https://github.com/Adamniels/Fodr/issues/38",
		state: "building",
		reason: null,
		ci_reruns: [],
		ci_failures: [],
		stopped_by_owner: false,
		branch: { name: BRANCH, commit: COMMIT },
		pull_request: null,
		fix_rounds: 0,
		rounds: [],
		merge: null,
		most_rounds: 3,
		cards: [
			{
				number: 39,
				title: "Plan model and its rules",
				web_url: "https://github.com/Adamniels/Fodr/issues/39",
				state: "done",
				reason: null,
				fix_rounds: 1,
				tokens: 24358,
				cache_reads: 512870,
				screenshots: {
					commit: COMMIT,
					groups: [{ name: "plan", images: ["plan-desktop", "plan-phone"] }],
					note: null,
				},
				decisions: [
					{
						run_id: RUN,
						position: 1,
						question: null,
						chosen: "Round amounts to `0.5 kg`",
						alternative: "0.1 kg, as the old plan showed",
						why: "A scale in a stable is not finer than that",
						reviewer_view: "Agrees.",
						answer: null,
					},
				],
				can_send_back: true,
				sent_back: null,
				pull_request: {
					number: 77,
					url: "https://github.com/Adamniels/Fodr/pull/77",
				},
			},
			{
				number: 40,
				title: "The plan page",
				web_url: "https://github.com/Adamniels/Fodr/issues/40",
				state: "building",
				reason: null,
				fix_rounds: 0,
				tokens: 0,
				cache_reads: 0,
				screenshots: null,
				decisions: [],
				can_send_back: false,
				sent_back: null,
				pull_request: null,
			},
		],
		runs: [],
		tokens: 0,
		cache_reads: 0,
		owner_steps: [],
		reviews: [],
		run_now: { outside_schedule: false, something_to_run: true, on: false },
		...overrides,
	};
}

function status(): Status {
	return {
		code_host: "fake",
		github: { state: "linked", login: "octo-owner" },
	};
}

/** The page at the feature's address, with `api`'s reads and answers. */
function open(api: Partial<FeatureApi> = {}) {
	window.history.pushState(null, "", featurePath(PROJECT, 38));
	const feature: FeatureApi = {
		loadFeature: vi.fn(() => Promise.resolve(story())),
		loadFeatureMerge: vi.fn(() => Promise.reject(new Error("not offered"))),
		mergeFeature: vi.fn(() => Promise.resolve()),
		sendBack: vi.fn(() => Promise.resolve()),
		sendBackCard: vi.fn(() => Promise.resolve()),
		askForCopy: vi.fn(() => Promise.resolve()),
		closeCopy: vi.fn(() => Promise.resolve()),
		giveMoreTime: vi.fn(() => Promise.resolve()),
		runFeatureAgain: vi.fn(() => Promise.resolve()),
		runNow: vi.fn(() => Promise.resolve()),
		backToSchedule: vi.fn(() => Promise.resolve()),
		copy: vi.fn(() => Promise.resolve()),
		loadRunLog: vi.fn(() => new Promise<RunLogPage>(() => {})),
		...api,
	};
	render(
		<App
			loadStatus={() => Promise.resolve(status())}
			waiting={{
				loadWaiting: () => new Promise(() => {}),
				refresh: () => Promise.resolve(),
			}}
			feature={feature}
		/>,
	);
	return feature;
}

// jsdom has HTMLDialogElement and its `open` attribute, but neither showModal
// nor close. These stand in for the browser's, as projects-link.test.tsx's do.
HTMLDialogElement.prototype.showModal ??= function (this: HTMLDialogElement) {
	this.open = true;
	this.querySelector("button")?.focus();
};
HTMLDialogElement.prototype.close ??= function (this: HTMLDialogElement) {
	if (!this.open) return;
	this.open = false;
	this.dispatchEvent(new Event("close"));
};

afterEach(cleanup);

/** Every review and round of the whole feature, opened in place in the
 * side column, once the feature is read. */
async function everyReviewAndRound(): Promise<HTMLElement> {
	const panel = await screen.findByRole("article", {
		name: "Reviews and rounds",
	});
	fireEvent.click(
		within(panel).getByRole("button", { name: "Read every review and round" }),
	);
	return within(panel).getByRole("list", { name: "Every review and round" });
}

/** The page's header, once the feature is read: its way back, its state and
 * caption, its title, its reason and its links. */
async function header(): Promise<HTMLElement> {
	const title = await screen.findByRole("heading", {
		level: 1,
		name: "Feeding plan, version 2",
	});
	const found = title.closest("header");
	if (found === null) throw new Error("the title is in the header");
	return found;
}

describe("a feature's page", () => {
	test("is under the Projects page, at its own address", () => {
		expect(featureAt(`/devflow/projects/${PROJECT}/features/38`)).toEqual({
			project: PROJECT,
			number: 38,
		});
		expect(featureAt(`/devflow/projects/${PROJECT}/features/38/`)?.number).toBe(
			38,
		);
		expect(
			featureAt(`/devflow/projects/${PROJECT}/features/0`),
		).toBeUndefined();
		expect(
			featureAt(`/devflow/projects/${PROJECT}/features/99999999999`),
		).toBeUndefined();
		expect(featureAt(`/devflow/projects/${PROJECT}/cards/38`)).toBeUndefined();
	});

	test("shows its state, decisions, branch, screenshots and cards", async () => {
		const api = open();

		expect(
			await screen.findByRole("heading", { name: "Feeding plan, version 2" }),
		).toBeTruthy();
		expect(api.loadFeature).toHaveBeenCalledWith(PROJECT, 38);
		expect(within(await header()).getByText("Building")).toBeTruthy();
		expect(screen.queryByRole("link", { name: /Pull request/ })).toBeNull();

		// The decision, its texts formatted as text, needing me.
		const wants = screen.getByRole("article", {
			name: "What the agents want you to know",
		});
		expect(within(wants).getByText("Needs you")).toBeTruthy();
		const decision = within(
			within(wants).getByRole("list", { name: "Decisions for you" }),
		).getByRole("listitem");
		expect(decision.textContent).toContain("#39 · Plan model and its rules");
		expect(decision.textContent).toContain("Round amounts to 0.5 kg");
		expect(within(decision).getByText("0.5 kg").tagName).toBe("CODE");
		// One row that opens its page under Needs you, where it is answered.
		expect(within(decision).getByRole("link").getAttribute("href")).toBe(
			`/devflow?item=decision/${PROJECT}/39/${RUN}/1`,
		);
		expect(within(decision).queryByRole("button")).toBeNull();

		// The branch with the command to check it out.
		const branch = screen.getByRole("region", { name: "Check out the branch" });
		expect(branch.textContent).toContain(checkout(BRANCH));
		expect(checkout(BRANCH)).toBe(
			`git fetch origin ${BRANCH} && git switch ${BRANCH}`,
		);
		expect(
			within(
				screen.getByRole("article", { name: "Issue, pull request and head" }),
			).getByText("abc1234"),
		).toBeTruthy();

		// The screenshots by card, read through the card's route.
		const shots = screen.getByRole("region", { name: "Screenshots of #39" });
		const image = within(shots).getAllByRole("img")[0];
		expect(image?.getAttribute("src")).toBe(
			`/devflow/api/projects/${PROJECT}/cards/39/screenshots/plan-desktop`,
		);
		expect(
			screen.queryByRole("region", { name: "Screenshots of #40" }),
		).toBeNull();

		// The cards in order, each title linked to its page.
		const rows = within(
			screen.getByRole("list", { name: "Cards of the feature" }),
		).getAllByRole("listitem");
		expect(rows).toHaveLength(2);
		const link = within(rows[0] as HTMLElement).getByRole("link", {
			name: "Plan model and its rules",
		});
		expect(link.getAttribute("href")).toBe(cardPath(PROJECT, 39));
		expect(rows[0]?.textContent).toContain("#39");
		expect(rows[1]?.textContent).toContain("#40The plan page");
	});

	test("Try it is beside the way to done, first in that column, on a feature that can be tried", async () => {
		const tryable = {
			offered: true,
			borrows: false,
			first: true,
			copy: null,
			waits_for: null,
			run: null,
			log_tail: [],
			other: null,
		};
		open({
			loadFeature: vi.fn(() => Promise.resolve(story({ try: tryable }))),
		});
		const tryIt = await screen.findByRole("article", { name: "Try it" });
		const column = tryIt.parentElement;
		expect(column?.firstElementChild).toBe(tryIt);
		expect(
			within(column as HTMLElement).getByRole("article", { name: "Cards" }),
		).toBeTruthy();
		// A secondary button, never the page's primary, and no step of the way.
		expect(
			within(tryIt).getByRole("button", { name: "Try it" }).className,
		).not.toMatch(/primary/);
		expect(
			within(screen.getByRole("list", { name: "The way to done" })).queryByText(
				"Try it",
			),
		).toBeNull();
		cleanup();

		// Merged, or with nothing on its branch, it is not offered.
		open({
			loadFeature: vi.fn(() =>
				Promise.resolve(story({ try: { ...tryable, offered: false } })),
			),
		});
		await screen.findByRole("article", { name: "Cards" });
		expect(screen.queryByRole("article", { name: "Try it" })).toBeNull();
	});

	test("copies the checkout command", async () => {
		const api = open();
		fireEvent.click(
			await screen.findByRole("button", { name: "Copy the command" }),
		);
		await waitFor(() =>
			expect(api.copy).toHaveBeenCalledWith(checkout(BRANCH)),
		);
		expect(await screen.findByRole("button", { name: "Copied" })).toBeTruthy();
	});

	test("a decision opens its page under Needs you, the one place it is answered", async () => {
		open();
		const wants = await screen.findByRole("article", {
			name: "What the agents want you to know",
		});
		expect(within(wants).queryAllByRole("button")).toHaveLength(0);

		fireEvent.click(within(wants).getByRole("link", { name: /Round amounts/ }));
		expect(window.location.pathname).toBe("/devflow");
		expect(new URLSearchParams(window.location.search).get("item")).toBe(
			`decision/${PROJECT}/39/${RUN}/1`,
		);
	});

	test("an answered decision shows its answer and asks nothing", async () => {
		const answered = story();
		const first = answered.cards[0];
		if (first?.decisions[0])
			first.decisions[0].answer = {
				answer: "fine",
				answered_at: "2026-11-20T09:30:00+00:00",
			};
		open({ loadFeature: () => Promise.resolve(answered) });

		const wants = await screen.findByRole("article", {
			name: "What the agents want you to know",
		});
		expect(within(wants).queryByRole("button")).toBeNull();
		expect(within(wants).queryByText("Needs you")).toBeNull();
		expect(within(wants).getByText("Kept")).toBeTruthy();
	});

	test("a feature before its branch, with a pull request, and without decisions", async () => {
		open({
			loadFeature: () =>
				Promise.resolve(
					story({
						branch: null,
						pull_request: {
							number: 52,
							url: "https://github.com/Adamniels/Fodr/pull/52",
						},
						cards: [],
					}),
				),
		});

		expect(
			await screen.findByText("Its branch is made when its first card starts."),
		).toBeTruthy();
		expect(
			screen
				.getByRole("link", { name: "Pull request #52" })
				.getAttribute("href"),
		).toBe("https://github.com/Adamniels/Fodr/pull/52");
		expect(
			screen.queryByRole("article", {
				name: "What the agents want you to know",
			}),
		).toBeNull();
		expect(
			screen.queryByRole("button", { name: "Copy the command" }),
		).toBeNull();
	});

	test("says each re-run of failed CI on its head among its own runs, by when it was asked for", async () => {
		// A run of its own, as the story answers it, started at the time given.
		const ownRun = (id: string, started: string) => ({
			id,
			kind: "conflict",
			worker: "fodr-worker",
			started_at: started,
			finished_at: started,
			duration_ms: 60000,
			result: "succeeded",
			reason: null,
			in_card: null,
			auth_method: null,
			tokens: null,
			cache_reads: null,
			check: null,
			head_commit: COMMIT,
			stderr_tail: null,
			has_log: false,
			log_pruned: false,
		});
		open({
			loadFeature: () =>
				Promise.resolve(
					story({
						// The story answers runs newest first and re-runs oldest first.
						runs: [
							ownRun(
								"01a3185c-5000-7000-8000-000000000011",
								"2026-11-20T10:30:00+00:00",
							),
							ownRun(
								"01a3185c-5000-7000-8000-000000000010",
								"2026-11-20T09:30:00+00:00",
							),
						],
						ci_reruns: [
							{
								commit: "1111111aaaaaaa",
								checks: ["ci-ok"],
								outcome: "failed",
								requested_at: "2026-11-20T09:00:00+00:00",
							},
							{
								commit: "2222222bbbbbbb",
								checks: ["ci-ok", "lint"],
								outcome: "not_run",
								requested_at: "2026-11-20T10:00:00+00:00",
							},
							{
								commit: "3333333ccccccc",
								checks: ["ci-ok"],
								outcome: "passed",
								requested_at: "2026-11-20T11:00:00+00:00",
							},
							{
								commit: "4444444ddddddd",
								checks: ["ci-ok"],
								outcome: "running",
								requested_at: "2026-11-20T12:00:00+00:00",
							},
						],
					}),
				),
		});

		const runs = await screen.findByRole("article", { name: "Its own runs" });
		// Newest first, each re-run between the runs by when it was asked for.
		expect(
			within(runs)
				.getAllByRole("term")
				.map((term) => term.textContent),
		).toEqual([
			"CI run again",
			"CI run again",
			"Conflict",
			"CI run again",
			"Conflict",
			"CI run again",
		]);
		expect(
			within(runs)
				.getAllByRole("definition")
				.map((value) => value.textContent)
				.filter((text) => text?.startsWith("CI failed")),
		).toEqual([
			"CI failed on ci-ok at 4444444; Dev flow is running its failed jobs again.",
			"CI failed on ci-ok at 3333333 and passed when Dev flow ran its failed jobs again: a check that fails only sometimes.",
			"CI failed on ci-ok, lint at 2222222; Dev flow could not run it again.",
			"CI failed on ci-ok at 1111111, and failed again when Dev flow ran its failed jobs again.",
		]);
	});

	test("shows its own runs, a conflict resolved among them", async () => {
		open({
			loadFeature: () =>
				Promise.resolve(
					story({
						state: "resolving",
						reason:
							"main conflicts with the feature's branch; an agent resolves it",
						runs: [
							{
								id: "01a3185c-5000-7000-8000-000000000009",
								kind: "conflict",
								worker: "fodr-worker",
								started_at: "2026-11-20T09:00:00+00:00",
								finished_at: "2026-11-20T09:12:00+00:00",
								duration_ms: 720000,
								result: "succeeded",
								reason: null,
								in_card: null,
								auth_method: "oauth_token",
								tokens: 3412,
								cache_reads: 51200,
								check: {
									exit_code: 0,
									output: "Tests: 40 passed",
									own_recipe: false,
									trial: null,
									failures: null,
								},
								head_commit: COMMIT,
								stderr_tail: null,
								has_log: false,
								log_pruned: false,
							},
							{
								id: "01a3185c-5000-7000-8000-000000000008",
								kind: "conflict",
								worker: "fodr-worker",
								started_at: "2026-11-20T08:40:00+00:00",
								finished_at: "2026-11-20T08:41:00+00:00",
								duration_ms: 60000,
								result: "failed_outside_card",
								reason: "Claude's API did not answer",
								in_card: false,
								auth_method: null,
								tokens: null,
								cache_reads: null,
								check: null,
								head_commit: null,
								stderr_tail: "",
								has_log: false,
								log_pruned: false,
							},
						],
					}),
				),
		});

		expect(
			within(await header()).getByText("Resolving a conflict"),
		).toBeTruthy();
		const runs = screen.getByRole("article", { name: "Its own runs" });
		expect(
			within(runs)
				.getAllByRole("term")
				.map((term) => term.textContent),
		).toEqual(["Conflict", "Conflict"]);
		// Each its result, how long it took and its tokens with their cache
		// reads beside; a failed one also why, and where its failure lay in a
		// feature's own words.
		expect(
			within(runs)
				.getAllByRole("definition")
				.map((value) => value.textContent),
		).toEqual([
			"Succeeded · 12 min 0 s · 3,412 tokens · 51,200 cache reads",
			"Failed · 1 min 0 s",
			"Claude's API did not answer It lay outside the job, so it runs again.",
		]);
	});

	test("opens the log of each of its own runs, or says it was kept 90 days", async () => {
		const own = (
			id: string,
			overrides: Partial<FeatureStory["runs"][number]>,
		) => ({
			id,
			kind: "feature_review",
			worker: "fodr-worker",
			started_at: "2026-11-20T09:00:00+00:00",
			finished_at: "2026-11-20T09:12:00+00:00",
			duration_ms: 720000,
			result: "succeeded",
			reason: null,
			in_card: null,
			auth_method: "oauth_token",
			tokens: 3412,
			cache_reads: 0,
			check: null,
			head_commit: COMMIT,
			stderr_tail: null,
			has_log: false,
			log_pruned: false,
			...overrides,
		});
		const kept = "01a3185c-5000-7000-8000-000000000009";
		const loadRunLog = vi.fn(() =>
			Promise.resolve({
				lines: [
					{
						seq: 1,
						at: "2026-11-20T09:00:00+00:00",
						kind: "text",
						text: "Reading the whole diff.",
					},
				],
				more: false,
			}),
		);
		open({
			loadRunLog,
			loadFeature: () =>
				Promise.resolve(
					story({
						runs: [
							own(kept, { has_log: true }),
							own("01a3185c-5000-7000-8000-000000000008", {
								started_at: "2026-11-20T08:00:00+00:00",
								log_pruned: true,
							}),
							own("01a3185c-5000-7000-8000-000000000007", {
								started_at: "2026-11-20T07:00:00+00:00",
							}),
						],
					}),
				),
		});

		const runs = await screen.findByRole("article", { name: "Its own runs" });
		expect(within(runs).getAllByRole("button", { name: "Log" })).toHaveLength(
			1,
		);
		expect(
			within(runs).getAllByText("Its log was kept for 90 days."),
		).toHaveLength(1);
		fireEvent.click(within(runs).getByRole("button", { name: "Log" }));
		const log = await within(runs).findByRole("log", {
			name: "Log of Review of the feature",
		});
		await within(log).findByText("Reading the whole diff.");
		expect(loadRunLog).toHaveBeenCalledWith(PROJECT, kept, 0);
		expect(
			within(runs).queryByRole("button", { name: "Show more" }),
		).toBeNull();
	});

	test("shows the review of the whole feature, and whether it covers the head", async () => {
		open({
			loadFeature: () =>
				Promise.resolve(
					story({
						state: "ready",
						pull_request: {
							number: 51,
							url: "https://github.com/Adamniels/Fodr/pull/51",
						},
						reviews: [
							{
								run_id: "019a0000-0000-7000-8000-0000000000f1",
								commit: COMMIT,
								verdict: "approve",
								summary: "The plan and its page fit together.",
								findings: [
									{
										blocking: false,
										file: "src/plan.ts",
										line: 12,
										what: "Two cards round the same amount",
										why: "One rule would do",
									},
								],
								for_owner: [],
								reviewed_at: "2026-11-20T09:00:00+00:00",
								posted: true,
								current: true,
							},
							{
								run_id: "019a0000-0000-7000-8000-0000000000f0",
								commit: "8".repeat(40),
								verdict: "changes",
								summary: "The page reads the plan twice.",
								findings: [],
								for_owner: [],
								reviewed_at: "2026-11-19T09:00:00+00:00",
								posted: true,
								current: false,
							},
						],
					}),
				),
		});

		const reviews = await everyReviewAndRound();
		// The reviews are the list's own items; each review's findings are a list
		// of their own inside it.
		const [latest, older] = Array.from(reviews.children) as [
			HTMLElement,
			HTMLElement,
		];
		expect(within(latest).getByText(COMMIT.slice(0, 7))).toBeTruthy();
		expect(within(latest).getByText("Approved")).toBeTruthy();
		expect(
			within(latest).getByText("For the pull request's head"),
		).toBeTruthy();
		expect(
			within(latest).getByText("The plan and its page fit together."),
		).toBeTruthy();
		expect(
			within(latest).getByText("Two cards round the same amount"),
		).toBeTruthy();
		expect(
			within(older).getByText("For an older commit, so it does not count"),
		).toBeTruthy();
		expect(screen.getByText("Ready for you")).toBeTruthy();
	});

	test("a feature not reviewed yet shows no review", async () => {
		open();

		const panel = await screen.findByRole("article", {
			name: "Reviews and rounds",
		});
		expect(
			within(panel).getByText("The whole feature has not been reviewed yet."),
		).toBeTruthy();
		expect(within(panel).queryByRole("list")).toBeNull();
		expect(within(panel).queryByRole("button")).toBeNull();
	});

	test("a feature with no run of its own shows no runs", async () => {
		open();
		await header();
		expect(screen.queryByRole("article", { name: "Its own runs" })).toBeNull();
	});

	test("a feature the caller does not have is not found", async () => {
		open({ loadFeature: () => Promise.resolve(null) });
		expect(await screen.findByText("There is no such feature")).toBeTruthy();
		expect(
			screen
				.getByRole("link", { name: "Go to the project" })
				.getAttribute("href"),
		).toBe(`/devflow/projects/${PROJECT}`);
	});

	test("sends the whole feature back with a comment while it waits for you", async () => {
		const waiting = story({
			state: "waiting_for_owner",
			reason: "Review rounds used up",
			pull_request: {
				number: 51,
				url: "https://github.com/Adamniels/Fodr/pull/51",
			},
		});
		const loadFeature = vi.fn(() => Promise.resolve(waiting));
		const sendBack = vi.fn(() => Promise.resolve());
		open({ loadFeature, sendBack });

		fireEvent.click(
			await screen.findByRole("button", {
				name: "Send the whole feature back",
			}),
		);
		fireEvent.change(
			screen.getByLabelText(
				"What should the developer change in the whole feature?",
			),
			{ target: { value: "Split the list in two." } },
		);
		fireEvent.click(screen.getByRole("button", { name: "Send" }));

		await waitFor(() =>
			expect(sendBack).toHaveBeenCalledWith(
				PROJECT,
				38,
				"Split the list in two.",
			),
		);
		// The page is read again, so it shows the feature being fixed.
		await waitFor(() => expect(loadFeature).toHaveBeenCalledTimes(2));
	});

	test("offers no send back while the feature is still being built", async () => {
		open();

		await screen.findByRole("heading", { name: "Feeding plan, version 2" });
		expect(
			screen.queryByRole("button", { name: "Send the whole feature back" }),
		).toBeNull();
	});

	test("shows each fix round of the whole feature", async () => {
		const asked = "019a0000-0000-7000-8000-0000000000f0";
		open({
			loadFeature: () =>
				Promise.resolve(
					story({
						state: "fixing",
						reason: "Round 1 of 3: the developer is fixing the feature",
						pull_request: {
							number: 51,
							url: "https://github.com/Adamniels/Fodr/pull/51",
						},
						fix_rounds: 1,
						reviews: [
							{
								run_id: asked,
								commit: "8".repeat(40),
								verdict: "changes",
								summary: "The page reads the plan twice.",
								findings: [
									{
										blocking: true,
										file: "src/plan.ts",
										line: 12,
										what: "Two cards read the plan",
										why: "One will drift",
									},
								],
								for_owner: [],
								reviewed_at: "2026-11-20T09:00:00+00:00",
								posted: true,
								current: true,
							},
						],
						rounds: [
							{
								run_id: "019a0000-0000-7000-8000-0000000000f2",
								round: 1,
								review_run_id: asked,
								comments: [],
								result: "succeeded",
								replies: [
									{
										to: "B1",
										about: "Two cards both read the sub-issues",
										answer: "Fixed: one reader.",
									},
								],
								fixed_commit: COMMIT,
								review_after_run_id: null,
							},
						],
					}),
				),
		});

		const rounds = await everyReviewAndRound();
		expect(screen.getByText("1 of 3 used")).toBeTruthy();
		const round = within(
			within(rounds).getByRole("listitem", { name: "Round 1 of 3" }),
		);
		expect(round.getByText("8888888")).toBeTruthy();
		expect(round.getByText("Fixed: one reader.")).toBeTruthy();
		expect(round.getByText(COMMIT.slice(0, 7))).toBeTruthy();
	});
});

describe("running a feature outside its schedule", () => {
	test("run now anyway shows outside the schedule and says it is on", async () => {
		const outside = story({
			run_now: { outside_schedule: true, something_to_run: true, on: false },
		});
		const feature = open({
			loadFeature: vi
				.fn<FeatureApi["loadFeature"]>()
				.mockResolvedValueOnce(outside)
				.mockResolvedValueOnce({
					...outside,
					run_now: { outside_schedule: true, something_to_run: true, on: true },
				})
				.mockResolvedValue(outside),
		});

		expect(
			await screen.findByText(
				"Runs this outside the schedule until it has nothing left to run.",
			),
		).toBeTruthy();
		const run = screen.getByRole("button", { name: "Run now anyway" });
		expect(run.className).toMatch(/secondary/);
		fireEvent.click(run);

		await waitFor(() =>
			expect(feature.runNow).toHaveBeenCalledWith(PROJECT, "features", 38),
		);
		expect(
			await screen.findByText(
				"Running outside the schedule, until it has nothing left to run",
			),
		).toBeTruthy();
		expect(screen.queryByRole("button", { name: "Run now anyway" })).toBeNull();

		// Back to the schedule takes it back, and the button returns.
		const back = screen.getByRole("button", { name: "Back to the schedule" });
		expect(back.className).toMatch(/ghost/);
		fireEvent.click(back);
		await waitFor(() =>
			expect(feature.backToSchedule).toHaveBeenCalledWith(
				PROJECT,
				"features",
				38,
			),
		);
		expect(
			await screen.findByRole("button", { name: "Run now anyway" }),
		).toBeTruthy();
	});

	test("inside the schedule, or with nothing left to run, offers nothing", async () => {
		open({
			loadFeature: vi
				.fn<FeatureApi["loadFeature"]>()
				.mockResolvedValueOnce(story())
				.mockResolvedValue(
					story({
						run_now: {
							outside_schedule: true,
							something_to_run: false,
							on: false,
						},
					}),
				),
		});
		expect(
			await screen.findByRole("heading", {
				level: 1,
				name: "Feeding plan, version 2",
			}),
		).toBeTruthy();
		expect(screen.queryByRole("button", { name: "Run now anyway" })).toBeNull();
		cleanup();

		open({
			loadFeature: () =>
				Promise.resolve(
					story({
						run_now: {
							outside_schedule: true,
							something_to_run: false,
							on: false,
						},
					}),
				),
		});
		expect(
			await screen.findByRole("heading", {
				level: 1,
				name: "Feeding plan, version 2",
			}),
		).toBeTruthy();
		expect(screen.queryByRole("button", { name: "Run now anyway" })).toBeNull();
		expect(
			screen.queryByText(
				"Running outside the schedule, until it has nothing left to run",
			),
		).toBeNull();
	});

	test("a refusal is shown in words", async () => {
		open({
			loadFeature: () =>
				Promise.resolve(
					story({
						run_now: {
							outside_schedule: true,
							something_to_run: true,
							on: false,
						},
					}),
				),
			runNow: () =>
				Promise.reject(
					new ApiError({
						status: 409,
						title: "This has nothing left to run",
						detail: "Every card of it, and it, wait for you or are done.",
					}),
				),
		});
		fireEvent.click(
			await screen.findByRole("button", { name: "Run now anyway" }),
		);
		expect((await screen.findByRole("alert")).textContent).toContain(
			"This has nothing left to run",
		);
	});
});

describe("a feature I stopped", () => {
	test("says so, and Run again releases it and reads it again", async () => {
		const stopped = story({
			state: "reviewing",
			reason: "Stopped by you",
			stopped_by_owner: true,
		});
		const feature = open({
			loadFeature: vi
				.fn<FeatureApi["loadFeature"]>()
				.mockResolvedValueOnce(stopped)
				.mockResolvedValue({
					...stopped,
					stopped_by_owner: false,
					reason: null,
				}),
		});

		expect(
			await screen.findByText(
				"Stopped by you. None of its jobs is handed out until you run it again.",
			),
		).toBeTruthy();
		const run = screen.getByRole("button", { name: "Run again" });
		expect(run.className).toMatch(/primary/);
		fireEvent.click(run);

		await waitFor(() =>
			expect(feature.runFeatureAgain).toHaveBeenCalledWith(PROJECT, 38),
		);
		expect(await screen.findByText("Running #38 again")).toBeTruthy();
		await waitFor(() =>
			expect(screen.queryByRole("button", { name: "Run again" })).toBeNull(),
		);
	});

	test("one not stopped by me shows its reason and no Run again", async () => {
		open({
			loadFeature: () =>
				Promise.resolve(
					story({ reason: "Waits for #40, earlier in the feature" }),
				),
		});

		expect(
			await screen.findByText("Waits for #40, earlier in the feature"),
		).toBeTruthy();
		expect(screen.queryByRole("button", { name: "Run again" })).toBeNull();
	});
});

describe("sending a card back", () => {
	afterEach(cleanup);

	test("sends a landed card back with my comment", async () => {
		const loadFeature = vi.fn(() => Promise.resolve(story()));
		const sendBackCard = vi.fn(() => Promise.resolve());
		open({ loadFeature, sendBackCard });

		fireEvent.click(
			await screen.findByRole("button", { name: "Send back #39" }),
		);
		fireEvent.change(
			screen.getByLabelText("What should the developer change?"),
			{ target: { value: "Round to 0.25 kg." } },
		);
		fireEvent.click(screen.getByRole("button", { name: "Send" }));

		await waitFor(() =>
			expect(sendBackCard).toHaveBeenCalledWith(
				PROJECT,
				39,
				"Round to 0.25 kg.",
			),
		);
		// The page is read again, so it shows the card queued.
		await waitFor(() => expect(loadFeature).toHaveBeenCalledTimes(2));
		expect(
			screen.queryByLabelText("What should the developer change?"),
		).toBeNull();
	});

	test("sending a card back from a feature's rows names its pull request", async () => {
		// Read again once sent, the card no longer offered: then the toast,
		// in the words Needs you and the board say it in, by the pull request
		// the card landed in, never the card's own number.
		const shown = story();
		const sent = story({
			cards: shown.cards.map((each) => ({ ...each, can_send_back: false })),
		});
		const loadFeature = vi
			.fn()
			.mockResolvedValueOnce(shown)
			.mockResolvedValue(sent);
		open({ loadFeature, sendBackCard: vi.fn(() => Promise.resolve()) });

		fireEvent.click(
			await screen.findByRole("button", { name: "Send back #39" }),
		);
		fireEvent.change(
			screen.getByLabelText("What should the developer change?"),
			{ target: { value: "Round to 0.25 kg." } },
		);
		fireEvent.click(screen.getByRole("button", { name: "Send" }));

		expect(
			await screen.findByText(sentBack(77), {}, { timeout: 3_000 }),
		).toBeTruthy();
		expect(sentBack(77)).toBe("Sent back #77");
		expect(screen.queryByText("Sent back #39")).toBeNull();
	});

	test("a card sent back without a pull request names no number", async () => {
		// Should a card offered for send back ever lack its pull request, the
		// toast says so plainly rather than naming the card as one.
		const shown = story();
		const bare = {
			...shown,
			cards: shown.cards.map((each) =>
				each.number === 39 ? { ...each, pull_request: null } : each,
			),
		};
		const loadFeature = vi
			.fn()
			.mockResolvedValueOnce(bare)
			.mockResolvedValue({
				...bare,
				cards: bare.cards.map((each) => ({ ...each, can_send_back: false })),
			});
		open({ loadFeature, sendBackCard: vi.fn(() => Promise.resolve()) });

		fireEvent.click(
			await screen.findByRole("button", { name: "Send back #39" }),
		);
		fireEvent.change(
			screen.getByLabelText("What should the developer change?"),
			{ target: { value: "Round to 0.25 kg." } },
		);
		fireEvent.click(screen.getByRole("button", { name: "Send" }));

		expect(
			await screen.findByText(SENT_BACK, {}, { timeout: 3_000 }),
		).toBeTruthy();
		expect(screen.queryByText("Sent back #39")).toBeNull();
	});

	test("offers it only on a card that can be sent back", async () => {
		open();

		await screen.findByRole("button", { name: "Send back #39" });
		expect(screen.queryByRole("button", { name: "Send back #40" })).toBeNull();
	});

	test("a refused send back says why and keeps my words", async () => {
		open({
			sendBackCard: () =>
				Promise.reject(
					new ApiError({
						status: 409,
						title: "This card cannot be sent back now",
						detail: null,
					}),
				),
		});
		fireEvent.click(
			await screen.findByRole("button", { name: "Send back #39" }),
		);
		const box = screen.getByLabelText("What should the developer change?");
		fireEvent.change(box, { target: { value: "Round to 0.25 kg." } });
		fireEvent.click(screen.getByRole("button", { name: "Send" }));

		expect((await screen.findByRole("alert")).textContent).toBe(
			"This card cannot be sent back now",
		);
		expect(
			(
				screen.getByLabelText(
					"What should the developer change?",
				) as HTMLTextAreaElement
			).value,
		).toBe("Round to 0.25 kg.");
	});

	test("a decision sent back says so", async () => {
		const sent = story();
		const first = sent.cards[0];
		if (first?.decisions[0])
			first.decisions[0].answer = {
				answer: "sent_back",
				answered_at: "2026-11-20T09:30:00+00:00",
			};
		open({ loadFeature: () => Promise.resolve(sent) });

		const wants = await screen.findByRole("article", {
			name: "What the agents want you to know",
		});
		expect(within(wants).getByText("Sent back")).toBeTruthy();
		expect(within(wants).queryByRole("button")).toBeNull();
	});

	test("shows a card I sent back with my words", async () => {
		const sent = story();
		const first = sent.cards[0];
		if (first) {
			first.state = "queued";
			first.can_send_back = false;
			first.sent_back = {
				times: 2,
				pull_request: {
					number: 44,
					url: "https://github.com/Adamniels/Fodr/pull/44",
				},
				comments: ["Round to 0.25 kg.\nAnd say so on the page."],
			};
		}
		open({ loadFeature: () => Promise.resolve(sent) });

		const list = await screen.findByRole("list", {
			name: "Cards of the feature",
		});
		const row = within(list).getAllByRole("listitem")[0] as HTMLElement;
		expect(row.textContent).toContain("#39Plan model and its rules");
		expect(row.textContent).toContain(
			"You sent it back 2 times, from pull request #44:",
		);
		expect(within(row).getByText(/^Round to 0.25 kg\./).textContent).toBe(
			"Round to 0.25 kg.\nAnd say so on the page.",
		);
		expect(screen.queryByRole("button", { name: "Send back #39" })).toBeNull();
	});
});

/** What merging the feature confirms, approved with nothing open unless
 * overridden. */
function confirmation(
	overrides: Partial<FeatureMergeConfirmation> = {},
): FeatureMergeConfirmation {
	return {
		number: 38,
		title: "Feeding plan, version 2",
		into: "main",
		pull_request: {
			number: 51,
			url: "https://github.com/Adamniels/Fodr/pull/51",
		},
		head_commit: COMMIT,
		review: "approved",
		open_findings: [],
		unanswered: 0,
		...overrides,
	};
}

/** A feature ready for the owner, offered for merging at COMMIT. */
function ready(): FeatureStory {
	return story({
		state: "ready",
		pull_request: {
			number: 51,
			url: "https://github.com/Adamniels/Fodr/pull/51",
		},
		merge: { into: "main", head_commit: COMMIT },
	});
}

describe("merging the feature", () => {
	test("is not offered when the feature is not offered for merging", async () => {
		open();
		await header();
		expect(screen.queryByRole("button", { name: /^Merge into/ })).toBeNull();
	});

	test("asks first, naming the pull request, its commit and what it confirms", async () => {
		const merged = story({ state: "merged", merge: null });
		const loadFeature = vi
			.fn<FeatureApi["loadFeature"]>()
			.mockResolvedValueOnce(ready())
			.mockResolvedValue(merged);
		const api = open({
			loadFeature,
			loadFeatureMerge: vi.fn(() =>
				Promise.resolve(confirmation({ unanswered: 2 })),
			),
		});

		const feature = within(
			await screen.findByRole("article", { name: "The way to done" }),
		);
		fireEvent.click(feature.getByRole("button", { name: "Merge into main" }));

		const dialog = within(
			await screen.findByRole("dialog", {
				name: "Merge feature #38 into main?",
			}),
		);
		expect(api.loadFeatureMerge).toHaveBeenCalledWith(PROJECT, 38);
		expect(dialog.getByText(/Pull request #51 at/)).toBeTruthy();
		expect(dialog.getByText("abc1234")).toBeTruthy();
		expect(dialog.getByText("The review approved this commit.")).toBeTruthy();
		expect(
			dialog.getByText("Merging confirms 2 decisions you have not answered."),
		).toBeTruthy();
		expect(dialog.queryByRole("list", { name: "Open findings" })).toBeNull();

		fireEvent.click(dialog.getByRole("button", { name: "Merge" }));

		await waitFor(() =>
			expect(api.mergeFeature).toHaveBeenCalledWith(PROJECT, 38, COMMIT),
		);
		expect(await screen.findByText("Merged feature #38")).toBeTruthy();
		// Read again: merged, and offered no more.
		expect(await screen.findByText("Merged")).toBeTruthy();
		expect(
			screen.queryByRole("button", { name: "Merge into main" }),
		).toBeNull();
	});

	test("says when the review asked for changes, and lists its open findings", async () => {
		open({
			loadFeature: () => Promise.resolve(ready()),
			loadFeatureMerge: () =>
				Promise.resolve(
					confirmation({
						review: "changes",
						open_findings: [
							{
								blocking: true,
								file: "src/plan.ts",
								line: 12,
								what: "Rounds twice",
								why: "The page rounds again",
							},
							{
								blocking: true,
								file: "src/page.tsx",
								line: 0,
								what: "**Shows** the old plan",
								why: "",
							},
						],
						unanswered: 1,
					}),
				),
		});

		fireEvent.click(
			await screen.findByRole("button", { name: "Merge into main" }),
		);
		const dialog = within(await screen.findByRole("dialog"));
		expect(
			dialog.getByText("The review asked for changes: 2 open findings"),
		).toBeTruthy();
		const listed = within(dialog.getByRole("list", { name: "Open findings" }));
		const [first, second] = listed.getAllByRole("listitem");
		expect(listed.getAllByRole("listitem")).toHaveLength(2);
		if (!first || !second) throw new Error("two findings");
		expect(within(first).getByText("src/plan.ts:12")).toBeTruthy();
		expect(within(first).getByText(/The page rounds again/)).toBeTruthy();
		expect(within(second).getByText("src/page.tsx")).toBeTruthy();
		// The reviewer's words are formatted as text, never markup of theirs.
		expect(within(second).getByText("Shows").tagName).toBe("STRONG");
		expect(
			dialog.getByText("Merging confirms 1 decision you have not answered."),
		).toBeTruthy();
	});

	test("says when the feature was not reviewed as a whole", async () => {
		open({
			loadFeature: () => Promise.resolve(ready()),
			loadFeatureMerge: () =>
				Promise.resolve(confirmation({ review: "not_reviewed" })),
		});

		fireEvent.click(
			await screen.findByRole("button", { name: "Merge into main" }),
		);
		const dialog = within(await screen.findByRole("dialog"));
		expect(dialog.getByText("Not reviewed as a whole")).toBeTruthy();
		expect(dialog.queryByText(/Merging confirms/)).toBeNull();
	});

	test("cancelled, nothing is merged", async () => {
		const api = open({
			loadFeature: () => Promise.resolve(ready()),
			loadFeatureMerge: () => Promise.resolve(confirmation()),
		});

		fireEvent.click(
			await screen.findByRole("button", { name: "Merge into main" }),
		);
		const dialog = await screen.findByRole("dialog");
		fireEvent.click(within(dialog).getByRole("button", { name: "Cancel" }));

		await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
		expect(api.mergeFeature).not.toHaveBeenCalled();
	});

	test("a refused merge is said on the page, and the feature read again", async () => {
		const loadFeature = vi.fn(() => Promise.resolve(ready()));
		open({
			loadFeature,
			loadFeatureMerge: () => Promise.resolve(confirmation()),
			mergeFeature: () =>
				Promise.reject(
					new ApiError({
						status: 409,
						title: "The pull request has changed since this was shown",
						detail: "It was read again. Look at it before you merge.",
					}),
				),
		});

		fireEvent.click(
			await screen.findByRole("button", { name: "Merge into main" }),
		);
		const dialog = within(await screen.findByRole("dialog"));
		fireEvent.click(dialog.getByRole("button", { name: "Merge" }));

		expect((await screen.findByRole("alert")).textContent).toBe(
			"The pull request has changed since this was shown. It was read again. Look at it before you merge.",
		);
		expect(loadFeature).toHaveBeenCalledTimes(2);
	});

	test("cannot be pressed without a usable GitHub link", async () => {
		window.history.pushState(null, "", featurePath(PROJECT, 38));
		render(
			<App
				loadStatus={() =>
					Promise.resolve<Status>({
						code_host: "fake",
						github: { state: "none", login: null },
					})
				}
				waiting={{
					loadWaiting: () => new Promise(() => {}),
					refresh: () => Promise.resolve(),
				}}
				feature={{
					loadFeature: () => Promise.resolve(ready()),
					loadFeatureMerge: () => Promise.resolve(confirmation()),
					mergeFeature: () => Promise.resolve(),
					sendBack: () => new Promise(() => {}),
					sendBackCard: () => new Promise(() => {}),
					askForCopy: () => Promise.resolve(),
					closeCopy: () => Promise.resolve(),
					giveMoreTime: () => Promise.resolve(),
					runFeatureAgain: () => new Promise(() => {}),
					runNow: () => Promise.resolve(),
					backToSchedule: () => Promise.resolve(),
					loadRunLog: () => new Promise(() => {}),
				}}
			/>,
		);

		const button = await screen.findByRole("button", {
			name: "Merge into main",
		});
		await waitFor(() => expect(button).toHaveProperty("disabled", true));
		const lineId = button.getAttribute("aria-describedby");
		expect(
			lineId === null ? null : document.getElementById(lineId),
		).toHaveProperty(
			"textContent",
			"Link GitHub on the Projects page to merge or comment as yourself.",
		);
		// Sending the feature back, beside the way to done rather than beside
		// the merge, says the same line under itself.
		const sendBack = screen.getByRole("button", {
			name: "Send the whole feature back",
		});
		expect(sendBack).toHaveProperty("disabled", true);
		const backLine = sendBack.getAttribute("aria-describedby");
		expect(backLine).not.toBe(lineId);
		expect(
			backLine === null ? null : document.getElementById(backLine),
		).toHaveProperty(
			"textContent",
			"Link GitHub on the Projects page to merge or comment as yourself.",
		);
	});

	test("a decision confirmed by merging says so", async () => {
		const merged = story({ state: "merged" });
		const decision = merged.cards[0]?.decisions[0];
		if (!decision) throw new Error("a decision");
		decision.answer = {
			answer: "merged",
			answered_at: "2026-11-20T09:30:00+00:00",
		};
		open({ loadFeature: () => Promise.resolve(merged) });

		const decisions = within(
			await screen.findByRole("list", { name: "Decisions for you" }),
		);
		expect(decisions.getByText("Confirmed by merging")).toBeTruthy();
		expect(
			screen.getByText(
				"The feature is merged, and its branch is no longer watched.",
			),
		).toBeTruthy();
	});

	test("a feature closed without merging says so", async () => {
		open({ loadFeature: () => Promise.resolve(story({ state: "closed" })) });

		expect(within(await header()).getByText("Closed")).toBeTruthy();
		expect(
			screen.getByText(
				/Its pull request was closed without merging, so the feature is not in main\./,
			),
		).toBeTruthy();
		expect(screen.queryByRole("button", { name: /^Merge into/ })).toBeNull();
	});
});

type Review = FeatureStory["reviews"][number];
type Run = FeatureStory["runs"][number];

/** A review of the whole feature, approving COMMIT and covering the head
 * unless overridden. */
function review(overrides: Partial<Review> = {}): Review {
	return {
		run_id: "019a0000-0000-7000-8000-0000000000f3",
		commit: COMMIT,
		verdict: "approve",
		summary: "The plan and its page fit together.",
		findings: [],
		for_owner: [],
		reviewed_at: "2026-11-21T09:40:00+00:00",
		posted: true,
		current: true,
		...overrides,
	};
}

/** A run of the feature's own, a review of it that succeeded unless
 * overridden. */
function run(overrides: Partial<Run> = {}): Run {
	return {
		id: "019a0000-0000-7000-8000-0000000000f3",
		kind: "feature_review",
		worker: "fodr-worker",
		started_at: "2026-11-21T09:35:00+00:00",
		finished_at: "2026-11-21T09:40:00+00:00",
		duration_ms: 291000,
		result: "succeeded",
		reason: null,
		in_card: null,
		auth_method: "oauth_token",
		tokens: 1230,
		cache_reads: 0,
		check: null,
		head_commit: COMMIT,
		stderr_tail: null,
		has_log: false,
		log_pruned: false,
		...overrides,
	};
}

/** Every card of the feature in, its decision still open unless answered. */
function allIn(overrides: Partial<FeatureStory> = {}): FeatureStory {
	const built = story(overrides);
	for (const card of built.cards) {
		card.state = "done";
		card.can_send_back = true;
	}
	return built;
}

/** The feature's decision answered. */
function answered(feature: FeatureStory): FeatureStory {
	const decision = feature.cards[0]?.decisions[0];
	if (decision)
		decision.answer = {
			answer: "fine",
			answered_at: "2026-11-20T09:30:00+00:00",
		};
	return feature;
}

/** Ready to merge, every card in and the whole feature approved. */
const offered = (overrides: Partial<FeatureStory> = {}) =>
	allIn({
		state: "ready",
		pull_request: {
			number: 51,
			url: "https://github.com/Adamniels/Fodr/pull/51",
		},
		merge: { into: "main", head_commit: COMMIT },
		reviews: [review()],
		...overrides,
	});

/** The way to done as the page draws it: each step's state, who has it
 * while it is current, and what it says. */
async function way(): Promise<{
	list: HTMLElement;
	steps: HTMLElement[];
	marks: [string | undefined, string | undefined, string][];
}> {
	const list = await screen.findByRole("list", { name: "The way to done" });
	const steps = within(list).getAllByRole("listitem");
	return {
		list,
		steps,
		marks: steps.map((step) => [
			step.dataset.state,
			step.dataset.holder,
			step.textContent ?? "",
		]),
	};
}

/** The current step. */
async function current(): Promise<HTMLElement> {
	const { steps } = await way();
	const found = steps.find((step) => step.dataset.state === "current");
	if (found === undefined) throw new Error("a step is current");
	return found;
}

describe("the way to done", () => {
	test("the way to done names each step and marks the current one", async () => {
		const cases: {
			name: string;
			feature: FeatureStory;
			steps: [string, string | undefined, string][];
			line: string;
		}[] = [
			{
				name: "being built",
				feature: story(),
				steps: [
					["current", "agent", "Built"],
					["to-come", undefined, "Checked and reviewed"],
					["to-come", undefined, "Your decisions"],
					["to-come", undefined, "Merge into main"],
				],
				line: "Being built. 1 of 2 cards are in. Building: #40 The plan page.",
			},
			{
				name: "being reviewed",
				feature: allIn({ state: "reviewing" }),
				steps: [
					["done", undefined, "Built"],
					["current", "agent", "Checked and reviewed"],
					["to-come", undefined, "Your decisions"],
					["to-come", undefined, "Merge into main"],
				],
				line: "Built, and being checked. CI has not passed on its head yet, and the whole feature is not reviewed yet.",
			},
			{
				name: "with open decisions",
				feature: offered(),
				steps: [
					["done", undefined, "Built"],
					["done", undefined, "Checked and reviewed"],
					["current", "you", "Your decisions"],
					["to-come", undefined, "Merge into main"],
				],
				line: "Built and approved. 1 decision is left before you can merge it.",
			},
			{
				name: "ready",
				feature: answered(offered()),
				steps: [
					["done", undefined, "Built"],
					["done", undefined, "Checked and reviewed"],
					["done", undefined, "Your decisions"],
					["current", "you", "Merge into main"],
				],
				line: "Built and approved. It is ready for you to merge into main.",
			},
			{
				name: "merged with a step left",
				feature: answered(
					allIn({
						state: "merged",
						reviews: [review()],
						owner_steps: [
							{ number: 77, title: "Tell the family", done: false },
						],
					}),
				),
				steps: [
					["done", undefined, "Built"],
					["done", undefined, "Checked and reviewed"],
					["done", undefined, "Your decisions"],
					["done", undefined, "Merge into main"],
					["current", "you", "Tell the family"],
				],
				line: "Merged into main. One step is left for you: Tell the family.",
			},
			{
				name: "done",
				feature: answered(
					allIn({
						state: "merged",
						reviews: [review()],
						owner_steps: [{ number: 77, title: "Tell the family", done: true }],
					}),
				),
				steps: [
					["done", undefined, "Built"],
					["done", undefined, "Checked and reviewed"],
					["done", undefined, "Your decisions"],
					["done", undefined, "Merge into main"],
					["done", undefined, "Tell the family"],
				],
				line: "Merged into main, and every step is done.",
			},
		];
		for (const each of cases) {
			open({ loadFeature: () => Promise.resolve(each.feature) });
			const { marks } = await way();
			expect(
				marks.map(([state, holder]) => [state, holder]),
				each.name,
			).toEqual(each.steps.map(([state, holder]) => [state, holder]));
			marks.forEach(([, , text], at) => {
				expect(text, each.name).toContain(each.steps[at]?.[2]);
			});
			// The header's line says what the current step is about.
			expect(
				within(await header()).getByText(each.line),
				each.name,
			).toBeTruthy();
			// The current step's aria and its status; the others say theirs.
			const now = (await way()).steps.filter(
				(step) => step.getAttribute("aria-current") === "step",
			);
			expect(now, each.name).toHaveLength(each.name === "done" ? 0 : 1);
			cleanup();
		}
	});

	test("says how many cards are in, CI and the review in one sentence, and how many decisions are left", async () => {
		open({
			loadFeature: () =>
				Promise.resolve(
					offered({
						reviews: [
							review({
								verdict: "changes",
								findings: [
									{
										blocking: true,
										file: "src/plan.ts",
										line: 3,
										what: "Rounds twice",
										why: "",
									},
								],
							}),
						],
					}),
				),
		});
		const { steps } = await way();
		expect(steps[0]?.textContent).toContain("2 of 2 cards are in");
		expect(steps[1]?.textContent).toContain(
			"CI passed, and the review asked for changes, 1 open finding.",
		);
		expect(steps[2]?.textContent).toContain("1 of 1 is left");
		expect(
			within(await header()).getByText(/^Built and checked\./),
		).toBeTruthy();
	});

	test("a feature past its building has Built done, saying nothing of a card left behind", async () => {
		open({ loadFeature: () => Promise.resolve(ready()) });
		const { steps } = await way();
		expect(steps[0]?.dataset.state).toBe("done");
		expect(steps[0]?.textContent).toContain("1 of 2 cards are in");
		expect(steps[0]?.textContent).not.toContain("#40");
	});

	test("leaves out Your decisions when there never was one", async () => {
		const none = offered();
		for (const card of none.cards) card.decisions = [];
		open({ loadFeature: () => Promise.resolve(none) });
		const { marks } = await way();
		expect(marks.map(([, , text]) => text)).not.toContainEqual(
			expect.stringContaining("Your decisions"),
		);
		expect(marks.map(([state]) => state)).toEqual(["done", "done", "current"]);
	});

	test("only the current step has a button", async () => {
		// Open decisions: "Answer the next one", the primary, to the first open
		// decision's page.
		open({ loadFeature: () => Promise.resolve(answered(offered())) });
		const merging = await current();
		const { steps } = await way();
		for (const step of steps.filter((each) => each !== merging))
			expect(within(step).queryAllByRole("button")).toEqual([]);
		const merge = within(merging).getByRole("button", {
			name: "Merge into main",
		});
		expect(merge.className).toMatch(/primary/);
		expect(within(merging).getAllByRole("button")).toEqual([merge]);
		cleanup();

		// A step of the owner's after the merge: "Show me how", to its page.
		open({
			loadFeature: () =>
				Promise.resolve(
					answered(
						allIn({
							state: "merged",
							owner_steps: [
								{ number: 77, title: "Tell the family", done: false },
							],
						}),
					),
				),
		});
		const step = await current();
		for (const each of (await way()).steps.filter((one) => one !== step))
			expect(within(each).queryAllByRole("button")).toEqual([]);
		fireEvent.click(within(step).getByRole("button", { name: "Show me how" }));
		expect(window.location.pathname).toBe("/devflow");
		expect(new URLSearchParams(window.location.search).get("item")).toBe(
			`step/${PROJECT}/77`,
		);
	});

	test("with decisions open, Answer the next one is the primary and the merge a secondary beside what it confirms", async () => {
		open({ loadFeature: () => Promise.resolve(offered()) });
		const decisions = await current();
		const answer = within(decisions).getByRole("button", {
			name: "Answer the next one",
		});
		expect(answer.className).toMatch(/primary/);
		expect(
			screen
				.getAllByRole("button")
				.filter((button) => /primary/.test(button.className)),
		).toEqual([answer]);
		const { steps } = await way();
		const mergeStep = steps[3] as HTMLElement;
		const merge = within(mergeStep).getByRole("button", {
			name: "Merge into main",
		});
		expect(merge.className).toMatch(/secondary/);
		expect(
			within(mergeStep).getByText(
				"Merging confirms 1 decision you have not answered.",
			),
		).toBeTruthy();

		fireEvent.click(answer);
		expect(window.location.pathname).toBe("/devflow");
		expect(new URLSearchParams(window.location.search).get("item")).toBe(
			`decision/${PROJECT}/39/${RUN}/1`,
		);
	});

	test("a feature that waits for an agent has no button", async () => {
		for (const feature of [
			story(),
			allIn({ state: "reviewing" }),
			allIn({ state: "fixing" }),
		]) {
			open({ loadFeature: () => Promise.resolve(feature) });
			const step = await current();
			expect(step.dataset.holder).toBe("agent");
			expect(
				within(step).getByText(/^(Building|Reviewing|Fixing)$/),
			).toBeTruthy();
			expect(within((await way()).list).queryAllByRole("button")).toEqual([]);
			cleanup();
		}
	});

	test("a failed CI or a stopped card shows on its step", async () => {
		// CI that failed for good on the head: on "Checked and reviewed", in
		// the danger colours, with why in words and the item that acts on it.
		open({
			loadFeature: () =>
				Promise.resolve(
					allIn({
						state: "waiting_for_owner",
						reason: "CI failed on its head",
						ci_failures: [
							{
								commit: COMMIT,
								read_at: "2026-11-21T09:00:00+00:00",
								current: true,
								jobs: [
									{
										name: "web",
										url: null,
										lines: "src/plan.ts: Expected 0.5\n",
										recognised: true,
										answer: null,
									},
								],
							},
						],
					}),
				),
		});
		let step = await current();
		expect(step.textContent).toContain("Checked and reviewed");
		expect(step.dataset.holder).toBe("stopped");
		expect(within(step).getByText("CI failed")).toBeTruthy();
		expect(
			within(step).getByRole("region", { name: "Why CI failed" }).textContent,
		).toContain("src/plan.ts: Expected 0.5");
		expect(
			within(step)
				.getByRole("link", { name: "Open it under Needs you" })
				.getAttribute("href"),
		).toBe(`/devflow?item=feature/${PROJECT}/38`);
		expect(
			within(await header()).getByText("Built, but CI failed on its head."),
		).toBeTruthy();
		cleanup();

		// A stopped card: on "Built", with its reason and its item.
		const stopped = story();
		const second = stopped.cards[1];
		if (second) {
			second.state = "stopped";
			second.reason = "The worker ran out of time";
		}
		open({ loadFeature: () => Promise.resolve(stopped) });
		step = await current();
		expect(step.textContent).toContain("Built");
		expect(step.dataset.holder).toBe("stopped");
		expect(step.textContent).toContain(
			"#40 The plan page stopped: The worker ran out of time",
		);
		expect(
			within(step).getByRole("link", { name: "Open #40" }).getAttribute("href"),
		).toBe(`/devflow?item=card/${PROJECT}/40`);
	});

	test("a held card holds Built back without asking for the owner", async () => {
		// A held card is no item under Needs you, so the way says it is held
		// and neither says "Needs you" nor links to an item that is not there.
		const held = story();
		const second = held.cards[1];
		if (second) {
			second.state = "held";
			second.reason = "It carries the label devflow-hold";
		}
		open({ loadFeature: () => Promise.resolve(held) });
		const step = await current();
		expect(step.textContent).toContain("Built");
		expect(step.dataset.holder).toBe("agent");
		expect(step.textContent).toContain(
			"#40 The plan page is held: It carries the label devflow-hold",
		);
		expect(within(step).getByText("Held")).toBeTruthy();
		expect(within(step).queryByText("Needs you")).toBeNull();
		expect(within(step).queryAllByRole("link")).toEqual([]);
		expect(within(step).queryAllByRole("button")).toEqual([]);
	});

	test("an owner's step between the cards is current on Built, with Show me how", async () => {
		const between = story();
		const second = between.cards[1];
		if (second) second.state = "owner_step";
		open({ loadFeature: () => Promise.resolve(between) });
		const step = await current();
		expect(step.dataset.holder).toBe("you");
		expect(step.textContent).toContain(
			"#40 The plan page is your step before the next card.",
		);
		fireEvent.click(within(step).getByRole("button", { name: "Show me how" }));
		expect(window.location.pathname).toBe("/devflow");
		expect(new URLSearchParams(window.location.search).get("item")).toBe(
			`step/${PROJECT}/40`,
		);
	});

	test("the technical details are folded and hold what the page had", async () => {
		open({
			loadFeature: () =>
				Promise.resolve(
					offered({
						tokens: 2307,
						cache_reads: 90000,
						runs: [run()],
						rounds: [],
						ci_failures: [
							{
								commit: `def5678${"0".repeat(33)}`,
								read_at: "2026-11-20T09:00:00+00:00",
								current: false,
								jobs: [
									{
										name: "web",
										url: null,
										lines: "an older failure\n",
										recognised: true,
										answer: null,
									},
								],
							},
						],
					}),
				),
		});
		await way();
		const fold = screen
			.getByText("Technical details")
			.closest("details") as HTMLDetailsElement;
		expect(fold.open).toBe(false);
		const details = within(fold);
		// The issue and the pull request, the head, and the tokens.
		expect(
			details.getByRole("link", { name: "Issue #38" }).getAttribute("href"),
		).toBe("https://github.com/Adamniels/Fodr/issues/38");
		expect(
			details
				.getByRole("link", { name: "Pull request #51" })
				.getAttribute("href"),
		).toBe("https://github.com/Adamniels/Fodr/pull/51");
		expect(
			within(
				details.getByRole("article", { name: "Issue, pull request and head" }),
			).getByText("abc1234"),
		).toBeTruthy();
		expect(details.getByText("2,307 tokens · 90,000 cache reads")).toBeTruthy();
		// The branch with its command, the reviews and rounds, its own runs
		// with their logs, and why CI failed on an older head.
		expect(
			details.getByRole("region", { name: "Check out the branch" }).textContent,
		).toContain(checkout(BRANCH));
		expect(
			details.getByRole("article", { name: "Reviews and rounds" }),
		).toBeTruthy();
		const runs = details.getByRole("article", { name: "Its own runs" });
		expect(within(runs).getByText("Review of the feature")).toBeTruthy();
		expect(
			within(runs).getByRole("button", { name: "Show why CI failed" }),
		).toBeTruthy();
		// None of it stands outside the fold.
		const outside = (name: string) =>
			screen
				.queryAllByRole("article", { name })
				.filter((panel) => !fold.contains(panel));
		expect(outside("The branch")).toEqual([]);
		expect(outside("Reviews and rounds")).toEqual([]);
		expect(outside("Its own runs")).toEqual([]);
	});

	test("beside the way to done: the cards, the decisions, the pictures, and Send the whole feature back, a ghost, last", async () => {
		open({
			loadFeature: () =>
				Promise.resolve({
					...offered(),
					reason: "Every card has landed, and the review approved it.",
				}),
		});
		const header = (
			await screen.findByRole("heading", {
				level: 1,
				name: "Feeding plan, version 2",
			})
		).closest("header") as HTMLElement;
		expect(within(header).getByText("Ready for you")).toBeTruthy();
		expect(path()).toEqual([
			["Projects", "/devflow/projects"],
			["Fodr", `/devflow/projects/${PROJECT}`],
			["Feeding plan, version 2", null],
		]);
		const reason = screen.getByText(
			"Every card has landed, and the review approved it.",
		);
		expect(
			header.compareDocumentPosition(reason) & Node.DOCUMENT_POSITION_FOLLOWING,
		).toBeTruthy();

		const wayPanel = screen.getByRole("article", { name: "The way to done" });
		const cards = screen.getByRole("article", { name: "Cards" });
		const wants = screen.getByRole("article", {
			name: "What the agents want you to know",
		});
		const shots = screen.getByRole("article", { name: "Screenshots" });
		const back = screen.getByRole("button", {
			name: "Send the whole feature back",
		});
		expect(back.className).toMatch(/ghost/);
		const order = [wayPanel, cards, wants, shots, back];
		order.slice(1).forEach((each, at) => {
			expect(
				(order[at] as HTMLElement).compareDocumentPosition(each) &
					Node.DOCUMENT_POSITION_FOLLOWING,
			).toBeTruthy();
		});
		// Nothing the page shows comes after it but the fold.
		expect(
			(back.compareDocumentPosition(screen.getByText("Technical details")) &
				Node.DOCUMENT_POSITION_FOLLOWING) >
				0,
		).toBe(true);
	});
});

describe("the decisions, the cards and the side column", () => {
	test("an open decision is an inset row with its card, what heads it and Decide, opening its page; an answered one is a plain row with its answer", async () => {
		const both = story();
		both.cards.push({
			number: 41,
			title: "Merging a plan",
			web_url: "https://github.com/Adamniels/Fodr/issues/41",
			state: "done",
			reason: null,
			fix_rounds: 0,
			tokens: 910,
			cache_reads: 0,
			screenshots: null,
			decisions: [
				{
					run_id: "01a3185c-5000-7000-8000-000000000041",
					position: 0,
					question: null,
					chosen: "Refuse the merge when the head moved",
					alternative: "Merge the newer head",
					why: "Nothing unseen is merged",
					reviewer_view: null,
					answer: {
						answer: "fine",
						answered_at: "2026-11-21T10:12:00+00:00",
					},
				},
			],
			can_send_back: true,
			sent_back: null,
			pull_request: {
				number: 81,
				url: "https://github.com/Adamniels/Fodr/pull/81",
			},
		});
		open({ loadFeature: () => Promise.resolve(both) });

		const wants = await screen.findByRole("article", {
			name: "What the agents want you to know",
		});
		expect(within(wants).getByText("Needs you")).toBeTruthy();
		expect(within(wants).getByText("1 open · 1 answered")).toBeTruthy();
		const [waiting, answered] = within(
			within(wants).getByRole("list", { name: "Decisions for you" }),
		).getAllByRole("listitem") as [HTMLElement, HTMLElement];

		// The open one: an inset row that opens its page, its card in mono,
		// what heads it, and Decide; what was chosen against and why are on its
		// page, with the answers.
		const row = within(waiting).getByRole("link");
		expect(row.classList.contains(own.decision as string)).toBe(true);
		expect(row.getAttribute("href")).toBe(
			`/devflow?item=decision/${PROJECT}/39/${RUN}/1`,
		);
		const card = within(waiting).getByText("#39 · Plan model and its rules");
		expect(card.classList.contains(own.cardLine as string)).toBe(true);
		const chosen = within(waiting).getByText(/^Round amounts to/);
		expect(chosen.classList.contains(own.chosen as string)).toBe(true);
		expect(within(chosen).getByText("0.5 kg").tagName).toBe("CODE");
		expect(within(waiting).getByText("Decide")).toBeTruthy();
		expect(waiting.textContent).not.toContain("Instead of");
		expect(within(wants).queryAllByRole("button")).toHaveLength(0);

		// The answered one: a plain row, its answer as a status label and
		// when, which opens its page too.
		const done = within(answered).getByRole("link");
		expect(done.classList.contains(own.answered as string)).toBe(true);
		expect(done.getAttribute("href")).toBe(
			`/devflow?item=decision/${PROJECT}/41/01a3185c-5000-7000-8000-000000000041/0`,
		);
		expect(answered.textContent).toContain("#41 · Merging a plan");
		expect(answered.textContent).toContain(
			"Refuse the merge when the head moved",
		);
		expect(within(answered).getByText("Kept")).toBeTruthy();
		expect(within(answered).getByText(/^answered/)).toBeTruthy();
	});

	/** The decision of the first card, open, and a second, answered. */
	function twoDecisions(question: string | null): FeatureStory {
		const both = story();
		const first = both.cards[0]?.decisions[0];
		if (!first) throw new Error("a decision");
		first.question = question;
		first.answer = null;
		both.cards[0]?.decisions.push({
			...first,
			position: 2,
			answer: { answer: "fine", answered_at: "2026-11-21T10:12:00+00:00" },
		});
		return both;
	}

	async function decisionItems(): Promise<[HTMLElement, HTMLElement]> {
		const wants = await screen.findByRole("article", {
			name: "What the agents want you to know",
		});
		return within(
			within(wants).getByRole("list", { name: "Decisions for you" }),
		).getAllByRole("listitem") as [HTMLElement, HTMLElement];
	}

	test("a decision is headed by its question", async () => {
		open({
			loadFeature: () =>
				Promise.resolve(
					twoDecisions("How finely should a plan round its amounts?"),
				),
		});
		const [waiting, answered] = await decisionItems();

		// The question in body large where what was chosen stood; what was
		// chosen is on its page.
		const heading = within(waiting).getByText(
			"How finely should a plan round its amounts?",
		);
		expect(heading.classList.contains(own.chosen as string)).toBe(true);
		expect(waiting.textContent).not.toContain("Round amounts to");
		expect(
			within(waiting).getByRole("link", {
				name: /How finely should a plan round its amounts\?/,
			}),
		).toBeTruthy();
		// An answered one is one line, headed by the question too.
		expect(answered.textContent).toContain(
			"How finely should a plan round its amounts?",
		);
		expect(answered.textContent).not.toContain("Round amounts to");
	});

	test("a decision without a question is headed by what was chosen", async () => {
		open({ loadFeature: () => Promise.resolve(twoDecisions(null)) });
		const [waiting, answered] = await decisionItems();

		// From a report stored before decisions had a question: what was chosen
		// heads it, as before.
		const heading = within(waiting).getByText(/^Round amounts to/);
		expect(heading.classList.contains(own.chosen as string)).toBe(true);
		expect(waiting.textContent).not.toContain("Chosen:");
		expect(answered.textContent).toContain("Round amounts to 0.5 kg");
	});

	test("the cards are in order with a steps bar, Landed and Send back on each that can be sent back", async () => {
		const sent = story();
		sent.cards.push({
			number: 42,
			title: "The plan's history",
			web_url: "https://github.com/Adamniels/Fodr/issues/42",
			state: "queued",
			reason: null,
			fix_rounds: 0,
			tokens: 0,
			cache_reads: 0,
			screenshots: null,
			decisions: [],
			can_send_back: false,
			sent_back: {
				times: 1,
				pull_request: {
					number: 44,
					url: "https://github.com/Adamniels/Fodr/pull/44",
				},
				comments: ["Keep the history's log on the run."],
			},
			pull_request: null,
		});
		const sendBackCard = vi.fn(() => Promise.resolve());
		open({ loadFeature: () => Promise.resolve(sent), sendBackCard });

		const cards = await screen.findByRole("article", { name: "Cards" });
		expect(within(cards).getByText("1 of 3 landed")).toBeTruthy();
		expect(
			within(cards).getByRole("img", { name: "Cards: 1 of 3 landed" }),
		).toBeTruthy();
		const rows = within(
			within(cards).getByRole("list", { name: "Cards of the feature" }),
		).getAllByRole("listitem") as [HTMLElement, HTMLElement, HTMLElement];
		expect(rows).toHaveLength(3);

		// The landed card: its number, its title linked to its page, its open
		// decision as a badge, Landed, and Send back as a ghost.
		const [landed, building, queued] = rows;
		expect(within(landed).getByText("#39")).toBeTruthy();
		expect(
			within(landed)
				.getByRole("link", { name: "Plan model and its rules" })
				.getAttribute("href"),
		).toBe(cardPath(PROJECT, 39));
		expect(within(landed).getByText("1 decision")).toBeTruthy();
		expect(within(landed).getByText("Landed")).toBeTruthy();
		const sendBack = within(landed).getByRole("button", {
			name: "Send back #39",
		});
		expect(sendBack.textContent).toBe("Send back");
		expect(sendBack.className).toMatch(/ghost/);

		// One still building, and one sent back, showing what I wrote under
		// its row; neither can be sent back.
		expect(within(building).getByText("Building")).toBeTruthy();
		expect(within(building).queryByRole("button")).toBeNull();
		expect(within(queued).queryByRole("button")).toBeNull();
		const said = within(queued).getByText("Keep the history's log on the run.");
		expect(said.classList.contains(own.said as string)).toBe(true);
		expect(queued.textContent).toContain(
			"You sent it back once, from pull request #44:",
		);

		// Send back opens the comment box under its row.
		fireEvent.click(sendBack);
		fireEvent.change(
			within(landed).getByLabelText("What should the developer change?"),
			{ target: { value: "Round to 0.25 kg." } },
		);
		fireEvent.click(within(landed).getByRole("button", { name: "Send" }));
		await waitFor(() =>
			expect(sendBackCard).toHaveBeenCalledWith(
				PROJECT,
				39,
				"Round to 0.25 kg.",
			),
		);

		// The screenshots by card, under the cards.
		const shots = screen.getByRole("article", { name: "Screenshots" });
		expect(within(shots).getByText("1 card with pictures")).toBeTruthy();
		expect(cards.compareDocumentPosition(shots)).toBe(
			Node.DOCUMENT_POSITION_FOLLOWING,
		);
	});

	test("the side column shows the branch with its command, the fix rounds and the reviews", async () => {
		const asked = "019a0000-0000-7000-8000-0000000000f0";
		const fix = "019a0000-0000-7000-8000-0000000000f2";
		const api = open({
			loadFeature: () =>
				Promise.resolve({
					...ready(),
					fix_rounds: 1,
					reviews: [
						review(),
						review({
							run_id: asked,
							commit: "5".repeat(40),
							verdict: "changes",
							summary: "The page reads the plan twice.",
							findings: [
								{
									blocking: true,
									file: "src/plan.ts",
									line: 12,
									what: "Two cards read the plan",
									why: "One will drift",
								},
							],
							reviewed_at: "2026-11-21T09:05:00+00:00",
							current: false,
						}),
						review({
							run_id: "019a0000-0000-7000-8000-0000000000ef",
							commit: "4".repeat(40),
							verdict: "changes",
							summary: "The first look.",
							reviewed_at: "2026-11-21T08:00:00+00:00",
							current: false,
						}),
					],
					rounds: [
						{
							run_id: fix,
							round: 1,
							review_run_id: asked,
							comments: [],
							result: "succeeded",
							replies: [
								{
									to: "B1",
									about: "Two cards both read the sub-issues",
									answer: "One reader.",
								},
							],
							fixed_commit: COMMIT,
							review_after_run_id: "019a0000-0000-7000-8000-0000000000f3",
						},
					],
					runs: [
						run(),
						run({
							id: fix,
							kind: "feature_fix",
							started_at: "2026-11-21T09:15:00+00:00",
							duration_ms: 420000,
						}),
						run({
							id: "019a0000-0000-7000-8000-0000000000f9",
							kind: "conflict",
							started_at: "2026-11-21T08:30:00+00:00",
							duration_ms: 124000,
						}),
					],
				}),
		});

		// The branch, when it is watched, and the command to check it out.
		const branch = await screen.findByRole("article", { name: "The branch" });
		expect(within(branch).getByText(BRANCH)).toBeTruthy();
		expect(
			within(branch).getByText(
				"Watched while the feature is open. Check it out to try it yourself:",
			),
		).toBeTruthy();
		expect(
			within(branch).getByRole("region", { name: "Check out the branch" })
				.textContent,
		).toContain(checkout(BRANCH));
		fireEvent.click(
			within(branch).getByRole("button", { name: "Copy the command" }),
		);
		await waitFor(() =>
			expect(api.copy).toHaveBeenCalledWith(checkout(BRANCH)),
		);

		// Reviews and rounds: the fix rounds as steps, and the newest three of
		// the reviews and rounds, newest first.
		const reviews = screen.getByRole("article", { name: "Reviews and rounds" });
		expect(within(reviews).getByText("1 of 3 used")).toBeTruthy();
		expect(
			within(reviews).getByRole("img", { name: "Fix rounds: 1 of 3 used" }),
		).toBeTruthy();
		const latest = within(
			within(reviews).getByRole("list", {
				name: "The latest reviews and rounds",
			}),
		).getAllByRole("listitem");
		expect(latest).toHaveLength(3);
		expect(latest[0]?.textContent).toContain("Review of abc1234");
		expect(latest[0]?.textContent).toContain("Approved");
		expect(latest[0]?.textContent).toContain("covers the head");
		expect(latest[1]?.textContent).toContain("Round 1 of 3");
		expect(latest[1]?.textContent).toContain("Succeeded");
		expect(latest[1]?.textContent).toContain("left abc1234");
		expect(latest[2]?.textContent).toContain("Review of 5555555");
		expect(latest[2]?.textContent).toContain("Changes asked for");
		expect(latest[2]?.textContent).toContain("1 finding, older commit");
		expect(reviews.textContent).not.toContain("4444444");

		// Read every review and round opens them all in place, each in full.
		const every = within(reviews).getByRole("button", {
			name: "Read every review and round",
		});
		expect(every.getAttribute("aria-expanded")).toBe("false");
		fireEvent.click(every);
		expect(every.getAttribute("aria-expanded")).toBe("true");
		const all = within(reviews).getByRole("list", {
			name: "Every review and round",
		});
		expect(all.children).toHaveLength(4);
		expect(all.textContent).toContain("4444444");
		expect(all.textContent).toContain("The first look.");
		expect(all.textContent).toContain("One reader.");

		// Its own runs, each a label and a value.
		const runs = screen.getByRole("article", { name: "Its own runs" });
		expect(
			within(runs)
				.getAllByRole("term")
				.map((term) => term.textContent),
		).toEqual(["Review of the feature", "Fix of the feature", "Conflict"]);
		expect(
			within(runs)
				.getAllByRole("definition")
				.map((value) => value.textContent),
		).toEqual([
			"Succeeded · 4 min 51 s · 1,230 tokens · 0 cache reads",
			"Succeeded · 7 min 0 s · 1,230 tokens · 0 cache reads",
			"Succeeded · 2 min 4 s · 1,230 tokens · 0 cache reads",
		]);

		// The side column follows the cards, so it stacks under them on phone.
		const cards = screen.getByRole("article", { name: "Cards" });
		expect(cards.compareDocumentPosition(branch)).toBe(
			Node.DOCUMENT_POSITION_FOLLOWING,
		);
	});
});

describe("merging and sending back say what they do until the page shows it", () => {
	/** A request held until the test answers it. */
	function held() {
		let answer = () => {};
		const promise = new Promise<void>((resolve) => {
			answer = resolve;
		});
		return { promise, answer };
	}

	/** The feature as read: `first` until `show` is given another. */
	function reads(first: FeatureStory) {
		let answer = first;
		const loadFeature = vi.fn(() => Promise.resolve(answer));
		return {
			loadFeature,
			show: (next: FeatureStory) => {
				answer = next;
			},
		};
	}

	const READ = { timeout: 3_000 };

	const pressable = (button: HTMLElement) =>
		!(button as HTMLButtonElement).disabled &&
		button.getAttribute("aria-disabled") !== "true";

	test("a feature's merge is locked until the page shows it merged", async () => {
		const merging = held();
		const { loadFeature, show } = reads(ready());
		const api = open({
			loadFeature,
			loadFeatureMerge: () => Promise.resolve(confirmation()),
			mergeFeature: vi.fn(() => merging.promise),
		});

		const panel = within(
			await screen.findByRole("article", { name: "The way to done" }),
		);
		fireEvent.click(panel.getByRole("button", { name: "Merge into main" }));
		const dialog = await screen.findByRole("dialog", {
			name: "Merge feature #38 into main?",
		});
		fireEvent.click(within(dialog).getByRole("button", { name: "Merge" }));

		// "Merging…" in the dialog, which Cancel and Escape do not close; the
		// whole feature's send back is locked meanwhile.
		const busy = await within(dialog).findByRole("button", {
			name: "Merging…",
		});
		expect(busy.getAttribute("aria-busy")).toBe("true");
		fireEvent.click(within(dialog).getByRole("button", { name: "Cancel" }));
		fireEvent(dialog, new Event("cancel", { cancelable: true }));
		expect(screen.getByRole("dialog")).toBe(dialog);
		expect(
			pressable(
				screen.getByRole("button", { name: "Send the whole feature back" }),
			),
		).toBe(false);

		// Answered: the dialog closes, and the button says "Updating…" and
		// cannot be pressed while the page still shows the feature ready.
		merging.answer();
		await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
		const updating = panel.getByRole("button", { name: "Updating…" });
		expect(pressable(updating)).toBe(false);
		expect(
			pressable(
				screen.getByRole("button", { name: "Send the whole feature back" }),
			),
		).toBe(false);
		fireEvent.click(updating);
		expect(screen.queryByRole("dialog")).toBeNull();
		expect(screen.queryByText("Merged feature #38")).toBeNull();
		await waitFor(
			() => expect(loadFeature.mock.calls.length).toBeGreaterThan(2),
			READ,
		);

		// Shown merged: the toast, once.
		show(story({ state: "merged", merge: null }));
		expect(
			await screen.findByText("Merged feature #38", {}, READ),
		).toBeTruthy();
		// Its step on the way to done is done.
		await waitFor(async () =>
			expect(
				(await way()).steps.find((step) =>
					step.textContent?.includes("Merge into main"),
				)?.dataset.state,
			).toBe("done"),
		);
		expect(api.mergeFeature).toHaveBeenCalledTimes(1);
	});

	test("sending back says so until it shows", async () => {
		const whole = held();
		const card = held();
		const waiting = story({
			state: "waiting_for_owner",
			pull_request: {
				number: 51,
				url: "https://github.com/Adamniels/Fodr/pull/51",
			},
		});
		const { loadFeature, show } = reads(waiting);
		open({
			loadFeature,
			sendBack: vi
				.fn<FeatureApi["sendBack"]>()
				.mockRejectedValueOnce(
					new ApiError({
						status: 409,
						title: "GitHub refused the comment",
						detail: "GitHub answered 403.",
					}),
				)
				.mockReturnValue(whole.promise),
			sendBackCard: vi.fn(() => card.promise),
		});

		// The whole feature, refused first: said, and the words kept.
		fireEvent.click(
			await screen.findByRole("button", {
				name: "Send the whole feature back",
			}),
		);
		const box = screen.getByLabelText(
			"What should the developer change in the whole feature?",
		) as HTMLTextAreaElement;
		fireEvent.change(box, { target: { value: "Split the list in two." } });
		fireEvent.click(screen.getByRole("button", { name: "Send" }));
		expect((await screen.findByRole("alert")).textContent).toBe(
			"GitHub refused the comment. GitHub answered 403.",
		);
		expect(box.value).toBe("Split the list in two.");

		// Again: "Sending back…", the words locked, until it answers; then
		// the box closes and the button says "Updating…".
		fireEvent.click(screen.getByRole("button", { name: "Send" }));
		expect(
			screen
				.getByRole("button", { name: "Sending back…" })
				.getAttribute("aria-busy"),
		).toBe("true");
		expect(box.readOnly).toBe(true);
		whole.answer();
		await waitFor(() =>
			expect(
				screen.queryByLabelText(
					"What should the developer change in the whole feature?",
				),
			).toBeNull(),
		);
		expect(pressable(screen.getByRole("button", { name: "Updating…" }))).toBe(
			false,
		);

		// A card at the same time: its own words.
		fireEvent.click(screen.getByRole("button", { name: "Send back #39" }));
		fireEvent.change(
			screen.getByLabelText("What should the developer change?"),
			{ target: { value: "Round to 0.25 kg." } },
		);
		fireEvent.click(screen.getByRole("button", { name: "Send" }));
		expect(screen.getByRole("button", { name: "Sending back…" })).toBeTruthy();
		card.answer();
		await waitFor(() =>
			expect(screen.getAllByRole("button", { name: "Updating…" })).toHaveLength(
				2,
			),
		);

		// Each shown: no longer offered, and its toast said then.
		expect(screen.queryByText("Sent back feature #38")).toBeNull();
		show({ ...waiting, state: "fixing" });
		expect(
			await screen.findByText("Sent back feature #38", {}, READ),
		).toBeTruthy();
		expect(screen.queryByText("Sent back #77")).toBeNull();
		show({
			...waiting,
			state: "fixing",
			cards: waiting.cards.map((each) => ({ ...each, can_send_back: false })),
		});
		expect(await screen.findByText("Sent back #77", {}, READ)).toBeTruthy();
	});
});

describe("a merge GitHub did that the page does not show", () => {
	afterEach(() => {
		vi.useRealTimers();
	});

	test("a merge not shown within a minute ends with a note", async () => {
		vi.useFakeTimers({ toFake: ["setTimeout", "clearTimeout", "Date"] });
		const loadFeature = vi.fn(() => Promise.resolve(ready()));
		open({
			loadFeature,
			loadFeatureMerge: () => Promise.resolve(confirmation()),
		});
		await act(() => vi.advanceTimersByTimeAsync(0));
		fireEvent.click(screen.getByRole("button", { name: "Merge into main" }));
		await act(() => vi.advanceTimersByTimeAsync(0));
		const dialog = screen.getByRole("dialog");
		fireEvent.click(within(dialog).getByRole("button", { name: "Merge" }));
		await act(() => vi.advanceTimersByTimeAsync(0));

		await act(() => vi.advanceTimersByTimeAsync(59_000));
		expect(screen.getByRole("button", { name: "Updating…" })).toBeTruthy();
		await act(() => vi.advanceTimersByTimeAsync(1_000));

		// The note, in --text-2 and no alert, and Merge usable again.
		const note = screen.getByText(
			"Done on GitHub, but not shown here yet. Read the page again.",
		);
		expect(note.classList.contains(waitingStyles.note as string)).toBe(true);
		expect(waitingCss.match(/\.note\s*\{([^}]*)\}/)?.[1]).toMatch(
			/color:\s*var\(--text-2\)/,
		);
		expect(screen.queryByRole("alert")).toBeNull();
		const merge = screen.getByRole("button", { name: "Merge into main" });
		expect(merge.getAttribute("aria-disabled")).toBeNull();
		expect((merge as HTMLButtonElement).disabled).toBe(false);
		// No more reads for it.
		const reads = loadFeature.mock.calls.length;
		await act(() => vi.advanceTimersByTimeAsync(5_000));
		expect(loadFeature).toHaveBeenCalledTimes(reads);
	});
});
