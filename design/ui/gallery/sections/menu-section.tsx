import { useState } from "react";
import {
	Menu,
	MenuGroup,
	MenuItem,
	MenuLink,
	MenuRadio,
	MenuSeparator,
} from "../../src";
import { Note, Row, Section } from "./section";
import styles from "./section.module.css";

const PRIORITIES = ["High", "Normal", "Low"];

/** A card's menu, with actions, a group of choices and a link, and one
 * whose action is under way. */
export function MenuSection() {
	const [chosen, setChosen] = useState("Nothing chosen yet.");
	const [priority, setPriority] = useState("Normal");
	return (
		<Section title="Menu">
			<Row label="A card's actions">
				<div className={styles.end}>
					<Menu label="Actions for #560">
						<MenuItem onSelect={() => setChosen("Released #560.")}>
							Release
						</MenuItem>
						<MenuItem onSelect={() => setChosen("#560 is back in Backlog.")}>
							Back to Backlog
						</MenuItem>
						<MenuItem onSelect={() => setChosen("Marked #560 for review.")}>
							Mark for my review
						</MenuItem>
						<MenuSeparator />
						<MenuGroup label="Priority">
							{PRIORITIES.map((each) => (
								<MenuRadio
									key={each}
									checked={priority === each}
									onSelect={() => {
										setPriority(each);
										setChosen(`#560 is now ${each.toLowerCase()} priority.`);
									}}
								>
									{each}
								</MenuRadio>
							))}
						</MenuGroup>
						<MenuSeparator />
						<MenuLink href="#menu" onClick={(event) => event.preventDefault()}>
							Open on GitHub
						</MenuLink>
					</Menu>
				</div>
			</Row>
			<p aria-live="polite">{chosen}</p>
			<Row label="Under way">
				<div className={styles.end}>
					<Menu label="Actions for #561" busy>
						<MenuItem onSelect={() => {}}>Hold</MenuItem>
					</Menu>
				</div>
			</Row>
			<Note>
				Escape, Tab, choosing and a press outside close it. The arrow keys, Home
				and End move between the items.
			</Note>
		</Section>
	);
}
