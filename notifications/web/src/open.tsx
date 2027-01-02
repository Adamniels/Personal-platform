// /notifications/open/<id>, where a notification on a device leads: it marks the notification
// read with a POST, then replaces itself with the notification's path, so going back does not
// come here again. A GET of it changes nothing. See "The list" in notifications/README.md.
import { PageHeader } from "@platform/ui";
import { useEffect, useRef } from "react";
import { ApiError, type NotificationsApi, tellTheMenu } from "./api";
import { SITE, TITLE_ID } from "./settings";
import { FALLBACK_PATH, pathToOpen } from "./sw/logic";

/** Where the page for one notification is, its id after it. */
export const OPEN_PREFIX = "/notifications/open/";

export type OpenProps = {
	/** The notification's id, from the address. */
	id: string;
	/** The address's query, whose `path` is where to go when marking it fails. */
	search: string;
	api: NotificationsApi;
	/** Replaces the page with the path, `location.replace` in the browser. */
	go(path: string): void;
};

/**
 * Where to go once the notification is marked, or marking it failed: the path the service
 * answers; the list, for an id that is unknown or another's; and otherwise the path beside the
 * id, so the owner still reaches what it is about. A session that ran out is left to the
 * refresh the call started. Only ever a path on the platform, the list when it is not one.
 */
export async function destination(
	api: NotificationsApi,
	id: string,
	search: string,
): Promise<string | null> {
	try {
		const marked = await api.markOne(id);
		// So the page it goes to asks the menu's number anew, with this one read.
		tellTheMenu();
		return pathToOpen(marked.path);
	} catch (error) {
		if (error instanceof ApiError && error.status === 401) return null;
		if (error instanceof ApiError && error.status === 404) return FALLBACK_PATH;
		return pathToOpen(new URLSearchParams(search).get("path"));
	}
}

export function Open({ id, search, api, go }: OpenProps) {
	// Once, though StrictMode runs an effect twice in development.
	const started = useRef(false);
	useEffect(() => {
		if (started.current) return;
		started.current = true;
		void destination(api, id, search).then((path) => {
			if (path !== null) go(path);
		});
	}, [api, id, search, go]);

	return (
		<main className="page" aria-labelledby={TITLE_ID}>
			<PageHeader
				title="Notifications"
				site={SITE}
				titleId={TITLE_ID}
				lede="Opening what the notification is about…"
			/>
		</main>
	);
}
