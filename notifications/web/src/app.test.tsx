import { cleanup, render, screen } from "@testing-library/react";
import { afterEach, expect, test } from "vitest";
import { App } from "./app";

afterEach(cleanup);

test("the page's one title is Notifications, and it names the page", () => {
	render(<App />);

	const titles = screen.getAllByRole("heading", { level: 1 });
	expect(titles).toHaveLength(1);
	expect(titles[0]?.textContent).toBe("Notifications");
	expect(screen.getByRole("main", { name: "Notifications" })).toBeDefined();
	expect(document.title).toBe("Notifications · Platform");
});
