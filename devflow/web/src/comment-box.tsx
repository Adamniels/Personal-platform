// A comment box for sending work back: the owner's words in a text area, Send while they are not
// empty, and Cancel. What sending does, and what a refusal shows, is the caller's; the box keeps
// his words until a send succeeds, so a refused one can be sent again. While a send is under way
// Send is busy, saying `busyLabel` when given, and the words and Cancel are locked, since closing
// the box would not stop it. Used by "Send back" on the board and a feature's page, for a card, a
// decision and the whole feature. See "Sending a card back" and "Fixing a feature" in
// devflow/README.md.
import { Button, TextArea } from "@platform/ui";
import { type FormEvent, useState } from "react";
import styles from "./waiting.module.css";

export type CommentBoxProps = {
	/** The text area's label, which asks what to write. */
	label: string;
	/** Sends the words, answering whether they were sent, which empties
	 * the box. */
	send: (comment: string) => Promise<boolean>;
	/** Closes the box without sending. */
	cancel: () => void;
	/** What Send says while a send is under way, such as "Sending back…". */
	busyLabel?: string;
	/** Whether something else is under way on what it sends back, such as
	 * its merge, so Send cannot be pressed; the words can still be written. */
	locked?: boolean;
};

/** The form: the text area, then Send and Cancel. */
export function CommentBox({
	label,
	send,
	cancel,
	busyLabel,
	locked = false,
}: CommentBoxProps) {
	const [text, setText] = useState("");
	const [sending, setSending] = useState(false);

	async function submit(event: FormEvent) {
		event.preventDefault();
		if (sending || locked || text.trim() === "") return;
		setSending(true);
		try {
			if (await send(text)) setText("");
		} finally {
			setSending(false);
		}
	}

	return (
		<form className={styles.comment} onSubmit={submit}>
			<TextArea
				label={label}
				value={text}
				rows={4}
				readOnly={sending}
				onChange={(event) => setText(event.target.value)}
			/>
			<div className={styles.actions}>
				<Button
					type="submit"
					busy={sending}
					busyLabel={busyLabel}
					disabled={!sending && (locked || text.trim() === "")}
				>
					Send
				</Button>
				<Button
					kind="ghost"
					aria-disabled={sending || undefined}
					onClick={() => {
						if (sending) return;
						setText("");
						cancel();
					}}
				>
					Cancel
				</Button>
			</div>
		</form>
	);
}
