import { readdirSync, readFileSync } from "node:fs";
import { join } from "node:path";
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
import { ApiError } from "./api/client";
import { App } from "./app";
import { choose, tiles } from "./inbox.testing";
import { NAV_ATTENTION_EVENT } from "./nav-attention";
import type {
	CardItem,
	FeatureDecisionItem,
	StepItem,
	StoppedProjectItem,
	WaitingApi,
	WaitingList,
} from "./waiting";

const NOW = Date.parse("2026-11-16T12:00:00Z");
const PROJECT = "11111111-1111-1111-1111-111111111111";
const OTHER = "22222222-2222-2222-2222-222222222222";

function minutesAgo(minutes: number): string {
	return new Date(NOW - minutes * 60_000).toISOString();
}

function project(
	overrides: Partial<WaitingList["projects"][number]> = {},
): WaitingList["projects"][number] {
	return {
		id: PROJECT,
		owner: "Adamniels",
		name: "Personal-platform",
		last_success_at: minutesAgo(1),
		stale: false,
		failing: false,
		...overrides,
	};
}

/** A card of Dev flow's whose pull request waits for the owner. */
function pullCard(overrides: Partial<CardItem> = {}): CardItem {
	const number = overrides.number ?? 21;
	const pull = 300 + number;
	return {
		project_id: PROJECT,
		project_name: "Personal-platform",
		owner: "Adamniels",
		number,
		title: `Card ${number}`,
		web_url: `https://github.com/Adamniels/Personal-platform/issues/${number}`,
		pull_request_number: pull,
		pull_request_url: `https://github.com/Adamniels/Personal-platform/pull/${pull}`,
		head_commit: "4".repeat(40),
		base: "main",
		summary: "Adds the vault.",
		decisions: [],
		other_decisions: 0,
		review: null,
		check: { command: "npm test", exit_code: 0, commit: "4".repeat(40) },
		can_merge: true,
		changed_at: minutesAgo(1),
		screenshots: null,
		reason: null,
		ci_passed: true,
		ci_failure: null,
		...overrides,
	};
}

/** A project stopped because something landed that Dev flow did not put
 * there. */
function stop(overrides: Partial<StoppedProjectItem> = {}): StoppedProjectItem {
	const landed = `ab12cd34${"0".repeat(32)}`;
	return {
		kind: "project_stopped",
		project_id: OTHER,
		project_name: "habits",
		owner: "Adamniels",
		branch: "main",
		activity_type: "push",
		actor: "someone",
		commit: landed,
		commit_url: `https://github.com/Adamniels/habits/commit/${landed}`,
		landed_at: minutesAgo(30),
		stopped_at: minutesAgo(29),
		...overrides,
	};
}

/** A feature's decision not answered yet. */
function featureDecision(
	overrides: Partial<FeatureDecisionItem> = {},
): FeatureDecisionItem {
	return {
		project_id: PROJECT,
		project_name: "Personal-platform",
		owner: "Adamniels",
		feature_number: 701,
		feature_title: "Find your way around",
		card_number: 710,
		card_title: "One list of everything that needs you",
		run_id: "0190a8f0-0000-7000-8000-0000000000aa",
		position: 1,
		question: "Should every list say when it is empty?",
		chosen: "Show it on every list",
		alternative: "Only on habits",
		why: "The lists look the same",
		reviewer_view: null,
		at: minutesAgo(20),
		...overrides,
	};
}

/** One of the owner's steps he can do now. */
function step(overrides: Partial<StepItem> = {}): StepItem {
	return {
		project_id: PROJECT,
		project_name: "Personal-platform",
		owner: "Adamniels",
		number: 44,
		title: "Rotate the keys",
		web_url: "https://github.com/Adamniels/Personal-platform/issues/44",
		feature_number: null,
		...overrides,
	};
}

function list(overrides: Partial<WaitingList> = {}): WaitingList {
	return {
		feature_decisions: [],
		steps: [],
		later: [],
		count: (overrides.cards?.length ?? 0) + (overrides.own_items?.length ?? 0),
		needs_relink: false,
		stopped_cards: [],
		stopped_features: [],
		refused_cards: [],
		question_cards: [],
		failing_projects: [],
		setup_projects: [],
		setup_runs: [],
		features: [],
		projects: [project()],
		own_items: [],
		cards: [],
		decisions: [],
		...overrides,
	};
}

function openWith(waiting: WaitingApi, path = "/devflow") {
	window.history.pushState(null, "", path);
	render(
		<App
			loadStatus={() => new Promise(() => {})}
			projects={{
				loadProjects: () => Promise.resolve([]),
				loadRepositories: () => new Promise(() => {}),
				connect: () => Promise.resolve(),
			}}
			waiting={waiting}
			now={() => NOW}
		/>,
	);
}

function answering(answer: WaitingList): WaitingApi {
	return {
		loadWaiting: () => Promise.resolve(answer),
		refresh: () => Promise.resolve(),
	};
}

function panel() {
	return within(screen.getByRole("main"));
}

/** The item's card, by its title, chosen in the queue. */
async function card(title: string) {
	return within(await choose(title));
}

/** The list's rows, each its title, what it is and where, and its word. */
async function rows() {
	const queue = await panel().findByRole("navigation", {
		name: "The queue",
	});
	return within(queue)
		.getAllByRole("link")
		.map((row) => row.textContent);
}

afterEach(cleanup);

