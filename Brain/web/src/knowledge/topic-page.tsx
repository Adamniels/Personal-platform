// A topic's own page, at /brain/knowledge/<slug>: everything about it, read from the top. Under
// the header, one line of links to the topics it is under, includes and is related to, and its
// other names; then how well he knows it, the four levels as a radio group, and his focus, a
// segmented control, each set as it is chosen; then what he got wrong before and what happened with
// it. The header links to a study session over it in Review and holds the topic's "⋯" menu: Place
// under…, Same as…, Retire topic when nothing is about it, and taking back a relation or an alias.
// An alias has no page of its own: it answers under its target, so its address moves there.
import {
	Badge,
	Button,
	Card,
	Dialog,
	EmptyState,
	Menu,
	MenuItem,
	MenuSeparator,
	TextArea,
	Timeline,
	TimelineEntry,
	useToast,
} from "@platform/ui";
import {
	type FormEvent,
	Fragment,
	type ReactNode,
	type Ref,
	useEffect,
	useId,
	useRef,
	useState,
} from "react";
import { entryPath } from "../activity/activity-paths";
import { navigate } from "../address";
import { AgentBadge } from "../entries/agent-badge";
import { formatWhen } from "../entries/entry-list";
import section from "../entries/section.module.css";
import { Link } from "../link";
import { MemoryHeader } from "../page-header";
import { isFieldError } from "../providers";
import { type Choice, ChooseTopic, SameAsDialog } from "./choose-topic";
import { KNOWLEDGE_PATH, topicPath } from "./knowledge-paths";
import { FOCUSES, type Focus, LEVELS, type Level, levelWord } from "./levels";
import {
	type Item,
	type KnowledgeRow,
	misconceptionOf,
	type Setting,
	type Topic,
	type TopicRelation,
	useAddMisconception,
	useEndRelation,
	useKnowledge,
	usePlaceUnder,
	usePromote,
	useRelations,
	useRetire,
	useSameAs,
	useSeparate,
	useSetOnTopic,
	useTopicItems,
	useTopics,
} from "./queries";
import { Bars } from "./steps";
import styles from "./topic-page.module.css";

/** Where "Study it in Review" goes: a study session over the topic's cards,
 * which Review opens from the address alone. Review is asked nothing. */
export function studyPath(slug: string): string {
	return `/review/study?${new URLSearchParams({ topic: slug })}`;
}

/** The name of the topic's "⋯" menu. */
export const TOPIC_MENU = "Actions for this topic";

/** What the menu opens on the page, asking for another topic. Retire topic
 * opens a dialog instead. */
type Open = "under" | "same" | null;

/** A relation that holds, with the topic at its other end, read through
 * aliases. */
type Related = { relation: TopicRelation; topic: Topic };

/** Where the topic sits among the others, read through aliases. */
type Place = {
	under: Related[];
	includes: Related[];
	related: Related[];
	aliases: Topic[];
};

function placeOf(
	topic: Topic,
	topics: readonly Topic[],
	relations: readonly TopicRelation[],
): Place {
	const byId = new Map(topics.map((each) => [each.id, each]));
	const resolved = (id: string) => {
		const found = byId.get(id);
		return found && byId.get(found.resolves_to);
	};
	const ends = (
		kind: TopicRelation["kind"],
		own: "from_topic" | "to_topic",
		other: "from_topic" | "to_topic",
	): Related[] =>
		relations.flatMap((relation) => {
			if (relation.kind !== kind) return [];
			const otherEnd = resolved(relation[other]);
			return resolved(relation[own])?.id === topic.id &&
				otherEnd &&
				otherEnd.id !== topic.id
				? [{ relation, topic: otherEnd }]
				: [];
		});
	return {
		// Under: the broader end of every relation whose narrower end is this.
		under: ends("broader_than", "to_topic", "from_topic"),
		includes: ends("broader_than", "from_topic", "to_topic"),
		// Related either way round.
		related: [
			...ends("related_to", "from_topic", "to_topic"),
			...ends("related_to", "to_topic", "from_topic"),
		],
		aliases: topics.filter(({ alias_of }) => alias_of === topic.id),
	};
}

