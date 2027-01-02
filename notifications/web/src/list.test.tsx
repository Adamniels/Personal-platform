import {
	cleanup,
	fireEvent,
	render,
	screen,
	waitFor,
	within,
} from "@testing-library/react";
import { afterEach, describe, expect, test, vi } from "vitest";
import {
	type Device,
	type Listed,
	type ListPage,
	MENU_ASKS_AGAIN,
	type NotificationsApi,
} from "./api";
import { dayHeading, List } from "./list";

afterEach(cleanup);

// Noon, local time, on 2 January 2027.
const NOW = new Date(2027, 0, 2, 12, 0);

const at = (day: number, hour: number, minute = 0) =>
	new Date(2027, 0, day, hour, minute).toISOString();

let made = 0;
function listed(overrides: Partial<Listed> = {}): Listed {
	made += 1;
	return {
		id: `0190a8f0-0000-7000-8000-${String(made).padStart(12, "0")}`,
		title: `Notification ${made}`,
		body: "Something happened.",
		path: `/devflow/cards/${made}`,
		source_name: "Dev flow",
		group_name: "Something stopped",
		sent_at: at(2, 9),
		read_at: null,
		...overrides,
	};
}

const ON: Device = {
	id: "0190a8f0-0000-7000-8000-00000000d001",
	name: "iPhone",
	added_at: "2027-01-01T09:00:00Z",
	last_sent_at: null,
	off_at: null,
};

function fakeApi(
	pages: ListPage[],
	devices: Device[] = [ON],
): NotificationsApi & {
	list: ReturnType<typeof vi.fn>;
	markShown: ReturnType<typeof vi.fn>;
} {
	const unused = async () => {
		throw new Error("not called by the list");
	};
	let next = 0;
	return {
		devices: vi.fn(async () => devices),
		pushKey: unused,
		turnOn: unused,
		sendTest: unused,
		removeDevice: unused,
		groups: unused,
		choose: unused,
		markOne: unused,
		list: vi.fn(async () => {
			const page = pages[next] ?? { notifications: [], more: false };
			next += 1;
			return page;
		}),
		markShown: vi.fn(async () => undefined),
	};
}

const rows = () =>
	within(screen.getByRole("main")).queryAllByRole("link", {
		name: /^Notification/,
	});

