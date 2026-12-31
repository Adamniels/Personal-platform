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

function openTopic(brain: ReturnType<typeof fakeBrain>, slug: string) {
	window.history.pushState(null, "", `/brain/knowledge/${slug}`);
	render(
		<Providers client={createClient(brain.env)}>
			<App />
		</Providers>,
	);
	return within(screen.getByRole("main"));
}

type Page = ReturnType<typeof openTopic>;

/** The names one part of the line under the header lists, by its label. */
function listed(page: Page, label: string) {
	const part = page.queryByRole("group", { name: label });
	return part
		? within(part)
				.queryAllByRole("link")
				.map((link) => link.textContent)
		: [];
}

async function choose(page: Page, action: string) {
	fireEvent.click(await page.findByRole("button", { name: TOPIC_MENU }));
	fireEvent.click(page.getByRole("menuitem", { name: action }));
}

describe("Place under… offers only canonical topics", () => {
	test("not a provisional topic, not an alias, not the topic itself", async () => {
		const brain = fakeBrain();
		brain.topic("Postgres");
		const databases = brain.topic("Databases");
		brain.topic("Storage");
		brain.topic("Indexing", { state: "provisional" });
		brain.alias(brain.topic("DB"), databases);
		const page = openTopic(brain, "postgres");

		await choose(page, "Place under…");
		const select = page.getByLabelText("Place under") as HTMLSelectElement;

		expect(
			Array.from(select.options)
				.filter(({ value }) => value)
				.map(({ text }) => text),
		).toEqual(["Databases", "Storage"]);
	});
});

describe("a provisional topic's page", () => {
	test("offers Promote and no level, and the level once it is promoted", async () => {
		const brain = fakeBrain();
		const indexing = brain.topic("Indexing", { state: "provisional" });
		const page = openTopic(brain, "indexing");

		const promote = await page.findByRole("button", { name: "Promote" });
		expect(page.queryByRole("group", { name: "How well" })).toBeNull();
		expect(
			page.getByText("Promote it to give it a level and a focus."),
		).toBeTruthy();

		fireEvent.click(promote);

		expect(await page.findByRole("group", { name: "How well" })).toBeTruthy();
		expect(page.queryByRole("button", { name: "Promote" })).toBeNull();
		expect(brain.changes()).toEqual([
			{
				method: "POST",
				path: `/brain/api/topics/${indexing.id}/promote`,
				body: undefined,
			},
		]);
	});
});

describe("Under and Includes are read through aliases", () => {
	test("a relation given on an alias shows on its target's page, and on the other end's", async () => {
		const brain = fakeBrain();
		const postgres = brain.topic("Postgres");
		const databases = brain.topic("Databases");
		const db = brain.topic("DB");
		brain.alias(db, databases);
		brain.placeUnder(postgres, db);

		const page = openTopic(brain, "postgres");
		await waitFor(() => expect(listed(page, "Under")).toEqual(["Databases"]));
		cleanup();

		const target = openTopic(brain, "databases");
		await waitFor(() =>
			expect(listed(target, "Includes")).toEqual(["Postgres"]),
		);
		expect(
			within(target.getByRole("group", { name: "Also called" })).getByText(
				"DB",
			),
		).toBeTruthy();
	});
});

describe("the topic's menu takes back what it placed", () => {
	test("Take out of ends the relation, and Separate makes an alias its own topic", async () => {
		const brain = fakeBrain();
		const postgres = brain.topic("Postgres");
		const relation = brain.placeUnder(postgres, brain.topic("Databases"));
		const alias = brain.topic("PostgreSQL");
		brain.alias(alias, postgres);
		const page = openTopic(brain, "postgres");

		fireEvent.click(await page.findByRole("button", { name: TOPIC_MENU }));
		expect(
			page.getAllByRole("menuitem").map((item) => item.textContent),
		).toEqual([
			"Place under…",
			"Same as…",
			"Take out of Databases",
			"Separate PostgreSQL",
		]);
		fireEvent.click(
			page.getByRole("menuitem", { name: "Take out of Databases" }),
		);
		await waitFor(() => expect(listed(page, "Under")).toEqual([]));
		await choose(page, "Separate PostgreSQL");
		await waitFor(() =>
			expect(page.queryByRole("group", { name: "Also called" })).toBeNull(),
		);

		expect(brain.changes()).toEqual([
			{
				method: "POST",
				path: `/brain/api/topic-relations/${relation.id}/end`,
				body: undefined,
			},
			{
				method: "POST",
				path: `/brain/api/topics/${alias.id}/separate`,
				body: undefined,
			},
		]);
	});
});

describe("Study it in Review", () => {
	test("links to a study session over the topic, asking Review nothing", async () => {
		const brain = fakeBrain();
		brain.topic("Distributed systems");
		const page = openTopic(brain, "distributed-systems");

		const link = await page.findByRole("link", { name: "Study it in Review" });
		expect(link.getAttribute("href")).toBe(
			"/review/study?topic=distributed-systems",
		);
	});
});

describe("what happened with it", () => {
	test("its level's versions and the entries about it, newest first, what he got wrong apart", async () => {
		const brain = fakeBrain();
		const postgres = brain.topic("Postgres");
		brain.set("topic_level", postgres, "working");
		await new Promise((resolve) => setTimeout(resolve, 5));
		brain.set("topic_level", postgres, "solid");
		const page = openTopic(brain, "postgres");

		const happened = await page.findByRole("article", {
			name: "What happened with it",
		});
		await waitFor(() =>
			expect(
				within(happened)
					.getAllByRole("listitem")
					.map((item) => item.textContent?.replace(/^.*\d{2}:\d{2}/, "")),
			).toEqual(["Level set to Solid", "Level set to Working"]),
		);
		expect(
			within(page.getByRole("article", { name: "Got wrong before" })).getByText(
				"Nothing here yet.",
			),
		).toBeTruthy();
	});
});
