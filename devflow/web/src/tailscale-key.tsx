// The Tailscale key on the Projects page, the fourth line of Connections: the secret of an OAuth
// client the owner makes in Tailscale, whose tag is tag:try, which a machine is given for the node
// that gives a copy of a feature an address of its own. It goes in once and is never shown again,
// not even in part: the page knows only whether one is set and when it was given. Drawn as the API
// key's line. See "Trying a feature" in devflow/README.md.
import { Button, Dialog, Status, TextField } from "@platform/ui";
import { type FormEvent, useEffect, useState } from "react";
import { ApiError, type GetAnswer } from "./api/client";
import styles from "./claude-login.module.css";
import { Connection } from "./connection";
import line from "./connection.module.css";
import { useFocusBack } from "./focus-back";
import { NetworkIcon } from "./icons";

export type TailscaleKeyStatus = GetAnswer<"/tailscale-key">;

export const NAME = "Tailscale, for trying features";
export const NOT_A_SECRET =
	"That is not an OAuth client's secret. Make one in Tailscale whose tag is tag:try and paste all of it, tskey-client-…";
export const SECRET_NOT_SAVED = "The Tailscale key was not saved. Try again.";
export const SECRET_NOT_REMOVED =
	"The Tailscale key was not removed. Try again.";
/** The one line saying what the key may do. */
export const MAY = "It may only add nodes tagged tag:try to your network.";

/** How the line reads and changes the key, Dev flow's API in the page and a
 * test's own in a test. */
export type TailscaleKeyApi = {
	loadTailscale: () => Promise<TailscaleKeyStatus>;
	saveTailscale: (key: string) => Promise<TailscaleKeyStatus>;
	removeTailscale: () => Promise<void>;
};

/** The Tailscale key as a line of Connections: where it stands, when it was
 * given, and "Give a key" or "Replace", which opens a password field below
 * the line with what the key may do; "Remove", behind a confirmation, is
 * beside the field once one is set. Nothing before the status answers. */
export function TailscaleKey({
	loadTailscale,
	saveTailscale,
	removeTailscale,
}: TailscaleKeyApi) {
	const [status, setStatus] = useState<TailscaleKeyStatus>();
	const [open, setOpen] = useState(false);
	const [key, setKey] = useState("");
	const [saving, setSaving] = useState(false);
	const [invalid, setInvalid] = useState(false);
	const [error, setError] = useState<string | null>(null);
	const [confirming, setConfirming] = useState(false);
	const [opener, giveBack] = useFocusBack();

	useEffect(() => {
		let current = true;
		loadTailscale().then(
			(answer) => {
				if (current) setStatus(answer);
			},
			() => {
				if (current) setStatus(undefined);
			},
		);
		return () => {
			current = false;
		};
	}, [loadTailscale]);

	if (status === undefined) return null;

	const save = async (event: FormEvent) => {
		event.preventDefault();
		setSaving(true);
		try {
			setStatus(await saveTailscale(key));
			setInvalid(false);
			setError(null);
			giveBack();
			setOpen(false);
		} catch (refused) {
			const notASecret =
				refused instanceof ApiError && refused.problem.status === 422;
			setInvalid(notASecret);
			setError(notASecret ? null : SECRET_NOT_SAVED);
		}
		// Emptied either way: the field never keeps a key, given or refused.
		setKey("");
		setSaving(false);
	};

	const close = () => {
		giveBack();
		setOpen(false);
		setKey("");
		setInvalid(false);
	};

	const confirmRemove = async () => {
		try {
			await removeTailscale();
			setStatus({ set: false, given_at: null });
			setError(null);
			giveBack();
			setOpen(false);
		} catch {
			setError(SECRET_NOT_REMOVED);
		}
		setConfirming(false);
	};

	return (
		<>
			<Connection
				name={NAME}
				icon={<NetworkIcon />}
				line={
					status.set && status.given_at !== null
						? `given ${day(status.given_at)}`
						: "gives a copy an address of its own"
				}
				status={
					status.set ? (
						<Status tone="done">Given</Status>
					) : (
						<Status tone="idle">Not set</Status>
					)
				}
				action={
					<Button
						kind="ghost"
						ref={opener}
						aria-expanded={open}
						onClick={() => setOpen(true)}
					>
						{status.set ? "Replace" : "Give a key"}
					</Button>
				}
			>
				{error === null ? null : (
					<p className={line.error} role="alert">
						{error}
					</p>
				)}
				{open ? (
					<form className={styles.form} onSubmit={save}>
						<TextField
							label="OAuth client secret"
							type="password"
							autoComplete="off"
							spellCheck={false}
							value={key}
							help={MAY}
							error={invalid ? NOT_A_SECRET : undefined}
							onChange={(event) => setKey(event.target.value)}
						/>
						<div className={styles.actions}>
							<Button
								kind="secondary"
								type="submit"
								disabled={saving || key.trim() === ""}
							>
								Save
							</Button>
							<Button kind="ghost" onClick={close}>
								Cancel
							</Button>
							{status.set ? (
								<Button
									kind="ghost"
									className={styles.remove}
									onClick={() => setConfirming(true)}
								>
									Remove
								</Button>
							) : null}
						</div>
					</form>
				) : null}
			</Connection>
			<Dialog
				open={confirming}
				title="Remove the Tailscale key?"
				confirmLabel="Remove the key"
				kind="destructive"
				onConfirm={confirmRemove}
				onCancel={() => setConfirming(false)}
			>
				Dev flow forgets the key. No feature can be tried until you give it a
				new one.
			</Dialog>
		</>
	);
}

const DATE = new Intl.DateTimeFormat("en-GB", { dateStyle: "medium" });

/** A day, in the reader's own zone. */
const day = (at: string) => DATE.format(new Date(at));