export function TopicPage({ slug }: { slug: string }) {
	const topics = useTopics();
	const knowledge = useKnowledge();
	const relations = useRelations();
	const [open, setOpen] = useState<Open>(null);
	const [retiring, setRetiring] = useState(false);
	const menu = useRef<HTMLDivElement>(null);

	const topic = topics.data?.find((each) => each.slug === slug);
	// What the page is about: the topic, or the target it is an alias of.
	const shown =
		topic && topics.data?.find(({ id }) => id === topic.resolves_to);

	useEffect(() => {
		if (shown && shown.slug !== slug) {
			navigate(topicPath(shown.slug), { replace: true });
		}
	}, [shown, slug]);

	// A new topic is a new page: nothing open carries over.
	const shownId = shown?.id;
	const [openFor, setOpenFor] = useState(shownId);
	if (openFor !== shownId) {
		setOpenFor(shownId);
		setOpen(null);
		setRetiring(false);
	}

	const place =
		shown && topics.data && relations.data
			? placeOf(shown, topics.data, relations.data)
			: undefined;

	const header = (
		<MemoryHeader
			kind="item"
			path={[{ label: "Knowledge", href: KNOWLEDGE_PATH }]}
			title={shown?.name ?? "Topic"}
			status={
				shown?.state === "provisional" ? <Badge>Provisional</Badge> : undefined
			}
			actions={
				shown && place ? (
					<div className={styles.headerActions}>
						<a className={styles.study} href={studyPath(shown.slug)}>
							Study it in Review
						</a>
						<TopicMenu
							ref={menu}
							topic={shown}
							place={place}
							onOpen={setOpen}
							onRetire={() => setRetiring(true)}
						/>
					</div>
				) : undefined
			}
		/>
	);
	// The header comes first in every state, so its title, where the focus
	// goes when the page opens, stays the same element as the topic loads.
	return (
		<>
			{header}
			<TopicBody
				shown={shown}
				place={place}
				pending={topics.isPending || knowledge.isPending || relations.isPending}
				failed={topics.isError || knowledge.isError || relations.isError}
				knowledge={knowledge.data}
				topics={topics.data}
				open={open}
				onClose={() => {
					setOpen(null);
					menu.current?.querySelector("button")?.focus();
				}}
			/>
			{shown && retiring ? (
				<RetireTopicDialog topic={shown} onDone={() => setRetiring(false)} />
			) : null}
		</>
	);
}

/** The topic's "⋯" menu: Place under… and Same as…, which each ask for
 * another topic on the page, Retire topic when nothing is about it, and
 * after them taking it out of each topic it is under and separating each
 * of its other names, which undo the first two. */
function TopicMenu({
	topic,
	place,
	onOpen,
	onRetire,
	ref,
}: {
	topic: Topic;
	place: Place;
	onOpen: (open: Open) => void;
	onRetire: () => void;
	ref: Ref<HTMLDivElement>;
}) {
	const separate = useSeparate();
	const end = useEndRelation();
	const toast = useToast();
	const undoing = place.under.length > 0 || place.aliases.length > 0;

	function run(action: Promise<unknown>, done: string) {
		action
			.then(() => toast.success(done))
			.catch(() => {
				// The failure has raised its toast.
			});
	}

	return (
		<div ref={ref}>
			<Menu label={TOPIC_MENU}>
				<MenuItem onSelect={() => onOpen("under")}>Place under…</MenuItem>
				<MenuItem onSelect={() => onOpen("same")}>Same as…</MenuItem>
				{topic.in_use ? null : (
					<MenuItem onSelect={onRetire}>Retire topic</MenuItem>
				)}
				{undoing ? <MenuSeparator /> : null}
				{place.under.map(({ relation, topic: broader }) => (
					<MenuItem
						key={relation.id}
						onSelect={() =>
							run(end.mutateAsync(relation.id), `Taken out of ${broader.name}`)
						}
					>
						{`Take out of ${broader.name}`}
					</MenuItem>
				))}
				{place.aliases.map((alias) => (
					<MenuItem
						key={alias.id}
						onSelect={() =>
							run(separate.mutateAsync(alias.id), `${alias.name} separated`)
						}
					>
						{`Separate ${alias.name}`}
					</MenuItem>
				))}
			</Menu>
		</div>
	);
}

