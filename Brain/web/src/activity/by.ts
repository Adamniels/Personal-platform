// Activity's who filter, kept in the address as `?by=`: Everyone, the default, with no `by` at
// all; Through an agent, `agent`; You in the app, `owner`; Features, `feature`. Each is the value
// GET /events takes as its own `by`.
import { ACTIVITY_PATH } from "./activity-paths";

export type By = "any" | "agent" | "owner" | "feature";

export const WHO: readonly { value: By; word: string }[] = [
	{ value: "any", word: "Everyone" },
	{ value: "agent", word: "Through an agent" },
	{ value: "owner", word: "You in the app" },
	{ value: "feature", word: "Features" },
];

/** The filter a query string names, "?by=agent", or Everyone when it names
 * none or one Activity does not know. */
export function byFrom(search: string): By {
	const value = new URLSearchParams(search).get("by");
	return (
		WHO.find((each) => each.value === value && value !== "any")?.value ?? "any"
	);
}

/** Activity's address showing `by`: its own for Everyone, with `?by=` for
 * any other. */
export function activityPath(by: By): string {
	return by === "any" ? ACTIVITY_PATH : `${ACTIVITY_PATH}?by=${by}`;
}
