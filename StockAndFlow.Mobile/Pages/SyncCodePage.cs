using Microsoft.Extensions.DependencyInjection;
using StockAndFlow.Mobile.Services;

namespace StockAndFlow.Mobile.Pages;

/// <summary>
/// One Pro purchase on every device: the device that bought Pro shows a sync code here, and
/// a computer or another phone unlocks Pro by typing it. No account is involved. A code
/// works for a few minutes only, and the page swaps in a fresh one when it runs out.
/// </summary>
public class SyncCodePage : ContentPage
{
	private readonly EntitlementService _entitlements;
	private readonly VerticalStackLayout _body = new() { Spacing = 14 };
	private readonly ActivityIndicator _busy = new() { IsRunning = false, IsVisible = false };

	// Counts up whenever the page is redrawn or left, so a waiting refresh knows it is stale.
	private int _shown;

	public SyncCodePage(IServiceProvider services)
	{
		_entitlements = services.GetRequiredService<EntitlementService>();

		Title = "Use Pro on another device";
		ToolbarItems.Add(new ToolbarItem("Close", null, async () => await Navigation.PopModalAsync()));

		Content = new ScrollView
		{
			Content = new VerticalStackLayout
			{
				Padding = 16,
				Spacing = 14,
				MaximumWidthRequest = 640,
				Children = { _busy, _body }
			}
		};
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();
		await ShowAsync();
	}

	protected override void OnDisappearing()
	{
		_shown++;
		base.OnDisappearing();
	}

	private async Task ShowAsync(string? message = null)
	{
		var shown = ++_shown;
		SetBusy(true);
		string? code;
		bool pro;
		try
		{
			code = await _entitlements.GetPairingCodeAsync();
			pro = await _entitlements.IsProAsync();
		}
		finally
		{
			SetBusy(false);
		}
		if (shown != _shown)
			return;

		_body.Clear();
		if (!string.IsNullOrEmpty(message))
			_body.Add(new Label { Text = message, LineBreakMode = LineBreakMode.WordWrap });

		if (pro && code != null)
			ShowCode(code);
		else if (pro)
			ShowCreate();
		else
			ShowEnter();
	}

	/// <summary>This device has Pro and a licence: show a code for it and say where it goes.</summary>
	private void ShowCode(string code)
	{
		var lifetime = StockAndFlow.Services.PairingCode.Lifetime;
		var codeLabel = new Label
		{
			Text = code,
			FontSize = 20,
			FontAttributes = FontAttributes.Bold,
			HorizontalTextAlignment = TextAlignment.Center,
			LineBreakMode = LineBreakMode.WordWrap
		};
		SemanticProperties.SetDescription(codeLabel, "Your sync code: " + string.Join(" ", code.ToCharArray()));
		var until = PageParts.Caption($"Works until {DateTime.Now.Add(lifetime):t}. A new code appears here after that.");
		until.HorizontalTextAlignment = TextAlignment.Center;

		// When this code runs out, show the next one, unless the page has moved on.
		var shown = _shown;
		Dispatcher.DispatchDelayed(lifetime, async () =>
		{
			if (shown == _shown)
				await ShowAsync();
		});

		var copy = new Button { Text = "Copy code", Style = PageParts.Style("SecondaryButton") };
		copy.Clicked += async (_, _) =>
		{
			await Clipboard.Default.SetTextAsync(code);
			copy.Text = "Copied";
		};

		_body.Add(PageParts.Card(PageParts.Title("Your sync code"), codeLabel, until, copy));
		_body.Add(PageParts.Card(
			PageParts.Title("Where to type it"),
			Step("On your computer: open Stock & Flow, choose Unlock Pro and type the code."),
			Step("On another phone or tablet: open Settings, choose Use Pro on another device and type the code.")));
		_body.Add(PageParts.Caption(
			$"The code is for your own devices and works for {lifetime.TotalMinutes:0} minutes. Come back here whenever you need another. " +
			"A device stays unlocked after its code runs out."));
	}

	/// <summary>This device has Pro but no code yet.</summary>
	private void ShowCreate()
	{
		var create = new Button { Text = "Show my sync code" };
		create.Clicked += async (_, _) =>
		{
			create.IsEnabled = false;
			SetBusy(true);
			string? error;
			try
			{
				(_, error) = await _entitlements.CreateSyncCodeAsync();
			}
			finally
			{
				SetBusy(false);
			}
			await ShowAsync(error);
		};

		_body.Add(PageParts.Card(
			PageParts.Title("One purchase, all your devices"),
			Step("Your Pro works on your computer and on another phone or tablet, on iPhone and Android alike."),
			Step("Set up sync codes here, then type the code it shows on the other device. No account or sign-up is needed."),
			create));
		_body.Add(PageParts.Caption("Needs an internet connection. Your inventory data is not sent anywhere."));
	}

	/// <summary>No Pro here: this device can take a code from the one that bought it.</summary>
	private void ShowEnter()
	{
		var entry = new Entry
		{
			Placeholder = "SF-XXXX-XXXX-XXXX-XXXX",
			Keyboard = Keyboard.Create(KeyboardFlags.CapitalizeCharacter),
			IsSpellCheckEnabled = false,
			IsTextPredictionEnabled = false,
			MaxLength = 32,
			ReturnType = ReturnType.Done
		};
		SemanticProperties.SetDescription(entry, "Sync code");
		var unlock = new Button { Text = "Unlock Pro" };

		async Task SubmitAsync()
		{
			unlock.IsEnabled = false;
			SetBusy(true);
			bool success;
			string? error;
			try
			{
				(success, error) = await _entitlements.UseSyncCodeAsync(entry.Text);
			}
			finally
			{
				SetBusy(false);
				unlock.IsEnabled = true;
			}

			if (success)
				await ShowAsync("Pro is unlocked on this device.");
			else
				await DisplayAlert("Sync code", error ?? "The code could not be checked.", "OK");
		}

		unlock.Clicked += async (_, _) => await SubmitAsync();
		entry.Completed += async (_, _) => await SubmitAsync();

		_body.Add(PageParts.Card(
			PageParts.Title("Already bought Pro on another device?"),
			Step("On the device with Pro, open Settings and choose Use Pro on another device."),
			Step("Type the sync code it shows here. A code works for 15 minutes."),
			entry,
			unlock));
		_body.Add(PageParts.Caption(
			"Bought Pro on this device? Use Upgrade to Pro, then Restore Purchases, instead. " +
			"Once Pro is active you can get a code here for your other devices."));
	}

	private static Label Step(string text) => new() { Text = text, LineBreakMode = LineBreakMode.WordWrap };

	private void SetBusy(bool busy)
	{
		_busy.IsRunning = busy;
		_busy.IsVisible = busy;
	}
}
