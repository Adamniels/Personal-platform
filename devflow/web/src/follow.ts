// Following an action from the press until a read shows its result, the one way every page of Dev
// flow that acts does it. An action goes through two steps: its own words, such as "Merging…",
// from the press until the request answers, then "Updating…" until a read of the page's data
// shows what was asked for. Meanwhile it is under way, so the page offers it nothing: a second
// start of the same key posts nothing. From a successful answer the page's data is read again
// every READ_EVERY_MS, one read at a time and only while the page is visible, for at most
// SHOWN_WITHIN_MS; then it ends with a note, which is not an error, since GitHub did what was
// asked. A refusal that leaves it open whether the change was made, "GitHub did not answer", or
// one that says the action is no longer offered, reads the data again first, and a read that
// already shows the result counts as success. See "Acting from the page" in devflow/README.md.
import { useEffect, useLayoutEffect, useRef, useState } from "react";
import { ApiError } from "./api/client";

/** How long, after the request answered success, the page waits for a read
 * showing the result before it gives up with a note. */
export const SHOWN_WITHIN_MS = 60_000;

/** How often the page's data is read again while an action waits to show. */
export const READ_EVERY_MS = 1_000;

/** What an action says from a successful answer until a read shows it. */
export const UPDATING = "Updating…";

/** The note an action ends with when no read showed it within a minute. */
export const NOT_SHOWN =
	"Done on GitHub, but not shown here yet. Read the page again.";

/** Whether a refusal says the data, as Dev flow stored it, no longer offers
 * the action on #number: a read decides whether it was already done. */
export const notOffered = (error: unknown, number: number): boolean =>
	error instanceof ApiError &&
	error.problem.status === 409 &&
	error.problem.title === `This is not offered for #${number}`;

/** Whether a refusal leaves it unknown whether the change was made. */
export const unknownIfMade = (error: unknown): boolean =>
	error instanceof ApiError && error.problem.status === 503;

/** An action to follow, and what the page does at each of its ends. */
export type Action<D, T> = {
	/** What it is, which the page reads back while it is under way. */
	what: T;
	/** The issue a "not offered" refusal names; the key when the key is a
	 * number. */
	number?: number;
	/** What it says from the press until the request answers. */
	words: string;
	/** What it says from then until a read shows it; UPDATING unless given. */
	updating?: string;
	/** Asks for it. */
	request: () => Promise<void>;
	/** Whether the data, as read, shows the result. */
	shows: (data: D) => boolean;
	/** Once a read shows the result. */
	shown?: () => void;
	/** Once it is refused, and for a refusal a read decides, once that read
	 * does not show the result. */
	refused?: (error: unknown) => void;
	/** Once SHOWN_WITHIN_MS has passed since it answered without a read
	 * showing it. */
	notShown?: () => void;
};

/** What an action is followed by: an issue's number on the board; a word
 * naming the item where numbers of several kinds or projects meet. */
export type Key = number | string;

/** An action under way, as the page draws it. */
export type Following<T> = {
	what: T;
	/** `sent` until the request answers; `answered` once it answered success,
	 * until a read shows it; `checking` once refused in a way the next read
	 * decides. */
	phase: "sent" | "answered" | "checking";
	/** What it says now. */
	words: string;
};

type Entry<D, T> = {
	action: Action<D, T>;
	phase: Following<T>["phase"];
	error?: unknown;
	/** Answers the start's promise once the read after a refusal decided. */
	settle?: (succeeded: boolean) => void;
};

export type Follow<D, T, K extends Key = number> = {
	/** Every action under way, by its key. */
	under: ReadonlyMap<K, Following<T>>;
	/** Starts an action on `key`, unless one is under way on it, when it
	 * posts nothing and answers false. Answers, once the request has, whether
	 * it succeeded: true for a success, or a refusal the read after it found
	 * already done; false for a refusal. Its result shows later. */
	start: (key: K, action: Action<D, T>) => Promise<boolean>;
};

/** Follows actions on the page whose data is `data`, read again by
 * `reload`. Each read that changes `data` ends what it shows, before the page
 * is drawn, so nothing flickers back to its old place in between. */
