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
import { useCallback, useState } from "react";
import { afterEach, describe, expect, test, vi } from "vitest";
import { useActing } from "./acting";
import type { RunLogPage } from "./run-log";
import {
	CLOSED,
	type Copy,
	type FeatureTry,
	FIRST_START,
	MORE_TIME,
	ours,
	START_AGAIN,
	TRY_IT,
	TRY_READ_EVERY_MS,
	type TryApi,
	TryIt,
	tryState,
	underWay,
	useReadWhile,
	WHAT_IT_IS,
} from "./try-it";

const PROJECT = "11111111-1111-1111-1111-111111111111";
const ASKED = "2026-12-30T10:00:00Z";
const NOW = Date.parse("2026-12-30T10:02:05Z");

function copy(overrides: Partial<Copy> = {}): Copy {
	return {
		id: "01a3185c-5000-7000-8000-0000000000c1",
		project_id: PROJECT,
		project: "Fodr",
		feature: 38,
		feature_title: "Feeding plan, version 2",
		commit: `abc1234${"0".repeat(33)}`,
		machine: "mac-mini",
		borrows: false,
		waits_for_place: false,
		state: "waiting",
		address: null,
		problem: null,
		asked_at: ASKED,
		up_at: null,
		close_at: null,
		ended_at: null,
		commit_title: "Show the plan on the phone",
		commit_at: "2026-12-30T08:00:00Z",
		login: { user: "maja@example.com", password: "try-it-1" },
		...overrides,
	};
}

/** Matches the paragraph whose whole text matches `pattern`, across the
 * elements inside it. */
function saying(pattern: RegExp) {
	return (_: string, element: Element | null) =>
		element?.tagName === "P" && pattern.test(element.textContent ?? "");
}

function tried(overrides: Partial<FeatureTry> = {}): FeatureTry {
	return {
		offered: true,
		borrows: false,
		first: false,
		copy: null,
		waits_for: null,
		run: null,
		log_tail: [],
		other: null,
		...overrides,
	};
}

/** The card as the feature's page draws it, on data `read` answers, read
 * again by the page as it follows what was pressed. */
function Harness({
	read,
	api,
	clipboard,
}: {
	read: () => Promise<FeatureTry>;
	api: TryApi;
	clipboard: (text: string) => Promise<void>;
}) {
	const [data, setData] = useState<{ try: FeatureTry } | null>(null);
	const load = useCallback(
		() => read().then((next) => setData({ try: next })),
		[read],
	);
	const acting = useActing(data, load);
	useReadWhile(underWay(tryState(data?.try.copy)), load);
	if (data === null) {
		void load();
		return null;
	}
	return (
		<TryIt
			of={{
				project: PROJECT,
				number: 38,
				title: "Feeding plan, version 2",
				name: "Fodr",
			}}
			tried={data.try}
			api={api}
			acting={acting}
			copy={clipboard}
			log={{
				project: PROJECT,
				load: () => new Promise<RunLogPage>(() => {}),
			}}
			now={() => NOW}
		/>
	);
}

function show(
	first: FeatureTry,
	{
		api = {},
		reads,
		clipboard = vi.fn(() => Promise.resolve()),
	}: {
		api?: Partial<TryApi>;
		reads?: () => Promise<FeatureTry>;
		clipboard?: (text: string) => Promise<void>;
	} = {},
) {
	const calls: TryApi = {
		askForCopy: vi.fn(() => Promise.resolve()),
		closeCopy: vi.fn(() => Promise.resolve()),
		giveMoreTime: vi.fn(() => Promise.resolve()),
		...api,
	};
	const read = vi.fn(reads ?? (() => Promise.resolve(first)));
	render(
		<ToastProvider>
			<Harness read={read} api={calls} clipboard={clipboard} />
		</ToastProvider>,
	);
	return { calls, read, clipboard };
}

const card = () => screen.findByRole("article", { name: "Try it" });

