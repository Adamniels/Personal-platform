import {
	type ComponentProps,
	type MouseEvent,
	type ReactNode,
	type Ref,
	useEffect,
	useRef,
} from "react";
import styles from "./page-header.module.css";

/** A page above this one in the path, such as Knowledge above a topic. */
export type PageHeaderLink = {
	label: string;
	/** Its address within the application, such as /brain/knowledge. */
	href: string;
};

/** What the title names: `page`, a page of the menu, in the heading font in
 * capitals; `item`, a thing somebody wrote a title for, as it was written. */
export type PageHeaderKind = "page" | "item";

export type PageHeaderProps = Omit<
	ComponentProps<"header">,
	"title" | "children"
> & {
	/** The page's own name, its one h1. */
	title: string;
	kind?: PageHeaderKind;
	/** The pages above this one, from the top. Left out on a page of the
	 * menu, which has no path. */
	path?: readonly PageHeaderLink[];
	/** The current page's name, last in the path; the title unless given. */
	here?: string;
	/** A status label or a badge, beside the title. */
	status?: ReactNode;
	/** One line about the page, under the title: words, with a link or a time
	 * among them where the page needs one. */
	lede?: ReactNode;
	/** The page's actions, on the right, which wrap under on a phone. */
	actions?: ReactNode;
	/** Called with a link's address when it is pressed plainly, its default
	 * prevented, so it goes within the application; without it, or with a
	 * modifier or the middle button, the link is left to the browser. */
	onNavigate?: (href: string) => void;
	/** The application and the platform, written after the title in the
	 * browser tab: "Memory · Platform" names it "Rules · Memory · Platform".
	 * Without it the tab is left alone. */
	site?: string;
	/** The title's id, for a `main` named by it. */
	titleId?: string;
	/** The title's element, for a page that moves the focus to it. */
	titleRef?: Ref<HTMLHeadingElement>;
	/** The title's level: 1, the page's one h1, everywhere but where the
	 * header is shown inside another page, as the gallery shows it, at 2. */
	level?: 1 | 2;
};

function plain(event: MouseEvent<HTMLAnchorElement>): boolean {
	return !(
		event.defaultPrevented ||
		event.button !== 0 ||
		event.metaKey ||
		event.ctrlKey ||
		event.shiftKey ||
		event.altKey
	);
}

/** The line between two pages of the path, drawn and not read. */
function Slash() {
	return (
		<span aria-hidden="true" className={styles.slash}>
			/
		</span>
	);
}

/** "Page header" in section 2 of design/DESIGN.md: from the top, the path,
 * the title with an optional status beside it, one optional line, and the
 * page's actions on the right. It draws the page's one h1, which can take
 * the focus, see `usePageArrival`. Everything a native header takes passes
 * through. */
export function PageHeader({
	title,
	kind = "page",
	path,
	here,
	status,
	lede,
	actions,
	onNavigate,
	site,
	titleId,
	titleRef,
	level = 1,
	className,
	...rest
}: PageHeaderProps) {
	const Title = level === 1 ? "h1" : "h2";
	useEffect(() => {
		if (site !== undefined) document.title = `${title} · ${site}`;
	}, [title, site]);

	return (
		<header
			className={[styles.header, className].filter(Boolean).join(" ")}
			{...rest}
		>
			<div className={styles.main}>
				{path && path.length > 0 ? (
					<nav aria-label="Where you are" className={styles.path}>
						<ol>
							{path.map((link, index) => (
								<li key={link.href}>
									{index > 0 ? <Slash /> : null}
									<a
										className={styles.link}
										href={link.href}
										onClick={(event) => {
											if (!onNavigate || !plain(event)) return;
											event.preventDefault();
											onNavigate(link.href);
										}}
									>
										{link.label}
									</a>
								</li>
							))}
							<li aria-current="page">
								<Slash />
								{here ?? title}
							</li>
						</ol>
					</nav>
				) : null}
				<div className={styles.heading}>
					<Title
						id={titleId}
						ref={titleRef}
						tabIndex={-1}
						className={`${styles.title} ${kind === "item" ? styles.item : styles.page}`}
					>
						{title}
					</Title>
					{status ? <div className={styles.status}>{status}</div> : null}
				</div>
				{lede ? <p className={styles.lede}>{lede}</p> : null}
			</div>
			{actions ? <div className={styles.actions}>{actions}</div> : null}
		</header>
	);
}

/** Going to another page within an application: when `page`, the address
 * that names it, changes after the first render, the window scrolls to the
 * top and the focus moves to the page's h1, so a screen reader hears where it
 * is. Where the page first opens the focus is left alone. Pass the path, not
 * the query string, so a filter being typed keeps its field. */
export function usePageArrival(page: string): void {
	const last = useRef(page);
	useEffect(() => {
		if (last.current === page) return;
		last.current = page;
		window.scrollTo(0, 0);
		const title = document.querySelector<HTMLElement>("main h1");
		title?.focus({ preventScroll: true });
	}, [page]);
}