describe("the list", () => {
	test("the rows are one list, in order, each with its word", async () => {
		openWith(
			answering(
				list({
					count: 5,
					own_items: [stop()],
					cards: [
						pullCard({ number: 22, changed_at: minutesAgo(3) }),
						pullCard({
							number: 21,
							changed_at: minutesAgo(9),
							can_merge: false,
						}),
					],
					feature_decisions: [featureDecision()],
					steps: [step()],
				}),
			),
		);

		// The cards to merge first, oldest first, then the decisions, the
		// steps and what stopped, each with what it is and where, and its word.
		expect(await rows()).toEqual([
			"Card 21 Personal-platform · Pull request #321 Look",
			"Card 22 Personal-platform · Pull request #322 Merge",
			"Should every list say when it is empty? Decision · Find your way around Decide",
			"Rotate the keys Your step · Personal-platform Do",
			"Something landed on main that Dev flow did not put there habits · Something landed on main Stopped",
		]);
		// No groups: one list.
		expect(panel().queryAllByRole("region")).toHaveLength(0);
	});

	test("the list shows what comes later apart and does not count it", async () => {
		let asked = 0;
		const ask = () => {
			asked += 1;
		};
		window.addEventListener(NAV_ATTENTION_EVENT, ask);
		try {
			openWith(
				answering(
					list({
						count: 1,
						steps: [step()],
						later: [
							{
								project_id: PROJECT,
								project_name: "Personal-platform",
								owner: "Adamniels",
								number: 45,
								title: "Book the room",
								web_url:
									"https://github.com/Adamniels/Personal-platform/issues/45",
								feature_number: 701,
								waits: "Can start when the feature is merged",
							},
						],
					}),
				),
			);

			// The list holds what can be done now; what comes later is apart,
			// under its own heading, with what it waits for, and no word.
			expect(await rows()).toEqual([
				"Rotate the keys Your step · Personal-platform Do",
			]);
			const later = panel().getByRole("region", { name: "Coming up for you" });
			expect(
				within(later)
					.getAllByRole("listitem")
					.map((row) => row.textContent),
			).toEqual([
				"Book the room Your step · Personal-platform · Can start when the feature is merged",
			]);
			expect(within(later).queryByText("Do")).toBeNull();
			expect(within(later).queryAllByRole("link")).toHaveLength(0);
			// The phone's place in the list counts only the list.
			expect(screen.getByText("1 of 1")).toBeTruthy();
			// The menu is told the list's count, which leaves it out.
			await waitFor(() => expect(asked).toBe(1));
		} finally {
			window.removeEventListener(NAV_ATTENTION_EVENT, ask);
		}
	});

	test("with only what comes later, nothing needs you", async () => {
		openWith(
			answering(
				list({
					later: [
						{
							project_id: PROJECT,
							project_name: "Personal-platform",
							owner: "Adamniels",
							number: 45,
							title: "Book the room",
							web_url:
								"https://github.com/Adamniels/Personal-platform/issues/45",
							feature_number: null,
							waits: "Waits for Order the parts",
						},
					],
				}),
			),
		);

		expect(await panel().findByText("Nothing needs you")).toBeTruthy();
		expect(
			panel().getByRole("region", { name: "Coming up for you" }),
		).toBeTruthy();
	});

	test("a feature's decision opens with the way to its feature's page", async () => {
		openWith(
			answering(list({ count: 1, feature_decisions: [featureDecision()] })),
		);

		const item = within(
			await choose("Should every list say when it is empty?"),
		);
		expect(item.getByText("Decide", { selector: "span" })).toBeTruthy();
		expect(item.getByText("Show it on every list")).toBeTruthy();
		expect(
			item
				.getByRole("link", { name: "Answer it on the feature's page" })
				.getAttribute("href"),
		).toBe(`/devflow/projects/${PROJECT}/features/701`);
	});

	test("a refused card is a row with what is missing", async () => {
		openWith(
			answering(
				list({
					count: 2,
					stopped_cards: [
						{
							project_id: PROJECT,
							project_name: "Personal-platform",
							owner: "Adamniels",
							number: 7,
							title: "Count the habits",
							web_url:
								"https://github.com/Adamniels/Personal-platform/issues/7",
							reason: "The run failed: it reached its time limit",
							stopped_at: minutesAgo(30),
							pull_request_url: null,
							stopped_by_owner: false,
							feature_number: null,
						},
					],
					refused_cards: [
						{
							project_id: PROJECT,
							project_name: "Personal-platform",
							owner: "Adamniels",
							number: 4,
							title: "Add the empty state",
							web_url:
								"https://github.com/Adamniels/Personal-platform/issues/4",
							missing: ["Which page shows the list", "What an empty list says"],
							refused_at: minutesAgo(5),
						},
					],
				}),
			),
		);

		// A row of its own after the stopped card, oldest first among them.
		expect(await rows()).toEqual([
			"Count the habits Personal-platform · Card #7 stopped Stopped",
			"Add the empty state Personal-platform · Too thin to build Look",
		]);
		const entry = within(await choose("Add the empty state"));
		expect(entry.getByText("Refused", { selector: "span" })).toBeTruthy();
		expect(entry.getByText("Adamniels/Personal-platform")).toBeTruthy();
		expect(entry.getByText("card #4")).toBeTruthy();

		// What is missing, each a line of its own.
		const missing = entry.getByRole("list", { name: "What is missing" });
		expect(
			within(missing)
				.getAllByRole("listitem")
				.map((line) => line.textContent),
		).toEqual(["Which page shows the list", "What an empty list says"]);

		// The answer is on GitHub: a link to the issue, and nothing to do here.
		const open = entry.getByRole("link", { name: "Open on GitHub" });
		expect(open.getAttribute("href")).toBe(
			"https://github.com/Adamniels/Personal-platform/issues/4",
		);
		expect(open.getAttribute("target")).toBe("_blank");
		expect(entry.queryAllByRole("button")).toHaveLength(0);
		expect(
			entry.getByText(
				"Edit the card or comment on it on GitHub, and it is read again.",
			),
		).toBeTruthy();
	});

	test("a project whose setup failed its check is a row of its own", async () => {
		openWith(
			answering(
				list({
					count: 1,
					setup_projects: [
						{
							project_id: PROJECT,
							project_name: "fodr",
							owner: "Adamniels",
							state: "setting_up",
							version: "4f6c1c36b0bd2c24e3d5a8f5d8c0e0a3a0e3b9a1",
							exit_code: 1,
							checked_at: minutesAgo(5),
						},
					],
				}),
			),
		);

		expect(await rows()).toEqual([
			"fodr's setup failed its check fodr · Setup check failed Look",
		]);
		const item = await choose("fodr's setup failed its check");
		expect(within(item).getByText("Check failed")).toBeTruthy();
		expect(within(item).getByText(/· exit 1 ·/)).toBeTruthy();
		expect(
			within(item)
				.getByRole("link", { name: "See its output on the project's page" })
				.getAttribute("href"),
		).toBe(`/devflow/projects/${PROJECT}`);
		expect(screen.queryByText("Nothing needs you")).toBeNull();
	});

	test("a project whose setup run waits for me is a row of its own", async () => {
		openWith(
			answering(
				list({
					count: 1,
					setup_runs: [
						{
							project_id: PROJECT,
							project_name: "fodr",
							owner: "Adamniels",
							state: "waiting_for_owner",
							reason: "Approved; it waits for you to merge it",
							pull_request_number: 7,
							pull_request_url: "https://github.com/Adamniels/fodr/pull/7",
							head_commit: "4f6c1c36b0bd2c24e3d5a8f5d8c0e0a3a0e3b9a1",
							changed_at: minutesAgo(5),
						},
					],
				}),
			),
		);

		expect(await rows()).toEqual([
			"fodr's setup waits for you fodr · Setup waits for you Look",
		]);
		const item = await choose("fodr's setup waits for you");
		// Its status label, as a runner item's, and the words read out for the
		// accent border, once.
		expect(within(item).getByText("Waiting for you")).toBeTruthy();
		expect(within(item).getAllByText("Needs you")).toHaveLength(1);
		expect(
			within(item).getByText("Approved; it waits for you to merge it."),
		).toBeTruthy();
		expect(
			within(item)
				.getByRole("link", { name: "Merge it from the project's page" })
				.getAttribute("href"),
		).toBe(`/devflow/projects/${PROJECT}`);
	});

	test("waiting shows Dev flow's items only", async () => {
		// An answer from before the runner retired still carried its items: the
		// page reads none of them, and has nothing of the runner's to show.
		const before = {
			...list({ cards: [pullCard({ title: "Dev flow's card" })] }),
			items: [
				{
					id: "00000000-0000-0000-0000-000000000304",
					project_id: PROJECT,
					project_name: "Personal-platform",
					number: 304,
					kind: "waiting",
					sent_back: true,
					title: "The runner's pull request",
					reason: "High risk slice.",
				},
			],
		} as WaitingList;
		openWith(answering(before));

		expect(await rows()).toEqual([
			"Dev flow's card Personal-platform · Pull request #321 Merge",
		]);
		expect(panel().queryByText("The runner's pull request")).toBeNull();
		expect(panel().queryByText("In the runner's words")).toBeNull();
		expect(panel().queryByText(/the runner has it/)).toBeNull();
		expect(panel().queryByText("High risk slice.")).toBeNull();
	});

	test("with nothing waiting, the page counts nothing", async () => {
		openWith(answering(list({ count: 0 })));

		expect(await panel().findByText("Nothing needs you")).toBeTruthy();
		// The page's title is its name alone: the count is the menu's.
		expect(screen.getByRole("heading", { level: 1 }).textContent).toBe(
			"Needs you",
		);
	});

	test("the menu is asked again once the answer counts", async () => {
		// The answer counts the relink as well, so it is not the items' count.
		let asked = 0;
		const ask = () => {
			asked += 1;
		};
		window.addEventListener(NAV_ATTENTION_EVENT, ask);
		try {
			openWith(
				answering(list({ count: 3, needs_relink: true, cards: [pullCard()] })),
			);
			await waitFor(() => expect(asked).toBe(1));
		} finally {
			window.removeEventListener(NAV_ATTENTION_EVENT, ask);
		}
	});
});

