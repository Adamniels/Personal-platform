// What Activity reads: the events, GET /events, newest recorded first, fifty at a time, as
// "Events" in Brain/README.md has it, filtered by who made them; and the count About you shows of
// what came through an agent lately. Each next page starts after the last event shown, by its
// recorded time and its id, since events recorded together share a time. Both sit under ITEMS, so
// every change to an item, each of which records an event, refreshes them.
import { useInfiniteQuery, useQuery } from "@tanstack/react-query";
import type { components } from "../api/schema";
import { ITEMS } from "../entries/entries";
import { useClient } from "../providers";
import type { By } from "./by";

export type Event = components["schemas"]["Event"];

/** A page of events, the brain's default. */
export const PAGE = 50;

/** The most events the brain answers at once, past which About you's count
 * says "200+". */
export const PAGE_MAX = 200;

/** Where a page starts: after this event, or at the newest. */
type Place = { before: string; before_id: string } | null;

/** The events from `by`, a page of fifty at a time, the newest first; the
 * next page is there to fetch while the last one came back full. */
export function useEvents(by: By = "any") {
	const client = useClient();
	return useInfiniteQuery({
		queryKey: [...ITEMS, "events", by],
		queryFn: ({ pageParam }) =>
			client.get("/events", {
				query: { ...(pageParam ?? {}), by, limit: PAGE },
			}),
		initialPageParam: null as Place,
		getNextPageParam: (last): Place | undefined => {
			const oldest = last.at(-1);
			if (last.length < PAGE || !oldest) return undefined;
			return { before: oldest.recorded_at, before_id: oldest.id };
		},
	});
}

/** How many days back About you counts what came through an agent. */
export const AGENT_DAYS = 7;

/** The verb the brain records against the old version when an entry is
 * corrected or a decision replaced. The new version records its own event,
 * `asserted` or `decided`, so counting both would make one change two. */
const SUPERSEDED = "edited";

/** The changes that came through an agent key in the last seven days, up
 * to the brain's page limit: `count`, and `more` when the page came back
 * full, so there may be more than that. A correction is one change, though
 * it records two events. The time is taken when the query runs, so a
 * refetch counts from then. */
export function useThroughAgents() {
	const client = useClient();
	return useQuery({
		queryKey: [...ITEMS, "events", "agent", "lately"],
		queryFn: async () => {
			const since = new Date(Date.now() - AGENT_DAYS * 24 * 60 * 60 * 1000);
			const found = await client.get("/events", {
				query: { by: "agent", since: since.toISOString(), limit: PAGE_MAX },
			});
			const changes = found.filter(({ verb }) => verb !== SUPERSEDED);
			return { count: changes.length, more: found.length >= PAGE_MAX };
		},
	});
}
