import { ToastProvider } from "@platform/ui";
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
import type { Board, BoardCard } from "./board";
import { EVERY_MS, type Machine } from "./machines";
import { path, pressMenu } from "./menu.testing";
import {
	BOARD_EVERY_MS,
	CHOOSE_WHERE,
	FINISHES_FIRST,
	heldNotice,
	LEAVE_UNSAVED,
	leavingLine,
	MEMORY_RANGE,
	NO_WORKER,
	NOT_READ,
	type Placement,
	type PlacementRequest,
	ProjectPage,
	type ProjectPageProps,
	QUIET_MS,
	RETRY_ASKED,
	RETRY_FAILED,
	type Slot,
	sinceWhen,
	type Worker,
	type WorkerList,
	wallClock,
} from "./project";
import styles from "./project.module.css";
import css from "./project.module.css?raw";

import type { Project } from "./projects";
import type { ProjectSchedules, SchedulesRequest } from "./schedules";
import type { ProjectSettings, SettingsRequest } from "./settings";
import {
	CHECK_RUNNING,
	CHOOSE_WHERE_SETUP,
	COMMENT_ON_PULL,
	COMMENT_RUNS_AGAIN,
	NEWER_FAILED,
	NO_DEVFLOW,
	NOT_ACCEPTED,
	PRESET_MEANINGS,
	type ProjectSetup,
	RUN_SETUP_AGAIN,
	SEND_BACK,
	SEND_BACK_LABEL,
	SENT_BACK_RUN,
	SETTINGS_PROPOSED,
	SETTINGS_SAVE_ONCE,
	type SetupCheck,
	type SetupProposal,
	STEP_DONE,
	STEP_NOW,
	STEP_TITLES,
	STEP_TO_COME,
	setupWorkerLine,
	TRIAL_BUILDING,
	trialRunningLine,
} from "./setup";
import { NOTHING_LISTED, type ProjectValueList, VALUES_LINE } from "./values";

// jsdom has HTMLDialogElement and its `open` attribute, but neither showModal
// nor close, as in projects.test.tsx.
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
afterEach(() => {
	vi.useRealTimers();
});

const ID = "0190a8f0-0000-7000-8000-000000000001";
const NOW = Date.parse("2026-11-17T12:00:00Z");

const PLATFORM: Project = {
	id: ID,
	installation_id: 41,
	repository_id: 9001,
	owner: "Adamniels",
	name: "Personal-platform",
	created_at: "2026-11-16T10:00:00+00:00",
	last_read_at: "2026-11-17T11:58:00+00:00",
	paused_at: null,
	summary: {
		cards: { needs_you: 0, in_progress: 0, queued: 0, done: 0 },
		workers: {
			count: 0,
			online: 0,
			working: false,
			problems: 0,
			held: null,
			cannot_run: null,
		},
		setting_up: null,
		feature: null,
	},
};

/** When the header's Pause paused the project. */
const PAUSED_AT = "2026-11-17T12:00:00+00:00";

/** How long a worker may go unheard before WorkerStates calls it a problem. */
const HEARD_MS = 2 * 60_000;

/** A worker as the route gives it: free while heard from in the last two
 * minutes of NOW, else a problem, not heard from since, as WorkerStates says. */
const worker = (name: string, lastSeen: string): Worker => ({
	id: `0190a8f0-0000-7000-8000-0000000000${name.length}${name.length}`,
	name,
	recipe_version: "3",
	base_image: "platform-hosted/devflow-worker:2026.11.17",
	first_seen_at: "2026-11-17T09:00:00+00:00",
	last_seen_at: lastSeen,
	rebuild: null,
	machine_name: "mac-mini",
	slot_kind: "worker",
	slot_number: 1,
	run: null,
	doing:
		NOW - Date.parse(lastSeen) < HEARD_MS
			? { state: "free" }
			: { state: "problem", reason: "not_heard", since: lastSeen },
});

const DAY_MS = 24 * 60 * 60 * 1000;

/** A worker named `name`, last seen at `at`, with an id of its own. */
const seen = (name: string, at: number): Worker => ({
	...worker(name, new Date(at).toISOString()),
	id: `0190a8f0-0000-7000-8000-${name.padEnd(12, "0").slice(0, 12)}`,
});

/** The Workers card's big number and its caption, as one line. */
const countLine = (card: HTMLElement) =>
	Array.from(card.querySelector(`.${styles.counted}`)?.children ?? [])
		.map((part) => part.textContent)
		.join(" ");

/** A worker's name in its technical details. */
const nameOf = (row: Element) =>
	row.querySelector(`.${styles.runs} > .${styles.mono}`)?.textContent;

/** Each worker's details under "Technical details", folded. */
const detailsList = () =>
	screen.getByRole("list", { name: "Each worker's details", hidden: true });

/** The "Old workers" disclosure its summary's text is in. */
const oldWorkers = (summary: HTMLElement) =>
	summary.closest("details") as HTMLDetailsElement;

const COLUMN_KEYS = ["backlog", "queued", "in_progress", "needs_you", "done"];

/** A card on the board, in its column, with its line. */
const boardCard = (
	number: number,
	column: string,
	line = "Queued",
): BoardCard => ({
	number,
	title: `Card ${number}`,
	web_url: `https://github.com/Adamniels/Personal-platform/issues/${number}`,
	card: true,
	whole_feature: false,
	column,
	line,
	tags: [],
	actions: [],
	merge: null,
});

/** The cards on their own, a lane the board always has. */
const OWN_LANE: Board["lanes"][number] = {
	kind: "own",
	number: null,
	title: "On their own",
	web_url: null,
	state: null,
	progress: null,
	collapsed: false,
	merged_on: null,
	actions: [],
	cards: [],
};

/** A board of its lanes, each column counting their cards, as the route
 * answers it. */
const boardOf = (lanes: Board["lanes"]): Board => ({
	columns: COLUMN_KEYS.map((key) => ({
		key,
		count: lanes
			.flatMap((lane) => lane.cards)
			.filter((card) => card.column === key).length,
	})),
	lanes,
});

/** One queued card on its own, the board the page's tests read unless
 * they say. */
const ONE_CARD = boardOf([{ ...OWN_LANE, cards: [boardCard(12, "queued")] }]);

const EMPTY: WorkerList = {
	recipe_version: null,
	workers: [],
	slots: [],
	held: null,
};

/** A slot on a machine, wanted, as its machine program last reported it. */
const slot = (
	number: number,
	state: Slot["state"],
	problem: string | null = null,
	more: Partial<Slot> = {},
): Slot => ({
	id: `0190a8f0-0000-7000-8000-00000000050${number}`,
	machine_name: "mac-mini",
	kind: "worker",
	number,
	wanted: true,
	state,
	problem,
	...more,
});

/** A project that runs always, as a new one does. */
const ALWAYS: ProjectSchedules = {
	runs_by: "always",
	time_zone: "Europe/Stockholm",
	schedules: [],
	next_start: null,
	running_until: null,
};

/** A project registered, every step done, with no check to show. */
const REGISTERED: ProjectSetup = {
	state: "registered",
	steps: [
		{ step: "setup", done: true },
		{ step: "recipe", done: true },
		{ step: "settings", done: true },
		{ step: "values", done: true },
		{ step: "worker", done: true },
		{ step: "check", done: true },
	],
	check: null,
	checking: false,
	check_worker: null,
	check_started_at: null,
	problem: null,
	proposal: null,
	can_send_back: false,
	settings_waits: false,
	placed: true,
	setup_machine: "mac-mini",
	setup: null,
};

function renderPage(
	props: Partial<ProjectPageProps> & {
		values?: ProjectValueList;
		list?: Partial<WorkerList>;
		setup?: ProjectSetup;
		schedules?: ProjectSchedules;
		machines?: Machine[];
	} = {},
) {
	// Where its workers run, as Dev flow holds it: a save replaces the list, as
	// the route does, answered with each machine's name and whether it is
	// online.
	const machines: Machine[] = props.machines ?? [];
	let placements: Placement[] = [];
	// When it runs, as Dev flow holds it: a save replaces the mode and the
	// list, as the route does.
	let schedules: ProjectSchedules = props.schedules ?? ALWAYS;
	const list: WorkerList = { ...EMPTY, ...props.list };
	let setup: ProjectSetup = props.setup ?? REGISTERED;
	// The values as Dev flow holds them: a given value is answered as its
	// name and when, never the value, as the route answers it.
	let values: ProjectValueList = props.values ?? { values: [], done: true };
	// The project as Dev flow holds it, paused and continued by the header.
	let project: Project = PLATFORM;
	const api = {
		loadProjects: vi.fn(() => Promise.resolve([project])),
		pauseProject: vi.fn((_id: string, paused: boolean) => {
			project = { ...project, paused_at: paused ? PAUSED_AT : null };
			return Promise.resolve();
		}),
		stopNow: vi.fn((_id: string) => {
			project = { ...project, paused_at: project.paused_at ?? PAUSED_AT };
			return Promise.resolve(2);
		}),
		loadWorkers: vi.fn(() => Promise.resolve(list)),
		retrySlot: vi.fn((_id: string, _slot: string) => Promise.resolve()),
		loadSettings: vi.fn(() =>
			Promise.resolve({
				pickup_label: "devflow",
				hold_label: "devflow-hold",
				attention_label: "devflow-attention",
				review_label: "devflow-review",
				owner_task_label: "owner-task",
				waits_for_owner: "never",
				wait_when_marked: true,
				wait_when_paths: true,
				wait_when_decision: true,
				wait_paths: [],
				trusted_logins: [{ login: "octo-owner", mine: true }],
				model_reading: "opus",
				model_building: "opus",
				model_reviewing: "opus",
				run_minutes: 90,
				run_turns: 200,
				run_budget_usd: 25,
				fix_rounds_card: 3,
				fix_rounds_feature: 3,
				check_minutes: 30,
				questions: true,
				daily_token_budget: null,
				runs_on: "subscription",
				api_daily_usd: null,
				agents_change_ci: false,
				rerun_failed_ci: true,
				worker_memory_gb: 2,
				preset: "custom" as const,
				ci_grant: "not_granted" as const,
				actions_grant: "granted" as const,
			}),
		),
		saveSettings: vi.fn(
			(_id: string, _settings: SettingsRequest): Promise<ProjectSettings> =>
				Promise.reject(new Error("the project page's tests do not save")),
		),
		loadBoard: vi.fn(() => Promise.resolve(ONE_CARD)),
		actOnBoard: vi.fn(() => Promise.resolve()),
		mergeCard: vi.fn(() => Promise.resolve()),
		sendBackCard: vi.fn(() => Promise.resolve()),
		loadSetup: vi.fn(() => Promise.resolve(setup)),
		mergeSetup: vi.fn(() => Promise.resolve()),
		runSetupAgain: vi.fn(() => Promise.resolve()),
		sendSetupBack: vi.fn((_id: string, _comment: string) => Promise.resolve()),
		checkAgain: vi.fn(() => {
			if (setup.check)
				setup = { ...setup, check: { ...setup.check, again_asked: true } };
			return Promise.resolve();
		}),
		loadValues: vi.fn(() => Promise.resolve(values)),
		giveValue: vi.fn((_id: string, name: string, _value: string) => {
			const given = {
				name,
				why: null,
				asked: false,
				set_at: "2026-11-17T12:30:00+00:00",
				problem: null,
			};
			const listed = values.values.some((value) => value.name === name)
				? values.values.map((value) =>
						value.name === name ? { ...value, set_at: given.set_at } : value,
					)
				: [...values.values, given];
			values = {
				values: listed,
				done: listed.every(
					(value) =>
						!value.asked || value.problem !== null || value.set_at !== null,
				),
			};
			return Promise.resolve();
		}),
		removeValue: vi.fn((_id: string, name: string) => {
			values = {
				...values,
				values: values.values.flatMap((value) =>
					value.name !== name
						? [value]
						: value.asked
							? [{ ...value, set_at: null }]
							: [],
				),
			};
			return Promise.resolve();
		}),
		loadSchedules: vi.fn(() => Promise.resolve(schedules)),
		saveSchedules: vi.fn((_id: string, request: SchedulesRequest) => {
			schedules = {
				...schedules,
				runs_by: request.runs_by,
				schedules: request.schedules.map((each) => ({
					...each,
					id: each.id ?? "0190a8f0-0000-7000-8000-000000000199",
				})),
			};
			return Promise.resolve(schedules);
		}),
		saveTimeZone: vi.fn((zone: string) => Promise.resolve(zone)),
		loadMachines: vi.fn(() => Promise.resolve(machines)),
		loadPlacements: vi.fn(() => Promise.resolve(placements)),
		savePlacements: vi.fn((_id: string, request: PlacementRequest[]) => {
			placements = request.map((each) => {
				const machine = machines.find((m) => m.id === each.machine_id);
				return {
					machine_id: each.machine_id ?? "",
					name: machine?.name ?? "",
					online: machine?.online ?? false,
					workers: each.workers ?? 0,
				};
			});
			return Promise.resolve(placements);
		}),
		saveWorkerMemory: vi.fn((_id: string, gb: number) => Promise.resolve(gb)),
		loadApiKey: vi.fn(() => Promise.resolve({ set: false, given_at: null })),
		disconnect: vi.fn((_id: string) => Promise.resolve()),
		disconnected: vi.fn(),
	};
	const {
		list: _,
		setup: __,
		values: ___,
		schedules: ____,
		machines: _____,
		...rest
	} = props;
	// The toasts the board raises once an action shows, as the app gives them.
	render(
		<ToastProvider>
			<ProjectPage
				id={ID}
				tab={props.tab ?? "board"}
				now={() => NOW}
				{...api}
				{...rest}
			/>
		</ToastProvider>,
	);
	return api;
}

const panel = () => screen.findByRole("article", { name: "Workers" });

/** What holds the project's work back, above its tabs. */
const holds = () =>
	screen.findByRole("region", { name: "What holds its work back" });

/** The page on its Workers tab. */
const renderWorkers = (props: Parameters<typeof renderPage>[0] = {}) =>
	renderPage({ tab: "workers", ...props });

