import {
	cleanup,
	fireEvent,
	render,
	screen,
	waitFor,
	within,
} from "@testing-library/react";
import { afterEach, describe, expect, test, vi } from "vitest";
import {
	type Connectable,
	NOT_CONNECTED,
	NOT_INSTALLED,
	NOT_READ,
	type Project,
	Projects,
	type ProjectsProps,
} from "./projects";

afterEach(cleanup);

/** A project's workers when none has said hello. */
const NO_WORKER: Project["summary"]["workers"] = {
	count: 0,
	online: 0,
	working: false,
	problems: 0,
	held: null,
	cannot_run: null,
};

const PLATFORM: Project = {
	id: "0190a8f0-0000-7000-8000-000000000001",
	installation_id: 41,
	repository_id: 9001,
	owner: "Adamniels",
	name: "Personal-platform",
	created_at: "2026-11-16T10:00:00+00:00",
	last_read_at: "2026-11-17T11:58:00+00:00",
	paused_at: null,
	summary: {
		cards: { needs_you: 0, in_progress: 0, queued: 0, done: 0 },
		workers: NO_WORKER,
		setting_up: null,
		feature: null,
	},
};

/** A project running: two of its nine cards need me, one builds, and its
 * worker is working, by Dev flow's rule of each worker's state. */
const FODR: Project = {
	...PLATFORM,
	id: "0190a8f0-0000-7000-8000-000000000002",
	repository_id: 9003,
	name: "fodr",
	summary: {
		cards: { needs_you: 2, in_progress: 1, queued: 3, done: 3 },
		workers: {
			count: 1,
			online: 1,
			working: true,
			problems: 0,
			held: null,
			cannot_run: null,
		},
		setting_up: null,
		feature: {
			number: 12,
			title: "Export the feeding plan",
			landed: 1,
			total: 3,
		},
	},
};

/** FODR's summary with its workers changed. */
const workers = (
	change: Partial<Project["summary"]["workers"]>,
): Project["summary"] => ({
	...FODR.summary,
	workers: { ...FODR.summary.workers, ...change },
});

const CONNECTABLE: Connectable = {
	installations: [
		{
			id: 41,
			account: "Adamniels",
			repositories: [
				{
					id: 9002,
					owner: "Adamniels",
					name: "habit-tracker",
					connected: false,
				},
				{
					id: 9001,
					owner: "Adamniels",
					name: "Personal-platform",
					connected: true,
				},
			],
		},
		{
			id: 52,
			account: "uppsala-lab",
			repositories: [
				{ id: 9101, owner: "uppsala-lab", name: "thesis", connected: false },
			],
		},
	],
	install_url: "https://github.com/apps/platform-devflow/installations/new",
};

function renderProjects(
	props: Partial<ProjectsProps> & { projects?: Project[] } = {},
) {
	let projects = props.projects ?? [];
	const actions = {
		loadProjects: vi.fn(() => Promise.resolve(projects)),
		loadRepositories: vi.fn(() => Promise.resolve(CONNECTABLE)),
		connect: vi.fn((_installation: number, repository: number) => {
			projects = [
				...projects,
				{ ...PLATFORM, id: `new-${repository}`, repository_id: repository },
			];
			return Promise.resolve();
		}),
	};
	render(<Projects linked={true} {...actions} {...props} />);
	return actions;
}

