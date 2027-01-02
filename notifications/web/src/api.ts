// The notification service's API, as this page calls it. See "What it serves" in
// notifications/README.md.
import type { SubscriptionJson } from "./device";

/** A device as the API answers it. */
export type Device = {
	id: string;
	name: string;
	added_at: string;
	last_sent_at: string | null;
	off_at: string | null;
};

/** A notification in the owner's list: one sent to him in the last 30 days. */
export type Listed = {
	id: string;
	title: string;
	body: string;
	/** Where a press leads, a path on the platform. */
	path: string;
	source_name: string;
	group_name: string;
	sent_at: string;
	/** Null while it is new. */
	read_at: string | null;
};

/** A page of the list, newest first, and whether older ones follow. */
export type ListPage = { notifications: Listed[]; more: boolean };

/** A group as the owner chooses it: whether he is told about it, on every device. */
export type ChosenGroup = {
	/** The source's own name, such as "devflow", which the choice is made under. */
	source: string;
	key: string;
	name: string;
	description: string;
	/** His choice, or the source's default until he chooses. */
	on: boolean;
};

/** One part of "What you are told about": every source of one display name. */
export type GroupPart = { name: string; groups: ChosenGroup[] };

/** What the page calls, so its tests stand in for the service. */
export type NotificationsApi = {
	devices(): Promise<Device[]>;
	pushKey(): Promise<string>;
	turnOn(subscription: SubscriptionJson): Promise<Device>;
	sendTest(id: string): Promise<Device>;
	/** Removes a device: nothing more is sent to it. */
	removeDevice(id: string): Promise<void>;
	/** Every group on offer, one part per display name, in alphabetical order. */
	groups(): Promise<GroupPart[]>;
	/** Turns a group on or off, for every device, and answers it as now shown. */
	choose(source: string, key: string, on: boolean): Promise<ChosenGroup>;
	/** The newest 50, or the 50 before the one with the id given. */
	list(before?: string): Promise<ListPage>;
	/** Marks read every one up to the newest the page showed. */
	markShown(upTo: string): Promise<void>;
	/** Marks one read, as opening it does, and answers it. */
	markOne(id: string): Promise<Listed>;
};

/**
 * The event that makes the menu, `<platform-nav>` from /design/nav.js, forget the number of new
 * notifications it remembered for a minute and ask again. The page dispatches it once it has
 * marked something read, so the bell is right at once.
 */
export const MENU_ASKS_AGAIN = "platform-nav-attention";

/** Tells the menu what is new has changed, see {@link MENU_ASKS_AGAIN}. */
export function tellTheMenu(): void {
	window.dispatchEvent(new Event(MENU_ASKS_AGAIN));
}

/** A refusal, with the problem document's detail when it has one. */
export class ApiError extends Error {
	constructor(
		readonly status: number,
		message: string,
	) {
		super(message);
	}
}

async function call<T>(
	method: string,
	path: string,
	body?: unknown,
	keepalive = false,
): Promise<T> {
	const response = await fetch(`/notifications/api${path}`, {
		method,
		keepalive,
		headers: body === undefined ? {} : { "Content-Type": "application/json" },
		body: body === undefined ? undefined : JSON.stringify(body),
	});
	if (response.status === 401) {
		// The session ended: the core's refresh brings the owner back here.
		window.location.assign(
			`/auth/refresh?return_to=${encodeURIComponent(window.location.pathname + window.location.search)}`,
		);
		throw new ApiError(401, "Your session ended.");
	}
	if (!response.ok) {
		const problem = (await response.json().catch(() => null)) as {
			detail?: string;
		} | null;
		throw new ApiError(
			response.status,
			problem?.detail ??
				`The notification service answered ${response.status}.`,
		);
	}
	if (response.status === 204) return undefined as T;
	return (await response.json()) as T;
}

export const api: NotificationsApi = {
	devices: () => call<Device[]>("GET", "/devices"),
	pushKey: async () =>
		(await call<{ public_key: string }>("GET", "/push-key")).public_key,
	turnOn: (subscription) => call<Device>("POST", "/devices", subscription),
	sendTest: (id) => call<Device>("POST", `/devices/${id}/test`),
	removeDevice: (id) =>
		call<void>("DELETE", `/devices/${encodeURIComponent(id)}`),
	groups: async () =>
		(await call<{ sources: GroupPart[] }>("GET", "/groups")).sources,
	choose: (source, key, on) =>
		call<ChosenGroup>(
			"PUT",
			`/groups/${encodeURIComponent(source)}/${encodeURIComponent(key)}`,
			{ on },
		),
	list: (before) =>
		call<ListPage>(
			"GET",
			before === undefined
				? "/notifications"
				: `/notifications?before=${encodeURIComponent(before)}`,
		),
	// Kept alive, so a press on a row that leaves the page as it is sent does not end it.
	markShown: (upTo) =>
		call<void>("POST", "/notifications/read", { up_to: upTo }, true),
	markOne: (id) =>
		call<Listed>("POST", `/notifications/${encodeURIComponent(id)}/read`),
};
