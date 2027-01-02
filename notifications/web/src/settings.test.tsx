import {
	cleanup,
	fireEvent,
	render,
	screen,
	waitFor,
	within,
} from "@testing-library/react";
import {
	afterAll,
	afterEach,
	beforeEach,
	describe,
	expect,
	test,
	vi,
} from "vitest";
import type { Device, GroupPart, NotificationsApi } from "./api";
import type { DeviceBrowser, SubscriptionJson } from "./device";
import { type Keep, Settings } from "./settings";

afterEach(cleanup);

const IPHONE_SAFARI =
	"Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.0 Mobile/15E148 Safari/604.1";
const CHROME_ON_MAC =
	"Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0.0.0 Safari/537.36";

const SUBSCRIPTION: SubscriptionJson = {
	endpoint: "https://fcm.googleapis.com/fcm/send/abc",
	keys: { p256dh: "p256dh", auth: "auth" },
};

function device(overrides: Partial<Device> = {}): Device {
	return {
		id: "0190a8f0-0000-7000-8000-000000000001",
		name: "Chrome on Mac",
		added_at: "2027-01-02T09:00:00Z",
		last_sent_at: null,
		off_at: null,
		...overrides,
	};
}

function fakeBrowser(overrides: Partial<DeviceBrowser> = {}): DeviceBrowser {
	return {
		userAgent: CHROME_ON_MAC,
		maxTouchPoints: 0,
		standalone: false,
		pushSupported: true,
		permission: () => "default",
		subscription: async () => null,
		subscribe: vi.fn(async () => SUBSCRIPTION),
		unsubscribe: vi.fn(async () => undefined),
		...overrides,
	};
}

function fakeApi(
	devices: Device[] = [],
	parts: GroupPart[] = [],
): NotificationsApi {
	let list = [...devices];
	const unused = async () => {
		throw new Error("not called by the settings page");
	};
	return {
		list: unused,
		markShown: unused,
		markOne: unused,
		devices: vi.fn(async () => [...list]),
		pushKey: vi.fn(async () => "BPUHZGxywAmS6t1"),
		turnOn: vi.fn(async () => {
			const made = device();
			list.push(made);
			return made;
		}),
		sendTest: vi.fn(async (id: string) => {
			const found = list.find((one) => one.id === id);
			if (!found) throw new Error("the device does not exist");
			found.last_sent_at = "2027-01-02T10:04:00Z";
			return found;
		}),
		removeDevice: vi.fn(async (id: string) => {
			list = list.filter((one) => one.id !== id);
		}),
		groups: vi.fn(async () => parts),
		choose: vi.fn(async (source: string, key: string, on: boolean) => {
			const group = parts
				.flatMap((part) => part.groups)
				.find((one) => one.source === source && one.key === key);
			if (!group) throw new Error("the group does not exist");
			return { ...group, on };
		}),
	};
}

function memoryKeep(): Keep {
	let value: string | null = null;
	return {
		get: () => value,
		set: (next) => {
			value = next;
		},
	};
}

function thisDevice() {
	return screen.getByRole("article", { name: "This device" });
}

