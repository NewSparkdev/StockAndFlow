using Microsoft.Extensions.DependencyInjection;
using StockAndFlow.Mobile.Platform;
using StockAndFlow.Mobile.Services;
using StockAndFlow.Platform;
using StockAndFlow.Services;

namespace StockAndFlow.Mobile;

public partial class App : Application
{
	private readonly Task _credentialInit;

	public App()
	{
		InitializeComponent();

		// Marshal ViewModel UI-thread updates onto the MAUI main thread (service events and the
		// metrics timer can fire on background threads).
		UiDispatcher.Post = action => MainThread.BeginInvokeOnMainThread(action);

		// Wire credential encryption to the platform SecureStorage-backed provider. Started here,
		// awaited in InitializeAsync before anything reads or writes credentials — saving settings
		// while the default passthrough provider is still active would store them unencrypted.
		_credentialInit = MauiCredentialProtector.InitializeAsync();

#if ANDROID
		// Modal pages get their own window with dark status-bar icons; see ModalStatusBar.
		ModalPushed += (_, _) => ModalStatusBar.Apply();
#endif
	}

	protected override Window CreateWindow(IActivationState? activationState)
	{
		// Show a lightweight loading page immediately so startup returns fast (no ANR),
		// then initialize the database off the UI thread and swap in the real shell.
		var window = new Window(BuildLoadingPage());
		_ = InitializeAsync(window);
		return window;
	}

	private static Label? _statusLabel;
	private static bool _ready;

	/// <summary>
	/// Opens the screen a tapped notification asked for. Called when the notification
	/// arrives and again once startup finishes, whichever comes last.
	/// </summary>
	public static void OpenPendingScreen()
	{
		if (!_ready || LocalNotifier.PendingOpen is not { } screen)
			return;
		if (!Preferences.Default.Get("onboarding_done", false))
			return;

		LocalNotifier.PendingOpen = null;
		if (screen != LocalNotifier.OpenReorderList)
			return;

		_ = Task.Run(async () =>
		{
			try
			{
				// Let the shell finish drawing before a page is pushed over it.
				await Task.Delay(600);
				await Pages.ReorderListPage.OpenAsync();
			}
			catch
			{
				// The user still lands in the app; the list is one tap away.
			}
		});
	}

	protected override void OnSleep()
	{
		base.OnSleep();
		if (_ready)
			_ = IPlatformApplication.Current!.Services.GetRequiredService<RestockReminderService>().RefreshAsync();
	}

	private static ContentPage BuildLoadingPage()
	{
		_statusLabel = new Label
		{
			Text = "Starting...",
			TextColor = Color.FromArgb("#AAFFFFFF"),
			FontSize = 13,
			HorizontalTextAlignment = TextAlignment.Center,
		};
		return new ContentPage
		{
			BackgroundColor = Color.FromArgb("#512BD4"),
			Content = new VerticalStackLayout
			{
				VerticalOptions = LayoutOptions.Center,
				HorizontalOptions = LayoutOptions.Center,
				Spacing = 24,
				Children =
				{
					new Image
					{
						Source = "logo.png",
						WidthRequest = 128,
						HeightRequest = 128,
						HorizontalOptions = LayoutOptions.Center
					},
					new Label
					{
						Text = "Stock & Flow",
						TextColor = Colors.White,
						FontSize = 28,
						FontAttributes = FontAttributes.Bold,
						HorizontalTextAlignment = TextAlignment.Center
					},
					new ActivityIndicator
					{
						IsRunning = true,
						Color = Colors.White,
						Margin = new Thickness(0, 16, 0, 0)
					},
					_statusLabel
				}
			}
		};
	}

	private static void SetStatus(string message) =>
		MainThread.BeginInvokeOnMainThread(() => { if (_statusLabel != null) _statusLabel.Text = message; });

	/// <summary>
	/// The data never leaves the device, so a lost phone loses the business records unless
	/// the user has backed up. Nudges when the last backup is stale — at most once a week,
	/// and never for a nearly empty app.
	/// </summary>
	private static async Task RemindToBackUpAsync(IServiceProvider services, BackupService backup)
	{
		try
		{
			// Let the first screen settle; an alert over a half-drawn dashboard looks like a crash.
			await Task.Delay(2500);

			var now = DateTime.Now;
			if (!await backup.ShouldRemindAsync(now))
				return;
			await backup.MarkRemindedAsync(now);

			var last = await backup.GetLastBackupAtAsync();
			var message = last.HasValue
				? $"Your last backup was {BackupService.DescribeAge(last, now).ToLowerInvariant()}. Your records live only on this device — a backup keeps them safe if it is lost or broken."
				: "Your records live only on this device. A backup keeps them safe if it is lost or broken — it takes a few seconds.";

			await MainThread.InvokeOnMainThreadAsync(async () =>
			{
				if (Current?.Windows is not { Count: > 0 } wins || wins[0].Page is not Page page)
					return;
				if (!await page.DisplayAlert("Back up your data", message, "Back up now", "Later"))
					return;

				var service = services.GetRequiredService<ExportImportService>();
				await page.Navigation.PushModalAsync(new NavigationPage(new Pages.ExportImportPage(service)));
			});
		}
		catch
		{
			// A reminder must never be the reason the app misbehaves.
		}
	}

