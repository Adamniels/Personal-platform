// The owner's actions on a card, one component each, drawn wherever the action is offered: Merge
// and Send back on the board, under Needs you and on a card's page, and Mark as done on the board
// and on a step's page. Their words, and when Merge cannot be pressed and why, live here alone, so
// two pages cannot differ, by "An action has one component" in the feature that made the menu. See
// "What waits" and "The board" in devflow/README.md.
import { Button, type ButtonKind } from "@platform/ui";
import { EXPIRED, type LinkState, UNLINKED } from "./actions";
import styles from "./waiting.module.css";

export const STOPPED_PROJECT =
	"The project is stopped: resume it before you merge.";

/** The words of the button that closes one of the owner's steps. */
export const MARK_DONE = "Mark as done";

/** The label of the box in which the owner says what a card's developer
 * should change. */
export const SEND_BACK_PROMPT = "What should the developer change?";

/** What a card's merge says once it is done, by its pull request. */
export const merged = (pullRequest: number) => `Merged #${pullRequest}`;

/** What sending a card back says once it is done, by its pull request. */
export const sentBack = (pullRequest: number) => `Sent back #${pullRequest}`;

/** What sending a card back says when its pull request is not known. */
export const SENT_BACK = "Sent back";

/** Why the owner cannot comment as himself now, or null when he can. */
export const linkHeld = (link: LinkState): string | null =>
	link === "none" ? UNLINKED : link === "needs_relink" ? EXPIRED : null;

/** Why a card's Merge cannot be pressed, the first that applies: the
 * project is stopped, or the owner's GitHub link is missing or expired; null
 * when nothing holds it. */
export const mergeHeld = (link: LinkState, stopped: boolean): string | null =>
	stopped ? STOPPED_PROJECT : linkHeld(link);

/** Whether a card's Merge can be pressed: nothing holds it, and the link is
 * known to be there, which it is not before the status answers. */
export const canMerge = (link: LinkState, stopped: boolean): boolean =>
	mergeHeld(link, stopped) === null && link === "linked";

/** Merge, which opens the confirmation of a card's merge: disabled, with
 * why under it by `heldId`, while `mergeHeld` says it is held, and while
 * another action on the card is under way. */
export function MergeButton({
	primary,
	link,
	stopped,
	heldId,
	busy,
	busyLabel,
	locked,
	label,
	onPress,
}: {
	primary: boolean;
	link: LinkState;
	stopped: boolean;
	/** The id of the `HeldLine` that says why it is held. */
	heldId: string;
	busy: boolean;
	busyLabel?: string;
	locked: boolean;
	/** Its name where the page holds more than one, such as "Merge #12". */
	label?: string;
	onPress: () => void;
}) {
	const held = mergeHeld(link, stopped);
	return (
		<Button
			kind={primary ? "primary" : "secondary"}
			aria-label={label}
			busy={busy}
			busyLabel={busyLabel}
			disabled={!canMerge(link, stopped) || locked}
			aria-describedby={held === null ? undefined : heldId}
			onClick={onPress}
		>
			Merge
		</Button>
	);
}

/** Whether a card's Send back can be pressed: the owner's GitHub link is
 * known to be there, since the comment is written as him. */
export const canSendBack = (link: LinkState): boolean => link === "linked";

/** Send back, which opens the box in which the owner says what a card's
 * developer should change: disabled, with why under it by `heldId`, while
 * `linkHeld` says the link is missing or expired, before the link's state
 * is known, and while another action on the card is under way. */
export function SendBackButton({
	kind = "secondary",
	link,
	heldId,
	busy,
	busyLabel,
	locked,
	label,
	onPress,
}: {
	kind?: ButtonKind;
	link: LinkState;
	/** The id of the `HeldLine` that says why it is held. */
	heldId: string;
	busy: boolean;
	busyLabel?: string;
	locked: boolean;
	/** Its name where the page holds more than one, such as
	 * "Send back #12". */
	label?: string;
	onPress: () => void;
}) {
	const held = linkHeld(link);
	return (
		<Button
			kind={kind}
			aria-label={label}
			busy={busy}
			busyLabel={busyLabel}
			disabled={!busy && (!canSendBack(link) || locked)}
			aria-describedby={held === null ? undefined : heldId}
			onClick={onPress}
		>
			Send back
		</Button>
	);
}

/** Why an action is held, under the buttons, named by them; nothing when
 * nothing holds it. */
export function HeldLine({ id, line }: { id: string; line: string | null }) {
	return line === null ? null : (
		<p id={id} className={styles.why}>
			{line}
		</p>
	);
}

/** Mark as done, which closes one of the owner's steps. */
export function MarkDoneButton({
	kind,
	busy,
	busyLabel,
	locked,
	label,
	onPress,
}: {
	kind: ButtonKind;
	busy: boolean;
	busyLabel?: string;
	locked: boolean;
	/** Its name where the page holds more than one, such as
	 * "Mark as done #12". */
	label?: string;
	onPress: () => void;
}) {
	return (
		<Button
			kind={kind}
			aria-label={label}
			busy={busy}
			busyLabel={busyLabel}
			disabled={locked}
			onClick={onPress}
		>
			{MARK_DONE}
		</Button>
	);
}