describe("a project's setup", () => {
	const failedCheck: SetupCheck = {
		id: "0190a8f0-0000-7000-8000-00000000c4e1",
		version: "4f6c1c36b0bd2c24e3d5a8f5d8c0e0a3a0e3b9a1",
		commit: "9a1b2c3d4e5f60718293a4b5c6d7e8f901234567",
		passed: false,
		exit_code: 1,
		output: "npm test\nFAIL src/list.test.ts\nTests: 1 failed, 11 passed",
		pictures: [],
		pictures_note: null,
		checked_at: "2026-11-17T11:40:00+00:00",
		again_asked: false,
	};

	const failed: ProjectSetup = {
		state: "setting_up",
		steps: [
			{ step: "setup", done: true },
			{ step: "recipe", done: true },
			{ step: "settings", done: true },
			{ step: "values", done: true },
			{ step: "worker", done: true },
			{ step: "check", done: false },
		],
		check: failedCheck,
		checking: false,
		check_worker: null,
		check_started_at: null,
		problem: null,
		proposal: null,
		can_send_back: false,
		settings_waits: false,
		placed: true,
		setup_machine: "mac-mini",
		setup: null,
	};

	const HEAD = "9b1c0de4f6c1c36b0bd2c24e3d5a8f5d8c0e0a3a";

	/** A project with no .devflow/, its setup run approved and waiting. */
	const waiting: ProjectSetup = {
		state: "setting_up",
		steps: [
			{ step: "setup", done: false },
			{ step: "recipe", done: false },
			{ step: "settings", done: true },
			{ step: "values", done: true },
			{ step: "worker", done: false },
			{ step: "check", done: false },
		],
		check: null,
		checking: false,
		check_worker: null,
		check_started_at: null,
		problem: ".devflow/Dockerfile is missing.",
		proposal: null,
		can_send_back: false,
		settings_waits: false,
		placed: true,
		setup_machine: "mac-mini",
		setup: {
			number: 1,
			branch: "devflow/setup",
			sent_back: false,
			state: "waiting_for_owner",
			reason: "Approved; it waits for you to merge it",
			pull_request_number: 7,
			pull_request_url: "https://github.com/Adamniels/fodr/pull/7",
			running: false,
			head_commit: HEAD,
			report: {
				summary: "Wrote a recipe with Postgres, and a check that starts it.",
				proposed: {
					preset: "guided",
					why: "Its migrations.",
					paths: [],
					check_minutes: null,
				},
				variables: [
					{ name: "STRIPE_TEST_KEY", why: "The payment tests call Stripe." },
				],
				unsettled: [
					{
						kind: "real_secret",
						detail: "The export tests upload to the real bucket.",
					},
					{
						kind: "containers_in_tests",
						detail: "The integration tests start Redis.",
					},
				],
				decisions: [],
				replies: [],
				handover: "",
			},
			review: {
				verdict: "approve",
				summary: "The recipe installs only Postgres.",
				blocking: 0,
				commit: HEAD,
			},
		},
	};

	test("a project without .devflow/ shows its setup run, where its worker starts and what it could not settle", async () => {
		const { mergeSetup } = renderPage({ setup: waiting });

		const panel = await screen.findByRole("article", { name: "Setting it up" });
		const run = within(panel).getByRole("region", { name: "The setup run" });
		// Why it is due, and the machine its worker starts on, with no command.
		expect(
			within(run).getByText(".devflow/Dockerfile is missing."),
		).toBeTruthy();
		expect(within(run).getByText(setupWorkerLine("mac-mini"))).toBeTruthy();
		expect(within(run).queryByRole("button", { name: /Copy/ })).toBeNull();
		expect(within(run).queryByText(/key/)).toBeNull();
		// Where it is, its review, and its pull request.
		expect(within(run).getByText("Waits for you")).toBeTruthy();
		expect(
			within(run).getByText("Approved; it waits for you to merge it."),
		).toBeTruthy();
		expect(
			within(run).getByText("The recipe installs only Postgres."),
		).toBeTruthy();
		expect(
			within(run)
				.getByRole("link", { name: "Pull request #7" })
				.getAttribute("href"),
		).toBe("https://github.com/Adamniels/fodr/pull/7");
		// What it could not settle, each by its kind.
		const unsettled = within(run).getByRole("list", {
			name: "What it could not settle",
		});
		expect(
			within(unsettled)
				.getAllByRole("listitem")
				.map((item) => item.textContent),
		).toEqual([
			"Needs a real secretThe export tests upload to the real bucket.",
			"Its tests start containersThe integration tests start Redis.",
		]);
		expect(within(run).getByText("STRIPE_TEST_KEY")).toBeTruthy();
		// Merged from the step as the owner, at the commit shown.
		fireEvent.click(within(run).getByRole("button", { name: "Merge" }));
		await waitFor(() => expect(mergeSetup).toHaveBeenCalledWith(ID, HEAD));
	});

	/** The setup's head tried: `trial` its newest trial. */
	const trying = (
		state: string,
		trial: Partial<NonNullable<NonNullable<ProjectSetup["setup"]>["trial"]>>,
	): ProjectSetup => ({
		...waiting,
		setup: {
			...(waiting.setup as NonNullable<ProjectSetup["setup"]>),
			state,
			reason: null,
			pull_request_number: null,
			pull_request_url: null,
			review: null,
			trial: {
				state: "checking",
				commit: HEAD,
				worker: "devflow-fodr-trial",
				started_at: "2026-12-05T10:00:00Z",
				ended_at: null,
				minutes: null,
				exit_code: null,
				output: null,
				...trial,
			},
		},
	});

	test("the setup step shows its trial while it runs, then how it ended", async () => {
		renderPage({
			setup: trying("trying", { state: "building", worker: null }),
		});
		let trial = await screen.findByRole("region", { name: "The trial" });
		expect(within(trial).getByText("Running")).toBeTruthy();
		expect(
			within(trial).getByText(TRIAL_BUILDING, { exact: false }),
		).toBeTruthy();
		cleanup();

		renderPage({ setup: trying("trying", {}) });
		const run = await screen.findByRole("region", { name: "The setup run" });
		expect(within(run).getByText("Being tried")).toBeTruthy();
		trial = within(run).getByRole("region", { name: "The trial" });
		expect(
			within(trial).getByText(
				trialRunningLine("devflow-fodr-trial", "2026-12-05T10:00:00Z"),
				{ exact: false },
			),
		).toBeTruthy();
		expect(
			within(trial).queryByText("Its output, the last 200 lines"),
		).toBeNull();
		cleanup();

		renderPage({
			setup: trying("checking", {
				state: "passed",
				ended_at: "2026-12-05T10:04:00Z",
				minutes: 4,
				exit_code: 0,
				output: "All 12 tests passed",
			}),
		});
		trial = await screen.findByRole("region", { name: "The trial" });
		expect(within(trial).getByText("Passed")).toBeTruthy();
		expect(
			within(trial).getByText("Tried on devflow-fodr-trial: passed in 4 min.", {
				exact: false,
			}),
		).toBeTruthy();
		expect(within(trial).queryByText("All 12 tests passed")).toBeNull();
		cleanup();

		renderPage({
			setup: trying("fixing", {
				state: "failed",
				ended_at: "2026-12-05T10:02:00Z",
				minutes: 2,
				exit_code: 2,
				output: "1 test failed",
			}),
		});
		trial = await screen.findByRole("region", { name: "The trial" });
		expect(within(trial).getByText("Failed")).toBeTruthy();
		expect(
			within(trial).getByText(
				"Tried on devflow-fodr-trial: failed, its check exited with 2.",
				{ exact: false },
			),
		).toBeTruthy();
		expect(within(trial).getByText("1 test failed")).toBeTruthy();
	});

	/** The setup stopped before it had a pull request, twice in a row. */
	const stoppedSetup = (pull: number | null): ProjectSetup => ({
		...waiting,
		setup: {
			...(waiting.setup as NonNullable<ProjectSetup["setup"]>),
			state: "stopped",
			reason:
				"Failed twice in a row: The setup failed: it reached the most turns",
			pull_request_number: pull,
			pull_request_url:
				pull === null ? null : `https://github.com/Adamniels/fodr/pull/${pull}`,
			head_commit: null,
			report: null,
			review: null,
		},
	});

	test("a setup stopped before it had a pull request runs again on a comment from its step", async () => {
		const { runSetupAgain, loadSetup } = renderPage({
			setup: stoppedSetup(null),
		});

		const panel = await screen.findByRole("article", { name: "Setting it up" });
		const run = within(panel).getByRole("region", { name: "The setup run" });
		expect(within(run).getByText("Stopped")).toBeTruthy();
		expect(
			within(run).getByText(
				"Failed twice in a row: The setup failed: it reached the most turns.",
			),
		).toBeTruthy();
		expect(within(run).queryByRole("button", { name: "Merge" })).toBeNull();
		fireEvent.click(within(run).getByRole("button", { name: RUN_SETUP_AGAIN }));
		const send = within(run).getByRole("button", { name: "Send" });
		expect((send as HTMLButtonElement).disabled).toBe(true);
		fireEvent.change(within(run).getByLabelText(COMMENT_RUNS_AGAIN), {
			target: { value: "Use Postgres 16." },
		});
		fireEvent.click(send);
		await waitFor(() =>
			expect(runSetupAgain).toHaveBeenCalledWith(ID, "Use Postgres 16."),
		);
		await waitFor(() => expect(loadSetup).toHaveBeenCalledTimes(2));
	});

	test("a refused comment from the step says why", async () => {
		const { runSetupAgain } = renderPage({ setup: stoppedSetup(null) });
		runSetupAgain.mockImplementation(() =>
			Promise.reject(
				new ApiError({
					status: 409,
					title: "This setup is not run again from here",
					detail:
						"It has a pull request; comment on it on GitHub to run it again.",
				}),
			),
		);

		const run = await screen.findByRole("region", { name: "The setup run" });
		fireEvent.click(within(run).getByRole("button", { name: RUN_SETUP_AGAIN }));
		fireEvent.change(within(run).getByLabelText(COMMENT_RUNS_AGAIN), {
			target: { value: "Again." },
		});
		fireEvent.click(within(run).getByRole("button", { name: "Send" }));
		expect((await within(run).findByRole("alert")).textContent).toBe(
			"This setup is not run again from here. It has a pull request; comment on it on GitHub to run it again.",
		);
	});

	test("a setup stopped with a pull request is run again by a comment on it", async () => {
		renderPage({ setup: stoppedSetup(9) });

		const run = await screen.findByRole("region", { name: "The setup run" });
		expect(within(run).getByText(COMMENT_ON_PULL)).toBeTruthy();
		expect(
			within(run).queryByRole("button", { name: RUN_SETUP_AGAIN }),
		).toBeNull();
	});

	/** The setup step, the first item of the steps. */
	const setupStep = async () => {
		const list = await screen.findByRole("list", { name: "Setup steps" });
		return list.firstElementChild as HTMLElement;
	};

	test("a setup the project no longer needs holds nothing, and its step says why it stopped", async () => {
		// .devflow/ valid on the default branch, the second setup stopped as not
		// needed: the setup step is done, not mine, offers nothing to run it
		// again, and names its branch and why.
		const stopped = stoppedSetup(null);
		renderPage({
			setup: {
				...stopped,
				problem: null,
				steps: stopped.steps.map((each) =>
					each.step === "setup" || each.step === "recipe"
						? { ...each, done: true }
						: each,
				),
				setup: {
					...(stopped.setup as NonNullable<ProjectSetup["setup"]>),
					number: 2,
					branch: "devflow/setup-2",
					reason: "Not needed: .devflow/ on the default branch is valid",
				},
			},
		});
		const step = await setupStep();
		expect(step.getAttribute("aria-current")).toBeNull();
		expect(within(step).queryByText("Needs you")).toBeNull();
		expect(step.textContent).toContain(
			`${STEP_DONE.setup} The setup on devflow/setup-2 stopped: Not needed: .devflow/ on the default branch is valid.`,
		);
		expect(screen.queryByRole("button", { name: RUN_SETUP_AGAIN })).toBeNull();
	});

	test("the setup step shows the run's state, and Merge as the primary when it waits for me", async () => {
		renderPage({ setup: waiting });

		// It waits for me: the current step, mine, with its state, its review,
		// what it proposes, the values its tests need and what it could not
		// settle, and Merge as the page's one primary.
		const step = await setupStep();
		expect(step.getAttribute("aria-current")).toBe("step");
		expect(step.textContent).toContain(STEP_TITLES.setup);
		expect(within(step).getByText("Needs you")).toBeTruthy();
		const run = within(step).getByRole("region", { name: "The setup run" });
		expect(within(run).getByText("Waits for you")).toBeTruthy();
		expect(within(run).getByText("Approved")).toBeTruthy();
		expect(within(run).getByText("What it proposes")).toBeTruthy();
		expect(within(run).getByText("STRIPE_TEST_KEY")).toBeTruthy();
		expect(
			within(run).getByRole("list", { name: "What it could not settle" }),
		).toBeTruthy();
		expect(within(run).getByText(setupWorkerLine("mac-mini"))).toBeTruthy();
		const merge = within(run).getByRole("button", { name: "Merge" });
		expect(merge.className).toMatch(/primary/);
		await screen.findByRole("tablist", { name: "Project" });
		expect(
			screen
				.getAllByRole("button")
				.filter((button) => /primary/.test(button.className))
				.map((button) => button.textContent),
		).toEqual(["Merge"]);
		cleanup();

		// While it works, it is the current step but not mine, with no Merge.
		const working = waiting.setup as NonNullable<ProjectSetup["setup"]>;
		renderPage({
			setup: {
				...waiting,
				setup: { ...working, state: "reviewing", running: true, reason: null },
			},
		});
		const busy = await setupStep();
		expect(busy.getAttribute("aria-current")).toBe("step");
		expect(within(busy).queryByText("Needs you")).toBeNull();
		expect(within(busy).getByText("Running")).toBeTruthy();
		expect(within(busy).queryByRole("button", { name: "Merge" })).toBeNull();
		cleanup();

		// Stopped, it is mine again, with the comment that runs it again.
		renderPage({ setup: stoppedSetup(null) });
		const stopped = await setupStep();
		expect(within(stopped).getByText("Needs you")).toBeTruthy();
		expect(within(stopped).getByText("Stopped")).toBeTruthy();
		expect(
			within(stopped).getByRole("button", { name: RUN_SETUP_AGAIN }),
		).toBeTruthy();
		cleanup();

		// A run sent back from a failed check keeps the setup step open, though
		// .devflow/ on the default branch is still valid, so its Merge is shown.
		renderPage({
			setup: {
				...waiting,
				steps: waiting.steps.map((each) =>
					each.step === "check" ? each : { ...each, done: true },
				),
				setup: { ...working, number: 2, sent_back: true },
			},
		});
		const sentBack = await setupStep();
		expect(sentBack.getAttribute("aria-current")).toBe("step");
		expect(
			within(sentBack).getByRole("button", { name: "Merge" }),
		).toBeTruthy();
	});

	/** A project whose setup run merged its pull request, its recipe read,
	 * and its settings step waiting with a proposal: two of six steps done. */
	const twoDone: ProjectSetup = {
		...REGISTERED,
		state: "setting_up",
		steps: [
			{ step: "setup", done: true },
			{ step: "recipe", done: true },
			{ step: "settings", done: false },
			{ step: "values", done: false },
			{ step: "worker", done: false },
			{ step: "check", done: false },
		],
		proposal: {
			preset: "guided",
			why: "Its migrations are worth a look before they merge.",
			paths: ["migrations/**"],
			check_minutes: null,
		},
		settings_waits: true,
		placed: true,
		setup_machine: "mac-mini",
		setup: {
			...(waiting.setup as NonNullable<ProjectSetup["setup"]>),
			state: "done",
			reason: null,
		},
	};

	/** Each step's circle says its state to assistive technology. */
	const said = (step: HTMLElement) =>
		step.getAttribute("aria-current") === "step"
			? "current"
			: (step.textContent ?? "").startsWith("Done: ")
				? "done"
				: (step.textContent ?? "").startsWith("To come: ")
					? "to come"
					: "unsaid";

	test("the worker step says its machines start the worker, with no command", async () => {
		renderPage({
			setup: {
				...twoDone,
				steps: twoDone.steps.map((each) => ({
					...each,
					done: each.step !== "worker" && each.step !== "check",
				})),
				settings_waits: false,
			},
		});

		const card = await screen.findByRole("article", { name: "Setting it up" });
		expect(within(card).getByText(STEP_NOW.worker as string)).toBeTruthy();
		expect(
			within(card).queryByText(/Start a worker|docker|~\/\.devflow/),
		).toBeNull();
	});

	test("a project setting up shows its steps in place of its cards, the current one open", async () => {
		const { loadBoard } = renderPage({ setup: twoDone });

		const card = await screen.findByRole("article", { name: "Setting it up" });
		// It needs me, so it has the accent border and says so, as its current
		// step does beside its title.
		expect(within(card).getAllByText("Needs you")).toHaveLength(2);
		// The steps bar, on the right: two done of six.
		expect(
			within(card).getByRole("img", { name: "2 of 6 steps done" }),
		).toBeTruthy();
		// The six steps in the route's order, titled as the page words them.
		// The list's own items, not those of a list inside a step.
		const list = within(card).getByRole("list", { name: "Setup steps" });
		const items = within(list)
			.getAllByRole("listitem")
			.filter((item) => item.parentElement === list) as HTMLElement[];
		expect(items).toHaveLength(6);
		const titles = ["setup", "recipe", "settings", "values", "worker", "check"];
		items.forEach((item, at) => {
			expect(item.textContent).toContain(STEP_TITLES[titles[at] as string]);
		});
		expect(items.map(said)).toEqual([
			"done",
			"done",
			"current",
			"to come",
			"to come",
			"to come",
		]);
		const [setupStep, recipe, settings, ...rest] = items as [
			HTMLElement,
			HTMLElement,
			HTMLElement,
			...HTMLElement[],
		];
		// Done ones with one line of what happened, and no button.
		expect(setupStep.textContent).toContain("pull request #7");
		expect(recipe.textContent).toContain(STEP_DONE.recipe);
		for (const done of [setupStep, recipe]) {
			expect(within(done).queryAllByRole("button")).toHaveLength(0);
		}
		// The current one is mine, and open.
		expect(within(settings).getByText("Needs you")).toBeTruthy();
		expect(
			within(settings).getByRole("region", { name: "The settings" }),
		).toBeTruthy();
		// The rest muted with what comes there, and no button.
		titles.slice(3).forEach((step, at) => {
			const item = rest[at] as HTMLElement;
			expect(item.textContent).toContain(STEP_TO_COME[step] as string);
			expect(within(item).queryAllByRole("button")).toHaveLength(0);
		});

		// The header says how far, and that the next step is mine.
		expect(document.querySelector("header")?.textContent).toContain(
			"Setting up",
		);
		expect(document.querySelector("header")?.textContent).toContain(
			"No card runs until setup is done: 2 of 6 steps, and the next one is yours.",
		);
		// One primary on the page: the current step's.
		await screen.findByRole("tablist", { name: "Project" });
		const primaries = screen
			.getAllByRole("button")
			.filter((button) => /primary/.test(button.className));
		expect(primaries.map((button) => button.textContent)).toEqual(["Accept"]);
		// Its cards are not shown, nor read.
		expect(screen.queryByRole("region", { name: "Board" })).toBeNull();
		expect(loadBoard).not.toHaveBeenCalled();
		cleanup();

		// Steps need not finish in order: values done before the settings is
		// marked done, while the settings stays the one open.
		renderPage({
			setup: {
				...twoDone,
				steps: twoDone.steps.map((step) =>
					step.step === "values" ? { ...step, done: true } : step,
				),
			},
		});
		const again = await screen.findByRole("list", { name: "Setup steps" });
		const marks = within(again)
			.getAllByRole("listitem")
			.filter((item) => item.parentElement === again)
			.map(said);
		expect(marks).toEqual([
			"done",
			"done",
			"current",
			"done",
			"to come",
			"to come",
		]);
		expect(document.querySelector("header")?.textContent).toContain(
			"No card runs until setup is done: 3 of 6 steps, and the next one is yours.",
		);
		cleanup();

		// A current step that is not mine says no more than how far.
		renderPage({
			setup: {
				...twoDone,
				steps: twoDone.steps.map((step) =>
					step.step === "check" ? step : { ...step, done: true },
				),
				settings_waits: false,
				placed: true,
				setup_machine: "mac-mini",
				checking: true,
			},
		});
		await waitFor(() =>
			expect(document.querySelector("header")?.textContent).toContain(
				"No card runs until setup is done: 5 of 6 steps.",
			),
		);
		const quiet = await screen.findByRole("article", {
			name: "Setting it up",
		});
		expect(within(quiet).queryByText("Needs you")).toBeNull();
	});

	/** A project whose setup run proposed guided and a path, its settings
	 * step waiting. */
	const proposed: ProjectSetup = {
		...REGISTERED,
		state: "setting_up",
		steps: [
			{ step: "setup", done: true },
			{ step: "recipe", done: true },
			{ step: "settings", done: false },
			{ step: "values", done: true },
			{ step: "worker", done: true },
			{ step: "check", done: true },
		],
		proposal: {
			preset: "guided",
			why: "Its migrations are worth a look before they merge.",
			paths: ["migrations/**"],
			check_minutes: 45,
		},
		settings_waits: true,
		placed: true,
		setup_machine: "mac-mini",
	};

	test("the settings step is not offered before the setup's pull request merged", async () => {
		// The setup run proposed its settings and waits for the owner to merge
		// it: the step does not wait yet, so it offers nothing to accept, and
		// the proposal is shown with the run.
		renderPage({
			setup: {
				...waiting,
				steps: waiting.steps.map((step) =>
					step.step === "settings" ? { ...step, done: false } : step,
				),
				proposal: proposed.proposal,
			},
		});

		const run = await screen.findByRole("region", { name: "The setup run" });
		expect(within(run).getByText("What it proposes")).toBeTruthy();
		expect(screen.queryByRole("region", { name: "The settings" })).toBeNull();
		expect(screen.queryByRole("button", { name: "Accept" })).toBeNull();
	});

	test("the settings step shows the proposal with accept and change", async () => {
		const { saveSettings, loadSettings, loadSetup } = renderPage({
			setup: proposed,
		});
		saveSettings.mockImplementation((_id, saved) =>
			Promise.resolve({
				...saved,
				trusted_logins: [{ login: "octo-owner", mine: true }],
				preset: "guided",
			} as ProjectSettings),
		);

		const step = await screen.findByRole("region", { name: "The settings" });
		expect(within(step).getByText(SETTINGS_PROPOSED)).toBeTruthy();
		expect(within(step).getByText("Guided")).toBeTruthy();
		expect(
			within(step).getByText(
				"Its migrations are worth a look before they merge.",
			),
		).toBeTruthy();
		expect(
			within(
				within(step).getByRole("list", { name: "Paths that wait for you" }),
			).getByText("migrations/**"),
		).toBeTruthy();
		expect(within(step).getByText("Longest check")).toBeTruthy();
		expect(within(step).getByText("45 minutes")).toBeTruthy();

		// Accept fills in the preset's settings, the paths and the longest
		// check over the settings as saved, read once more, and saves them
		// through the settings route; the steps are read again, and the summary
		// shows what was saved.
		fireEvent.click(within(step).getByRole("button", { name: "Accept" }));
		await waitFor(() => expect(saveSettings).toHaveBeenCalledTimes(1));
		const [id, saved] = saveSettings.mock.calls[0] as unknown as [
			string,
			Record<string, unknown>,
		];
		expect(id).toBe(ID);
		expect(saved).toMatchObject({
			questions: false,
			waits_for_owner: "sometimes",
			wait_when_marked: true,
			wait_when_paths: true,
			wait_when_decision: true,
			wait_paths: ["migrations/**"],
			check_minutes: 45,
			hold_label: "devflow-hold",
			trusted_logins: ["octo-owner"],
		});
		expect(saved).not.toHaveProperty("preset");
		await waitFor(() => expect(loadSetup).toHaveBeenCalledTimes(2));
		expect(loadSettings).toHaveBeenCalledTimes(2);
	});

	test("a proposal without a longest check leaves the saved one", async () => {
		// The setup run proposed no longest check: the step says nothing of
		// it, and Accept keeps the project's check_minutes as saved.
		const { saveSettings } = renderPage({
			setup: {
				...proposed,
				proposal: {
					...(proposed.proposal as SetupProposal),
					check_minutes: null,
				},
			},
		});
		saveSettings.mockImplementation((_id, saved) =>
			Promise.resolve({
				...saved,
				trusted_logins: [{ login: "octo-owner", mine: true }],
				preset: "guided",
			} as ProjectSettings),
		);

		const step = await screen.findByRole("region", { name: "The settings" });
		expect(within(step).queryByText("Longest check")).toBeNull();
		fireEvent.click(within(step).getByRole("button", { name: "Accept" }));
		await waitFor(() => expect(saveSettings).toHaveBeenCalledTimes(1));
		const [, saved] = saveSettings.mock.calls[0] as unknown as [
			string,
			Record<string, unknown>,
		];
		expect(saved).toMatchObject({ check_minutes: 30 });
	});

	test("the settings step shows the proposal with Accept as the primary, or asks to save the settings once", async () => {
		renderPage({ setup: proposed });

		const step = await screen.findByRole("region", { name: "The settings" });
		// The preset as a section heading, what it means, why and the paths.
		expect(within(step).getByRole("heading", { name: "Guided" }).tagName).toBe(
			"H3",
		);
		expect(
			within(step).getByText(PRESET_MEANINGS.guided as string),
		).toBeTruthy();
		expect(
			within(step).getByText(
				"Its migrations are worth a look before they merge.",
			),
		).toBeTruthy();
		expect(within(step).getByText("migrations/**")).toBeTruthy();
		// Accept as the primary, Edit settings beside it, a link to the
		// project's settings page.
		expect(
			within(step).getByRole("button", { name: "Accept" }).className,
		).toMatch(/primary/);
		const edit = within(step).getByRole("link", { name: "Edit settings" });
		expect(edit.getAttribute("href")).toBe(`/devflow/projects/${ID}/settings`);
		fireEvent.click(edit);
		expect(window.location.pathname).toBe(`/devflow/projects/${ID}/settings`);
		cleanup();

		// Without a proposal: save the settings once, and Edit settings.
		renderPage({ setup: { ...proposed, proposal: null } });
		const once = await screen.findByRole("region", { name: "The settings" });
		expect(within(once).getByText(SETTINGS_SAVE_ONCE)).toBeTruthy();
		expect(within(once).queryByRole("button", { name: "Accept" })).toBeNull();
		expect(
			within(once).getByRole("link", { name: "Edit settings" }),
		).toBeTruthy();
	});

	test("a proposal that is not saved says why", async () => {
		const { saveSettings } = renderPage({ setup: proposed });
		saveSettings.mockImplementation(() =>
			Promise.reject(
				new ApiError({
					status: 422,
					title: "The settings break a rule",
					detail: "wait_paths must not start with /",
				}),
			),
		);

		const step = await screen.findByRole("region", { name: "The settings" });
		fireEvent.click(within(step).getByRole("button", { name: "Accept" }));
		expect((await within(step).findByRole("alert")).textContent).toBe(
			`${NOT_ACCEPTED} The settings break a rule. wait_paths must not start with /`,
		);
	});

	test("a failed check is sent back with a comment", async () => {
		const { sendSetupBack, loadSetup } = renderPage({
			setup: { ...failed, can_send_back: true },
		});

		const check = await screen.findByRole("region", {
			name: "The newest check",
		});
		fireEvent.click(within(check).getByRole("button", { name: SEND_BACK }));
		const send = within(check).getByRole("button", { name: "Send" });
		expect((send as HTMLButtonElement).disabled).toBe(true);
		fireEvent.change(within(check).getByLabelText(SEND_BACK_LABEL), {
			target: { value: "Install Redis for the cache tests." },
		});
		fireEvent.click(send);
		await waitFor(() =>
			expect(sendSetupBack).toHaveBeenCalledWith(
				ID,
				"Install Redis for the cache tests.",
			),
		);
		await waitFor(() => expect(loadSetup).toHaveBeenCalledTimes(2));
	});

	test("a check that cannot be sent back offers no comment", async () => {
		renderPage({ setup: failed });

		const check = await screen.findByRole("region", {
			name: "The newest check",
		});
		expect(within(check).queryByRole("button", { name: SEND_BACK })).toBeNull();
	});

	test("a sent back setup says why its worker is to be started", async () => {
		renderPage({
			setup: {
				...failed,
				setup: {
					number: 2,
					branch: "devflow/setup-2",
					sent_back: true,
					state: "queued",
					reason:
						"You sent the failed check back; an agent writes .devflow/ again next",
					pull_request_number: null,
					pull_request_url: null,
					running: false,
					head_commit: null,
					report: null,
					review: null,
				},
			},
		});

		const run = await screen.findByRole("region", { name: "The setup run" });
		expect(within(run).getByText(SENT_BACK_RUN)).toBeTruthy();
		expect(within(run).queryByText(NO_DEVFLOW)).toBeNull();
	});

	test("Check again asks for another check and says so", async () => {
		const { checkAgain, loadSetup } = renderPage({ setup: failed });
		const panel = await screen.findByRole("article", { name: "Setting it up" });

		fireEvent.click(within(panel).getByRole("button", { name: "Check again" }));

		await waitFor(() => expect(checkAgain).toHaveBeenCalledWith(ID));
		await waitFor(() => expect(loadSetup).toHaveBeenCalledTimes(2));
		expect(
			await within(panel).findByText(
				"Another check was asked for: the next worker on this version runs it.",
			),
		).toBeTruthy();
		expect(
			within(panel).queryByRole("button", { name: "Check again" }),
		).toBeNull();
	});

	test("a running check, and a check's pictures, are shown", async () => {
		renderPage({
			setup: {
				...failed,
				checking: true,
				check: {
					...failedCheck,
					passed: true,
					exit_code: 0,
					pictures: ["home-desktop", "home-phone"],
				},
			},
		});
		const panel = await screen.findByRole("article", { name: "Setting it up" });

		expect(within(panel).getByText(CHECK_RUNNING)).toBeTruthy();
		const pictures = within(
			within(panel).getByRole("list", { name: "The project's address" }),
		).getAllByRole("img");
		expect(pictures.map((picture) => picture.getAttribute("src"))).toEqual([
			`/devflow/api/projects/${ID}/setup/checks/0190a8f0-0000-7000-8000-00000000c4e1/pictures/home-desktop`,
			`/devflow/api/projects/${ID}/setup/checks/0190a8f0-0000-7000-8000-00000000c4e1/pictures/home-phone`,
		]);
		expect(
			within(panel).queryByRole("button", { name: "Check again" }),
		).toBeNull();
	});

	/** A project whose worker said hello and whose check no worker has taken
	 * yet: every step done but the check. */
	const toCheck: ProjectSetup = {
		...failed,
		check: null,
		can_send_back: false,
	};

	test("the setup reads itself again while a step is under way, and stops once every step is done", async () => {
		// Only the intervals are fake, so the queries' own waiting still runs.
		vi.useFakeTimers({ toFake: ["setInterval", "clearInterval"] });
		const loadSetup = vi
			.fn<(id: string) => Promise<ProjectSetup>>()
			.mockResolvedValueOnce(toCheck)
			.mockResolvedValueOnce(toCheck)
			.mockResolvedValue(REGISTERED);
		renderPage({ loadSetup });
		await screen.findByRole("article", { name: "Setting it up" });
		expect(loadSetup).toHaveBeenCalledTimes(1);

		// A step is under way: read again after the interval, and again.
		await vi.advanceTimersByTimeAsync(EVERY_MS - 1);
		expect(loadSetup).toHaveBeenCalledTimes(1);
		await vi.advanceTimersByTimeAsync(1);
		await waitFor(() => expect(loadSetup).toHaveBeenCalledTimes(2));
		await vi.advanceTimersByTimeAsync(EVERY_MS);
		await waitFor(() => expect(loadSetup).toHaveBeenCalledTimes(3));

		// Every step is done: the cards stand in the steps' place, and the
		// setup is not read again.
		await screen.findByRole("region", { name: "Board" });
		expect(screen.queryByRole("article", { name: "Setting it up" })).toBeNull();
		await vi.advanceTimersByTimeAsync(EVERY_MS * 3);
		expect(loadSetup).toHaveBeenCalledTimes(3);
	});

	test("the setup is not read again once the page closes", async () => {
		vi.useFakeTimers({ toFake: ["setInterval", "clearInterval"] });
		const loadSetup = vi.fn(() => Promise.resolve(toCheck));
		renderPage({ loadSetup });
		await screen.findByRole("article", { name: "Setting it up" });

		cleanup();
		await vi.advanceTimersByTimeAsync(EVERY_MS * 2);
		expect(loadSetup).toHaveBeenCalledTimes(1);
	});

	test("a check a worker took shows as running, with its worker and since when, without a reload", async () => {
		vi.useFakeTimers({ toFake: ["setInterval", "clearInterval"] });
		let clock = NOW;
		const started = new Date(NOW - 3 * 60_000).toISOString();
		const loadSetup = vi
			.fn<(id: string) => Promise<ProjectSetup>>()
			.mockResolvedValueOnce(toCheck)
			.mockResolvedValue({
				...toCheck,
				checking: true,
				check_worker: "fodr-1",
				check_started_at: started,
			});
		renderPage({ loadSetup, now: () => clock });
		const panel = await screen.findByRole("article", { name: "Setting it up" });
		expect(within(panel).getByText(STEP_NOW.check as string)).toBeTruthy();
		expect(within(panel).queryByText("Running")).toBeNull();

		// A worker took the check: the next read shows it running, on that
		// worker, since when and for how long.
		await vi.advanceTimersByTimeAsync(EVERY_MS);
		const line = await within(panel).findByText(
			/^Running on fodr-1 since \d{2}:\d{2}, 3 min 0 s$/,
		);
		expect(within(panel).getByText("Running")).toBeTruthy();
		expect(within(panel).queryByText(STEP_NOW.check as string)).toBeNull();
		expect(within(panel).queryByText(CHECK_RUNNING)).toBeNull();

		// Its time ticks each second, as the running list's does.
		clock += 1000;
		await vi.advanceTimersByTimeAsync(1000);
		await waitFor(() => expect(line.textContent).toMatch(/, 3 min 1 s$/));
	});

	test("a failed check shows its output, Check again and Send back with a comment, in place of the cards while setting up and above them once registered", async () => {
		const failing = { ...failed, can_send_back: true };
		const { loadBoard } = renderPage({ setup: failing });

		// Setting up: the check is the current step, mine, with its output,
		// Check again as the primary and Send back with a comment.
		const card = await screen.findByRole("article", { name: "Setting it up" });
		const list = within(card).getByRole("list", { name: "Setup steps" });
		const step = list.lastElementChild as HTMLElement;
		expect(step.getAttribute("aria-current")).toBe("step");
		expect(within(step).getByText("Needs you")).toBeTruthy();
		const check = within(step).getByRole("region", {
			name: "The newest check",
		});
		expect(within(check).getByText("Failed")).toBeTruthy();
		expect(
			within(check).getByText("Its output, the last 200 lines"),
		).toBeTruthy();
		expect(check.querySelector("pre")?.textContent).toBe(
			"npm test\nFAIL src/list.test.ts\nTests: 1 failed, 11 passed",
		);
		expect(
			within(step).getByRole("button", { name: "Check again" }).className,
		).toMatch(/primary/);
		expect(
			within(step).getByRole("button", { name: SEND_BACK }).className,
		).not.toMatch(/primary/);
		expect(screen.queryByRole("region", { name: "Board" })).toBeNull();
		expect(loadBoard).not.toHaveBeenCalled();
		cleanup();

		// Registered, a newer version's check failed: a card titled Check
		// failed above the cards, with the same content and no step list.
		renderPage({
			setup: { ...failing, state: "registered" },
		});
		const above = await screen.findByRole("article", { name: "Check failed" });
		expect(
			within(above).queryByRole("list", { name: "Setup steps" }),
		).toBeNull();
		expect(within(above).getByText(NEWER_FAILED)).toBeTruthy();
		expect(
			within(above).getByRole("region", { name: "The newest check" }),
		).toBeTruthy();
		expect(
			within(above).getByRole("button", { name: "Check again" }).className,
		).toMatch(/primary/);
		expect(within(above).getByRole("button", { name: SEND_BACK })).toBeTruthy();
		const cards = await screen.findByRole("region", { name: "Board" });
		expect(
			above.compareDocumentPosition(cards) & Node.DOCUMENT_POSITION_FOLLOWING,
		).toBeTruthy();
		expect(screen.queryByRole("article", { name: "Setting it up" })).toBeNull();
		// It needs me, so it has the accent border and says so, and Check
		// again is the page's one primary.
		expect(within(above).getByText("Needs you")).toBeTruthy();
		await screen.findByRole("tablist", { name: "Project" });
		expect(
			screen
				.getAllByRole("button")
				.filter((button) => /primary/.test(button.className))
				.map((button) => button.textContent),
		).toEqual(["Check again"]);
		cleanup();

		// While a check of that version runs, it is not mine.
		renderPage({
			setup: { ...failing, state: "registered", checking: true },
		});
		const running = await screen.findByRole("article", {
			name: "Check failed",
		});
		expect(within(running).getByText(CHECK_RUNNING)).toBeTruthy();
		expect(within(running).queryByText("Needs you")).toBeNull();
	});

	test("a registered project with nothing failed shows no setup", async () => {
		renderPage();

		expect(await screen.findByRole("region", { name: "Board" })).toBeTruthy();
		expect(screen.queryByRole("article", { name: "Setting it up" })).toBeNull();
		expect(screen.queryByRole("article", { name: "Check failed" })).toBeNull();
	});
});

