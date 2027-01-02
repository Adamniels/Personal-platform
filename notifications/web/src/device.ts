// This device's side of notifications: what the browser can do, and turning them on, behind one
// interface so the page's tests stand in for the browser. See "Devices" in
// notifications/README.md.

/** The service worker, and the scope it is registered for. */
export const WORKER = "/notifications/sw.js";
export const SCOPE = "/notifications/";

/** A browser's push subscription as the service takes it, `PushSubscription.toJSON()`. */
export type SubscriptionJson = {
	endpoint: string;
	keys: { p256dh: string; auth: string };
};

/** What the page reads from and does with the browser it runs in. */
export type DeviceBrowser = {
	userAgent: string;
	/** More than 0 on a touch screen, which tells an iPad from a Mac, whose Safari names itself
	 * the same. */
	maxTouchPoints: number;
	/** Opened from the Home Screen, or installed, rather than in a browser's tab. */
	standalone: boolean;
	/** The Push API, the Notifications API and service workers are all there. */
	pushSupported: boolean;
	permission(): NotificationPermission;
	/** This browser's subscription for the platform, if it has one. */
	subscription(): Promise<SubscriptionJson | null>;
	/** Ends this browser's own subscription, if it has one, as removing this device does. */
	unsubscribe(): Promise<void>;
	/** Asks for the permission, which must follow a press, registers the service worker and
	 * subscribes with the service's key; a subscription made with another key is made anew.
	 * Null when the permission is not given. */
	subscribe(
		publicKey: string,
		fresh: boolean,
	): Promise<SubscriptionJson | null>;
};

/** What stands between this device and notifications, in the order the page says it. */
export type Readiness =
	| { kind: "home-screen" }
	| { kind: "unsupported" }
	| { kind: "denied"; apple: boolean }
	| { kind: "ready" };

/** An iPhone, iPod or iPad, an iPad's Safari included, which says it is a Mac. */
export function isApple(
	browser: Pick<DeviceBrowser, "userAgent" | "maxTouchPoints">,
): boolean {
	return (
		/iPhone|iPad|iPod/.test(browser.userAgent) ||
		(/Macintosh/.test(browser.userAgent) && browser.maxTouchPoints > 1)
	);
}

export function readiness(browser: DeviceBrowser): Readiness {
	if (!browser.pushSupported) {
		// On iOS and iPadOS from 16.4, only a web app on the Home Screen has push.
		return isApple(browser) && !browser.standalone
			? { kind: "home-screen" }
			: { kind: "unsupported" };
	}
	if (browser.permission() === "denied")
		return { kind: "denied", apple: isApple(browser) };
	return { kind: "ready" };
}

function keyBytes(base64url: string): Uint8Array<ArrayBuffer> {
	const base64 = base64url.replace(/-/g, "+").replace(/_/g, "/");
	const text = atob(base64 + "=".repeat((4 - (base64.length % 4)) % 4));
	return Uint8Array.from(text, (char) => char.charCodeAt(0));
}

function sameKey(
	key: ArrayBuffer | null | undefined,
	want: Uint8Array,
): boolean {
	if (!key) return false;
	const have = new Uint8Array(key);
	return (
		have.length === want.length && have.every((byte, i) => byte === want[i])
	);
}

function toJson(subscription: PushSubscription): SubscriptionJson {
	const json = subscription.toJSON();
	return {
		endpoint: json.endpoint ?? subscription.endpoint,
		keys: { p256dh: json.keys?.p256dh ?? "", auth: json.keys?.auth ?? "" },
	};
}

/** The browser the page runs in. */
export function realBrowser(): DeviceBrowser {
	const pushSupported =
		"serviceWorker" in navigator &&
		typeof window.PushManager !== "undefined" &&
		typeof window.Notification !== "undefined";
	return {
		userAgent: navigator.userAgent,
		maxTouchPoints: navigator.maxTouchPoints ?? 0,
		standalone:
			(navigator as Navigator & { standalone?: boolean }).standalone === true ||
			window.matchMedia("(display-mode: standalone)").matches,
		pushSupported,
		permission: () => (pushSupported ? Notification.permission : "default"),
		async subscription() {
			if (!pushSupported) return null;
			const registration = await navigator.serviceWorker.getRegistration(SCOPE);
			const subscription = await registration?.pushManager.getSubscription();
			return subscription ? toJson(subscription) : null;
		},
		async subscribe(publicKey, fresh) {
			const permission = await Notification.requestPermission();
			if (permission !== "granted") return null;
			// The registration the page gets back, never navigator.serviceWorker.ready, since the
			// page's own address may be outside the worker's scope.
			const registration = await navigator.serviceWorker.register(WORKER, {
				scope: SCOPE,
			});
			const key = keyBytes(publicKey);
			const existing = await registration.pushManager.getSubscription();
			if (
				existing &&
				(fresh || !sameKey(existing.options.applicationServerKey, key))
			) {
				await existing.unsubscribe();
			} else if (existing) {
				return toJson(existing);
			}
			return toJson(
				await registration.pushManager.subscribe({
					userVisibleOnly: true,
					applicationServerKey: key,
				}),
			);
		},
		async unsubscribe() {
			if (!pushSupported) return;
			const registration = await navigator.serviceWorker.getRegistration(SCOPE);
			await (await registration?.pushManager.getSubscription())?.unsubscribe();
		},
	};
}
