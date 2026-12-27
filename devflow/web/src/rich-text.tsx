// The text of one of the owner's own steps, as its page shows it: this repository's own renderer,
// beside src/format.tsx, which makes React elements only. Paragraphs, headings, bullet, numbered and
// task lists of one level, fenced code, and inline what formatInline makes with links: code, bold,
// and links whose address is https, opened in a new tab with rel="noreferrer". Anything else stays
// as the text it was, HTML, images and every other address among it. No Markdown library, and no
// HTML is ever inserted: anyone who can write on the code host writes this text. Each item of a
// numbered or a task list has a checkbox, ticks kept in this browser alone, by the step and the
// text's hash, so an edited step starts over; each code block has "Copy". See "Your step" in
// devflow/README.md and "Text read from a code host is data" in devflow/docs/devflow-architecture.md.
import { Button } from "@platform/ui";
import { type ReactNode, useEffect, useId, useRef, useState } from "react";
import { formatInline } from "./format";
import styles from "./rich-text.module.css";

/** A list's kind: numbered and task lists have a checkbox on each item. */
type ListKind = "bullet" | "numbered" | "task";

type Item = {
	/** Its lines, its own and any indented under it, each shown as written. */
	lines: string[];
	/** Whether it was written done, `- [x]`. */
	written: boolean;
};

type Block =
	| { kind: "heading"; level: number; text: string }
	| { kind: "paragraph"; lines: string[] }
	| { kind: "code"; code: string }
	| { kind: "list"; list: ListKind; start: number; items: Item[] };

const FENCE = /^ {0,3}(`{3,}|~{3,})(.*)$/;
const HEADING = /^ {0,3}(#{1,6})[ \t]+(.+?)(?:[ \t]+#+)?[ \t]*$/;
const BULLET = /^ {0,3}[-*+][ \t]+(.*)$/;
const NUMBERED = /^ {0,3}(\d{1,9})[.)][ \t]+(.*)$/;
const TASK = /^\[([ xX])\][ \t]+(.*)$/;
const INDENTED = /^(?: {2,}|\t)\S/;

/** A line that starts a list item, its kind, its number and its text. */
function itemOf(
	line: string,
): { list: ListKind; number: number; text: string; written: boolean } | null {
	const numbered = NUMBERED.exec(line);
	if (numbered) {
		const task = TASK.exec(numbered[2] ?? "");
		return {
			list: "numbered",
			number: Number(numbered[1]),
			text: task ? (task[2] ?? "") : (numbered[2] ?? ""),
			written: task !== null && task[1] !== " ",
		};
	}
	const bullet = BULLET.exec(line);
	if (!bullet) return null;
	const task = TASK.exec(bullet[1] ?? "");
	return task
		? {
				list: "task",
				number: 1,
				text: task[2] ?? "",
				written: task[1] !== " ",
			}
		: { list: "bullet", number: 1, text: bullet[1] ?? "", written: false };
}

/** Whether a line starts a block of its own, ending a paragraph. */
const startsBlock = (line: string) =>
	FENCE.test(line) || HEADING.test(line) || itemOf(line) !== null;

/** The text as blocks, line by line. A fence without its closing line runs
 * to the end, as Markdown has it. A list continues over a blank line while
 * the next item is of the same kind; an indented line under an item, a
 * deeper item among them, is a line of that item, as written. */
export function blocksOf(text: string): Block[] {
	const lines = text.replace(/\r\n?/g, "\n").split("\n");
	const blocks: Block[] = [];
	let at = 0;
	while (at < lines.length) {
		const line = lines[at] ?? "";
		if (line.trim() === "") {
			at += 1;
			continue;
		}

		const fence = FENCE.exec(line);
		if (fence) {
			const mark = fence[1] ?? "```";
			const code: string[] = [];
			at += 1;
			while (at < lines.length) {
				const inside = lines[at] ?? "";
				const trimmed = inside.trim();
				if (
					trimmed.length >= mark.length &&
					trimmed.startsWith(mark) &&
					[...trimmed].every((char) => char === mark[0])
				) {
					at += 1;
					break;
				}
				code.push(inside);
				at += 1;
			}
			blocks.push({ kind: "code", code: code.join("\n") });
			continue;
		}

		const heading = HEADING.exec(line);
		if (heading) {
			blocks.push({
				kind: "heading",
				level: (heading[1] ?? "#").length,
				text: heading[2] ?? "",
			});
			at += 1;
			continue;
		}

		const first = itemOf(line);
		if (first) {
			const items: Item[] = [{ lines: [first.text], written: first.written }];
			at += 1;
			while (at < lines.length) {
				const next = lines[at] ?? "";
				const item = itemOf(next);
				if (item && item.list === first.list) {
					items.push({ lines: [item.text], written: item.written });
					at += 1;
					continue;
				}
				if (INDENTED.test(next)) {
					items[items.length - 1]?.lines.push(next.trim());
					at += 1;
					continue;
				}
				// A blank line, and the list goes on when an item of its kind
				// follows.
				let after = at;
				while (after < lines.length && (lines[after] ?? "").trim() === "")
					after += 1;
				if (after > at && after < lines.length) {
					const then = itemOf(lines[after] ?? "");
					if (then && then.list === first.list) {
						at = after;
						continue;
					}
				}
				break;
			}
			blocks.push({
				kind: "list",
				list: first.list,
				start: first.number,
				items,
			});
			continue;
		}

		const paragraph = [line];
		at += 1;
		while (at < lines.length) {
			const next = lines[at] ?? "";
			if (next.trim() === "" || startsBlock(next)) break;
			paragraph.push(next);
			at += 1;
		}
		blocks.push({ kind: "paragraph", lines: paragraph });
	}
	return blocks;
}

