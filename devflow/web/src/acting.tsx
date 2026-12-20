// Merging and sending back from a page that lists what it acts on, a feature's page and "Waiting
// for you", each followed by src/follow.ts from the press until a read of the page's own data shows
// its result: its own words, such as "Merging…", until the request answers, then "Updating…", every
// merge and send back of the same item locked meanwhile. A refusal is said where it was pressed, as
// an alert, and the page read again unless the refusal already was; after a minute without the
// result, a note there instead, which is no alert. The toast is said once the result shows, and the
// nav bar is asked again then and after a refusal. What is under way and what each said are kept by
// the page, never by the item, since an item on "Waiting for you" goes away when its action
// succeeds, and is drawn anew when it is chosen again. See "Acting from the page" in
// devflow/README.md.
import { useToast } from "@platform/ui";
import { useState } from "react";
import { describe } from "./actions";
import {
	type Following,
	NOT_SHOWN,
	notOffered,
	unknownIfMade,
	useFollow,
} from "./follow";
import { askNavAgain } from "./nav-attention";
import styles from "./waiting.module.css";

/** What sending back says until its request answers. */
export const SENDING_BACK = "Sending back…";

/** What merging says until its request answers. */
export const MERGING = "Merging…";

/** What the last action at a place said: a refusal, an alert, or the note
 * that its result did not show within a minute. */
export type Said = { words: string; alert: boolean };

/** An action from the page. */
export type Act<D> = {
	/** Where on its item it was pressed, such as "merge" or "send-back",
	 * which says its words, its refusal and its note. */
	what: string;
	/** The issue it is on, which a "not offered" refusal names. */
	number: number;
	/** What it says until the request answers. */
	words: string;
	request: () => Promise<void>;
	/** Whether the page's data, as read, shows the result. */
	shows: (data: D) => boolean;
	/** The toast said once it shows. */
	toast: string;
};

export type Acting<D> = {
	/** What is under way on the item `key`, if anything. */
	doing: (key: string) => Following<string> | undefined;
	/** What the last action at `what` on `key` said, until it is pressed
	 * again. */
	said: (key: string, what: string) => Said | null;
	/** Forgets what was said at `what` on `key`. */
	forget: (key: string, what: string) => void;
	/** Starts an action on the item `key`, unless one is under way on it.
	 * Answers, once the request has, whether it succeeded. */
	act: (key: string, action: Act<D>) => Promise<boolean>;
};

/** Acting on the items of a page whose data is `data`, read again by
 * `reload`. */
export function useActing<D>(
	data: D | null | undefined,
	reload: () => Promise<unknown>,
): Acting<D> {
	const follow = useFollow<D, string, string>(data, reload);
	const toast = useToast();
	const [said, setSaid] = useState<ReadonlyMap<string, Said>>(new Map());
	const at = (key: string, what: string) => `${key} ${what}`;
	const say = (place: string, words: Said | null) =>
		setSaid((was) => {
			if (words === null && !was.has(place)) return was;
			const now = new Map(was);
			if (words === null) now.delete(place);
			else now.set(place, words);
			return now;
		});

	return {
		doing: (key) => follow.under.get(key),
		said: (key, what) => said.get(at(key, what)) ?? null,
		forget: (key, what) => say(at(key, what), null),
		act: (key, action) => {
			const place = at(key, action.what);
			if (follow.under.has(key)) return Promise.resolve(false);
			say(place, null);
			return follow.start(key, {
				what: action.what,
				number: action.number,
				words: action.words,
				request: action.request,
				shows: action.shows,
				shown: () => {
					toast.success(action.toast);
					askNavAgain();
				},
				refused: (error) => {
					say(place, { words: describe(error), alert: true });
					askNavAgain();
					// Refused, it may no longer be what the page shows; one the read
					// already decided needs no other.
					if (!notOffered(error, action.number) && !unknownIfMade(error)) {
						void reload();
					}
				},
				notShown: () => {
					say(place, { words: NOT_SHOWN, alert: false });
					askNavAgain();
				},
			});
		},
	};
}

/** What the last action at a place said: a refusal as an alert, in the
 * accent; the note in `--text-2`, which is no alert. */
export function SaidLine({ said }: { said: Said | null }) {
	if (said === null) return null;
	return said.alert ? (
		<p className={styles.refusal} role="alert">
			{said.words}
		</p>
	) : (
		<p className={styles.note}>{said.words}</p>
	);
}

/** How a merge or send back button of an item shows what is under way on
 * it: the one pressed busy with its words, every other locked. */
export function pressed(
	doing: Following<string> | undefined,
	what: string,
): { busy: boolean; busyLabel?: string; locked: boolean } {
	if (doing === undefined) return { busy: false, locked: false };
	return doing.what === what
		? { busy: true, busyLabel: doing.words, locked: false }
		: { busy: false, locked: true };
}
