// The notification service's service worker, built to /notifications/sw.js, scope
// /notifications/. It handles push and notificationclick only, and has no fetch handler, so it
// never stands between the browser and the platform. See "The service worker" in
// notifications/README.md.
import { notificationFrom, openPath, readData } from "./logic";

type PushEventLike = Event & {
	data: { json(): unknown } | null;
	waitUntil(promise: Promise<unknown>): void;
};
type ClickEventLike = Event & {
	notification: Notification;
	waitUntil(promise: Promise<unknown>): void;
};
type WorkerScope = {
	registration: ServiceWorkerRegistration;
	clients: Parameters<typeof openPath>[0];
	location: Location;
	addEventListener(
		type: "push",
		listener: (event: PushEventLike) => void,
	): void;
	addEventListener(
		type: "notificationclick",
		listener: (event: ClickEventLike) => void,
	): void;
};

const worker = self as unknown as WorkerScope;

worker.addEventListener("push", (event) => {
	// Every push shows a notification.
	const { title, options } = notificationFrom(readData(event.data));
	event.waitUntil(worker.registration.showNotification(title, options));
});

worker.addEventListener("notificationclick", (event) => {
	event.notification.close();
	event.waitUntil(
		openPath(
			worker.clients,
			worker.location.origin,
			event.notification.data?.path,
		),
	);
});
