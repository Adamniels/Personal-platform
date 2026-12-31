// The History section: what happened and what was decided, in the order it happened, as "History
// and continuity" in Brain/docs/knowledge-model.md has it. A record is as true years later as the
// day it was entered, so nothing here asks again; when it happened is kept apart from when it was
// entered, and the timeline is ordered by the first. Its Add opens the add form,
// src/entries/add-form.tsx, with Happened chosen and Decision beside it.
import {
	Badge,
	Button,
	EmptyState,
	FilterRow,
	Menu,
	MenuItem,
	Select,
	Status,
	Timeline,
	TimelineEntry,
	useToast,
} from "@platform/ui";
import { type ReactNode, useState } from "react";
import { usePathname } from "../address";
import { AddForm, type AddKind } from "../entries/add-form";
import { AgentBadge } from "../entries/agent-badge";
import { useRestoreEntry, useRetireEntry } from "../entries/entries";
import styles from "../entries/entries.module.css";
import { ENTRY_MENU, RetireDialog } from "../entries/entry-list";
import section from "../entries/section.module.css";
import { Link } from "../link";
import { MemoryHeader } from "../page-header";
import { pageAt, sectionAt } from "../sections";
import { SubjectBadges } from "../subjects/subject-fields";
import { useCanonicalTopics, useEntities } from "../subjects/subjects";
import { DecisionPage } from "./decision-page";
import { decisionOf } from "./decisions";
import layout from "./history.module.css";
import { decisionPath } from "./history-paths";
import {
	ANY,
	type HistoryFilters,
	type HistoryRow,
	useHistory,
} from "./queries";
import { writtenWhen } from "./when";

/** The kinds History's Add offers: what it holds. */
const HISTORY_KINDS: readonly AddKind[] = ["happened", "decision"];

export function History() {
	const pathname = usePathname();
	const here = sectionAt(pathname);
	const id = here && pageAt(here, pathname);
	return id === undefined ? <Overview /> : <DecisionPage id={id} />;
}

function Overview() {
	const [filters, setFilters] = useState<HistoryFilters>(ANY);
	const history = useHistory(filters);
	const [adding, setAdding] = useState(false);

	const narrowed = filters.topic !== "" || filters.entity !== "";

	return (
		<>
			<MemoryHeader
				title="History"
				actions={
					<Button kind="primary" onClick={() => setAdding(true)}>
						Add
					</Button>
				}
			/>
			<div className={section.section}>
				{adding ? (
					<div className={`${section.panel} ${section.form}`}>
						<AddForm
							kinds={HISTORY_KINDS}
							kind="happened"
							onClose={() => setAdding(false)}
						/>
					</div>
				) : null}
				<Filters value={filters} onChange={setFilters} />
				{history.isPending ? (
					<p className={styles.none}>Loading the history…</p>
				) : history.isError ? (
					<EmptyState
						title="The history could not be loaded"
						detail="Reload the page to try again."
					/>
				) : history.data.length === 0 ? (
					narrowed ? (
						<EmptyState
							title="Nothing matches these filters"
							detail="Set a filter back to Any to see more."
						/>
					) : (
						<EmptyState
							title="Nothing in your history yet"
							detail="Add what happened, or a decision, and it takes its place by when it happened."
						/>
					)
				) : (
					<Timeline aria-label="History" className={section.panel}>
						{history.data.map((row) => (
							<HistoryEntry key={row.id} row={row} />
						))}
					</Timeline>
				)}
			</div>
		</>
	);
}

function HistoryEntry({ row }: { row: HistoryRow }) {
	const decision = decisionOf(row);
	const subjects =
		row.topics.length > 0 || row.entities.length > 0 ? (
			<SubjectBadges topics={row.topics} entities={row.entities} />
		) : null;
	const detail: ReactNode =
		decision || subjects ? (
			<span className={layout.detail}>
				{decision ? (
					<span className={layout.reasoning}>{decision.reasoning}</span>
				) : null}
				{subjects}
			</span>
		) : undefined;

	return (
		<TimelineEntry
			time={
				row.occurred_at
					? writtenWhen(row.occurred_at, row.occurred_precision ?? "instant")
					: ""
			}
			detail={detail}
			actions={<HistoryActions row={row} />}
		>
			{decision ? (
				<>
					<Badge className={layout.mark}>Decision</Badge>
					<Link className={layout.link} href={decisionPath(row.id)}>
						{row.content}
					</Link>
					{row.replaced_by ? (
						<Status className={layout.replaced} tone="idle">
							Replaced
						</Status>
					) : null}
				</>
			) : (
				<span className={layout.text}>{row.content}</span>
			)}
		</TimelineEntry>
	);
}

/** An entry's Agent badge and its "⋯" menu. A record or a decision is not
 * rewritten, so the menu holds Retire alone, asked first as on every list;
 * a decision is replaced from its own page. */
function HistoryActions({ row }: { row: HistoryRow }) {
	const retire = useRetireEntry();
	const restore = useRestoreEntry();
	const toast = useToast();
	const [confirming, setConfirming] = useState(false);

	async function retireRow() {
		await retire.mutateAsync(row.id);
		toast.success("Entry retired", {
			label: "Undo",
			onAction: () => restore.mutate(row.id),
		});
	}

	return (
		<>
			<AgentBadge agentKeyId={row.agent_key_id} />
			<Menu label={ENTRY_MENU}>
				<MenuItem onSelect={() => setConfirming(true)}>Retire</MenuItem>
			</Menu>
			{confirming ? (
				<RetireDialog
					onConfirm={() =>
						retireRow()
							// A failure has raised its toast already.
							.catch(() => undefined)
							.finally(() => setConfirming(false))
					}
					onCancel={() => setConfirming(false)}
				/>
			) : null}
		</>
	);
}

/** The filter row: a Topic select of the canonical topics and a Named
 * thing select of the user's named things, each with Any. */
function Filters({
	value,
	onChange,
}: {
	value: HistoryFilters;
	onChange: (value: HistoryFilters) => void;
}) {
	const topics = useCanonicalTopics();
	const entities = useEntities();
	return (
		<FilterRow
			role="search"
			aria-label="Filter history"
			className={layout.filters}
		>
			<Select
				label="Topic"
				value={value.topic}
				onChange={(event) => onChange({ ...value, topic: event.target.value })}
			>
				<option value="">Any</option>
				{(topics.data ?? []).map((topic) => (
					<option key={topic.id} value={topic.slug}>
						{topic.name}
					</option>
				))}
			</Select>
			<Select
				label="Named thing"
				value={value.entity}
				onChange={(event) => onChange({ ...value, entity: event.target.value })}
			>
				<option value="">Any</option>
				{(entities.data ?? []).map((entity) => (
					<option key={entity.id} value={entity.name}>
						{entity.name}
					</option>
				))}
			</Select>
		</FilterRow>
	);
}
