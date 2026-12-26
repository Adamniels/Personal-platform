// What a test does where the owner would press a row of the menu, and reads the page's path: <platform-nav> sits outside the
// React root, so a test dispatches the event its links do, "platform-nav-go", as design/nav.js
// dispatches it. See useMenuLinks in src/address.ts.
import { act, screen, within } from "@testing-library/react";
import { NAV_GO_EVENT } from "./address";

/** Presses the menu's link to a page, answering whether the page took it,
 * which it does for its own pages, without a reload. */
export function pressMenu(path: string): boolean {
	const event = new CustomEvent(NAV_GO_EVENT, {
		cancelable: true,
		detail: { path },
	});
	act(() => {
		window.dispatchEvent(event);
	});
	return event.defaultPrevented;
}

/** The page's path, "Where you are", each step its words and its address,
 * the current page last with none. */
export function path(): [string, string | null][] {
	const where = screen.getByRole("navigation", { name: "Where you are" });
	return within(where)
		.getAllByRole("listitem")
		.map((item) => {
			const link = item.querySelector("a");
			return [
				(link?.textContent ?? item.textContent ?? "").replace(/^\//, ""),
				link?.getAttribute("href") ?? null,
			];
		});
}
