// The projects on the Projects page, under Connections: the heading with "Connect a repository",
// connecting one from those the GitHub App reaches for the owner, and a card per connected
// repository drawn from its summary, with an arrow link to its page. Disconnecting a project is on
// its settings page. See "The pages" and "Connecting a repository" in devflow/README.md.
import {
	Badge,
	Button,
	Card,
	EmptyState,
	NeedsYouBanner,
	Status,
	Table,
} from "@platform/ui";
import { useCallback, useEffect, useId, useRef, useState } from "react";
import { navigate, plainClick } from "./address";
import type { GetAnswer } from "./api/client";
import { ArrowUpRightIcon } from "./icons";
import { heldNotice } from "./project";
import styles from "./projects.module.css";
import { projectPath } from "./sections";

export type Project = GetAnswer<"/projects">["projects"][number];
export type Connectable = GetAnswer<"/github/repositories">;
type Installation = Connectable["installations"][number];
type Repository = Installation["repositories"][number];

export const NOT_INSTALLED =
	"The GitHub App is not installed on any repository you can reach.";
export const NOT_READ = "Your repositories could not be read. Try again.";
export const NOT_CONNECTED = "The repository was not connected. Try again.";

/** How the tab reads and changes projects, Dev flow's API in the page and
 * a test's own in a test. */
export type ProjectsApi = {
	loadProjects: () => Promise<Project[]>;
	loadRepositories: () => Promise<Connectable>;
	connect: (installationId: number, repositoryId: number) => Promise<void>;
};

export type ProjectsProps = ProjectsApi & {
	/** Whether GitHub is linked, without which nothing can be connected. */
	linked: boolean;
};

const fullName = (item: { owner: string; name: string }) =>
	`${item.owner}/${item.name}`;

/** The section: its heading with "Connect a repository", the view's one
 * primary, the list to choose from when it is open, and a card per project,
 * or an empty state when there are none. Nothing of the list before it is
 * read. */
export function Projects({
	linked,
	loadProjects,
	loadRepositories,
	connect,
}: ProjectsProps) {
	const [projects, setProjects] = useState<Project[]>();
	const [choosing, setChoosing] = useState(false);

	// Each read is numbered, and only the newest one's answer is shown: the
	// first read, slower now the summary reads every worker's state, may
	// answer after the one a connect made, and would hide what was connected.
	const reads = useRef(0);
	const reload = useCallback(() => {
		const read = ++reads.current;
		return loadProjects().then(
			(answer) => {
				if (read === reads.current) setProjects(answer);
			},
			() => {
				if (read === reads.current) setProjects(undefined);
			},
		);
	}, [loadProjects]);

	useEffect(() => {
		reload();
		return () => {
			reads.current++;
		};
	}, [reload]);

	const heading = useId();

	return (
		<section className={styles.section} aria-labelledby={heading}>
			<div className={styles.head}>
				<h2 id={heading}>Projects</h2>
				<Button
					kind="primary"
					disabled={!linked || choosing}
					onClick={() => setChoosing(true)}
				>
					Connect a repository
				</Button>
			</div>
			{choosing ? (
				<Chooser
					load={loadRepositories}
					connect={async (installation, repository) => {
						await connect(installation, repository);
						setChoosing(false);
						await reload();
					}}
					close={() => setChoosing(false)}
				/>
			) : null}
			{projects === undefined ? null : projects.length === 0 ? (
				// While choosing, the list to choose from says what comes next.
				choosing ? null : (
					<EmptyState
						title="No project connected yet"
						detail="Connect a repository to see what waits for you in it."
					/>
				)
			) : (
				<div className={styles.cards}>
					{projects.map((project) => (
						<ProjectCard key={project.id} project={project} />
					))}
				</div>
			)}
		</section>
	);
}

/** A link that opens an address of the page in place on a plain click, and
 * lets the browser have any other, a new tab among them. */
function PageLink({
	to,
	className,
	label,
	children,
}: {
	to: string;
	className?: string;
	label?: string;
	children: React.ReactNode;
}) {
	return (
		<a
			className={className}
			href={to}
			aria-label={label}
			onClick={(event) => {
				if (plainClick(event)) {
					event.preventDefault();
					navigate(to);
				}
			}}
		>
			{children}
		</a>
	);
}

/** A project's card, from its summary: the full name as its label with the
 * arrow link to its page; the name as the hero label beside how many of its
 * cards need the owner; then at most three inset rows, what is building, its
 * open feature and its workers. A project whose
 * card needs the owner takes the accent border. */
