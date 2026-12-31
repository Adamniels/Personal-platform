// The one way to add something to Memory: a form that asks first what it is, About you, a rule,
// what is going on now, something that happened or a decision, each with the line that says what
// it means, and then asks for what that kind needs. About you's Add offers every kind; a
// category's "+ Add", Rules' "Add rule" and History's "Add" open it with their kind chosen. What
// is saved shows where it belongs, and where that is another page the toast says so and goes there.
import { Select, TextArea, useToast } from "@platform/ui";
import { useEffect, useId, useRef, useState } from "react";
import { navigate, usePathname } from "../address";
import { useAddDecision, useAddHappened } from "../history/queries";
import { Rejected } from "../history/rejected";
import { occurredAt, today, type WhenDraft } from "../history/when";
import { WhenFields } from "../history/when-fields";
import { useAddState } from "../now/queries";
import { CATEGORIES } from "../profile/categories";
import { SubjectFields } from "../subjects/subject-fields";
import { NO_SUBJECTS, subjectsOf } from "../subjects/subjects";
import styles from "./add-form.module.css";
import { useAddEntry } from "./entries";
import { EntryForm } from "./entry-form";

export type AddKind = "about" | "rule" | "now" | "happened" | "decision";

type KindInfo = {
	key: AddKind;
	label: string;
	line: string;
	/** The text area's label for this kind. */
	field: string;
	/** What is said when Save is pressed with no text. */
	emptyError: string;
	/** The page it shows on, and that page's name. */
	page: string;
	pageName: string;
};

/** The kinds, in the order they are offered, each with its line. */
export const ADD_KINDS: readonly KindInfo[] = [
	{
		key: "about",
		label: "About you",
		line: "Who you are, your goals, values, interests, preferences or how you work.",
		field: "New entry",
		emptyError: "Write the entry first",
		page: "/brain",
		pageName: "About you",
	},
	{
		key: "rule",
		label: "Rule",
		line: "How agents should work with you. It holds until you retire it.",
		field: "New rule",
		emptyError: "Write the rule first",
		page: "/brain/rules",
		pageName: "Rules",
	},
	{
		key: "now",
		label: "Going on now",
		line: "Something true now. You are asked again if nothing supports it for 60 days.",
		field: "What is going on",
		emptyError: "Write what is going on first",
		page: "/brain",
		pageName: "About you",
	},
	{
		key: "happened",
		label: "Happened",
		line: "Something that happened, with when. It stays true.",
		field: "What happened",
		emptyError: "Write what happened first",
		page: "/brain/history",
		pageName: "History",
	},
	{
		key: "decision",
		label: "Decision",
		line: "What you decided and why.",
		field: "What was decided",
		emptyError: "Write what was decided first",
		page: "/brain/history",
		pageName: "History",
	},
];

/** Every kind, as About you's Add offers them. */
export const EVERY_KIND: readonly AddKind[] = ADD_KINDS.map(({ key }) => key);

function infoOf(kind: AddKind): KindInfo {
	return (
		ADD_KINDS.find(({ key }) => key === kind) ?? (ADD_KINDS[0] as KindInfo)
	);
}

/** The form's accessible name, wherever it opens. */
export const ADD_FORM_NAME = "Add to memory";

export type AddFormProps = {
	/** The kinds offered, in ADD_KINDS' order; with one, none is asked. */
	kinds: readonly AddKind[];
	/** The kind chosen as it opens. */
	kind: AddKind;
	/** The profile category chosen as it opens, for About you. */
	category?: string;
	/** Whether the kind choice takes focus as it opens, rather than the text,
	 * where the kind is still to be chosen. */
	focusKind?: boolean;
	onClose: () => void;
};

