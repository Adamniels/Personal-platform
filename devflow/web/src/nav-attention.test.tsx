import { renderHook } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { NAV_ATTENTION_EVENT, useNavFollows } from "./nav-attention";

/** How many times the nav was asked again, on a target of the test's own. */
function asked() {
	const target = new EventTarget();
	const times = { count: 0 };
	target.addEventListener(NAV_ATTENTION_EVENT, () => {
		times.count += 1;
	});
	return { target, times };
}

describe("useNavFollows", () => {
	it("asks the nav again when what the page counts changes, and only then", () => {
		const { target, times } = asked();
		const { rerender } = renderHook(
			({ waiting, busy }: { waiting?: number; busy?: number }) =>
				useNavFollows(waiting, busy, target),
			{ initialProps: {} },
		);
		// Nothing known yet: nothing to agree with.
		expect(times.count).toBe(0);

		// Once it first knows them, so a number the nav remembered gives way.
		rerender({ waiting: 3, busy: 2 });
		expect(times.count).toBe(1);

		// The same numbers again, as a page that read them again: no question.
		rerender({ waiting: 3, busy: 2 });
		expect(times.count).toBe(1);

		// Something was answered or merged: one fewer waits.
		rerender({ waiting: 2, busy: 2 });
		expect(times.count).toBe(2);

		// A worker finished.
		rerender({ waiting: 2, busy: 1 });
		expect(times.count).toBe(3);
	});
});
