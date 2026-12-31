// Choosing from an entry's "⋯" menu, as a test does it: the menu's button,
// then the item.
import { fireEvent, type screen } from "@testing-library/react";
import { ENTRY_MENU } from "../entries/entry-list";

type Scope = Pick<typeof screen, "findByRole" | "getByRole">;

export async function choose(scope: Scope, item: string): Promise<void> {
	fireEvent.click(await scope.findByRole("button", { name: ENTRY_MENU }));
	fireEvent.click(scope.getByRole("menuitem", { name: item }));
}

export { ENTRY_MENU };
