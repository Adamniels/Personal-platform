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
import { TOPIC_MENU } from "./topic-page";

afterEach(cleanup);

// jsdom has HTMLDialogElement but neither showModal nor close.
HTMLDialogElement.prototype.showModal ??= function (this: HTMLDialogElement) {
	this.open = true;
};
HTMLDialogElement.prototype.close ??= function (this: HTMLDialogElement) {
	this.open = false;
};

function open(brain: ReturnType<typeof fakeBrain>, path: string) {
	window.history.pushState(null, "", path);
	render(
		<Providers client={createClient(brain.env)}>
			<App />
		</Providers>,
	);
	return within(screen.getByRole("main"));
}

type Scope = ReturnType<typeof open>;

/** The table's body rows, each as its topic, its level's word with how many
 * of its four bars are filled, and its focus. The first cell also holds the
 * line folded for phone, so its link is read. */
async function rowsOf(knowledge: Scope) {
	const table = await knowledge.findByRole("table", { name: "Topics" });
	return within(table)
		.getAllByRole("row")
		.slice(1)
		.map((row) => {
			const [topic, level, focus] = within(row).getAllByRole("cell");
			const bars = level?.querySelector("[data-filled]");
			return [
				topic?.querySelector("a")?.textContent,
				`${level?.textContent} ${bars?.getAttribute("data-filled")}/${bars?.children.length}`,
				focus?.textContent,
			];
		});
}

describe("the levels say what they mean", () => {
	test("a topic's page offers the four levels in their order, each with its line, the one it is at chosen", async () => {
		const brain = fakeBrain();
		brain.topic("Postgres", { level: "working" });
		const page = open(brain, "/brain/knowledge/postgres");

		const group = within(await page.findByRole("group", { name: "How well" }));
		const radios = group.getAllByRole("radio") as HTMLInputElement[];
		const lines = radios.map((radio) => [
			radio.value,
			document.getElementById(radio.getAttribute("aria-describedby") ?? "")
				?.textContent,
			radio.checked,
		]);

		expect(lines).toEqual([
			["shallow", "Knows the words", false],
			["working", "Can use it with help", true],
			["solid", "Can use it alone and explain it", false],
			["deep", "Knows the insides and could teach it", false],
		]);
		expect(radios.map((radio) => radio.labels?.[0]?.textContent)).toEqual([
			"ShallowKnows the words",
			"WorkingCan use it with help",
			"SolidCan use it alone and explain it",
			"DeepKnows the insides and could teach it",
		]);
	});

	test("each row shows its level as four steps beside its word, and its focus as a status label", async () => {
		const brain = fakeBrain();
		brain.topic("Algebra", { level: "shallow", focus: "learning" });
		brain.topic("Bash", { level: "working", focus: "steady" });
		brain.topic("COBOL", { level: "solid", focus: "not_pursuing" });
		brain.topic("Databases", { level: "deep" });
		brain.topic("Elixir");
		const knowledge = open(brain, "/brain/knowledge");

		expect(await rowsOf(knowledge)).toEqual([
			["Algebra", "Shallow 1/4", "Learning"],
			["Bash", "Working 2/4", "Steady"],
			["COBOL", "Solid 3/4", "Not pursuing"],
			["Databases", "Deep 4/4", "Not set"],
			["Elixir", "Not set 0/4", "Not set"],
		]);
		const table = knowledge.getByRole("table", { name: "Topics" });
		expect(
			within(table)
				.getAllByRole("columnheader")
				.map((header) => header.textContent),
		).toEqual(["Topic", "How well", "Focus", "Last set"]);
		// Learning is shown as Running, Steady as Done, Not pursuing as Idle.
		const tones = ["Learning", "Steady", "Not pursuing"].map(
			(word) =>
				within(table)
					.getByText(word, { selector: "span[class*='status']" })
					.className.match(/_(running|done|idle)_/)?.[1],
		);
		expect(tones).toEqual(["running", "done", "idle"]);
	});
});

describe("the table sorts by how well, in the order of the levels, not the alphabet", () => {
	test("shallow, working, solid, deep, then Not set, and back the other way", async () => {
		const brain = fakeBrain();
		brain.topic("Algebra", { level: "working" });
		brain.topic("Bash");
		brain.topic("COBOL", { level: "deep" });
		brain.topic("Databases", { level: "shallow" });
		brain.topic("Elixir", { level: "solid" });
		const knowledge = open(brain, "/brain/knowledge");

		// Sorted by topic at first.
		expect((await rowsOf(knowledge)).map(([name]) => name)).toEqual([
			"Algebra",
			"Bash",
			"COBOL",
			"Databases",
			"Elixir",
		]);
		const levels = async () =>
			(await rowsOf(knowledge)).map(([, level]) => level?.split(" ")[0]);

		fireEvent.click(knowledge.getByRole("button", { name: "How well" }));
		expect(await levels()).toEqual([
			"Shallow",
			"Working",
			"Solid",
			"Deep",
			"Not",
		]);

		fireEvent.click(knowledge.getByRole("button", { name: "How well" }));
		// The other way round; a topic with no level still comes last.
		expect(await levels()).toEqual([
			"Deep",
			"Solid",
			"Working",
			"Shallow",
			"Not",
		]);
	});
});

