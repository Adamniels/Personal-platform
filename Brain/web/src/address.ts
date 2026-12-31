// The address as the application's state, through the History API: going to a page of the menu
// pushes a new entry, and
// Back and Forward come back as popstate. No router library, since the memory centre has one
// level of addresses. The query string is state too, where a section keeps its filters, as
// Activity's search does.
import { useEffect, useSyncExternalStore } from "react";

const listeners = new Set<() => void>();

function subscribe(listener: () => void) {
	listeners.add(listener);
	window.addEventListener("popstate", listener);
	return () => {
		listeners.delete(listener);
		window.removeEventListener("popstate", listener);
	};
}

/** The current path, re-rendering whoever reads it when it changes. */
export function usePathname(): string {
	return useSyncExternalStore(subscribe, () => window.location.pathname);
}

/** The current query string, "?kind=rule" or "", re-rendering whoever
 * reads it when it changes. */
export function useSearch(): string {
	return useSyncExternalStore(subscribe, () => window.location.search);
}

/** Goes to a path within the application, a query string included where it
 * has one, as a new history entry, or in place of the current one with
 * `replace`, for an address that has moved, so Back does not return to it,
 * or for a filter being typed. */
export function navigate(path: string, { replace = false } = {}): void {
	if (path === window.location.pathname + window.location.search) return;
	if (replace) window.history.replaceState(null, "", path);
	else window.history.pushState(null, "", path);
	for (const listener of listeners) listener();
}

/** The event `<platform-nav>` dispatches on window, cancelable, when one of
 * the menu's links to a page is pressed plainly, with the page's path as
 * `detail.path`. See "Navigation" in High-level/docs/platform-architecture.md. */
export const NAV_GO_EVENT = "platform-nav-go";

/** Opens the menu's links to the application's own pages without a reload:
 * a path `handles` answers true for is taken, the event's default prevented,
 * and gone to with `navigate`; any other is left to the link. `handles` is
 * best a function that does not change, so the listener is added once. */
export function useMenuLinks(handles: (path: string) => boolean): void {
	useEffect(() => {
		const go = (event: Event) => {
			const path = (event as CustomEvent<{ path?: unknown } | null>).detail
				?.path;
			if (typeof path !== "string" || !handles(path)) return;
			event.preventDefault();
			navigate(path);
		};
		window.addEventListener(NAV_GO_EVENT, go);
		return () => window.removeEventListener(NAV_GO_EVENT, go);
	}, [handles]);
}
