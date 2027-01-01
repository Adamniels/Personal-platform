import { EmptyState, ToastProvider, usePageArrival } from "@platform/ui";
import {
	QueryClient,
	QueryClientProvider,
	useQueryClient,
} from "@tanstack/react-query";
import { useEffect, useState } from "react";
import type { ActionsApi } from "./actions";
import { navigate, useMenuLinks, usePathname, useSearch } from "./address";
import { ApiError, createClient } from "./api/client";
import type { components } from "./api/schema";
import styles from "./app.module.css";
import { CodeHostBanner } from "./banner";
import { type CardApi, CardPage } from "./card";
import {
	ApiKey,
	type ApiKeyApi,
	type ApiKeyStatus,
	ClaudeLogin,
	type ClaudeLoginApi,
	type ClaudeLoginStatus,
} from "./claude-login";
import type { DecisionApi } from "./decision-page";
import { openEvents } from "./events";
import { type FeatureApi, FeaturePage } from "./feature";
import type { FeatureMergeApi } from "./feature-merge";
import { Machines, type MachinesApi } from "./machines";
import { useNavFollows } from "./nav-attention";
import type { StepApi } from "./needs-you-item";
import { DevflowHeader, TITLE_ID, UnderHeader } from "./page-header";
import { PAUSED, PausedStrip, type PausesApi, usePaused } from "./paused";
import { type Placement, type ProjectApi, ProjectPage } from "./project";
import { type Project, Projects, type ProjectsApi } from "./projects";
import { GitHubLink } from "./projects-link";
import type { RunAgainApi } from "./run-again";
import type { LoadRunLog } from "./run-log";
import type { RunNowApi } from "./run-now";
import {
	RUNNING,
	Running,
	type RunningApi,
	useOpenLogs,
	useRunning,
} from "./running";
import type { ProjectSchedules } from "./schedules";
import {
	cardAt,
	featureAt,
	projectPath,
	projectTabAt,
	SECTIONS,
	type Section,
	sectionAt,
} from "./sections";
import type { ProjectSettings } from "./settings";
import { loadStatus as readStatus, type Status, useStatus } from "./status";
import {
	TailscaleKey,
	type TailscaleKeyApi,
	type TailscaleKeyStatus,
} from "./tailscale-key";
import { type Period, Usage, type UsageApi } from "./usage";
import { useWaiting, Waiting, type WaitingApi } from "./waiting";

const client = createClient();

export type { PausesApi };

export type AppProps = {
	/** How the status is read, the service's by default; a test passes its
	 * own. */
	loadStatus?: () => Promise<Status>;
	/** How projects are read and changed, the service's by default; a test
	 * passes its own. */
	projects?: ProjectsApi;
	/** How a project's page reads its board, its workers and its settings
	 * and changes them, the service's by default; a test passes its own. */
	project?: ProjectApi;
	/** How the Claude login is read, given and removed, the service's by
	 * default; a test passes its own. */
	claudeLogin?: ClaudeLoginApi;
	apiKey?: ApiKeyApi;
	/** How the Tailscale key is read, given and removed, the service's by
	 * default; a test passes its own. */
	tailscale?: TailscaleKeyApi;
	/** How what waits is read and refreshed, the service's by default; a test
	 * passes its own. */
	waiting?: WaitingApi;
	/** How an item is merged and sent back, the service's by default; a test
	 * passes its own. */
	actions?: ActionsApi;
	/** How a card's page reads its card, the service's by default; a test
	 * passes its own. */
	card?: CardApi;
	/** How a step of the owner's is read and marked done, the service's by
	 * default; a test passes its own. */
	steps?: StepApi;
	/** How a feature's page reads its feature and answers a decision, the
	 * service's by default; a test passes its own. */
	feature?: FeatureApi;
	/** How a feature's decision is answered on its page under Needs you, the
	 * service's by default; a test passes its own. */
	decisions?: DecisionApi;
	/** How Running now reads its list, stops a run and opens its streams,
	 * the service's by default; a test passes its own. */
	running?: RunningApi;
	/** How Usage reads what was used, the service's by default;
	 * a test passes its own. */
	usage?: UsageApi;
	/** How whether everything is paused is read and changed, the service's
	 * by default; a test passes its own. */
	pauses?: PausesApi;
	/** How Machines reads, adds and removes machines, the service's by
	 * default; a test passes its own. */
	machines?: MachinesApi;
	/** The time, in milliseconds since the epoch, the page says how old the
	 * picture is by, and counts a run's time to; a test passes its own. */
	now?: () => number;
};

