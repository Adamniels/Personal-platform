// A project's values step, in its Setup panel: each variable its setup run listed, with why, whether
// it has a value and when it was given, a field to give one, and the values the owner added. A value
// is sent once, sealed by Dev flow, and never shown again: the page holds only what the owner is
// typing, and clears it once sent. See "Setting up a project" in devflow/README.md.
import { Button, Card, Status, TextField } from "@platform/ui";
import {
	type FormEvent,
	useCallback,
	useEffect,
	useRef,
	useState,
} from "react";
import { describe } from "./actions";
import type { GetAnswer } from "./api/client";
import { useFocusBack } from "./focus-back";
import styles from "./setup.module.css";
import own from "./values.module.css";

export type ProjectValueList = GetAnswer<"/projects/{id}/values">;
export type ProjectValueName = ProjectValueList["values"][number];

/** How the page reads and gives a project's values, Dev flow's API in the
 * page and a test's own in a test. */
export type ValuesApi = {
	loadValues: (id: string) => Promise<ProjectValueList>;
	/** Seals the value under the name; it is never answered again. */
	giveValue: (id: string, name: string, value: string) => Promise<void>;
	removeValue: (id: string, name: string) => Promise<void>;
};

export const VALUES_LINE =
	"Give each value this project's tests or its start need: a throwaway value, or a key made for the automation with a low limit, never production's. Every job that runs its code gets them, and Dev flow hides them in what it stores and posts. Once given, a value is never shown again.";
export const NOTHING_LISTED = "Its setup run listed no values.";
export const NOT_LOADED = "The values could not be read. Reload the page.";
export const ADDED = "You added it.";

const DATE_TIME = new Intl.DateTimeFormat("en-GB", {
	dateStyle: "medium",
	timeStyle: "short",
});

/** The values step: the names, each given or missing, and a way to add
 * one the setup run did not list. */
export function ValuesSection({
	id,
	loadValues,
	giveValue,
	removeValue,
	onChanged,
}: ValuesApi & {
	id: string;
	/** Reads the setup again, so the step's done shows what changed. */
	onChanged: () => Promise<unknown>;
}) {
	const [list, setList] = useState<ProjectValueList | null>();

	const reload = useCallback(
		() =>
			loadValues(id).then(
				(answer) => setList(answer),
				() => setList(null),
			),
		[id, loadValues],
	);

	useEffect(() => {
		void reload();
	}, [reload]);

	const changed = async () => {
		await reload();
		await onChanged();
	};

	if (list === undefined) return null;
	return (
		<section className={styles.run} aria-label="The values">
			<p className={styles.label}>The values</p>
			<p className={styles.line}>{VALUES_LINE}</p>
			{list === null ? (
				<p className={styles.error} role="alert">
					{NOT_LOADED}
				</p>
			) : (
				<>
					{list.values.some((value) => value.asked) ? null : (
						<p className={styles.muted}>{NOTHING_LISTED}</p>
					)}
					{list.values.length === 0 ? null : (
						<ul className={styles.values} aria-label="Values">
							{list.values.map((value) => (
								<ValueRow
									key={value.name}
									id={id}
									value={value}
									giveValue={giveValue}
									removeValue={removeValue}
									changed={changed}
								/>
							))}
						</ul>
					)}
					<AddValue id={id} giveValue={giveValue} changed={changed} />
				</>
			)}
		</section>
	);
}

/** One name: why it is needed, whether it has a value, and the field to
 * give or replace it, or why it cannot be given. */