HTMLDialogElement.prototype.showModal ??= function (this: HTMLDialogElement) {
	this.open = true;
	this.querySelector("button")?.focus();
};
HTMLDialogElement.prototype.close ??= function (this: HTMLDialogElement) {
	if (!this.open) return;
	this.open = false;
	this.dispatchEvent(new Event("close"));
};

afterEach(() => {
	cleanup();
	vi.useRealTimers();
});

describe("Try it", () => {
	test("the card says each state in words", async () => {
		const states: [FeatureTry, string, string][] = [
			[tried(), "Not tried", WHAT_IT_IS],
			[
				tried({
					copy: copy({ borrows: true, waits_for_place: true }),
					waits_for: "Settings is a page of its own",
				}),
				"Waiting for a worker",
				"Waits for Settings is a page of its own to finish",
			],
			[
				tried({ copy: copy() }),
				"Waiting for a machine",
				"Waits for mac-mini to begin it",
			],
			[
				tried({ copy: copy({ state: "building" }) }),
				"Building",
				"mac-mini builds the feature's branch.",
			],
			[
				tried({ copy: copy({ state: "starting" }) }),
				"Starting",
				"The project starts with made up data.",
			],
			[
				tried({
					copy: copy({
						state: "up",
						address: "https://try.tail1234.ts.net/app",
						up_at: ASKED,
						close_at: "2026-12-30T12:00:00Z",
					}),
				}),
				"Up",
				"Open Feeding plan, version 2",
			],
			[
				tried({
					copy: copy({
						state: "failed",
						problem:
							"The project did not answer at http://localhost:5173 within 30 minutes",
						ended_at: ASKED,
					}),
				}),
				"Failed",
				"The project did not answer at http://localhost:5173 within 30 minutes",
			],
			[
				tried({ copy: copy({ state: "ended", ended_at: ASKED }) }),
				"Closed",
				"Closed. Nothing in it was kept.",
			],
			[
				tried({
					copy: copy({
						state: "ended",
						ended_at: ASKED,
						problem: "Its time was up, so it closed by itself",
					}),
				}),
				"Closed",
				"Its time was up, so it closed by itself.",
			],
		];
		for (const [state, word, line] of states) {
			show(state);
			const shown = await card();
			// Its status label, beside the card's title.
			expect(shown.querySelector("h2")?.parentElement?.textContent).toBe(
				`Try it${word}`,
			);
			expect(within(shown).getByText(line)).toBeTruthy();
			cleanup();
		}

		// Under way: the three steps, the current one first to come, how long
		// it has taken, and the first start's line the first time.
		show(tried({ first: true, copy: copy({ state: "building" }) }));
		const steps = within(await card()).getByRole("list", {
			name: "Starting the copy",
		});
		expect(within(steps).getAllByRole("listitem")).toHaveLength(3);
		expect(within(steps).getByText("Finding a place")).toBeTruthy();
		expect(within(steps).getByText("Building")).toBeTruthy();
		expect(within(steps).getByText("Starting")).toBeTruthy();
		expect(screen.getByText("2 min 5 s so far")).toBeTruthy();
		expect(screen.getByText(FIRST_START)).toBeTruthy();
		cleanup();
		show(tried({ copy: copy({ state: "building" }) }));
		await card();
		expect(screen.queryByText(FIRST_START)).toBeNull();
	});

	test("it says before starting whether a worker will be held", async () => {
		show(tried({ borrows: true }));
		expect(
			within(await card()).getByText(
				"Building in Fodr waits while you try it.",
			),
		).toBeTruthy();
		cleanup();

		show(tried({ borrows: false }));
		const shown = await card();
		expect(within(shown).getByText(WHAT_IT_IS)).toBeTruthy();
		expect(within(shown).queryByText(/waits while you try it/)).toBeNull();
	});

	test("an address is a link only when it is ours to open", async () => {
		expect(ours("https://try.tail1234.ts.net/app")).toBe(true);
		expect(ours("https://try-1.tail1234.ts.net")).toBe(true);
		expect(ours("http://try.tail1234.ts.net/")).toBe(false);
		expect(ours("https://try.tail1234.ts.net:8443/")).toBe(false);
		expect(ours("https://platform.test/devflow")).toBe(false);
		expect(ours("https://user:pw@try.tail1234.ts.net/")).toBe(false);
		expect(ours("javascript:alert(1)")).toBe(false);

		show(
			tried({
				copy: copy({
					state: "up",
					address: "https://try.tail1234.ts.net/app",
				}),
			}),
		);
		const link = within(await card()).getByRole("link", {
			name: "Open Feeding plan, version 2",
		});
		expect(link.getAttribute("href")).toBe("https://try.tail1234.ts.net/app");
		expect(link.getAttribute("target")).toBe("_blank");
		expect(link.getAttribute("rel")).toBe("noreferrer");
		cleanup();

		show(
			tried({
				copy: copy({ state: "up", address: "https://platform.test/x" }),
			}),
		);
		const shown = await card();
		expect(within(shown).queryByRole("link")).toBeNull();
		// Shown as text, so it can still be read and copied.
		expect(within(shown).getByText("https://platform.test/x")).toBeTruthy();
	});

	test("the login is shown and can be copied", async () => {
		const clipboard = vi.fn(() => Promise.resolve());
		show(
			tried({
				copy: copy({
					state: "up",
					address: "https://try.tail1234.ts.net/app",
					close_at: "2026-12-30T12:00:00Z",
				}),
			}),
			{ clipboard },
		);
		const shown = await card();
		expect(within(shown).getByText("maja@example.com")).toBeTruthy();
		expect(within(shown).getByText("try-it-1")).toBeTruthy();
		// Which commit it is, by its title and age.
		expect(within(shown).getByText("Show the plan on the phone")).toBeTruthy();
		expect(within(shown).getByText(/2 h ago/)).toBeTruthy();

		fireEvent.click(
			within(shown).getByRole("button", { name: "Copy the user" }),
		);
		await waitFor(() =>
			expect(clipboard).toHaveBeenCalledWith("maja@example.com"),
		);
		expect(
			within(shown).getByRole("button", { name: "Copied the user" }),
		).toBeTruthy();
		fireEvent.click(
			within(shown).getByRole("button", { name: "Copy the password" }),
		);
		await waitFor(() => expect(clipboard).toHaveBeenCalledWith("try-it-1"));
		fireEvent.click(
			within(shown).getByRole("button", { name: "Copy the address" }),
		);
		await waitFor(() =>
			expect(clipboard).toHaveBeenCalledWith("https://try.tail1234.ts.net/app"),
		);
	});

	test("a project without a login shows none", async () => {
		show(
			tried({
				copy: copy({
					state: "up",
					address: "https://try.tail1234.ts.net/app",
					login: null,
				}),
			}),
		);
		const shown = await card();
		expect(within(shown).queryByText("User")).toBeNull();
		expect(within(shown).queryByText("Password")).toBeNull();
		expect(
			within(shown).queryByRole("button", { name: "Copy the user" }),
		).toBeNull();
		expect(
			within(shown).getByRole("button", { name: "Copy the address" }),
		).toBeTruthy();
	});

	test("a copy of another feature is named before it is replaced", async () => {
		const asked = tried({ copy: copy() });
		let reads = 0;
		const { calls } = show(
			tried({
				other: {
					project_id: PROJECT,
					project: "Fodr",
					feature: 41,
					feature_title: "Settings is a page of its own",
					state: "up",
				},
			}),
			{
				reads: () => {
					reads += 1;
					return Promise.resolve(
						reads === 1
							? tried({
									other: {
										project_id: PROJECT,
										project: "Fodr",
										feature: 41,
										feature_title: "Settings is a page of its own",
										state: "up",
									},
								})
							: asked,
					);
				},
			},
		);
		fireEvent.click(within(await card()).getByRole("button", { name: TRY_IT }));
		const dialog = await screen.findByRole("dialog", {
			name: "Close Settings is a page of its own and try this one?",
		});
		expect(calls.askForCopy).not.toHaveBeenCalled();

		// Cancelled, nothing is asked.
		fireEvent.click(within(dialog).getByRole("button", { name: "Cancel" }));
		expect(calls.askForCopy).not.toHaveBeenCalled();

		fireEvent.click(within(await card()).getByRole("button", { name: TRY_IT }));
		fireEvent.click(
			within(
				await screen.findByRole("dialog", {
					name: "Close Settings is a page of its own and try this one?",
				}),
			).getByRole("button", { name: "Close and try" }),
		);
		await waitFor(() =>
			expect(calls.askForCopy).toHaveBeenCalledWith(PROJECT, 38),
		);
		expect(
			await screen.findByText("Waits for mac-mini to begin it"),
		).toBeTruthy();
	});

	test("with no other copy it is asked for at once, and read every two seconds while under way", async () => {
		vi.useFakeTimers({ shouldAdvanceTime: true });
		let state: FeatureTry = tried();
		const { calls, read } = show(tried(), {
			reads: () => Promise.resolve(state),
			api: {
				askForCopy: vi.fn(() => {
					state = tried({ copy: copy() });
					return Promise.resolve();
				}),
			},
		});
		fireEvent.click(within(await card()).getByRole("button", { name: TRY_IT }));
		expect(
			await screen.findByText("Waits for mac-mini to begin it"),
		).toBeTruthy();
		expect(calls.askForCopy).toHaveBeenCalledWith(PROJECT, 38);

		const before = read.mock.calls.length;
		state = tried({ copy: copy({ state: "building" }) });
		await act(async () => {
			await vi.advanceTimersByTimeAsync(TRY_READ_EVERY_MS);
		});
		expect(read.mock.calls.length).toBeGreaterThan(before);
		expect(
			await screen.findByText("mac-mini builds the feature's branch."),
		).toBeTruthy();

		// Up, it is no longer read.
		state = tried({
			copy: copy({ state: "up", address: "https://try.tail1234.ts.net/" }),
		});
		await act(async () => {
			await vi.advanceTimersByTimeAsync(TRY_READ_EVERY_MS);
		});
		expect(
			await screen.findByRole("link", { name: "Open Feeding plan, version 2" }),
		).toBeTruthy();
		const up = read.mock.calls.length;
		await act(async () => {
			await vi.advanceTimersByTimeAsync(TRY_READ_EVERY_MS * 3);
		});
		expect(read.mock.calls.length).toBe(up);
	});

	test("a failed copy shows why, the last lines of its log, and tries again", async () => {
		const tail = Array.from({ length: 20 }, (_, at) => `line ${at + 1}`);
		const { calls } = show(
			tried({
				copy: copy({
					state: "failed",
					problem:
						"The project's start exited with 1 before it answered at http://localhost:5173",
					ended_at: ASKED,
				}),
				run: {
					id: "01a3185c-5000-7000-8000-0000000000d1",
					has_log: true,
					log_pruned: false,
				},
				log_tail: tail,
			}),
		);
		const shown = await card();
		expect(
			within(shown).getByRole("region", { name: "The last lines of its log" })
				.textContent,
		).toBe(tail.join("\n"));
		expect(
			within(shown).getByRole("button", { name: "Show the log" }),
		).toBeTruthy();
		fireEvent.click(within(shown).getByRole("button", { name: "Try again" }));
		await waitFor(() =>
			expect(calls.askForCopy).toHaveBeenCalledWith(PROJECT, 38),
		);
	});

	test("an up copy closing soon says so, and is kept two more hours", async () => {
		const at = (ms: number) => new Date(NOW + ms).toISOString();
		const up = (closeIn: number) =>
			tried({
				copy: copy({
					state: "up",
					address: "https://try.tail1234.ts.net/",
					up_at: at(-110 * 60_000),
					close_at: at(closeIn),
					latest_close_at: at(370 * 60_000),
				}),
			});
		let state = up(10 * 60_000);
		const { calls } = show(state, {
			reads: () => Promise.resolve(state),
			api: {
				giveMoreTime: vi.fn(() => {
					state = up(130 * 60_000);
					return Promise.resolve();
				}),
			},
		});
		const shown = await card();
		expect(shown.querySelector("h2")?.parentElement?.textContent).toBe(
			"Try itClosing soon",
		);
		expect(
			within(shown).getByText(
				saying(/^It closes by itself in 10 min, at \d\d:\d\d\.$/),
			),
		).toBeTruthy();

		fireEvent.click(within(shown).getByRole("button", { name: MORE_TIME }));
		await waitFor(() => expect(calls.giveMoreTime).toHaveBeenCalled());
		await waitFor(() =>
			expect(screen.queryByText(/It closes by itself in/)).toBeNull(),
		);
		expect(shown.querySelector("h2")?.parentElement?.textContent).toBe(
			"Try itUp",
		);
		expect(within(shown).getByRole("button", { name: MORE_TIME })).toBeTruthy();
		cleanup();

		// At the latest it may close, there is no more time to give.
		show(
			tried({
				copy: copy({
					state: "up",
					address: "https://try.tail1234.ts.net/",
					close_at: at(5 * 60_000),
					latest_close_at: at(5 * 60_000),
				}),
			}),
		);
		const last = await card();
		expect(
			within(last).getByText(saying(/^It closes by itself in 5 min, at/)),
		).toBeTruthy();
		expect(within(last).queryByRole("button", { name: MORE_TIME })).toBeNull();
		expect(within(last).getByRole("button", { name: "Close it" })).toBeTruthy();
	});

	test("an up copy whose branch moved on offers to start again with it", async () => {
		const up = copy({ state: "up", address: "https://try.tail1234.ts.net/" });
		const { calls } = show(tried({ copy: up, behind: 2 }));
		const shown = await card();
		const offer = within(shown).getByRole("region", {
			name: "A newer version",
		});
		expect(
			within(offer).getByText("There is a newer version, 2 changes ahead."),
		).toBeTruthy();
		// The copy that is up stays as it is meanwhile.
		expect(
			within(shown).getByRole("link", { name: "Open Feeding plan, version 2" }),
		).toBeTruthy();
		fireEvent.click(within(offer).getByRole("button", { name: START_AGAIN }));
		await waitFor(() =>
			expect(calls.askForCopy).toHaveBeenCalledWith(PROJECT, 38),
		);
		cleanup();

		show(tried({ copy: up, behind: 1 }));
		expect(
			within(await card()).getByText(
				"There is a newer version, 1 change ahead.",
			),
		).toBeTruthy();
		cleanup();

		show(tried({ copy: up }));
		expect(
			within(await card()).queryByRole("region", { name: "A newer version" }),
		).toBeNull();
	});

	test("an up copy is closed with Close it", async () => {
		let state = tried({
			copy: copy({ state: "up", address: "https://try.tail1234.ts.net/" }),
		});
		const { calls } = show(state, {
			reads: () => Promise.resolve(state),
			api: {
				closeCopy: vi.fn(() => {
					state = tried({ copy: copy({ state: "ended", ended_at: ASKED }) });
					return Promise.resolve();
				}),
			},
		});
		fireEvent.click(
			within(await card()).getByRole("button", { name: "Close it" }),
		);
		await waitFor(() => expect(calls.closeCopy).toHaveBeenCalled());
		expect(await screen.findByText(CLOSED)).toBeTruthy();
		expect(screen.getByRole("button", { name: TRY_IT })).toBeTruthy();
	});
});