describe("an item's detail, by kind", () => {
	test("a setup item shows its facts and links the project's page", async () => {
		const checkedAt = minutesAgo(5);
		openWith(
			answering(
				list({
					count: 2,
					setup_projects: [
						{
							project_id: PROJECT,
							project_name: "fodr",
							owner: "Adamniels",
							state: "setting_up",
							version: "4f6c1c36b0bd2c24e3d5a8f5d8c0e0a3a0e3b9a1",
							exit_code: 1,
							checked_at: checkedAt,
						},
					],
					setup_runs: [
						{
							project_id: OTHER,
							project_name: "habits",
							owner: "Adamniels",
							state: "waiting_for_owner",
							reason: "Approved; it waits for you to merge it",
							pull_request_number: 7,
							pull_request_url: "https://github.com/Adamniels/habits/pull/7",
							head_commit: "5e7d2d47c1ce3d35f4e6b9a6e9d1f1b4b1f4c0b2",
							changed_at: minutesAgo(5),
						},
					],
				}),
			),
		);

		// A failed check: its version, its exit code and its time, and its
		// link to the project's page; no button.
		const check = await choose("fodr's setup failed its check");
		const [tile] = tiles(check);
		expect(tile?.slice(0, 2)).toEqual(["The check", "Failed"]);
		expect(tile?.[2]).toMatch(/^version 4f6c1c3 · exit 1 · /);
		expect(check.querySelector("time")?.getAttribute("datetime")).toBe(
			checkedAt,
		);
		expect(
			within(check)
				.getByRole("link", { name: "See its output on the project's page" })
				.getAttribute("href"),
		).toBe(`/devflow/projects/${PROJECT}`);
		expect(within(check).queryAllByRole("button")).toEqual([]);

		// A setup run: its state and its reason, and its link; no button.
		const run = await choose("habits's setup waits for you");
		expect(tiles(run)).toEqual([
			["The setup run", "Waits for you", "pull request #7 · 5e7d2d4"],
		]);
		expect(
			within(run).getByText("Approved; it waits for you to merge it."),
		).toBeTruthy();
		expect(
			within(run)
				.getByRole("link", { name: "Merge it from the project's page" })
				.getAttribute("href"),
		).toBe(`/devflow/projects/${OTHER}`);
		expect(within(run).queryAllByRole("button")).toEqual([]);
	});

	test("a budget reached shows under Stopped with Raise the budget", async () => {
		const landed = `ab12cd34${"0".repeat(32)}`;
		openWith(
			answering(
				list({
					count: 3,
					own_items: [
						{
							kind: "project_stopped",
							project_id: OTHER,
							project_name: "habits",
							owner: "Adamniels",
							branch: "main",
							activity_type: "push",
							actor: "someone",
							commit: landed,
							commit_url: `https://github.com/Adamniels/habits/commit/${landed}`,
							landed_at: minutesAgo(30),
							stopped_at: minutesAgo(29),
						},
						{
							kind: "budget_reached",
							project_id: PROJECT,
							project_name: "fodr",
							owner: "Adamniels",
							used: 1_234_000,
							budget: 1_000_000,
							lifts_at: "2026-11-17T00:00:00+01:00",
							time_zone: "Europe/Stockholm",
						},
					],
					failing_projects: [
						{
							project_id: OTHER,
							project_name: "habits",
							owner: "Adamniels",
							message:
								"Dev flow cannot run habits's cards: The network was away",
							reason: "The network was away",
							failures: 6,
							since: minutesAgo(60),
							wait_until: minutesAgo(-10),
						},
					],
				}),
			),
		);

		// Among what stopped, oldest first, after the failing and the stopped
		// projects, its time not given, with what it used of what under its
		// title, and Look.
		const listed = await rows();
		expect(listed).toHaveLength(3);
		expect(listed[0]).toContain("Cannot run its cards");
		expect(listed[1]).toContain("Something landed on main");
		expect(listed[2]).toContain("Adamniels/fodr reached its daily budget");
		expect(listed[2]).toContain("1.2 M of 1 M tokens");
		expect(listed[2]).toMatch(/Look$/);

		// Its detail says until when, as wall clock in the owner's zone, and that
		// the run that went over finished; Raise the budget opens the settings
		// page at the field. It acts nowhere in the inbox.
		const reached = await choose("Adamniels/fodr reached its daily budget");
		expect(
			within(reached).getByText(
				"Nothing new starts until Tue 00:00, midnight in Europe/Stockholm. The run that went over finished.",
			),
		).toBeTruthy();
		expect(
			within(reached)
				.getByRole("link", { name: "Raise the budget" })
				.getAttribute("href"),
		).toBe(`/devflow/projects/${PROJECT}/settings#usage`);
		expect(within(reached).queryAllByRole("button")).toEqual([]);
		expect(window.location.search).toBe(`?item=budget/${PROJECT}`);
	});
});

