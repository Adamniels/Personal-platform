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

function open(brain: ReturnType<typeof fakeBrain>, address: string) {
	window.history.pushState(null, "", address);
	render(
		<Providers client={createClient(brain.env)}>
			<App />
		</Providers>,
	);
	return within(screen.getByRole("main"));
}

/** The results the search shows, by the text of each one's link. */
async function entriesOf(activity: ReturnType<typeof open>) {
	const list = await activity.findByRole("list", { name: "Results" });
	return within(list)
		.getAllByRole("listitem")
		.map((result) => result.querySelector("a")?.textContent);
}

/** Some of every kind and state: two rules, one retired, a profile entry
 * corrected once, and a state about Rust. */
function stocked() {
	const brain = fakeBrain();
	brain.topic("Rust");
	brain.add("rule", "Answer in English");
	const retired = brain.add("rule", "Keep answers short");
	retired.status = "inactive";
	retired.inactive_reason = "retired";
	const first = brain.add("profile", "Honesty over comfort", "values");
	first.status = "inactive";
	first.inactive_reason = "superseded";
	const corrected = brain.add("profile", "Honesty, said kindly", "values");
	corrected.lineage_id = first.lineage_id;
	brain.state("Learning Rust", { topics: ["rust"] });
	return brain;
}

describe("the search keeps its filters in the address", () => {
	test("a shared link shows the same results", async () => {
		const brain = stocked();
		const activity = open(brain, "/brain/activity?retired=1&kind=rule");

		expect(await entriesOf(activity)).toEqual([
			"Keep answers short",
			"Answer in English",
		]);
		expect(activity.getByLabelText("Kind")).toHaveProperty("value", "rule");
		expect(
			activity.getByRole("switch", { name: "Include retired" }),
		).toHaveProperty("checked", true);
		// In place of the events, with a count.
		expect(activity.queryByRole("tablist", { name: "Who" })).toBeNull();
		expect(activity.getByText("2 entries")).toBeTruthy();
	});

	test("changing a filter changes the address, a reload keeps it, and clearing it shows the events", async () => {
		const brain = stocked();
		brain.recorded('Entered by hand as rule: "Answer in English"');
		let activity = open(brain, "/brain/activity?by=owner");
		expect(await activity.findByRole("tablist", { name: "Who" })).toBeTruthy();
		expect(activity.queryByRole("list", { name: "Results" })).toBeNull();

		fireEvent.click(activity.getByRole("switch", { name: "Include retired" }));
		expect(window.location.search).toBe("?by=owner&retired=1");
		expect(await entriesOf(activity)).toHaveLength(5);

		fireEvent.change(activity.getByLabelText("Subject"), {
			target: { value: "topic:rust" },
		});
		expect(new URLSearchParams(window.location.search).get("topic")).toBe(
			"rust",
		);
		expect(await entriesOf(activity)).toEqual(["Learning Rust"]);

		cleanup();
		activity = open(brain, window.location.pathname + window.location.search);
		expect(await entriesOf(activity)).toEqual(["Learning Rust"]);
		// Once the topics have loaded, the select names it.
		await waitFor(() =>
			expect(activity.getByLabelText("Subject")).toHaveProperty(
				"value",
				"topic:rust",
			),
		);

		// Clearing it keeps who the events are from, and shows them again.
		fireEvent.click(activity.getByRole("button", { name: "Clear" }));
		expect(window.location.search).toBe("?by=owner");
		expect(await activity.findByRole("tablist", { name: "Who" })).toBeTruthy();
		expect(activity.queryByRole("list", { name: "Results" })).toBeNull();
	});

	test("without Include retired, only what is current is found", async () => {
		const brain = stocked();
		const activity = open(brain, "/brain/activity?kind=profile");

		expect(await entriesOf(activity)).toEqual(["Honesty, said kindly"]);
		fireEvent.click(activity.getByRole("switch", { name: "Include retired" }));
		expect(await entriesOf(activity)).toEqual([
			"Honesty, said kindly",
			"Honesty over comfort",
		]);
	});

	test("the page of results is in the address, fifty to a page", async () => {
		const brain = fakeBrain();
		for (let n = 1; n <= 51; n += 1) brain.add("rule", `Rule ${n}`);
		const activity = open(brain, "/brain/activity?kind=rule&page=2");

		// Newest support first: the oldest rule is alone on page two.
		expect(await entriesOf(activity)).toEqual(["Rule 1"]);
		expect(activity.getByText("Rows 51 to 51 of 51")).toBeTruthy();

		fireEvent.click(activity.getByRole("button", { name: "Previous" }));
		expect(window.location.search).toBe("?kind=rule");
		expect(await entriesOf(activity)).toHaveLength(50);
	});

	test("an entry's link and its path back keep the search", async () => {
		const brain = stocked();
		const activity = open(brain, "/brain/activity?kind=rule");

		await entriesOf(activity);
		const link = activity.getByRole("link", { name: "Answer in English" });
		expect(link.getAttribute("href")).toMatch(
			/^\/brain\/activity\/[0-9a-f-]+\?kind=rule$/,
		);

		fireEvent.click(link);
		const page = within(screen.getByRole("main"));
		const crumb = await page.findByRole("link", { name: "Activity" });
		expect(crumb.getAttribute("href")).toBe("/brain/activity?kind=rule");
	});
});

describe("each result", () => {
	test("says its kind, where it belongs, how it stands, and whether it came through an agent", async () => {
		const brain = stocked();
		const through = brain.add("rule", "Be concise");
		through.agent_key_id = "0190a8f0-0000-7000-8000-00000000a6e1";
		const activity = open(brain, "/brain/activity?retired=1");

		const list = await activity.findByRole("list", { name: "Results" });
		const result = (text: string) => {
			const found = within(list)
				.getByRole("link", { name: text })
				.closest("li");
			if (!found) throw new Error(`no result holds ${text}`);
			return found.querySelector("p")?.textContent;
		};
		expect(result("Honesty, said kindly")).toBe("About youAbout you · Values");
		expect(result("Honesty over comfort")).toBe(
			"About youAbout you · ValuesReplaced",
		);
		expect(result("Keep answers short")).toBe("RuleRulesRetired");
		expect(result("Learning Rust")).toBe(
			"Going on nowAbout you · Going on now",
		);
		expect(result("Be concise")).toBe(
			"RuleRulesAgentCame through an agent key",
		);
	});
});

describe("an entry's page", () => {
	const key = "0190a8f0-0000-7000-8000-00000000a6e1";

	test("is under Activity, and says it came through an agent, with the key's id", async () => {
		const brain = fakeBrain();
		const item = brain.add("rule", "Be concise");
		item.agent_key_id = key;
		const activity = open(brain, `/brain/activity/${item.id}`);

		const through = await activity.findByText(/Came through an agent/);
		expect(through.textContent).toBe(
			`Came through an agent, with the key ${key}`,
		);
		const path = within(
			screen.getByRole("navigation", { name: "Where you are" }),
		);
		expect(
			path.getByRole("link", { name: "Activity" }).getAttribute("href"),
		).toBe("/brain/activity");
	});

	test("of an entry the owner made says nothing of an agent", async () => {
		const brain = fakeBrain();
		const item = brain.add("rule", "Be concise");
		const activity = open(brain, `/brain/activity/${item.id}`);

		await activity.findByRole("heading", { name: "Be concise" });
		expect(activity.queryByText(/through an agent/)).toBeNull();
	});
});
