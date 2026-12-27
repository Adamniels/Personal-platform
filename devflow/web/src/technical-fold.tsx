// "Technical details", folded and closed as its page opens, wherever a page keeps its technical
// parts out of the way without taking them away: a card's page, a feature's page, a project's
// workers and a machine's row. One component, so its words and its look cannot differ from page
// to page. See "What matters is first" in the feature that made the menu, and the pages in
// devflow/README.md.
import type { ReactNode } from "react";
import styles from "./technical-fold.module.css";

export function TechnicalFold({
	children,
	compact = false,
	className,
}: {
	children: ReactNode;
	/** At caption size, for a fold that sits in a row, as a machine's does. */
	compact?: boolean;
	/** Its place on the page, such as the space above it. */
	className?: string;
}) {
	const classes = [styles.fold, compact && styles.compact, className]
		.filter(Boolean)
		.join(" ");
	return (
		<details className={classes}>
			<summary className={styles.summary}>Technical details</summary>
			<div className={styles.body}>{children}</div>
		</details>
	);
}
