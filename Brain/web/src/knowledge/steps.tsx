// How a level and a focus look wherever they are shown: a level as four short bars, filled up to
// it, beside its word, and a focus as a status label. The bars are drawn and not read, since the
// word says the same.
import { Status } from "@platform/ui";
import styles from "./knowledge.module.css";
import {
	focusTone,
	focusWord,
	LEVELS,
	levelRank,
	levelWord,
	NOT_SET,
} from "./levels";

/** The four bars alone, the first `filled` of them in `--text`. */
export function Bars({ filled }: { filled: number }) {
	return (
		<span className={styles.bars} aria-hidden="true" data-filled={filled}>
			{LEVELS.map((level, index) => (
				<span
					key={level.value}
					className={styles.bar}
					data-on={index < filled ? "" : undefined}
				/>
			))}
		</span>
	);
}

/** A level as its four steps and its word, "Not set" with none filled. */
export function LevelSteps({ value }: { value: string | null | undefined }) {
	const rank = levelRank(value);
	return (
		<span className={styles.steps}>
			<Bars filled={rank === undefined ? 0 : rank + 1} />
			<span className={rank === undefined ? styles.unset : undefined}>
				{levelWord(value)}
			</span>
		</span>
	);
}

/** A focus as its status label, or "Not set". */
export function FocusLabel({ value }: { value: string | null | undefined }) {
	return value ? (
		<Status tone={focusTone(value)}>{focusWord(value)}</Status>
	) : (
		<span className={styles.unset}>{NOT_SET}</span>
	);
}
