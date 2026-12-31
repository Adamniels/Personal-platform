import {
	cleanup,
	fireEvent,
	render,
	screen,
	waitFor,
	within,
} from "@testing-library/react";
import { afterEach, describe, expect, test } from "vitest";
import { createClient } from "../api/client";
import { App } from "../app";
import { Providers } from "../providers";
import { fakeBrain } from "../test/fake-brain";
import { choose, ENTRY_MENU } from "../test/menu";

afterEach(cleanup);

// jsdom has HTMLDialogElement but neither showModal nor close.
HTMLDialogElement.prototype.showModal ??= function (this: HTMLDialogElement) {
	this.open = true;
};
HTMLDialogElement.prototype.close ??= function (this: HTMLDialogElement) {
	this.open = false;
};

const KEY = "0b6f3c1e-8a3d-4f1b-9a51-2d7c9e4f6a10";

function open(brain: ReturnType<typeof fakeBrain>, path: string) {
	window.history.pushState(null, "", path);
	render(
		<Providers client={createClient(brain.env)}>
			<App />
		</Providers>,
	);
}

async function row(text: string): Promise<HTMLElement> {
	const found = await screen.findByText(text);
	const item = found.closest("li");
	if (!item) throw new Error(`No entry holds ${text}`);
	return item;
}

describe("an entry's actions are in its menu", () => {
	test("a rule's menu offers Edit and Retire, and no button of its own", async () => {
		const brain = fakeBrain();
		brain.add("rule", "Answer in English");
		open(brain, "/brain/rules");

		const rule = within(await row("Answer in English"));
		expect(
			rule
				.getAllByRole("button")
				.map((button) => button.getAttribute("aria-label")),
		).toEqual([ENTRY_MENU]);
		fireEvent.click(rule.getByRole("button", { name: ENTRY_MENU }));
		expect(
			rule.getAllByRole("menuitem").map((item) => item.textContent),
		).toEqual(["Edit", "Retire"]);
	});

	test("Retire asks first, and the entry goes", async () => {
		const brain = fakeBrain();
		const rule = brain.add("rule", "Answer in English");
		open(brain, "/brain/rules");

		await choose(within(await row("Answer in English")), "Retire");
		const dialog = within(
			screen.getByRole("dialog", { name: "Retire this entry?" }),
		);
		fireEvent.click(dialog.getByRole("button", { name: "Retire entry" }));

		await waitFor(() =>
			expect(screen.queryByText("Answer in English")).toBeNull(),
		);
		expect(brain.changes()).toEqual([
			{
				method: "POST",
				path: `/brain/api/items/${rule.id}/retire`,
				body: undefined,
			},
		]);
	});

	test("a History entry's menu holds Retire, which a record and a decision take", async () => {
		const brain = fakeBrain();
		const read = brain.happened(
			"Read the book",
			"2026-03-01T00:00:00Z",
			"month",
		);
		open(brain, "/brain/history");

		const entry = within(await row("Read the book"));
		fireEvent.click(entry.getByRole("button", { name: ENTRY_MENU }));
		expect(
			entry.getAllByRole("menuitem").map((item) => item.textContent),
		).toEqual(["Retire"]);
		fireEvent.click(entry.getByRole("menuitem", { name: "Retire" }));
		fireEvent.click(
			within(
				screen.getByRole("dialog", { name: "Retire this entry?" }),
			).getByRole("button", { name: "Retire entry" }),
		);

		await waitFor(() => expect(screen.queryByText("Read the book")).toBeNull());
		expect(brain.changes()[0]?.path).toBe(`/brain/api/items/${read.id}/retire`);
	});
});

describe("what came through an agent is marked", () => {
	test("the badge says Agent, and in full on hover and to a screen reader", async () => {
		const brain = fakeBrain();
		brain.add("profile", "Honesty over comfort", "values").agent_key_id = KEY;
		brain.add("profile", "Say it plainly", "values");
		brain.add("rule", "Answer in English").agent_key_id = KEY;
		brain.happened(
			"Read the book",
			"2026-03-01T00:00:00Z",
			"month",
		).agent_key_id = KEY;
		brain.happened("Started the MSc", "2025-09-01T00:00:00Z", "month");
		open(brain, "/brain");

		const agent = within(await row("Honesty over comfort"));
		const badge = agent.getByTitle("Came through an agent key");
		expect(badge.textContent).toBe("AgentCame through an agent key");
		expect(within(badge).getByText("Agent").getAttribute("aria-hidden")).toBe(
			"true",
		);
		expect(within(badge).getByText("Came through an agent key")).toBeTruthy();
		expect(
			within(await row("Say it plainly")).queryByTitle(
				"Came through an agent key",
			),
		).toBeNull();
		cleanup();

		open(brain, "/brain/rules");
		expect(
			within(await row("Answer in English")).getByTitle(
				"Came through an agent key",
			),
		).toBeTruthy();
		cleanup();

		open(brain, "/brain/history");
		expect(
			within(await row("Read the book")).getByTitle(
				"Came through an agent key",
			),
		).toBeTruthy();
		expect(
			within(await row("Started the MSc")).queryByTitle(
				"Came through an agent key",
			),
		).toBeNull();
	});
});
