import { cleanup, render, screen } from "@testing-library/react";
import { afterEach, expect, test, vi } from "vitest";
import type { NotificationsApi } from "./api";
import { App } from "./app";

afterEach(cleanup);

const api: NotificationsApi = {
	devices: vi.fn(async () => []),
	pushKey: vi.fn(async () => ""),
	turnOn: vi.fn(async () => {
		throw new Error("not called");
	}),
	sendTest: vi.fn(async () => {
		throw new Error("not called");
	}),
	removeDevice: vi.fn(async () => undefined),
	groups: vi.fn(async () => []),
	choose: vi.fn(async () => {
		throw new Error("not called");
	}),
	list: vi.fn(async () => ({ notifications: [], more: false })),
	markShown: vi.fn(async () => undefined),
	markOne: vi.fn(async () => {
		throw new Error("not called");
	}),
};

test("the page's one title is Notifications, and it names the page", () => {
	render(<App path="/notifications" api={api} />);

	const titles = screen.getAllByRole("heading", { level: 1 });
	expect(titles).toHaveLength(1);
	expect(titles[0]?.textContent).toBe("Notifications");
	expect(screen.getByRole("main", { name: "Notifications" })).toBeDefined();
	expect(document.title).toBe("Notifications · Platform");
});
