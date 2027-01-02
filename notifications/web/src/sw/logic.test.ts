import { describe, expect, test, vi } from "vitest";
import {
	type ClientsLike,
	FALLBACK_PATH,
	notificationFrom,
	openPath,
	pathToOpen,
	readData,
	type WindowLike,
} from "./logic";

const ORIGIN = "https://platform.test";

function windowAt(
	url: string,
	controlled = true,
): WindowLike & { focused: number } {
	const client = {
		url,
		focused: 0,
		focus: vi.fn(async () => {
			client.focused += 1;
		}),
		...(controlled
			? {
					navigate: vi.fn(async (to: string) => {
						client.url = to;
					}),
				}
			: {
					navigate: vi.fn(async () => {
						throw new TypeError("not controlled by this worker");
					}),
				}),
	};
	return client;
}

function clientsWith(
	...windows: WindowLike[]
): ClientsLike & { opened: string[] } {
	const opened: string[] = [];
	return {
		opened,
		matchAll: vi.fn(async () => windows),
		openWindow: vi.fn(async (url: string) => {
			opened.push(url);
		}),
	};
}

describe("a press on a notification opens its path, and only a path on the platform", () => {
	test("a path on the platform is kept", () => {
		for (const path of [
			"/",
			"/devflow/p/platform/cards/12",
			"/review?due=1#top",
			"/notifications/settings",
		]) {
			expect(pathToOpen(path)).toBe(path);
		}
	});

	test("anything that does not begin with exactly one slash opens the list instead", () => {
		for (const path of [
			"//evil.example/x",
			"https://evil.example/",
			"javascript:alert(1)",
			"devflow",
			"/\\evil.example",
			"/\t/evil.example",
			"/a b",
			"/\n/evil.example",
			"",
			null,
			undefined,
			42,
			{ path: "/" },
			`/${"a".repeat(2001)}`,
		]) {
			expect(pathToOpen(path)).toBe(FALLBACK_PATH);
		}
	});

	test("the platform's window at the path is focused, and nothing opens", async () => {
		const there = windowAt(`${ORIGIN}/devflow`);
		const clients = clientsWith(
			windowAt("https://elsewhere.example/devflow"),
			there,
		);

		await openPath(clients, ORIGIN, "/devflow");

		expect(there.focused).toBe(1);
		expect(clients.opened).toEqual([]);
	});

	test("a window of the platform's this worker controls is taken to the path", async () => {
		const open = windowAt(`${ORIGIN}/notifications/settings`);
		const clients = clientsWith(open);

		await openPath(clients, ORIGIN, "/review");

		expect(open.url).toBe(`${ORIGIN}/review`);
		expect(open.focused).toBe(1);
		expect(clients.opened).toEqual([]);
	});

	test("otherwise a window opens at the path, never another site's", async () => {
		const other = windowAt("https://evil.example/");
		const uncontrolled = windowAt(`${ORIGIN}/`, false);
		const clients = clientsWith(other, uncontrolled);

		await openPath(clients, ORIGIN, "//evil.example/");

		expect(clients.opened).toEqual([`${ORIGIN}/notifications`]);
		expect(other.navigate).not.toHaveBeenCalled();
		expect(other.focused).toBe(0);
	});
});

describe("every push shows a notification", () => {
	test("a message shows its title and text, tagged with its id, opening its path", () => {
		const shown = notificationFrom({
			id: "0190a8f0-0000-7000-8000-000000000001",
			title: "A test from Platform",
			body: "Notifications reach this device.",
			path: "/notifications/settings",
		});

		expect(shown.title).toBe("A test from Platform");
		expect(shown.options.body).toBe("Notifications reach this device.");
		expect(shown.options.tag).toBe("0190a8f0-0000-7000-8000-000000000001");
		expect(shown.options.data.path).toBe("/notifications/settings");
	});

	test("one it cannot read still shows, and opens the list", () => {
		const unreadable = { json: () => JSON.parse("not json") };
		for (const data of [
			readData(unreadable),
			readData(null),
			{ title: 3, path: "https://evil.example" },
		]) {
			const shown = notificationFrom(data);
			expect(shown.title).toBe("Platform");
			expect(shown.options.body).not.toBe("");
			expect(shown.options.data.path).toBe(FALLBACK_PATH);
		}
	});
});