function RetireTopicDialog({
	topic,
	onDone,
}: {
	topic: Topic;
	onDone: () => void;
}) {
	const retire = useRetire();
	const toast = useToast();
	return (
		<Dialog
			open
			title={`Retire ${topic.name}?`}
			confirmLabel="Retire"
			onConfirm={async () => {
				try {
					await retire.mutateAsync(topic.id);
					toast.success(`${topic.name} retired`);
					navigate(KNOWLEDGE_PATH);
				} catch {
					// The refusal, saying what is about it, has raised its toast.
					onDone();
				}
			}}
			onCancel={onDone}
		>
			Nothing is about it. It comes back if anything names it again.
		</Dialog>
	);
}

function TopicBody({
	shown,
	place,
	pending,
	failed,
	knowledge,
	topics,
	open,
	onClose,
}: {
	shown: Topic | undefined;
	place: Place | undefined;
	pending: boolean;
	failed: boolean;
	knowledge: readonly KnowledgeRow[] | undefined;
	topics: readonly Topic[] | undefined;
	open: Open;
	onClose: () => void;
}) {
	if (pending) {
		return <p className={styles.note}>Loading the topic…</p>;
	}
	if (failed || !knowledge || !topics) {
		return (
			<EmptyState
				title="The topic could not be loaded"
				detail="Reload the page to try again."
			/>
		);
	}
	if (!shown || !place) return <NoSuchTopic />;

	return (
		<TopicView
			// A new topic is a new page: nothing open carries over.
			key={shown.id}
			topic={shown}
			row={knowledge.find(({ id }) => id === shown.id)}
			topics={topics}
			place={place}
			open={open}
			onClose={onClose}
		/>
	);
}

function NoSuchTopic() {
	return (
		<EmptyState
			title="There is no such topic"
			detail="The address names no topic you have."
			action={
				<Link className={styles.link} href={KNOWLEDGE_PATH}>
					Go to Knowledge
				</Link>
			}
		/>
	);
}

function TopicView({
	topic,
	row,
	topics,
	place,
	open,
	onClose,
}: {
	topic: Topic;
	/** Its level and focus; missing only between a change and the refresh. */
	row: KnowledgeRow | undefined;
	topics: readonly Topic[];
	place: Place;
	open: Open;
	onClose: () => void;
}) {
	return (
		<div className={section.section}>
			<PlaceLine place={place} />
			{open === null ? null : (
				<div className={`${section.panel} ${section.form}`}>
					<ChooseOther
						topic={topic}
						topics={topics}
						open={open}
						onClose={onClose}
					/>
				</div>
			)}
			{topic.state === "provisional" ? (
				<PromoteLine topic={topic} />
			) : (
				<div className={styles.settings}>
					<LevelChoice slug={topic.slug} row={row} />
					<FocusChoice slug={topic.slug} row={row} />
				</div>
			)}
			<div className={styles.grid}>
				<GotWrong slug={topic.slug} />
				<WhatHappened slug={topic.slug} />
			</div>
		</div>
	);
}

/** One line under the header: the topics it is under, includes and is
 * related to, each a link to its page, and its other names, which answer
 * here. Nothing when it has none of them. */