describe("the age of the picture, Refresh and the empty states", () => {
	test("every project fine: one muted line from the oldest success", async () => {
		openWith(
			answering(
				list({
					projects: [
						project({ last_success_at: minutesAgo(1) }),
						project({
							id: OTHER,
							name: "Fodr",
							last_success_at: minutesAgo(3),
						}),
					],
					cards: [pullCard()],
				}),
			),
		);

		expect(await panel().findByText("Updated 3 minutes ago")).toBeTruthy();
	});

	test("a stale project says how long it has not been updated", async () => {
		openWith(
			answering(
				list({
					projects: [
						project({ last_success_at: minutesAgo(125), stale: true }),
					],
					cards: [pullCard()],
				}),
			),
		);

		expect(
			await panel().findByText(
				"Adamniels/Personal-platform has not been updated for 2 hours",
			),
		).toBeTruthy();
		expect(panel().queryByText(/^Updated /)).toBeNull();
	});

	test("a project never read says so", async () => {
		openWith(
			answering(
				list({
					projects: [project({ last_success_at: null, stale: true })],
				}),
			),
		);

		expect(
			await panel().findByText(
				"Adamniels/Personal-platform has not been read yet",
			),
		).toBeTruthy();
	});

	test("a failing project says GitHub could not be read", async () => {
		openWith(
			answering(
				list({
					projects: [project({ failing: true })],
					cards: [pullCard()],
				}),
			),
		);

		expect(
			await panel().findByText(
				"Adamniels/Personal-platform: GitHub could not be read, showing what was last seen",
			),
		).toBeTruthy();
	});

	test("Refresh reads every project again and shows the new list", async () => {
		const refreshed: string[] = [];
		let answer = list({
			projects: [project(), project({ id: OTHER, name: "Fodr" })],
			cards: [pullCard({ title: "Before" })],
		});
		const load = vi.fn(() => Promise.resolve(answer));
		openWith({
			loadWaiting: load,
			refresh: (id) => {
				refreshed.push(id);
				answer = list({
					projects: answer.projects,
					cards: [pullCard({ title: "After" })],
				});
				return Promise.resolve();
			},
		});
		expect(await card("Before")).toBeTruthy();

		fireEvent.click(panel().getByRole("button", { name: "Refresh" }));

		expect(await card("After")).toBeTruthy();
		expect(panel().queryByRole("article", { name: "Before" })).toBeNull();
		expect(refreshed.sort()).toEqual([PROJECT, OTHER].sort());
	});

	test("an expired link says so at the top, with a link to Projects", async () => {
		openWith(answering(list({ needs_relink: true, count: 1 })));

		const line = await panel().findByText(
			"Your GitHub link has expired. You can read, but not merge or comment.",
		);
		expect(line).toBeTruthy();
		const link = panel().getByRole("link", { name: "Go to Projects" });
		expect(link.getAttribute("href")).toBe("/devflow/projects");
	});

	test("with nothing waiting and a project, nothing waits for you", async () => {
		openWith(answering(list()));

		expect(await panel().findByText("Nothing needs you")).toBeTruthy();
		expect(
			panel().getByText("Your agents have nothing for you to decide."),
		).toBeTruthy();
	});

	test("with no project, the line points at Projects", async () => {
		openWith(answering(list({ projects: [] })));

		expect(await panel().findByText("Nothing needs you")).toBeTruthy();
		expect(
			panel().getByText(
				"Connect a repository under Projects to see what needs you.",
			),
		).toBeTruthy();
		expect(panel().queryByRole("button", { name: "Refresh" })).toBeNull();
	});

	test("a list that cannot be read says so", async () => {
		openWith({
			loadWaiting: () => Promise.reject(new Error("down")),
			refresh: () => Promise.resolve(),
		});

		expect((await panel().findByRole("alert")).textContent).toBe(
			"What waits for you could not be read. Try again.",
		);
	});
});

