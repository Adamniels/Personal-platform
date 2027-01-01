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
import { type ProjectValueList, ValuesCard } from "./values";

afterEach(cleanup);

const ID = "fodr";
const VALUE = "sk_test_throwaway-4f9a1c7e2b";
const SET_AT = "2026-11-17T12:30:00+00:00";

/** The Values card on a list the test's own API keeps, one value its setup
 * run listed and nobody gave yet. */
function renderCard() {
	let list: ProjectValueList = {
		done: false,
		values: [
			{
				name: "STRIPE_TEST_KEY",
				why: "The payment tests call Stripe's test mode.",
				asked: true,
				set_at: null,
				problem: null,
			},
		],
	};
	const api = {
		loadValues: vi.fn(() => Promise.resolve(list)),
		giveValue: vi.fn(async (_id: string, name: string, _value: string) => {
			const known = list.values.some((value) => value.name === name);
			list = {
				...list,
				values: known
					? list.values.map((value) =>
							value.name === name ? { ...value, set_at: SET_AT } : value,
						)
					: [
							...list.values,
							{ name, why: null, asked: false, set_at: SET_AT, problem: null },
						],
			};
		}),
		removeValue: vi.fn(() => Promise.resolve()),
	};
	render(<ValuesCard id={ID} anchor="values" {...api} />);
	return api;
}

/** Types in the field, which has the focus, and presses Enter there. jsdom
 * does not submit a form on Enter by itself, so the form is submitted as a
 * browser does. */
async function enter(field: HTMLElement, typed: string) {
	field.focus();
	fireEvent.change(field, { target: { value: typed } });
	fireEvent.keyDown(field, { key: "Enter" });
	await act(async () => {
		fireEvent.submit(field.closest("form") as HTMLFormElement);
	});
}

/** The button has the focus, so neither a password field nor the body does. */
function kept(button: HTMLElement) {
	expect(document.activeElement).toBe(button);
	expect(document.activeElement).not.toBe(document.body);
	expect(document.activeElement?.getAttribute("type")).not.toBe("password");
}

describe("closing a value's form gives the focus back to its button", () => {
	test("a given value gives the focus back to its button", async () => {
		const { giveValue } = renderCard();
		const list = await screen.findByRole("list", { name: "Values" });
		const row = within(list).getByRole("listitem");
		const field = () =>
			within(row).getByLabelText("The value of STRIPE_TEST_KEY");
		const none = () =>
			expect(
				within(row).queryByLabelText("The value of STRIPE_TEST_KEY"),
			).toBeNull();

		// Cancelled: back on Give, hidden while the form was open.
		fireEvent.click(
			within(row).getByRole("button", { name: "Give STRIPE_TEST_KEY" }),
		);
		field().focus();
		fireEvent.click(within(row).getByRole("button", { name: "Cancel" }));
		none();
		kept(within(row).getByRole("button", { name: "Give STRIPE_TEST_KEY" }));

		// Given with Enter: Give is now Replace, which has the focus.
		fireEvent.click(
			within(row).getByRole("button", { name: "Give STRIPE_TEST_KEY" }),
		);
		await enter(field(), VALUE);
		expect(giveValue).toHaveBeenCalledWith(ID, "STRIPE_TEST_KEY", VALUE);
		none();
		await waitFor(() =>
			kept(
				within(row).getByRole("button", { name: "Replace STRIPE_TEST_KEY" }),
			),
		);

		// Replaced with Enter, and cancelled, each back on Replace.
		fireEvent.click(
			within(row).getByRole("button", { name: "Replace STRIPE_TEST_KEY" }),
		);
		await enter(field(), VALUE);
		none();
		kept(within(row).getByRole("button", { name: "Replace STRIPE_TEST_KEY" }));
		fireEvent.click(
			within(row).getByRole("button", { name: "Replace STRIPE_TEST_KEY" }),
		);
		field().focus();
		fireEvent.click(within(row).getByRole("button", { name: "Cancel" }));
		none();
		kept(within(row).getByRole("button", { name: "Replace STRIPE_TEST_KEY" }));
	});

	test("an added value gives the focus back to Add a value", async () => {
		const { giveValue } = renderCard();
		await screen.findByRole("list", { name: "Values" });
		const add = () => screen.getByRole("button", { name: "Add a value" });
		const form = () => screen.getByRole("form", { name: "Add a value" });

		// Cancelled.
		fireEvent.click(add());
		within(form()).getByLabelText("The value").focus();
		fireEvent.click(within(form()).getByRole("button", { name: "Cancel" }));
		expect(screen.queryByRole("form", { name: "Add a value" })).toBeNull();
		kept(add());

		// Added with Enter in its value's field.
		fireEvent.click(add());
		fireEvent.change(within(form()).getByLabelText("Its name"), {
			target: { value: "DATABASE_URL" },
		});
		await enter(within(form()).getByLabelText("The value"), VALUE);
		expect(giveValue).toHaveBeenCalledWith(ID, "DATABASE_URL", VALUE);
		await waitFor(() => expect(screen.getByText("DATABASE_URL")).toBeTruthy());
		expect(screen.queryByRole("form", { name: "Add a value" })).toBeNull();
		kept(add());
	});
});
