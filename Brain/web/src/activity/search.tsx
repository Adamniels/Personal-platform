// Activity's search: a field over every entry the brain holds, "Include retired" as a switch, and
// kind and subject as selects, in one wrapping row at the top of Activity, kept in the address.
// While it holds words or a filter, its results show in place of the events: a list of entries,
// newest support first, each its text linking to its page, where a search found its words, its
// kind, where it belongs, how it stands when it is not simply active, and the Agent badge. Without
// words it narrows every item, GET /items; with words it asks GET /search. Nothing here acts on an
// entry: its page does, one at a time, and nothing anywhere deletes one.
import {
	Badge,
	Button,
	EmptyState,
	FilterRow,
	Paging,
	Select,
	Status,
	Switch,
	TextField,
} from "@platform/ui";
import { type ReactNode, useEffect, useState } from "react";
import { navigate, useSearch } from "../address";
import { AgentBadge } from "../entries/agent-badge";
import { Link } from "../link";
import { CATEGORIES } from "../profile/categories";
import { useCanonicalTopics, useEntities } from "../subjects/subjects";
import { ACTIVITY_PATH, entryPath } from "./activity-paths";
import { Excerpt } from "./excerpt";
import { type Row, SEARCH_LIMIT, useEverything, useSearchItems } from "./items";
import styles from "./search.module.css";
import {
	DEFAULTS,
	type Filters,
	type Subject,
	searchOf,
	subjectFrom,
	subjectValue,
} from "./search-filters";
import { stateOf } from "./state";
import { KINDS, type Kind, kindWord } from "./words";

/** How many entries a page of results holds. */
export const PAGE_SIZE = 50;

/** How long typing pauses before a search is asked for, in milliseconds. */
const SEARCH_PAUSE = 250;

/** The longest search the brain takes. */
const SEARCH_MAX = 200;

type Change = (next: Partial<Filters>, options?: { replace?: boolean }) => void;

/** Goes to Activity as these filters show it, back on the first page of
 * results unless a page is asked for, keeping the events' who filter. */
export function useChangeSearch(filters: Filters): Change {
	const search = useSearch();
	return (next, { replace = false } = {}) =>
		navigate(
			`${ACTIVITY_PATH}${searchOf({ ...filters, page: 1, ...next }, search)}`,
			{ replace },
		);
}

/** The search row: the field, Include retired, Kind and Subject, and Clear
 * while it holds anything. */
export function SearchRow({
	filters,
	active,
	onChange,
}: {
	filters: Filters;
	/** Whether the search holds words or a filter. */
	active: boolean;
	onChange: Change;
}) {
	const topics = useCanonicalTopics();
	const entities = useEntities();
	return (
		<FilterRow
			role="search"
			aria-label="Search Memory"
			search={
				<TextField
					label="Search"
					type="search"
					maxLength={SEARCH_MAX}
					value={filters.search}
					onChange={(event) =>
						onChange({ search: event.target.value }, { replace: true })
					}
				/>
			}
		>
			<Select
				label="Kind"
				value={filters.kind}
				onChange={(event) =>
					onChange({ kind: event.target.value as Kind | "" })
				}
			>
				<option value="">Any</option>
				{KINDS.map((kind) => (
					<option key={kind.value} value={kind.value}>
						{kind.word}
					</option>
				))}
			</Select>
			<Select
				label="Subject"
				value={subjectValue(filters.subject)}
				onChange={(event) =>
					onChange({ subject: subjectFrom(event.target.value) })
				}
			>
				<option value="">Any</option>
				{topics.data?.length ? (
					<optgroup label="Topics">
						{topics.data.map((topic) => (
							<option key={topic.id} value={`topic:${topic.slug}`}>
								{topic.name}
							</option>
						))}
					</optgroup>
				) : null}
				{entities.data?.length ? (
					<optgroup label="Named things">
						{entities.data.map((entity) => (
							<option key={entity.id} value={`entity:${entity.name}`}>
								{entity.name}
							</option>
						))}
					</optgroup>
				) : null}
			</Select>
			<Switch
				className={styles.retired}
				label="Include retired"
				checked={filters.retired}
				onChange={(event) => onChange({ retired: event.target.checked })}
			/>
			{active ? (
				<Button className={styles.clear} onClick={() => onChange(DEFAULTS)}>
					Clear
				</Button>
			) : null}
		</FilterRow>
	);
}

/** Whether an entry is among what the filters find, its words aside. */
function kept(row: Row, filters: Filters): boolean {
	const { key } = stateOf(row);
	if (!filters.retired && key !== "active" && key !== "stale") return false;
	if (filters.kind !== "" && row.kind !== filters.kind) return false;
	return about(row, filters.subject);
}

