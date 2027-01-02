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

/** What the page calls, so its tests stand in for the service. */
export type NotificationsApi = {
	devices(): Promise<Device[]>;
	pushKey(): Promise<string>;
	turnOn(subscription: SubscriptionJson): Promise<Device>;
	sendTest(id: string): Promise<Device>;
};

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
): Promise<T> {
	const response = await fetch(`/notifications/api${path}`, {
		method,
		headers: body === undefined ? {} : { "Content-Type": "application/json" },
		body: body === undefined ? undefined : JSON.stringify(body),
	});
	if (response.status === 401) {
		// The session ended: the core's refresh brings the owner back here.
		window.location.assign(
			`/auth/refresh?return_to=${encodeURIComponent(window.location.pathname)}`,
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
	return (await response.json()) as T;
}

export const api: NotificationsApi = {
	devices: () => call<Device[]>("GET", "/devices"),
	pushKey: async () =>
		(await call<{ public_key: string }>("GET", "/push-key")).public_key,
	turnOn: (subscription) => call<Device>("POST", "/devices", subscription),
	sendTest: (id) => call<Device>("POST", `/devices/${id}/test`),
};