/** Projects through Dev flow's API. */
const projectsApi: ProjectsApi = {
	loadProjects: async () => (await client.get("/projects")).projects,
	loadRepositories: () => client.get("/github/repositories"),
	connect: async (installationId, repositoryId) => {
		await client.send<Project>("POST", "/projects", {
			installation_id: installationId,
			repository_id: repositoryId,
		});
	},
};

/** Merges a card's pull request as the caller, from "Needs you" or
 * the board. */
const mergeCard: ActionsApi["mergeCard"] = async (
	projectId,
	number,
	headCommit,
) => {
	await client.send(
		"POST",
		`/projects/${encodeURIComponent(projectId)}/cards/${number}/merge`,
		{ head_commit: headCommit },
	);
};

/** Sends a card back with the caller's comment, from "Needs you" or
 * the board. */
const sendBackCard: ActionsApi["sendBackCard"] = async (
	projectId,
	number,
	comment,
) => {
	await client.send(
		"POST",
		`/projects/${encodeURIComponent(projectId)}/cards/${number}/send-back`,
		{ comment },
	);
};

/** A project's page, through Dev flow's API. */
const projectApi: ProjectApi = {
	loadProjects: projectsApi.loadProjects,
	// The schema names the path with its parameter; the call fills it in.
	loadWorkers: (id) =>
		client.get(
			`/projects/${encodeURIComponent(id)}/workers` as "/projects/{id}/workers",
		),
	loadMachines: () => client.get("/machines"),
	loadPlacements: (id) =>
		client.get(
			`/projects/${encodeURIComponent(id)}/placements` as "/projects/{id}/placements",
		),
	savePlacements: (id, placements) =>
		client.send<Placement[]>(
			"PUT",
			`/projects/${encodeURIComponent(id)}/placements`,
			placements,
		),
	saveWorkerMemory: async (id, gb) =>
		(
			await client.send<components["schemas"]["WorkerMemoryAnswer"]>(
				"PUT",
				`/projects/${encodeURIComponent(id)}/worker-memory`,
				{ worker_memory_gb: gb },
			)
		).worker_memory_gb,
	retrySlot: async (id, slot) => {
		await client.send(
			"POST",
			`/projects/${encodeURIComponent(id)}/slots/${encodeURIComponent(slot)}/retry`,
		);
	},
	pauseProject: async (id, paused) => {
		await client.send("PUT", `/projects/${encodeURIComponent(id)}/paused`, {
			paused,
		});
	},
	stopNow: async (id) =>
		(
			await client.send<components["schemas"]["StopNowAnswer"]>(
				"POST",
				`/projects/${encodeURIComponent(id)}/stop-now`,
			)
		).stopped,
	loadSettings: (id) =>
		client.get(
			`/projects/${encodeURIComponent(id)}/settings` as "/projects/{id}/settings",
		),
	loadBoard: (id) =>
		client.get(
			`/projects/${encodeURIComponent(id)}/board` as "/projects/{id}/board",
		),
	actOnBoard: async (id, number, action, priority) => {
		await client.send(
			"POST",
			`/projects/${encodeURIComponent(id)}/board/${number}/${encodeURIComponent(action)}`,
			priority === undefined ? {} : { priority },
		);
	},
	mergeCard,
	sendBackCard,
	loadSetup: (id) =>
		client.get(
			`/projects/${encodeURIComponent(id)}/setup` as "/projects/{id}/setup",
		),
	checkAgain: async (id) => {
		await client.send(
			"POST",
			`/projects/${encodeURIComponent(id)}/setup/check-again`,
		);
	},
	mergeSetup: async (id, head) => {
		await client.send(
			"POST",
			`/projects/${encodeURIComponent(id)}/setup/merge`,
			{ head_commit: head },
		);
	},
	runSetupAgain: async (id, comment) => {
		await client.send(
			"POST",
			`/projects/${encodeURIComponent(id)}/setup/run-again`,
			{ comment },
		);
	},
	sendSetupBack: async (id, comment) => {
		await client.send(
			"POST",
			`/projects/${encodeURIComponent(id)}/setup/send-back`,
			{ comment },
		);
	},
	saveSettings: (id, settings) =>
		client.send<ProjectSettings>(
			"PUT",
			`/projects/${encodeURIComponent(id)}/settings`,
			settings,
		),
	loadValues: (id) =>
		client.get(
			`/projects/${encodeURIComponent(id)}/values` as "/projects/{id}/values",
		),
	giveValue: async (id, name, value) => {
		await client.send(
			"PUT",
			`/projects/${encodeURIComponent(id)}/values/${encodeURIComponent(name)}`,
			{ value },
		);
	},
	removeValue: async (id, name) => {
		await client.send(
			"DELETE",
			`/projects/${encodeURIComponent(id)}/values/${encodeURIComponent(name)}`,
		);
	},
	loadSchedules: (id) =>
		client.get(
			`/projects/${encodeURIComponent(id)}/schedules` as "/projects/{id}/schedules",
		),
	saveSchedules: (id, request) =>
		client.send<ProjectSchedules>(
			"PUT",
			`/projects/${encodeURIComponent(id)}/schedules`,
			request,
		),
	saveTimeZone: async (zone) =>
		(
			await client.send<components["schemas"]["TimeZoneAnswer"]>(
				"PUT",
				"/time-zone",
				{ time_zone: zone },
			)
		).time_zone,
	loadApiKey: () => client.get("/api-key"),
	disconnect: async (id) => {
		await client.send("DELETE", `/projects/${encodeURIComponent(id)}`);
	},
};