describe("a project's page", () => {
	test("pause, continue and stop now sit in the header", async () => {
		const api = renderPage();
		const header = (
			await screen.findByRole("heading", {
				name: "Personal-platform",
			})
		).closest("header") as HTMLElement;
		const line = "The run under way finishes; nothing new starts.";
		expect(within(header).queryByText("Paused")).toBe(null);

		// Pause turns to Continue, with the badge and its line.
		fireEvent.click(within(header).getByRole("button", { name: "Pause" }));
		await within(header).findByRole("button", { name: "Continue" });
		expect(api.pauseProject).toHaveBeenCalledWith(ID, true);
		expect(within(header).getByText("Paused")).toBeTruthy();
		const said = within(header).getByText(
			(_, element) =>
				element?.tagName === "SPAN" &&
				(element.textContent ?? "").startsWith("Paused ") &&
				(element.textContent ?? "").endsWith(`. ${line}`),
		);
		expect(said.querySelector("time")?.getAttribute("dateTime")).toBe(
			PAUSED_AT,
		);

		// The Workers card reads its list again, which now says why.
		await waitFor(() => expect(api.loadWorkers).toHaveBeenCalledTimes(2));

		// Continue clears both.
		fireEvent.click(within(header).getByRole("button", { name: "Continue" }));
		await within(header).findByRole("button", { name: "Pause" });
		expect(api.pauseProject).toHaveBeenLastCalledWith(ID, false);
		expect(within(header).queryByText("Paused")).toBe(null);
		expect(within(header).queryByText(line, { exact: false })).toBe(null);

		// Stop now asks first, and sends nothing until confirmed.
		fireEvent.click(within(header).getByRole("button", { name: "Stop now" }));
		const dialog = await screen.findByRole("dialog", {
			name: "Stop Adamniels/Personal-platform now?",
		});
		expect(dialog.textContent).toContain(
			"This pauses the project and ends every run under way at once. Each run's work is kept on its branch.",
		);
		fireEvent.click(within(dialog).getByRole("button", { name: "Cancel" }));
		expect(api.stopNow).not.toHaveBeenCalled();

		fireEvent.click(within(header).getByRole("button", { name: "Stop now" }));
		const asked = await screen.findByRole("dialog", {
			name: "Stop Adamniels/Personal-platform now?",
		});
		fireEvent.click(within(asked).getByRole("button", { name: "Stop now" }));
		await within(header).findByRole("button", { name: "Continue" });
		expect(api.stopNow).toHaveBeenCalledWith(ID);
		expect(within(header).getByText("Paused")).toBeTruthy();
	});

	test("its heading shows the preset the saved settings match", async () => {
		const saved = {
			pickup_label: "devflow",
			hold_label: "devflow-hold",
			attention_label: "devflow-attention",
			review_label: "devflow-review",
			owner_task_label: "owner-task",
			waits_for_owner: "always",
			wait_when_marked: true,
			wait_when_paths: true,
			wait_when_decision: true,
			wait_paths: [],
			trusted_logins: [{ login: "octo-owner", mine: true }],
			model_reading: "opus",
			model_building: "opus",
			model_reviewing: "opus",
			run_minutes: 90,
			run_turns: 200,
			run_budget_usd: 25,
			fix_rounds_card: 3,
			fix_rounds_feature: 3,
			check_minutes: 30,
			questions: true,
			daily_token_budget: null,
			runs_on: "subscription",
			api_daily_usd: null,
			agents_change_ci: false,
			rerun_failed_ci: true,
			worker_memory_gb: 2,
			preset: "only_i_merge" as const,
			ci_grant: "not_granted" as const,
			actions_grant: "granted" as const,
		};
		// The settings as saved where the page reads them, changed by a save on
		// the settings page while the project's page is not open.
		let current: ProjectSettings = saved;
		renderPage({ loadSettings: () => Promise.resolve(current) });
		const header = () => document.querySelector("header");
		await waitFor(() =>
			expect(header()?.textContent).toContain("Only I merge"),
		);
		cleanup();

		// Back on the project's page, it reads them again.
		current = {
			...saved,
			questions: false,
			waits_for_owner: "never",
			preset: "fully_automatic",
		};
		renderPage({ loadSettings: () => Promise.resolve(current) });
		await waitFor(() =>
			expect(header()?.textContent).toContain("Fully automatic"),
		);
		expect(header()?.textContent).not.toContain("Only I merge");
	});

	test("a project the caller does not have is not found", async () => {
		renderPage({ id: "0190a8f0-0000-7000-8000-00000000ffff" });

		expect(await screen.findByText("There is no such project")).toBeTruthy();
		expect(screen.queryByRole("article", { name: "Workers" })).toBeNull();
		expect(screen.queryByRole("article", { name: "Settings" })).toBeNull();
	});

	test("opens on its board, its workers and settings one press away", async () => {
		const { loadSettings, loadBoard } = renderPage();

		const cards = await screen.findByRole("region", { name: "Board" });
		// The board in place of the feature panels and the cards table.
		expect(
			screen.queryByRole("table", { name: "Cards on their own" }),
		).toBeNull();
		expect(screen.queryByRole("list", { name: "Features" })).toBeNull();
		// In the Board tab's panel, under the header and its tabs.
		const tabs = screen.getByRole("tablist", { name: "Project" });
		expect(
			within(tabs)
				.getAllByRole("tab")
				.map((tab) => [tab.textContent, tab.getAttribute("aria-selected")]),
		).toEqual([
			["Board", "true"],
			["Workers", "false"],
			["Settings", "false"],
		]);
		expect(
			screen.getByRole("tabpanel", { name: "Board" }).contains(cards),
		).toBe(true);
		const header = screen
			.getByRole("heading", { level: 1, name: "Personal-platform" })
			.closest("header") as HTMLElement;
		expect(
			header.compareDocumentPosition(tabs) & Node.DOCUMENT_POSITION_FOLLOWING,
		).toBeTruthy();
		// Workers and the settings are not below it any more, nor "When it
		// runs", which the Settings tab holds.
		expect(screen.queryByRole("article", { name: "Workers" })).toBeNull();
		expect(screen.queryByRole("article", { name: "Settings" })).toBeNull();
		expect(screen.queryByRole("article", { name: "When it runs" })).toBeNull();
		expect(screen.queryByRole("link", { name: "Edit settings" })).toBeNull();
		expect(loadSettings).toHaveBeenCalledWith(ID);
		expect(loadBoard).toHaveBeenCalledWith(ID);
	});

	test("each tab is its own address, the header the same on all three", async () => {
		window.history.replaceState(null, "", `/devflow/projects/${ID}`);
		const api = renderPage();
		const tabs = await screen.findByRole("tablist", { name: "Project" });

		fireEvent.click(within(tabs).getByRole("tab", { name: "Workers" }));
		expect(window.location.pathname).toBe(`/devflow/projects/${ID}/workers`);
		fireEvent.click(within(tabs).getByRole("tab", { name: "Settings" }));
		expect(window.location.pathname).toBe(`/devflow/projects/${ID}/settings`);
		cleanup();

		// The Workers tab: the card, and the header with Pause and Stop now.
		renderPage({ tab: "workers" });
		const workers = await panel();
		expect(
			screen.getByRole("tabpanel", { name: "Workers" }).contains(workers),
		).toBe(true);
		expect(screen.getByRole("button", { name: "Pause" })).toBeTruthy();
		expect(screen.getByRole("button", { name: "Stop now" })).toBeTruthy();
		expect(screen.queryByRole("region", { name: "Board" })).toBeNull();
		cleanup();

		// The Settings tab: the settings page as it is, with "When it runs",
		// under the same header, its path the project's.
		renderPage({ tab: "settings" });
		expect(await screen.findByRole("form", { name: "Settings" })).toBeTruthy();
		expect(
			await screen.findByRole("article", { name: "When it runs" }),
		).toBeTruthy();
		expect(
			screen.getByRole("heading", { level: 1, name: "Personal-platform" }),
		).toBeTruthy();
		expect(path()).toEqual([
			["Projects", "/devflow/projects"],
			["Personal-platform", null],
		]);
		expect(screen.getByRole("button", { name: "Pause" })).toBeTruthy();
		expect(api.loadWorkers).toHaveBeenCalled();
	});

	test("leaving Settings with unsaved changes asks first, by a tab, the path or the menu", async () => {
		const SETTINGS = `/devflow/projects/${ID}/settings`;
		window.history.replaceState(null, "", SETTINGS);
		renderPage({ tab: "settings" });
		const form = within(await screen.findByRole("form", { name: "Settings" }));

		// Nothing changed: the menu is left to the application, and a tab goes.
		expect(pressMenu("/devflow/running")).toBe(false);
		expect(screen.queryByRole("dialog")).toBeNull();

		fireEvent.click(form.getByLabelText("Fully automatic"));
		const asked = async () =>
			within(await screen.findByRole("dialog", { name: LEAVE_UNSAVED }));

		// A tab asks, and Cancel stays.
		fireEvent.click(screen.getByRole("tab", { name: "Board" }));
		const tab = await asked();
		expect(tab.getByText(leavingLine(1))).toBeTruthy();
		expect(window.location.pathname).toBe(SETTINGS);
		fireEvent.click(tab.getByRole("button", { name: "Cancel" }));
		await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
		expect(window.location.pathname).toBe(SETTINGS);

		// The path asks too.
		const where = screen.getByRole("navigation", { name: "Where you are" });
		fireEvent.click(within(where).getByRole("link", { name: "Projects" }));
		fireEvent.click((await asked()).getByRole("button", { name: "Cancel" }));
		await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
		expect(window.location.pathname).toBe(SETTINGS);

		// And the menu: its press is taken, and Leave goes where it pointed.
		expect(pressMenu("/devflow/running")).toBe(true);
		expect(window.location.pathname).toBe(SETTINGS);
		fireEvent.click((await asked()).getByRole("button", { name: "Leave" }));
		expect(window.location.pathname).toBe("/devflow/running");
	});

	test("reads its board again every minute while open and when the window regains focus", async () => {
		// Only the intervals are fake, so the reads' own waiting still runs.
		vi.useFakeTimers({ toFake: ["setInterval", "clearInterval"] });
		const moved = boardOf([
			{ ...OWN_LANE, cards: [boardCard(12, "in_progress", "Building")] },
		]);
		const loadBoard = vi
			.fn<(id: string) => Promise<Board>>()
			.mockResolvedValueOnce(ONE_CARD)
			.mockResolvedValue(moved);
		renderPage({ loadBoard });
		const board = await screen.findByRole("region", { name: "Board" });
		expect(
			within(within(board).getByRole("group", { name: "Queued" })).getByText(
				"Card 12",
			),
		).toBeTruthy();
		expect(loadBoard).toHaveBeenCalledTimes(1);

		await vi.advanceTimersByTimeAsync(BOARD_EVERY_MS - 1);
		expect(loadBoard).toHaveBeenCalledTimes(1);
		await vi.advanceTimersByTimeAsync(1);
		await waitFor(() => expect(loadBoard).toHaveBeenCalledTimes(2));
		// The card moved, without a reload.
		await within(
			within(await screen.findByRole("region", { name: "Board" })).getByRole(
				"group",
				{ name: "In progress" },
			),
		).findByText("Card 12");

		// The window regaining focus reads it at once.
		window.dispatchEvent(new Event("focus"));
		await waitFor(() => expect(loadBoard).toHaveBeenCalledTimes(3));

		// Once the page closes, it is read no more.
		cleanup();
		window.dispatchEvent(new Event("focus"));
		await vi.advanceTimersByTimeAsync(BOARD_EVERY_MS * 3);
		expect(loadBoard).toHaveBeenCalledTimes(3);
	});

	test("a board read that fails after one that worked keeps the board, with no alert", async () => {
		vi.useFakeTimers({ toFake: ["setInterval", "clearInterval"] });
		const loadBoard = vi
			.fn<(id: string) => Promise<Board>>()
			.mockResolvedValueOnce(ONE_CARD)
			.mockRejectedValue(new Error("503"));
		renderPage({ loadBoard });
		const board = await screen.findByRole("region", { name: "Board" });

		await vi.advanceTimersByTimeAsync(BOARD_EVERY_MS);
		await waitFor(() => expect(loadBoard).toHaveBeenCalledTimes(2));
		expect(within(board).getByText("Card 12")).toBeTruthy();
		expect(
			screen.queryByText("The board could not be read. Try again."),
		).toBeNull();
	});
});

