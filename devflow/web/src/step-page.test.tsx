// One of the owner's own steps on its page under its project, a card's page in owner_step: what
// to do, Mark as done, a step that waits, and one written by someone not trusted.
import {
	cleanup,
	fireEvent,
	render,
	screen,
	waitFor,
	within,
} from "@testing-library/react";
import { afterEach, describe, expect, test, vi } from "vitest";
import { App } from "./app";
import type { CardStory } from "./card";
import type { StepApi, StepView } from "./needs-you-item";
import { cardPath } from "./sections";

const PROJECT = "11111111-1111-1111-1111-111111111111";
const URL = "https://github.com/Adamniels/Fodr/issues/4";

/** The card a step is, as its story answers it: only what its page reads. */
const card = {
	number: 4,
	repository: "Adamniels/Fodr",
	title: "Rotate the keys",
	web_url: URL,
	state: "owner_step",
	reason: "Your step, by the label owner-task",
	pull_request: null,
	feature: null,
	ci_failures: [],
	runs: [],
} as unknown as CardStory;

function step(overrides: Partial<StepView> = {}): StepView {
	return {
		project_id: PROJECT,
		project_name: "Fodr",
		owner: "Adamniels",
		number: 4,
		title: "Rotate the keys",
		web_url: URL,
		feature: null,
		waits: null,
		done: false,
		text: "1. Open the vault\n2. Run `vault rotate`\n\n```sh\nvault status\n```",
		not_trusted: null,
		...overrides,
	};
}

function open(steps: StepApi) {
	window.history.pushState(null, "", cardPath(PROJECT, 4));
	render(
		<App
			loadStatus={() =>
				Promise.resolve({
					code_host: "fake",
					github: { state: "linked", login: "octo-owner" },
				})
			}
			waiting={{
				loadWaiting: () => new Promise(() => {}),
				refresh: () => Promise.resolve(),
			}}
			card={{
				loadCard: () => Promise.resolve(card),
				loadRunLog: () => new Promise(() => {}),
				runNow: () => Promise.resolve(),
				backToSchedule: () => Promise.resolve(),
			}}
			steps={steps}
		/>,
	);
}

/** The step's article, named by the page's title. */
const article = () => screen.findByRole("article", { name: "Rotate the keys" });

afterEach(() => {
	cleanup();
	localStorage.clear();
});

describe("a step's page", () => {
	test("says what to do, with no runs, and Mark as done closes it", async () => {
		let done = false;
		const markStepDone = vi.fn(async () => {
			done = true;
		});
		open({
			loadStep: async () => step({ done }),
			markStepDone,
		});

		const page = await article();
		const what = await within(page).findByRole("region", {
			name: "What to do",
		});
		expect(within(what).getAllByRole("checkbox")).toHaveLength(2);
		expect(within(what).getByRole("button", { name: "Copy" })).toBeTruthy();
		expect(screen.queryByText(/Run now/)).toBeNull();
		expect(screen.queryByText(/tokens/i)).toBeNull();
		expect(
			within(page).getByRole("link", { name: "Open the issue on GitHub" }),
		).toHaveProperty("href", URL);

		fireEvent.click(within(page).getByRole("button", { name: "Mark as done" }));
		await waitFor(() => expect(markStepDone).toHaveBeenCalledWith(PROJECT, 4));
		expect(
			await screen.findByText(
				"Rotate the keys is done.",
				{},
				{ timeout: 3000 },
			),
		).toBeTruthy();
	});

	test("one that waits shows what it says and what it waits for, with no button", async () => {
		open({
			loadStep: async () => step({ waits: "Waits for Read the sub-issues" }),
			markStepDone: vi.fn(),
		});

		const page = await article();
		await within(page).findByRole("region", { name: "What to do" });
		expect(page.textContent).toContain("Waits for Read the sub-issues.");
		expect(within(page).getByText("Later")).toBeTruthy();
		expect(
			within(page).queryByRole("button", { name: "Mark as done" }),
		).toBeNull();
	});

	test("one written or edited by someone not trusted says who, and links to GitHub", async () => {
		open({
			loadStep: async () => step({ text: null, not_trusted: "octo-stranger" }),
			markStepDone: vi.fn(),
		});

		const page = await article();
		expect(
			await within(page).findByText(
				/This was written or edited by octo-stranger, who is not a trusted account\./,
			),
		).toBeTruthy();
		expect(
			within(page).getByRole("link", { name: "Read it on GitHub." }),
		).toHaveProperty("href", URL);
		expect(
			within(page).queryByRole("region", { name: "What to do" }),
		).toBeNull();
		expect(within(page).queryAllByRole("checkbox")).toHaveLength(0);
	});
});