/** A page of a finished run's log, through Dev flow's API, as a card's page
 * and a feature's read it. */
const loadRunLog: LoadRunLog = (project, run, after) =>
	client.get(
		`/projects/${encodeURIComponent(project)}/runs/${encodeURIComponent(run)}/log?after=${after}` as "/projects/{id}/runs/{run}/log",
	);

/** Running a feature or a card on its own outside its project's schedules,
 * and taking that back, as the caller. */
const runNowApi: RunNowApi = {
	runNow: async (projectId, kind, number) => {
		await client.send(
			"POST",
			`/projects/${encodeURIComponent(projectId)}/${kind}/${number}/run-now`,
		);
	},
	backToSchedule: async (projectId, kind, number) => {
		await client.send(
			"DELETE",
			`/projects/${encodeURIComponent(projectId)}/${kind}/${number}/run-now`,
		);
	},
};

/** One of the owner's steps, through Dev flow's API; one the caller does
 * not have answers 404, which the page shows as none. Marking it done is the
 * board's `done`. */
const stepApi: StepApi = {
	loadStep: async (project, number) => {
		try {
			return await client.get(
				`/projects/${encodeURIComponent(project)}/steps/${number}` as "/projects/{id}/steps/{number}",
			);
		} catch (error) {
			if (error instanceof ApiError && error.problem.status === 404)
				return null;
			throw error;
		}
	},
	markStepDone: async (project, number) => {
		await client.send(
			"POST",
			`/projects/${encodeURIComponent(project)}/board/${number}/done`,
			{},
		);
	},
};

/** A card's story, through Dev flow's API; a card the caller does not have
 * answers 404, which the page shows as none. */
const cardApi: CardApi = {
	...runNowApi,
	loadRunLog,
	loadCard: async (project, number) => {
		try {
			return await client.get(
				`/projects/${encodeURIComponent(project)}/cards/${number}` as "/projects/{id}/cards/{number}",
			);
		} catch (error) {
			if (error instanceof ApiError && error.problem.status === 404)
				return null;
			throw error;
		}
	},
};

/** A feature's merge, as the caller, from its page and from Needs you. */
const featureMergeApi: FeatureMergeApi = {
	loadFeatureMerge: (project, number) =>
		client.get(
			`/projects/${encodeURIComponent(project)}/features/${number}/merge` as "/projects/{id}/features/{number}/merge",
		),
	mergeFeature: async (project, number, headCommit) => {
		await client.send(
			"POST",
			`/projects/${encodeURIComponent(project)}/features/${number}/merge`,
			{ head_commit: headCommit },
		);
	},
};

/** Running again what the owner stopped, and dropping a card he stopped,
 * as the caller. */
const runAgainApi: RunAgainApi = {
	runCardAgain: async (projectId, number) => {
		await client.send(
			"POST",
			`/projects/${encodeURIComponent(projectId)}/cards/${number}/run-again`,
		);
	},
	dropCard: async (projectId, number) => {
		await client.send(
			"POST",
			`/projects/${encodeURIComponent(projectId)}/cards/${number}/drop`,
		);
	},
	runFeatureAgain: async (projectId, number) => {
		await client.send(
			"POST",
			`/projects/${encodeURIComponent(projectId)}/features/${number}/run-again`,
		);
	},
};

/** A feature's story and its answers, through Dev flow's API; a feature the
 * caller does not have answers 404, which the page shows as none. */