describe("text from the code host is text", () => {
	const hostile = "<script>alert(1)</script><img src=x onerror=alert(2)>";

	test("HTML in every field is shown as text", async () => {
		openWith(
			answering(
				list({
					cards: [
						pullCard({
							title: `Title ${hostile}`,
							summary: `Summary ${hostile}`,
							decisions: [
								{
									question: null,
									chosen: `Chosen ${hostile}`,
									alternative: `Alternative ${hostile}`,
									why: `Why ${hostile}`,
								},
							],
						}),
						pullCard({
							number: 2,
							title: "Second",
							reason: `Reason ${hostile}`,
						}),
					],
				}),
			),
		);

		const listed = await card(`Title ${hostile}`);
		for (const text of [
			`Summary ${hostile}`,
			`Chosen ${hostile}`,
			`Instead of Alternative ${hostile}`,
			`Because Why ${hostile}`,
		]) {
			expect(
				listed.getByText(
					(_, element) =>
						element?.textContent === text &&
						Array.from(element.children).every(
							(child) => child.textContent !== text,
						),
				),
			).toBeTruthy();
		}
		expect((await card("Second")).getByText(`Reason ${hostile}`)).toBeTruthy();
		expect(document.querySelector("main script, main img")).toBeNull();
	});

	test("backticks become code and double asterisks bold, and nothing else is formatted", async () => {
		openWith(
			answering(
				list({
					cards: [
						pullCard({
							title: "The vault",
							summary: "Adds `vault.rs` and **seals** it, _not_ [this](x).",
						}),
					],
				}),
			),
		);

		const summary = (await card("The vault")).getByText(
			(_, element) =>
				element?.tagName === "P" &&
				(element.textContent ?? "").startsWith("Adds "),
		);
		expect(summary.innerHTML).toBe(
			"Adds <code>vault.rs</code> and <strong>seals</strong> it, _not_ [this](x).",
		);
	});

	test("no source file in devflow/web inserts HTML", () => {
		// Written in two halves, so this file does not name it itself.
		const insert = ["dangerously", "SetInnerHTML"].join("");
		// Vitest runs in devflow/web, the folder the gate runs it from.
		const root = process.cwd();
		expect(
			JSON.parse(readFileSync(join(root, "package.json"), "utf8")).name,
		).toBe("devflow-web");
		const sources: string[] = [];
		const walk = (dir: string) => {
			for (const entry of readdirSync(dir, { withFileTypes: true })) {
				if (["node_modules", "dist"].includes(entry.name)) continue;
				const path = join(dir, entry.name);
				if (entry.isDirectory()) walk(path);
				else if (/\.(ts|tsx|js|jsx|mjs|html)$/.test(entry.name))
					sources.push(path);
			}
		};
		walk(root);

		expect(sources.length).toBeGreaterThan(10);
		expect(
			sources.filter((path) => readFileSync(path, "utf8").includes(insert)),
		).toEqual([]);
	});
});

