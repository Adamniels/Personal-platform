// What the owner does from the waiting list, as himself on the code host: the API each item's
// actions use, his link's state, which they need, and a refusal in words. Each kind of item has
// its actions beside it. See "The pages" and "Acting from the page" in devflow/README.md.
import { ApiError } from "./api/client";
import type { FeatureMergeApi } from "./feature-merge";
import type { RunAgainApi } from "./run-again";
import type { SendBackFeature } from "./send-back-feature";
import type { Status } from "./status";

/** How a stopped project is resumed, a card or a feature merged or sent
 * back, a card's questions answered, and a card or feature the owner stopped
 * run again or dropped, Dev flow's API in the page and a test's own in a
 * test. */
export type ActionsApi = FeatureMergeApi &
	RunAgainApi & {
		/** Resumes a stopped project, accepting the commit the page showed. */
		resume: (projectId: string, commit: string) => Promise<void>;
		/** Merges a card's pull request, naming the commit the page showed. */
		mergeCard: (
			projectId: string,
			number: number,
			headCommit: string,
		) => Promise<void>;
		/** Sends a card back with the owner's comment, posted as him on its pull
		 * request, which starts its fix. */
		sendBackCard: (
			projectId: string,
			number: number,
			comment: string,
		) => Promise<void>;
		/** Sends a whole feature back with the owner's comment, posted as him on
		 * its pull request, which starts its fix. */
		sendBackFeature: SendBackFeature;
		/** Sends the owner's answers to a card's questions, one for each in
		 * order, for the reading the page showed; posted as him on its issue,
		 * which queues it. */
		answerCard: (
			cardId: string,
			readingId: string,
			answers: GivenAnswer[],
		) => Promise<void>;
	};

/** One answer as it is sent: the recommendation accepted, or the owner's
 * own text. */
export type GivenAnswer = { accept: true } | { text: string };

/** The caller's GitHub link, undefined until the status has been read. */
export type LinkState = Status["github"]["state"] | undefined;

export const UNLINKED =
	"Link GitHub on the Projects page to merge or comment as yourself.";
export const EXPIRED =
	"Your GitHub link has expired. Link it again on the Projects page to merge or comment.";
const FAILED = "That did not work. Try again.";

/** A refusal in words: the problem's title and what it adds, or a line of
 * our own for anything that is not an answer from Dev flow. */
export function describe(error: unknown): string {
	if (!(error instanceof ApiError)) return FAILED;
	const { title, detail } = error.problem;
	return detail === null ? title : `${title}. ${detail}`;
}
