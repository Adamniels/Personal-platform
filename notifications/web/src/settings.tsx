// /notifications/settings, "Notification settings": turning on notifications on this device, and
// the devices that receive them, each with "Send a test" and "Remove", and what the owner is told
// about, a switch per group. See "The page" and "What you are told about" in
// notifications/README.md.
import { Button, Card, Dialog, PageHeader, Status, Switch } from "@platform/ui";
import { useCallback, useEffect, useState } from "react";
import type { ChosenGroup, Device, GroupPart, NotificationsApi } from "./api";
import { type DeviceBrowser, type Readiness, readiness } from "./device";
import styles from "./settings.module.css";

export const SITE = "Platform";
export const TITLE_ID = "page-title";

/** Where this browser keeps the id of the device it turned on. */
const THIS_DEVICE = "notifications.device";

const WHEN = new Intl.DateTimeFormat("en-GB", {
	day: "numeric",
	month: "short",
	year: "numeric",
	hour: "2-digit",
	minute: "2-digit",
});

/** A place this browser keeps a value, so a test stands in for it. */
export type Keep = { get(): string | null; set(value: string): void };

export const localKeep: Keep = {
	get: () => {
		try {
			return window.localStorage.getItem(THIS_DEVICE);
		} catch {
			return null;
		}
	},
	set: (value) => {
		try {
			window.localStorage.setItem(THIS_DEVICE, value);
		} catch {
			// Private browsing: the page then cannot tell which device is this one.
		}
	},
};

export type SettingsProps = {
	api: NotificationsApi;
	browser: DeviceBrowser;
	keep?: Keep;
};

export function Settings({ api, browser, keep = localKeep }: SettingsProps) {
	const [devices, setDevices] = useState<Device[] | null>(null);
	const [loadError, setLoadError] = useState<string | null>(null);
	const [subscribed, setSubscribed] = useState(false);
	const [ready, setReady] = useState<Readiness>(() => readiness(browser));

	const load = useCallback(async () => {
		try {
			setDevices(await api.devices());
			setLoadError(null);
		} catch (error) {
			setLoadError(error instanceof Error ? error.message : String(error));
		}
	}, [api]);

	useEffect(() => {
		void load();
		void browser
			.subscription()
			.then((subscription) => setSubscribed(subscription !== null))
			.catch(() => setSubscribed(false));
	}, [load, browser]);

	const thisId = subscribed ? keep.get() : null;
	const thisDevice = devices?.find((device) => device.id === thisId) ?? null;

	return (
		<main className="page" aria-labelledby={TITLE_ID}>
			<PageHeader
				path={[{ label: "Settings", href: "/settings" }]}
				title="Notification settings"
				site={SITE}
				titleId={TITLE_ID}
				lede="Where the platform tells you when something waits for you or goes wrong."
			/>
			<div className={styles.cards}>
				<ThisDevice
					api={api}
					browser={browser}
					ready={ready}
					device={thisDevice}
					onTurnedOn={async (device) => {
						keep.set(device.id);
						setSubscribed(true);
						await load();
					}}
					onDenied={() => setReady(readiness(browser))}
				/>
				<YourDevices
					api={api}
					devices={devices}
					error={loadError}
					thisId={thisDevice?.id ?? null}
					onChanged={load}
					onRemovedHere={async () => {
						// This browser's own subscription ends with it, see "Remove" in
						// notifications/README.md. Failing that, the service sends it nothing all
						// the same, since the device is gone.
						await browser.unsubscribe().catch(() => undefined);
						setSubscribed(false);
					}}
				/>
				<ToldAbout api={api} />
			</div>
		</main>
	);
}

type ThisDeviceProps = {
	api: NotificationsApi;
	browser: DeviceBrowser;
	ready: Readiness;
	device: Device | null;
	onTurnedOn(device: Device): Promise<void>;
	onDenied(): void;
};

