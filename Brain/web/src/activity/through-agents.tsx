// About you's quiet line on what came through an agent: "N changes came through an agent in the
// last 7 days · See them", leading to Activity filtered to them, and nothing when there are none.
// It counts the changes in up to a page of the brain's events, a correction once, and says
// "N+" when that page came back full. Nothing about it is amber,
// since the owner approved each change in the chat it came from.
import { Link } from "../link";
import layout from "./activity.module.css";
import { activityPath } from "./by";
import { AGENT_DAYS, useThroughAgents } from "./queries";

export function ThroughAgentsLine() {
	const lately = useThroughAgents();
	// Loading, failed or none: the line is not there. A failure is a toast,
	// as every failed query's is.
	if (!lately.data || lately.data.count === 0) return null;
	const { count, more } = lately.data;
	const changes = more
		? `${count}+ changes`
		: `${count} ${count === 1 ? "change" : "changes"}`;
	return (
		<p className={layout.lately}>
			{changes} came through an agent in the last {AGENT_DAYS} days ·{" "}
			<Link className={layout.link} href={activityPath("agent")}>
				See them
			</Link>
		</p>
	);
}