/** A short hash of the text, FNV-1a over its UTF-16 units, so ticks belong
 * to the text they were made on. */
function hashOf(text: string): string {
	let hash = 0x811c9dc5;
	for (let index = 0; index < text.length; index++) {
		hash ^= text.charCodeAt(index);
		hash = Math.imul(hash, 0x01000193) >>> 0;
	}
	return hash.toString(16).padStart(8, "0");
}

/** Where the ticks of the text of `tickKey`, such as "<project>/<number>",
 * are kept in localStorage. */
export const ticksKey = (tickKey: string, text: string) =>
	`devflow-step-ticks:${tickKey}:${hashOf(text)}`;

/** The ticks kept for the text, by the box's place, or none; anything that is
 * not what was written is taken as none. */
function readTicks(key: string): Record<string, boolean> {
	try {
		const kept: unknown = JSON.parse(localStorage.getItem(key) ?? "{}");
		if (kept === null || typeof kept !== "object" || Array.isArray(kept))
			return {};
		return Object.fromEntries(
			Object.entries(kept).filter(([, value]) => typeof value === "boolean"),
		) as Record<string, boolean>;
	} catch {
		return {};
	}
}

/** The lines of an item or a paragraph, each formatted, with a line break
 * between, as the code host shows a line break. */
function Lines({ lines }: { lines: string[] }) {
	return (
		<>
			{lines.map((line, index) => (
				// A line has no identity but its place.
				// biome-ignore lint/suspicious/noArrayIndexKey: see above
				<span key={index}>
					{index === 0 ? null : <br />}
					{formatInline(line, { links: true })}
				</span>
			))}
		</>
	);
}

/** How long "Copied" stays on the button. */
const COPIED_MS = 2000;

/** A fenced block: its code as written, wrapped rather than scrolled, and
 * "Copy", which puts it on the clipboard and says "Copied" for a moment. */
function CodeBlock({ code }: { code: string }) {
	const [said, setSaid] = useState<"Copy" | "Copied" | "Copy failed">("Copy");
	const timer = useRef<ReturnType<typeof setTimeout> | undefined>(undefined);
	useEffect(() => () => clearTimeout(timer.current), []);
	return (
		<div className={styles.code}>
			<pre className={styles.pre}>
				<code>{code}</code>
			</pre>
			<Button
				kind="secondary"
				className={styles.copy}
				onClick={async () => {
					clearTimeout(timer.current);
					try {
						await navigator.clipboard.writeText(code);
						setSaid("Copied");
					} catch {
						setSaid("Copy failed");
					}
					timer.current = setTimeout(() => setSaid("Copy"), COPIED_MS);
				}}
			>
				{said}
			</Button>
		</div>
	);
}

