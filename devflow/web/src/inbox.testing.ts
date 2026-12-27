// What the tests of "Needs you" share: opening an item from the list, as the owner does, to see it
// on its own page. Only tests import it.
import { fireEvent, screen, waitFor, within } from "@testing-library/react";

const literal = (text: string) => text.replace(/[.*+?^${}()|[\]\\]/g, "\\$&");

/** The list's queue, once it has drawn. */
export async function queue(): Promise<HTMLElement> {
	return screen.findByRole("navigation", { name: "The queue" });
}

/** The item titled `title` on its own page: when the list shows, its row is
 * pressed, as the owner does; on the item's page already, it is the item.
 * Answers the item's card under the page's header. */
export async function choose(title: string): Promise<HTMLElement> {
	return waitFor(() => {
		const shown = screen.queryByRole("article", { name: title });
		if (shown) return shown;
		const list = screen.queryByRole("navigation", { name: "The queue" });
		const row =
			list &&
			within(list).queryByRole("link", {
				name: new RegExp(`^${literal(title)} `),
			});
		if (row) fireEvent.click(row);
		throw new Error(`No item titled ${title} yet`);
	});
}

/** The tiles of an item's detail, "At a glance", each as its label, its
 * status's word and its mono line, in order. */
export function tiles(detail: HTMLElement): string[][] {
	const list = within(detail).getByRole("list", { name: "At a glance" });
	return within(list)
		.getAllByRole("listitem")
		.map((tile) =>
			Array.from(tile.children).map((part) => part.textContent ?? ""),
		);
}

/** Goes back from an item's page to the list, by the path's first step. */
export async function backToList(): Promise<HTMLElement> {
	const where = await screen.findByRole("navigation", {
		name: "Where you are",
	});
	fireEvent.click(within(where).getByRole("link", { name: "Needs you" }));
	return queue();
}
