import {
	act,
	cleanup,
	fireEvent,
	render,
	screen,
	waitFor,
	within,
} from "@testing-library/react";
import { afterEach, describe, expect, test, vi } from "vitest";
import { ApiError } from "./api/client";
import {
	MAY,
	NAME,
	NOT_A_SECRET,
	SECRET_NOT_SAVED,
	TailscaleKey,
	type TailscaleKeyStatus,
} from "./tailscale-key";

// jsdom has HTMLDialogElement and its `open` attribute, but neither showModal
// nor close. These stand in for the browser's, as claude-login.test.tsx's do.
HTMLDialogElement.prototype.showModal ??= function (this: HTMLDialogElement) {
	this.open = true;
	this.querySelector("button")?.focus();
};
HTMLDialogElement.prototype.close ??= function (this: HTMLDialogElement) {
	if (!this.open) return;
	this.open = false;
	this.dispatchEvent(new Event("close"));
};

afterEach(cleanup);

const SECRET = "tskey-client-kTest1CNTRL-e2eOnlyNotARealSecret0123456789";
const GIVEN = "2026-12-20T08:00:00+00:00";

/** A day as the line writes one, in the test's own zone. */
const day = (time: string) =>
	new Intl.DateTimeFormat("en-GB", { dateStyle: "medium" }).format(
		new Date(time),
	);

function renderKey(
	status: TailscaleKeyStatus,
	api: {
		saveTailscale?: (key: string) => Promise<TailscaleKeyStatus>;
		removeTailscale?: () => Promise<void>;
	} = {},
) {
	const calls = {
		loadTailscale: vi.fn(() => Promise.resolve(status)),
		saveTailscale: vi.fn(
			api.saveTailscale ??
				(() => Promise.resolve({ set: true, given_at: GIVEN })),
		),
		removeTailscale: vi.fn(api.removeTailscale ?? (() => Promise.resolve())),
	};
	const { container } = render(<TailscaleKey {...calls} />);
	return { ...calls, container };
}

describe("the Tailscale key, a line of Connections for trying features", () => {
	test("it is given, never shown again, replaced and removed", async () => {
		const { saveTailscale, removeTailscale, container } = renderKey({
			set: false,
			given_at: null,
		});
		const line = await screen.findByRole("article", { name: NAME });
		expect(NAME).toBe("Tailscale, for trying features");

		// Not set: what it is for, and a ghost "Give a key".
		expect(within(line).getByText("Not set")).toBeTruthy();
		expect(
			within(line).getByText("gives a copy an address of its own"),
		).toBeTruthy();
		const give = within(line).getByRole("button", { name: "Give a key" });
		expect(give.className).toMatch(/ghost/);

		// Its field is a password field with the one line saying what the key
		// may do, and there is nothing to remove yet.
		fireEvent.click(give);
		const field = within(line).getByLabelText("OAuth client secret");
		expect(field.getAttribute("type")).toBe("password");
		expect(line.textContent).toContain(MAY);
		expect(MAY).toBe("It may only add nodes tagged tag:try to your network.");
		expect(within(line).queryByRole("button", { name: "Remove" })).toBeNull();

		fireEvent.change(field, { target: { value: SECRET } });
		await act(async () => {
			fireEvent.click(within(line).getByRole("button", { name: "Save" }));
		});

		// Given: sent as typed, the field closed, and never shown again.
		expect(saveTailscale).toHaveBeenCalledWith(SECRET);
		expect(within(line).queryByLabelText("OAuth client secret")).toBeNull();
		expect(within(line).getByText("Given")).toBeTruthy();
		expect(within(line).getByText(`given ${day(GIVEN)}`)).toBeTruthy();
		expect(container.innerHTML).not.toContain("tskey");

		// Replace opens an empty field, with Remove beside it behind a
		// destructive confirmation.
		fireEvent.click(within(line).getByRole("button", { name: "Replace" }));
		expect(
			(within(line).getByLabelText("OAuth client secret") as HTMLInputElement)
				.value,
		).toBe("");
		fireEvent.click(within(line).getByRole("button", { name: "Remove" }));
		expect(removeTailscale).not.toHaveBeenCalled();
		const dialog = screen.getByRole("dialog", {
			name: "Remove the Tailscale key?",
		});
		await act(async () => {
			fireEvent.click(
				within(dialog).getByRole("button", { name: "Remove the key" }),
			);
		});
		expect(removeTailscale).toHaveBeenCalledTimes(1);
		await waitFor(() => expect(within(line).getByText("Not set")).toBeTruthy());
	});

	test("anything but a client's secret is refused on the field", async () => {
		renderKey(
			{ set: false, given_at: null },
			{
				saveTailscale: () =>
					Promise.reject(
						new ApiError({
							status: 422,
							title: "That is not a Tailscale OAuth client's secret",
							detail: null,
						}),
					),
			},
		);
		const line = await screen.findByRole("article", { name: NAME });
		fireEvent.click(within(line).getByRole("button", { name: "Give a key" }));
		const field = within(line).getByLabelText("OAuth client secret");
		fireEvent.change(field, { target: { value: "tskey-auth-kAbc-123" } });
		await act(async () => {
			fireEvent.click(within(line).getByRole("button", { name: "Save" }));
		});
		expect(line.textContent).toContain(NOT_A_SECRET);
		expect(field.getAttribute("aria-invalid")).toBe("true");
		expect((field as HTMLInputElement).value).toBe("");
	});

	test("a save that fails otherwise says so above the field", async () => {
		renderKey(
			{ set: true, given_at: GIVEN },
			{ saveTailscale: () => Promise.reject(new Error("offline")) },
		);
		const line = await screen.findByRole("article", { name: NAME });
		fireEvent.click(within(line).getByRole("button", { name: "Replace" }));
		fireEvent.change(within(line).getByLabelText("OAuth client secret"), {
			target: { value: SECRET },
		});
		await act(async () => {
			fireEvent.click(within(line).getByRole("button", { name: "Save" }));
		});
		expect(within(line).getByRole("alert").textContent).toBe(SECRET_NOT_SAVED);
	});
});

