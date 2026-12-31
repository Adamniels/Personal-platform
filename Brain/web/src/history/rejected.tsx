// What a decision was made over, as "Decisions" in Brain/docs/event-model.md has one: the lines of
// the add form's Decision, src/entries/add-form.tsx.
import { Button, TextField } from "@platform/ui";
import { useEffect, useRef, useState } from "react";
import layout from "./history.module.css";

/** As many rejected options as POST /items takes. */
const MOST_REJECTED = 20;

/** What was rejected, a line at a time: one field to start with, and Add
 * another for the next, which takes focus. An empty line is left out. */
export function Rejected({
	value,
	onChange,
}: {
	value: string[];
	onChange: (value: string[]) => void;
}) {
	const fields = useRef<(HTMLInputElement | null)[]>([]);
	const [added, setAdded] = useState(false);

	useEffect(() => {
		if (!added) return;
		fields.current[value.length - 1]?.focus();
		setAdded(false);
	}, [added, value.length]);

	return (
		<fieldset className={layout.group}>
			<legend className={layout.legend}>What was rejected</legend>
			{value.map((option, index) => (
				<TextField
					// The lines only grow, so an index is a line's identity.
					// biome-ignore lint/suspicious/noArrayIndexKey: see above
					key={index}
					ref={(field) => {
						fields.current[index] = field;
					}}
					label={`Option ${index + 1}`}
					autoComplete="off"
					value={option}
					onChange={(event) =>
						onChange(
							value.map((each, at) =>
								at === index ? event.target.value : each,
							),
						)
					}
				/>
			))}
			{value.length < MOST_REJECTED ? (
				<div>
					<Button
						kind="ghost"
						onClick={() => {
							onChange([...value, ""]);
							setAdded(true);
						}}
					>
						Add another
					</Button>
				</div>
			) : null}
		</fieldset>
	);
}