function ProjectCard({ project }: { project: Project }) {
	const name = fullName(project);
	const { cards } = project.summary;
	const total = cards.needs_you + cards.in_progress + cards.queued + cards.done;
	const blocked = cannotRunYet(project.summary);
	const paused = PAUSES.includes(project.summary.workers.held ?? "");
	return (
		<Card
			className={styles.card}
			title={name}
			attention={cards.needs_you > 0 || blocked !== null}
			aside={
				<PageLink
					to={projectPath(project.id)}
					className={styles.arrow}
					label={`Open ${name}`}
				>
					<ArrowUpRightIcon size={18} />
				</PageLink>
			}
		>
			<div className={styles.body}>
				<div className={styles.top}>
					<p className={styles.hero}>{project.name}</p>
					{paused ? <Badge>Paused</Badge> : null}
					{blocked === null ? (
						<p className={styles.key}>
							<span className={styles.count}>{cards.needs_you}</span>
							<span className={styles.caption}>
								<span>{needYou(cards.needs_you)}</span>
								<span>of {cardsOf(total)}</span>
							</span>
						</p>
					) : null}
				</div>
				{blocked !== null ? (
					<NeedsYouBanner
						message={blocked.message}
						detail={blocked.detail}
						action={
							<PageLink
								to={projectPath(project.id)}
								className={styles.secondary}
							>
								{blocked.action}
							</PageLink>
						}
					/>
				) : total > 0 ? (
					<Ticks needsYou={cards.needs_you} total={total} />
				) : null}
				<Rows project={project} total={total} />
			</div>
		</Card>
	);
}

const needYou = (count: number) => (count === 1 ? "needs you" : "need you");
const cardsOf = (count: number) => `${count} ${count === 1 ? "card" : "cards"}`;

/** Past this many cards the ticks touch, so a long list still fits the card
 * at phone width and reads as one bar split by how many need the owner. */
const DENSE = 48;

/** The tick bar of section 4: one tick per card, those that need the owner
 * first and in --accent, the rest in --text-2; an image named by its numbers. */
function Ticks({ needsYou, total }: { needsYou: number; total: number }) {
	return (
		<div
			className={
				total > DENSE ? `${styles.ticks} ${styles.dense}` : styles.ticks
			}
			role="img"
			aria-label={`${needsYou} of ${cardsOf(total)} ${needYou(needsYou)}`}
		>
			{Array.from({ length: total }, (_, index) => (
				<span
					// The ticks are interchangeable; their place is their identity.
					// biome-ignore lint/suspicious/noArrayIndexKey: see above.
					key={index}
					className={
						index < needsYou ? `${styles.tick} ${styles.needsYou}` : styles.tick
					}
				/>
			))}
		</div>
	);
}

/** The holds that are a pause, which the owner made himself: the card says
 * them with a badge, never a banner. */
const PAUSES = ["paused", "all_paused"];

/** Why a project cannot run a card yet, what the owner does next, and the
 * words of the one action that opens its page; null when it can. The first
 * that applies: no worker, since setting up runs on one too; setting up;
 * held, in the workers list's words, but for a pause, which the card's badge
 * says; and six runs failed outside their cards, in its words too. A registered project whose setup check failed is
 * not here: it waits in Needs you. */
function cannotRunYet(summary: Project["summary"]): {
	message: string;
	detail?: string;
	action: string;
} | null {
	const { workers, setting_up: settingUp } = summary;
	if (workers.count === 0)
		return {
			message: "No worker yet, so no card can run.",
			detail:
				"Place it on your machines under Workers, on its page: each starts its workers.",
			action: "Set up a worker",
		};
	if (settingUp !== null)
		return {
			message: `Setting up: ${settingUp.done} of ${settingUp.total} steps done.`,
			detail: "No card runs until it is set up.",
			action: "Continue setting up",
		};
	if (workers.held !== null && !PAUSES.includes(workers.held))
		return {
			message: `${heldNotice(workers.held)}.`,
			action: "Open the project",
		};
	if (workers.cannot_run)
		return { message: workers.cannot_run, action: "Open the project" };
	return null;
}

/** At most three inset rows: what is building and what is queued, the open
 * feature with its cards landed, and the workers by their state; or, with
 * no card yet, that there is none. */