describe("a project that hands out no work", () => {
	test("says it was stopped by what landed, and where to resume it", async () => {
		renderPage({ list: { held: "stopped" } });

		const workers = await holds();
		await within(workers).findByText(heldNotice("stopped"));
		expect(heldNotice("stopped")).toContain("Needs you");
	});

	test("says when its runs keep failing outside their cards", async () => {
		const said =
			"Dev flow cannot run Fodr's cards: Claude Code is not logged in with the token";
		renderPage({ list: { cannot_run: said } });

		const workers = await holds();
		await within(workers).findByText(said);
		expect(within(workers).getByText("Cannot run")).toBeTruthy();
	});

	test("says its daily budget is reached, with Raise the budget, ahead of a later hold and after a pause", async () => {
		const budget = {
			used: 1_200_000,
			budget: 1_000_000,
			lifts_at: "2026-11-18T00:00:00+01:00",
			sentence: "Daily budget reached, runs again at Wed 00:00",
		};
		renderPage({ list: { held: "stopped", budget } });

		const workers = within(await holds());
		await workers.findByText(budget.sentence);
		expect(workers.queryByText(heldNotice("stopped"))).toBeNull();
		expect(
			workers
				.getByRole("link", { name: "Raise the budget" })
				.getAttribute("href"),
		).toBe(`/devflow/projects/${ID}/settings#usage`);
		cleanup();

		// Paused, the pause is said, as the one rule puts it first.
		renderPage({ list: { held: "paused", budget } });
		const paused = within(await holds());
		await paused.findByText(heldNotice("paused"));
		expect(paused.queryByText(budget.sentence)).toBeNull();
	});

	test("says it runs on the API key, until when and what the key cost today", async () => {
		renderWorkers({
			list: {
				on_the_key: {
					until: "2026-11-18T09:20:00+01:00",
					spent: 3.25,
					cap: 20,
					sentence: "Running on the API key until Wed 09:20",
					spend: "3.25 of 20 USD today",
				},
			},
		});
		const workers = within(await panel());
		expect(
			await workers.findByText("Running on the API key until Wed 09:20"),
		).toBeTruthy();
		expect(workers.getByText("3.25 of 20 USD today")).toBeTruthy();
		cleanup();

		// On the subscription it says nothing of the key.
		renderWorkers();
		const plain = within(await panel());
		await plain.findByText(NO_WORKER);
		expect(plain.queryByText(/Running on the API key/)).toBeNull();
	});

	test("says when its default branch could not be read", async () => {
		renderPage({ list: { held: "unwatched" } });

		await within(await holds()).findByText(heldNotice("unwatched"));
	});

	test("says nothing while it hands out work", async () => {
		renderWorkers();

		const workers = await panel();
		await within(workers).findByText(NO_WORKER);
		expect(screen.queryByText(/hands out no work/)).toBeNull();
		expect(
			screen.queryByRole("region", { name: "What holds its work back" }),
		).toBeNull();
	});

	test("what holds its work back stands above the tabs, on each of them", async () => {
		for (const tab of ["board", "workers", "settings"] as const) {
			renderPage({ tab, list: { held: "paused" } });
			const above = await holds();
			await within(above).findByText(heldNotice("paused"));
			expect(
				above.compareDocumentPosition(
					screen.getByRole("tablist", { name: "Project" }),
				) & Node.DOCUMENT_POSITION_FOLLOWING,
			).toBeTruthy();
			cleanup();
		}
	});
});

