import { cleanup, render, screen, waitFor } from "@testing-library/react";
import { afterEach, describe, expect, test, vi } from "vitest";
import {
	ApiError,
	type Listed,
	MENU_ASKS_AGAIN,
	type NotificationsApi,
} from "./api";
import { Open } from "./open";

afterEach(cleanup);

const ID = "0190a8f0-0000-7000-8000-000000000042";

function listed(overrides: Partial<Listed> = {}): Listed {
	return {
		id: ID,
		title: "A card stopped",
		body: "#812 stopped: its check failed twice.",
		path: "/devflow?item=card/p/812",
		source_name: "Dev flow",
		group_name: "Something stopped",
		sent_at: "2027-01-02T09:00:00Z",
		read_at: "2027-01-02T09:05:00Z",
		...overrides,
	};
}

function api(markOne: NotificationsApi["markOne"]): NotificationsApi {
	const unused = async () => {
		throw new Error("not called by the open page");
	};
	return {
		devices: unused,
		pushKey: unused,
		turnOn: unused,
		sendTest: unused,
		removeDevice: unused,
		groups: unused,
		choose: unused,
		list: unused,
		markShown: unused,
		markOne: vi.fn(markOne),
	};
}

describe("the open page marks it read and goes to its path", () => {
	test("once it is marked, to the path the service answers", async () => {
		const told = vi.fn();
		window.addEventListener(MENU_ASKS_AGAIN, told);
		// The menu is told before the page goes, so the next page asks its number anew.
		const toldBefore: number[] = [];
		const go = vi.fn(() => {
			toldBefore.push(told.mock.calls.length);
		});
		const service = api(async () => listed());
		render(
			<Open
				id={ID}
				search={`?path=${encodeURIComponent("/devflow")}`}
				api={service}
				go={go}
			/>,
		);

		expect(screen.getByRole("main", { name: "Notifications" })).toBeDefined();
		await waitFor(() =>
			expect(go).toHaveBeenCalledWith("/devflow?item=card/p/812"),
		);
		expect(service.markOne).toHaveBeenCalledWith(ID);
		expect(go).toHaveBeenCalledTimes(1);
		expect(toldBefore).toEqual([1]);
		window.removeEventListener(MENU_ASKS_AGAIN, told);
	});

	test("also when marking it fails, to the path beside its id", async () => {
		const go = vi.fn();
		render(
			<Open
				id={ID}
				search={`?path=${encodeURIComponent("/devflow?item=card/p/812")}`}
				api={api(async () => {
					throw new ApiError(503, "The notification service answered 503.");
				})}
				go={go}
			/>,
		);

		await waitFor(() =>
			expect(go).toHaveBeenCalledWith("/devflow?item=card/p/812"),
		);
	});

	test("when marking it fails with no path beside it, to the list", async () => {
		const go = vi.fn();
		render(
			<Open
				id={ID}
				search=""
				api={api(async () => {
					throw new TypeError("Failed to fetch");
				})}
				go={go}
			/>,
		);

		await waitFor(() => expect(go).toHaveBeenCalledWith("/notifications"));
	});

	test("one that is unknown or another's goes to the list, whatever path is beside it", async () => {
		const go = vi.fn();
		render(
			<Open
				id="not-one"
				search={`?path=${encodeURIComponent("/devflow")}`}
				api={api(async () => {
					throw new ApiError(404, "the notification does not exist");
				})}
				go={go}
			/>,
		);

		await waitFor(() => expect(go).toHaveBeenCalledWith("/notifications"));
	});

	test("a path that is not the platform's is never gone to", async () => {
		for (const path of ["//evil.example", "https://evil.example", "/\\evil"]) {
			const go = vi.fn();
			render(
				<Open
					id={ID}
					search={`?path=${encodeURIComponent(path)}`}
					api={api(async () => listed({ path }))}
					go={go}
				/>,
			);
			await waitFor(() => expect(go).toHaveBeenCalledWith("/notifications"));
			cleanup();
		}
	});

	test("a session that ran out is left to the refresh the call started", async () => {
		const go = vi.fn();
		const service = api(async () => {
			throw new ApiError(401, "Your session ended.");
		});
		render(<Open id={ID} search="" api={service} go={go} />);

		await waitFor(() => expect(service.markOne).toHaveBeenCalled());
		await new Promise((resolve) => setTimeout(resolve, 10));
		expect(go).not.toHaveBeenCalled();
	});
});