function PlaceLine({ place }: { place: Place }) {
	const links = (found: Related[]) =>
		found.map(({ relation, topic }) => ({
			key: relation.id,
			name: topic.name,
			href: topicPath(topic.slug),
		}));
	const parts: {
		label: string;
		names: { key: string; name: string; href?: string }[];
	}[] = [
		{ label: "Under", names: links(place.under) },
		{ label: "Includes", names: links(place.includes) },
		{ label: "Related", names: links(place.related) },
		{
			label: "Also called",
			names: place.aliases.map(({ id, name }) => ({ key: id, name })),
		},
	].filter(({ names }) => names.length > 0);
	if (parts.length === 0) return null;
	return (
		<p className={styles.place}>
			{parts.map(({ label, names }) => (
				<PlacePart key={label} label={label}>
					{names.map(({ key, name, href }, index) => (
						<Fragment key={key}>
							{index > 0 ? ", " : null}
							{href ? (
								<Link className={styles.link} href={href}>
									{name}
								</Link>
							) : (
								<span className={styles.alias}>{name}</span>
							)}
						</Fragment>
					))}
				</PlacePart>
			))}
		</p>
	);
}

function PlacePart({
	label,
	children,
}: {
	label: string;
	children: ReactNode;
}) {
	const id = useId();
	return (
		// A group of links named by its label, inside a line of text, which a
		// fieldset, for form controls, is not.
		// biome-ignore lint/a11y/useSemanticElements: see above.
		<span role="group" aria-labelledby={id} className={styles.part}>
			<span id={id} className={styles.partLabel}>
				{label}
			</span>{" "}
			{children}
		</span>
	);
}

/** Place under… or Same as…, asking for another canonical topic: not an
 * alias, which the brain refuses to point at, and not a provisional topic,
 * which he has not confirmed, so nothing is built on it. */
function ChooseOther({
	topic,
	topics,
	open,
	onClose,
}: {
	topic: Topic;
	topics: readonly Topic[];
	open: Exclude<Open, null>;
	onClose: () => void;
}) {
	const placeUnder = usePlaceUnder();
	const sameAs = useSameAs();
	const toast = useToast();
	const [target, setTarget] = useState<Choice | null>(null);
	const choices: Choice[] = topics
		.filter(
			(other) =>
				other.id !== topic.id &&
				other.alias_of === null &&
				other.state === "canonical",
		)
		.map(({ id, name }) => ({ id, name }))
		.sort((a, b) => a.name.localeCompare(b.name, "en"));

	return (
		<>
			{open === "under" ? (
				<ChooseTopic
					name="Place under…"
					label="Place under"
					choices={choices}
					onChoose={async (broader) => {
						await placeUnder.mutateAsync({
							id: topic.id,
							broaderId: broader.id,
						});
						toast.success(`Placed under ${broader.name}`);
						onClose();
					}}
					onCancel={onClose}
				/>
			) : (
				<ChooseTopic
					name="Same as…"
					label="Same as"
					choices={choices}
					onChoose={setTarget}
					onCancel={onClose}
				/>
			)}
			{target ? (
				<SameAsDialog
					topic={topic.name}
					target={target.name}
					onConfirm={async () => {
						try {
							await sameAs.mutateAsync({ id: topic.id, targetId: target.id });
							toast.success(`Treated as ${target.name}`);
						} finally {
							setTarget(null);
						}
					}}
					onCancel={() => setTarget(null)}
				/>
			) : null}
		</>
	);
}

/** A provisional topic carries no level, as "Topic vocabulary" in
 * Brain/docs/event-model.md has it: it offers Promote instead. */
function PromoteLine({ topic }: { topic: Topic }) {
	const promote = usePromote();
	const toast = useToast();
	return (
		<div className={styles.promote}>
			<p className={styles.note}>Promote it to give it a level and a focus.</p>
			<Button
				onClick={() =>
					promote
						.mutateAsync(topic.id)
						.then(() => toast.success(`${topic.name} promoted`))
						.catch(() => {
							// The failure has raised its toast.
						})
				}
			>
				Promote
			</Button>
		</div>
	);
}

/** Sets a level or a focus as it is chosen, showing the choice at once and
 * going back to what the brain holds if it is refused. Where the topic has
 * one already, the brain makes a new version, so the earlier one is kept. */
