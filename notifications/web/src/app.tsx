// The notification service's pages, each in the platform's frame, which index.html draws around
// it: /notifications, the list of what the platform told the owner; /notifications/settings,
// "Notification settings"; and /notifications/open/<id>, where a notification on a device leads.
// See "The page" in notifications/README.md.
import { type NotificationsApi, api as service } from "./api";
import { realBrowser } from "./device";
import { List, SETTINGS_PATH } from "./list";
import { OPEN_PREFIX, Open } from "./open";
import { Settings, SITE, TITLE_ID } from "./settings";

export { SETTINGS_PATH, SITE, TITLE_ID };

/** Replaces this page with the path, so going back does not open it again. */
const replace = (path: string) => window.location.replace(path);

export function App({
	path = window.location.pathname,
	search = window.location.search,
	api = service,
}: {
	path?: string;
	search?: string;
	api?: NotificationsApi;
}) {
	if (path === SETTINGS_PATH) {
		return <Settings api={api} browser={realBrowser()} />;
	}
	if (path.startsWith(OPEN_PREFIX)) {
		return (
			<Open
				id={path.slice(OPEN_PREFIX.length)}
				search={search}
				api={api}
				go={replace}
			/>
		);
	}
	return <List api={api} />;
}
