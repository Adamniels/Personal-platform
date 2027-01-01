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
import { navigate } from "./address";
import { App } from "./app";
import { fakeEvents } from "./events.testing";
import type { NextCard, RunningApi, RunningList, RunningRun } from "./running";
import { featurePath } from "./sections";
import { amount } from "./tokens";

const NOW = Date.parse("2027-01-15T12:00:00Z");
const PROJECT = "11111111-1111-1111-1111-111111111111";
const RUN = "22222222-2222-2222-2222-222222222222";
const OTHER = "33333333-3333-3333-3333-333333333333";
const LIST = "/devflow/api/running/events";
const LOG = `/devflow/api/projects/${PROJECT}/runs/${RUN}/log/events`;

function run(overrides: Partial<RunningRun> = {}): RunningRun {
	return {
		run_id: RUN,
		project_id: PROJECT,
		project_name: "Fodr",
		worker_id: "44444444-4444-4444-4444-444444444444",
		worker_name: "fodr-1",
		kind: "build",
		state: "running",
		stopping: false,
		card_number: 51,
		feature_number: null,
		title: "Share a plan by link",
		fix_round: null,
		model: "opus",
		// 14 minutes and 5 seconds before now.
		started_at: "2027-01-15T11:45:55+00:00",
		tokens: 120_000,
		cache_reads: 2_100_000,
		feature_title: null,
		...overrides,
	};
}

function list(
	runs: RunningRun[],
	next: NextCard[] = [],
	next_more = 0,
): RunningList {
	return {
		runs,
		busy_workers: new Set(runs.map((each) => each.worker_id)).size,
		next,
		next_more,
	};
}

const TICK = "55555555-5555-5555-5555-555555555555";

function nextCard(overrides: Partial<NextCard> = {}): NextCard {
	return {
		project_id: PROJECT,
		project_name: "Fodr",
		number: 52,
		title: "Revoke a shared link",
		state: "queued",
		job: "build",
		reason: "Waits for #51, which it depends on",
		link: "card",
		link_card: 51,
		feature: null,
		run_now: false,
		...overrides,
	};
}

/** The rows of "Next up", by their card's number and title. */
function nextRow(name: string): HTMLElement {
	const table = screen.getByRole("table", { name: "Next up" });
	const row = within(table)
		.getAllByRole("row")
		.find((each) => within(each).queryByRole("link", { name }));
	if (!row) throw new Error(`no row for ${name}`);
	return row;
}

/** A read of the list held until the test answers it. */
function heldRead() {
	let answer: (list: RunningList) => void = () => {};
	const read = new Promise<RunningList>((resolve) => {
		answer = resolve;
	});
	return {
		load: () => read,
		answer: async (list: RunningList) => {
			await act(async () => {
				answer(list);
				await read;
			});
		},
	};
}

/** Waits until the row of "Next up" named `name` gives `reason`. */
async function reasonIs(name: string, reason: string) {
	await waitFor(() =>
		expect(within(nextRow(name)).getAllByText(reason).length).toBeGreaterThan(
			0,
		),
	);
}

/** The first "Run now anyway" in a row of "Next up": the reason is in its
 * column on a wide screen and under the title on a phone, both rendered. */
function runNowIn(name: string): HTMLElement {
	const [button] = within(nextRow(name)).getAllByRole("button", {
		name: "Run now anyway",
	});
	if (!button) throw new Error(`no Run now anyway in ${name}`);
	return button;
}

/** Every link in `row` named `name` goes to `href`: the reason is in its
 * column on a wide screen and under the title on a phone, one of them shown. */
function linksTo(row: HTMLElement, name: string, href: string) {
	const links = within(row).getAllByRole("link", { name });
	expect(links.length).toBeGreaterThan(0);
	for (const link of links) expect(link.getAttribute("href")).toBe(href);
}

/** Dev flow at Running now, its list and streams the test's own, and the
 * clock at `clock.now`, which the test moves. `first` is the list each read
 * answers, or the read itself, for a test that holds it. */
