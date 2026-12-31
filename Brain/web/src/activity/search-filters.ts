// Activity's search, kept in the address as query parameters, so a reload or a shared link shows
// the same results: `q`, the search words; `retired`, "Include retired", as `retired=1`; `kind`;
// a subject, as `topic`, a slug, or `entity`, a name; and `page`, from 1, left out on the first.
// A value the page does not know reads as the default. The who filter of the events, `by`, is
// kept beside them, so clearing the search shows the events as they were.
import { KINDS, type Kind } from "./words";

export type Subject =
	| { kind: "topic"; slug: string }
	| { kind: "entity"; name: string };

export type Filters = {
	search: string;
	/** Whether retired and replaced entries are found too. */
	retired: boolean;
	kind: Kind | "";
	subject: Subject | null;
	/** From 1. */
	page: number;
};

export const DEFAULTS: Filters = {
	search: "",
	retired: false,
	kind: "",
	subject: null,
	page: 1,
};

export function filtersFrom(search: string): Filters {
	const params = new URLSearchParams(search);
	const kind = params.get("kind");
	const topic = params.get("topic");
	const entity = params.get("entity");
	const page = Number(params.get("page"));
	return {
		search: params.get("q") ?? "",
		retired: params.get("retired") === "1",
		kind: KINDS.some(({ value }) => value === kind) ? (kind as Kind) : "",
		subject: topic
			? { kind: "topic", slug: topic }
			: entity
				? { kind: "entity", name: entity }
				: null,
		page: Number.isInteger(page) && page > 1 ? page : 1,
	};
}

/** Whether the search holds words or a filter, when its results show in
 * place of the events. */
export function searching(filters: Filters): boolean {
	return (
		filters.search.trim() !== "" ||
		filters.retired ||
		filters.kind !== "" ||
		filters.subject !== null
	);
}

/** The query string for the filters, with `by` kept from `current`, ""
 * when there is neither, each in the order the search row shows them. */
export function searchOf(filters: Filters, current = ""): string {
	const params = new URLSearchParams();
	const by = new URLSearchParams(current).get("by");
	if (by !== null) params.set("by", by);
	if (filters.search !== "") params.set("q", filters.search);
	if (filters.retired) params.set("retired", "1");
	if (filters.kind !== "") params.set("kind", filters.kind);
	if (filters.subject?.kind === "topic")
		params.set("topic", filters.subject.slug);
	if (filters.subject?.kind === "entity") {
		params.set("entity", filters.subject.name);
	}
	if (filters.page > 1) params.set("page", String(filters.page));
	const query = params.toString();
	return query === "" ? "" : `?${query}`;
}

/** The Subject select's value for a subject: "topic:<slug>" or
 * "entity:<name>", or "" for any. */
export function subjectValue(subject: Subject | null): string {
	if (subject === null) return "";
	return subject.kind === "topic"
		? `topic:${subject.slug}`
		: `entity:${subject.name}`;
}

export function subjectFrom(value: string): Subject | null {
	if (value.startsWith("topic:"))
		return { kind: "topic", slug: value.slice(6) };
	if (value.startsWith("entity:")) {
		return { kind: "entity", name: value.slice(7) };
	}
	return null;
}
