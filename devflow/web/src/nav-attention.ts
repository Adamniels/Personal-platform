import { useEffect, useRef } from "react";

// Asks the platform's nav bar to ask again whether Dev flow needs the owner, and how many things
// do, so the dot or the number on Dev flow's row follows what he just did rather than what the nav
// remembered. The nav listens for this event on window, forgets what it remembered and asks each
// attention address again. See "The attention endpoint" in High-level/docs/feature-contract.md and
// "Navigation" in High-level/docs/platform-architecture.md.
export const NAV_ATTENTION_EVENT = "platform-nav-attention";

export function askNavAgain(target: EventTarget = window): void {
	target.dispatchEvent(new Event(NAV_ATTENTION_EVENT));
}

/** Asks the nav again whenever what the page counts changes, what waits for the owner or the busy
 * workers, and once when it first has them, so the menu's numbers and the page's never disagree
 * while the page is open. Undefined is not known yet, and asks nothing. */
export function useNavFollows(
	waiting: number | undefined,
	busy: number | undefined,
	target: EventTarget = window,
): void {
	const sent = useRef<string | undefined>(undefined);
	useEffect(() => {
		if (waiting === undefined && busy === undefined) {
			return;
		}
		const now = `${waiting ?? ""}/${busy ?? ""}`;
		if (sent.current === now) {
			return;
		}
		sent.current = now;
		askNavAgain(target);
	}, [waiting, busy, target]);
}