function ValueRow({
	id,
	value,
	giveValue,
	removeValue,
	changed,
}: {
	id: string;
	value: ProjectValueName;
	giveValue: ValuesApi["giveValue"];
	removeValue: ValuesApi["removeValue"];
	changed: () => Promise<void>;
}) {
	const given = value.set_at !== null;
	const [replacing, setReplacing] = useState(false);
	const [opener, giveBack] = useFocusBack();
	const held = useRef<HTMLSpanElement>(null);
	const [error, setError] = useState<string | null>(null);
	const [removing, setRemoving] = useState(false);

	const remove = async () => {
		setRemoving(true);
		try {
			await removeValue(id, value.name);
			setError(null);
			await changed();
		} catch (failure) {
			setError(describe(failure));
		}
		setRemoving(false);
	};

	return (
		<li className={styles.value}>
			<p className={styles.line}>
				{value.problem !== null ? (
					<Status tone="failed">Cannot be given</Status>
				) : given ? (
					<Status tone="done">Given</Status>
				) : (
					<Status tone="needs-you">Missing</Status>
				)}
				<span
					ref={held}
					tabIndex={-1}
					className={`${styles.mono} ${own.holder}`}
				>
					{value.name}
				</span>
			</p>
			<p className={styles.muted}>{value.why ?? ADDED}</p>
			{value.problem === null ? null : (
				<p className={styles.muted}>
					The name {value.problem}, so it cannot be given here.
				</p>
			)}
			{value.set_at === null ? null : (
				<p className={styles.muted}>
					Given{" "}
					<time className={styles.mono} dateTime={value.set_at}>
						{DATE_TIME.format(new Date(value.set_at))}
					</time>
					.
				</p>
			)}
			{error === null ? null : (
				<p className={styles.error} role="alert">
					{error}
				</p>
			)}
			{value.problem !== null ? null : !given || replacing ? (
				<GiveValue
					id={id}
					name={value.name}
					giveValue={giveValue}
					given={async () => {
						giveBack(held.current);
						setReplacing(false);
						await changed();
					}}
					cancel={
						given
							? () => {
									giveBack(held.current);
									setReplacing(false);
								}
							: null
					}
				/>
			) : (
				<div className={styles.actions}>
					<Button
						ref={opener}
						kind="secondary"
						onClick={() => setReplacing(true)}
					>
						Replace
					</Button>
					<Button kind="ghost" disabled={removing} onClick={remove}>
						Remove
					</Button>
				</div>
			)}
		</li>
	);
}

/** The field a value is typed in, as a password is, so it is not shown on
 * the screen or kept by the browser; cleared once sent. */
export function GiveValue({
	id,
	name,
	giveValue,
	given,
	cancel,
}: {
	id: string;
	name: string;
	giveValue: ValuesApi["giveValue"];
	given: () => Promise<void>;
	cancel: (() => void) | null;
}) {
	const [text, setText] = useState("");
	const [sending, setSending] = useState(false);
	const [error, setError] = useState<string | null>(null);

	const send = async (event: FormEvent) => {
		event.preventDefault();
		if (text === "") return;
		setSending(true);
		try {
			await giveValue(id, name, text);
			setText("");
			setError(null);
			await given();
		} catch (failure) {
			setError(describe(failure));
		}
		setSending(false);
	};

	return (
		<form className={styles.give} onSubmit={send}>
			<TextField
				label={`The value of ${name}`}
				type="password"
				autoComplete="off"
				spellCheck={false}
				value={text}
				error={error ?? undefined}
				onChange={(event) => setText(event.target.value)}
			/>
			<div className={styles.actions}>
				<Button type="submit" disabled={sending || text === ""}>
					Give
				</Button>
				{cancel === null ? null : (
					<Button kind="ghost" onClick={cancel}>
						Cancel
					</Button>
				)}
			</div>
		</form>
	);
}

/** A value the setup run did not list: its name and the value. */
export function AddValue({
	id,
	giveValue,
	changed,
}: {
	id: string;
	giveValue: ValuesApi["giveValue"];
	changed: () => Promise<void>;
}) {
	const [adding, setAdding] = useState(false);
	const [opener, giveBack] = useFocusBack();
	const held = useRef<HTMLDivElement>(null);
	const [name, setName] = useState("");
	const [text, setText] = useState("");
	const [sending, setSending] = useState(false);
	const [error, setError] = useState<string | null>(null);

	const send = async (event: FormEvent) => {
		event.preventDefault();
		if (name.trim() === "" || text === "") return;
		setSending(true);
		try {
			await giveValue(id, name.trim(), text);
			setName("");
			setText("");
			setError(null);
			giveBack(held.current);
			setAdding(false);
			await changed();
		} catch (failure) {
			setError(describe(failure));
		}
		setSending(false);
	};

	// One element around the button and the form, which holds the focus while
	// the form goes, until the button is back.
	return (
		<div ref={held} tabIndex={-1} className={own.holder}>
			{adding ? (
				<form className={styles.give} onSubmit={send} aria-label="Add a value">
					<TextField
						label="Its name"
						help="Capital letters, digits and underscores, as the project reads it from its environment."
						autoComplete="off"
						spellCheck={false}
						value={name}
						onChange={(event) => setName(event.target.value)}
					/>
					<TextField
						label="The value"
						type="password"
						autoComplete="off"
						spellCheck={false}
						value={text}
						onChange={(event) => setText(event.target.value)}
					/>
					{error === null ? null : (
						<p className={styles.error} role="alert">
							{error}
						</p>
					)}
					<div className={styles.actions}>
						<Button
							type="submit"
							disabled={sending || name.trim() === "" || text === ""}
						>
							Give
						</Button>
						<Button
							kind="ghost"
							onClick={() => {
								giveBack(held.current);
								setAdding(false);
								setName("");
								setText("");
								setError(null);
							}}
						>
							Cancel
						</Button>
					</div>
				</form>
			) : (
				<Button ref={opener} kind="secondary" onClick={() => setAdding(true)}>
					Add a value
				</Button>
			)}
		</div>
	);
}