describe("the workers", () => {
	test("each slot shows how it stands on its machine", async () => {
		const refused =
			"Line 3 of .devflow/Dockerfile is COPY . /app. A worker's image is built with no files of the project.";
		renderWorkers({
			list: {
				slots: [
					slot(1, "running"),
					slot(2, "building"),
					slot(3, "failed", refused),
					slot(1, "waiting", "Waiting for the base image", {
						machine_name: "build-box",
					}),
					slot(1, null, null, { machine_name: "old-box", kind: "setup" }),
					slot(4, "running", null, { wanted: false }),
				],
			},
		});

		const rows = within(
			await screen.findByRole("list", { name: "Slots" }),
		).getAllByRole("listitem") as HTMLElement[];
		const shown = rows.map((row) => within(row));
		expect(rows).toHaveLength(6);
		const [running, building, failed, waiting, unreported, draining] = shown;
		expect(running?.getByText("On mac-mini, worker 1")).toBeTruthy();
		expect(running?.getByText("Running")).toBeTruthy();
		expect(building?.getByText("On mac-mini, worker 2")).toBeTruthy();
		expect(building?.getByText("Building")).toBeTruthy();
		expect(failed?.getByText("Failed")).toBeTruthy();
		// The problem as text, whatever it holds.
		expect(failed?.getByText(refused)).toBeTruthy();
		expect(waiting?.getByText("On build-box, worker 1")).toBeTruthy();
		expect(waiting?.getByText("Waiting")).toBeTruthy();
		expect(waiting?.getByText("Waiting for the base image")).toBeTruthy();
		expect(unreported?.getByText("On old-box, the setup worker")).toBeTruthy();
		expect(unreported?.getByText("Not started")).toBeTruthy();
		expect(draining?.getByText("Running")).toBeTruthy();
		expect(
			draining?.getByText("No longer wanted: removed once its run ends"),
		).toBeTruthy();
		expect(running?.queryByText(/No longer wanted/)).toBeNull();
	});

	test("a worker waiting to be replaced says it finishes its card first", async () => {
		renderWorkers({
			list: {
				slots: [
					slot(1, "replacing"),
					slot(2, "rebuilding"),
					slot(3, "running"),
				],
			},
		});

		const rows = within(
			await screen.findByRole("list", { name: "Slots" }),
		).getAllByRole("listitem") as HTMLElement[];
		const [draining, rebuilding, rebuilt] = rows.map((row) => within(row));
		// Busy on the old one, it runs on and says what follows.
		expect(draining?.getByText("Running")).toBeTruthy();
		expect(draining?.getByText(FINISHES_FIRST)).toBeTruthy();
		expect(FINISHES_FIRST).toBe("Finishes its card, then is rebuilt");
		// While its new image builds.
		expect(rebuilding?.getByText("Rebuilding")).toBeTruthy();
		expect(rebuilding?.queryByText(FINISHES_FIRST)).toBeNull();
		expect(rebuilt?.getByText("Running")).toBeTruthy();
		expect(rebuilt?.queryByText(FINISHES_FIRST)).toBeNull();
		// Nothing failed, so nothing to try again.
		expect(screen.queryByRole("button", { name: "Try again" })).toBeNull();
	});

	test("a failed slot is tried again once asked", async () => {
		const lines =
			"#6 0.412 E: Unable to locate package ripgrep\nERROR: failed to solve: exit code: 100";
		const api = renderWorkers({
			list: { slots: [slot(1, "failed", lines), slot(2, "running")] },
		});

		const rows = within(
			await screen.findByRole("list", { name: "Slots" }),
		).getAllByRole("listitem") as HTMLElement[];
		const failed = within(rows[0] as HTMLElement);
		// The build's lines as they are.
		expect(
			failed.getByText((_, element) => element?.textContent === lines),
		).toBeTruthy();
		expect(
			within(rows[1] as HTMLElement).queryByRole("button", {
				name: "Try again",
			}),
		).toBeNull();

		fireEvent.click(failed.getByRole("button", { name: "Try again" }));

		expect(await failed.findByText(RETRY_ASKED)).toBeTruthy();
		expect(api.retrySlot).toHaveBeenCalledTimes(1);
		expect(api.retrySlot).toHaveBeenCalledWith(
			ID,
			"0190a8f0-0000-7000-8000-000000000501",
		);
		expect(failed.queryByRole("button", { name: "Try again" })).toBeNull();
	});

	test("a try again that could not be asked says so", async () => {
		const api = renderWorkers({
			list: { slots: [slot(1, "failed", "failed to solve")] },
		});
		api.retrySlot.mockImplementation(() => Promise.reject(new Error("503")));

		fireEvent.click(await screen.findByRole("button", { name: "Try again" }));

		expect((await screen.findByRole("alert")).textContent).toBe(RETRY_FAILED);
		expect(screen.getByRole("button", { name: "Try again" })).toBeTruthy();
	});

	test("a project with no slot lists none", async () => {
		renderWorkers();
		const workers = within(await panel());
		await workers.findByText(NO_WORKER);
		expect(workers.queryByRole("list", { name: "Slots" })).toBeNull();
	});

	test("a project that hands out no work for the Claude login says why", async () => {
		renderWorkers({ list: { held: "no_claude_login" } });
		const workers = within(await holds());
		expect(
			await workers.findByText(heldNotice("no_claude_login")),
		).toBeTruthy();
		expect(workers.getByText("No work")).toBeTruthy();
		expect(heldNotice("no_claude_login")).toContain("Projects page");
	});

	test("a login past its renewal says to give a new one", async () => {
		renderWorkers({ list: { held: "claude_login_expired" } });
		const workers = within(await holds());
		expect(
			await workers.findByText(heldNotice("claude_login_expired")),
		).toBeTruthy();
		expect(heldNotice("claude_login_expired")).toContain("past its renewal");
	});

	test("a project that hands out work says nothing of it", async () => {
		renderWorkers();
		const workers = within(await panel());
		await workers.findByText(NO_WORKER);
		expect(workers.queryByText("No work")).toBeNull();
	});

	test("a worker says what Dev flow says it does, as Home does", async () => {
		const at = "2026-11-17T11:59:00+00:00";
		const rows = async () =>
			within(await screen.findByRole("list", { name: "Workers" }))
				.getAllByRole("listitem")
				.map((item) => [
					item.querySelector(`.${styles.slotLine}`)?.lastElementChild
						?.textContent ?? "",
					item.querySelector(`.${styles.why}`)?.textContent ?? "",
				]);
		const doing = (name: string, state: NonNullable<Worker["doing"]>) => ({
			...worker(name, at),
			doing: state,
		});
		// The page's clock is 2026-11-17 12:00 UTC, 13:00 an hour east.
		renderWorkers({
			list: {
				workers: [
					doing("card", {
						state: "working",
						doing: "building",
						title: "Show the habits list",
					}),
					doing("check", { state: "working", doing: "checking" }),
					doing("copy", {
						state: "working",
						doing: "trying",
						title: "Feature 10",
					}),
					doing("free", { state: "free" }),
					doing("waits", { state: "free", title: "Rotate the keys" }),
					doing("paused", { state: "on_hold", reason: "paused" }),
					doing("schedule", {
						state: "on_hold",
						reason: "schedule",
						until: "2026-11-17T18:00:00+01:00",
					}),
					doing("budget", {
						state: "on_hold",
						reason: "budget",
						until: "2026-11-18T00:00:00+01:00",
					}),
					doing("later", { state: "on_hold", reason: "from_later" }),
					doing("quiet", {
						state: "problem",
						reason: "not_heard",
						since: "2026-11-17T10:26:00+01:00",
					}),
					doing("failed", { state: "problem", reason: "not_started" }),
				],
			},
		});
		expect(await rows()).toEqual([
			["Working", "Building: Show the habits list"],
			["Working", "Checking: Checking the recipe"],
			["Working", "Trying: Feature 10"],
			["Free", "No cards to take"],
			["Free", "Rotate the keys waits for you"],
			["On hold", "Paused. Until you continue it"],
			["On hold", "Outside its schedule. Starts by itself today 18:00"],
			["On hold", "Daily budget reached. Starts by itself tomorrow 00:00"],
			["On hold", "On hold"],
			["Problem", "Not heard from since 10:26"],
			["Problem", "It could not start"],
		]);
	});

	test("a time is wall clock in the offset Dev flow sent it in", () => {
		const now = Date.parse("2026-12-27T12:00:00+01:00");
		expect(wallClock("2026-12-27T18:00:00+01:00", now)).toBe("today 18:00");
		expect(wallClock("2026-12-28T00:00:00+01:00", now)).toBe("tomorrow 00:00");
		expect(wallClock("2026-12-30T09:30:00+01:00", now)).toBe("Wed 09:30");
		expect(wallClock("2027-01-05T00:00:00+01:00", now)).toBe("5 Jan 00:00");
		expect(wallClock("2026-12-27T10:26:00+01:00", now, false)).toBe("10:26");
	});

	test("a time that has passed says its day unless it is today", () => {
		const now = Date.parse("2026-12-27T12:00:00+01:00");
		expect(sinceWhen("2026-12-27T10:26:00+01:00", now)).toBe("10:26");
		expect(sinceWhen("2026-12-26T22:05:00+01:00", now)).toBe("yesterday 22:05");
		expect(sinceWhen("2026-12-20T09:00:00+01:00", now)).toBe("20 Dec 09:00");
	});

	test("one on an old recipe or base image says its machine rebuilds it", async () => {
		renderWorkers({
			list: {
				workers: [
					{
						...worker("old-recipe", "2026-11-17T11:59:00+00:00"),
						rebuild: "recipe",
						doing: { state: "on_hold", reason: "rebuild" },
					},
					{
						...worker("old-base", "2026-11-17T11:59:00+00:00"),
						rebuild: "base_image",
						doing: { state: "on_hold", reason: "rebuild" },
					},
					worker("current", "2026-11-17T11:59:00+00:00"),
				],
			},
		});

		const [recipe, base, current] = within(
			await screen.findByRole("list", { name: "Workers" }),
		).getAllByRole("listitem");
		expect(
			within(recipe as HTMLElement).getByText(
				"Personal-platform's recipe has changed: its machine rebuilds it",
			),
		).toBeTruthy();
		expect(within(recipe as HTMLElement).getByText("On hold")).toBeTruthy();
		expect(
			within(base as HTMLElement).getByText(
				"A new base image was released: its machine rebuilds it",
			),
		).toBeTruthy();
		expect(within(current as HTMLElement).getByText("Free")).toBeTruthy();
		expect(
			within(current as HTMLElement).queryByText(/its machine rebuilds it/),
		).toBeNull();
	});

	test("the Workers card shows each worker's machine and no commands", async () => {
		renderWorkers({
			list: {
				workers: [
					{
						...worker("fodr-mini-1", "2026-11-17T11:59:00+00:00"),
						machine_name: "mac-mini",
						slot_kind: "worker",
						slot_number: 1,
					},
					{
						...worker("fodr-box-2", "2026-11-17T11:59:00+00:00"),
						machine_name: "build-box",
						slot_kind: "worker",
						slot_number: 2,
						rebuild: "recipe",
						doing: { state: "on_hold", reason: "rebuild" },
					},
					{
						...worker("fodr-setup", "2026-11-17T11:59:00+00:00"),
						machine_name: "build-box",
						slot_kind: "setup",
						slot_number: 1,
						rebuild: "base_image",
						doing: { state: "on_hold", reason: "rebuild" },
					},
					{
						...worker("fodr-trial", "2026-11-17T11:59:00+00:00"),
						machine_name: "build-box",
						slot_kind: "trial",
						slot_number: 1,
					},
				],
			},
		});

		const [mini, box, setup, trial] = within(
			await screen.findByRole("list", { name: "Workers" }),
		).getAllByRole("listitem");
		expect(
			within(mini as HTMLElement).getByText("On mac-mini, worker 1"),
		).toBeTruthy();
		expect(
			within(box as HTMLElement).getByText("On build-box, worker 2"),
		).toBeTruthy();
		expect(
			within(box as HTMLElement).getByText(
				"Personal-platform's recipe has changed: its machine rebuilds it",
			),
		).toBeTruthy();
		expect(
			within(setup as HTMLElement).getByText("On build-box, the setup worker"),
		).toBeTruthy();
		expect(
			within(trial as HTMLElement).getByText(
				"On build-box, the worker trying a recipe",
			),
		).toBeTruthy();
		expect(
			within(setup as HTMLElement).getByText(
				"A new base image was released: its machine rebuilds it",
			),
		).toBeTruthy();

		// No key and no command: the machine program starts every worker.
		const card = screen.getByRole("article", { name: "Workers" });
		for (const name of ["Make a key", "Make a new key", "Start a worker"]) {
			expect(within(card).queryByRole("button", { name })).toBeNull();
		}
		expect(within(card).queryByText(/key/i)).toBeNull();
		expect(within(card).queryByText(/command/i)).toBeNull();
		expect(within(card).queryByText(/terminal/i)).toBeNull();
	});

	test("each is listed with its machine and when it was last seen, its technical details folded", async () => {
		const one = worker("fodr-worker-1", "2026-11-17T11:59:00+00:00");
		renderWorkers({ list: { workers: [one] } });

		const list = within(await screen.findByRole("list", { name: "Workers" }));
		const row = within(list.getByRole("listitem"));
		expect(row.getByText("On mac-mini, worker 1")).toBeTruthy();
		expect(row.getByText("Free")).toBeTruthy();
		expect(row.getByText(/^Last seen/).textContent).toBe(
			"Last seen 1 minute ago",
		);
		// Its name, id, recipe and base image are not in its row, but folded
		// under "Technical details", closed.
		expect(row.queryByText("fodr-worker-1")).toBeNull();
		expect(
			row.queryByText("platform-hosted/devflow-worker:2026.11.17"),
		).toBeNull();
		const technical = screen
			.getByText("Technical details")
			.closest("details") as HTMLDetailsElement;
		expect(technical.open).toBe(false);
		const details = within(
			within(technical).getByRole("list", {
				name: "Each worker's details",
				hidden: true,
			}),
		);
		expect(details.getByText("fodr-worker-1")).toBeTruthy();
		expect(details.getByText(one.id)).toBeTruthy();
		expect(details.getByText("3")).toBeTruthy();
		expect(
			details.getByText("platform-hosted/devflow-worker:2026.11.17"),
		).toBeTruthy();
		expect(screen.queryByText(NO_WORKER)).toBeNull();
		expect(countLine(await panel())).toBe("1 worker online");
	});

	test("one quiet for ten minutes shows as not seen since then", async () => {
		renderWorkers({
			list: {
				workers: [
					worker("quiet", "2026-11-17T11:50:00+00:00"),
					worker("recent", "2026-11-17T11:50:01+00:00"),
				],
			},
		});

		const [quiet, recent] = within(
			await screen.findByRole("list", { name: "Workers" }),
		).getAllByRole("listitem");
		const since = within(quiet as HTMLElement).getByText(/^Not seen since/);
		expect(since.querySelector("time")?.getAttribute("dateTime")).toBe(
			"2026-11-17T11:50:00+00:00",
		);
		expect(within(quiet as HTMLElement).queryByText(/^Last seen/)).toBeNull();
		expect(
			within(recent as HTMLElement).getByText(/^Last seen/).textContent,
		).toBe("Last seen 9 minutes ago");
		// The ten minutes say only how its last hello is written; neither is
		// counted, since WorkerStates calls both a problem, unheard past two.
		expect(countLine(await panel())).toBe("0 workers online");
	});

	test("the Workers card counts only workers heard from, not those quiet past two minutes", async () => {
		renderWorkers({
			list: {
				workers: [
					seen("now", NOW),
					seen("ten-minutes", NOW - QUIET_MS),
					seen("two-days", NOW - 2 * DAY_MS),
				],
			},
		});

		const card = await panel();
		await within(card).findByRole("list", { name: "Workers" });
		expect(countLine(card)).toBe("1 worker online");
		// Online and free: idle, not working.
		expect(within(card).getByText("Idle")).toBeTruthy();
	});

	test("the Workers card counts by each worker's state, as its rows and Home do", async () => {
		// Heard from five minutes ago, within ten minutes but past the two
		// after which WorkerStates calls it a problem: not running.
		const silent = seen("silent", NOW - 5 * 60_000);
		silent.doing = {
			state: "problem",
			reason: "not_heard",
			since: silent.last_seen_at,
		};
		renderWorkers({ list: { workers: [silent] } });

		const card = await panel();
		const rows = await within(card).findByRole("list", { name: "Workers" });
		expect(within(rows).getByText("Problem")).toBeTruthy();
		expect(countLine(card)).toBe("0 workers online");
		expect(within(card).getByText("Idle")).toBeTruthy();
		expect(within(card).queryByText("Running")).toBeNull();
	});

	test("the Workers card says Working only while one works, and counts those online", async () => {
		// A paused project: both heard from, both on hold. Online, not working.
		const held = (name: string): Worker => ({
			...seen(name, NOW),
			doing: { state: "on_hold", reason: "paused" },
		});
		renderWorkers({ list: { workers: [held("first"), held("second")] } });

		const card = await panel();
		await within(card).findByRole("list", { name: "Workers" });
		expect(countLine(card)).toBe("2 workers online");
		expect(within(card).getByText("Idle")).toBeTruthy();
		expect(within(card).queryByText("Running")).toBeNull();
		expect(within(card).queryByText("Working")).toBeNull();
		cleanup();

		// One works: the card says Working, in the running colours.
		const busy: Worker = {
			...seen("busy", NOW),
			doing: { state: "working", doing: "building", title: "A card" },
		};
		renderWorkers({ list: { workers: [busy, held("other")] } });
		const working = await panel();
		await within(working).findByRole("list", { name: "Workers" });
		expect(countLine(working)).toBe("2 workers online");
		expect(
			within(working).getAllByText("Working").length,
		).toBeGreaterThanOrEqual(2);
	});

	test("a worker quiet for under a day stays in the list, as not seen since then", async () => {
		renderWorkers({
			list: {
				workers: [
					seen("now", NOW),
					seen("an-hour", NOW - 60 * 60_000),
					// A second short of a day is not old yet.
					seen("almost-a-day", NOW - DAY_MS + 1000),
				],
			},
		});

		const list = within(
			await screen.findByRole("list", { name: "Workers" }),
		).getAllByRole("listitem");
		expect(list).toHaveLength(3);
		expect(
			within(detailsList())
				.getAllByRole("listitem", { hidden: true })
				.map(nameOf),
		).toEqual(["now", "an-hour", "almost-a-day"]);
		const hour = within(list[1] as HTMLElement);
		expect(
			hour
				.getByText(/^Not seen since/)
				.querySelector("time")
				?.getAttribute("dateTime"),
		).toBe(new Date(NOW - 60 * 60_000).toISOString());
		expect(screen.queryByText(/^Old workers/)).toBeNull();
	});

	test("workers not seen for a day are folded into Old workers, closed", async () => {
		renderWorkers({
			list: {
				workers: [
					seen("now", NOW),
					seen("ten-minutes", NOW - QUIET_MS),
					seen("two-days", NOW - 2 * DAY_MS),
				],
			},
		});

		const card = within(await panel());
		const main = await card.findByRole("list", { name: "Workers" });
		expect(within(main).getAllByRole("listitem")).toHaveLength(2);
		expect(within(main).queryByText("two-days")).toBeNull();
		const old = oldWorkers(await card.findByText("Old workers (1)"));
		expect(old.open).toBe(false);
		expect(within(old).getByText("two-days")).toBeTruthy();

		// It opens on a click.
		fireEvent.click(within(old).getByText("Old workers (1)"));
		expect(old.open).toBe(true);
		cleanup();

		// Newest first, by when each was last seen, a day exactly being old.
		renderWorkers({
			list: {
				workers: [
					seen("three-days", NOW - 3 * DAY_MS),
					seen("a-day", NOW - DAY_MS),
					seen("two-days", NOW - 2 * DAY_MS),
				],
			},
		});
		const folded = oldWorkers(await screen.findByText("Old workers (3)"));
		const rows = within(
			within(folded).getByRole("list", { name: "Old workers" }),
		).getAllByRole("listitem");
		expect(rows.map(nameOf)).toEqual(["a-day", "two-days", "three-days"]);
		expect(
			within(rows[0] as HTMLElement).getByText(/^Not seen since/),
		).toBeTruthy();
	});

	test("with no worker running the card says so and still shows the quiet ones", async () => {
		renderWorkers({
			list: {
				workers: [
					seen("an-hour", NOW - 60 * 60_000),
					seen("two-days", NOW - 2 * DAY_MS),
				],
			},
		});

		const card = await panel();
		await within(card).findByRole("list", { name: "Workers" });
		expect(countLine(card)).toBe("0 workers online");
		expect(within(card).getByText("Idle")).toBeTruthy();
		expect(
			within(within(card).getByRole("list", { name: "Workers" })).getAllByRole(
				"listitem",
			),
		).toHaveLength(1);
		expect(within(detailsList()).getByText("an-hour")).toBeTruthy();
		const old = oldWorkers(within(card).getByText("Old workers (1)"));
		expect(within(old).getByText("two-days")).toBeTruthy();
		expect(within(card).queryByText(NO_WORKER)).toBeNull();
		cleanup();

		// Only old ones: the count, and the fold, with no main list.
		renderWorkers({ list: { workers: [seen("two-days", NOW - 2 * DAY_MS)] } });
		const only = await panel();
		await within(only).findByText("Old workers (1)");
		expect(countLine(only)).toBe("0 workers online");
		expect(within(only).queryByRole("list", { name: "Workers" })).toBeNull();
	});

	test("the Workers card reads its workers and slots again every ten seconds while open", async () => {
		// Only the intervals are fake, so the reads' own waiting still runs.
		vi.useFakeTimers({ toFake: ["setInterval", "clearInterval"] });
		const loadWorkers = vi
			.fn<(id: string) => Promise<WorkerList>>()
			.mockResolvedValueOnce({
				...EMPTY,
				slots: [slot(1, "waiting", "Waiting for the base image")],
			})
			.mockResolvedValue({
				...EMPTY,
				slots: [slot(1, "running")],
				workers: [seen("fodr-1", NOW)],
			});
		renderWorkers({ loadWorkers });
		const slots = await screen.findByRole("list", { name: "Slots" });
		expect(within(slots).getByText("Waiting")).toBeTruthy();
		expect(loadWorkers).toHaveBeenCalledTimes(1);

		await vi.advanceTimersByTimeAsync(EVERY_MS - 1);
		expect(loadWorkers).toHaveBeenCalledTimes(1);
		await vi.advanceTimersByTimeAsync(1);
		await waitFor(() => expect(loadWorkers).toHaveBeenCalledTimes(2));
		// The slot's new state and the worker's hello, without a reload.
		await within(await screen.findByRole("list", { name: "Slots" })).findByText(
			"Running",
		);
		expect(screen.queryByText("Waiting for the base image")).toBeNull();
		expect(countLine(await panel())).toBe("1 worker online");
		await vi.advanceTimersByTimeAsync(EVERY_MS);
		await waitFor(() => expect(loadWorkers).toHaveBeenCalledTimes(3));

		// Once the page closes, it is read no more.
		cleanup();
		await vi.advanceTimersByTimeAsync(EVERY_MS * 3);
		expect(loadWorkers).toHaveBeenCalledTimes(3);
	});

	test("a read that fails after one that worked keeps the last list, with no alert", async () => {
		vi.useFakeTimers({ toFake: ["setInterval", "clearInterval"] });
		const loadWorkers = vi
			.fn<(id: string) => Promise<WorkerList>>()
			.mockResolvedValueOnce({ ...EMPTY, workers: [seen("fodr-1", NOW)] })
			.mockRejectedValue(new Error("503"));
		renderWorkers({ loadWorkers });
		const card = await panel();
		await within(card).findByText("fodr-1");

		await vi.advanceTimersByTimeAsync(EVERY_MS);
		await waitFor(() => expect(loadWorkers).toHaveBeenCalledTimes(2));
		expect(within(card).getByText("fodr-1")).toBeTruthy();
		expect(within(card).queryByRole("alert")).toBeNull();
	});

	test("a list that could not be read says so", async () => {
		renderWorkers({ loadWorkers: () => Promise.reject(new Error("503")) });
		const workers = within(await panel());

		expect((await workers.findByRole("alert")).textContent).toBe(NOT_READ);
	});

	test("a worker's name and what it reports are shown as text", async () => {
		const markup = '<img src=x onerror="window.pwned=1">';
		renderWorkers({
			list: {
				workers: [
					{
						...worker("w", "2026-11-17T11:59:00+00:00"),
						name: markup,
						base_image: markup,
					},
				],
			},
		});

		const list = await screen.findByRole("list", { name: "Workers" });
		expect(within(detailsList()).getAllByText(markup)).toHaveLength(2);
		expect(list.querySelector("img")).toBeNull();
		expect(detailsList().querySelector("img")).toBeNull();
	});
});

