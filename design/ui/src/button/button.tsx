import type { ComponentProps, MouseEvent } from "react";
import styles from "./button.module.css";

export type ButtonKind = "primary" | "secondary" | "ghost" | "destructive";

export type ButtonProps = ComponentProps<"button"> & {
	/** How much the button stands out. At most one primary per view. */
	kind?: ButtonKind;
	/** While true, what the button started is under way: it shows a spinner,
	 * is `aria-disabled` and `aria-busy`, keeps its focus, and a press does
	 * nothing, so a submit button submits nothing either. */
	busy?: boolean;
	/** What it says while busy, such as "Merging…", in place of its children,
	 * and its name then, over an `aria-label`. Without it the children stay. */
	busyLabel?: string;
};

/** A native button in one of the four kinds of "Button" in section 4 of
 * design/DESIGN.md. Everything a native button takes passes through, ref
 * included; type defaults to "button" so it never submits a form unasked. */
export function Button({
	kind = "secondary",
	type = "button",
	busy = false,
	busyLabel,
	className,
	children,
	onClick,
	"aria-label": ariaLabel,
	"aria-disabled": ariaDisabled,
	...rest
}: ButtonProps) {
	const classes = [styles.button, styles[kind], className]
		.filter(Boolean)
		.join(" ");
	const relabelled = busy && busyLabel !== undefined;

	function press(event: MouseEvent<HTMLButtonElement>) {
		if (busy) {
			// Not disabled, so it keeps the focus: the press, and the click
			// Enter in a field makes on a submit button, are refused here.
			event.preventDefault();
			return;
		}
		onClick?.(event);
	}

	return (
		<button
			type={type}
			className={classes}
			aria-label={relabelled ? undefined : ariaLabel}
			aria-disabled={busy || ariaDisabled}
			aria-busy={busy || undefined}
			onClick={press}
			{...rest}
		>
			{busy ? <span className={styles.spinner} aria-hidden="true" /> : null}
			{relabelled ? busyLabel : children}
		</button>
	);
}
