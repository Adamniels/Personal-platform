// The notification service's pages: /notifications/settings, "Notification settings", and
// /notifications, which leads there until the list of what the platform told the owner comes,
// each in the platform's frame, which index.html draws around it. See "The page" in
// notifications/README.md.
import { Card, PageHeader } from "@platform/ui";
import { api } from "./api";
import { realBrowser } from "./device";
import { Settings, SITE, TITLE_ID } from "./settings";

export { SITE, TITLE_ID };

export const SETTINGS_PATH = "/notifications/settings";

export function App({ path = window.location.pathname }: { path?: string }) {
	if (path === SETTINGS_PATH) {
		return <Settings api={api} browser={realBrowser()} />;
	}
	return (
		<main className="page" aria-labelledby={TITLE_ID}>
			<PageHeader title="Notifications" site={SITE} titleId={TITLE_ID} />
			<Card title="Notifications on your devices">
				<p>
					Turn on notifications on this device, and send yourself a test, in{" "}
					<a href={SETTINGS_PATH}>Notification settings</a>.
				</p>
			</Card>
		</main>
	);
}
