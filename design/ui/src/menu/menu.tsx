import { Check, Ellipsis } from "lucide-react";
import {
	type ComponentProps,
	createContext,
	type KeyboardEvent,
	type ReactNode,
	useCallback,
	useContext,
	useEffect,
	useId,
	useLayoutEffect,
	useRef,
	useState,
} from "react";
import hidden from "../visually-hidden.module.css";
import styles from "./menu.module.css";

/** What an item needs from its menu: closing it, with focus back on the
 * button. */
type MenuContextValue = { close: (focusButton: boolean) => void };

const MenuContext = createContext<MenuContextValue | null>(null);

function useMenu(): MenuContextValue {
	const menu = useContext(MenuContext);
	if (menu === null) throw new Error("A menu item must be inside a Menu.");
	return menu;
}

/** The items of an open menu, in their order, whatever groups hold them. */
const itemsOf = (menu: HTMLElement | null): HTMLElement[] =>
	menu === null
		? []
		: Array.from(
				menu.querySelectorAll<HTMLElement>(
					'[role="menuitem"], [role="menuitemradio"]',
				),
			);

export type MenuProps = Omit<ComponentProps<"div">, "children"> & {
	/** The button's accessible name, such as "Actions for #560", which also
	 * names the menu. */
	label: string;
	/** While true, an action the menu started is under way: the button is
	 * disabled, stays focusable, and says so. */
	busy?: boolean;
	/** `MenuItem`, `MenuLink`, `MenuGroup` and `MenuSeparator`, in their
	 * order. */
	children: ReactNode;
};

/**
 * A menu of actions opened by an icon button, from "Menus" under
 * "Navigation" in design/DESIGN.md: the surface, a 1px border, the medium
 * radius and the first shadow, each item a row high. It follows the
 * keyboard pattern for a menu button: the button says it has a menu and
 * whether it is open; Enter, Space or Down opens it on the first item and Up
 * on the last; Up and Down move and wrap, Home and End go to the ends; Escape
 * closes it and gives focus back to the button, as choosing an item does; Tab
 * and a press outside close it and leave focus where it went. The menu is
 * rendered only while open, so a page holds no hidden items.
 */
export function Menu({
	label,
	busy = false,
	className,
	children,
	...rest
}: MenuProps) {
	// Where focus goes as it opens; null while closed.
	const [open, setOpen] = useState<"first" | "last" | null>(null);
	const wrap = useRef<HTMLDivElement>(null);
	const button = useRef<HTMLButtonElement>(null);
	const menu = useRef<HTMLDivElement>(null);
	const menuId = useId();
	const busyId = useId();
	const shown = open !== null && !busy;

	const close = useCallback((focusButton: boolean) => {
		setOpen(null);
		if (focusButton) button.current?.focus();
	}, []);

	useLayoutEffect(() => {
		if (open === null) return;
		const items = itemsOf(menu.current);
		(open === "first" ? items[0] : items[items.length - 1])?.focus();
	}, [open]);

	// An action under way closes the menu for good, so it does not open again
	// by itself once the action is done.
	useEffect(() => {
		if (busy) setOpen(null);
	}, [busy]);

	useEffect(() => {
		if (!shown) return;
		const pressed = (event: Event) => {
			if (!wrap.current?.contains(event.target as Node)) close(false);
		};
		document.addEventListener("pointerdown", pressed);
		return () => document.removeEventListener("pointerdown", pressed);
	}, [shown, close]);

	function onButtonKey(event: KeyboardEvent<HTMLButtonElement>) {
		if (busy) return;
		if (event.key === "ArrowDown" || event.key === "ArrowUp") {
			event.preventDefault();
			setOpen(event.key === "ArrowDown" ? "first" : "last");
		}
	}

	function onMenuKey(event: KeyboardEvent<HTMLDivElement>) {
		const items = itemsOf(menu.current);
		const at = items.indexOf(document.activeElement as HTMLElement);
		const move = (to: number) => {
			event.preventDefault();
			items[(to + items.length) % items.length]?.focus();
		};
		switch (event.key) {
			case "ArrowDown":
				return move(at + 1);
			case "ArrowUp":
				return move(at < 0 ? items.length - 1 : at - 1);
			case "Home":
				return move(0);
			case "End":
				return move(items.length - 1);
			case "Escape":
				event.preventDefault();
				// So a dialog or a page around it does not take it as well.
				event.stopPropagation();
				return close(true);
			case "Tab":
				return close(false);
			case " ":
				// A link answers Enter by itself; Space chooses it as well, as
				// it does a button item.
				if (document.activeElement instanceof HTMLAnchorElement) {
					event.preventDefault();
					document.activeElement.click();
				}
				return;
		}
	}

	return (
		<div
			{...rest}
			ref={wrap}
			className={[styles.wrap, className].filter(Boolean).join(" ")}
		>
			<button
				ref={button}
				type="button"
				className={styles.button}
				aria-label={label}
				aria-haspopup="menu"
				aria-expanded={shown}
				aria-controls={shown ? menuId : undefined}
				aria-disabled={busy || undefined}
				aria-describedby={busy ? busyId : undefined}
				onClick={() => {
					if (busy) return;
					if (shown) close(false);
					else setOpen("first");
				}}
				onKeyDown={onButtonKey}
			>
				<Ellipsis aria-hidden="true" size={16} />
			</button>
			{busy ? (
				<span id={busyId} className={hidden.hidden}>
					Under way
				</span>
			) : null}
			{shown ? (
				<MenuContext.Provider value={{ close }}>
					<div
						ref={menu}
						id={menuId}
						role="menu"
						aria-label={label}
						className={styles.menu}
						onKeyDown={onMenuKey}
						onClick={(event) => {
							// A link item followed: its own handler, if any, ran first.
							if ((event.target as Element).closest("a")) close(true);
						}}
					>
						{children}
					</div>
				</MenuContext.Provider>
			) : null}
		</div>
	);
}

