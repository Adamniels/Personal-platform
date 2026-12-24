import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { Button, type ButtonKind } from "../index";
import styles from "./button.module.css";

afterEach(cleanup);

const kinds: ButtonKind[] = ["primary", "secondary", "ghost", "destructive"];

describe("the button renders each kind and passes its props through", () => {
	it.each(kinds)(
		"renders %s as a real button with that kind's class",
		(kind) => {
			render(<Button kind={kind}>Save</Button>);
			const button = screen.getByRole("button", { name: "Save" });

			expect(button.tagName).toBe("BUTTON");
			expect(button.classList.contains(styles.button as string)).toBe(true);
			expect(button.classList.contains(styles[kind] as string)).toBe(true);
			for (const other of kinds.filter((k) => k !== kind)) {
				expect(button.classList.contains(styles[other] as string)).toBe(false);
			}
		},
	);

	it("is secondary by default", () => {
		render(<Button>Save</Button>);
		const button = screen.getByRole("button", { name: "Save" });

		expect(button.classList.contains(styles.secondary as string)).toBe(true);
	});

	it("renders disabled as a native disabled button that does not click", () => {
		const onClick = vi.fn();
		render(
			<Button kind="primary" disabled onClick={onClick}>
				Save
			</Button>,
		);
		const button = screen.getByRole("button", { name: "Save" });

		expect(button).toHaveProperty("disabled", true);
		fireEvent.click(button);
		expect(onClick).not.toHaveBeenCalled();
	});

	it("defaults type to button, so it never submits a form by accident", () => {
		render(<Button>Save</Button>);

		expect(screen.getByRole("button").getAttribute("type")).toBe("button");
	});

	it("forwards type, onClick and aria-label", () => {
		const onClick = vi.fn();
		render(
			<Button type="submit" onClick={onClick} aria-label="Close">
				x
			</Button>,
		);
		const button = screen.getByRole("button", { name: "Close" });

		expect(button.getAttribute("type")).toBe("submit");
		fireEvent.click(button);
		expect(onClick).toHaveBeenCalledOnce();
	});

	it("keeps a class it is given beside its own", () => {
		render(<Button className="extra">Save</Button>);
		const button = screen.getByRole("button");

		expect(button.classList.contains("extra")).toBe(true);
		expect(button.classList.contains(styles.button as string)).toBe(true);
	});
});

describe("a busy button says what it is doing and cannot be pressed", () => {
	it("a busy button says what it is doing and cannot be pressed", () => {
		const onClick = vi.fn();
		const onSubmit = vi.fn((event: { preventDefault: () => void }) =>
			event.preventDefault(),
		);
		render(
			<form onSubmit={onSubmit}>
				<input aria-label="Title" />
				<Button
					kind="primary"
					type="submit"
					busy
					busyLabel="Merging…"
					aria-label="Merge #560"
					onClick={onClick}
				>
					Merge
				</Button>
			</form>,
		);
		const button = screen.getByRole("button", { name: "Merging…" });

		// The busy label is the name, over the caller's aria-label.
		expect(button.textContent).toBe("Merging…");
		expect(button.hasAttribute("aria-label")).toBe(false);
		expect(button.getAttribute("aria-disabled")).toBe("true");
		expect(button.getAttribute("aria-busy")).toBe("true");
		expect(button).toHaveProperty("disabled", false);

		// A press calls nothing and submits nothing.
		fireEvent.click(button);
		// Enter, on the button or in a field of its form, makes the browser
		// click the form's submit button, which jsdom leaves out: the test
		// makes that click, which would submit the form unless refused.
		for (const target of [button, screen.getByRole("textbox")]) {
			target.focus();
			fireEvent.keyDown(target, { key: "Enter" });
			button.click();
		}
		expect(onClick).not.toHaveBeenCalled();
		expect(onSubmit).not.toHaveBeenCalled();
	});

	it("keeps its children and its aria-label without a busy label", () => {
		render(
			<Button busy aria-label="Merge #560">
				Merge
			</Button>,
		);
		const button = screen.getByRole("button", { name: "Merge #560" });

		expect(button.textContent).toBe("Merge");
		expect(button.getAttribute("aria-busy")).toBe("true");
	});

	it("shows a spinner hidden from a screen reader, and none when not busy", () => {
		const { rerender } = render(<Button busy>Merge</Button>);
		const spinner = screen
			.getByRole("button")
			.querySelector(`.${styles.spinner as string}`);

		expect(spinner).not.toBeNull();
		expect(spinner?.getAttribute("aria-hidden")).toBe("true");

		rerender(<Button>Merge</Button>);
		const button = screen.getByRole("button", { name: "Merge" });
		expect(button.querySelector(`.${styles.spinner as string}`)).toBeNull();
		expect(button.hasAttribute("aria-disabled")).toBe(false);
		expect(button.hasAttribute("aria-busy")).toBe(false);
	});

	it("a busy button keeps the focus", () => {
		const onClick = vi.fn();
		const { rerender } = render(<Button onClick={onClick}>Merge</Button>);
		const button = screen.getByRole("button");
		button.focus();

		rerender(
			<Button busy busyLabel="Merging…" onClick={onClick}>
				Merge
			</Button>,
		);

		expect(document.activeElement).toBe(button);
		expect(button.tabIndex).toBe(0);

		rerender(<Button onClick={onClick}>Merge</Button>);
		expect(document.activeElement).toBe(button);
		fireEvent.click(button);
		expect(onClick).toHaveBeenCalledOnce();
	});
});
