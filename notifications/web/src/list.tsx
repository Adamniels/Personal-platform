// /notifications, "Notifications": what the platform told the owner in the last 30 days, under
// day headings, newest first, 50 at a time. What is new is marked; the page marks what it showed
// read once it has drawn it, and the marks stay until he leaves the page, so he sees what was
// new. See "The list" in notifications/README.md.
import { Button, EmptyState, PageHeader, Status } from "@platform/ui";
import { useCallback, useEffect, useRef, useState } from "react";
import { type Listed, type NotificationsApi, tellTheMenu } from "./api";
import styles from "./list.module.css";
import { SITE, TITLE_ID } from "./settings";

export const SETTINGS_PATH = "/notifications/settings";

const MONTHS = [
	"Jan",
	"Feb",
	"Mar",
	"Apr",
	"May",
	"Jun",
	"Jul",
	"Aug",
	"Sep",
	"Oct",
	"Nov",
	"Dec",
];

const pad = (value: number) => String(value).padStart(2, "0");

/** The calendar day an instant falls on in the owner's time, as a key. */
function dayKey(at: Date): string {
	return `${at.getFullYear()}-${pad(at.getMonth() + 1)}-${pad(at.getDate())}`;
}

/** A day's heading: "Today", "Yesterday", then the date, "28 Dec 2026". */
export function dayHeading(iso: string, now: Date = new Date()): string {
	const at = new Date(iso);
	const day = dayKey(at);
	if (day === dayKey(now)) return "Today";
	const yesterday = new Date(now);
	yesterday.setDate(now.getDate() - 1);
	if (day === dayKey(yesterday)) return "Yesterday";
	return `${at.getDate()} ${MONTHS[at.getMonth()]} ${at.getFullYear()}`;
}

/** The time of day it was sent, "14:05", under its day's heading. */
function timeOf(iso: string): string {
	const at = new Date(iso);
	return `${pad(at.getHours())}:${pad(at.getMinutes())}`;
}

type Day = { key: string; heading: string; rows: Listed[] };

/** The rows under their days, in the order given, newest first. */
function byDay(rows: Listed[], now: Date): Day[] {
	const days: Day[] = [];
	for (const row of rows) {
		const key = dayKey(new Date(row.sent_at));
		const last = days[days.length - 1];
		if (last?.key === key) last.rows.push(row);
		else days.push({ key, heading: dayHeading(row.sent_at, now), rows: [row] });
	}
	return days;
}

export type ListProps = {
	api: NotificationsApi;
	/** Today, for the day headings; the browser's clock unless given. */
	now?: Date;
};

export function List({ api, now }: ListProps) {
	const [rows, setRows] = useState<Listed[] | null>(null);
	const [more, setMore] = useState(false);
	const [error, setError] = useState<string | null>(null);
	const [loadingMore, setLoadingMore] = useState(false);
	const [noDevice, setNoDevice] = useState(false);
	// The newest the page has marked read, so it marks once for what it showed.
	const marked = useRef<string | null>(null);

	const load = useCallback(async () => {
		try {
			const page = await api.list(undefined);
			marked.current = null;
			setRows(page.notifications);
			setMore(page.more);
			setError(null);
		} catch (failed) {
			setError(failed instanceof Error ? failed.message : String(failed));
		}
	}, [api]);

	useEffect(() => {
		void load();
		// Back to the page from what a row opened, kept whole by the browser: drawn again, so
		// what it showed as new and has since been marked read is no longer marked.
		const shown = (event: PageTransitionEvent) => {
			if (event.persisted) void load();
		};
		window.addEventListener("pageshow", shown);
		return () => window.removeEventListener("pageshow", shown);
	}, [load]);

	// Once what is new has been drawn, it is read, up to the newest shown. A failure leaves it
	// new, for the next time the list is opened.
	useEffect(() => {
		const newest = rows?.[0];
		if (!rows || !newest || marked.current === newest.id) return;
		if (!rows.some((row) => row.read_at === null)) return;
		marked.current = newest.id;
		api
			.markShown(newest.id)
			.then(tellTheMenu)
			.catch(() => undefined);
	}, [api, rows]);

	// With nothing in the list, whether a device is on, to say how to turn one on.
	const empty = rows !== null && rows.length === 0;
	useEffect(() => {
		if (!empty) return;
		let live = true;
		api
			.devices()
			.then((devices) => {
				if (live)
					setNoDevice(!devices.some((device) => device.off_at === null));
			})
			.catch(() => undefined);
		return () => {
			live = false;
		};
	}, [api, empty]);

	const showMore = async () => {
		const last = rows?.[rows.length - 1];
		if (!last) return;
		setLoadingMore(true);
		try {
			const page = await api.list(last.id);
			setRows((shown) => [...(shown ?? []), ...page.notifications]);
			setMore(page.more);
			setError(null);
		} catch (failed) {
			setError(failed instanceof Error ? failed.message : String(failed));
		} finally {
			setLoadingMore(false);
		}
	};

	return (
		<main className="page" aria-labelledby={TITLE_ID}>
			<PageHeader
				title="Notifications"
				site={SITE}
				titleId={TITLE_ID}
				actions={
					<a className={styles.secondary} href={SETTINGS_PATH}>
						Settings
					</a>
				}
			/>
			{error === null ? null : (
				<p className={styles.error} role="alert">
					Error: {error}
				</p>
			)}
			{empty ? (
				<EmptyState
					title="Nothing yet"
					detail="What the platform tells you about shows here for 30 days."
					action={
						noDevice ? (
							<a className={styles.secondary} href={SETTINGS_PATH}>
								Turn on notifications
							</a>
						) : undefined
					}
				/>
			) : null}
			{rows === null || empty ? null : (
				<div className={styles.days}>
					{byDay(rows, now ?? new Date()).map((day) => (
						<section
							key={day.key}
							className={styles.day}
							aria-labelledby={`day-${day.key}`}
						>
							<h2 id={`day-${day.key}`} className={styles.heading}>
								{day.heading}
							</h2>
							<ul className={styles.rows}>
								{day.rows.map((row) => (
									<li key={row.id}>
										<Row row={row} />
									</li>
								))}
							</ul>
						</section>
					))}
					{more ? (
						<div className={styles.more}>
							<Button
								kind="secondary"
								busy={loadingMore}
								busyLabel="Loading…"
								onClick={() => void showMore()}
							>
								Show more
							</Button>
						</div>
					) : null}
				</div>
			)}
		</main>
	);
}

/** One notification: the whole row is the link to what it is about. */
function Row({ row }: { row: Listed }) {
	const isNew = row.read_at === null;
	return (
		<a className={styles.row} href={row.path} data-new={isNew}>
			<span className={styles.what}>
				<span className={styles.title}>{row.title}</span>{" "}
				<span className={styles.body}>{row.body}</span>{" "}
				<span className={styles.meta}>
					{row.source_name} · {row.group_name} · {timeOf(row.sent_at)}
				</span>
			</span>
			{isNew ? (
				<>
					{" "}
					<Status className={styles.new} tone="running">
						New
					</Status>
				</>
			) : null}
		</a>
	);
}