describe("turning on says what is missing", () => {
	test("with no push support on an iPhone's Safari, it shows how to add the platform to the Home Screen", async () => {
		render(
			<Settings
				api={fakeApi()}
				browser={fakeBrowser({
					userAgent: IPHONE_SAFARI,
					maxTouchPoints: 5,
					pushSupported: false,
				})}
				keep={memoryKeep()}
			/>,
		);

		const card = thisDevice();
		const steps = within(card)
			.getAllByRole("listitem")
			.map((step) => step.textContent);
		expect(steps).toEqual([
			"Press Share in Safari.",
			'Choose "Add to Home Screen".',
			"Open Platform from your Home Screen.",
			"Sign in again.",
			"Come back to this page through Settings.",
		]);
		expect(within(card).queryByRole("button")).toBeNull();
		await screen.findByText("No device receives notifications yet.");
	});

	test("an iPad's Safari, which names itself a Mac, is shown the same", () => {
		const ipad = CHROME_ON_MAC.replace(/Chrome\/\S+ /, "Version/18.0 ");
		render(
			<Settings
				api={fakeApi()}
				browser={fakeBrowser({
					userAgent: ipad,
					maxTouchPoints: 5,
					pushSupported: false,
				})}
				keep={memoryKeep()}
			/>,
		);

		expect(
			within(thisDevice()).getByText("Press Share in Safari."),
		).toBeTruthy();
	});

	test("a browser without push, elsewhere, says so and offers nothing", () => {
		render(
			<Settings
				api={fakeApi()}
				browser={fakeBrowser({ pushSupported: false })}
				keep={memoryKeep()}
			/>,
		);

		expect(
			within(thisDevice()).getByText(/This browser cannot show notifications/),
		).toBeTruthy();
		expect(within(thisDevice()).queryByRole("button")).toBeNull();
	});

	test("with the permission denied, it says where to change it", () => {
		const { unmount } = render(
			<Settings
				api={fakeApi()}
				browser={fakeBrowser({ permission: () => "denied" })}
				keep={memoryKeep()}
			/>,
		);
		expect(
			within(thisDevice()).getByText(/blocked on this device/),
		).toBeTruthy();
		expect(within(thisDevice()).getByText(/this site's settings/)).toBeTruthy();
		expect(within(thisDevice()).queryByRole("button")).toBeNull();
		unmount();

		// On an iPhone's Home Screen app, in the Settings app.
		render(
			<Settings
				api={fakeApi()}
				browser={fakeBrowser({
					userAgent: IPHONE_SAFARI,
					standalone: true,
					permission: () => "denied",
				})}
				keep={memoryKeep()}
			/>,
		);
		expect(
			within(thisDevice()).getByText(
				/open the Settings app, choose Notifications, then Platform/,
			),
		).toBeTruthy();
	});

	test("with support, it shows the button, which turns this device on", async () => {
		const api = fakeApi();
		const browser = fakeBrowser();
		render(<Settings api={api} browser={browser} keep={memoryKeep()} />);

		const button = within(thisDevice()).getByRole("button", {
			name: "Turn on notifications",
		});
		fireEvent.click(button);

		await within(thisDevice()).findByText(
			/Notifications are on for this device/,
		);
		expect(browser.subscribe).toHaveBeenCalledWith("BPUHZGxywAmS6t1", false);
		expect(api.turnOn).toHaveBeenCalledWith(SUBSCRIPTION);
		const list = screen.getByRole("list", { name: "Your devices" });
		expect(within(list).getByText("Chrome on Mac")).toBeTruthy();
		expect(within(list).getByText("· this device")).toBeTruthy();
	});

	test("a permission refused at the press says where to change it", async () => {
		let permission: NotificationPermission = "default";
		const browser = fakeBrowser({
			permission: () => permission,
			subscribe: vi.fn(async () => {
				permission = "denied";
				return null;
			}),
		});
		render(<Settings api={fakeApi()} browser={browser} keep={memoryKeep()} />);

		fireEvent.click(
			within(thisDevice()).getByRole("button", {
				name: "Turn on notifications",
			}),
		);

		await within(thisDevice()).findByText(/blocked on this device/);
	});
});

describe("your devices", () => {
	test("each shows its name and when something was last sent, and Send a test says it was sent", async () => {
		const api = fakeApi([
			device(),
			device({
				id: "0190a8f0-0000-7000-8000-000000000002",
				name: "iPhone",
				off_at: "2027-01-01T08:00:00Z",
			}),
		]);
		render(<Settings api={api} browser={fakeBrowser()} keep={memoryKeep()} />);

		const list = await screen.findByRole("list", { name: "Your devices" });
		const [mac, phone] = within(list).getAllByRole("listitem") as [
			HTMLElement,
			HTMLElement,
		];
		expect(within(mac).getByText("Nothing sent yet")).toBeTruthy();
		// One that is off says so, and offers no test, only its removal.
		expect(
			within(phone).getByText(
				"No longer receives notifications. Turn it on again on that device.",
			),
		).toBeTruthy();
		expect(
			within(phone)
				.getAllByRole("button")
				.map((button) => button.getAttribute("aria-label")),
		).toEqual(["Remove iPhone"]);

		fireEvent.click(
			within(mac).getByRole("button", { name: "Send a test to Chrome on Mac" }),
		);

		await waitFor(() =>
			expect(within(mac).getByRole("status").textContent).toMatch(/^Sent\./),
		);
		expect(within(mac).getByText(/^Last sent 2 Jan 2027/)).toBeTruthy();
		// "Sent", never "Delivered": a push service taking it does not prove the phone showed it.
		expect(document.body.textContent).not.toMatch(/Delivered/i);
	});

	test("a test that was not sent says why", async () => {
		const api = fakeApi([device()]);
		api.sendTest = vi.fn(async () => {
			throw new Error("not sent: the push service answered 503");
		});
		render(<Settings api={api} browser={fakeBrowser()} keep={memoryKeep()} />);

		const list = await screen.findByRole("list", { name: "Your devices" });
		fireEvent.click(within(list).getByRole("button", { name: /Send a test/ }));

		await waitFor(() =>
			expect(within(list).getByRole("status").textContent).toMatch(/503/),
		);
	});

	test("the page is Notification settings, under Settings", () => {
		render(
			<Settings api={fakeApi()} browser={fakeBrowser()} keep={memoryKeep()} />,
		);

		expect(screen.getByRole("heading", { level: 1 }).textContent).toBe(
			"Notification settings",
		);
		const where = screen.getByRole("navigation", { name: "Where you are" });
		expect(
			within(where)
				.getByRole("link", { name: "Settings" })
				.getAttribute("href"),
		).toBe("/settings");
		expect(document.title).toBe("Notification settings · Platform");
	});
});

// jsdom has HTMLDialogElement but neither showModal nor close; these stand in
// for the browser's, as design/ui's own dialog tests do.
beforeEach(() => {
	HTMLDialogElement.prototype.showModal = function (this: HTMLDialogElement) {
		this.open = true;
	};
	HTMLDialogElement.prototype.close = function (this: HTMLDialogElement) {
		if (!this.open) return;
		this.open = false;
		this.dispatchEvent(new Event("close"));
	};
});

afterAll(() => {
	Reflect.deleteProperty(HTMLDialogElement.prototype, "showModal");
	Reflect.deleteProperty(HTMLDialogElement.prototype, "close");
});

const PARTS: GroupPart[] = [
	{
		name: "Dev flow",
		groups: [
			{
				source: "devflow",
				key: "stopped",
				name: "Something stopped",
				description: "A card or a feature stopped and waits for you.",
				on: true,
			},
			{
				source: "devflow",
				key: "decisions",
				name: "Decisions to look at",
				description: "A decision an agent made that you may want to change.",
				on: false,
			},
		],
	},
	{
		name: "Platform",
		groups: [
			{
				source: "backup",
				key: "backups",
				name: "Backups",
				description: "The nightly backup failed or is missing.",
				on: true,
			},
		],
	},
];

function toldAbout() {
	return screen.getByRole("article", { name: "What you are told about" });
}

describe("what you are told about", () => {
	test("the page is This device, Your devices, then What you are told about", () => {
		render(
			<Settings
				api={fakeApi([], PARTS)}
				browser={fakeBrowser()}
				keep={memoryKeep()}
			/>,
		);

		expect(
			screen
				.getAllByRole("heading", { level: 2 })
				.map((heading) => heading.textContent),
		).toEqual(["This device", "Your devices", "What you are told about"]);
	});

	test("one part per source with a switch per group, its name and its description", async () => {
		render(
			<Settings
				api={fakeApi([], PARTS)}
				browser={fakeBrowser()}
				keep={memoryKeep()}
			/>,
		);

		const devflow = await within(toldAbout()).findByRole("region", {
			name: "Dev flow",
		});
		const switches = within(devflow).getAllByRole(
			"switch",
		) as HTMLInputElement[];
		expect(switches.map((one) => one.checked)).toEqual([true, false]);
		const stopped = within(devflow).getByRole("switch", {
			name: "Something stopped",
		});
		expect(stopped.getAttribute("aria-describedby")).toBeTruthy();
		expect(
			within(devflow).getByText(
				"A card or a feature stopped and waits for you.",
			),
		).toBeTruthy();
		expect(
			within(toldAbout())
				.getAllByRole("heading", { level: 3 })
				.map((heading) => heading.textContent),
		).toEqual(["Dev flow", "Platform"]);
	});

	test("a switch saves at once", async () => {
		const api = fakeApi([], PARTS);
		render(<Settings api={api} browser={fakeBrowser()} keep={memoryKeep()} />);

		const decisions = (await within(toldAbout()).findByRole("switch", {
			name: "Decisions to look at",
		})) as HTMLInputElement;
		fireEvent.click(decisions);

		expect(api.choose).toHaveBeenCalledWith("devflow", "decisions", true);
		await waitFor(() => expect(decisions.disabled).toBe(false));
		expect(decisions.checked).toBe(true);
		expect(within(toldAbout()).queryByRole("alert")).toBeNull();
	});

	test("a switch that could not be saved goes back and says so", async () => {
		const api = fakeApi([], PARTS);
		api.choose = vi.fn(async () => {
			throw new Error("the notification service answered 503");
		});
		render(<Settings api={api} browser={fakeBrowser()} keep={memoryKeep()} />);

		const stopped = (await within(toldAbout()).findByRole("switch", {
			name: "Something stopped",
		})) as HTMLInputElement;
		fireEvent.click(stopped);

		const alert = await within(toldAbout()).findByRole("alert");
		expect(alert.textContent).toBe(
			"Not turned off: the notification service answered 503",
		);
		expect(stopped.checked).toBe(true);
		expect(stopped.disabled).toBe(false);
	});

	test("with nothing on offer, it says a feature shows here by itself", async () => {
		render(
			<Settings api={fakeApi()} browser={fakeBrowser()} keep={memoryKeep()} />,
		);

		expect(
			await within(toldAbout()).findByText(/Nothing tells you anything yet/),
		).toBeTruthy();
	});
});

describe("removing a device", () => {
	const IPHONE = device({
		id: "0190a8f0-0000-7000-8000-000000000002",
		name: "iPhone",
	});

	test("Remove asks in a dialog, and the device goes", async () => {
		const api = fakeApi([device(), IPHONE]);
		const browser = fakeBrowser();
		render(<Settings api={api} browser={browser} keep={memoryKeep()} />);

		const list = await screen.findByRole("list", { name: "Your devices" });
		fireEvent.click(
			within(list).getByRole("button", { name: "Remove iPhone" }),
		);
		const dialog = screen.getByRole("dialog", { name: "Remove iPhone?" });
		// Cancel leaves it.
		fireEvent.click(within(dialog).getByRole("button", { name: "Cancel" }));
		expect(api.removeDevice).not.toHaveBeenCalled();

		fireEvent.click(
			within(list).getByRole("button", { name: "Remove iPhone" }),
		);
		fireEvent.click(
			within(screen.getByRole("dialog", { name: "Remove iPhone?" })).getByRole(
				"button",
				{ name: "Remove" },
			),
		);

		await waitFor(() =>
			expect(within(list).getAllByRole("listitem")).toHaveLength(1),
		);
		expect(api.removeDevice).toHaveBeenCalledWith(IPHONE.id);
		expect(within(list).getByRole("listitem").textContent).toMatch(
			/Chrome on Mac/,
		);
		// Another device: this browser's own subscription stays.
		expect(browser.unsubscribe).not.toHaveBeenCalled();
	});

	test("removing the device he is on also ends the browser's own subscription", async () => {
		const api = fakeApi([device()]);
		const browser = fakeBrowser({ subscription: async () => SUBSCRIPTION });
		const keep = memoryKeep();
		keep.set(device().id);
		render(<Settings api={api} browser={browser} keep={keep} />);

		await within(thisDevice()).findByText(
			/Notifications are on for this device/,
		);
		const list = screen.getByRole("list", { name: "Your devices" });
		fireEvent.click(
			within(list).getByRole("button", { name: "Remove Chrome on Mac" }),
		);
		const dialog = screen.getByRole("dialog", {
			name: "Remove Chrome on Mac?",
		});
		expect(dialog.textContent).toMatch(/Notifications end on this device too/);
		fireEvent.click(within(dialog).getByRole("button", { name: "Remove" }));

		await screen.findByText("No device receives notifications yet.");
		expect(browser.unsubscribe).toHaveBeenCalled();
		expect(
			within(thisDevice()).getByRole("button", {
				name: "Turn on notifications",
			}),
		).toBeTruthy();
	});

	test("a device that could not be removed stays, and the dialog says why", async () => {
		const api = fakeApi([IPHONE]);
		api.removeDevice = vi.fn(async () => {
			throw new Error("the notification service answered 503");
		});
		render(<Settings api={api} browser={fakeBrowser()} keep={memoryKeep()} />);

		const list = await screen.findByRole("list", { name: "Your devices" });
		fireEvent.click(
			within(list).getByRole("button", { name: "Remove iPhone" }),
		);
		const dialog = screen.getByRole("dialog", { name: "Remove iPhone?" });
		fireEvent.click(within(dialog).getByRole("button", { name: "Remove" }));

		expect((await within(dialog).findByRole("alert")).textContent).toBe(
			"Not removed: the notification service answered 503",
		);
		expect(within(list).getAllByRole("listitem")).toHaveLength(1);
	});
});
