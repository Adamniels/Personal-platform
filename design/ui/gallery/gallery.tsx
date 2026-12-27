import { ToastProvider } from "../src";
import styles from "./gallery.module.css";
import { BadgeSection } from "./sections/badge-section";
import { ButtonSection } from "./sections/button-section";
import { CardSection } from "./sections/card-section";
import { CheckboxSection } from "./sections/checkbox-section";
import { ChipSection } from "./sections/chip-section";
import { DialogSection } from "./sections/dialog-section";
import { EmptyStateSection } from "./sections/empty-state-section";
import { MenuSection } from "./sections/menu-section";
import { MeterSection } from "./sections/meter-section";
import { NeedsYouBannerSection } from "./sections/needs-you-banner-section";
import { PageHeaderSection } from "./sections/page-header-section";
import { ProgressSection } from "./sections/progress-section";
import { SelectSection } from "./sections/select-section";
import { StatusSection } from "./sections/status-section";
import { StepListSection } from "./sections/step-list-section";
import { SwitchSection } from "./sections/switch-section";
import { TableSection } from "./sections/table-section";
import { TabsSection } from "./sections/tabs-section";
import { TextAreaSection } from "./sections/text-area-section";
import { TextFieldSection } from "./sections/text-field-section";
import { TimelineSection } from "./sections/timeline-section";
import { ToastSection } from "./sections/toast-section";
import { VerdictTileSection } from "./sections/verdict-tile-section";
import { ThemeControl } from "./theme-control";

/** Every component of @platform/ui, one section each, in every kind and
 * state. A new component adds its section here. The page is wrapped in the
 * one ToastProvider a page has. */
export function Gallery() {
	return (
		<ToastProvider>
			<div className={styles.page}>
				<header className={styles.header}>
					<div>
						<h1 className={styles.title}>Component gallery</h1>
						<p className={styles.lead}>
							Every component of @platform/ui, in each kind and state, with the
							values from /design/tokens.css.
						</p>
					</div>
					<ThemeControl />
				</header>
				<main className={styles.sections}>
					<ButtonSection />
					<TextFieldSection />
					<TextAreaSection />
					<SelectSection />
					<CheckboxSection />
					<SwitchSection />
					<BadgeSection />
					<StatusSection />
					<ChipSection />
					<ProgressSection />
					<MeterSection />
					<PageHeaderSection />
					<TabsSection />
					<CardSection />
					<EmptyStateSection />
					<NeedsYouBannerSection />
					<VerdictTileSection />
					<TimelineSection />
					<StepListSection />
					<TableSection />
					<MenuSection />
					<DialogSection />
					<ToastSection />
				</main>
			</div>
		</ToastProvider>
	);
}