function openRunning(
	first: RunningList | RunningApi["loadRunning"],
	stopRun: RunningApi["stopRun"] = () => Promise.resolve(),
	runNow: RunningApi["runNow"] = () => Promise.resolve(),
	closeCopy: RunningApi["closeCopy"] = () => Promise.resolve(),
) {
	window.history.pushState(null, "", "/devflow/running");
	const events = fakeEvents();
	const clock = { now: NOW };
	const api: RunningApi = {
		loadRunning:
			typeof first === "function" ? first : () => Promise.resolve(first),
		stopRun,
		runNow,
		closeCopy,
		openEvents: events.open,
	};
	render(
		<App
			loadStatus={() => new Promise(() => {})}
			waiting={{
				loadWaiting: () => new Promise(() => {}),
				refresh: () => Promise.resolve(),
			}}
			running={api}
			pauses={{
				loadPaused: () => Promise.resolve({ paused: false, paused_at: null }),
				pauseAll: () => Promise.resolve(),
			}}
			machines={{
				loadMachines: () => new Promise(() => {}),
				newEnrollment: () => new Promise(() => {}),
				removeMachine: () => Promise.resolve(),
				saveKeepFree: (_id: string, gb: number) => Promise.resolve(gb),
			}}
			now={() => clock.now}
		/>,
	);
	return { events, clock };
}

/** The page's title, its name in the menu alone: the busy workers are
 * counted on the menu's row. */
function title() {
	return screen.getByRole("heading", { level: 1 }).textContent;
}

// jsdom has HTMLDialogElement and its `open` attribute, but neither showModal
// nor close. These stand in for the browser's, as claude-login.test.tsx's do.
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

/** "Dark mode" next up, for the reason `reason`. */
const DARK = "#61 Dark mode";
function dark(reason: string): RunningList {
	return list([], [nextCard({ number: 61, title: "Dark mode", reason })]);
}

