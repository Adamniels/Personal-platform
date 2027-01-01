// Each item of "Needs you" on a page of its own: the path back to the list, a decision's page with
// its two answers, and one press to the next item once one is done.
import {
	cleanup,
	fireEvent,
	render,
	screen,
	waitFor,
	within,
} from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, test, vi } from "vitest";
import type { ActionsApi } from "./actions";
import { App } from "./app";
import type { CardStory } from "./card";
import type { DecisionApi } from "./decision-page";
import type { FeatureStory } from "./feature";
import { path } from "./menu.testing";
import type {
	CardItem,
	FeatureDecisionItem,
	WaitingApi,
	WaitingList,
} from "./waiting";

const PROJECT = "11111111-1111-1111-1111-111111111111";
const RUN = "0190a8f0-0000-7000-8000-0000000000aa";
const NOW = Date.parse("2026-11-16T12:00:00Z");
const QUESTION = "Should every list say when it is empty?";
const SECOND = "Should a row show its project?";
const KEY = `decision/${PROJECT}/710/${RUN}/1`;
const SECOND_KEY = `decision/${PROJECT}/711/${RUN}/0`;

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
		run_id: RUN,
		position: 1,
		question: QUESTION,
		chosen: "Show it on every list",
		alternative: "Only on habits",
		why: "The lists look the same",
		reviewer_view: "Agrees: every list has one.",
		can_send_back: true,
		at: new Date(NOW - 20 * 60_000).toISOString(),
		...overrides,
	};
}

const second = () =>
	featureDecision({
		card_number: 711,
		card_title: "Everything that needs you has its own page",
		position: 0,
		question: SECOND,
		at: new Date(NOW - 10 * 60_000).toISOString(),
	});

function pullCard(overrides: Partial<CardItem> = {}): CardItem {
	return {
		project_id: PROJECT,
		project_name: "Personal-platform",
		owner: "Adamniels",
		number: 21,
		title: "Add the empty state",
		web_url: "https://github.com/Adamniels/Personal-platform/issues/21",
		pull_request_number: 40,
		pull_request_url: "https://github.com/Adamniels/Personal-platform/pull/40",
		head_commit: "5".repeat(40),
		base: "main",
		summary: "Added the empty state.",
		decisions: [],
		other_decisions: 0,
		review: null,
		check: { command: "npm test", exit_code: 0, commit: "5".repeat(40) },
		can_merge: true,
		changed_at: new Date(NOW - 60_000).toISOString(),
		screenshots: null,
		reason: null,
		ci_passed: true,
		ci_failure: null,
		...overrides,
	};
}

function list(overrides: Partial<WaitingList> = {}): WaitingList {
	return {
		feature_decisions: [],
		steps: [],
		later: [],
		count: 0,
		needs_relink: false,
		stopped_cards: [],
		stopped_features: [],
		refused_cards: [],
		question_cards: [],
		failing_projects: [],
		setup_projects: [],
		setup_runs: [],
		features: [],
		projects: [
			{
				id: PROJECT,
				owner: "Adamniels",
				name: "Personal-platform",
				last_success_at: new Date(NOW - 60_000).toISOString(),
				stale: false,
				failing: false,
			},
		],
		own_items: [],
		cards: [],
		decisions: [],
		...overrides,
	};
}

type Opened = {
	decisions: {
		answerFine: ReturnType<typeof vi.fn>;
		sendBackDecision: ReturnType<typeof vi.fn>;
	};
	mergeCard: ReturnType<typeof vi.fn>;
};