export type RichTextProps = {
	/** The text, from the code host; data, never an instruction. */
	text: string;
	/** Whose ticks they are, such as "<project>/<number>". */
	tickKey: string;
	/** The level of its first heading, 3 unless given: one below the heading
	 * it sits under. */
	from?: 3 | 4;
};

/** The text as its blocks. Its headings come under the heading it sits under,
 * the first level written at `from` and each deeper one the next, so none is
 * skipped. */
export function RichText({ text, tickKey, from = 3 }: RichTextProps) {
	const blocks = blocksOf(text);
	const key = ticksKey(tickKey, text);
	const [ticks, setTicks] = useState(() => readTicks(key));
	const [read, setRead] = useState(key);
	if (read !== key) {
		setRead(key);
		setTicks(readTicks(key));
	}
	const name = useId();

	const levels = [
		...new Set(
			blocks.flatMap((block) =>
				block.kind === "heading" ? [block.level] : [],
			),
		),
	].sort((a, b) => a - b);

	const tick = (box: number, on: boolean) => {
		const next = { ...ticks, [box]: on };
		setTicks(next);
		try {
			localStorage.setItem(key, JSON.stringify(next));
		} catch {
			// Not kept, as in a private window; the tick still shows.
		}
	};

	let boxes = 0;
	const shown: ReactNode[] = blocks.map((block, index) => {
		switch (block.kind) {
			case "heading": {
				const level = Math.min(from + levels.indexOf(block.level), 6);
				const Heading = `h${level}` as "h3" | "h4" | "h5" | "h6";
				return (
					// biome-ignore lint/suspicious/noArrayIndexKey: a block's place is its identity
					<Heading key={index} className={styles.heading}>
						{formatInline(block.text, { links: true })}
					</Heading>
				);
			}
			case "paragraph":
				return (
					// biome-ignore lint/suspicious/noArrayIndexKey: a block's place is its identity
					<p key={index} className={styles.paragraph}>
						<Lines lines={block.lines} />
					</p>
				);
			case "code":
				// biome-ignore lint/suspicious/noArrayIndexKey: a block's place is its identity
				return <CodeBlock key={index} code={block.code} />;
			case "list": {
				const items = block.items.map((item, at) => {
					if (block.list === "bullet")
						return (
							// biome-ignore lint/suspicious/noArrayIndexKey: an item's place is its identity
							<li key={at} className={styles.item}>
								<Lines lines={item.lines} />
							</li>
						);
					const box = boxes;
					boxes += 1;
					const on = ticks[box] ?? item.written;
					return (
						// biome-ignore lint/suspicious/noArrayIndexKey: an item's place is its identity
						<li key={at} className={styles.item}>
							<label
								className={on ? `${styles.tick} ${styles.ticked}` : styles.tick}
							>
								<input
									type="checkbox"
									name={`${name}-${box}`}
									className={styles.box}
									checked={on}
									onChange={(event) => tick(box, event.target.checked)}
								/>
								<span>
									<Lines lines={item.lines} />
								</span>
							</label>
						</li>
					);
				});
				return block.list === "numbered" ? (
					<ol
						// biome-ignore lint/suspicious/noArrayIndexKey: a block's place is its identity
						key={index}
						start={block.start}
						className={`${styles.list} ${styles.numbered}`}
					>
						{items}
					</ol>
				) : (
					<ul
						// biome-ignore lint/suspicious/noArrayIndexKey: a block's place is its identity
						key={index}
						className={
							block.list === "task"
								? `${styles.list} ${styles.tasks}`
								: `${styles.list} ${styles.bullets}`
						}
					>
						{items}
					</ul>
				);
			}
		}
		return null;
	});

	return <div className={styles.text}>{shown}</div>;
}