describe("the projects on the Projects page", () => {
	test("the heading says Projects, with Connect a repository as the view's one primary", async () => {
		renderProjects({ projects: [PLATFORM] });

		const list = await screen.findByRole("region", { name: "Projects" });
		const heading = within(list).getByRole("heading", { name: "Projects" });
		const connect = within(list).getByRole("button", {
			name: "Connect a repository",
		});
		expect(connect.className).toMatch(/primary/);
		expect(heading.compareDocumentPosition(connect)).toBe(
			Node.DOCUMENT_POSITION_FOLLOWING,
		);
		// The heading comes before the cards.
		const card = within(list).getByRole("article", {
			name: "Adamniels/Personal-platform",
		});
		expect(connect.compareDocumentPosition(card)).toBe(
			Node.DOCUMENT_POSITION_FOLLOWING,
		);
	});

	test("each project is a card with its needs-you count, its ticks and its three rows", async () => {
		renderProjects({ projects: [FODR] });

		const card = await screen.findByRole("article", { name: "Adamniels/fodr" });
		// The hero label is the name, the card label the full name.
		expect(within(card).getByText("fodr")).toBeTruthy();
		// It needs me, so it takes the accent border, said in words too.
		expect(within(card).getByText("Needs you")).toBeTruthy();

		// The count in thin numerals, with its two line caption.
		const count = within(card).getByText("2");
		expect(count.className).toMatch(/count/);
		expect(within(card).getByText("need you")).toBeTruthy();
		expect(within(card).getByText("of 9 cards")).toBeTruthy();

		// One tick per card, the ones that need me first and in --accent.
		const ticks = within(card).getByRole("img", {
			name: "2 of 9 cards need you",
		});
		const each = Array.from(ticks.children);
		expect(each).toHaveLength(9);
		expect(each.map((tick) => /needsYou/.test(tick.className))).toEqual([
			true,
			true,
			false,
			false,
			false,
			false,
			false,
			false,
			false,
		]);

		// The three rows: what is building, the feature, the worker.
		const rows = within(card).getAllByRole("listitem");
		expect(rows).toHaveLength(3);
		expect(rows[0]?.textContent).toContain("Building");
		expect(rows[0]?.textContent).toContain("1 in progress");
		expect(rows[0]?.textContent).toContain("3 queued");
		expect(rows[1]?.textContent).toContain("Feature");
		expect(rows[1]?.textContent).toContain("Export the feeding plan");
		expect(rows[1]?.textContent).toContain("1 / 3 landed");
		expect(rows[2]?.textContent).toContain("Worker");
		expect(rows[2]?.textContent).toContain("1 worker online");
		expect(within(rows[2] as HTMLElement).getByText("Working")).toBeTruthy();

		// No banner: it can run.
		expect(
			within(card).queryByText("No worker yet, so no card can run."),
		).toBeNull();
	});

	/** The worker row of a project of FODR's with these workers. */
	const workerRow = async (change: Partial<Project["summary"]["workers"]>) => {
		renderProjects({ projects: [{ ...FODR, summary: workers(change) }] });
		const card = await screen.findByRole("article", { name: "Adamniels/fodr" });
		const row = within(card)
			.getAllByRole("listitem")
			.find((item) => item.textContent?.startsWith("Worker"));
		return row as HTMLElement | undefined;
	};

	test("a quiet worker reads as a problem on the Projects page", async () => {
		// Its only worker silent for five minutes, which Dev flow's rule calls a
		// problem past two: the page says what the summary says, and never
		// Running, however recently it was seen.
		const row = await workerRow({ online: 0, working: false, problems: 1 });
		expect(row).toBeDefined();
		const status = within(row as HTMLElement).getByText("Problem");
		// In the tone Home says a worker's problem in.
		expect(status.className).toMatch(/failed/);
		expect(row?.textContent).toContain("0 workers online");
		expect(row?.textContent).toContain("1 with a problem");
		expect(within(row as HTMLElement).queryByText("Running")).toBeNull();
		expect(within(row as HTMLElement).queryByText("Working")).toBeNull();
		expect(within(row as HTMLElement).queryByText("Idle")).toBeNull();
		cleanup();

		// A problem wins over a worker that works beside it.
		const both = await workerRow({ online: 1, working: true, problems: 1 });
		expect(within(both as HTMLElement).getByText("Problem")).toBeTruthy();
		expect(within(both as HTMLElement).queryByText("Working")).toBeNull();
	});

	test("the Projects page words workers as the Workers tab does", async () => {
		const working = await workerRow({ online: 1, working: true, problems: 0 });
		expect(working?.textContent).toContain("1 worker online");
		expect(within(working as HTMLElement).getByText("Working")).toBeTruthy();
		cleanup();

		// Two on hold: online, and not working.
		const held = await workerRow({ online: 2, working: false, problems: 0 });
		expect(held?.textContent).toContain("2 workers online");
		expect(held?.textContent).not.toContain("problem");
		expect(within(held as HTMLElement).getByText("Idle")).toBeTruthy();
		cleanup();

		// No worker seen in the last day: the row is left out.
		expect(await workerRow({ online: 0, working: false, problems: 0 })).toBe(
			undefined,
		);
	});

	test("a card's arrow link opens its project's page, and it has no Disconnect", async () => {
		renderProjects({ projects: [PLATFORM] });

		const card = await screen.findByRole("article", {
			name: "Adamniels/Personal-platform",
		});
		const open = within(card).getByRole("link", {
			name: "Open Adamniels/Personal-platform",
		});
		expect(open.getAttribute("href")).toBe(`/devflow/projects/${PLATFORM.id}`);
		fireEvent.click(open);
		expect(window.location.pathname).toBe(`/devflow/projects/${PLATFORM.id}`);
		// Disconnecting is on the project's settings page.
		expect(
			within(card).queryByRole("button", { name: /^Disconnect/ }),
		).toBeNull();
	});

	test("a project that cannot run yet shows a Needs you banner and its one action", async () => {
		const setting: Project = {
			...FODR,
			id: "setting",
			name: "setting",
			summary: {
				...FODR.summary,
				cards: { needs_you: 0, in_progress: 0, queued: 0, done: 0 },
				// A worker has said hello: without one, no worker is what it needs.
				workers: { ...FODR.summary.workers, held: "unwatched" },
				setting_up: { done: 2, total: 6 },
				feature: null,
			},
		};
		const noWorker: Project = {
			...FODR,
			id: "no-worker",
			name: "no-worker",
			summary: {
				...FODR.summary,
				cards: { needs_you: 0, in_progress: 0, queued: 0, done: 0 },
				workers: NO_WORKER,
				feature: null,
			},
		};
		const held: Project = {
			...FODR,
			id: "held",
			name: "held",
			summary: workers({ held: "no_claude_login" }),
		};
		const cannot: Project = {
			...FODR,
			id: "cannot",
			name: "cannot",
			summary: workers({
				cannot_run:
					"Dev flow cannot run Adamniels/cannot's cards: the network is down",
			}),
		};
		renderProjects({ projects: [setting, noWorker, held, cannot] });

		const expected: [Project, string, string][] = [
			[setting, "Setting up: 2 of 6 steps done.", "Continue setting up"],
			[noWorker, "No worker yet, so no card can run.", "Set up a worker"],
			[
				held,
				"No work is handed out until you give your Claude login on the Projects page.",
				"Open the project",
			],
			[
				cannot,
				"Dev flow cannot run Adamniels/cannot's cards: the network is down",
				"Open the project",
			],
		];
		for (const [project, message, action] of expected) {
			const card = await screen.findByRole("article", {
				name: `Adamniels/${project.name}`,
			});
			expect(within(card).getByText(message)).toBeTruthy();
			// The banner is in place of the count and the ticks.
			expect(within(card).queryByRole("img")).toBeNull();
			expect(within(card).queryByText("need you")).toBeNull();
			// Its one action links the project's page.
			const link = within(card).getByRole("link", { name: action });
			expect(link.getAttribute("href")).toBe(`/devflow/projects/${project.id}`);
			expect(link.className).toMatch(/secondary/);
			// Needs you, said once by the banner, and the card's outline.
			expect(within(card).getAllByText("Needs you").length).toBeGreaterThan(0);
		}
	});

	test("a project with no worker says where its workers are placed, not a key or a command", async () => {
		renderProjects({
			projects: [
				{
					...FODR,
					id: "none",
					name: "none",
					summary: workers(NO_WORKER),
				},
			],
		});

		const card = await screen.findByRole("article", { name: "Adamniels/none" });
		expect(
			within(card).getByText(
				"Place it on your machines under Workers, on its page: each starts its workers.",
			),
		).toBeTruthy();
		expect(within(card).queryByText(/key|command/)).toBeNull();
	});

	test("with none, it says so under the heading", async () => {
		renderProjects({ projects: [] });

		const list = await screen.findByRole("region", { name: "Projects" });
		expect(
			await within(list).findByText("No project connected yet"),
		).toBeTruthy();
		expect(within(list).queryByRole("article")).toBeNull();
	});

	test("connecting is offered only when GitHub is linked", async () => {
		renderProjects({ linked: false });

		const button = await screen.findByRole("button", {
			name: "Connect a repository",
		});
		expect((button as HTMLButtonElement).disabled).toBe(true);
	});

	test("connecting lists the repositories by account, the connected ones marked, and connects one", async () => {
		const { connect, loadRepositories, loadProjects } = renderProjects({
			projects: [PLATFORM],
		});

		fireEvent.click(
			await screen.findByRole("button", { name: "Connect a repository" }),
		);

		const mine = await screen.findByRole("region", { name: "Adamniels" });
		const lab = screen.getByRole("region", { name: "uppsala-lab" });
		// Each group shows the account it is on, not only names it.
		expect(
			within(lab).getByRole("columnheader", { name: "uppsala-lab" }),
		).toBeTruthy();
		// And the empty list of projects gives way to the choice.
		expect(screen.queryByText("No project connected yet")).toBeNull();
		expect(loadRepositories).toHaveBeenCalledTimes(1);
		expect(within(lab).getByText("uppsala-lab/thesis")).toBeTruthy();
		// The connected one is marked and cannot be chosen.
		expect(within(mine).getByText("Connected")).toBeTruthy();
		expect(
			within(mine).queryByRole("button", {
				name: "Connect Adamniels/Personal-platform",
			}),
		).toBeNull();

		fireEvent.click(
			within(mine).getByRole("button", {
				name: "Connect Adamniels/habit-tracker",
			}),
		);

		await waitFor(() => expect(connect).toHaveBeenCalledWith(41, 9002));
		// The list is read again, and the choice closes.
		await waitFor(() => expect(loadProjects).toHaveBeenCalledTimes(2));
		await waitFor(() =>
			expect(screen.queryByRole("region", { name: "Adamniels" })).toBeNull(),
		);
	});

	test("a first read answered after the read a connect made does not hide what was connected", async () => {
		// The page's first read is slow and answers last, from before the
		// connect: the list the connect read is what stays.
		let first: (projects: Project[]) => void = () => {};
		const loadProjects = vi
			.fn<() => Promise<Project[]>>()
			.mockImplementationOnce(
				() =>
					new Promise((resolve) => {
						first = resolve;
					}),
			)
			.mockImplementation(() => Promise.resolve([PLATFORM]));
		renderProjects({ loadProjects });

		fireEvent.click(
			await screen.findByRole("button", { name: "Connect a repository" }),
		);
		const mine = await screen.findByRole("region", { name: "Adamniels" });
		fireEvent.click(
			within(mine).getByRole("button", {
				name: "Connect Adamniels/habit-tracker",
			}),
		);
		const open = await screen.findByRole("link", {
			name: "Open Adamniels/Personal-platform",
		});

		first([]);
		await new Promise((resolve) => setTimeout(resolve, 0));
		expect(open.isConnected).toBe(true);
		expect(screen.queryByText("No project connected yet")).toBeNull();
	});

	test("with the app installed nowhere, it says so and links to installing it", async () => {
		renderProjects({
			loadRepositories: vi.fn(() =>
				Promise.resolve({
					installations: [],
					install_url: CONNECTABLE.install_url,
				}),
			),
		});

		fireEvent.click(
			await screen.findByRole("button", { name: "Connect a repository" }),
		);

		expect(await screen.findByText(NOT_INSTALLED)).toBeTruthy();
		expect(NOT_INSTALLED).toBe(
			"The GitHub App is not installed on any repository you can reach.",
		);
		const install = screen.getByRole("link", { name: "Install it on GitHub" });
		expect(install.getAttribute("href")).toBe(CONNECTABLE.install_url);
	});

	test("a failure to read or to connect says so", async () => {
		const unread = vi.fn(() => Promise.reject(new Error("down")));
		const { connect } = renderProjects({ loadRepositories: unread });
		fireEvent.click(
			await screen.findByRole("button", { name: "Connect a repository" }),
		);
		expect((await screen.findByRole("alert")).textContent).toBe(NOT_READ);
		expect(unread).toHaveBeenCalledTimes(1);
		expect(connect).not.toHaveBeenCalled();
		cleanup();

		const refused = vi.fn(() => Promise.reject(new Error("refused")));
		renderProjects({ connect: refused });
		fireEvent.click(
			await screen.findByRole("button", { name: "Connect a repository" }),
		);
		fireEvent.click(
			await screen.findByRole("button", { name: "Connect uppsala-lab/thesis" }),
		);
		expect((await screen.findByRole("alert")).textContent).toBe(NOT_CONNECTED);
		expect(refused).toHaveBeenCalledWith(52, 9101);
	});
});
