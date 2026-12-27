import {
	act,
	cleanup,
	fireEvent,
	render,
	screen,
	within,
} from "@testing-library/react";
import { useState } from "react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { Badge, Button, PageHeader, usePageArrival } from "../index";
import styles from "./page-header.module.css";
import css from "./page-header.module.css?raw";

afterEach(() => {
	cleanup();
	document.title = "";
});

/** The declarations of one rule of the stylesheet, by its selector. */
function rule(selector: string): string {
	const found = new RegExp(
		`(?:^|\\n)${selector.replace(".", "\\.")}\\s*\\{([^}]*)\\}`,
	).exec(css);
	expect(found, `no rule ${selector}`).not.toBeNull();
	return found?.[1] ?? "";
}

describe("PageHeader", () => {
	it("PageHeader shows the path as links and the title as the page's one h1", () => {
		render(
			<PageHeader
				path={[{ label: "Knowledge", href: "/brain/knowledge" }]}
				title="Compilers"
				kind="item"
			/>,
		);

		const where = screen.getByRole("navigation", { name: "Where you are" });
		const link = within(where).getByRole("link", { name: "Knowledge" });
		expect(link.getAttribute("href")).toBe("/brain/knowledge");
		// The current page last, as text, not a link.
		const items = within(where).getAllByRole("listitem");
		expect(items).toHaveLength(2);
		expect(items[1]?.textContent).toBe("/Compilers");
		expect(items[1]?.getAttribute("aria-current")).toBe("page");
		expect(within(items[1] as HTMLElement).queryByRole("link")).toBeNull();
		// The slash is drawn, not read.
		expect(within(where).getByText("/").getAttribute("aria-hidden")).toBe(
			"true",
		);

		const headings = screen.getAllByRole("heading", { level: 1 });
		expect(headings).toHaveLength(1);
		expect(headings[0]?.textContent).toBe("Compilers");
		// The path comes before the title.
		expect(
			where.compareDocumentPosition(headings[0] as HTMLElement) &
				Node.DOCUMENT_POSITION_FOLLOWING,
		).toBeTruthy();
	});

	it("a page in the menu has no path", () => {
		render(<PageHeader title="Rules" />);

		expect(screen.queryByRole("navigation")).toBeNull();
		expect(
			screen.getByRole("heading", { level: 1, name: "Rules" }),
		).toBeTruthy();
	});

	it("names the current page in the path as it is told, the title otherwise", () => {
		render(
			<PageHeader
				path={[{ label: "Study", href: "/review" }]}
				here="Session"
				title="Session"
			/>,
		);
		const where = screen.getByRole("navigation", { name: "Where you are" });
		expect(within(where).getAllByRole("listitem")[1]?.textContent).toBe(
			"/Session",
		);
	});

	it("PageHeader writes an item's title as it was written", () => {
		render(<PageHeader title="Use Postgres for the queue" kind="item" />);

		const title = screen.getByRole("heading", { level: 1 });
		expect(title.textContent).toBe("Use Postgres for the queue");
		expect(title.classList.contains(styles.item as string)).toBe(true);
		expect(title.classList.contains(styles.page as string)).toBe(false);
		// Not in capitals: the interface font, as written.
		const item = rule(".item");
		expect(item).toMatch(/text-transform:\s*none/);
		expect(item).toMatch(/font-family:\s*var\(--font-ui\)/);
		expect(item).toMatch(/font-size:\s*var\(--text-item-size\)/);
		expect(item).toMatch(/max-width:\s*var\(--item-title-max\)/);
		expect(item).not.toMatch(/uppercase/);
	});

	it("writes a page of the menu's title in the heading font, in capitals", () => {
		render(<PageHeader title="Profile" />);

		const title = screen.getByRole("heading", { level: 1 });
		expect(title.classList.contains(styles.page as string)).toBe(true);
		const page = rule(".page");
		expect(page).toMatch(/text-transform:\s*uppercase/);
		expect(page).toMatch(/font-family:\s*var\(--font-heading\)/);
		expect(page).toMatch(/font-size:\s*var\(--text-display-size\)/);
	});

	it("holds the status beside the title, one line and the actions", () => {
		render(
			<PageHeader
				title="Compilers"
				kind="item"
				status={<Badge>Provisional</Badge>}
				lede="What the platform knows about you."
				actions={<Button>Edit</Button>}
			/>,
		);

		const title = screen.getByRole("heading", { level: 1 });
		expect(title.parentElement?.textContent).toContain("Provisional");
		const lede = screen.getByText("What the platform knows about you.");
		expect(lede.tagName).toBe("P");
		expect(lede.classList.contains(styles.lede as string)).toBe(true);
		const edit = screen.getByRole("button", { name: "Edit" });
		expect(
			edit.parentElement?.classList.contains(styles.actions as string),
		).toBe(true);
	});

	it("goes within the application on a plain press, and leaves the rest to the link", () => {
		const onNavigate = vi.fn();
		render(
			<PageHeader
				path={[{ label: "History", href: "/brain/history" }]}
				title="A decision"
				kind="item"
				onNavigate={onNavigate}
			/>,
		);
		const link = screen.getByRole("link", { name: "History" });

		const plain = fireEvent.click(link);
		expect(plain).toBe(false);
		expect(onNavigate).toHaveBeenCalledWith("/brain/history");

		onNavigate.mockClear();
		const opened = fireEvent.click(link, { metaKey: true });
		expect(opened).toBe(true);
		expect(onNavigate).not.toHaveBeenCalled();
	});

	it("names the browser tab with the title first", () => {
		const { rerender } = render(
			<PageHeader title="Rules" site="Memory · Platform" />,
		);
		expect(document.title).toBe("Rules · Memory · Platform");
		rerender(<PageHeader title="Now" site="Memory · Platform" />);
		expect(document.title).toBe("Now · Memory · Platform");
	});

	it("can take its focus without a ring", () => {
		render(<PageHeader title="Rules" />);
		const title = screen.getByRole("heading", { level: 1 });
		expect(title.getAttribute("tabindex")).toBe("-1");
		expect(css).toMatch(/\.title:focus\s*\{[^}]*outline:\s*none/);
	});

	it("passes the ids it is given to the header and the title", () => {
		render(<PageHeader title="Rules" titleId="page-title" id="head" />);
		expect(screen.getByRole("heading", { level: 1 }).id).toBe("page-title");
		expect(document.getElementById("head")?.tagName).toBe("HEADER");
	});
});

/** A page whose address is in the harness, as an application keeps it. */
function Pages() {
	const [path, setPath] = useState("/brain");
	usePageArrival(path);
	return (
		<main>
			<button type="button" onClick={() => setPath("/brain/rules")}>
				Rules
			</button>
			<PageHeader title={path === "/brain" ? "Profile" : "Rules"} />
		</main>
	);
}

describe("usePageArrival", () => {
	it("leaves the focus alone where the page first opens", () => {
		render(<Pages />);
		expect(document.activeElement).toBe(document.body);
	});

	it("scrolls to the top and moves the focus to the title on another page", () => {
		const scrollTo = vi.spyOn(window, "scrollTo").mockImplementation(() => {});
		render(<Pages />);

		act(() => {
			screen.getByRole("button", { name: "Rules" }).click();
		});

		expect(scrollTo).toHaveBeenCalledWith(0, 0);
		expect(document.activeElement).toBe(
			screen.getByRole("heading", { level: 1, name: "Rules" }),
		);
		scrollTo.mockRestore();
	});
});