/** Types the secret in its field, which has the focus, and presses Enter
 * there. jsdom does not submit a form on Enter by itself, so the key goes
 * down and the form is submitted, as a browser does. */
async function enterKey(line: HTMLElement) {
	const field = within(line).getByLabelText("OAuth client secret");
	field.focus();
	fireEvent.change(field, { target: { value: SECRET } });
	fireEvent.keyDown(field, { key: "Enter" });
	await act(async () => {
		fireEvent.submit(field.closest("form") as HTMLFormElement);
	});
}

/** Neither a password field nor the body has the focus. */
function focusIsKept() {
	expect(document.activeElement).not.toBe(document.body);
	expect(document.activeElement?.getAttribute("type")).not.toBe("password");
}

describe("closing the key's form gives the focus back to its button", () => {
	test("a saved Tailscale key gives the focus back to its button", async () => {
		renderKey({ set: false, given_at: null });
		const line = await screen.findByRole("article", { name: NAME });
		fireEvent.click(within(line).getByRole("button", { name: "Give a key" }));
		await enterKey(line);
		expect(within(line).queryByLabelText("OAuth client secret")).toBeNull();
		expect(document.activeElement).toBe(
			within(line).getByRole("button", { name: "Replace" }),
		);
		focusIsKept();
	});

	test("a cancelled Tailscale key gives the focus back to its button", async () => {
		renderKey({ set: false, given_at: null });
		const line = await screen.findByRole("article", { name: NAME });
		fireEvent.click(within(line).getByRole("button", { name: "Give a key" }));
		within(line).getByLabelText("OAuth client secret").focus();
		fireEvent.click(within(line).getByRole("button", { name: "Cancel" }));
		expect(within(line).queryByLabelText("OAuth client secret")).toBeNull();
		expect(document.activeElement).toBe(
			within(line).getByRole("button", { name: "Give a key" }),
		);
		focusIsKept();
	});

	test("a removed Tailscale key gives the focus back to its button", async () => {
		renderKey({ set: true, given_at: GIVEN });
		const line = await screen.findByRole("article", { name: NAME });
		fireEvent.click(within(line).getByRole("button", { name: "Replace" }));
		fireEvent.click(within(line).getByRole("button", { name: "Remove" }));
		const dialog = screen.getByRole("dialog", {
			name: "Remove the Tailscale key?",
		});
		await act(async () => {
			fireEvent.click(
				within(dialog).getByRole("button", { name: "Remove the key" }),
			);
		});
		await waitFor(() => expect(within(line).getByText("Not set")).toBeTruthy());
		expect(within(line).queryByLabelText("OAuth client secret")).toBeNull();
		expect(document.activeElement).toBe(
			within(line).getByRole("button", { name: "Give a key" }),
		);
		focusIsKept();
	});
});