export const VALUES_HELP =
	"What the project's tests need: throwaway values or keys made for the automation, never production's. Sealed in the vault, never shown again, and scrubbed from everything Dev flow stores or posts.";
export const NO_VALUES = "No values yet.";

/** The Values card of a project's settings page: each value by its name,
 * when it was set, Replace and Remove, and "Add a value". A value is saved at
 * once through its own route, never through the page's Save, and never shown. */
export function ValuesCard({
	id,
	anchor,
	loadValues,
	giveValue,
	removeValue,
}: ValuesApi & {
	id: string;
	/** The card's element id, which the page's links go to. */
	anchor: string;
}) {
	const [list, setList] = useState<ProjectValueList | null>();

	const reload = useCallback(
		() =>
			loadValues(id).then(
				(answer) => setList(answer),
				() => setList(null),
			),
		[id, loadValues],
	);

	useEffect(() => {
		void reload();
	}, [reload]);

	const changed = async () => {
		await reload();
	};

	return (
		<Card title="Values" id={anchor} className={own.settingsCard}>
			<div className={styles.run}>
				<p className={styles.muted}>{VALUES_HELP}</p>
				{list === undefined ? null : list === null ? (
					<p className={styles.error} role="alert">
						{NOT_LOADED}
					</p>
				) : (
					<>
						{list.values.length === 0 ? (
							<p className={styles.muted}>{NO_VALUES}</p>
						) : (
							<ul className={styles.values} aria-label="Values">
								{list.values.map((value) => (
									<SettingsValueRow
										key={value.name}
										id={id}
										value={value}
										giveValue={giveValue}
										removeValue={removeValue}
										changed={changed}
									/>
								))}
							</ul>
						)}
						<AddValue id={id} giveValue={giveValue} changed={changed} />
					</>
				)}
			</div>
		</Card>
	);
}

const DATE = new Intl.DateTimeFormat("en-GB", { dateStyle: "medium" });

/** A value on the settings page, as an inset row: its name, when it was set
 * or that it is not, and Replace and Remove, or Give for one its setup run
 * listed and nobody gave yet. */
function SettingsValueRow({
	id,
	value,
	giveValue,
	removeValue,
	changed,
}: {
	id: string;
	value: ProjectValueName;
	giveValue: ValuesApi["giveValue"];
	removeValue: ValuesApi["removeValue"];
	changed: () => Promise<void>;
}) {
	const given = value.set_at !== null;
	const [giving, setGiving] = useState(false);
	const [opener, giveBack] = useFocusBack();
	const held = useRef<HTMLSpanElement>(null);
	const [removing, setRemoving] = useState(false);
	const [error, setError] = useState<string | null>(null);

	const remove = async () => {
		setRemoving(true);
		try {
			await removeValue(id, value.name);
			setError(null);
			await changed();
		} catch (failure) {
			setError(describe(failure));
		}
		setRemoving(false);
	};

	return (
		<li className={own.settingsValue}>
			<div className={own.valueLine}>
				<span
					ref={held}
					tabIndex={-1}
					className={`${own.valueName} ${own.holder}`}
				>
					{value.name}
				</span>
				<span className={own.valueSet}>
					{value.set_at === null ? (
						"not set"
					) : (
						<time dateTime={value.set_at}>
							{`set ${DATE.format(new Date(value.set_at))}`}
						</time>
					)}
				</span>
				{value.problem !== null || giving ? null : (
					<span className={own.valueActions}>
						<Button
							kind="ghost"
							ref={opener}
							aria-label={`${given ? "Replace" : "Give"} ${value.name}`}
							onClick={() => setGiving(true)}
						>
							{given ? "Replace" : "Give"}
						</Button>
						{given ? (
							<Button
								kind="ghost"
								className={own.remove}
								aria-label={`Remove ${value.name}`}
								disabled={removing}
								onClick={remove}
							>
								Remove
							</Button>
						) : null}
					</span>
				)}
			</div>
			{value.problem === null ? null : (
				<p className={styles.muted}>
					The name {value.problem}, so it cannot be given here.
				</p>
			)}
			{error === null ? null : (
				<p className={styles.error} role="alert">
					{error}
				</p>
			)}
			{giving ? (
				<GiveValue
					id={id}
					name={value.name}
					giveValue={giveValue}
					given={async () => {
						giveBack(held.current);
						setGiving(false);
						await changed();
					}}
					cancel={() => {
						giveBack(held.current);
						setGiving(false);
					}}
				/>
			) : null}
		</li>
	);
}