describe("the focus filter narrows the table", () => {
	test("All, Learning, Steady and Not pursuing, with the search and the count", async () => {
		const brain = fakeBrain();
		brain.topic("Postgres", { focus: "learning" });
		brain.topic("Rust", { focus: "learning" });
		brain.topic("Haskell", { focus: "not_pursuing" });
		brain.topic("Bash", { focus: "steady" });
		brain.topic("Elixir");
		const knowledge = open(brain, "/brain/knowledge");
		const names = async () => (await rowsOf(knowledge)).map(([name]) => name);

		const tabs = within(
			await knowledge.findByRole("tablist", { name: "Focus" }),
		);
		expect(tabs.getAllByRole("tab").map((tab) => tab.textContent)).toEqual([
			"All",
			"Learning",
			"Steady",
			"Not pursuing",
		]);
		expect(await names()).toEqual([
			"Bash",
			"Elixir",
			"Haskell",
			"Postgres",
			"Rust",
		]);

		fireEvent.click(tabs.getByRole("tab", { name: "Learning" }));
		expect(await names()).toEqual(["Postgres", "Rust"]);
		expect(knowledge.getByText("2 topics")).toBeTruthy();

		fireEvent.change(knowledge.getByLabelText("Search topics"), {
			target: { value: "ru" },
		});
		expect(await names()).toEqual(["Rust"]);

		fireEvent.click(tabs.getByRole("tab", { name: "Not pursuing" }));
		expect(await knowledge.findByText("No topics match")).toBeTruthy();
		fireEvent.change(knowledge.getByLabelText("Search topics"), {
			target: { value: "" },
		});
		expect(await names()).toEqual(["Haskell"]);
	});
});

describe("a topic's page sets its level and focus as they are chosen", () => {
	test("each choice sends one change on the topic's slug, and the same one again sends nothing", async () => {
		const brain = fakeBrain();
		brain.topic("Postgres", { level: "working", focus: "learning" });
		const page = open(brain, "/brain/knowledge/postgres");

		const working = (await page.findByRole("radio", {
			name: "Working",
		})) as HTMLInputElement;
		fireEvent.click(working);
		expect(brain.changes()).toEqual([]);

		fireEvent.click(page.getByRole("radio", { name: "Solid" }));
		await waitFor(() =>
			expect(
				(page.getByRole("radio", { name: "Solid" }) as HTMLInputElement)
					.checked,
			).toBe(true),
		);
		await waitFor(() => expect(brain.changes()).toHaveLength(1));
		fireEvent.click(page.getByRole("radio", { name: "Not pursuing" }));
		await waitFor(() => expect(brain.changes()).toHaveLength(2));

		expect(brain.changes()).toEqual([
			{
				method: "POST",
				path: "/brain/api/items",
				body: { kind: "topic_level", topic: "postgres", value: "solid" },
			},
			{
				method: "POST",
				path: "/brain/api/items",
				body: { kind: "topic_focus", topic: "postgres", value: "not_pursuing" },
			},
		]);
	});

	test("a topic with neither has nothing chosen until a value is", async () => {
		const brain = fakeBrain();
		brain.topic("Postgres");
		const page = open(brain, "/brain/knowledge/postgres");

		await page.findByRole("group", { name: "How well" });
		const radios = page.getAllByRole("radio") as HTMLInputElement[];
		expect(radios).toHaveLength(7);
		expect(radios.filter((radio) => radio.checked)).toEqual([]);
	});
});

describe("the topic page retires an unused topic", () => {
	function menuOf(page: Scope) {
		fireEvent.click(page.getByRole("button", { name: TOPIC_MENU }));
		return page.getAllByRole("menuitem").map((item) => item.textContent);
	}

	test("Retire topic only when nothing is about it, asked once, then back to Knowledge", async () => {
		const brain = fakeBrain();
		brain.topic("Postgres", { level: "working" });
		const databases = brain.topic("Databases");
		brain.placeUnder(brain.topic("Indexing"), databases);
		const test1 = brain.topic("test1");

		// A topic something is about offers no Retire topic: a level, or a
		// relation that holds, at either end.
		for (const slug of ["postgres", "databases", "indexing"]) {
			const page = open(brain, `/brain/knowledge/${slug}`);
			await page.findByRole("button", { name: TOPIC_MENU });
			expect(menuOf(page)).not.toContain("Retire topic");
			cleanup();
		}

		const page = open(brain, "/brain/knowledge/test1");
		await page.findByRole("button", { name: TOPIC_MENU });
		expect(menuOf(page)).toEqual(["Place under…", "Same as…", "Retire topic"]);
		fireEvent.click(page.getByRole("menuitem", { name: "Retire topic" }));
		const asked = within(await screen.findByRole("dialog"));
		expect(asked.getByRole("heading", { name: "Retire test1?" })).toBeTruthy();
		expect(
			asked.getByText(
				"Nothing is about it. It comes back if anything names it again.",
			),
		).toBeTruthy();

		// Cancel asks nothing of the brain.
		fireEvent.click(asked.getByRole("button", { name: "Cancel" }));
		await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
		expect(brain.changes()).toEqual([]);

		menuOf(page);
		fireEvent.click(page.getByRole("menuitem", { name: "Retire topic" }));
		fireEvent.click(
			within(await screen.findByRole("dialog")).getByRole("button", {
				name: "Retire",
			}),
		);

		await waitFor(() =>
			expect(window.location.pathname).toBe("/brain/knowledge"),
		);
		const knowledge = within(screen.getByRole("main"));
		expect((await rowsOf(knowledge)).map(([topic]) => topic)).toEqual([
			"Databases",
			"Indexing",
			"Postgres",
		]);
		expect(await screen.findByText("test1 retired")).toBeTruthy();
		expect(brain.changes()).toEqual([
			{
				method: "POST",
				path: `/brain/api/topics/${test1.id}/retire`,
				body: undefined,
			},
		]);
	});
});