describe("questions before starting", () => {
	const CARD_ID = "33333333-3333-3333-3333-333333333333";
	const READING = "44444444-4444-4444-4444-444444444444";

	function asked(): WaitingList["question_cards"][number] {
		return {
			id: CARD_ID,
			project_id: PROJECT,
			project_name: "Personal-platform",
			owner: "Adamniels",
			number: 9,
			title: "Add the habits list",
			web_url: "https://github.com/Adamniels/Personal-platform/issues/9",
			feature: { number: 8, title: "Habits" },
			reading_id: READING,
			questions: [
				{
					question: "Is the list sorted by name or by date?",
					recommendation: "By date, newest first",
					why: "The page beside it sorts so",
				},
				{
					question: "Does an empty list show a sentence?",
					recommendation: "A sentence",
					why: "Nothing on the page looks broken",
				},
				{
					question: "Is the count beside the heading?",
					recommendation: "Yes",
					why: "As every group does",
				},
			],
			read_at: minutesAgo(3),
		};
	}

	function openAnswering(answerCard: ActionsApi["answerCard"]) {
		window.history.pushState(null, "", "/devflow");
		render(
			<App
				loadStatus={() =>
					Promise.resolve({
						code_host: "fake",
						github: { state: "linked", login: "octo-owner" },
					})
				}
				projects={{
					loadProjects: () => Promise.resolve([]),
					loadRepositories: () => new Promise(() => {}),
					connect: () => Promise.resolve(),
				}}
				waiting={answering(
					list({
						count: 2,
						cards: [pullCard()],
						question_cards: [asked()],
					}),
				)}
				actions={{
					resume: () => Promise.resolve(),
					runCardAgain: () => Promise.resolve(),
					dropCard: () => Promise.resolve(),
					runFeatureAgain: () => Promise.resolve(),
					mergeCard: () => Promise.resolve(),
					sendBackCard: () => Promise.resolve(),
					loadFeatureMerge: () => Promise.reject(new Error("not offered")),
					mergeFeature: () => Promise.resolve(),
					sendBackFeature: () => Promise.resolve(),
					answerCard,
				}}
				now={() => NOW}
			/>,
		);
	}

	test("a question card shows each question with its recommendation, Accept and another answer, and Send answers stays disabled until each is answered", async () => {
		const answerCard = vi.fn<ActionsApi["answerCard"]>(() => Promise.resolve());
		openAnswering(answerCard);

		const entry = await choose("Add the habits list");
		const where = within(entry).getByText("Adamniels/Personal-platform")
			.parentElement as HTMLElement;
		expect(where.textContent).toBe(
			"Adamniels/Personal-platform · card #9 · feature #8",
		);
		const questions = within(entry).getAllByRole("group");
		expect(questions).toHaveLength(3);
		const [first, second, third] = questions.map((question) =>
			within(question as HTMLElement),
		) as [
			ReturnType<typeof within>,
			ReturnType<typeof within>,
			ReturnType<typeof within>,
		];

		// Each numbered, open, with its recommendation and why, Accept and
		// Write another answer, and no box until that is pressed.
		expect(first.getByText("01")).toBeTruthy();
		expect(third.getByText("03")).toBeTruthy();
		expect(first.getByText("Open")).toBeTruthy();
		expect(first.getByText("By date, newest first")).toBeTruthy();
		expect(first.getByText("The page beside it sorts so")).toBeTruthy();
		expect(first.getByRole("button", { name: "Accept" })).toBeTruthy();
		expect(
			first.getByRole("button", { name: "Write another answer" }),
		).toBeTruthy();
		expect(first.queryByRole("textbox")).toBeNull();

		// Send answers is the primary, disabled, with how many are left.
		const send = await within(entry).findByRole("button", {
			name: "Send answers",
		});
		expect(send.className).toMatch(/primary/);
		expect(send).toHaveProperty("disabled", true);
		expect(
			within(entry).getByText("3 questions left · sent as one comment"),
		).toBeTruthy();

		// Accepted, it says so, with Change, which opens it again.
		fireEvent.click(first.getByRole("button", { name: "Accept" }));
		expect(first.getByText("Accepted")).toBeTruthy();
		expect(first.queryByRole("button", { name: "Accept" })).toBeNull();
		fireEvent.click(first.getByRole("button", { name: "Change" }));
		expect(first.getByText("Open")).toBeTruthy();
		fireEvent.click(first.getByRole("button", { name: "Accept" }));

		// Another answer reveals the box; once written, it is Your answer.
		fireEvent.click(
			second.getByRole("button", { name: "Write another answer" }),
		);
		const box = second.getByLabelText("Another answer");
		expect(second.getByText("Open")).toBeTruthy();
		fireEvent.change(box, { target: { value: "No, nothing at all" } });
		expect(second.getByText("Your answer")).toBeTruthy();
		expect(
			within(entry).getByText("1 question left · sent as one comment"),
		).toBeTruthy();
		expect(send).toHaveProperty("disabled", true);

		// The last one answered, Send answers sends them in order.
		fireEvent.click(third.getByRole("button", { name: "Accept" }));
		expect(send).toHaveProperty("disabled", false);
		expect(
			within(entry).getByText("0 questions left · sent as one comment"),
		).toBeTruthy();
		fireEvent.click(send);
		await waitFor(() =>
			expect(answerCard).toHaveBeenCalledWith(CARD_ID, READING, [
				{ accept: true },
				{ text: "No, nothing at all" },
				{ accept: true },
			]),
		);
	});

	test("a card's questions are answered in place", async () => {
		const answerCard = vi
			.fn<ActionsApi["answerCard"]>()
			.mockRejectedValueOnce(
				new ApiError({
					status: 503,
					title: "GitHub did not answer",
					detail: "Nothing was sent. Try again in a moment.",
				}),
			)
			.mockResolvedValueOnce(undefined);
		openAnswering(answerCard);

		// After the pull request to merge, one row for the card, Answer its word.
		const listed = await rows();
		expect(listed).toHaveLength(2);
		expect(listed[1]).toMatch(/^Add the habits list .* Answer$/);
		const entry = within(await choose("Add the habits list"));
		expect(entry.getByText("Adamniels/Personal-platform")).toBeTruthy();
		expect(entry.getByText("card #9")).toBeTruthy();
		expect(entry.getByText("feature #8")).toBeTruthy();

		// Each question with the recommendation and why; nothing is sent
		// until every question has an answer.
		const questions = entry.getAllByRole("group");
		expect(questions).toHaveLength(3);
		const first = within(questions[0] as HTMLElement);
		const second = within(questions[1] as HTMLElement);
		const third = within(questions[2] as HTMLElement);
		expect(
			first.getByText("Is the list sorted by name or by date?"),
		).toBeTruthy();
		expect(first.getByText("By date, newest first")).toBeTruthy();
		expect(first.getByText("The page beside it sorts so")).toBeTruthy();
		const send = entry.getByRole("button", { name: "Send answers" });
		expect((send as HTMLButtonElement).disabled).toBe(true);

		// Accept the first and third, write another answer for the second.
		fireEvent.click(first.getByRole("button", { name: "Accept" }));
		expect(first.getByText("Accepted")).toBeTruthy();
		fireEvent.click(
			second.getByRole("button", { name: "Write another answer" }),
		);
		fireEvent.change(second.getByLabelText("Another answer"), {
			target: { value: "No, nothing at all" },
		});
		expect((send as HTMLButtonElement).disabled).toBe(true);
		fireEvent.click(third.getByRole("button", { name: "Accept" }));
		expect((send as HTMLButtonElement).disabled).toBe(false);

		// A failed send says why and keeps what was typed.
		fireEvent.click(send);
		expect((await entry.findByRole("alert")).textContent).toBe(
			"GitHub did not answer. Nothing was sent. Try again in a moment.",
		);
		expect(
			(second.getByLabelText("Another answer") as HTMLTextAreaElement).value,
		).toBe("No, nothing at all");
		expect(first.getByText("Accepted")).toBeTruthy();

		// Sent again, the answers go in the order of the questions.
		fireEvent.click(entry.getByRole("button", { name: "Send answers" }));
		await waitFor(() => expect(answerCard).toHaveBeenCalledTimes(2));
		expect(answerCard).toHaveBeenLastCalledWith(CARD_ID, READING, [
			{ accept: true },
			{ text: "No, nothing at all" },
			{ accept: true },
		]);
		expect(await screen.findByText("Answers sent; #9 is queued")).toBeTruthy();
	});
});