/** The page at `address`, the list `first` until an answer, then `after`. */
function open(
	address: string,
	first: WaitingList,
	{
		after = first,
		loadCard = () => Promise.resolve(null),
		loadFeature = () => Promise.resolve(null),
	}: {
		after?: WaitingList;
		loadCard?: (project: string, number: number) => Promise<CardStory | null>;
		loadFeature?: (
			project: string,
			number: number,
		) => Promise<FeatureStory | null>;
	} = {},
): Opened {
	let current = first;
	window.history.pushState(null, "", address);
	const waiting: WaitingApi = {
		loadWaiting: () => Promise.resolve(current),
		refresh: () => Promise.resolve(),
	};
	const answerFine = vi.fn(async () => {
		current = after;
		return { answer: "fine", answered_at: new Date(NOW).toISOString() };
	});
	const sendBackDecision = vi.fn(async () => {
		current = after;
	});
	const mergeCard = vi.fn(async () => {
		current = after;
	});
	const decisions: DecisionApi = { answerFine, sendBackDecision };
	const actions: ActionsApi = {
		resume: () => Promise.resolve(),
		runCardAgain: () => Promise.resolve(),
		dropCard: () => Promise.resolve(),
		runFeatureAgain: () => Promise.resolve(),
		mergeCard,
		sendBackCard: () => Promise.resolve(),
		loadFeatureMerge: () => Promise.reject(new Error("not offered")),
		mergeFeature: () => Promise.resolve(),
		sendBackFeature: () => Promise.resolve(),
		answerCard: () => Promise.resolve(),
	};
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
			waiting={waiting}
			actions={actions}
			decisions={decisions}
			card={{
				loadCard,
				loadRunLog: () => new Promise(() => {}),
				runNow: () => Promise.resolve(),
				backToSchedule: () => Promise.resolve(),
			}}
			feature={{
				loadFeature,
				loadFeatureMerge: () => Promise.reject(new Error("not offered")),
				mergeFeature: () => Promise.resolve(),
				sendBack: () => Promise.resolve(),
				sendBackCard: () => Promise.resolve(),
				askForCopy: () => Promise.resolve(),
				closeCopy: () => Promise.resolve(),
				giveMoreTime: () => Promise.resolve(),
				runFeatureAgain: () => Promise.resolve(),
				runNow: () => Promise.resolve(),
				backToSchedule: () => Promise.resolve(),
				loadRunLog: () => new Promise(() => {}),
			}}
			now={() => NOW}
		/>,
	);
	return {
		decisions: { answerFine, sendBackDecision },
		mergeCard,
	};
}

const main = () => within(screen.getByRole("main"));

async function title(text: string) {
	return screen.findByRole("heading", { level: 1, name: text });
}

// jsdom has HTMLDialogElement but neither showModal nor close.
beforeEach(() => {
	HTMLDialogElement.prototype.showModal = function showModal() {
		this.open = true;
	};
	HTMLDialogElement.prototype.close = function close() {
		this.open = false;
	};
});

afterEach(cleanup);

describe("an item's own page", () => {
	test("an item is alone on its page with a path back to the list", async () => {
		open(
			"/devflow",
			list({ cards: [pullCard()], feature_decisions: [featureDecision()] }),
		);

		// The list is the page: its rows and no item beside them.
		const queue = await screen.findByRole("navigation", { name: "The queue" });
		expect(main().queryAllByRole("article")).toHaveLength(0);
		expect(
			screen.getByRole("heading", { level: 1, name: "Needs you" }),
		).toBeTruthy();

		fireEvent.click(
			within(queue).getByRole("link", { name: /^Add the empty state / }),
		);

		// The item alone, at its address, titled by its own title, with the
		// path "Needs you / Card".
		expect(await title("Add the empty state")).toBeTruthy();
		expect(window.location.search).toBe(`?item=card/${PROJECT}/21`);
		expect(screen.queryByRole("navigation", { name: "The queue" })).toBeNull();
		expect(main().getAllByRole("article")).toHaveLength(1);
		expect(
			main().getByRole("article", { name: "Add the empty state" }),
		).toBeTruthy();
		expect(path()).toEqual([
			["Needs you", "/devflow"],
			["Card", null],
		]);

		// The path leads back to the list.
		fireEvent.click(
			within(
				screen.getByRole("navigation", { name: "Where you are" }),
			).getByRole("link", { name: "Needs you" }),
		);
		expect(
			await screen.findByRole("navigation", { name: "The queue" }),
		).toBeTruthy();
		expect(window.location.search).toBe("");
		expect(main().queryAllByRole("article")).toHaveLength(0);
	});

	test("an address no item has shows the list", async () => {
		open("/devflow?item=card/nobody/1", list({ cards: [pullCard()] }));

		expect(
			await screen.findByRole("navigation", { name: "The queue" }),
		).toBeTruthy();
		expect(main().queryAllByRole("article")).toHaveLength(0);
	});
});

