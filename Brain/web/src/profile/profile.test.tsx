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

afterEach(cleanup);

function openAboutYou(brain: ReturnType<typeof fakeBrain>) {
	window.history.pushState(null, "", "/brain");
	render(
		<Providers client={createClient(brain.env)}>
			<App />
		</Providers>,
	);
}

/** A category's row, once the entries have loaded. */
async function category(name: string) {
	return screen.findByRole("region", { name });
}

/** The line under a part's or a category's heading. */
function lineOf(scope: HTMLElement): string | null | undefined {
	return scope.querySelector("p")?.textContent;
}

describe("about you groups the categories", () => {
	test("the parts, the categories in order with their lines, and an empty one", async () => {
		const brain = fakeBrain();
		brain.add("profile", "Honesty over comfort", "values");
		brain.add("profile", "Finish the degree", "goals");
		brain.add("profile", "Say it plainly", "values");
		brain.state("Learning Rust");
		openAboutYou(brain);

		await category("Values");
		const parts = screen.getAllByRole("article");
		expect(
			parts.map((part) => [
				within(part).getByRole("heading", { level: 2 }).textContent,
				lineOf(part),
				within(part)
					.getAllByRole("region")
					.map((row) => [
						within(row).getByRole("heading", { level: 3 }).textContent,
						lineOf(row),
					]),
			]),
		).toEqual([
			[
				"Right now",
				"What is true at the moment, and may change.",
				[
					[
						"Going on now",
						"True now. You are asked again if nothing supports it for 60 days.",
					],
				],
			],
			[
				"Who you are",
				"What stays true for a long time. Agents weigh their advice against it.",
				[
					["Identity", "Facts about you that rarely change."],
					["Goals", "Where you are heading."],
					["Values", "What you choose when two good things pull apart."],
					["Interests", "What you like to spend time on."],
				],
			],
			[
				"How to work with you",
				"How you want things made, and how you work. Your rules are the firm part.",
				[
					["Preferences", "How you want things written and built."],
					["How you work", "How you plan, build and learn."],
				],
			],
		]);
		const rules = within(parts[2] as HTMLElement).getByRole("link", {
			name: "Your rules",
		});
		expect(rules.getAttribute("href")).toBe("/brain/rules");

		const values = within(await category("Values"));
		expect(
			values.getAllByRole("listitem").map((item) => item.textContent),
		).toEqual([
			expect.stringContaining("Honesty over comfort"),
			expect.stringContaining("Say it plainly"),
		]);
		expect(
			within(await category("Goals")).getByText("Finish the degree"),
		).toBeTruthy();
		expect(
			within(await category("Going on now")).getByText("Learning Rust"),
		).toBeTruthy();
		for (const empty of [
			"Identity",
			"Interests",
			"Preferences",
			"How you work",
		]) {
			const row = within(await category(empty));
			expect(row.getByText("Nothing here yet.")).toBeTruthy();
			expect(row.queryAllByRole("listitem")).toEqual([]);
		}
	});

	test("under the header, a link to each category with its count jumps to it", async () => {
		const brain = fakeBrain();
		brain.add("profile", "Honesty over comfort", "values");
		brain.add("profile", "Say it plainly", "values");
		openAboutYou(brain);

		await category("Values");
		const links = within(
			screen.getByRole("navigation", { name: "Categories" }),
		).getAllByRole("link");
		expect(links.map((link) => link.textContent)).toEqual([
			"Going on now 0",
			"Identity 0",
			"Goals 0",
			"Values 2",
			"Interests 0",
			"Preferences 0",
			"How you work 0",
		]);
		const values = links[3] as HTMLElement;
		const target = values.getAttribute("href")?.slice(1) ?? "";
		expect(document.getElementById(target)).toBe(await category("Values"));
	});

	test("the page's Add asks for a category, How you work among them", async () => {
		const brain = fakeBrain();
		openAboutYou(brain);
		await category("Values");

		fireEvent.click(screen.getByRole("button", { name: "Add" }));
		const form = within(screen.getByRole("form", { name: "Add to memory" }));
		const select = form.getByLabelText("Category") as HTMLSelectElement;
		expect([...select.options].map((option) => option.text)).toEqual([
			"Choose a category",
			"Identity",
			"Goals",
			"Values",
			"Interests",
			"Preferences",
			"How you work",
		]);
	});

	test("an edited entry keeps its place, and a retired one is not listed", async () => {
		const brain = fakeBrain();
		const first = brain.add("profile", "Honesty over comfort", "values");
		brain.add("profile", "Say it plainly", "values");
		const gone = brain.add("profile", "Move fast", "values");
		brain.edit(first, "Honesty, kindly");
		gone.status = "inactive";
		gone.inactive_reason = "retired";
		openAboutYou(brain);

		const values = within(await category("Values"));
		await waitFor(() =>
			expect(
				values.getAllByRole("listitem").map((item) => item.textContent),
			).toEqual([
				expect.stringContaining("Honesty, kindly"),
				expect.stringContaining("Say it plainly"),
			]),
		);
	});
});