	private async Task InitializeAsync(Window window)
	{
		var services = IPlatformApplication.Current!.Services;
		try
		{
			SetStatus("Initializing database...");
			var dataService = services.GetRequiredService<IDataService>();
			var initTask = dataService.InitializeAsync();
			if (await Task.WhenAny(initTask, Task.Delay(45_000)) != initTask)
			{
				window.Page = new ContentPage
				{
					BackgroundColor = Color.FromArgb("#512BD4"),
					Content = new Label
					{
						Text = "Startup timed out — please force-quit and reopen the app.",
						TextColor = Colors.White,
						Margin = 32,
						HorizontalTextAlignment = TextAlignment.Center,
						VerticalOptions = LayoutOptions.Center
					}
				};
				return;
			}
			await initTask;
			await DemoDataSeeder.SeedIfRequestedAsync(dataService);

			// With the protector installed, upgrade any stored credentials that predate the
			// current encrypted format (plain text or the old CBC layout) before any page can
			// read or save settings.
			await _credentialInit;
			var settings = await dataService.GetSettingsAsync();
			var before = (settings.ShopifyStoreNameEncrypted, settings.ShopifyApiKeyEncrypted, settings.ShopifyAccessTokenEncrypted);
			settings.MigrateToEncrypted();
			if (before != (settings.ShopifyStoreNameEncrypted, settings.ShopifyApiKeyEncrypted, settings.ShopifyAccessTokenEncrypted))
				await dataService.SaveSettingsAsync(settings);

			SetStatus("Loading...");

			// Alert the user when any sale drops an item below its minimum stock level.
			services.GetRequiredService<InventoryService>().LowStockDetected += async (_, item) =>
			{
				await MainThread.InvokeOnMainThreadAsync(async () =>
				{
					if (Current?.Windows is { Count: > 0 } wins && wins[0].Page is Page page)
						await page.DisplayAlert("Low stock",
							$"{item.Name} is running low — {item.QuantityDisplay} remaining (alert level: {item.MinimumStockDisplay}).",
							"OK");
				});
			};

			// A restore swaps the whole database underneath the services, bypassing the save
			// paths that normally announce changes — tell every screen to reload.
			var backup = services.GetRequiredService<BackupService>();
			backup.DataRestored += (_, _) =>
			{
				services.GetRequiredService<InventoryService>().NotifyDataReplaced();
				services.GetRequiredService<SalesService>().NotifyDataReplaced();
				services.GetRequiredService<ExpenseService>().NotifyDataReplaced();
				services.GetRequiredService<InventoryAdjustmentService>().NotifyDataReplaced();
				services.GetRequiredService<CustomerService>().NotifyDataReplaced();
				services.GetRequiredService<BusinessSettingsService>().NotifyDataReplaced();
				services.GetRequiredService<MileageService>().NotifyDataReplaced();
				// A count in progress was measured against the stock that was just replaced.
				_ = services.GetRequiredService<StockCountService>().NotifyDataReplacedAsync();
			};

			var seenOnboarding = Preferences.Default.Get("onboarding_done", false);
			window.Page = seenOnboarding
				? new AppShell(services)
				: new StockAndFlow.Mobile.Pages.OnboardingPage(services);

			if (seenOnboarding)
				_ = RemindToBackUpAsync(services, backup);

			// Android drops scheduled alarms on restart, and stock may have changed through a
			// restore — bring the morning restock reminder back in step.
			_ = services.GetRequiredService<RestockReminderService>().RefreshAsync();

			_ready = true;
			OpenPendingScreen();
		}
		catch (Exception ex)
		{
			window.Page = new ContentPage
			{
				Content = new Label
				{
					Text = $"Startup failed:\n\n{ex.Message}",
					Margin = 24,
					VerticalOptions = LayoutOptions.Center
				}
			};
		}
	}
}