const featureApi: FeatureApi = {
	...featureMergeApi,
	...runNowApi,
	loadRunLog,
	runFeatureAgain: runAgainApi.runFeatureAgain,
	loadFeature: async (project, number) => {
		try {
			return await client.get(
				`/projects/${encodeURIComponent(project)}/features/${number}` as "/projects/{id}/features/{number}",
			);
		} catch (error) {
			if (error instanceof ApiError && error.problem.status === 404)
				return null;
			throw error;
		}
	},
	sendBack: async (project, number, comment) => {
		await client.send(
			"POST",
			`/projects/${encodeURIComponent(project)}/features/${number}/send-back`,
			{ comment },
		);
	},
	sendBackCard: async (project, card, comment) => {
		await client.send(
			"POST",
			`/projects/${encodeURIComponent(project)}/cards/${card}/send-back`,
			{ comment },
		);
	},
	askForCopy: async (project, number) => {
		await client.send(
			"POST",
			`/projects/${encodeURIComponent(project)}/features/${number}/copy`,
		);
	},
	closeCopy: async () => {
		await client.send("DELETE", "/copy");
	},
	giveMoreTime: async () => {
		await client.send("POST", "/copy/more-time");
	},
};

/** A feature's decision answered, through Dev flow's API, as the caller,
 * from its page under Needs you. */
const decisionApi: DecisionApi = {
	answerFine: (project, number, run, position) =>
		client.send<components["schemas"]["DecisionAnswer"]>(
			"POST",
			`/projects/${encodeURIComponent(project)}/features/${number}/decisions/${encodeURIComponent(run)}/${position}/fine`,
		),
	sendBackDecision: async (project, number, run, position, comment) => {
		await client.send(
			"POST",
			`/projects/${encodeURIComponent(project)}/features/${number}/decisions/${encodeURIComponent(run)}/${position}/send-back`,
			{ comment },
		);
	},
};

/** The Claude login, through Dev flow's API. The token is sent, never
 * read back. */
const claudeLoginApi: ClaudeLoginApi = {
	loadLogin: () => client.get("/claude-login"),
	saveLogin: (token) =>
		client.send<ClaudeLoginStatus>("PUT", "/claude-login", { token }),
	removeLogin: async () => {
		await client.send("DELETE", "/claude-login");
	},
};

/** The API key, through Dev flow's API. The key is sent, never read
 * back. */
const apiKeyApi: ApiKeyApi = {
	loadKey: () => client.get("/api-key"),
	saveKey: (key) => client.send<ApiKeyStatus>("PUT", "/api-key", { key }),
	removeKey: async () => {
		await client.send("DELETE", "/api-key");
	},
};

/** The Tailscale key, through Dev flow's API. The key is sent, never read
 * back. */
const tailscaleApi: TailscaleKeyApi = {
	loadTailscale: () => client.get("/tailscale-key"),
	saveTailscale: (key) =>
		client.send<TailscaleKeyStatus>("PUT", "/tailscale-key", { key }),
	removeTailscale: async () => {
		await client.send("DELETE", "/tailscale-key");
	},
};

/** What waits, through Dev flow's API. */
const waitingApi: WaitingApi = {
	loadWaiting: () => client.get("/waiting"),
	refresh: async (id) => {
		await client.send("POST", `/projects/${encodeURIComponent(id)}/refresh`);
	},
};

/** Whether everything is paused, through Dev flow's API. */
const pausesApi: PausesApi = {
	loadPaused: () => client.get("/paused"),
	pauseAll: async (paused) => {
		await client.send("PUT", "/paused", { paused });
	},
};

/** Usage, through Dev flow's API. */
const usageApi: UsageApi = {
	loadUsage: (period: Period) =>
		client.get(`/usage?period=${period}` as "/usage"),
};

/** Machines, through Dev flow's API. */
const machinesApi: MachinesApi = {
	loadMachines: projectApi.loadMachines,
	newEnrollment: () =>
		client.send<components["schemas"]["MachineEnrollment"]>(
			"POST",
			"/machines/enrollment",
		),
	removeMachine: async (id) => {
		await client.send("DELETE", `/machines/${encodeURIComponent(id)}`);
	},
	saveKeepFree: async (id, gb) =>
		(
			await client.send<components["schemas"]["KeepFreeRequest"]>(
				"PUT",
				`/machines/${encodeURIComponent(id)}/keep-free`,
				{ keep_free_gb: gb },
			)
		).keep_free_gb ?? gb,
};