describe("adding needs text, and reports the server's refusal", () => {
	test("an empty entry cannot be submitted", async () => {
		const brain = fakeBrain();
		openAboutYou(brain);

		const values = within(await category("Values"));
		fireEvent.click(values.getByRole("button", { name: "+ Add" }));
		fireEvent.change(values.getByLabelText("New entry"), {
			target: { value: "   " },
		});
		fireEvent.click(values.getByRole("button", { name: "Save" }));

		const field = values.getByLabelText("New entry");
		expect(field.getAttribute("aria-invalid")).toBe("true");
		expect(values.getByText("Error: Write the entry first")).toBeTruthy();
		expect(brain.changes()).toEqual([]);
	});

	test("a 422 shows its message on the field", async () => {
		const brain = fakeBrain();
		brain.refuseNext(422, "Content is longer than 4000 characters");
		openAboutYou(brain);

		const values = within(await category("Values"));
		fireEvent.click(values.getByRole("button", { name: "+ Add" }));
		fireEvent.change(values.getByLabelText("New entry"), {
			target: { value: "Too long, as the server sees it" },
		});
		fireEvent.click(values.getByRole("button", { name: "Save" }));

		expect(
			await values.findByText("Error: Content is longer than 4000 characters"),
		).toBeTruthy();
		expect(
			values.getByLabelText("New entry").getAttribute("aria-invalid"),
		).toBe("true");
		// On the field, and not a second time as a toast.
		expect(screen.queryByRole("alert")).toBeNull();
		expect(brain.changes()).toEqual([
			{
				method: "POST",
				path: "/brain/api/items",
				body: {
					kind: "profile",
					category: "values",
					content: "Too long, as the server sees it",
				},
			},
		]);
	});

	test("an entry added from the section's button asks for its category first", async () => {
		const brain = fakeBrain();
		openAboutYou(brain);
		await category("Values");

		fireEvent.click(screen.getByRole("button", { name: "Add" }));
		const form = within(screen.getByRole("form", { name: "Add to memory" }));
		fireEvent.change(form.getByLabelText("New entry"), {
			target: { value: "Rust and systems" },
		});
		fireEvent.click(form.getByRole("button", { name: "Save" }));
		expect(form.getByText("Error: Choose a category")).toBeTruthy();
		expect(brain.changes()).toEqual([]);

		fireEvent.change(form.getByLabelText("Category"), {
			target: { value: "interests" },
		});
		fireEvent.click(form.getByRole("button", { name: "Save" }));

		expect(
			await within(await category("Interests")).findByText("Rust and systems"),
		).toBeTruthy();
		expect((await screen.findByRole("status")).textContent).toContain(
			"Entry saved",
		);
	});
});

