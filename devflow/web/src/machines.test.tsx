import {
	act,
	cleanup,
	fireEvent,
	render,
	screen,
	waitFor,
	within,
} from "@testing-library/react";
import {
	afterAll,
	afterEach,
	beforeEach,
	describe,
	expect,
	test,
	vi,
} from "vitest";
import { App } from "./app";
import { fakeEvents } from "./events.testing";
import {
	KEEP_FREE,
	KEEP_FREE_RANGE,
	type Machine,
	type MachineEnrollment,
	type MachinesApi,
	NO_HELLO,
	NO_MACHINE,
	NOT_READ,
	OLDER,
	RUN_ONE,
} from "./machines";

// jsdom has HTMLDialogElement but neither showModal nor close; these stand in
// for the browser's, as design/ui's own dialog tests do.
beforeEach(() => {
	HTMLDialogElement.prototype.showModal = function (this: HTMLDialogElement) {
		this.open = true;
	};
	HTMLDialogElement.prototype.close = function (this: HTMLDialogElement) {
		if (!this.open) return;
		this.open = false;
		this.dispatchEvent(new Event("close"));
	};
});

afterAll(() => {
	Reflect.deleteProperty(HTMLDialogElement.prototype, "showModal");
	Reflect.deleteProperty(HTMLDialogElement.prototype, "close");
});

const MINI = "0190a8f0-0000-7000-8000-0000000000a1";
const BOX = "0190a8f0-0000-7000-8000-0000000000b2";
const CODE = "dfe_AAAAAAAAAAAAAAAAAAAAAA";
const GIB = 1024 ** 3;

function machines(): Machine[] {
	return [
		{
			id: MINI,
			name: "mac-mini",
			os: "macos",
			arch: "arm64",
			program_version: "4f2a9c1b7e30",
			docker: "running",
			docker_memory_bytes: 8 * GIB,
			memory_placed_gb: 0,
			keep_free_gb: 2,
			online: true,
			last_seen_at: "2026-11-28T12:00:00+00:00",
			program_current: true,
			update_problem: null,
		},
		{
			id: BOX,
			name: "build-box",
			os: "linux",
			arch: "x64",
			program_version: "4f2a9c1b7e20",
			docker: "Cannot connect to the Docker daemon",
			docker_memory_bytes: null,
			memory_placed_gb: 0,
			keep_free_gb: 2,
			online: false,
			last_seen_at: "2026-11-27T09:30:00+00:00",
			program_current: true,
			update_problem: null,
		},
	];
}

function enrollment(): MachineEnrollment {
	return {
		code: CODE,
		expires_at: "2026-11-28T13:00:00+00:00",
		command: `curl -fsSL 'https://platform.test/devflow/machine/install.sh' | sh -s -- 'https://platform.test' '${CODE}'`,
		local_command: `curl -fsSL 'http://127.0.0.1:9080/devflow/machine/install.sh' | sh -s -- 'http://127.0.0.1:9080' '${CODE}'`,
	};
}

function api(overrides: Partial<MachinesApi> = {}): MachinesApi {
	return {
		loadMachines: () => Promise.resolve(machines()),
		newEnrollment: () => Promise.resolve(enrollment()),
		removeMachine: () => Promise.resolve(),
		saveKeepFree: (_id: string, gb: number) => Promise.resolve(gb),
		...overrides,
	};
}

function open(path: string, machinesApi: MachinesApi) {
	window.history.pushState(null, "", path);
	render(
		<App
			loadStatus={() => new Promise(() => {})}
			waiting={{
				loadWaiting: () => new Promise(() => {}),
				refresh: () => Promise.resolve(),
			}}
			running={{
				loadRunning: () => new Promise(() => {}),
				stopRun: () => Promise.resolve(),
				runNow: () => Promise.resolve(),
				closeCopy: () => Promise.resolve(),
				openEvents: fakeEvents().open,
			}}
			pauses={{
				loadPaused: () => new Promise(() => {}),
				pauseAll: () => Promise.resolve(),
			}}
			machines={machinesApi}
		/>,
	);
}