/** Running now, through Dev flow's API and its streams. */
const runningApi: RunningApi = {
	loadRunning: () => client.get("/running"),
	runNow: runNowApi.runNow,
	stopRun: async (projectId, runId) => {
		await client.send(
			"POST",
			`/projects/${encodeURIComponent(projectId)}/runs/${encodeURIComponent(runId)}/stop`,
		);
	},
	openEvents,
	closeCopy: async () => {
		await client.send("DELETE", "/copy");
	},
};

/** Acting on what waits, through Dev flow's API, as the caller. */
const actionsApi: ActionsApi = {
	...featureMergeApi,
	...runAgainApi,
	resume: async (projectId, commit) => {
		await client.send(
			"POST",
			`/projects/${encodeURIComponent(projectId)}/resume`,
			{ commit },
		);
	},
	mergeCard,
	sendBackCard,
	sendBackFeature: async (projectId, number, comment) => {
		await client.send(
			"POST",
			`/projects/${encodeURIComponent(projectId)}/features/${number}/send-back`,
			{ comment },
		);
	},
	answerCard: async (cardId, readingId, answers) => {
		await client.send("POST", `/cards/${encodeURIComponent(cardId)}/answers`, {
			reading_id: readingId,
			answers,
		});
	},
};

/** Dev flow's page, with React Query for what it reads and the toasts its
 * actions report in. */
export function App(props: AppProps = {}) {
	// One per page, so a test's page starts with nothing cached. A failure is
	// shown at once rather than after three retries, as review's page does.
	const [queries] = useState(
		() => new QueryClient({ defaultOptions: { queries: { retry: false } } }),
	);
	return (
		<QueryClientProvider client={queries}>
			<ToastProvider>
				<Frame {...props} />
			</ToastProvider>
		</QueryClientProvider>
	);
}

/** Dev flow's frame: the fake mode's banner, then the page the address
 * names, each starting with its header and the paused strip directly under
 * it. A page of the menu, what waits, the runs under way, Projects with
 * Connections, the GitHub link and the Claude login one line each above its
 * projects, Usage and Machines, has its name in the menu as its
 * title, drawn here; a page deeper than the menu, a project's, its
 * settings, a feature's and a card's, draws its own, with the path back. The
 * menu is the way between the menu's pages. The page's `main` is named by
 * its title. */