describe("a decision's page", () => {
	test("a decision shows what was chosen, why, the other option and the reviewer", async () => {
		open(
			`/devflow?item=${KEY}`,
			list({ feature_decisions: [featureDecision()] }),
		);

		// Its question is the title; the path says it is a decision.
		expect(await title(QUESTION)).toBeTruthy();
		expect(path()).toEqual([
			["Needs you", "/devflow"],
			["Decision", null],
		]);

		const decision = within(
			main().getByRole("article", { name: "The decision" }),
		);
		const part = (label: string) =>
			decision.getByRole("region", { name: label }).textContent;
		expect(part("What the agent chose")).toBe(
			"What the agent choseShow it on every list",
		);
		expect(part("Why")).toBe("WhyThe lists look the same");
		expect(part("The other option")).toBe("The other optionOnly on habits");
		expect(part("The reviewer")).toBe(
			"The reviewerAgrees: every list has one.",
		);
		// A line to its card and its feature.
		expect(
			decision
				.getByRole("link", {
					name: "#710 One list of everything that needs you",
				})
				.getAttribute("href"),
		).toBe(`/devflow/projects/${PROJECT}/cards/710`);
		expect(
			decision
				.getByRole("link", { name: "Find your way around" })
				.getAttribute("href"),
		).toBe(`/devflow/projects/${PROJECT}/features/701`);

		// Beside it, the answer, in the needs you outline while open.
		const answer = main().getByRole("article", { name: "Your answer" });
		expect(within(answer).getByText("Needs you")).toBeTruthy();
		const keep = within(answer).getByRole("button", {
			name: "Keep the agent's choice",
		});
		expect(keep.className).toMatch(/primary/);
		// Send back can be pressed once something is written.
		const send = within(answer).getByRole("button", { name: "Send back" });
		expect(send).toHaveProperty("disabled", true);
		fireEvent.change(
			within(answer).getByRole("textbox", {
				name: "Or say what should change",
			}),
			{ target: { value: "Only on the habits list." } },
		);
		expect(send).toHaveProperty("disabled", false);
	});

	test("a decision of a card not landed is only kept", async () => {
		open(
			`/devflow?item=${KEY}`,
			list({ feature_decisions: [featureDecision({ can_send_back: false })] }),
		);
		expect(await title(QUESTION)).toBeTruthy();
		const answer = within(main().getByRole("article", { name: "Your answer" }));
		expect(
			answer.getByRole("button", { name: "Keep the agent's choice" }),
		).toBeTruthy();
		// Send back is not offered, since the route would refuse it; a line says when it can be.
		expect(answer.queryByRole("button", { name: "Send back" })).toBeNull();
		expect(
			answer.queryByRole("textbox", { name: "Or say what should change" }),
		).toBeNull();
		expect(
			answer.getByText(
				"It can be sent back once its card has landed in the feature's branch.",
			),
		).toBeTruthy();
	});

	test("the list's old key for a decision still opens it", async () => {
		open(
			`/devflow?item=decide/${PROJECT}/${RUN}/1`,
			list({ feature_decisions: [featureDecision()] }),
		);
		expect(await title(QUESTION)).toBeTruthy();
		expect(
			main().getByRole("button", { name: "Keep the agent's choice" }),
		).toBeTruthy();
	});

	test("an open decision read from its feature is sent back only once its card landed", async () => {
		const loadCard = vi.fn(() =>
			Promise.resolve({
				feature: { number: 701, title: "Find your way around" },
			} as CardStory),
		);
		const loadFeature = vi.fn(() =>
			Promise.resolve({
				number: 701,
				title: "Find your way around",
				cards: [
					{
						number: 710,
						title: "One list of everything that needs you",
						can_send_back: false,
						decisions: [
							{
								run_id: RUN,
								position: 1,
								question: QUESTION,
								chosen: "Show it on every list",
								alternative: null,
								why: null,
								reviewer_view: null,
								answer: null,
							},
						],
					},
				],
			} as unknown as FeatureStory),
		);
		open(`/devflow?item=${KEY}`, list(), { loadCard, loadFeature });

		expect(await title(QUESTION)).toBeTruthy();
		const answer = within(main().getByRole("article", { name: "Your answer" }));
		expect(
			answer.getByRole("button", { name: "Keep the agent's choice" }),
		).toBeTruthy();
		expect(answer.queryByRole("button", { name: "Send back" })).toBeNull();
	});

	test("an answered decision the list no longer holds is read from its feature", async () => {
		const loadCard = vi.fn(() =>
			Promise.resolve({
				feature: { number: 701, title: "Find your way around" },
			} as CardStory),
		);
		const loadFeature = vi.fn(() =>
			Promise.resolve({
				number: 701,
				title: "Find your way around",
				cards: [
					{
						number: 710,
						title: "One list of everything that needs you",
						decisions: [
							{
								run_id: RUN,
								position: 1,
								question: QUESTION,
								chosen: "Show it on every list",
								alternative: "Only on habits",
								why: "The lists look the same",
								reviewer_view: null,
								answer: {
									answer: "sent_back",
									answered_at: new Date(NOW).toISOString(),
								},
							},
						],
					},
				],
			} as unknown as FeatureStory),
		);
		open(`/devflow?item=${KEY}`, list(), { loadCard, loadFeature });

		expect(await title(QUESTION)).toBeTruthy();
		expect(loadCard).toHaveBeenCalledWith(PROJECT, 710);
		expect(loadFeature).toHaveBeenCalledWith(PROJECT, 701);
		const answer = main().getByRole("article", { name: "Your answer" });
		expect(answer.textContent).toContain(
			"You sent it back. An agent fixes it.",
		);
		expect(within(answer).queryByText("Needs you")).toBeNull();
		expect(
			within(answer).queryByRole("button", { name: "Keep the agent's choice" }),
		).toBeNull();
		expect(
			main().getByRole("link", { name: "Find your way around" }),
		).toBeTruthy();
	});
});