describe("Running now", () => {
	test("a copy is a row of its own, with its link and Close it, counted in no busy worker", async () => {
		const closeCopy = vi.fn(() => Promise.resolve());
		const copy = {
			project_id: "11111111-1111-1111-1111-111111111111",
			project: "Personal-platform",
			feature: 721,
			feature_title: "Try a feature before it is merged",
			state: "up",
			address: "https://try.tail1234.ts.net/devflow",
		};
		openRunning({ ...list([]), copy }, undefined, undefined, closeCopy);
		const row = await screen.findByRole("article", {
			name: "You are trying Try a feature before it is merged",
		});
		expect(
			within(row)
				.getByRole("link", { name: "Open Try a feature before it is merged" })
				.getAttribute("href"),
		).toBe("https://try.tail1234.ts.net/devflow");
		expect(
			within(row)
				.getByRole("link", { name: "Open the feature" })
				.getAttribute("href"),
		).toBe(featurePath(copy.project_id, 721));
		// No run is under way: the copy is no busy worker.
		expect(screen.getByText("Nothing is running")).toBeTruthy();
		fireEvent.click(within(row).getByRole("button", { name: "Close it" }));
		await waitFor(() => expect(closeCopy).toHaveBeenCalled());
	});

	test("a copy on its way up has no link to open yet", async () => {
		openRunning({
			...list([]),
			copy: {
				project_id: "11111111-1111-1111-1111-111111111111",
				project: "Personal-platform",
				feature: 721,
				feature_title: "Try a feature before it is merged",
				state: "building",
				address: null,
			},
		});
		const row = await screen.findByRole("article", {
			name: "You are trying Try a feature before it is merged",
		});
		expect(within(row).getByText("Building")).toBeTruthy();
		expect(
			within(row).queryByRole("link", {
				name: "Open Try a feature before it is merged",
			}),
		).toBeNull();
	});

	test("a run says its card, what is done to it and for how long", async () => {
		const { events, clock } = openRunning(
			list([
				run({ feature_title: "Find your way around" }),
				run({
					run_id: OTHER,
					worker_id: "55555555-5555-5555-5555-555555555555",
					kind: "conflict",
					card_number: 235,
					title: "Decks and cards, the pages",
					feature_title: null,
				}),
			]),
		);

		const panel = await screen.findByRole("article", {
			name: "#51 Share a plan by link",
		});
		expect(title()).toBe("Running now");
		// Its title, under it the project and the feature, then what is done to
		// it and for how long.
		expect(within(panel).getByText("Fodr · Find your way around")).toBeTruthy();
		expect(within(panel).getByText("Building")).toBeTruthy();
		expect(within(panel).getByText("for 14 min 5 s")).toBeTruthy();
		// A card on its own says its project alone; a conflict is joining
		// changes.
		const other = screen.getByRole("article", {
			name: "#235 Decks and cards, the pages",
		});
		expect(within(other).getByText("Fodr")).toBeTruthy();
		expect(within(other).getByText("Joining changes")).toBeTruthy();

		// The worker, the model and the tokens are not in view, but under
		// "Technical details", closed.
		expect(within(panel).queryByText(/fodr-1/)).toBeNull();
		expect(within(panel).queryByText(/opus/)).toBeNull();
		expect(within(panel).queryByText(/120 k/)).toBeNull();
		const details = within(panel).getByRole("button", {
			name: "Technical details",
		});
		expect(details.getAttribute("aria-expanded")).toBe("false");
		fireEvent.click(details);
		expect(details.getAttribute("aria-expanded")).toBe("true");
		expect(within(panel).getByText("fodr-1")).toBeTruthy();
		expect(
			within(panel).getByText("44444444-4444-4444-4444-444444444444"),
		).toBeTruthy();
		expect(within(panel).getByText("opus")).toBeTruthy();
		expect(within(panel).getByText("120 k")).toBeTruthy();
		expect(within(panel).getByText("2.1 M")).toBeTruthy();

		// The actions: the card's page, and Stop now.
		expect(
			within(panel)
				.getByRole("link", { name: "Open the card" })
				.getAttribute("href"),
		).toBe(`/devflow/projects/${PROJECT}/cards/51`);
		expect(
			within(panel).getByRole("button", { name: "Stop now" }),
		).toBeTruthy();

		// The time ticks each second.
		clock.now += 1000;
		await within(panel).findByText("for 14 min 6 s", {}, { timeout: 2500 });

		// A review of it, from the list's stream, says so.
		events.at(LIST).send(
			"running",
			list([
				run({
					kind: "fix",
					fix_round: 2,
					feature_title: "Find your way around",
				}),
			]),
		);
		await within(panel).findByText("Fixing");
		expect(within(panel).getByText("2")).toBeTruthy();
	});

	test("a run's log is closed until it is opened, and then live", async () => {
		const { events } = openRunning(list([run()]));
		const panel = await screen.findByRole("article", {
			name: "#51 Share a plan by link",
		});

		// Closed: no log, and "Show the log".
		expect(within(panel).queryByRole("log")).toBeNull();
		const fold = within(panel).getByRole("button", { name: "Show the log" });
		expect(fold.getAttribute("aria-expanded")).toBe("false");

		// Opened, its lines arrive as they come, each as text, never as HTML.
		fireEvent.click(fold);
		expect(fold.getAttribute("aria-expanded")).toBe("true");
		expect(fold.textContent).toBe("Hide the log");
		const shown = within(panel).getByRole("log", { name: "Log of #51" });
		expect(within(shown).getByText("No line yet.")).toBeTruthy();
		const log = events.at(LOG);
		log.send("line", { seq: 1, at: "", kind: "system", text: "Cloning" }, 1);
		log.send(
			"line",
			{ seq: 2, at: "", kind: "tool", text: "Read app/routes/plan.ts" },
			2,
		);
		log.send(
			"line",
			{ seq: 3, at: "", kind: "text", text: "<b>Writing</b> the test" },
			3,
		);
		log.send("line", { seq: 4, at: "", kind: "tool_result", text: "ok" }, 4);
		// A line the page already has, after a reconnect, is shown once.
		log.send("line", { seq: 2, at: "", kind: "tool", text: "Read again" }, 2);
		const lines = within(shown).getAllByRole("listitem");
		expect(lines.map((line) => line.textContent)).toEqual([
			"Cloning",
			"Read app/routes/plan.ts",
			"<b>Writing</b> the test",
			"ok",
		]);
		// A tool's name is bold.
		expect(within(lines[1] as HTMLElement).getByText("Read").tagName).toBe(
			"STRONG",
		);
		expect(panel.querySelector("b")).toBeNull();

		// The run ends: its log's stream is closed.
		log.send("end", {});
		expect(log.closed).toBe(true);
	});

	test("no stream of a log is open while it is closed", async () => {
		const { events } = openRunning(list([run()]));
		const panel = await screen.findByRole("article", {
			name: "#51 Share a plan by link",
		});
		const logs = () => events.opened.filter((each) => each.url === LOG);

		// Closed as the page opens: no stream of its log.
		expect(logs()).toEqual([]);

		// Opened, one; closed again, it is closed and the log gone.
		fireEvent.click(
			within(panel).getByRole("button", { name: "Show the log" }),
		);
		expect(logs().map((each) => each.closed)).toEqual([false]);
		fireEvent.click(
			within(panel).getByRole("button", { name: "Hide the log" }),
		);
		expect(logs().map((each) => each.closed)).toEqual([true]);
		expect(within(panel).queryByRole("log")).toBeNull();

		// Opened again, it is remembered while the page is open: another page
		// of Dev flow closes its stream, and coming back opens the log again.
		fireEvent.click(
			within(panel).getByRole("button", { name: "Show the log" }),
		);
		expect(logs().map((each) => each.closed)).toEqual([true, false]);
		act(() => navigate("/devflow/machines"));
		expect(logs().every((each) => each.closed)).toBe(true);
		act(() => navigate("/devflow/running"));
		const back = await screen.findByRole("article", {
			name: "#51 Share a plan by link",
		});
		expect(within(back).getByRole("log", { name: "Log of #51" })).toBeTruthy();
		expect(logs().map((each) => each.closed)).toEqual([true, true, false]);
	});

	test("Stop now asks, then stops", async () => {
		const stopRun = vi.fn<RunningApi["stopRun"]>(() => Promise.resolve());
		openRunning(list([run()]), stopRun);
		const panel = await screen.findByRole("article", {
			name: "#51 Share a plan by link",
		});

		// Cancelled, nothing is sent.
		fireEvent.click(within(panel).getByRole("button", { name: "Stop now" }));
		let dialog = await screen.findByRole("dialog", { name: "Stop this run?" });
		expect(
			within(dialog).getByText(
				"What it did is kept on its branch, and it waits for you.",
			),
		).toBeTruthy();
		fireEvent.click(within(dialog).getByRole("button", { name: "Cancel" }));
		await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
		expect(stopRun).not.toHaveBeenCalled();

		// Confirmed, the stop is posted and the panel says it is stopping.
		fireEvent.click(within(panel).getByRole("button", { name: "Stop now" }));
		dialog = await screen.findByRole("dialog", { name: "Stop this run?" });
		fireEvent.click(within(dialog).getByRole("button", { name: "Stop now" }));
		await within(panel).findByText("Stopping…");
		// The dialog sits in the panel and closes in an effect that may come
		// after "Stopping…" shows; until then its own "Stop now" is found.
		await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
		expect(stopRun).toHaveBeenCalledWith(PROJECT, RUN);
		expect(
			within(panel).queryByRole("button", { name: "Stop now" }),
		).toBeNull();
	});

	test("a card outside its schedule says when, with Edit schedules", async () => {
		openRunning(
			list(
				[run()],
				[
					nextCard({
						number: 60,
						title: "Night work",
						reason: "Outside its schedule, runs again Fri 22:00",
						link: "schedules",
						link_card: null,
					}),
					nextCard({
						number: 61,
						title: "Nothing on",
						reason: "No schedule is on",
						link: "schedules",
						link_card: null,
					}),
				],
			),
		);
		await screen.findByRole("article", { name: "#51 Share a plan by link" });

		// The sentence is said, and what to do is its own link, to the settings
		// page's card.
		for (const [row, reason] of [
			["#60 Night work", "Outside its schedule, runs again Fri 22:00"],
			["#61 Nothing on", "No schedule is on"],
		] as const) {
			const shown = nextRow(row);
			expect(within(shown).getAllByText(reason).length).toBeGreaterThan(0);
			expect(within(shown).queryByRole("link", { name: reason })).toBeNull();
			linksTo(
				shown,
				"Edit schedules",
				`/devflow/projects/${PROJECT}/settings#settings-schedules`,
			);
		}
	});

	test("a card held by the daily budget says until when, with Raise the budget", async () => {
		const reason = "Daily budget reached, runs again at Sat 00:00";
		openRunning(
			list(
				[run()],
				[
					nextCard({
						number: 62,
						title: "Over budget",
						reason,
						link: "budget",
						link_card: null,
					}),
				],
			),
		);
		await screen.findByRole("article", { name: "#51 Share a plan by link" });

		// The sentence is said, and what to do is its own link, to the settings
		// page's card "Usage".
		const shown = nextRow("#62 Over budget");
		expect(within(shown).getAllByText(reason).length).toBeGreaterThan(0);
		expect(within(shown).queryByRole("link", { name: reason })).toBeNull();
		linksTo(
			shown,
			"Raise the budget",
			`/devflow/projects/${PROJECT}/settings#usage`,
		);
	});

	test("a card at the usage limit or the key's cap says why, with Change how it runs", async () => {
		const reason = "API key spend reached for today, 10.00 of 10 USD";
		openRunning(
			list(
				[run()],
				[
					nextCard({
						number: 63,
						title: "Over the cap",
						reason,
						link: "runs_on",
						link_card: null,
					}),
				],
			),
		);
		await screen.findByRole("article", { name: "#51 Share a plan by link" });
		const shown = nextRow("#63 Over the cap");
		expect(within(shown).getAllByText(reason).length).toBeGreaterThan(0);
		expect(within(shown).queryByRole("link", { name: reason })).toBeNull();
		linksTo(
			shown,
			"Change how it runs",
			`/devflow/projects/${PROJECT}/settings#usage`,
		);
	});

	test("a card outside its schedule offers run now anyway, for its feature or itself", async () => {
		const runNow = vi.fn<RunningApi["runNow"]>(() => Promise.resolve());
		openRunning(
			list(
				[run()],
				[
					nextCard({
						number: 60,
						title: "Night work",
						reason: "No schedule is on",
						link: "schedules",
						link_card: null,
						run_now: true,
					}),
					nextCard({
						number: 71,
						title: "A feature's card",
						reason: "No schedule is on",
						link: "schedules",
						link_card: null,
						feature: 70,
						run_now: true,
					}),
					nextCard(),
				],
			),
			undefined,
			runNow,
		);
		await screen.findByRole("article", { name: "#51 Share a plan by link" });

		// A card on its own runs itself now; a card of a feature, its feature.
		fireEvent.click(runNowIn("#60 Night work"));
		await waitFor(() =>
			expect(runNow).toHaveBeenCalledWith(PROJECT, "cards", 60),
		);
		expect(
			await screen.findByText("Running #60 outside the schedule"),
		).toBeTruthy();
		fireEvent.click(runNowIn("#71 A feature's card"));
		await waitFor(() =>
			expect(runNow).toHaveBeenCalledWith(PROJECT, "features", 70),
		);

		// A row with another reason offers nothing.
		expect(
			within(nextRow("#52 Revoke a shared link")).queryByRole("button", {
				name: "Run now anyway",
			}),
		).toBeNull();
	});

	test("next up lists cards with their reason and its link", async () => {
		const { events } = openRunning(
			list(
				[run()],
				[
					nextCard(),
					nextCard({
						project_id: OTHER,
						project_name: "Personal-platform",
						number: 236,
						title: "Scheduling",
						state: "reviewing",
						job: "review",
						reason: "Next for platform-1, after its current run",
						link: null,
						link_card: null,
					}),
					nextCard({
						project_id: TICK,
						project_name: "Tick",
						number: 9,
						title: "Sync conflict on wake",
						job: "read",
						reason: "No worker is running for Tick",
						link: "project_page",
						link_card: null,
					}),
					nextCard({
						number: 53,
						title: "Answer the questions",
						job: null,
						reason: "Waits for your answers on #50",
						link: "waiting_for_you",
						link_card: null,
					}),
					nextCard({
						project_id: OTHER,
						project_name: "Personal-platform",
						number: 240,
						title: "Fix the list",
						state: "fixing",
						job: "fix",
						reason: "No Claude login",
						link: "settings",
						link_card: null,
					}),
					nextCard({
						project_id: TICK,
						project_name: "Tick",
						number: 12,
						title: "Dark mode",
						reason: null,
						link: null,
						link_card: null,
					}),
				],
			),
		);

		// Under the panels, its heading with how many come next.
		await screen.findByRole("article", { name: "#51 Share a plan by link" });
		const heading = screen.getByRole("heading", { name: /^Next up/ });
		expect(heading.textContent).toBe("Next up 6");
		const table = screen.getByRole("table", { name: "Next up" });
		expect(
			within(table)
				.getAllByRole("columnheader")
				.map((each) => each.textContent),
		).toEqual(["Card", "Project", "What it waits for"]);

		// Each card, in the order given, linked to its page, with its project.
		const blocked = nextRow("#52 Revoke a shared link");
		linksTo(
			blocked,
			"#52 Revoke a shared link",
			`/devflow/projects/${PROJECT}/cards/52`,
		);
		expect(within(blocked).getAllByText("Fodr").length).toBeGreaterThan(0);
		// Its reason, linked to where it is acted on: the card it waits for.
		linksTo(
			blocked,
			"Waits for #51, which it depends on",
			`/devflow/projects/${PROJECT}/cards/51`,
		);

		// A reason with no place to act is said, not linked.
		const busy = nextRow("#236 Scheduling");
		expect(
			within(busy).getAllByText("Next for platform-1, after its current run")
				.length,
		).toBeGreaterThan(0);
		expect(
			within(busy).queryByRole("link", {
				name: "Next for platform-1, after its current run",
			}),
		).toBeNull();

		// The project's page, "Needs you" and the settings.
		const noWorker = nextRow("#9 Sync conflict on wake");
		linksTo(
			noWorker,
			"No worker is running for Tick",
			`/devflow/projects/${TICK}`,
		);
		linksTo(
			nextRow("#53 Answer the questions"),
			"Waits for your answers on #50",
			"/devflow",
		);
		const login = nextRow("#240 Fix the list");
		linksTo(login, "No Claude login", "/devflow/projects");

		// A card that runs as soon as a worker asks has no reason.
		expect(
			within(nextRow("#12 Dark mode")).getAllByText("Next to start").length,
		).toBeGreaterThan(0);

		// A reason that changes arrives with the list's stream.
		events
			.at(LIST)
			.send(
				"running",
				list(
					[run()],
					[nextCard({ reason: null, link: null, link_card: null })],
				),
			);
		await waitFor(() =>
			expect(
				within(nextRow("#52 Revoke a shared link")).getAllByText(
					"Next to start",
				).length,
			).toBeGreaterThan(0),
		);
		expect(screen.getByRole("heading", { name: /^Next up/ }).textContent).toBe(
			"Next up 1",
		);
	});

	test("an older read does not replace what the stream sent", async () => {
		const read = heldRead();
		const { events } = openRunning(read.load);

		// The first read is under way when everything is paused, and the
		// stream sends the list that says so.
		events.at(LIST).send("running", dark("Everything is paused: continue it"));
		await reasonIs(DARK, "Everything is paused: continue it");

		// The first read answers last, with the list from before the pause.
		await read.answer(dark("No Claude login"));
		await reasonIs(DARK, "Everything is paused: continue it");
		expect(within(nextRow(DARK)).queryAllByText("No Claude login")).toEqual([]);
	});

	test("lists the stream sends close together show the last one", async () => {
		const read = heldRead();
		const { events } = openRunning(read.load);

		const stream = events.at(LIST);
		stream.send("running", dark("No Claude login"));
		stream.send("running", dark("Everything is paused: continue it"));
		await read.answer(dark("No worker is running for Fodr"));

		await reasonIs(DARK, "Everything is paused: continue it");
		const row = within(nextRow(DARK));
		expect(row.queryAllByText("No Claude login")).toEqual([]);
		expect(row.queryAllByText("No worker is running for Fodr")).toEqual([]);
	});

	test("the list is still read when the stream sends nothing", async () => {
		const read = heldRead();
		openRunning(read.load);

		await screen.findByRole("heading", { level: 1, name: "Running now" });
		await read.answer(dark("No Claude login"));
		await reasonIs(DARK, "No Claude login");
	});

	test("a long list says how many more", async () => {
		const many = Array.from({ length: 50 }, (_, index) =>
			nextCard({ number: 100 + index, title: `Card ${100 + index}` }),
		);
		openRunning(list([], many, 7));

		const table = await screen.findByRole("table", { name: "Next up" });
		expect(within(table).getAllByRole("row")).toHaveLength(51);
		expect(screen.getByText("and 7 more")).toBeTruthy();
		// The heading counts every card that comes next.
		expect(screen.getByRole("heading", { name: /^Next up/ }).textContent).toBe(
			"Next up 57",
		);
		// With nothing running, the panels say so above it.
		expect(screen.getByText("Nothing is running")).toBeTruthy();
	});

	test("nothing next says so", async () => {
		openRunning(list([run()]));

		expect(await screen.findByText("Nothing waits to run.")).toBeTruthy();
		expect(screen.queryByRole("table", { name: "Next up" })).toBeNull();
	});

	test("Pause everything is last on the page, with its line", async () => {
		openRunning(list([run()], [nextCard()]));

		const pause = await screen.findByRole("switch", {
			name: "Pause everything",
		});
		expect(
			screen.getByText(
				"Nothing new starts in any project; runs under way finish.",
			),
		).toBeTruthy();
		// After the runs and Next up.
		const next = screen.getByRole("table", { name: "Next up" });
		const panel = screen.getByRole("article", {
			name: "#51 Share a plan by link",
		});
		for (const before of [panel, next])
			expect(
				before.compareDocumentPosition(pause) &
					Node.DOCUMENT_POSITION_FOLLOWING,
			).toBeTruthy();
	});

	test("no busy worker says so", async () => {
		openRunning(list([]));

		expect(await screen.findByText("Nothing is running")).toBeTruthy();
		expect(screen.getByText("Your workers are waiting for work.")).toBeTruthy();
		expect(title()).toBe("Running now");
	});
});

describe("amount", () => {
	test("a count is short, and one that rounds to 1000 k reads 1 M", () => {
		expect(amount(950)).toBe("950");
		expect(amount(1500)).toBe("1.5 k");
		expect(amount(120_000)).toBe("120 k");
		expect(amount(999_499)).toBe("999 k");
		expect(amount(999_500)).toBe("1 M");
		expect(amount(2_100_000)).toBe("2.1 M");
	});
});