export function AddForm({
	kinds,
	kind: initialKind,
	category: initialCategory = "",
	focusKind = false,
	onClose,
}: AddFormProps) {
	const toast = useToast();
	const pathname = usePathname();
	const addEntry = useAddEntry();
	const addState = useAddState();
	const addHappened = useAddHappened();
	const addDecision = useAddDecision();

	const [kind, setKind] = useState<AddKind>(initialKind);
	const [category, setCategory] = useState(initialCategory);
	const [categoryError, setCategoryError] = useState<string | undefined>();
	const [subjects, setSubjects] = useState(NO_SUBJECTS);
	// A day is asked for what happened, and left empty, since only the owner
	// knows it; a decision is today unless said.
	const [happenedWhen, setHappenedWhen] = useState<WhenDraft>({
		precision: "day",
	});
	const [decidedWhen, setDecidedWhen] = useState<WhenDraft>({
		precision: "day",
		day: today(),
	});
	const [whenError, setWhenError] = useState<string | undefined>();
	const [reasoning, setReasoning] = useState("");
	const [reasoningError, setReasoningError] = useState<string | undefined>();
	const [rejected, setRejected] = useState<string[]>([""]);

	const info = infoOf(kind);
	const when = kind === "decision" ? decidedWhen : happenedWhen;

	function validate(): boolean {
		if (kind === "about") {
			const chosen = category !== "";
			setCategoryError(chosen ? undefined : "Choose a category");
			return chosen;
		}
		if (kind === "happened") {
			const dated = occurredAt(happenedWhen) !== undefined;
			setWhenError(dated ? undefined : "Say when it happened");
			return dated;
		}
		if (kind === "decision") {
			const reasoned = reasoning.trim() !== "";
			const dated = occurredAt(decidedWhen) !== undefined;
			setReasoningError(reasoned ? undefined : "Say why it was decided");
			setWhenError(dated ? undefined : "Say when it was decided");
			return reasoned && dated;
		}
		return true;
	}

	async function save(content: string) {
		if (kind === "about") {
			await addEntry.mutateAsync({ kind: "profile", category, content });
		} else if (kind === "rule") {
			await addEntry.mutateAsync({ kind: "rule", content });
		} else if (kind === "now") {
			await addState.mutateAsync({ content, ...subjectsOf(subjects) });
		} else if (kind === "happened") {
			const at = occurredAt(happenedWhen);
			if (at === undefined) return;
			await addHappened.mutateAsync({
				content,
				occurred_at: at,
				occurred_precision: happenedWhen.precision,
				...subjectsOf(subjects),
			});
		} else {
			const at = occurredAt(decidedWhen);
			if (at === undefined) return;
			await addDecision.mutateAsync({
				content,
				details: {
					reasoning: reasoning.trim(),
					rejected: rejected
						.map((option) => option.trim())
						.filter((option) => option !== ""),
				},
				occurred_at: at,
				occurred_precision: decidedWhen.precision,
				...subjectsOf(subjects),
			});
		}
		onClose();
		const said = kind === "decision" ? "Decision saved" : "Entry saved";
		// Saved on another page: the toast says where, and goes there.
		if (info.page !== pathname.replace(/\/$/, "")) {
			toast.success(`${said} on ${info.pageName}`, {
				label: `Go to ${info.pageName}`,
				onAction: () => navigate(info.page),
			});
		} else {
			toast.success(said);
		}
	}

	return (
		<EntryForm
			name={ADD_FORM_NAME}
			label={info.field}
			emptyError={info.emptyError}
			focusText={!focusKind}
			validate={validate}
			onSave={save}
			onCancel={onClose}
			after={
				kind === "about" || kind === "rule" ? undefined : (
					<>
						{kind === "decision" ? (
							<>
								<TextArea
									label="Why"
									rows={3}
									value={reasoning}
									error={reasoningError}
									onChange={(event) => {
										setReasoning(event.target.value);
										setReasoningError(undefined);
									}}
								/>
								<Rejected value={rejected} onChange={setRejected} />
							</>
						) : null}
						{kind === "happened" || kind === "decision" ? (
							<WhenFields
								legend={
									kind === "decision"
										? "When it was decided"
										: "When it happened"
								}
								value={when}
								error={whenError}
								onChange={(next) => {
									if (kind === "decision") setDecidedWhen(next);
									else setHappenedWhen(next);
									setWhenError(undefined);
								}}
							/>
						) : null}
						<SubjectFields value={subjects} onChange={setSubjects} />
					</>
				)
			}
		>
			{kinds.length > 1 ? (
				<KindChoice
					kinds={kinds}
					value={kind}
					focus={focusKind}
					onChange={(next) => {
						setKind(next);
						setWhenError(undefined);
					}}
				/>
			) : (
				<p className={styles.only}>{info.line}</p>
			)}
			{kind === "about" ? (
				<Select
					label="Category"
					value={category}
					error={categoryError}
					onChange={(event) => {
						setCategory(event.target.value);
						setCategoryError(undefined);
					}}
				>
					<option value="" disabled>
						Choose a category
					</option>
					{CATEGORIES.map(({ key, label }) => (
						<option key={key} value={key}>
							{label}
						</option>
					))}
				</Select>
			) : null}
		</EntryForm>
	);
}

/** What it is: a radio for each kind offered, its name and, under it, the
 * line that says what it means. The whole row chooses it. */
function KindChoice({
	kinds,
	value,
	focus,
	onChange,
}: {
	kinds: readonly AddKind[];
	value: AddKind;
	focus: boolean;
	onChange: (kind: AddKind) => void;
}) {
	const group = useId();
	const chosen = useRef<HTMLInputElement>(null);

	// Only as it opens: a kind chosen later keeps the focus where it is.
	// biome-ignore lint/correctness/useExhaustiveDependencies: see above
	useEffect(() => {
		if (focus) chosen.current?.focus();
	}, []);

	return (
		<fieldset className={styles.kinds}>
			<legend className={styles.legend}>What is it?</legend>
			{ADD_KINDS.filter(({ key }) => kinds.includes(key)).map((kind) => (
				<label key={kind.key} className={styles.kind}>
					<input
						ref={kind.key === value ? chosen : undefined}
						type="radio"
						name={group}
						value={kind.key}
						checked={kind.key === value}
						aria-labelledby={`${group}-${kind.key}`}
						aria-describedby={`${group}-${kind.key}-line`}
						onChange={() => onChange(kind.key)}
					/>
					<span className={styles.words}>
						<span id={`${group}-${kind.key}`} className={styles.name}>
							{kind.label}
						</span>
						<span id={`${group}-${kind.key}-line`} className={styles.line}>
							{kind.line}
						</span>
					</span>
				</label>
			))}
		</fieldset>
	);
}
