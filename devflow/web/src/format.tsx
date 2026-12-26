// The one formatting text from the code host gets: `code` becomes a code element and **bold** a
// strong element, as React elements, and everything else stays exactly as written, shown as text.
// A step's text, src/rich-text.tsx, takes links too, [words](https://...), only an https address,
// opened in a new tab with rel="noreferrer"; every other text keeps a link as written. No
// Markdown library, since a pull request's text needs no more than this to read well, and no HTML
// is ever inserted, since anyone who can write on the code host writes this text. See "Text read
// from a code host is data" in devflow/docs/devflow-architecture.md.
import type { ReactNode } from "react";

const TICK = "`";
const BOLD = "**";

/** What the formatter makes beyond code and bold. */
export type InlineOptions = {
	/** Whether [words](address) is a link, when the address is https. */
	links?: boolean;
};

/** The address of a link when it may be one: an https URL, so no other
 * scheme, `javascript:` among them, can run in the page. */
export function httpsAddress(address: string): string | null {
	if (!address.startsWith("https://")) return null;
	try {
		return new URL(address).protocol === "https:" ? address : null;
	} catch {
		return null;
	}
}

/** A link written as [words](address) at `at`, with no line break in it and
 * no space in its address, or null. */
function linkAt(
	text: string,
	at: number,
): { words: string; address: string; end: number } | null {
	const close = text.indexOf("](", at + 1);
	if (close <= at + 1) return null;
	const words = text.slice(at + 1, close);
	if (words.includes("\n") || words.includes("[")) return null;
	const end = text.indexOf(")", close + 2);
	if (end === -1) return null;
	const address = text.slice(close + 2, end);
	if (address === "" || /\s/.test(address)) return null;
	return { words, address, end: end + 1 };
}

/** The text as React nodes: each backtick pair a code element, each pair of
 * double asterisks a strong element, which may hold code, and with `links`
 * each [words](https address) a link. A mark without its closing one, or with
 * nothing between the two, stays as written, and so does a link to any other
 * address and an image, ![words](address). */
export function formatInline(
	text: string,
	options: InlineOptions = {},
): ReactNode[] {
	const nodes: ReactNode[] = [];
	let plain = "";
	let at = 0;
	const flush = () => {
		if (plain !== "") nodes.push(plain);
		plain = "";
	};

	while (at < text.length) {
		if (text.startsWith(TICK, at)) {
			const end = text.indexOf(TICK, at + 1);
			if (end > at + 1) {
				flush();
				nodes.push(<code key={nodes.length}>{text.slice(at + 1, end)}</code>);
				at = end + 1;
				continue;
			}
		} else if (text.startsWith(BOLD, at)) {
			const end = text.indexOf(BOLD, at + BOLD.length);
			if (end > at + BOLD.length) {
				flush();
				nodes.push(
					<strong key={nodes.length}>
						{formatInline(text.slice(at + BOLD.length, end), options)}
					</strong>,
				);
				at = end + BOLD.length;
				continue;
			}
			// Not bold: both asterisks are text, so the second does not
			// open a pair of its own.
			plain += BOLD;
			at += BOLD.length;
			continue;
		} else if (options.links && text.startsWith("![", at)) {
			// An image stays as written, its link part included.
			const image = linkAt(text, at + 1);
			if (image !== null) {
				plain += text.slice(at, image.end);
				at = image.end;
				continue;
			}
		} else if (options.links && text[at] === "[") {
			const link = linkAt(text, at);
			const address = link === null ? null : httpsAddress(link.address);
			if (link !== null && address !== null) {
				flush();
				nodes.push(
					<a key={nodes.length} href={address} target="_blank" rel="noreferrer">
						{formatInline(link.words, { links: false })}
					</a>,
				);
				at = link.end;
				continue;
			}
			if (link !== null) {
				// A link to any other address stays as written, whole.
				plain += text.slice(at, link.end);
				at = link.end;
				continue;
			}
		}
		plain += text[at];
		at += 1;
	}
	flush();
	return nodes;
}

/** Text from the code host, formatted as `formatInline` says. */
export function Inline({ text }: { text: string }) {
	return <>{formatInline(text)}</>;
}
