// "Send the whole feature back", on a feature's page and on its item on "Needs you": a
// comment box whose words are posted as the owner on the feature's pull request, which the next
// read of the project takes as his input and starts a fix of the whole feature with, one that is
// not one of its review's rounds. Offered only for a feature that is ready or waits for him, with
// its pull request. A refusal is shown in words, and what shows the feature is read again, and the
// nav bar asked to ask again. Send says "Sending back…" until the request answers, the box then
// closes, and the button says "Updating…" until the page or the list no longer offers it, by
// src/acting.tsx. See "Fixing a feature" in devflow/README.md.
import { Button, type ButtonKind } from "@platform/ui";
import { useId, useState } from "react";
import { type Acting, pressed, SaidLine, SENDING_BACK } from "./acting";
import { EXPIRED, type LinkState, UNLINKED } from "./actions";
import { CommentBox } from "./comment-box";
import styles from "./waiting.module.css";

/** Posts the owner's comment on the feature's pull request, as him. */
export type SendBackFeature = (
	projectId: string,
	number: number,
	comment: string,
) => Promise<void>;

/** Whether a feature in this state, with or without its pull request, may
 * be sent back: it is ready, or it waits for the owner. */
export function canSendBackFeature(
	state: string,
	pullRequest: number | null,
): boolean {
	return (
		pullRequest !== null && (state === "ready" || state === "waiting_for_owner")
	);
}

export type SendBackProps<D> = {
	projectId: string;
	number: number;
	link: LinkState;
	send: SendBackFeature;
	/** How the page acts, which follows the send back until it shows. */
	acting: Acting<D>;
	/** The feature's key in `acting`, which its merge shares. */
	on: string;
	/** Whether the page's data, as read, no longer offers sending it back. */
	sentBack: (data: D) => boolean;
	/** The id of a line beside it that already says why the button cannot be
	 * pressed, the merge's; when given, it points at that line and shows none
	 * of its own, so the line is not said twice. */
	lineShownAt?: string;
	/** The button's kind, secondary unless given. */
	kind?: ButtonKind;
};

/** The button, and the comment box once it is pressed, with what went wrong
 * last and why it cannot be pressed now. */
export function SendBack<D>({
	projectId,
	number,
	link,
	send,
	acting,
	on,
	sentBack,
	lineShownAt,
	kind = "secondary",
}: SendBackProps<D>) {
	const ownLineId = useId();
	const lineId = lineShownAt ?? ownLineId;
	const [writing, setWriting] = useState(false);
	// Nothing to say while the link's state is still being read.
	const line =
		link === "none" ? UNLINKED : link === "needs_relink" ? EXPIRED : null;
	const doing = acting.doing(on);
	const mine = pressed(doing, "send-back");

	async function submit(comment: string): Promise<boolean> {
		const sent = await acting.act(on, {
			what: "send-back",
			number,
			words: SENDING_BACK,
			request: () => send(projectId, number, comment),
			shows: sentBack,
			toast: `Sent back feature #${number}`,
		});
		if (sent) setWriting(false);
		return sent;
	}

	return (
		<div className={styles.footer}>
			<SaidLine said={acting.said(on, "send-back")} />
			{writing ? (
				<CommentBox
					label="What should the developer change in the whole feature?"
					send={submit}
					busyLabel={SENDING_BACK}
					locked={mine.locked}
					cancel={() => setWriting(false)}
				/>
			) : (
				<div className={styles.actions}>
					<Button
						kind={kind}
						busy={mine.busy}
						busyLabel={mine.busyLabel}
						disabled={link !== "linked" || mine.locked}
						aria-describedby={line === null ? undefined : lineId}
						onClick={() => setWriting(true)}
					>
						Send the whole feature back
					</Button>
				</div>
			)}
			{line === null || lineShownAt !== undefined ? null : (
				<p id={lineId} className={styles.why}>
					{line}
				</p>
			)}
		</div>
	);
}