export type MenuItemProps = Omit<
	ComponentProps<"button">,
	"type" | "role" | "tabIndex" | "onClick" | "onSelect"
> & {
	/** Called when the item is chosen, after the menu closed. */
	onSelect: () => void;
};

/** An action in a menu: a button, which closes the menu and then calls
 * `onSelect`. */
export function MenuItem({
	onSelect,
	className,
	children,
	...rest
}: MenuItemProps) {
	const menu = useMenu();
	return (
		<button
			{...rest}
			type="button"
			role="menuitem"
			tabIndex={-1}
			className={[styles.item, className].filter(Boolean).join(" ")}
			onClick={() => {
				menu.close(true);
				onSelect();
			}}
		>
			{children}
		</button>
	);
}

export type MenuLinkProps = Omit<ComponentProps<"a">, "role" | "tabIndex">;

/** A link in a menu, such as "Open on GitHub": a real link, everything an
 * `a` takes passing through. Following it closes the menu. */
export function MenuLink({ className, children, ...rest }: MenuLinkProps) {
	return (
		<a
			{...rest}
			role="menuitem"
			tabIndex={-1}
			className={[styles.item, className].filter(Boolean).join(" ")}
		>
			{children}
		</a>
	);
}

export type MenuRadioProps = MenuItemProps & {
	/** Whether this is the one chosen of its group, shown by a check. */
	checked: boolean;
};

/** One of a group of choices, such as a priority: a radio item that shows a
 * check when it is the one chosen. Choosing it closes the menu and calls
 * `onSelect`. */
export function MenuRadio({
	checked,
	onSelect,
	className,
	children,
	...rest
}: MenuRadioProps) {
	const menu = useMenu();
	return (
		<button
			{...rest}
			type="button"
			role="menuitemradio"
			aria-checked={checked}
			tabIndex={-1}
			className={[styles.item, className].filter(Boolean).join(" ")}
			onClick={() => {
				menu.close(true);
				onSelect();
			}}
		>
			<span className={styles.text}>{children}</span>
			{checked ? (
				<Check aria-hidden="true" size={16} className={styles.check} />
			) : null}
		</button>
	);
}

export type MenuGroupProps = Omit<ComponentProps<"div">, "role"> & {
	/** The group's heading, in the caption style, which names it. */
	label: string;
};

/** A group of items under a heading, such as "Priority". */
export function MenuGroup({
	label,
	className,
	children,
	...rest
}: MenuGroupProps) {
	const heading = useId();
	return (
		// A group of menu items, which a fieldset, for form controls, is not.
		// biome-ignore lint/a11y/useSemanticElements: see above.
		<div
			{...rest}
			role="group"
			aria-labelledby={heading}
			className={[styles.group, className].filter(Boolean).join(" ")}
		>
			<div id={heading} role="presentation" className={styles.heading}>
				{label}
			</div>
			{children}
		</div>
	);
}

/** A 1px line between the parts of a menu. */
export function MenuSeparator() {
	return <hr className={styles.separator} />;
}
