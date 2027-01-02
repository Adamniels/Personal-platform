// The notification service's page, /notifications: its header, in the platform's frame, which
// index.html draws around it. The list of what the platform told the owner comes with a later
// card, see notifications/README.md.
import { PageHeader } from "@platform/ui";

/** What the browser tab says after the page's title. */
export const SITE = "Platform";

/** The page title's id, which names the page's `main`. */
export const TITLE_ID = "page-title";

export function App() {
	return (
		<main className="page" aria-labelledby={TITLE_ID}>
			<PageHeader title="Notifications" site={SITE} titleId={TITLE_ID} />
		</main>
	);
}