describe("editing shows the current text, and saving nothing new is not sent", () => {
	test("the text area holds the entry's text", async () => {
		const brain = fakeBrain();
		brain.add("profile", "Honesty over comfort", "values");
		openAboutYou(brain);

		const values = within(await category("Values"));
		fireEvent.click(await values.findByRole("button", { name: "Edit" }));

		const field = values.getByLabelText("Entry") as HTMLTextAreaElement;
		expect(field.value).toBe("Honesty over comfort");
	});

	test("saving the same text sends nothing and closes the editor", async () => {
		const brain = fakeBrain();
		brain.add("profile", "Honesty over comfort", "values");
		openAboutYou(brain);

		const values = within(await category("Values"));
		fireEvent.click(await values.findByRole("button", { name: "Edit" }));
		fireEvent.change(values.getByLabelText("Entry"), {
			target: { value: "  Honesty over comfort " },
		});
		fireEvent.click(values.getByRole("button", { name: "Save" }));

		await waitFor(() => expect(values.queryByLabelText("Entry")).toBeNull());
		expect(values.getByText("Honesty over comfort")).toBeTruthy();
		expect(brain.changes()).toEqual([]);
	});

	test("a changed text is sent as an edit of that entry", async () => {
		const brain = fakeBrain();
		const entry = brain.add("profile", "Honesty over comfort", "values");
		openAboutYou(brain);

		const values = within(await category("Values"));
		fireEvent.click(await values.findByRole("button", { name: "Edit" }));
		fireEvent.change(values.getByLabelText("Entry"), {
			target: { value: "Honesty, kindly" },
		});
		fireEvent.click(values.getByRole("button", { name: "Save" }));

		expect(await values.findByText("Honesty, kindly")).toBeTruthy();
		expect(brain.changes()).toEqual([
			{
				method: "POST",
				path: `/brain/api/items/${entry.id}/edit`,
				body: { kind: "profile", content: "Honesty, kindly" },
			},
		]);
	});
});

describe("an entry's earlier versions", () => {
	test("only an edited entry offers them, oldest first, each with its date", async () => {
		const brain = fakeBrain();
		const first = brain.add("profile", "Honesty over comfort", "values");
		const second = brain.edit(first, "Honesty, kindly");
		brain.edit(second, "Honesty, said kindly");
		brain.add("profile", "Say it plainly", "values");
		openAboutYou(brain);

		const values = within(await category("Values"));
		const [edited, plain] = values.getAllByRole("listitem");
		expect(
			within(plain as HTMLElement).queryByRole("button", {
				name: "Earlier versions",
			}),
		).toBeNull();
		const open = within(edited as HTMLElement).getByRole("button", {
			name: "Earlier versions",
		});
		expect(open.getAttribute("aria-expanded")).toBe("false");

		fireEvent.click(open);

		const list = within(
			await values.findByRole("list", { name: "Earlier versions" }),
		);
		const versions = list.getAllByRole("listitem");
		expect(
			versions.map((version) => version.querySelector("p")?.textContent),
		).toEqual(["Honesty over comfort", "Honesty, kindly"]);
		const date = versions[0]?.querySelector("time");
		expect(date?.getAttribute("datetime")).toBe(first.created_at);
		expect(date?.textContent).toMatch(
			/^\d{1,2} [A-Z][a-z]{2,3} 2026, \d{2}:\d{2}$/,
		);
		expect(open.getAttribute("aria-expanded")).toBe("true");
	});
});

describe("after correcting, focus is back on the entry", () => {
	test("on its Edit button, after Save and after Cancel", async () => {
		const brain = fakeBrain();
		brain.add("profile", "Honesty over comfort", "values");
		openAboutYou(brain);

		const values = within(await category("Values"));
		fireEvent.click(await values.findByRole("button", { name: "Edit" }));
		fireEvent.click(values.getByRole("button", { name: "Cancel" }));
		expect(document.activeElement).toBe(
			values.getByRole("button", { name: "Edit" }),
		);

		fireEvent.click(values.getByRole("button", { name: "Edit" }));
		fireEvent.change(values.getByLabelText("Entry"), {
			target: { value: "Honesty, kindly" },
		});
		fireEvent.click(values.getByRole("button", { name: "Save" }));

		await values.findByText("Honesty, kindly");
		await waitFor(() =>
			expect(document.activeElement).toBe(
				values.getByRole("button", { name: "Edit" }),
			),
		);
	});
});