describe("where its workers run", () => {
	const GIB = 1024 ** 3;
	const machine = (id: string, name: string, online: boolean): Machine => ({
		id,
		name,
		os: "macos",
		arch: "arm64",
		program_version: "2026.11.28",
		docker: "running",
		docker_memory_bytes: 8 * GIB,
		memory_placed_gb: 0,
		keep_free_gb: 2,
		online,
		last_seen_at: "2026-11-17T11:59:00+00:00",
		program_current: true,
		update_problem: null,
	});
	const MINI = machine(
		"0190a8f0-0000-7000-8000-0000000000a1",
		"mac-mini",
		true,
	);
	const STUDIO = machine(
		"0190a8f0-0000-7000-8000-0000000000a2",
		"studio",
		false,
	);

	test("the Workers card places workers on machines and sets their memory", async () => {
		const api = renderWorkers({ machines: [MINI, STUDIO] });
		const card = within(await panel());
		const where = within(
			await card.findByRole("region", { name: "Where its workers run" }),
		);

		// Placed nowhere yet: it says to choose, and lists each machine, online
		// or not, with a number to choose, and the memory each worker gets.
		// The region is drawn before the machines answer, so it waits for them.
		expect(await where.findByText(CHOOSE_WHERE)).toBeTruthy();
		const [mini, studio] = within(
			where.getByRole("list", { name: "Machines" }),
		).getAllByRole("listitem");
		expect(within(mini as HTMLElement).getByText("Online")).toBeTruthy();
		expect(within(studio as HTMLElement).getByText("Offline")).toBeTruthy();
		const memory = where.getByLabelText<HTMLInputElement>(
			"Memory per worker, GB",
		);
		await waitFor(() => expect(memory.value).toBe("2"));

		// A memory outside 1 to 16 is refused before anything is saved.
		fireEvent.change(memory, { target: { value: "17" } });
		fireEvent.click(where.getByRole("button", { name: "Save" }));
		expect((await where.findByRole("alert")).textContent).toBe(MEMORY_RANGE);
		expect(api.savePlacements).not.toHaveBeenCalled();

		// Two on the Mac mini, one on the studio, 4 GB each: both are saved.
		fireEvent.change(where.getByLabelText("Workers on mac-mini"), {
			target: { value: "2" },
		});
		fireEvent.change(where.getByLabelText("Workers on studio"), {
			target: { value: "1" },
		});
		fireEvent.change(memory, { target: { value: "4" } });
		fireEvent.click(where.getByRole("button", { name: "Save" }));
		await waitFor(() =>
			expect(api.savePlacements).toHaveBeenCalledWith(ID, [
				{ machine_id: MINI.id, workers: 2 },
				{ machine_id: STUDIO.id, workers: 1 },
			]),
		);
		expect(api.saveWorkerMemory).toHaveBeenCalledWith(ID, 4);

		// Each machine says how many it is wanted to run, and the card no longer
		// says to choose.
		await waitFor(() =>
			expect(
				within(mini as HTMLElement).getByText("2 workers wanted"),
			).toBeTruthy(),
		);
		expect(
			within(studio as HTMLElement).getByText("1 worker wanted"),
		).toBeTruthy();
		expect(where.queryByText(CHOOSE_WHERE)).toBeNull();
		expect(where.queryByRole("alert")).toBeNull();

		// A machine set back to 0 is no longer placed, and the memory left as
		// it is is not saved again.
		fireEvent.change(where.getByLabelText("Workers on studio"), {
			target: { value: "0" },
		});
		fireEvent.click(where.getByRole("button", { name: "Save" }));
		await waitFor(() =>
			expect(api.savePlacements).toHaveBeenLastCalledWith(ID, [
				{ machine_id: MINI.id, workers: 2 },
			]),
		);
		expect(api.saveWorkerMemory).toHaveBeenCalledTimes(1);
	});

	test("with no machine, it points at the Machines page", async () => {
		renderWorkers();
		const where = within(
			await within(await panel()).findByRole("region", {
				name: "Where its workers run",
			}),
		);
		const link = await where.findByRole("link", { name: "Machines page" });
		expect(link.getAttribute("href")).toBe("/devflow/machines");
		expect(where.getByText(CHOOSE_WHERE)).toBeTruthy();
		expect(where.queryByRole("button", { name: "Save" })).toBeNull();
	});

	test("a setup placed nowhere says to choose where its workers run", async () => {
		renderPage({
			setup: {
				...REGISTERED,
				state: "setting_up",
				steps: REGISTERED.steps.map((step) => ({ ...step, done: false })),
				placed: false,
				setup_machine: null,
			},
		});
		const setup = await screen.findByRole("article", { name: "Setting it up" });
		const run = within(setup).getByRole("region", { name: "The setup run" });
		expect(within(run).getByText(CHOOSE_WHERE_SETUP)).toBeTruthy();
	});
});