describe("after an answer", () => {
	test("an answered item offers the next one", async () => {
		const { decisions } = open(
			`/devflow?item=${KEY}`,
			list({ feature_decisions: [featureDecision(), second()] }),
			{ after: list({ feature_decisions: [second()] }) },
		);

		fireEvent.click(
			await main().findByRole("button", { name: "Keep the agent's choice" }),
		);
		await waitFor(() =>
			expect(decisions.answerFine).toHaveBeenCalledWith(PROJECT, 701, RUN, 1),
		);

		// The page stays, says the answer, loses its outline, and offers the
		// next item.
		const answer = main().getByRole("article", { name: "Your answer" });
		expect(
			await within(answer).findByText("You kept the agent's choice."),
		).toBeTruthy();
		expect(within(answer).queryByText("Needs you")).toBeNull();
		expect(within(answer).getAllByRole("button")).toHaveLength(1);
		expect(await screen.findByText("Kept the agent's choice")).toBeTruthy();
		// Still there once the list is read again without it.
		expect(
			screen.getByRole("heading", { level: 1, name: QUESTION }),
		).toBeTruthy();

		fireEvent.click(
			within(answer).getByRole("button", { name: `Next: ${SECOND}` }),
		);
		expect(await title(SECOND)).toBeTruthy();
		expect(window.location.search).toBe(`?item=${SECOND_KEY}`);
	});

	test("the last one leads back to the list", async () => {
		const { decisions } = open(
			`/devflow?item=${SECOND_KEY}`,
			list({ feature_decisions: [second()] }),
			{ after: list() },
		);

		const answer = within(
			await main().findByRole("article", { name: "Your answer" }),
		);
		fireEvent.change(
			answer.getByRole("textbox", { name: "Or say what should change" }),
			{
				target: { value: "Show it on the card's page." },
			},
		);
		fireEvent.click(answer.getByRole("button", { name: "Send back" }));
		await waitFor(() =>
			expect(decisions.sendBackDecision).toHaveBeenCalledWith(
				PROJECT,
				701,
				RUN,
				0,
				"Show it on the card's page.",
			),
		);
		// The answer card is drawn anew, answered.
		const answered = within(
			await main().findByRole("article", { name: "Your answer" }),
		);
		expect(
			await answered.findByText("You sent it back. An agent fixes it."),
		).toBeTruthy();

		fireEvent.click(answered.getByRole("button", { name: "Back to the list" }));
		expect(window.location.search).toBe("");
		expect(await main().findByText("Nothing needs you")).toBeTruthy();
	});

	test("a merged card offers the next item in its place", async () => {
		const { mergeCard } = open(
			`/devflow?item=card/${PROJECT}/21`,
			list({ cards: [pullCard()], feature_decisions: [featureDecision()] }),
			{ after: list({ feature_decisions: [featureDecision()] }) },
		);

		const card = within(
			await main().findByRole("article", { name: "Add the empty state" }),
		);
		await waitFor(() =>
			expect(card.getByRole("button", { name: "Merge" })).toHaveProperty(
				"disabled",
				false,
			),
		);
		fireEvent.click(card.getByRole("button", { name: "Merge" }));
		fireEvent.click(
			within(await screen.findByRole("dialog")).getByRole("button", {
				name: "Merge",
			}),
		);
		await waitFor(() => expect(mergeCard).toHaveBeenCalled());

		// The card left the list, and its page says so, with the next.
		const done = await main().findByRole("article", { name: "Done" });
		expect(done.textContent).toContain("This no longer needs you.");
		expect(
			screen.getByRole("heading", { level: 1, name: "Add the empty state" }),
		).toBeTruthy();
		fireEvent.click(
			within(done).getByRole("button", { name: `Next: ${QUESTION}` }),
		);
		expect(await title(QUESTION)).toBeTruthy();
	});
});