describe("the inbox", () => {
	const CARD = 21;

	function waitingCard(): WaitingList["cards"][number] {
		return {
			project_id: PROJECT,
			project_name: "Personal-platform",
			owner: "Adamniels",
			number: CARD,
			title: "Add the empty state",
			web_url: `https://github.com/Adamniels/Personal-platform/issues/${CARD}`,
			pull_request_number: 40,
			pull_request_url:
				"https://github.com/Adamniels/Personal-platform/pull/40",
			head_commit: "5".repeat(40),
			base: "main",
			summary: "Added the empty state.",
			decisions: [
				{
					question: null,
					chosen: "A plain sentence",
					alternative: null,
					why: null,
				},
				{
					question: null,
					chosen: "On every list",
					alternative: null,
					why: null,
				},
			],
			other_decisions: 0,
			review: null,
			check: { command: "npm test", exit_code: 0, commit: "5".repeat(40) },
			can_merge: true,
			changed_at: minutesAgo(2),
			screenshots: null,
			reason: null,
			ci_passed: true,
			ci_failure: null,
		};
	}

	function refused(): WaitingList["refused_cards"][number] {
		return {
			project_id: PROJECT,
			project_name: "Personal-platform",
			owner: "Adamniels",
			number: 4,
			title: "Count the habits",
			web_url: "https://github.com/Adamniels/Personal-platform/issues/4",
			missing: ["Which page shows the count"],
			refused_at: minutesAgo(5),
		};
	}

	function everything(): WaitingList {
		return list({
			count: 4,
			cards: [
				waitingCard(),
				pullCard({ number: 22, title: "The vault", pull_request_number: 41 }),
			],
			own_items: [stop()],
			refused_cards: [refused()],
		});
	}

	function queue() {
		return within(screen.getByRole("navigation", { name: "The queue" }));
	}

	test("the queue lists every item as a row and the first item is open", async () => {
		openWith(answering(everything()));

		await panel().findByRole("navigation", { name: "The queue" });
		// One list, no groups: each item a row with its title, what it is and
		// where, and its word.
		expect(queue().queryAllByRole("region")).toHaveLength(0);
		expect(await rows()).toEqual([
			"Add the empty state Personal-platform · Pull request #40, 2 decisions Merge",
			"The vault Personal-platform · Pull request #41 Merge",
			"Something landed on main that Dev flow did not put there habits · Something landed on main Stopped",
			"Count the habits Personal-platform · Too thin to build Look",
		]);
		const meta = queue().getByText("Personal-platform · Pull request #41");
		expect(meta.className).toMatch(/meta/);
		// The queue has no button; the first item's detail is beside it.
		expect(queue().queryAllByRole("button")).toHaveLength(0);
		expect(panel().getAllByRole("article")).toHaveLength(1);
		expect(await card("Add the empty state")).toBeTruthy();
		expect(
			queue()
				.getByRole("link", { name: /Add the empty state/ })
				.getAttribute("aria-current"),
		).toBe("true");
	});

	test("choosing an item opens it and sets its address", async () => {
		openWith(answering(everything()));
		const push = vi.spyOn(window.history, "pushState");

		const vault = await panel().findByRole("link", { name: /The vault/ });
		fireEvent.click(vault);

		expect(await card("The vault")).toBeTruthy();
		expect(
			panel().queryByRole("article", { name: "Add the empty state" }),
		).toBeNull();
		expect(vault.getAttribute("aria-current")).toBe("true");
		expect(
			queue()
				.getByRole("link", { name: /Add the empty state/ })
				.getAttribute("aria-current"),
		).toBeNull();
		const key = `card/${PROJECT}/22`;
		expect(push).toHaveBeenCalledWith(null, "", `/devflow?item=${key}`);
		expect(window.location.search).toBe(`?item=${key}`);
		expect(vault.getAttribute("href")).toBe(`/devflow?item=${key}`);
		// Each kind has its own key.
		expect(
			queue()
				.getByRole("link", { name: /Add the empty state/ })
				.getAttribute("href"),
		).toBe(`/devflow?item=card/${PROJECT}/${CARD}`);
		expect(
			queue()
				.getByRole("link", { name: /Count the habits/ })
				.getAttribute("href"),
		).toBe(`/devflow?item=refused/${PROJECT}/4`);
		push.mockRestore();
	});

	test("an item's screen has the way back and its place in the queue", async () => {
		openWith(answering(everything()), `/devflow?item=refused/${PROJECT}/4`);
		expect(await card("Count the habits")).toBeTruthy();

		// The inbox is open on the item the address names, the fourth of four.
		const inbox = screen.getByRole("navigation", { name: "The queue" })
			.parentElement as HTMLElement;
		expect(inbox.hasAttribute("data-open")).toBe(true);
		expect(panel().getByText("4 of 4")).toBeTruthy();
		const back = panel().getByRole("link", { name: "Needs you" });
		expect(back.getAttribute("href")).toBe("/devflow");

		fireEvent.click(back);
		expect(window.location.search).toBe("");
		expect(inbox.hasAttribute("data-open")).toBe(false);
		expect(panel().getByText("1 of 4")).toBeTruthy();
	});

	test("an address opens its item, an unknown one the first", async () => {
		openWith(answering(everything()), `/devflow?item=refused/${PROJECT}/4`);
		expect(await card("Count the habits")).toBeTruthy();
		expect(panel().getAllByRole("article")).toHaveLength(1);

		// Back and Forward come back as popstate, and the item follows.
		window.history.pushState(null, "", `/devflow?item=card/${PROJECT}/${CARD}`);
		window.dispatchEvent(new PopStateEvent("popstate"));
		expect(await card("Add the empty state")).toBeTruthy();
		cleanup();

		openWith(answering(everything()), "/devflow?item=card/nobody/1");
		expect(await card("Add the empty state")).toBeTruthy();
		expect(panel().getAllByRole("article")).toHaveLength(1);
	});
});

