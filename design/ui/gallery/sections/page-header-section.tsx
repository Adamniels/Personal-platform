import { Badge, Button, PageHeader, Status } from "../../src";
import { Note, Row, Section } from "./section";

/** The page header of a page in the menu, with its line and an action; of a
 * thing deeper than the menu, with its path, a status and actions; and a
 * title long enough to wrap. */
export function PageHeaderSection() {
	return (
		<Section title="Page header" wide>
			<Row label="A page in the menu" stack>
				<PageHeader
					level={2}
					title="Profile"
					lede="What the platform knows about you. Correct anything that is wrong."
					actions={<Button>Add an entry</Button>}
				/>
			</Row>
			<Row label="A thing with a written title, under a page" stack>
				<PageHeader
					level={2}
					kind="item"
					path={[{ label: "Knowledge", href: "#page-header" }]}
					title="Compilers"
					status={<Badge>Provisional</Badge>}
					actions={
						<>
							<Button>Promote</Button>
							<Button>Place under…</Button>
						</>
					}
					// The gallery is one page, so the path's link goes nowhere.
					onNavigate={() => {}}
				/>
			</Row>
			<Row label="A long title, as written" stack>
				<PageHeader
					level={2}
					kind="item"
					title="Keep the review queue in Postgres rather than a second store, and read it with one query"
					status={<Status tone="idle">Replaced</Status>}
				/>
			</Row>
			<Note>
				On a page the title is its one h1, and a page has one path at most;
				here, inside the gallery's page, each title is an h2. The focus comes to
				the title, with no ring, when a page opens within an application.
			</Note>
		</Section>
	);
}
