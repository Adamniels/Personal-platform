// The service worker's own functions, /notifications/sw.js, kept apart from its listeners in
// worker.ts so they are tested without a worker. See "The service worker" in
// notifications/README.md.

/** Where a press opens when a message's path is not a path on the platform. */
export const FALLBACK_PATH = "/notifications";

/** The platform's icon, beside a notification where the system shows one. */
export const ICON = "/design/icons/icon-192.png";

/** What every push shows: a message from the notification service, or, for one it cannot read,
 * a notification all the same, since iOS takes the permission away from an app that stays
 * silent. */
export type Shown = {
	title: string;
	options: NotificationOptions & { data: { path: string } };
};

/** The notification a push's data shows. Its id is the `tag`, so the same one delivered twice
 * shows once. */
export function notificationFrom(data: unknown): Shown {
	const message =
		typeof data === "object" && data !== null
			? (data as Record<string, unknown>)
			: {};
	const text = (value: unknown) =>
		typeof value === "string" && value.trim() !== "" ? value : null;
	const id = text(message.id);
	return {
		title: text(message.title) ?? "Platform",
		options: {
			body: text(message.body) ?? "Something new on the platform.",
			icon: ICON,
			...(id ? { tag: id } : {}),
			data: { path: pathToOpen(message.path) },
		},
	};
}

/** The push's data as JSON, or null when it has none or it is not JSON. */
export function readData(
	data: { json(): unknown } | null | undefined,
): unknown {
	try {
		return data ? data.json() : null;
	} catch {
		return null;
	}
}

/**
 * The path a press opens: the message's, when it begins with exactly one `/` and holds no
 * backslash, control character or whitespace, which a browser could read as another host, and
 * {@link FALLBACK_PATH} otherwise. So a press only ever opens the platform.
 */
export function pathToOpen(path: unknown): string {
	if (typeof path !== "string" || path.length > 2000) return FALLBACK_PATH;
	if (!path.startsWith("/") || path.startsWith("//")) return FALLBACK_PATH;
	// biome-ignore lint/suspicious/noControlCharactersInRegex: control characters are what it refuses.
	if (/[\\\s\u0000-\u001f\u007f-\u009f]/u.test(path)) return FALLBACK_PATH;
	return path;
}

/** The part of `Clients` a press needs, so a test stands in for it. */
export type WindowLike = {
	url: string;
	focus(): Promise<unknown>;
	navigate?(url: string): Promise<unknown>;
};

export type ClientsLike = {
	matchAll(options: {
		type: "window";
		includeUncontrolled: boolean;
	}): Promise<readonly WindowLike[]>;
	openWindow(url: string): Promise<unknown>;
};

/**
 * Focuses the platform's open window at the path, or opens one: a window already there is
 * focused, one this worker controls is taken there, and otherwise a new one opens. A window it
 * does not control cannot be moved, so that one is left as it is.
 */
export async function openPath(
	clients: ClientsLike,
	origin: string,
	path: unknown,
): Promise<void> {
	const url = new URL(pathToOpen(path), origin).href;
	const windows = (
		await clients.matchAll({ type: "window", includeUncontrolled: true })
	).filter((client) => new URL(client.url).origin === origin);
	const there = windows.find((client) => client.url === url);
	if (there) {
		await there.focus();
		return;
	}
	for (const client of windows) {
		if (!client.navigate) continue;
		try {
			await client.navigate(url);
			await client.focus();
			return;
		} catch {
			// Not this worker's: try the next, then a new window.
		}
	}
	await clients.openWindow(url);
}