function useChoose(slug: string, kind: Setting["kind"], current?: string) {
	const set = useSetOnTopic();
	const toast = useToast();
	const [chosen, setChosen] = useState<string | undefined>();

	async function choose(value: string, word: string) {
		if (value === current || set.isPending) return;
		setChosen(value);
		try {
			await set.mutateAsync({
				slug,
				setting: { kind, value } as Setting,
			});
			toast.success(
				`${kind === "topic_level" ? "Level" : "Focus"} set to ${word}`,
			);
		} catch {
			// The failure has raised its toast.
		} finally {
			setChosen(undefined);
		}
	}
	return { value: chosen ?? current, choose, saving: set.isPending };
}

/** How well he knows it: the four levels in their order, each with its
 * bars and the line that says what it means, the one it is at marked. */
function LevelChoice({
	slug,
	row,
}: {
	slug: string;
	row: KnowledgeRow | undefined;
}) {
	const { value, choose } = useChoose(slug, "topic_level", row?.level?.value);
	const name = useId();
	return (
		<fieldset className={styles.choice}>
			<legend className={styles.legend}>How well</legend>
			<div className={styles.levels}>
				{LEVELS.map((level, index) => {
					const id = `${name}-${level.value}`;
					return (
						<label key={level.value} className={styles.level}>
							<input
								type="radio"
								name={name}
								value={level.value}
								checked={value === level.value}
								aria-labelledby={`${id}-word`}
								aria-describedby={`${id}-line`}
								onChange={() => choose(level.value as Level, level.word)}
							/>
							<span className={styles.levelText}>
								<span id={`${id}-word`} className={styles.levelWord}>
									<Bars filled={index + 1} />
									{level.word}
								</span>
								<span id={`${id}-line`} className={styles.line}>
									{level.meaning}
								</span>
							</span>
						</label>
					);
				})}
			</div>
		</fieldset>
	);
}

/** What he is doing about it: Learning, Steady or Not pursuing, a
 * segmented control. */
function FocusChoice({
	slug,
	row,
}: {
	slug: string;
	row: KnowledgeRow | undefined;
}) {
	const { value, choose } = useChoose(slug, "topic_focus", row?.focus?.value);
	const name = useId();
	return (
		<fieldset className={styles.choice}>
			<legend className={styles.legend}>Focus</legend>
			<div className={styles.segments}>
				{FOCUSES.map((focus) => (
					<label key={focus.value} className={styles.segment}>
						<input
							type="radio"
							className={styles.hidden}
							name={name}
							value={focus.value}
							checked={value === focus.value}
							onChange={() => choose(focus.value as Focus, focus.word)}
						/>
						<span>{focus.word}</span>
					</label>
				))}
			</div>
		</fieldset>
	);
}

/** What he believed about the topic that is not so, and what is right, with
 * Add misconception. */
function GotWrong({ slug }: { slug: string }) {
	const history = useTopicItems(slug, "history");
	const [adding, setAdding] = useState(false);
	const found = (history.data ?? []).flatMap((item) => {
		const misconception =
			item.status === "active" ? misconceptionOf(item) : undefined;
		return misconception ? [{ id: item.id, ...misconception }] : [];
	});

	return (
		<Card
			title="Got wrong before"
			footer={
				adding ? undefined : (
					<Button onClick={() => setAdding(true)}>Add misconception</Button>
				)
			}
		>
			<div className={styles.body}>
				{history.isPending ? (
					<p className={styles.note}>Loading…</p>
				) : found.length === 0 ? (
					<p className={styles.note}>Nothing here yet.</p>
				) : (
					<ul className={styles.list}>
						{found.map((misconception) => (
							<li key={misconception.id} className={styles.misconception}>
								<dl>
									<dt>What I believed</dt>
									<dd>{misconception.believed}</dd>
									<dt>What is right</dt>
									<dd>{misconception.correct}</dd>
								</dl>
							</li>
						))}
					</ul>
				)}
				{adding ? (
					<MisconceptionForm slug={slug} onDone={() => setAdding(false)} />
				) : null}
			</div>
		</Card>
	);
}

/** What an item about the topic says happened: a level or a focus set, or
 * the entry's own words. */