function Rows({ project, total }: { project: Project; total: number }) {
	const { cards, feature, workers } = project.summary;
	const building = cards.in_progress + cards.queued > 0;
	return (
		<ul className={styles.glance}>
			{total === 0 ? (
				<Row label="Cards" title="None yet" />
			) : building ? (
				<Row
					label="Building"
					title={
						cards.in_progress > 0
							? `${cards.in_progress} in progress`
							: "Nothing in progress"
					}
					end={
						cards.queued > 0 ? (
							<span className={styles.meta}>{cards.queued} queued</span>
						) : null
					}
				/>
			) : null}
			{feature === null ? null : (
				<Row
					label="Feature"
					title={feature.title}
					end={
						<span className={styles.meta}>
							{feature.landed} / {feature.total} landed
						</span>
					}
				/>
			)}
			{workers.online + workers.problems === 0 ? null : (
				<WorkerRow workers={workers} />
			)}
		</ul>
	);
}

/** The workers' row, in the Workers tab's words: how many are online, and
 * Working while one works, else Idle; Problem, in the tone Home says it in,
 * while any has one, which wins over both. Each worker's state is Dev flow's,
 * `WorkerStates`, the rule Home and the tab read: the page decides nothing of
 * it. Left out with no worker seen in the last day. */
function WorkerRow({ workers }: { workers: Project["summary"]["workers"] }) {
	const { online, working, problems } = workers;
	const title = `${online} ${online === 1 ? "worker online" : "workers online"}${
		problems > 0 ? ` · ${problems} with a problem` : ""
	}`;
	return (
		<Row
			label="Worker"
			title={title}
			end={
				problems > 0 ? (
					<Status tone="failed">Problem</Status>
				) : working ? (
					<Status tone="running">Working</Status>
				) : (
					<Status tone="idle">Idle</Status>
				)
			}
		/>
	);
}

/** An inset row: a mono label, its title and, on the right, what ends it. */
function Row({
	label,
	title,
	end,
}: {
	label: string;
	title: string;
	end?: React.ReactNode;
}) {
	return (
		<li className={styles.row}>
			<span className={styles.label}>{label}</span>
			<span className={styles.title}>{title}</span>
			{end ? <span className={styles.end}>{end}</span> : null}
		</li>
	);
}

type ChooserProps = {
	load: () => Promise<Connectable>;
	connect: (installationId: number, repositoryId: number) => Promise<void>;
	close: () => void;
};

/** The repositories the GitHub App reaches for the owner, a table per
 * account, each connected one marked rather than offered; or, with the app
 * installed nowhere they can reach, where to install it. */
function Chooser({ load, connect, close }: ChooserProps) {
	const [connectable, setConnectable] = useState<Connectable>();
	const [error, setError] = useState<string | null>(null);
	const [connecting, setConnecting] = useState(false);

	useEffect(() => {
		let current = true;
		load().then(
			(answer) => {
				if (current) setConnectable(answer);
			},
			() => {
				if (current) setError(NOT_READ);
			},
		);
		return () => {
			current = false;
		};
	}, [load]);

	const choose = async (installation: Installation, repository: Repository) => {
		setConnecting(true);
		try {
			await connect(installation.id, repository.id);
		} catch {
			setError(NOT_CONNECTED);
			setConnecting(false);
		}
	};

	return (
		<section className={styles.chooser} aria-labelledby="choose-repository">
			<div className={styles.chooserHead}>
				<h2 id="choose-repository" className={styles.chooserTitle}>
					Choose a repository
				</h2>
				<Button kind="ghost" onClick={close}>
					Cancel
				</Button>
			</div>
			{error === null ? null : (
				<p className={styles.error} role="alert">
					{error}
				</p>
			)}
			{connectable === undefined ? null : connectable.installations.length ===
				0 ? (
				<EmptyState
					title={NOT_INSTALLED}
					detail="Install it on the account that holds the repository, then connect it here."
					action={
						<a className={styles.install} href={connectable.install_url}>
							Install it on GitHub
						</a>
					}
				/>
			) : (
				connectable.installations.map((installation) => (
					<Table
						key={installation.id}
						className={`${styles.account} ${styles.rows}`}
						label={installation.account}
						rows={installation.repositories}
						rowKey={(repository) => String(repository.id)}
						columns={[
							{
								// The account names the group, seen as well as heard.
								key: "repository",
								header: installation.account,
								cell: (repository) => (
									<span className={styles.name}>{fullName(repository)}</span>
								),
							},
						]}
						rowAction={(repository) =>
							repository.connected ? (
								<Badge>Connected</Badge>
							) : (
								<Button
									aria-label={`Connect ${fullName(repository)}`}
									disabled={connecting}
									onClick={() => choose(installation, repository)}
								>
									Connect
								</Button>
							)
						}
					/>
				))
			)}
		</section>
	);
}
