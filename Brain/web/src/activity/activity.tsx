// Activity: finding anything in Memory, and what happened in it. At its top, a search over every
// entry, src/activity/search.tsx, whose results show in place of the events while it holds words
// or a filter. Under it, the events, newest recorded first, grouped under the day each was
// recorded, in plain words, and who did it: Everyone, Through an agent, You in the app or
// Features, the choice kept in the address as `?by=`. Each event is what was done, its readable
// evidence, linking to the entry it is about or made, and where it came from; its technical
// details, its verb, origin, source, when it happened and was recorded, and its evidence, fold
// away. "The shape" in Brain/docs/event-model.md has an event. The payload is for features and is
// not shown, and nothing here changes an event, since events are append only. An entry's page is
// one level under Activity, /brain/activity/<id>.
import {
	Badge,
	Button,
	EmptyState,
	Tab,
	TabPanel,
	Tabs,
	Timeline,
	TimelineEntry,
} from "@platform/ui";
import { useEffect, useId, useRef, useState } from "react";
import { navigate, usePathname, useSearch } from "../address";
import { AgentBadge } from "../entries/agent-badge";
import styles from "../entries/entries.module.css";
import section from "../entries/section.module.css";
import { writtenWhen } from "../history/when";
import { Link } from "../link";
import { pageAt, sectionAt } from "../sections";
import layout from "./activity.module.css";
import { entryPath } from "./activity-paths";
import { activityPath, type By, byFrom, WHO } from "./by";
import { ItemPage } from "./item-page";
import { type Event, useEvents } from "./queries";
import { Results, SearchRow, useChangeSearch } from "./search";
import { filtersFrom, searching } from "./search-filters";
import { dayHeading, dayKey, entryTime } from "./when";
import { BRAIN_ORIGIN, verbWords } from "./words";

/** Activity, or an entry's page when the address names one under it. */
export function Activity() {
	const pathname = usePathname();
	const here = sectionAt(pathname);
	const id = here && pageAt(here, pathname);
	return id === undefined ? <Overview /> : <ItemPage id={id} />;
}

/** The search, and under it its results while it holds anything, or the
 * events by who. The search row stays as one turns into the other, so
 * typing goes on in its field. */
function Overview() {
	const search = useSearch();
	const filters = filtersFrom(search);
	const active = searching(filters);
	const by = byFrom(search);
	const onChange = useChangeSearch(filters);
	return (
		<div className={section.section}>
			<SearchRow filters={filters} active={active} onChange={onChange} />
			{active ? (
				<Results filters={filters} />
			) : (
				<Tabs
					label="Who"
					value={by}
					onChange={(value) => navigate(activityPath(value as By))}
				>
					{WHO.map((each) => (
						<Tab key={each.value} value={each.value}>
							{each.word}
						</Tab>
					))}
					{WHO.map((each) => (
						<TabPanel key={each.value} value={each.value}>
							{each.value === by ? <Events by={by} /> : null}
						</TabPanel>
					))}
				</Tabs>
			)}
		</div>
	);
}

/** What is empty, by the filter: nothing at all, or nothing from these. */
const NONE: Record<By, { title: string; detail: string }> = {
	any: {
		title: "Nothing recorded yet",
		detail: "What you enter and correct shows here.",
	},
	agent: {
		title: "Nothing came through an agent",
		detail: "What an agent changes for you, in a chat you approve, shows here.",
	},
	owner: {
		title: "Nothing from you in the app yet",
		detail: "What you enter and correct in Memory shows here.",
	},
	feature: {
		title: "Nothing from a feature yet",
		detail: "What the platform's features tell the brain shows here.",
	},
};