describe("a project's values", () => {
	const VALUE = "sk_test_throwaway-4f9a1c7e2b";

	/** A project set up, its settings accepted, its values step waiting. */
	const valuesDue: ProjectSetup = {
		...REGISTERED,
		state: "setting_up",
		steps: [
			{ step: "setup", done: true },
			{ step: "recipe", done: true },
			{ step: "settings", done: true },
			{ step: "values", done: false },
			{ step: "worker", done: false },
			{ step: "check", done: false },
		],
	};

	const listed: ProjectValueList = {
		values: [
			{
				name: "STRIPE_TEST_KEY",
				why: "The payment tests call Stripe's test mode.",
				asked: true,
				set_at: null,
				problem: null,
			},
			{
				name: "PATH",
				why: "A name the values do not take.",
				asked: true,
				set_at: null,
				problem: "is reserved: the worker sets it itself",
			},
		],
		done: false,
	};

	const step = () => screen.findByRole("region", { name: "The values" });

	test("the values step lists each variable, given or missing, with a field for a missing one", async () => {
		renderPage({
			setup: valuesDue,
			values: {
				values: [
					{
						name: "TEST_DATABASE_URL",
						why: "The tests connect to a scratch database.",
						asked: true,
						set_at: "2026-11-17T10:15:00+00:00",
						problem: null,
					},
					...listed.values,
				],
				done: false,
			},
		});

		// The values step is the current one, mine, and open.
		const list = await screen.findByRole("list", { name: "Setup steps" });
		const current = within(list)
			.getAllByRole("listitem")
			.find((item) => item.getAttribute("aria-current") === "step");
		expect(current?.textContent).toContain(STEP_TITLES.values);
		expect(within(current as HTMLElement).getByText("Needs you")).toBeTruthy();

		const values = await step();
		const rows = within(
			within(values).getByRole("list", { name: "Values" }),
		).getAllByRole("listitem") as [HTMLElement, HTMLElement, HTMLElement];
		// Each an inset with its name in mono, and why.
		expect(rows).toHaveLength(3);
		const [given, missing, cannot] = rows;
		expect(within(given).getByText("TEST_DATABASE_URL").className).toMatch(
			/mono/,
		);
		expect(
			within(given).getByText("The tests connect to a scratch database."),
		).toBeTruthy();
		// Given, with its date, and no field.
		expect(within(given).getByText("Given")).toBeTruthy();
		expect(within(given).getByText(/17 Nov 2026/)).toBeTruthy();
		expect(within(given).queryByLabelText(/The value of/)).toBeNull();
		expect(within(given).getByRole("button", { name: "Replace" })).toBeTruthy();
		// Missing, with its password field and Give.
		expect(within(missing).getByText("Missing")).toBeTruthy();
		expect(
			within(missing)
				.getByLabelText("The value of STRIPE_TEST_KEY")
				.getAttribute("type"),
		).toBe("password");
		expect(within(missing).getByRole("button", { name: "Give" })).toBeTruthy();
		// Cannot be given, with no field.
		expect(within(cannot).getByText("Cannot be given")).toBeTruthy();
		expect(within(cannot).queryByLabelText("The value of PATH")).toBeNull();
		expect(
			within(values).getByRole("button", { name: "Add a value" }),
		).toBeTruthy();
	});

	test("the step lists what the setup asked for, and a value given is never shown", async () => {
		const { giveValue, loadSetup } = renderPage({
			setup: valuesDue,
			values: listed,
		});

		const values = await step();
		expect(within(values).getByText(VALUES_LINE)).toBeTruthy();
		const steps = screen.getByRole("list", { name: "Setup steps" });
		expect(within(steps).getByText("The values its tests need")).toBeTruthy();
		const rows = within(values).getAllByRole("listitem") as [
			HTMLElement,
			HTMLElement,
		];
		expect(rows).toHaveLength(2);
		expect(within(rows[0]).getByText("Missing")).toBeTruthy();
		expect(within(rows[0]).getByText("STRIPE_TEST_KEY")).toBeTruthy();
		expect(
			within(rows[0]).getByText("The payment tests call Stripe's test mode."),
		).toBeTruthy();
		expect(within(rows[1]).getByText("Cannot be given")).toBeTruthy();
		expect(within(rows[1]).queryByLabelText("The value of PATH")).toBeNull();

		// Typed as a password is, given, and gone from the page.
		const field = within(rows[0]).getByLabelText(
			"The value of STRIPE_TEST_KEY",
		);
		expect(field.getAttribute("type")).toBe("password");
		expect(field.getAttribute("autocomplete")).toBe("off");
		fireEvent.change(field, { target: { value: VALUE } });
		const setupReads = loadSetup.mock.calls.length;
		fireEvent.click(within(rows[0]).getByRole("button", { name: "Give" }));

		await waitFor(() =>
			expect(giveValue).toHaveBeenCalledWith(ID, "STRIPE_TEST_KEY", VALUE),
		);
		const given = (await step()).querySelector("li") as HTMLElement;
		await waitFor(() => expect(within(given).getByText("Given")).toBeTruthy());
		expect(
			within(given).queryByLabelText("The value of STRIPE_TEST_KEY"),
		).toBeNull();
		expect(document.body.innerHTML).not.toContain(VALUE);
		await waitFor(() =>
			expect(loadSetup.mock.calls.length).toBeGreaterThan(setupReads),
		);
	});

	test("a value refused says why, and is kept to correct", async () => {
		const { giveValue } = renderPage({ setup: valuesDue, values: listed });
		giveValue.mockImplementation(() =>
			Promise.reject(
				new ApiError({
					status: 422,
					title: "The request breaks a rule",
					detail: "value has 5 characters; it needs at least 8",
					errors: { value: ["has 5 characters; it needs at least 8"] },
				}),
			),
		);

		const row = (await step()).querySelector("li") as HTMLElement;
		const field = within(row).getByLabelText("The value of STRIPE_TEST_KEY");
		fireEvent.change(field, { target: { value: "short" } });
		fireEvent.click(within(row).getByRole("button", { name: "Give" }));

		expect(
			await within(row).findByText(
				/The request breaks a rule\. value has 5 characters; it needs at least 8/,
			),
		).toBeTruthy();
		expect((field as HTMLInputElement).value).toBe("short");
	});

	test("a value it did not list is added, replaced and removed", async () => {
		const { giveValue, removeValue } = renderPage({
			setup: valuesDue,
			values: { values: [], done: true },
		});

		const values = await step();
		expect(within(values).getByText(NOTHING_LISTED)).toBeTruthy();
		fireEvent.click(
			within(values).getByRole("button", { name: "Add a value" }),
		);
		const form = within(values).getByRole("form", { name: "Add a value" });
		fireEvent.change(within(form).getByLabelText("Its name"), {
			target: { value: " DATABASE_URL " },
		});
		fireEvent.change(within(form).getByLabelText("The value"), {
			target: { value: VALUE },
		});
		fireEvent.click(within(form).getByRole("button", { name: "Give" }));
		await waitFor(() =>
			expect(giveValue).toHaveBeenCalledWith(ID, "DATABASE_URL", VALUE),
		);

		const row = await within(values).findByRole("listitem");
		expect(within(row).getByText("DATABASE_URL")).toBeTruthy();
		expect(within(row).getByText("You added it.")).toBeTruthy();
		fireEvent.click(within(row).getByRole("button", { name: "Replace" }));
		expect(
			within(row).getByLabelText("The value of DATABASE_URL"),
		).toBeTruthy();
		fireEvent.click(within(row).getByRole("button", { name: "Cancel" }));
		fireEvent.click(within(row).getByRole("button", { name: "Remove" }));
		await waitFor(() =>
			expect(removeValue).toHaveBeenCalledWith(ID, "DATABASE_URL"),
		);
		await waitFor(() =>
			expect(within(values).queryAllByRole("listitem")).toHaveLength(0),
		);
		expect(document.body.innerHTML).not.toContain(VALUE);
	});

	test("a given value gives the focus back to its button", async () => {
		renderPage({ setup: valuesDue, values: listed });
		const values = await step();
		const row = values.querySelector("li") as HTMLElement;
		/** Neither a password field nor the body has the focus. */
		const kept = (button: HTMLElement) => {
			expect(document.activeElement).toBe(button);
			expect(document.activeElement).not.toBe(document.body);
			expect(document.activeElement?.getAttribute("type")).not.toBe("password");
		};
		/** Types in the field, which has the focus, and presses Enter there;
		 * jsdom does not submit on Enter by itself, so the form is submitted
		 * as a browser does. */
		const enter = async (field: HTMLElement, typed: string) => {
			field.focus();
			fireEvent.change(field, { target: { value: typed } });
			fireEvent.keyDown(field, { key: "Enter" });
			await act(async () => {
				fireEvent.submit(field.closest("form") as HTMLFormElement);
			});
		};

		// A missing value's field has no button that opened it: once given,
		// the focus goes to the Replace that takes its place.
		await enter(
			within(row).getByLabelText("The value of STRIPE_TEST_KEY"),
			VALUE,
		);
		await waitFor(() =>
			expect(
				within(row).queryByLabelText("The value of STRIPE_TEST_KEY"),
			).toBeNull(),
		);
		kept(within(row).getByRole("button", { name: "Replace" }));

		// Replaced, then cancelled, each back on Replace.
		fireEvent.click(within(row).getByRole("button", { name: "Replace" }));
		await enter(
			within(row).getByLabelText("The value of STRIPE_TEST_KEY"),
			VALUE,
		);
		await waitFor(() =>
			expect(
				within(row).queryByLabelText("The value of STRIPE_TEST_KEY"),
			).toBeNull(),
		);
		kept(within(row).getByRole("button", { name: "Replace" }));
		fireEvent.click(within(row).getByRole("button", { name: "Replace" }));
		within(row).getByLabelText("The value of STRIPE_TEST_KEY").focus();
		fireEvent.click(within(row).getByRole("button", { name: "Cancel" }));
		kept(within(row).getByRole("button", { name: "Replace" }));

		// A value added, then the form cancelled, each back on "Add a value".
		fireEvent.click(
			within(values).getByRole("button", { name: "Add a value" }),
		);
		const form = within(values).getByRole("form", { name: "Add a value" });
		fireEvent.change(within(form).getByLabelText("Its name"), {
			target: { value: "DATABASE_URL" },
		});
		await enter(within(form).getByLabelText("The value"), VALUE);
		await waitFor(() =>
			expect(within(values).getByText("DATABASE_URL")).toBeTruthy(),
		);
		kept(within(values).getByRole("button", { name: "Add a value" }));
		fireEvent.click(
			within(values).getByRole("button", { name: "Add a value" }),
		);
		within(values).getByLabelText("The value").focus();
		fireEvent.click(
			within(
				within(values).getByRole("form", { name: "Add a value" }),
			).getByRole("button", { name: "Cancel" }),
		);
		kept(within(values).getByRole("button", { name: "Add a value" }));
	});

	test("the step waits for the setup run and the settings", async () => {
		renderPage({
			setup: {
				...valuesDue,
				settings_waits: true,
				placed: true,
				setup_machine: "mac-mini",
				steps: valuesDue.steps.map((each) =>
					each.step === "settings" ? { ...each, done: false } : each,
				),
			},
			values: listed,
		});

		await screen.findByRole("region", { name: "The settings" });
		expect(screen.queryByRole("region", { name: "The values" })).toBeNull();
	});
});