describe("merging and sending back from the list", () => {
	// jsdom has HTMLDialogElement but neither showModal nor close.
	HTMLDialogElement.prototype.showModal ??= function (this: HTMLDialogElement) {
		this.open = true;
	};
	HTMLDialogElement.prototype.close ??= function (this: HTMLDialogElement) {
		this.open = false;
	};

	/** A request held until the test answers or refuses it. */
	function held() {
		let answer = () => {};
		let refuse: (error: unknown) => void = () => {};
		const promise = new Promise<void>((resolve, reject) => {
			answer = resolve;
			refuse = reject;
		});
		return { promise, answer, refuse };
	}

	/** A feature ready for the owner, offered for merging. */
	function ready(): WaitingList["features"][number] {
		return {
			project_id: PROJECT,
			project_name: "Personal-platform",
			owner: "Adamniels",
			number: 8,
			title: "The vault",
			web_url: "https://github.com/Adamniels/Personal-platform/issues/8",
			state: "ready",
			reason: null,
			pull_request_number: 51,
			pull_request_url:
				"https://github.com/Adamniels/Personal-platform/pull/51",
			review: null,
			unanswered: 0,
			changed_at: minutesAgo(1),
			merge: { into: "main", head_commit: "9".repeat(40) },
			ci_failure: null,
		};
	}

	/** The tab with `first` listed, linked, the list read again answering
	 * what `show` was last given. */
	function openActing(first: WaitingList, acting: Partial<ActionsApi>) {
		window.history.pushState(null, "", "/devflow");
		let answer = first;
		const loadWaiting = vi.fn(() => Promise.resolve(answer));
		render(
			<App
				loadStatus={() =>
					Promise.resolve({
						code_host: "fake",
						github: { state: "linked", login: "octo-owner" },
					})
				}
				projects={{
					loadProjects: () => Promise.resolve([]),
					loadRepositories: () => new Promise(() => {}),
					connect: () => Promise.resolve(),
				}}
				waiting={{ loadWaiting, refresh: () => Promise.resolve() }}
				actions={{
					resume: () => Promise.resolve(),
					runCardAgain: () => Promise.resolve(),
					dropCard: () => Promise.resolve(),
					runFeatureAgain: () => Promise.resolve(),
					mergeCard: () => Promise.resolve(),
					sendBackCard: () => Promise.resolve(),
					loadFeatureMerge: () =>
						Promise.resolve({
							number: 8,
							title: "The vault",
							into: "main",
							pull_request: {
								number: 51,
								url: "https://github.com/Adamniels/Personal-platform/pull/51",
							},
							head_commit: "9".repeat(40),
							review: "approved",
							open_findings: [],
							unanswered: 0,
						}),
					mergeFeature: () => Promise.resolve(),
					sendBackFeature: () => Promise.resolve(),
					answerCard: () => Promise.resolve(),
					...acting,
				}}
				now={() => NOW}
			/>,
		);
		return {
			loadWaiting,
			show: (next: WaitingList) => {
				answer = next;
			},
		};
	}

	const READ = { timeout: 3_000 };

	test("a merge on waiting for you is locked until its item is gone", async () => {
		const card = held();
		const feature = held();
		const mergeCard = vi.fn(() => card.promise);
		const mergeFeature = vi.fn(() => feature.promise);
		const { show } = openActing(
			list({ cards: [pullCard()], features: [ready()] }),
			{
				mergeCard,
				mergeFeature,
			},
		);

		// A card: the dialog says "Merging…" and stays, Cancel or not, and its
		// Send back is locked.
		let detail = within(await choose("Card 21"));
		fireEvent.click(detail.getByRole("button", { name: "Merge" }));
		let dialog = screen.getByRole("dialog", { name: "Merge #321 into main?" });
		fireEvent.click(within(dialog).getByRole("button", { name: "Merge" }));
		await within(dialog).findByRole("button", { name: "Merging…" });
		fireEvent.click(within(dialog).getByRole("button", { name: "Cancel" }));
		expect(screen.getByRole("dialog")).toBe(dialog);
		expect(
			(detail.getByRole("button", { name: "Send back" }) as HTMLButtonElement)
				.disabled,
		).toBe(true);
		expect(mergeCard).toHaveBeenCalledTimes(1);

		// Answered: the dialog closes, and Merge says "Updating…" and cannot
		// be pressed while the list still holds the card.
		card.answer();
		await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
		const updating = detail.getByRole("button", { name: "Updating…" });
		expect(updating.getAttribute("aria-disabled")).toBe("true");
		fireEvent.click(updating);
		expect(screen.queryByRole("dialog")).toBeNull();

		// Another item can be used meanwhile; coming back still shows it.
		detail = within(await choose("The vault"));
		fireEvent.click(detail.getByRole("button", { name: "Merge into main" }));
		dialog = await screen.findByRole("dialog", {
			name: "Merge feature #8 into main?",
		});
		fireEvent.click(within(dialog).getByRole("button", { name: "Merge" }));
		await within(dialog).findByRole("button", { name: "Merging…" });
		expect(
			(
				detail.getByRole("button", {
					name: "Send the whole feature back",
				}) as HTMLButtonElement
			).disabled,
		).toBe(true);
		feature.answer();
		await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
		expect(
			detail
				.getByRole("button", { name: "Updating…" })
				.getAttribute("aria-disabled"),
		).toBe("true");
		detail = within(await choose("Card 21"));
		expect(detail.getByRole("button", { name: "Updating…" })).toBeTruthy();
		expect(screen.queryByText("Merged #321")).toBeNull();

		// Gone from the list: each toast is said, though its item is gone.
		show(list({ features: [ready()] }));
		expect(await screen.findByText("Merged #321", {}, READ)).toBeTruthy();
		expect(screen.queryByText("Merged feature #8")).toBeNull();
		show(list());
		expect(await screen.findByText("Merged feature #8", {}, READ)).toBeTruthy();
		expect(mergeCard).toHaveBeenCalledTimes(1);
		expect(mergeFeature).toHaveBeenCalledTimes(1);
	});

	test("sending back says so until it shows", async () => {
		const sent = held();
		const sendBackCard = vi
			.fn<ActionsApi["sendBackCard"]>()
			.mockRejectedValueOnce(
				new ApiError({
					status: 409,
					title: "GitHub refused the comment",
					detail: "GitHub answered 403.",
				}),
			)
			.mockReturnValue(sent.promise);
		const { show } = openActing(list({ cards: [pullCard()] }), {
			sendBackCard,
		});

		const detail = within(await choose("Card 21"));
		fireEvent.click(detail.getByRole("button", { name: "Send back" }));
		const box = detail.getByLabelText(
			"What should the developer change?",
		) as HTMLTextAreaElement;
		fireEvent.change(box, { target: { value: "Name it EmptyList." } });
		fireEvent.click(detail.getByRole("button", { name: "Send" }));

		// Refused: said, the box open with the words, which can be sent again.
		expect((await detail.findByRole("alert")).textContent).toBe(
			"GitHub refused the comment. GitHub answered 403.",
		);
		expect(box.value).toBe("Name it EmptyList.");
		expect(box.readOnly).toBe(false);
		fireEvent.click(detail.getByRole("button", { name: "Send" }));
		expect(detail.queryByRole("alert")).toBeNull();

		// "Sending back…" with the words locked, and Merge locked.
		expect(
			detail
				.getByRole("button", { name: "Sending back…" })
				.getAttribute("aria-busy"),
		).toBe("true");
		expect(box.readOnly).toBe(true);
		expect(
			(detail.getByRole("button", { name: "Merge" }) as HTMLButtonElement)
				.disabled,
		).toBe(true);

		// Answered: the box closes and Send back says "Updating…".
		sent.answer();
		await waitFor(() =>
			expect(
				detail.queryByLabelText("What should the developer change?"),
			).toBeNull(),
		);
		expect(
			detail
				.getByRole("button", { name: "Updating…" })
				.getAttribute("aria-disabled"),
		).toBe("true");

		show(list());
		expect(await screen.findByText("Sent back #321", {}, READ)).toBeTruthy();
	});
});
