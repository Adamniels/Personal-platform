// What the owner can do with a card that needs him, the one component its item under "Needs you"
// and its own page under Projects both draw, so the two cannot differ: a waiting card's Merge and
// Send back, a stopped card's Run again with its hint or Drop the card, the answers to a card's
// questions, and a refused card's issue. The item is the list's, GET /devflow/api/waiting, read
// once by the frame for both. See "A card's page" and "Stops" in devflow/README.md.
import type { Acting } from "./acting";
import type { ActionsApi, LinkState } from "./actions";
import { AnswerQuestions } from "./question-card";
import { RefusedCardActions } from "./refused-card";
import { StoppedCardActions } from "./stopped-card";
import {
	type CardItem,
	linkable,
	type QuestionCardItem,
	type RefusedCardItem,
	type StoppedCardItem,
	type WaitingList,
} from "./waiting";
import { WaitingCardActions } from "./waiting-card";

/** A card's item on "Needs you", by its kind. */
export type CardNeed =
	| { kind: "waiting"; card: CardItem }
	| { kind: "stopped"; card: StoppedCardItem }
	| { kind: "questions"; card: QuestionCardItem }
	| { kind: "refused"; card: RefusedCardItem };

/** The card's item on the list, undefined when the list holds none. */
export function needOf(
	list: WaitingList,
	project: string,
	number: number,
): CardNeed | undefined {
	const of = (each: { project_id: string; number: number }) =>
		each.project_id === project && each.number === number;
	const waiting = list.cards.find(of);
	if (waiting) return { kind: "waiting", card: waiting };
	const stopped = list.stopped_cards.find(of);
	if (stopped) return { kind: "stopped", card: stopped };
	const questions = list.question_cards.find(of);
	if (questions) return { kind: "questions", card: questions };
	const refused = list.refused_cards.find(of);
	if (refused) return { kind: "refused", card: refused };
	return undefined;
}

export type CardActionsProps = {
	need: CardNeed;
	link: LinkState;
	api: ActionsApi;
	/** Reads again what shows the card. */
	reload: () => Promise<unknown>;
	/** How the page acts, which follows what is under way on the card. */
	acting: Acting<WaitingList>;
};

/** The actions of a card that needs the owner, by its item's kind. */
export function CardActions({
	need,
	link,
	api,
	reload,
	acting,
}: CardActionsProps) {
	switch (need.kind) {
		case "waiting":
			return (
				<WaitingCardActions
					card={need.card}
					primary
					link={link}
					api={api}
					acting={acting}
				/>
			);
		case "stopped":
			return (
				<StoppedCardActions
					card={need.card}
					link={link}
					api={api}
					reload={reload}
					linkable={linkable}
					acting={acting}
				/>
			);
		case "questions":
			return (
				<AnswerQuestions
					card={need.card}
					link={link}
					api={api}
					reload={reload}
					linkable={linkable}
				/>
			);
		case "refused":
			return <RefusedCardActions card={need.card} linkable={linkable} />;
	}
}
