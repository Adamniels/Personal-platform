// The Rules section: the owner's standing rules, global by construction. A rule exists only
// because the owner typed it here, so it applies at once, as "Standing rules are created
// deliberately, conversation instructions are temporary" in Brain/docs/trust-model.md has it.
// "Add rule" opens the add form, src/entries/add-form.tsx, with Rule chosen.
import { Button, EmptyState } from "@platform/ui";
import { useState } from "react";
import { AddForm } from "../entries/add-form";
import { useEntries } from "../entries/entries";
import styles from "../entries/entries.module.css";
import { EntryList } from "../entries/entry-list";
import section from "../entries/section.module.css";
import { MemoryHeader } from "../page-header";

export const RULES_LEDE =
	"How the platform and its agents should work with you. A rule applies everywhere, at once.";

export function Rules() {
	const [adding, setAdding] = useState(false);
	return (
		<>
			<MemoryHeader
				title="Rules"
				lede={RULES_LEDE}
				actions={
					<Button kind="primary" onClick={() => setAdding(true)}>
						Add rule
					</Button>
				}
			/>
			<div className={section.section}>
				{adding ? (
					<div className={`${section.panel} ${section.form}`}>
						<AddForm
							kinds={["rule"]}
							kind="rule"
							onClose={() => setAdding(false)}
						/>
					</div>
				) : null}
				<RuleList />
			</div>
		</>
	);
}

function RuleList() {
	const rules = useEntries("rule");

	if (rules.isPending) {
		return <p className={styles.none}>Loading the rules…</p>;
	}
	if (rules.isError) {
		return (
			<EmptyState
				title="The rules could not be loaded"
				detail="Reload the page to try again."
			/>
		);
	}
	return (
		<EntryList
			entries={rules.data}
			className={section.panel}
			labels={{ field: "Rule", emptyError: "Write the rule first" }}
			empty={
				<EmptyState
					title="No rules yet"
					detail="A rule you add here applies everywhere, at once."
				/>
			}
		/>
	);
}