function ThisDevice({
	api,
	browser,
	ready,
	device,
	onTurnedOn,
	onDenied,
}: ThisDeviceProps) {
	const [busy, setBusy] = useState(false);
	const [error, setError] = useState<string | null>(null);

	if (ready.kind === "home-screen") {
		return (
			<Card title="This device" className={styles.card}>
				<p>
					On an iPhone, the platform can send notifications once it is on your
					Home Screen. To add it:
				</p>
				<ol className={styles.steps}>
					<li>Press Share in Safari.</li>
					<li>Choose "Add to Home Screen".</li>
					<li>Open Platform from your Home Screen.</li>
					<li>Sign in again.</li>
					<li>Come back to this page through Settings.</li>
				</ol>
			</Card>
		);
	}
	if (ready.kind === "unsupported") {
		return (
			<Card title="This device" className={styles.card}>
				<p>
					This browser cannot show notifications from the platform. Try another
					browser on this device.
				</p>
			</Card>
		);
	}
	if (ready.kind === "denied") {
		return (
			<Card title="This device" className={styles.card}>
				<p>Notifications from the platform are blocked on this device.</p>
				<p className={styles.quiet}>
					{ready.apple
						? "To allow them, open the Settings app, choose Notifications, then Platform, and turn on Allow Notifications."
						: "To allow them, open this site's settings from the icon before its address, allow Notifications, then reload this page."}
				</p>
			</Card>
		);
	}

	if (device && device.off_at === null) {
		return (
			<Card
				title="This device"
				className={styles.card}
				aside={<Status tone="done">On</Status>}
			>
				<p>
					Notifications are on for this device, <strong>{device.name}</strong>.
				</p>
			</Card>
		);
	}

	const turnOn = async () => {
		setBusy(true);
		setError(null);
		try {
			const key = await api.pushKey();
			const subscription = await browser.subscribe(key, device?.off_at != null);
			if (!subscription) {
				onDenied();
				return;
			}
			await onTurnedOn(await api.turnOn(subscription));
		} catch (problem) {
			setError(problem instanceof Error ? problem.message : String(problem));
		} finally {
			setBusy(false);
		}
	};

	return (
		<Card
			title="This device"
			className={styles.card}
			footer={
				<Button kind="primary" onClick={() => void turnOn()} disabled={busy}>
					Turn on notifications
				</Button>
			}
		>
			<p>
				Turn on notifications to be told on this device when something waits for
				you.
			</p>
			{error && (
				<p role="alert" className={styles.error}>
					Notifications were not turned on: {error}
				</p>
			)}
		</Card>
	);
}

type YourDevicesProps = {
	api: NotificationsApi;
	devices: Device[] | null;
	error: string | null;
	thisId: string | null;
	onChanged(): Promise<void>;
	onRemovedHere(): Promise<void>;
};

function YourDevices({
	api,
	devices,
	error,
	thisId,
	onChanged,
	onRemovedHere,
}: YourDevicesProps) {
	return (
		<Card title="Your devices" className={`${styles.card} ${styles.wide}`}>
			{error && (
				<p role="alert" className={styles.error}>
					Your devices could not be read: {error}
				</p>
			)}
			{devices === null && !error && (
				<p className={styles.quiet}>Reading your devices…</p>
			)}
			{devices?.length === 0 && (
				<p className={styles.quiet}>No device receives notifications yet.</p>
			)}
			{devices && devices.length > 0 && (
				<ul className={styles.devices} aria-label="Your devices">
					{devices.map((device) => (
						<DeviceRow
							key={device.id}
							api={api}
							device={device}
							here={device.id === thisId}
							onChanged={onChanged}
							onRemoved={async () => {
								if (device.id === thisId) await onRemovedHere();
								await onChanged();
							}}
						/>
					))}
				</ul>
			)}
		</Card>
	);
}

type DeviceRowProps = {
	api: NotificationsApi;
	device: Device;
	here: boolean;
	onChanged(): Promise<void>;
	onRemoved(): Promise<void>;
};

