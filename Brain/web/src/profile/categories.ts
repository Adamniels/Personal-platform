// The profile's categories, which About you lists and the add form asks for, in one place.

/** The profile's categories, in the order they are read, each with the line
 * that says what it is for. */
export const CATEGORIES = [
	{
		key: "identity",
		label: "Identity",
		line: "Facts about you that rarely change.",
	},
	{ key: "goals", label: "Goals", line: "Where you are heading." },
	{
		key: "values",
		label: "Values",
		line: "What you choose when two good things pull apart.",
	},
	{
		key: "interests",
		label: "Interests",
		line: "What you like to spend time on.",
	},
	{
		key: "preferences",
		label: "Preferences",
		line: "How you want things written and built.",
	},
	{
		key: "working_style",
		label: "How you work",
		line: "How you plan, build and learn.",
	},
] as const;

export type CategoryKey = (typeof CATEGORIES)[number]["key"];
