// About you, the memory centre's first page: what is going on now, who the owner is, and how to
// work with him, read from the top in three parts, each category saying what it is for. The
// profile is the owner's own, as "Authority follows the store, not the source" in
// Brain/docs/trust-model.md has it, so a profile entry is entered by hand and takes no subjects;
// what is going on now is the owner's active states, src/now/. Its one primary button, Add, opens
// the add form, src/entries/add-form.tsx, which asks first what it is; a category's "+ Add" opens
// the same form, in the category's row, with the kind and the category chosen.
import { Button, Card, EmptyState } from "@platform/ui";
import { type ReactNode, useId, useState } from "react";
import { ThroughAgentsLine } from "../activity/through-agents";
import { AddForm, EVERY_KIND } from "../entries/add-form";
import { useEntries } from "../entries/entries";
import styles from "../entries/entries.module.css";
import { EntryList } from "../entries/entry-list";
import section from "../entries/section.module.css";
import { Link } from "../link";
import { NowEntries } from "../now/now";
import { useNow } from "../now/queries";
import { MemoryHeader } from "../page-header";
import { CATEGORIES, type CategoryKey } from "./categories";
import layout from "./profile.module.css";

/** The line about the memory centre, on its first page and nowhere else. */
export const ABOUT_LEDE =
	"What the platform and its agents believe about you. Correct anything that is wrong.";

export { CATEGORIES };

/** Going on now, About you's one category that is not the profile's: the
 * active states. */
export const NOW_CATEGORY = {
	key: "now",
	label: "Going on now",
	line: "True now. You are asked again if nothing supports it for 60 days.",
} as const;

/** A category of About you: one of the profile's, or Going on now. */
type Key = CategoryKey | "now";
type Category = { key: Key; label: string; line: string };

type Part = {
	title: string;
	line: string;
	categories: readonly Key[];
	/** Whether the part links to the owner's rules. */
	rules?: true;
};

/** About you's parts, in order, each with its line and its categories. */
export const PARTS: readonly Part[] = [
	{
		title: "Right now",
		line: "What is true at the moment, and may change.",
		categories: ["now"],
	},
	{
		title: "Who you are",
		line: "What stays true for a long time. Agents weigh their advice against it.",
		categories: ["identity", "goals", "values", "interests"],
	},
	{
		title: "How to work with you",
		line: "How you want things made, and how you work. Your rules are the firm part.",
		categories: ["preferences", "working_style"],
		rules: true,
	},
];

/** What is said where a category has no entry. */
export const EMPTY_LINE = "Nothing here yet.";

/** Which add form is open: the page's, a category's, or none. */
type Adding = "page" | Key | null;

function categoryOf(key: Key): Category {
	return CATEGORIES.find((category) => category.key === key) ?? NOW_CATEGORY;
}

/** The id of a category's row, which its link under the header jumps to. */
function anchor(key: Key): string {
	return `about-${key.replace("_", "-")}`;
}

export function AboutYou() {
	const [adding, setAdding] = useState<Adding>(null);
	return (
		<>
			<MemoryHeader
				title="About you"
				lede={ABOUT_LEDE}
				actions={
					<Button kind="primary" onClick={() => setAdding("page")}>
						Add
					</Button>
				}
			/>
			<Content adding={adding} setAdding={setAdding} />
		</>
	);
}

function Content({
	adding,
	setAdding,
}: {
	adding: Adding;
	setAdding: (adding: Adding) => void;
}) {
	const entries = useEntries("profile");
	const now = useNow();

	if (entries.isPending || now.isPending) {
		return <p className={styles.none}>Loading what is known about you…</p>;
	}
	if (entries.isError || now.isError) {
		return (
			<EmptyState
				title="About you could not be loaded"
				detail="Reload the page to try again."
			/>
		);
	}

	const profile = entries.data;
	const under = (key: Key) => profile.filter((entry) => entry.category === key);
	const count = (key: Key) =>
		key === "now" ? now.data.length : under(key).length;
	const close = () => setAdding(null);

	return (
		<div className={section.section}>
			{adding === "page" ? (
				<div className={`${section.panel} ${section.form}`}>
					<AddForm kinds={EVERY_KIND} kind="about" focusKind onClose={close} />
				</div>
			) : null}
			<div className={section.toolbar}>
				<nav className={layout.jumps} aria-label="Categories">
					<ul>
						{PARTS.flatMap((part) => part.categories).map((key) => (
							<li key={key}>
								<a href={`#${anchor(key)}`}>
									{categoryOf(key).label}{" "}
									<span className={layout.count}>{count(key)}</span>
								</a>
							</li>
						))}
					</ul>
				</nav>
			</div>
			<ThroughAgentsLine />
			{PARTS.map((part) => (
				<Card
					key={part.title}
					className={layout.part}
					title={part.title}
					aside={
						part.rules ? (
							<Link className={layout.rules} href="/brain/rules">
								Your rules
							</Link>
						) : undefined
					}
				>
					<p className={layout.partLine}>{part.line}</p>
					<div className={layout.categories}>
						{part.categories.map((key) => (
							<CategoryRow
								key={key}
								category={categoryOf(key)}
								adding={adding === key}
								onAdd={() => setAdding(key)}
								form={
									<AddForm
										kinds={EVERY_KIND}
										kind={key === "now" ? "now" : "about"}
										category={key === "now" ? undefined : key}
										onClose={close}
									/>
								}
							>
								{key === "now" ? (
									<NowEntries
										entries={now.data}
										className={layout.rows}
										empty={<p className={styles.none}>{EMPTY_LINE}</p>}
									/>
								) : (
									<EntryList
										entries={under(key)}
										className={layout.rows}
										labels={{
											field: "Entry",
											emptyError: "Write the entry first",
										}}
										empty={<p className={styles.none}>{EMPTY_LINE}</p>}
									/>
								)}
							</CategoryRow>
						))}
					</div>
				</Card>
			))}
		</div>
	);
}

/** A category on a row of its own: its name and its line on the left, its
 * entries on the right, then Add or the form it opens. Where the row is too
 * narrow for both, on a phone, the entries stack under the name. */
function CategoryRow({
	category,
	adding,
	onAdd,
	form,
	children,
}: {
	category: Category;
	adding: boolean;
	onAdd: () => void;
	form: ReactNode;
	children: ReactNode;
}) {
	const heading = useId();
	return (
		<section
			id={anchor(category.key)}
			className={layout.category}
			aria-labelledby={heading}
		>
			<div className={layout.about}>
				<h3 id={heading} className={layout.name}>
					{category.label}
				</h3>
				<p className={layout.line}>{category.line}</p>
			</div>
			<div className={layout.entries}>
				{children}
				{adding ? (
					form
				) : (
					<div>
						<Button kind="ghost" onClick={onAdd}>
							+ Add
						</Button>
					</div>
				)}
			</div>
		</section>
	);
}