function Frame({
	loadStatus = readStatus,
	projects = projectsApi,
	project = projectApi,
	claudeLogin = claudeLoginApi,
	apiKey = apiKeyApi,
	tailscale = tailscaleApi,
	waiting = waitingApi,
	actions = actionsApi,
	card = cardApi,
	steps = stepApi,
	feature = featureApi,
	decisions = decisionApi,
	running = runningApi,
	usage = usageApi,
	pauses = pausesApi,
	machines = machinesApi,
	now = Date.now,
}: AppProps) {
	const pathname = usePathname();
	// A project's page, its board, its workers or its settings, and a card's
	// page and a feature's page under it, are under Projects, which the menu
	// marks there.
	const projectOf = projectTabAt(pathname);
	const cardOf = cardAt(pathname);
	const featureOf = featureAt(pathname);
	const deeper = Boolean(projectOf || cardOf || featureOf);
	const current = deeper
		? SECTIONS.find((section) => section.key === "projects")
		: sectionAt(pathname);
	useMenuSection(current);
	useMenuLinks(isSection);
	// An item of Needs you is a page of its own, at the list's path with
	// ?item=, so going to one moves the focus to its title too. A project's
	// tabs are parts of one page, each at its own address, so moving between
	// them, by an arrow key among them too, is no arrival: the page is the
	// project's, whichever tab is chosen.
	const item = new URLSearchParams(useSearch()).get("item");
	usePageArrival(
		projectOf
			? projectPath(projectOf.id)
			: item === null
				? pathname
				: `${pathname}?item=${item}`,
	);
	const [status, reload] = useStatus(loadStatus);
	const listed = useWaiting(waiting.loadWaiting);
	const runs = useRunning(running.loadRunning);
	// Which logs on Running now are open, kept here while the page is open,
	// so they stay open when the owner comes back from another page.
	const logs = useOpenLogs();
	// The menu's numbers follow the page's, so the two never disagree while
	// it is open.
	useNavFollows(listed.data?.count, runs.data?.busy_workers);
	// Whether everything is paused: the strip under the header on every page,
	// and the switch on Running now, read once for both.
	const queries = useQueryClient();
	const paused = usePaused(pauses.loadPaused);
	const pauseAll = async (value: boolean) => {
		await pauses.pauseAll(value);
		await Promise.all([
			queries.invalidateQueries({ queryKey: PAUSED }),
			queries.invalidateQueries({ queryKey: RUNNING }),
		]);
	};
	// Read once: the return from the code host sends the browser here with
	// ?link=failed when it did not link.
	const [failed] = useState(
		() => new URLSearchParams(window.location.search).get("link") === "failed",
	);

	const page =
		current === undefined ? (
			<NotFound />
		) : cardOf ? (
			<CardPage
				key={`${cardOf.project}/${cardOf.number}`}
				project={cardOf.project}
				number={cardOf.number}
				steps={steps}
				needsYou={{
					list: listed.data,
					reload: listed.refetch,
					link: status?.github.state,
					actions,
				}}
				{...card}
			/>
		) : featureOf ? (
			<FeaturePage
				key={`${featureOf.project}/${featureOf.number}`}
				project={featureOf.project}
				number={featureOf.number}
				link={status?.github.state}
				{...feature}
			/>
		) : projectOf ? (
			// Keyed by the project alone, so its header stays as its tabs change.
			<ProjectPage
				key={projectOf.id}
				id={projectOf.id}
				tab={projectOf.tab}
				now={now}
				link={status?.github.state}
				disconnected={() => navigate(current.path)}
				{...project}
			/>
		) : current.key === "waiting" ? (
			// Needs you draws its own header: the list's, or an item's with its
			// path back to the list.
			<Waiting
				list={listed.data}
				failed={listed.isError}
				refresh={waiting.refresh}
				reload={listed.refetch}
				now={now}
				link={status?.github.state}
				actions={actions}
				decisions={decisions}
				stories={{ loadCard: card.loadCard, loadFeature: feature.loadFeature }}
				steps={steps}
			/>
		) : (
			<>
				<DevflowHeader title={current.label} />
				{current.key === "running" ? (
					<Running
						list={runs.data}
						failed={runs.isError}
						now={now}
						paused={paused.data?.paused}
						pauseAll={pauseAll}
						logs={logs}
						{...running}
					/>
				) : current.key === "usage" ? (
					<Usage {...usage} />
				) : current.key === "machines" ? (
					<Machines {...machines} />
				) : (
					<>
						<section className={styles.connections} aria-label="Connections">
							<GitHubLink
								github={status?.github}
								failed={failed}
								start={startLink}
								unlink={async () => {
									await client.send("DELETE", "/github/link");
									await reload();
								}}
								go={(url) => window.location.assign(url)}
							/>
							<ClaudeLogin {...claudeLogin} />
							<ApiKey {...apiKey} />
							<TailscaleKey {...tailscale} />
						</section>
						<Projects
							linked={status?.github.state === "linked"}
							{...projects}
						/>
					</>
				)}
			</>
		);

	return (
		<main className="page" aria-labelledby={TITLE_ID}>
			<CodeHostBanner status={status} />
			<UnderHeader.Provider
				value={
					<PausedStrip
						paused={paused.data}
						continueAll={() => pauseAll(false)}
					/>
				}
			>
				{page}
			</UnderHeader.Provider>
		</main>
	);
}

/** Tells the menu which page to mark: the `section` of the page's
 * `<platform-nav>`, which sits outside the React root in index.html, is the
 * section's path, so a page under a section marks the section, and is removed
 * where the address names none. The page names itself in its own header, so
 * the menu is given no name. See "Navigation" in
 * High-level/docs/platform-architecture.md. */
function useMenuSection(current: Section | undefined) {
	const path = current?.path;
	useEffect(() => {
		const nav = document.querySelector("platform-nav");
		if (!nav) return;
		if (path) nav.setAttribute("section", path);
		else nav.removeAttribute("section");
	}, [path]);
}

/** Whether a path is one of the sections, which the menu's links then open
 * without a reload. */
function isSection(path: string): boolean {
	return sectionAt(path) !== undefined;
}

/** Asks Dev flow to start a link, answering the code host's address. */
async function startLink(): Promise<string> {
	const started = await client.send<components["schemas"]["LinkStarted"]>(
		"POST",
		"/github/link",
	);
	return started.authorize_url;
}

function NotFound() {
	return (
		<>
			<DevflowHeader title="Not found" />
			<EmptyState
				title="There is no such section"
				detail="The address names no part of Dev flow."
				action={
					<a className={styles.link} href="/devflow">
						Go to Needs you
					</a>
				}
			/>
		</>
	);
}