export function useFollow<D, T, K extends Key = number>(
	data: D | null | undefined,
	reload: () => Promise<unknown>,
): Follow<D, T, K> {
	// Kept in a ref as well as in state, so a start or an end is seen at once
	// by the next one, before React draws again.
	const entries = useRef(new Map<K, Entry<D, T>>());
	const [, setDrawn] = useState(entries.current);
	const put = (key: K, next: Entry<D, T> | null) => {
		const now = new Map(entries.current);
		if (next === null) now.delete(key);
		else now.set(key, next);
		entries.current = now;
		setDrawn(now);
	};

	const reading = useRef(reload);
	reading.current = reload;
	// The minute each answered action waits, by key; the next read's timer;
	// whether a read is under way; whether the page is still there.
	const waits = useRef(new Map<K, ReturnType<typeof setTimeout>>());
	const next = useRef<ReturnType<typeof setTimeout> | undefined>(undefined);
	const busyReading = useRef(false);
	const alive = useRef(true);
	useEffect(() => {
		alive.current = true;
		const each = waits.current;
		return () => {
			alive.current = false;
			for (const wait of each.values()) clearTimeout(wait);
			each.clear();
			clearTimeout(next.current);
		};
	}, []);

	const waiting = () =>
		[...entries.current.values()].some((each) => each.phase === "answered");

	/** Reads the data again now, then every READ_EVERY_MS after each read
	 * ends while an action waits to show; never two at once. A read is
	 * skipped, not the timer, while the page is hidden. */
	async function read() {
		next.current = undefined;
		if (!alive.current || !waiting()) return;
		busyReading.current = true;
		try {
			if (!document.hidden) await reading.current();
		} catch {
			// A read that fails is tried again at the next.
		} finally {
			busyReading.current = false;
		}
		if (alive.current && waiting()) {
			next.current = setTimeout(read, READ_EVERY_MS);
		}
	}
	/** A read at once, after an answer, unless one is under way. */
	function readNow() {
		if (busyReading.current) return;
		clearTimeout(next.current);
		void read();
	}

	const end = (key: K) => {
		put(key, null);
		clearTimeout(waits.current.get(key));
		waits.current.delete(key);
	};

	async function start(key: K, action: Action<D, T>): Promise<boolean> {
		if (entries.current.has(key)) return false;
		const named = action.number ?? (typeof key === "number" ? key : undefined);
		put(key, { action, phase: "sent" });
		try {
			await action.request();
		} catch (error) {
			if (
				(named !== undefined && notOffered(error, named)) ||
				unknownIfMade(error)
			) {
				try {
					await reading.current();
				} catch {
					// The data as it was decides.
				}
				if (!alive.current) return false;
				return new Promise<boolean>((settle) =>
					put(key, { action, phase: "checking", error, settle }),
				);
			}
			put(key, null);
			action.refused?.(error);
			return false;
		}
		if (!alive.current) return true;
		put(key, { action, phase: "answered" });
		clearTimeout(waits.current.get(key));
		waits.current.set(
			key,
			setTimeout(() => {
				waits.current.delete(key);
				if (entries.current.get(key)?.phase !== "answered") return;
				put(key, null);
				action.notShown?.();
			}, SHOWN_WITHIN_MS),
		);
		readNow();
		return true;
	}

	// Each read ends what it shows: an answered action once the data shows
	// its result, and a refused one at the read after it, as a success when
	// that read shows the result.
	useLayoutEffect(() => {
		if (data === null || data === undefined) return;
		for (const [key, each] of entries.current) {
			if (each.phase === "sent") continue;
			const done = each.action.shows(data);
			if (each.phase === "answered" && !done) continue;
			end(key);
			if (done) each.action.shown?.();
			else each.action.refused?.(each.error);
			each.settle?.(done);
		}
	});

	const under = new Map<K, Following<T>>();
	for (const [key, each] of entries.current) {
		under.set(key, {
			what: each.action.what,
			phase: each.phase,
			words:
				each.phase === "sent"
					? each.action.words
					: (each.action.updating ?? UPDATING),
		});
	}
	return { under, start };
}
