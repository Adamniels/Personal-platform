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

function open(brain: ReturnType<typeof fakeBrain>, path: string) {
	window.history.pushState(null, "", path);
	render(
		<Providers client={createClient(brain.env)}>
			<App />
		</Providers>,
	);
}

/** The form About you's Add opens, once the page has loaded. */
async function openAdd(brain: ReturnType<typeof fakeBrain>) {
	open(brain, "/brain");
	await screen.findByRole("region", { name: "Values" });
	fireEvent.click(screen.getByRole("button", { name: "Add" }));
	return within(screen.getByRole("form", { name: "Add to memory" }));
}

/** The labels of the fields the form shows, sorted, the kind's radios left
 * out. */
function fields(): string[] {
	const form = screen.getByRole("form", { name: "Add to memory" });
	const controls = form.querySelectorAll<
		HTMLInputElement | HTMLSelectElement | HTMLTextAreaElement
	>("textarea, select, input:not([type=radio])");
	return [...controls]
		.map((field) => field.labels?.[0]?.textContent ?? "")
		.sort();
}

describe("the add form changes with the kind", () => {
	test("About you's Add asks what it is, each kind with its line, About you first", async () => {
		const form = await openAdd(fakeBrain());

		const group = within(form.getByRole("group", { name: "What is it?" }));
		const radios = group.getAllByRole("radio") as HTMLInputElement[];
		expect(
			radios.map((radio) => [
				radio.getAttribute("aria-labelledby") &&
					document.getElementById(radio.getAttribute("aria-labelledby") ?? "")
						?.textContent,
				document.getElementById(radio.getAttribute("aria-describedby") ?? "")
					?.textContent,
			]),
		).toEqual([
			[
				"About you",
				"Who you are, your goals, values, interests, preferences or how you work.",
			],
			[
				"Rule",
				"How agents should work with you. It holds until you retire it.",
			],
			[
				"Going on now",
				"Something true now. You are asked again if nothing supports it for 60 days.",
			],
			["Happened", "Something that happened, with when. It stays true."],
			["Decision", "What you decided and why."],
		]);
		expect(radios.map((radio) => radio.checked)).toEqual([
			true,
			false,
			false,
			false,
			false,
		]);
		// The kind is still to be chosen, so it has the focus.
		expect(document.activeElement).toBe(radios[0]);
	});

	test("a category for About you, nothing more for a rule, a topic for what is going on", async () => {
		const form = await openAdd(fakeBrain());

		expect(fields()).toEqual(["Category", "New entry"]);
		const category = form.getByLabelText("Category") as HTMLSelectElement;
		expect([...category.options].map((option) => option.text)).toEqual([
			"Choose a category",
			"Identity",
			"Goals",
			"Values",
			"Interests",
			"Preferences",
			"How you work",
		]);

		fireEvent.click(form.getByRole("radio", { name: "Rule" }));
		expect(fields()).toEqual(["New rule"]);

		fireEvent.click(form.getByRole("radio", { name: "Going on now" }));
		expect(fields()).toEqual(["Named thing", "Topic", "What is going on"]);
	});

	test("a day for Happened, left empty, and the reasoning for Decision, today by default", async () => {
		const form = await openAdd(fakeBrain());

		fireEvent.click(form.getByRole("radio", { name: "Happened" }));
		expect(form.queryByLabelText("Category")).toBeNull();
		expect(form.getByRole("group", { name: "When it happened" })).toBeTruthy();
		expect((form.getByLabelText("Day") as HTMLInputElement).value).toBe("");
		expect(form.queryByLabelText("Why")).toBeNull();
		expect(form.getByLabelText("What happened")).toBeTruthy();

		fireEvent.click(form.getByRole("radio", { name: "Decision" }));
		expect(form.getByLabelText("What was decided")).toBeTruthy();
		expect(form.getByLabelText("Why")).toBeTruthy();
		expect(form.getByRole("group", { name: "What was rejected" })).toBeTruthy();
		expect(
			form.getByRole("group", { name: "When it was decided" }),
		).toBeTruthy();
		expect((form.getByLabelText("Day") as HTMLInputElement).value).not.toBe("");
	});

	test("what is typed stays when the kind changes, and each kind is checked by its own rule", async () => {
		const brain = fakeBrain();
		const form = await openAdd(brain);

		fireEvent.change(form.getByLabelText("New entry"), {
			target: { value: "Ship small" },
		});
		fireEvent.click(form.getByRole("button", { name: "Save" }));
		expect(form.getByText("Error: Choose a category")).toBeTruthy();

		fireEvent.click(form.getByRole("radio", { name: "Decision" }));
		expect(
			(form.getByLabelText("What was decided") as HTMLTextAreaElement).value,
		).toBe("Ship small");
		fireEvent.click(form.getByRole("button", { name: "Save" }));
		expect(form.getByText("Error: Say why it was decided")).toBeTruthy();
		expect(brain.changes()).toEqual([]);
	});

	test("a rule added on About you is saved as a rule, and the toast goes to Rules", async () => {
		const brain = fakeBrain();
		const form = await openAdd(brain);

		fireEvent.click(form.getByRole("radio", { name: "Rule" }));
		fireEvent.change(form.getByLabelText("New rule"), {
			target: { value: "Answer in English" },
		});
		fireEvent.click(form.getByRole("button", { name: "Save" }));

		const toast = await screen.findByRole("status");
		await waitFor(() =>
			expect(toast.textContent).toContain("Entry saved on Rules"),
		);
		expect(brain.changes()).toEqual([
			{
				method: "POST",
				path: "/brain/api/items",
				body: { kind: "rule", content: "Answer in English" },
			},
		]);
		expect(screen.queryByRole("form", { name: "Add to memory" })).toBeNull();

		fireEvent.click(within(toast).getByRole("button", { name: "Go to Rules" }));
		expect(window.location.pathname).toBe("/brain/rules");
		expect(await screen.findByText("Answer in English")).toBeTruthy();
	});

	test("a category's + Add has About you and the category chosen", async () => {
		const brain = fakeBrain();
		open(brain, "/brain");

		const goals = within(await screen.findByRole("region", { name: "Goals" }));
		fireEvent.click(goals.getByRole("button", { name: "+ Add" }));
		const form = within(goals.getByRole("form", { name: "Add to memory" }));
		expect(
			(form.getByRole("radio", { name: "About you" }) as HTMLInputElement)
				.checked,
		).toBe(true);
		expect((form.getByLabelText("Category") as HTMLSelectElement).value).toBe(
			"goals",
		);
		// The kind is chosen, so the text has the focus.
		expect(document.activeElement).toBe(form.getByLabelText("New entry"));
		fireEvent.change(form.getByLabelText("New entry"), {
			target: { value: "Finish the degree" },
		});
		fireEvent.click(form.getByRole("button", { name: "Save" }));

		expect(await goals.findByText("Finish the degree")).toBeTruthy();
		expect(brain.changes()[0]?.body).toEqual({
			kind: "profile",
			category: "goals",
			content: "Finish the degree",
		});
	});

	test("Rules asks nothing, and History offers what happened and a decision", async () => {
		const brain = fakeBrain();
		open(brain, "/brain/rules");
		fireEvent.click(await screen.findByRole("button", { name: "Add rule" }));
		const rules = within(screen.getByRole("form", { name: "Add to memory" }));
		expect(rules.queryByRole("radio")).toBeNull();
		expect(
			rules.getByText(
				"How agents should work with you. It holds until you retire it.",
			),
		).toBeTruthy();
		cleanup();

		open(brain, "/brain/history");
		fireEvent.click(await screen.findByRole("button", { name: "Add" }));
		const history = within(screen.getByRole("form", { name: "Add to memory" }));
		const radios = history.getAllByRole("radio") as HTMLInputElement[];
		expect(radios.map((radio) => [radio.value, radio.checked])).toEqual([
			["happened", true],
			["decision", false],
		]);
	});
});