/** The events from `by`, by day, with Show earlier while there are more. */
function Events({ by }: { by: By }) {
	const events = useEvents(by);
	const list = useRef<HTMLDivElement>(null);
	// The first event of the page Show earlier last loaded, which takes focus
	// once it is drawn, so the place a keyboard or a screen reader was at
	// moves on to what is new, and the page does not scroll.
	const [landing, setLanding] = useState<string | null>(null);

	useEffect(() => {
		if (landing === null) return;
		list.current
			?.querySelector<HTMLElement>(`[data-event="${landing}"]`)
			?.focus({ preventScroll: true });
	}, [landing]);

	// A page of earlier events that fails keeps what is shown; its error is
	// a toast, as every failed query's is.
	if (events.data === undefined) {
		return events.isError ? (
			<EmptyState
				title="Activity could not be loaded"
				detail="Reload the page to try again."
			/>
		) : (
			<p className={styles.none}>Loading what happened…</p>
		);
	}
	const shown = events.data.pages.flat();
	if (shown.length === 0) {
		return <EmptyState {...NONE[by]} />;
	}

	async function showEarlier() {
		const next = await events.fetchNextPage();
		const first = next.data?.pages.at(-1)?.[0];
		if (first) setLanding(first.id);
	}

	return (
		<div ref={list} className={section.section}>
			{byDay(shown).map((day) => (
				<Day key={day.key} events={day.events} />
			))}
			{events.hasNextPage ? (
				<div className={layout.foot}>
					<Button onClick={showEarlier} disabled={events.isFetchingNextPage}>
						Show earlier
					</Button>
				</div>
			) : null}
		</div>
	);
}

type DayOfEvents = { key: string; events: Event[] };

/** The events, already newest first, cut into runs recorded on one day. */
function byDay(events: Event[]): DayOfEvents[] {
	const days: DayOfEvents[] = [];
	for (const event of events) {
		const key = dayKey(event.recorded_at);
		const last = days.at(-1);
		if (last?.key === key) last.events.push(event);
		else days.push({ key, events: [event] });
	}
	return days;
}

/** One day: its heading, which names its list, and its events. */
function Day({ events }: { events: Event[] }) {
	const heading = useId();
	const [first] = events;
	if (!first) return null;
	return (
		<section className={layout.day} aria-labelledby={heading}>
			<h2 id={heading} className={layout.heading}>
				{dayHeading(first.recorded_at)}
			</h2>
			<Timeline aria-labelledby={heading} className={section.panel}>
				{events.map((event) => (
					<Entry key={event.id} event={event} />
				))}
			</Timeline>
		</section>
	);
}

/** An event: its time; what was done in plain words and its evidence, a
 * link to the entry's page when it is about an entry or made one; where it
 * came from, with its subject as a badge and the Agent badge where it came
 * through an agent key; and its technical details, folded. */
function Entry({ event }: { event: Event }) {
	const subject = event.topic?.name ?? event.entity?.name;
	const item = event.subject_item ?? event.made_item;
	const line = (
		<>
			<span className={layout.verb}>{verbWords(event.verb, event.origin)}</span>{" "}
			<span className={layout.evidence}>{event.evidence}</span>
		</>
	);
	return (
		<TimelineEntry
			data-event={event.id}
			tabIndex={-1}
			className={layout.entry}
			time={entryTime(event)}
			title={
				item ? (
					<Link className={layout.link} href={entryPath(item)}>
						{line}
					</Link>
				) : (
					line
				)
			}
		>
			<p className={layout.detail}>
				<span>{event.origin === BRAIN_ORIGIN ? "Memory" : event.origin}</span>
				{subject ? <Badge>{subject}</Badge> : null}
				<AgentBadge agentKeyId={event.agent_key_id} />
			</p>
			<Details event={event} />
		</TimelineEntry>
	);
}

/** An event's technical details, closed until opened: what the brain
 * stores of it, as "The shape" in Brain/docs/event-model.md names it. */
function Details({ event }: { event: Event }) {
	const facts: [string, string][] = [
		["Verb", event.verb],
		["Origin", event.origin],
		["Source", event.source ?? "None"],
		["Happened", writtenWhen(event.occurred_at, event.occurred_precision)],
		["Recorded", writtenWhen(event.recorded_at, "instant")],
		["Evidence", event.evidence],
	];
	return (
		<details className={layout.details}>
			<summary className={layout.summary}>Technical details</summary>
			<dl className={layout.facts}>
				{facts.map(([name, value]) => (
					<div key={name} className={layout.fact}>
						<dt>{name}</dt>
						<dd>{value}</dd>
					</div>
				))}
			</dl>
		</details>
	);
}