function about(row: Row, subject: Subject | null): boolean {
	if (subject === null) return true;
	if (subject.kind === "topic") {
		return row.topics.some(({ slug }) => slug === subject.slug);
	}
	const name = subject.name.toLocaleLowerCase();
	return row.entities.some(
		(entity) => entity.name.toLocaleLowerCase() === name,
	);
}

/** Newest support first, the id breaking a tie the same way each time. */
function sorted(rows: readonly Row[]): Row[] {
	return [...rows].sort(
		(a, b) =>
			Date.parse(b.last_supported_at) - Date.parse(a.last_supported_at) ||
			b.id.localeCompare(a.id),
	);
}

/** Where an entry belongs: the page it is on, and the part of it. */
export function placeOf(row: Pick<Row, "kind" | "category" | "topics">) {
	switch (row.kind) {
		case "profile": {
			const category = CATEGORIES.find(({ key }) => key === row.category);
			return category ? `About you · ${category.label}` : "About you";
		}
		case "state":
			return "About you · Going on now";
		case "rule":
			return "Rules";
		case "topic_level":
		case "topic_focus": {
			const [topic] = row.topics;
			return topic ? `Knowledge · ${topic.name}` : "Knowledge";
		}
		case "history":
		case "decision":
			return "History";
	}
}

function count(n: number): string {
	return `${n} ${n === 1 ? "entry" : "entries"}`;
}

/** What the search finds, narrowed by the filters and paged. */
export function Results({ filters }: { filters: Filters }) {
	const search = useSearch();
	const onChange = useChangeSearch(filters);
	// A search is asked for once typing pauses, not at every key.
	const words = useDebounced(filters.search.trim(), SEARCH_PAUSE);
	const typing = words !== filters.search.trim();
	const everything = useEverything();
	const found = useSearchItems(words, {
		kind: filters.kind,
		inactive: filters.retired,
	});
	const byWords = words !== "";
	const source = byWords ? found : everything;

	if (source.isPending || (typing && !byWords)) {
		return <p className={styles.note}>Searching…</p>;
	}
	if (source.isError) {
		return (
			<EmptyState
				title="The search could not be made"
				detail="Change the words, or reload the page to try again."
			/>
		);
	}

	const shown = sorted(source.data.filter((row) => kept(row, filters)));
	const pages = Math.max(1, Math.ceil(shown.length / PAGE_SIZE));
	const page = Math.min(filters.page, pages);
	const from = (page - 1) * PAGE_SIZE;
	const rows = shown.slice(from, from + PAGE_SIZE);

	let body: ReactNode;
	if (rows.length === 0) {
		body = (
			<EmptyState
				title="Nothing matches"
				detail="Change the search or the filters to see more."
			/>
		);
	} else {
		body = (
			<>
				<ul className={styles.results} aria-label="Results">
					{rows.map((row) => (
						<Result key={row.id} row={row} search={search} />
					))}
				</ul>
				{shown.length > PAGE_SIZE ? (
					<Paging
						from={from + 1}
						to={from + rows.length}
						total={shown.length}
						hasPrevious={page > 1}
						hasNext={page < pages}
						onPage={(direction) =>
							onChange({ page: direction === "next" ? page + 1 : page - 1 })
						}
					/>
				) : null}
				{byWords && found.data?.length === SEARCH_LIMIT ? (
					<p className={styles.note}>
						A search shows the {SEARCH_LIMIT} entries supported most recently.
						Add a word to narrow it.
					</p>
				) : null}
			</>
		);
	}
	return (
		<section className={styles.found} aria-label="Found">
			<p className={styles.count} aria-live="polite">
				{count(shown.length)}
			</p>
			{body}
		</section>
	);
}

/** One entry found: its text, linking to its page with the search carried
 * along, so the page's way back keeps it; where its words are; and its kind,
 * where it belongs, how it stands and whether it came through an agent. */
function Result({ row, search }: { row: Row; search: string }) {
	const state = stateOf(row);
	return (
		<li className={styles.result}>
			<Link className={styles.entry} href={`${entryPath(row.id)}${search}`}>
				{row.content}
			</Link>
			{row.excerpt ? (
				<Excerpt className={styles.excerpt} html={row.excerpt} />
			) : null}
			<p className={styles.meta}>
				<Badge>{kindWord(row.kind)}</Badge>
				<span className={styles.place}>{placeOf(row)}</span>
				{state.key === "active" ? null : (
					<Status tone={state.tone}>{state.word}</Status>
				)}
				<AgentBadge agentKeyId={row.agent_key_id} />
			</p>
		</li>
	);
}

/** The value, once it has stayed the same for `delay` milliseconds. */
function useDebounced<T>(value: T, delay: number): T {
	const [settled, setSettled] = useState(value);
	useEffect(() => {
		const timer = setTimeout(() => setSettled(value), delay);
		return () => clearTimeout(timer);
	}, [value, delay]);
	return settled;
}
