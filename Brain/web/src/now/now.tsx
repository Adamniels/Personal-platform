// What is going on now, the owner's active states, as "Current state" in Brain/docs/knowledge-model.md
// has it, listed under "Right now" on About you. A state is a claim about now, so one nothing has
// supported for sixty days asks whether it still holds, "Confidence, currency and status are three
// different things" in Brain/docs/trust-model.md; one press of Still true confirms it.
import { Button, Status, useToast } from "@platform/ui";
import { type ReactNode, useState } from "react";
import styles from "../entries/entries.module.css";
import { EntryForm } from "../entries/entry-form";
import { EntryList } from "../entries/entry-list";
import { SubjectBadges, SubjectFields } from "../subjects/subject-fields";
import { NO_SUBJECTS, subjectsOf } from "../subjects/subjects";
import { confirmedLabel } from "./confirmed";
import { type NowEntry, useAddState, useConfirm } from "./queries";

/** The active states, newest support first, each with its subjects, when it
 * was last confirmed, and Still true when nothing has supported it for sixty
 * days. */
export function NowEntries({
	entries,
	className,
	empty,
}: {
	entries: readonly NowEntry[];
	className?: string;
	empty: ReactNode;
}) {
	const confirm = useConfirm();
	return (
		<EntryList<NowEntry>
			entries={entries}
			className={className}
			labels={{ field: "Entry", emptyError: "Write the entry first" }}
			empty={empty}
			meta={(entry) => (
				<>
					<SubjectBadges topics={entry.topics} entities={entry.entities} />
					<time className={styles.when} dateTime={entry.lastSupportedAt}>
						{confirmedLabel(new Date(entry.lastSupportedAt))}
					</time>
					{entry.stale ? <Status tone="needs-you">Still true?</Status> : null}
				</>
			)}
			actions={(entry, focusEdit) =>
				entry.stale ? (
					<Button
						onClick={() =>
							confirm
								.mutateAsync(entry.id)
								.then(focusEdit)
								// A failure has raised its toast already.
								.catch(() => undefined)
						}
						disabled={confirm.isPending}
					>
						Still true
					</Button>
				) : null
			}
		/>
	);
}

/** Adds what is going on, with a topic and a named thing when given. */
export function AddStateForm({ onClose }: { onClose: () => void }) {
	const add = useAddState();
	const toast = useToast();
	const [subjects, setSubjects] = useState(NO_SUBJECTS);

	async function save(content: string) {
		await add.mutateAsync({ content, ...subjectsOf(subjects) });
		onClose();
		toast.success("Entry saved");
	}

	return (
		<EntryForm
			name="Add what is going on"
			label="What is going on"
			emptyError="Write what is going on first"
			after={<SubjectFields value={subjects} onChange={setSubjects} />}
			onSave={save}
			onCancel={onClose}
		/>
	);
}
