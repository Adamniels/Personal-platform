// Gives the focus back to the button that opened a secret's form when the form closes. The form is
// taken off the page as soon as it is saved or cancelled, often with the focus still in its
// password field, after Enter there: the field then never loses focus the ordinary way, which is
// the likely reason Safari once kept macOS Secure Input on, and the focus falls to the body. So the
// focus leaves first, to the opener, or to something that stays beside it while the opener is
// hidden, and lands on the opener once it is on the page again.
import {
	type RefObject,
	useCallback,
	useEffect,
	useLayoutEffect,
	useRef,
} from "react";

/** The opener's ref, and `giveBack`, called before the form is closed with
 * what stays on the page while the opener is hidden, if it is. */
export function useFocusBack<T extends HTMLElement = HTMLButtonElement>(): [
	RefObject<T | null>,
	(stay?: HTMLElement | null) => void,
] {
	const opener = useRef<T>(null);
	const pending = useRef(false);
	// What holds the focus until the opener is back.
	const holder = useRef<HTMLElement | null>(null);

	// Once the opener is on the page again. Tried before paint, so what
	// holds the focus in between is not drawn with it, and again after the
	// passive effects: a dialog confirming a remove closes with the form,
	// and keeps the page inert until its own effect closes it.
	const land = () => {
		if (!pending.current) return;
		// Given up once the focus is somewhere else, so a later render never
		// takes it from where the owner put it.
		const at = document.activeElement;
		if (
			at !== null &&
			at !== document.body &&
			at !== holder.current &&
			at.closest("dialog") === null
		) {
			pending.current = false;
			return;
		}
		const to = opener.current;
		if (to === null || !to.isConnected) return;
		to.focus();
		if (document.activeElement === to) pending.current = false;
	};
	useLayoutEffect(land);
	useEffect(land);

	const giveBack = useCallback((stay?: HTMLElement | null) => {
		const to = opener.current;
		holder.current = to?.isConnected ? to : (stay ?? null);
		holder.current?.focus();
		pending.current = true;
	}, []);

	return [opener, giveBack];
}