function DeviceRow({
	api,
	device,
	here,
	onChanged,
	onRemoved,
}: DeviceRowProps) {
	const [removing, setRemoving] = useState(false);
	const [removeError, setRemoveError] = useState<string | null>(null);
	const [state, setState] = useState<
		| { kind: "idle" }
		| { kind: "sending" }
		| { kind: "sent" }
		| { kind: "failed"; why: string }
	>({
		kind: "idle",
	});
	const off = device.off_at !== null;

	const send = async () => {
		setState({ kind: "sending" });
		try {
			await api.sendTest(device.id);
			setState({ kind: "sent" });
		} catch (problem) {
			setState({
				kind: "failed",
				why: problem instanceof Error ? problem.message : String(problem),
			});
		}
		await onChanged();
	};

	return (
		<li className={styles.device}>
			<div className={styles.words}>
				<span className={styles.name}>
					{device.name}
					{here && <span className={styles.here}> · this device</span>}
				</span>
				{off ? (
					<span className={styles.quiet}>
						No longer receives notifications. Turn it on again on that device.
					</span>
				) : (
					<span className={styles.when}>
						{device.last_sent_at
							? `Last sent ${WHEN.format(new Date(device.last_sent_at))}`
							: "Nothing sent yet"}
					</span>
				)}
				<span
					role="status"
					className={state.kind === "failed" ? styles.error : styles.quiet}
				>
					{state.kind === "sent" && "Sent."}
					{state.kind === "failed" && `Not sent: ${state.why}`}
				</span>
			</div>
			<div className={styles.actions}>
				{!off && (
					<Button
						onClick={() => void send()}
						disabled={state.kind === "sending"}
						aria-label={`Send a test to ${device.name}`}
					>
						Send a test
					</Button>
				)}
				<Button
					kind="ghost"
					onClick={() => {
						setRemoveError(null);
						setRemoving(true);
					}}
					aria-label={`Remove ${device.name}`}
				>
					Remove
				</Button>
			</div>
			<Dialog
				open={removing}
				title={`Remove ${device.name}?`}
				confirmLabel="Remove"
				busyLabel="Removing…"
				kind="destructive"
				onCancel={() => setRemoving(false)}
				onConfirm={async () => {
					try {
						await api.removeDevice(device.id);
					} catch (problem) {
						setRemoveError(
							problem instanceof Error ? problem.message : String(problem),
						);
						return;
					}
					setRemoving(false);
					await onRemoved();
				}}
			>
				<p>
					Nothing more is sent to it.
					{here
						? " Notifications end on this device too."
						: " To be told on it again, turn notifications on there."}
				</p>
				{removeError && (
					<p role="alert" className={styles.error}>
						Not removed: {removeError}
					</p>
				)}
			</Dialog>
		</li>
	);
}

/** "What you are told about": one part per source's display name, in alphabetical order, and
 * in each a switch per group, in the source's own order. A switch saves at once, for every
 * device; one that could not be saved goes back and says so. */
function ToldAbout({ api }: { api: NotificationsApi }) {
	const [parts, setParts] = useState<GroupPart[] | null>(null);
	const [error, setError] = useState<string | null>(null);

	useEffect(() => {
		let live = true;
		api
			.groups()
			.then((read) => live && setParts(read))
			.catch(
				(problem) =>
					live &&
					setError(
						problem instanceof Error ? problem.message : String(problem),
					),
			);
		return () => {
			live = false;
		};
	}, [api]);

	return (
		<Card
			title="What you are told about"
			className={`${styles.card} ${styles.whole}`}
		>
			{error && (
				<p role="alert" className={styles.error}>
					What you are told about could not be read: {error}
				</p>
			)}
			{parts === null && !error && (
				<p className={styles.quiet}>Reading what you are told about…</p>
			)}
			{parts?.length === 0 && (
				<p className={styles.quiet}>
					Nothing tells you anything yet. A feature that sends notifications
					shows here by itself.
				</p>
			)}
			{parts?.map((part) => (
				<section key={part.name} className={styles.part} aria-label={part.name}>
					<h3 className={styles.partName}>{part.name}</h3>
					<ul className={styles.groups}>
						{part.groups.map((group) => (
							<GroupRow
								key={`${group.source}/${group.key}`}
								api={api}
								group={group}
							/>
						))}
					</ul>
				</section>
			))}
		</Card>
	);
}

function GroupRow({
	api,
	group,
}: {
	api: NotificationsApi;
	group: ChosenGroup;
}) {
	const [on, setOn] = useState(group.on);
	const [saving, setSaving] = useState(false);
	const [failed, setFailed] = useState<string | null>(null);

	const choose = async (next: boolean) => {
		setOn(next);
		setSaving(true);
		setFailed(null);
		try {
			setOn((await api.choose(group.source, group.key, next)).on);
		} catch (problem) {
			// Back to what the service keeps, and saying why.
			setOn(!next);
			setFailed(problem instanceof Error ? problem.message : String(problem));
		} finally {
			setSaving(false);
		}
	};

	return (
		<li className={styles.group}>
			<Switch
				label={group.name}
				help={group.description}
				checked={on}
				disabled={saving}
				onChange={(event) => void choose(event.currentTarget.checked)}
			/>
			{failed && (
				<p role="alert" className={styles.error}>
					{on ? "Not turned off" : "Not turned on"}: {failed}
				</p>
			)}
		</li>
	);
}
