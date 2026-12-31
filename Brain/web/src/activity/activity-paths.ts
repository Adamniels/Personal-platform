// Activity's addresses: its own, and an entry's page one level under it.

export const ACTIVITY_PATH = "/brain/activity";

/** An entry's page, under Activity's address. */
export function entryPath(id: string): string {
	return `${ACTIVITY_PATH}/${encodeURIComponent(id)}`;
}