describe("a project's page, cards first", () => {
	/** A feature of three cards and seven cards on their own: two being built,
	 * two needing me, two queued, one in backlog and three done. */
	const BOARD = boardOf([
		{
			kind: "feature",
			number: 40,
			title: "Export the feeding plan",
			web_url: "https://github.com/Adamniels/Personal-platform/issues/40",
			state: "building",
			progress: { merged: 1, total: 3 },
			collapsed: false,
			merged_on: null,
			actions: [],
			cards: [
				boardCard(43, "done", "Merged · 16 Nov"),
				boardCard(41, "in_progress", "Building"),
				boardCard(42, "queued", "Waits for #41"),
			],
		},
		{
			...OWN_LANE,
			cards: [
				boardCard(12, "needs_you", "Approved. Waits for your merge"),
				boardCard(13, "needs_you", "Waits for your answers"),
				boardCard(14, "in_progress", "Review"),
				boardCard(15, "queued", "Held"),
				boardCard(16, "done", "Merged · 15 Nov"),
				boardCard(17, "done", "Merged · 14 Nov"),
				boardCard(18, "backlog", "octo-stranger is not a trusted account"),
			],
		},
	]);

	/** The rule a selector's block holds in the page's CSS. */
	const rule = (selector: string): string => {
		const escaped = selector.replace(/[.*+?^${}()|[\]\\]/g, "\\$&");
		return css.match(new RegExp(`${escaped}\\s*\\{([^}]*)\\}`))?.[1] ?? "";
	};

	test("the header shows the name and its line, which counts the cards", async () => {
		renderPage({ loadBoard: () => Promise.resolve(BOARD) });

		// The name as the page title, a place, in the heading font.
		const name = await screen.findByRole("heading", {
			level: 1,
			name: "Personal-platform",
		});
		const header = within(name.closest("header") as HTMLElement);

		// The path, Projects / the project.
		expect(path()).toEqual([
			["Projects", "/devflow/projects"],
			["Personal-platform", null],
		]);

		// The line: how long ago it was read, and its cards counted from the
		// board's columns. The repository's caption is gone.
		await waitFor(() =>
			expect(name.closest("header")?.querySelector("p")?.textContent).toBe(
				"Read 2 minutes ago. 10 cards: 2 being built, 2 need you, 2 queued, 1 in backlog, 3 done.",
			),
		);
		expect(
			screen.queryByText(/Adamniels\/Personal-platform/, { selector: "p" }),
		).toBeNull();

		// The stat pills are gone: the line says the counts.
		expect(header.queryByRole("list", { name: "Cards by group" })).toBeNull();
		expect(css).not.toMatch(/\.pills?\b/);
	});

	test("a project never read says so in its line, and one card is a card", async () => {
		renderPage({
			loadProjects: vi.fn(() =>
				Promise.resolve([{ ...PLATFORM, last_read_at: null }]),
			),
			loadBoard: () => Promise.resolve(ONE_CARD),
		});

		const name = await screen.findByRole("heading", {
			level: 1,
			name: "Personal-platform",
		});
		await waitFor(() =>
			expect(name.closest("header")?.querySelector("p")?.textContent).toBe(
				"Not read yet. 1 card: 1 queued.",
			),
		);
	});

	test("workers are a compact card", async () => {
		renderWorkers({
			list: {
				workers: [worker("fodr-mini-1", "2026-11-17T11:59:00+00:00")],
			},
		});
		const card = await panel();
		const workers = within(card);

		// Idle, since its one worker, heard from, is free.
		expect(await workers.findByText("Idle")).toBeTruthy();
		// The count in thin numerals.
		const count = workers.getByText("1", { selector: `.${styles.count}` });
		expect(count).toBeTruthy();
		expect(rule(".count")).toMatch(/font-weight:\s*300/);
		expect(rule(".count")).toMatch(/font-size:\s*var\(--text-num-l-size\)/);
		// Each worker an inset.
		const [row] = within(
			workers.getByRole("list", { name: "Workers" }),
		).getAllByRole("listitem");
		expect(row?.classList.contains(styles.worker as string)).toBe(true);
		expect(
			within(row as HTMLElement).getByText("On mac-mini, worker 1"),
		).toBeTruthy();
	});

	test("a worker quiet for ten minutes leaves the workers Idle", async () => {
		renderWorkers({
			list: {
				workers: [worker("fodr-mini-1", "2026-11-17T11:50:00+00:00")],
			},
		});

		const workers = within(await panel());
		expect(await workers.findByText("Idle")).toBeTruthy();
		expect(workers.queryByText("Running")).toBeNull();
	});

	test("the Settings tab saves, and the header's preset follows", async () => {
		const saved: ProjectSettings = {
			pickup_label: "devflow",
			hold_label: "devflow-hold",
			attention_label: "devflow-attention",
			review_label: "devflow-review",
			owner_task_label: "owner-task",
			waits_for_owner: "always",
			wait_when_marked: true,
			wait_when_paths: true,
			wait_when_decision: true,
			wait_paths: [],
			trusted_logins: [{ login: "octo-owner", mine: true }],
			model_reading: "opus",
			model_building: "opus",
			model_reviewing: "opus",
			run_minutes: 90,
			run_turns: 200,
			run_budget_usd: 25,
			fix_rounds_card: 3,
			fix_rounds_feature: 3,
			check_minutes: 30,
			questions: true,
			daily_token_budget: null,
			runs_on: "subscription",
			api_daily_usd: null,
			agents_change_ci: false,
			rerun_failed_ci: true,
			worker_memory_gb: 2,
			preset: "only_i_merge",
			ci_grant: "not_granted",
			actions_grant: "granted",
		};
		const saveSettings = vi.fn((_id: string, request: SettingsRequest) =>
			Promise.resolve({
				...saved,
				questions: request.questions ?? saved.questions,
				waits_for_owner: request.waits_for_owner ?? saved.waits_for_owner,
				preset: "fully_automatic" as const,
			}),
		);
		renderPage({
			tab: "settings",
			loadSettings: vi.fn(() => Promise.resolve(saved)),
			saveSettings,
		});

		// No summary of the settings on the page: the tab is the settings page.
		const header = (
			await screen.findByRole("heading", {
				level: 1,
				name: "Personal-platform",
			})
		).closest("header") as HTMLElement;
		expect(await within(header).findByText("Only I merge")).toBeTruthy();
		const form = within(await screen.findByRole("form", { name: "Settings" }));
		fireEvent.click(form.getByLabelText("Fully automatic"));
		fireEvent.click(screen.getByRole("button", { name: "Save" }));
		expect(await within(header).findByText("Fully automatic")).toBeTruthy();
		expect(saveSettings).toHaveBeenCalledOnce();
		expect(screen.queryByRole("dialog")).toBeNull();
	});

	test("setup shows in place of the cards while setting up, and above them after a failed check", async () => {
		const failing: ProjectSetup = {
			...REGISTERED,
			state: "setting_up",
			steps: REGISTERED.steps.map((step) =>
				step.step === "check" ? { ...step, done: false } : step,
			),
			check: {
				id: "0190a8f0-0000-7000-8000-00000000c4e1",
				version: "4f6c1c36b0bd2c24e3d5a8f5d8c0e0a3a0e3b9a1",
				commit: "9a1b2c3d4e5f60718293a4b5c6d7e8f901234567",
				passed: false,
				exit_code: 1,
				output: "npm test\nFAIL src/list.test.ts",
				pictures: [],
				pictures_note: null,
				checked_at: "2026-11-17T11:40:00+00:00",
				again_asked: false,
			},
		};
		const { loadBoard } = renderPage({ setup: failing });

		// Setting up: its steps in place of the cards, which are not read.
		const setup = await screen.findByRole("article", { name: "Setting it up" });
		expect(screen.queryByRole("region", { name: "Board" })).toBeNull();
		expect(loadBoard).not.toHaveBeenCalled();
		// In the Board tab, in place of the board.
		expect(
			screen.getByRole("tabpanel", { name: "Board" }).contains(setup),
		).toBe(true);
		cleanup();

		// Registered, a newer version's check failed: above the cards.
		renderPage({
			setup: { ...failing, state: "registered" },
			loadBoard: () => Promise.resolve(BOARD),
		});
		const above = await screen.findByRole("article", { name: "Check failed" });
		const cards = await screen.findByRole("region", { name: "Board" });
		expect(
			above.compareDocumentPosition(cards) & Node.DOCUMENT_POSITION_FOLLOWING,
		).toBeTruthy();
	});
});