function happened(item: Item): { text: string; linked: boolean } {
	if (item.kind === "topic_level") {
		return { text: `Level set to ${levelWord(item.value)}`, linked: false };
	}
	if (item.kind === "topic_focus") {
		const word = FOCUSES.find(({ value }) => value === item.value)?.word;
		return { text: `Focus set to ${word ?? item.value}`, linked: false };
	}
	const misconception = misconceptionOf(item);
	if (misconception) {
		return { text: `Got wrong: ${misconception.believed}`, linked: true };
	}
	const said = item.content || (item.value ?? "");
	return {
		text: item.kind === "decision" ? `Decided: ${said}` : said,
		linked: true,
	};
}

/** Everything about the topic, newest first: every version of its level and
 * focus, the earlier ones kept, and the entries about it that stand, each
 * linking to its page under Activity. */
function WhatHappened({ slug }: { slug: string }) {
	const items = useTopicItems(slug);
	const shown = (items.data ?? [])
		.filter(
			(item) =>
				item.status === "active" ||
				item.kind === "topic_level" ||
				item.kind === "topic_focus",
		)
		.reverse();
	return (
		<Card title="What happened with it">
			{items.isPending ? (
				<p className={styles.note}>Loading…</p>
			) : items.isError ? (
				<p className={styles.note}>What happened could not be loaded.</p>
			) : shown.length === 0 ? (
				<p className={styles.note}>Nothing yet.</p>
			) : (
				<Timeline aria-label="What happened with it">
					{shown.map((item) => {
						const { text, linked } = happened(item);
						return (
							<TimelineEntry
								key={item.id}
								time={formatWhen(item.created_at)}
								actions={
									item.agent_key_id ? (
										<AgentBadge agentKeyId={item.agent_key_id} />
									) : undefined
								}
							>
								{linked ? (
									<Link className={styles.link} href={entryPath(item.id)}>
										{text}
									</Link>
								) : (
									text
								)}
							</TimelineEntry>
						);
					})}
				</Timeline>
			)}
		</Card>
	);
}

function MisconceptionForm({
	slug,
	onDone,
}: {
	slug: string;
	onDone: () => void;
}) {
	const add = useAddMisconception();
	const toast = useToast();
	const [believed, setBelieved] = useState("");
	const [correct, setCorrect] = useState("");
	const [errors, setErrors] = useState<{ believed?: string; correct?: string }>(
		{},
	);
	const [saving, setSaving] = useState(false);
	const first = useRef<HTMLTextAreaElement>(null);

	useEffect(() => {
		first.current?.focus();
	}, []);

	async function submit(event: FormEvent) {
		event.preventDefault();
		if (saving) return;
		const misconception = {
			believed: believed.trim(),
			correct: correct.trim(),
		};
		const missing = {
			believed:
				misconception.believed === "" ? "Write what you believed" : undefined,
			correct: misconception.correct === "" ? "Write what is right" : undefined,
		};
		setErrors(missing);
		if (missing.believed || missing.correct) return;
		setSaving(true);
		try {
			await add.mutateAsync({ slug, misconception });
			toast.success("Misconception saved");
			onDone();
		} catch (failure) {
			if (isFieldError(failure)) {
				setErrors({
					believed: failure.problem.detail ?? failure.problem.title,
				});
			}
		} finally {
			setSaving(false);
		}
	}

	return (
		<form
			className={styles.form}
			aria-label="Add misconception"
			noValidate
			onSubmit={submit}
		>
			<TextArea
				ref={first}
				label="What I believed"
				rows={2}
				value={believed}
				error={errors.believed}
				onChange={(event) => setBelieved(event.target.value)}
			/>
			<TextArea
				label="What is right"
				rows={2}
				value={correct}
				error={errors.correct}
				onChange={(event) => setCorrect(event.target.value)}
			/>
			<div className={styles.actions}>
				<Button type="submit" disabled={saving}>
					Save
				</Button>
				<Button kind="ghost" onClick={onDone}>
					Cancel
				</Button>
			</div>
		</form>
	);
}