describe("the list of notifications", () => {
	test("is under day headings, newest first, each row a link to its path", async () => {
		const today = listed({ sent_at: at(2, 11, 5) });
		const earlier = listed({ sent_at: at(2, 8, 30), read_at: at(2, 9) });
		const yesterday = listed({ sent_at: at(1, 22, 15), read_at: at(1, 23) });
		const older = listed({
			sent_at: new Date(2026, 11, 28, 14, 0).toISOString(),
			read_at: at(1, 0),
			source_name: "Platform",
			group_name: "Backups",
		});
		render(
			<List
				api={fakeApi([
					{ notifications: [today, earlier, yesterday, older], more: false },
				])}
				now={NOW}
			/>,
		);

		await waitFor(() => expect(rows()).toHaveLength(4));
		expect(
			screen.getByRole("heading", { level: 1, name: "Notifications" }),
		).toBeDefined();
		const days = screen
			.getAllByRole("heading", { level: 2 })
			.map((heading) => heading.textContent);
		expect(days).toEqual(["Today", "Yesterday", "28 Dec 2026"]);

		const [first, second, , fourth] = rows();
		expect(first?.getAttribute("href")).toBe(today.path);
		expect(first?.textContent).toContain(today.title);
		expect(first?.textContent).toContain("Something happened.");
		expect(first?.textContent).toContain(
			"Dev flow · Something stopped · 11:05",
		);
		expect(fourth?.textContent).toContain("Platform · Backups · 14:00");
		expect(second?.getAttribute("href")).toBe(earlier.path);

		// Settings is at the top right, in the header.
		expect(
			screen.getByRole("link", { name: "Settings" }).getAttribute("href"),
		).toBe("/notifications/settings");
	});

	test("marks what is new, and the list it drew read, keeping the marks", async () => {
		const newest = listed({ sent_at: at(2, 11) });
		const new2 = listed({ sent_at: at(2, 10) });
		const read = listed({ sent_at: at(2, 9), read_at: at(2, 9, 30) });
		const api = fakeApi([{ notifications: [newest, new2, read], more: false }]);
		render(<List api={api} now={NOW} />);

		await waitFor(() => expect(rows()).toHaveLength(3));
		await waitFor(() => expect(api.markShown).toHaveBeenCalledWith(newest.id));
		expect(api.markShown).toHaveBeenCalledTimes(1);

		// The marks stay until he leaves the page.
		const [first, second, third] = rows();
		expect(within(first as HTMLElement).queryByText("New")).not.toBeNull();
		expect(within(second as HTMLElement).queryByText("New")).not.toBeNull();
		expect(within(third as HTMLElement).queryByText("New")).toBeNull();
		expect(first?.dataset.new).toBe("true");
		expect(third?.dataset.new).toBe("false");
	});

	test("tells the menu once it has marked, so its number goes", async () => {
		const told = vi.fn();
		window.addEventListener(MENU_ASKS_AGAIN, told);
		try {
			let marked: () => void = () => undefined;
			const api = fakeApi([{ notifications: [listed()], more: false }]);
			api.markShown.mockReturnValue(
				new Promise<void>((resolve) => {
					marked = resolve;
				}),
			);
			render(<List api={api} now={NOW} />);

			await waitFor(() => expect(api.markShown).toHaveBeenCalled());
			expect(told).not.toHaveBeenCalled();
			marked();
			await waitFor(() => expect(told).toHaveBeenCalledTimes(1));
		} finally {
			window.removeEventListener(MENU_ASKS_AGAIN, told);
		}
	});

	test("marks nothing when nothing is new", async () => {
		const api = fakeApi([
			{
				notifications: [listed({ read_at: at(2, 10) })],
				more: false,
			},
		]);
		render(<List api={api} now={NOW} />);

		await waitFor(() => expect(rows()).toHaveLength(1));
		await new Promise((resolve) => setTimeout(resolve, 10));
		expect(api.markShown).not.toHaveBeenCalled();
	});

	test("a failed marking leaves the list as it is", async () => {
		const told = vi.fn();
		window.addEventListener(MENU_ASKS_AGAIN, told);
		const api = fakeApi([{ notifications: [listed()], more: false }]);
		api.markShown.mockRejectedValue(new Error("down"));
		render(<List api={api} now={NOW} />);

		await waitFor(() => expect(api.markShown).toHaveBeenCalled());
		expect(rows()).toHaveLength(1);
		expect(screen.queryByText(/down/)).toBeNull();
		// Nothing changed, so the menu keeps its number.
		await new Promise((resolve) => setTimeout(resolve, 10));
		window.removeEventListener(MENU_ASKS_AGAIN, told);
		expect(told).not.toHaveBeenCalled();
	});

	test("shows 50 at a time, and Show more the ones before the last", async () => {
		const first = Array.from({ length: 50 }, (_, n) =>
			listed({ sent_at: at(2, 11, 59 - n), read_at: at(2, 11, 59) }),
		);
		const older = listed({ sent_at: at(2, 8), read_at: at(2, 11, 59) });
		const api = fakeApi([
			{ notifications: first, more: true },
			{ notifications: [older], more: false },
		]);
		render(<List api={api} now={NOW} />);

		await waitFor(() => expect(rows()).toHaveLength(50));
		expect(api.list).toHaveBeenCalledWith(undefined);
		fireEvent.click(screen.getByRole("button", { name: "Show more" }));

		await waitFor(() => expect(rows()).toHaveLength(51));
		expect(api.list).toHaveBeenLastCalledWith(first[49]?.id);
		expect(screen.queryByRole("button", { name: "Show more" })).toBeNull();
	});

	test("empty, says what shows here, and with no device on, how to turn one on", async () => {
		render(
			<List
				api={fakeApi(
					[{ notifications: [], more: false }],
					[{ ...ON, off_at: "2027-01-01T10:00:00Z" }],
				)}
				now={NOW}
			/>,
		);

		await waitFor(() => expect(screen.getByText("Nothing yet")).toBeDefined());
		expect(
			screen.getByText(
				"What the platform tells you about shows here for 30 days.",
			),
		).toBeDefined();
		await waitFor(() =>
			expect(
				screen
					.getByRole("link", { name: "Turn on notifications" })
					.getAttribute("href"),
			).toBe("/notifications/settings"),
		);
	});

	test("empty, with a device on, has no link to turn one on", async () => {
		const api = fakeApi([{ notifications: [], more: false }]);
		render(<List api={api} now={NOW} />);

		await waitFor(() => expect(screen.getByText("Nothing yet")).toBeDefined());
		await waitFor(() => expect(api.devices).toHaveBeenCalled());
		await new Promise((resolve) => setTimeout(resolve, 10));
		expect(
			screen.queryByRole("link", { name: "Turn on notifications" }),
		).toBeNull();
	});

	test("says so when the list cannot be read", async () => {
		const api = fakeApi([]);
		api.list.mockRejectedValue(
			new Error("The notification service answered 502."),
		);
		render(<List api={api} now={NOW} />);

		await waitFor(() =>
			expect(
				screen.getByText(/The notification service answered 502\./),
			).toBeDefined(),
		);
	});
});

test("a day's heading is Today, Yesterday, then the date", () => {
	expect(dayHeading(at(2, 0, 1), NOW)).toBe("Today");
	expect(dayHeading(at(1, 23, 59), NOW)).toBe("Yesterday");
	expect(dayHeading(new Date(2026, 11, 31, 12).toISOString(), NOW)).toBe(
		"31 Dec 2026",
	);
});