afterEach(() => {
	cleanup();
	window.history.pushState(null, "", "/");
});

/** A machine's "Technical details". */
function technical(row: HTMLElement): HTMLDetailsElement {
	const summary = within(row).getByText("Technical details");
	const details = summary.closest("details");
	if (!details) throw new Error("no Technical details");
	return details;
}

/** A row's text outside its "Technical details". */
function outside(row: HTMLElement, details: HTMLElement): string {
	return (row.textContent ?? "").replace(details.textContent ?? "", "");
}

describe("Machines", () => {
	test("has its own address, and its name as its title", async () => {
		open("/devflow/machines", api());
		expect(
			screen.getByRole("heading", { level: 1, name: "Machines" }),
		).toBeTruthy();
		expect(await screen.findByRole("list", { name: "Machines" })).toBeDefined();
	});

	test("a machine says its state in words, the technical parts folded", async () => {
		const newEnrollment = vi.fn(() => Promise.resolve(enrollment()));
		open("/devflow/machines", api({ newEnrollment }));

		const list = await screen.findByRole("list", { name: "Machines" });
		const rows = within(list).getAllByRole("listitem");
		expect(rows).toHaveLength(2);
		// The Mac mini: its name, online, and how much of its memory workers
		// use. What it runs, its program and Docker are under "Technical
		// details", closed.
		const mini = rows[0] as HTMLElement;
		expect(within(mini).getByText("mac-mini")).toBeDefined();
		expect(within(mini).getByText("Online")).toBeDefined();
		expect(within(mini).getByText(/^Workers use/).textContent).toBe(
			"Workers use 0 of 8 GB",
		);
		expect(within(mini).queryByText(/Not heard since/)).toBeNull();
		const details = technical(mini);
		expect(details.open).toBe(false);
		expect(details.textContent).toContain("SystemmacOS · arm64");
		expect(details.textContent).toContain("Program4f2a9c1b7e30");
		expect(details.textContent).toContain("DockerRunning · 8 GB");
		expect(outside(mini, details)).not.toContain("arm64");
		expect(outside(mini, details)).not.toContain("4f2a9c1b7e30");
		expect(outside(mini, details)).not.toContain("Docker");
		// The build box: since when it was not heard, and why Docker is not
		// running in view, as something that needs the owner.
		const box = rows[1] as HTMLElement;
		const since = within(box).getByText(/^Not heard since/);
		expect(since.querySelector("time")?.getAttribute("dateTime")).toBe(
			"2026-11-27T09:30:00+00:00",
		);
		expect(within(box).queryByText("Online")).toBeNull();
		expect(technical(box).textContent).toContain("SystemLinux · x64");
		expect(technical(box).textContent).toContain("DockerNot running");
		expect(within(box).getByText("No Docker")).toBeDefined();
		expect(
			within(box).getByText("Cannot connect to the Docker daemon"),
		).toBeDefined();
		expect(technical(box).contains(within(box).getByText("No Docker"))).toBe(
			false,
		);
		expect(
			screen.getByRole("article", { name: "Machines" }).textContent,
		).toContain("1 of 2 online");

		// Add a machine: both commands with the code, and when it expires.
		fireEvent.click(screen.getByRole("button", { name: "Add a machine" }));
		const dialog = await screen.findByRole("dialog", { name: "Add a machine" });
		expect(newEnrollment).toHaveBeenCalledOnce();
		expect(dialog.textContent).toContain(RUN_ONE);
		const any = within(dialog).getByRole("region", { name: "On any machine" });
		expect(any.textContent).toContain(enrollment().command);
		const local = within(dialog).getByRole("region", {
			name: "On the machine the platform runs on",
		});
		expect(local.textContent).toContain(enrollment().local_command);
		expect(
			within(dialog)
				.getByText(/^The code expires at/)
				.querySelector("time")
				?.getAttribute("dateTime"),
		).toBe("2026-11-28T13:00:00+00:00");

		// Closed, the code is gone, and only a new one shows another.
		fireEvent.click(within(dialog).getByRole("button", { name: "Close" }));
		await waitFor(() =>
			expect(
				screen.queryByRole("dialog", { name: "Add a machine" }),
			).toBeNull(),
		);
		expect(screen.queryByText(CODE, { exact: false })).toBeNull();
	});

	test("copies a command", async () => {
		const copy = vi.fn(() => Promise.resolve());
		window.history.pushState(null, "", "/devflow/machines");
		const { Machines } = await import("./machines");
		const { QueryClient, QueryClientProvider } = await import(
			"@tanstack/react-query"
		);
		render(
			<QueryClientProvider client={new QueryClient()}>
				<Machines {...api()} copy={copy} />
			</QueryClientProvider>,
		);
		fireEvent.click(
			await screen.findByRole("button", { name: "Add a machine" }),
		);
		const dialog = await screen.findByRole("dialog", { name: "Add a machine" });
		await act(async () => {
			fireEvent.click(
				within(dialog).getByRole("button", { name: "Copy the local command" }),
			);
		});
		expect(copy).toHaveBeenCalledWith(enrollment().local_command);
		expect(
			within(dialog).getByRole("button", { name: "Copied" }),
		).toBeDefined();
	});

	test("removes a machine after asking", async () => {
		const removeMachine = vi.fn(() => Promise.resolve());
		const loadMachines = vi.fn(() => Promise.resolve(machines()));
		open("/devflow/machines", api({ removeMachine, loadMachines }));
		const list = await screen.findByRole("list", { name: "Machines" });

		fireEvent.click(
			within(list).getByRole("button", { name: "Remove build-box" }),
		);
		const asking = await screen.findByRole("dialog", {
			name: "Remove build-box?",
		});
		expect(asking.textContent).toContain("Its key stops working at once.");
		expect(removeMachine).not.toHaveBeenCalled();
		await act(async () => {
			fireEvent.click(within(asking).getByRole("button", { name: "Remove" }));
		});

		expect(removeMachine).toHaveBeenCalledWith(BOX);
		// The list is read again.
		await waitFor(() =>
			expect(loadMachines.mock.calls.length).toBeGreaterThan(1),
		);
	});

	test("saves what a machine keeps free for other things", async () => {
		const saveKeepFree = vi.fn((_id: string, gb: number) =>
			Promise.resolve(gb),
		);
		open("/devflow/machines", api({ saveKeepFree }));
		const list = await screen.findByRole("list", { name: "Machines" });
		const [, field] = within(list).getAllByLabelText(KEEP_FREE) as [
			HTMLInputElement,
			HTMLInputElement,
		];
		expect(field.value).toBe("2");

		// Left empty, nothing is sent and it says why.
		fireEvent.change(field, { target: { value: "" } });
		const [, row] = within(list).getAllByRole("listitem") as [
			HTMLElement,
			HTMLElement,
		];
		fireEvent.click(within(row).getByRole("button", { name: "Save" }));
		expect(await within(row).findByRole("alert")).toHaveProperty(
			"textContent",
			KEEP_FREE_RANGE,
		);
		expect(saveKeepFree).not.toHaveBeenCalled();

		fireEvent.change(field, { target: { value: "4" } });
		await act(async () => {
			fireEvent.click(within(row).getByRole("button", { name: "Save" }));
		});
		expect(saveKeepFree).toHaveBeenCalledWith(BOX, 4);
	});

	test("a machine says how much of its memory workers use", async () => {
		const [mini, box] = machines() as [Machine, Machine];
		open(
			"/devflow/machines",
			api({
				loadMachines: () =>
					Promise.resolve([
						{ ...mini, memory_placed_gb: 4 },
						// Docker's own figure is rarely whole: 7.65 GB shows as 7.7.
						{
							...mini,
							id: "0190a8f0-0000-7000-8000-0000000000c3",
							name: "laptop",
							docker_memory_bytes: Math.round(7.65 * GIB),
							memory_placed_gb: 8,
						},
						{ ...box, memory_placed_gb: 2 },
						{
							...box,
							id: "0190a8f0-0000-7000-8000-0000000000d4",
							name: "spare",
							memory_placed_gb: 0,
							keep_free_gb: 2,
						},
					]),
			}),
		);

		const list = await screen.findByRole("list", { name: "Machines" });
		const [first, over, quiet, spare] = within(list).getAllByRole(
			"listitem",
		) as HTMLElement[];
		// Running, with room: what workers use of Docker's memory.
		const placed = first?.querySelector("[data-over]");
		expect(placed?.textContent).toBe("Workers use 4 of 8 GB");
		expect(placed?.getAttribute("data-over")).toBe("false");
		expect(first?.textContent).not.toContain("more than Docker has");
		// More placed than Docker has: in view, said in words, in the danger
		// colour.
		const too = over?.querySelector("[data-over]");
		expect(too?.textContent).toBe(
			"Workers use 8 of 7.7 GB, more than Docker has",
		);
		expect(too?.getAttribute("data-over")).toBe("true");
		// Docker not running cannot say its memory: what workers use alone,
		// beside why Docker is not running; with nothing placed, nothing.
		expect(within(quiet as HTMLElement).getByText("No Docker")).toBeDefined();
		expect(quiet?.querySelector("[data-over]")?.textContent).toBe(
			"Workers use 2 GB",
		);
		expect(spare?.textContent).not.toContain("Workers use");
	});

	test("a machine on an older version shows that, and why it could not update", async () => {
		const [mini, box] = machines() as [Machine, Machine];
		const problem =
			"Signing the program for 4f2a9c1b7e30 failed: the codesign_allocate helper tool cannot be found or used.";
		open(
			"/devflow/machines",
			api({
				loadMachines: () =>
					Promise.resolve([
						mini,
						{
							...box,
							program_version: "4f2a9c1b7e20",
							program_current: false,
							update_problem: problem,
						},
						{
							...box,
							id: "0190a8f0-0000-7000-8000-0000000000c3",
							name: "laptop",
							program_version: "4f2a9c1b7e20",
							program_current: false,
						},
						{
							...box,
							id: "0190a8f0-0000-7000-8000-0000000000d4",
							name: "new-box",
							program_version: null,
							docker: null,
							program_current: null,
						},
					]),
			}),
		);

		const list = await screen.findByRole("list", { name: "Machines" });
		const [current, failed, updating, fresh] = within(list).getAllByRole(
			"listitem",
		) as HTMLElement[];
		// On Dev flow's release: its version under Technical details, and
		// nothing in view.
		const row = current as HTMLElement;
		expect(technical(row).textContent).toContain("Program4f2a9c1b7e30");
		expect(row.textContent).not.toContain("older");
		expect(row.textContent).not.toContain("Not updated");
		// On another: in view, with why it could not update.
		const stuck = failed as HTMLElement;
		expect(within(stuck).getByText(OLDER)).toBeDefined();
		expect(technical(stuck).contains(within(stuck).getByText(OLDER))).toBe(
			false,
		);
		expect(within(stuck).getByText("Not updated")).toBeDefined();
		expect(within(stuck).getByText(problem)).toBeDefined();
		expect(technical(stuck).contains(within(stuck).getByText(problem))).toBe(
			false,
		);
		// Older with no problem is on its way: said, and nothing to do.
		expect(updating?.textContent).toContain(OLDER);
		expect(updating?.textContent).not.toContain("Not updated");
		// Before its first hello it runs no version to compare: said in view.
		const first = fresh as HTMLElement;
		expect(within(first).getByText(NO_HELLO)).toBeDefined();
		expect(technical(first).contains(within(first).getByText(NO_HELLO))).toBe(
			false,
		);
		expect(first.textContent).not.toContain("older");
	});

	test("says when there is no machine, or the list cannot be read", async () => {
		open("/devflow/machines", api({ loadMachines: () => Promise.resolve([]) }));
		expect(await screen.findByText(NO_MACHINE)).toBeDefined();
		cleanup();

		open(
			"/devflow/machines",
			api({ loadMachines: () => Promise.reject(new Error("down")) }),
		);
		expect((await screen.findByRole("alert")).textContent).toBe(NOT_READ);
	});
});
