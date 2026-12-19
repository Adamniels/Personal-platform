import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, test } from "vitest";
import {
	type CiFailure,
	CiFailureLine,
	NOT_RECOGNISED,
	WhyCiFailed,
} from "./ci-failure";

const HEAD = "4f1c2d3e".padEnd(40, "0");

function failure(overrides: Partial<CiFailure> = {}): CiFailure {
	return {
		commit: HEAD,
		read_at: "2026-12-18T10:00:00Z",
		current: true,
		jobs: [
			{
				name: "dotnet (devflow)",
				url: "https://github.com/Adamniels/Personal-platform/actions/runs/7001/job/12",
				lines:
					"  Failed DevFlow.Tests.SomeTests.ATest [12 ms]\n   Expected <b>bold</b> <script>alert(1)</script>\n",
				recognised: true,
			},
			{
				name: "ci-ok",
				url: "https://github.com/Adamniels/Personal-platform/actions/runs/7001/job/11",
				lines: "dotnet: failure\n",
				recognised: true,
			},
		],
		...overrides,
	};
}

afterEach(cleanup);

describe("why CI failed", () => {
	test("shows why ci failed", () => {
		const { container } = render(<WhyCiFailed failure={failure()} />);

		expect(
			screen.getByRole("heading", { name: "Why CI failed" }),
		).toBeDefined();
		// Each job is a row with its name and its link, the first open.
		const first = screen.getByRole("button", { name: "dotnet (devflow)" });
		const second = screen.getByRole("button", { name: "ci-ok" });
		expect(first.getAttribute("aria-expanded")).toBe("true");
		expect(second.getAttribute("aria-expanded")).toBe("false");
		const links = screen.getAllByRole("link", { name: "Open on GitHub" });
		expect(links.map((link) => link.getAttribute("href"))).toEqual([
			"https://github.com/Adamniels/Personal-platform/actions/runs/7001/job/12",
			"https://github.com/Adamniels/Personal-platform/actions/runs/7001/job/11",
		]);
		expect(links[0]?.getAttribute("target")).toBe("_blank");
		expect(links[0]?.getAttribute("rel")).toBe("noreferrer");

		// Its lines as text, the markup in them shown and not drawn.
		const lines = container.querySelectorAll("pre");
		expect(lines).toHaveLength(1);
		expect(lines[0]?.textContent).toBe(failure().jobs[0]?.lines);
		expect(container.querySelector("b")).toBeNull();
		expect(container.querySelector("script")).toBeNull();
		expect(screen.queryByText(NOT_RECOGNISED)).toBeNull();

		// A folded job opens, and the open one folds.
		fireEvent.click(second);
		expect(second.getAttribute("aria-expanded")).toBe("true");
		expect(container.querySelectorAll("pre")[1]?.textContent).toBe(
			"dotnet: failure\n",
		);
		fireEvent.click(first);
		expect(first.getAttribute("aria-expanded")).toBe("false");
		expect(container.querySelectorAll("pre")).toHaveLength(1);
	});

	test("says when nothing was recognised", () => {
		render(
			<WhyCiFailed
				failure={failure({
					jobs: [
						{
							name: "deploy",
							url: "https://github.com/Adamniels/Personal-platform/actions/runs/7001/job/13",
							lines: "step 99\nstep 100\n",
							recognised: false,
						},
					],
				})}
			/>,
		);

		expect(
			screen.getByText(
				"Dev flow did not recognise what failed; these are the log's last lines.",
			),
		).toBeDefined();
		expect(screen.getByText(/step 100/)).toBeDefined();
	});

	test("links only to GitHub", () => {
		render(
			<WhyCiFailed
				failure={failure({
					jobs: [
						{
							name: "deploy",
							url: "https://example.com/actions/runs/7001/job/13",
							lines: "boom\n",
							recognised: true,
						},
						{ name: "lint", url: null, lines: "x\n", recognised: true },
					],
				})}
			/>,
		);

		expect(screen.queryByRole("link")).toBeNull();
		expect(screen.getByRole("button", { name: "deploy" })).toBeDefined();
	});

	test("a line in the history says which jobs failed at which commit", () => {
		const { container } = render(<CiFailureLine failure={failure()} />);
		expect(container.textContent).toBe(
			"CI failed on dotnet (devflow), ci-ok at 4f1c2d3.",
		);
	});
});
