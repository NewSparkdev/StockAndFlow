using Microsoft.Extensions.DependencyInjection;
using StockAndFlow.Mobile.Services;

namespace StockAndFlow.Mobile.Pages;

/// <summary>
/// One Pro purchase on every device: the device that bought Pro shows a sync code here, and
/// a computer or another phone unlocks Pro by typing it. No account is involved; the code
/// is the licence, so the page says to keep it private.
/// </summary>
public class SyncCodePage : ContentPage
{
	private readonly EntitlementService _entitlements;
	private readonly VerticalStackLayout _body = new() { Spacing = 14 };
	private readonly ActivityIndicator _busy = new() { IsRunning = false, IsVisible = false };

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

	private async Task ShowAsync(string? message = null)
	{
		SetBusy(true);
		string? code;
		bool pro;
		try
		{
			code = await _entitlements.GetSyncCodeAsync();
			pro = await _entitlements.IsProAsync();
		}
		finally
		{
			SetBusy(false);
		}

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

	/// <summary>This device has Pro and a code: show it and say where it goes.</summary>
	private void ShowCode(string code)
	{
		var codeLabel = new Label
		{
			Text = code,
			FontSize = 26,
			FontAttributes = FontAttributes.Bold,
			HorizontalTextAlignment = TextAlignment.Center,
			CharacterSpacing = 1
		};
		SemanticProperties.SetDescription(codeLabel, "Your sync code: " + string.Join(" ", code.ToCharArray()));

		var copy = new Button { Text = "Copy code", Style = PageParts.Style("SecondaryButton") };
		copy.Clicked += async (_, _) =>
		{
			await Clipboard.Default.SetTextAsync(code);
			copy.Text = "Copied";
		};

		_body.Add(PageParts.Card(PageParts.Title("Your sync code"), codeLabel, copy));
		_body.Add(PageParts.Card(
			PageParts.Title("Where to type it"),
			Step("On your computer: open Stock & Flow, choose Unlock Pro and type the code."),
			Step("On another phone or tablet: open Settings, choose Use Pro on another device and type the code.")));
		_body.Add(PageParts.Caption(
			"Anyone who has this code can use your Pro, so keep it to yourself. " +
			"If you reinstall the app on this device, restore your purchase and then create a new code here."));
	}

	/// <summary>This device has Pro but no code yet.</summary>
	private void ShowCreate()
	{
		var create = new Button { Text = "Create my sync code" };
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
			Step("Create a sync code here, then type it on the other device. No account or sign-up is needed."),
			create));
		_body.Add(PageParts.Caption("Needs an internet connection. Your inventory data is not sent anywhere."));
	}

	/// <summary>No Pro here: this device can take a code from the one that bought it.</summary>
	private void ShowEnter()
	{
		var entry = new Entry
		{
			Placeholder = "SF-XXXX-XXXX-XXXX",
			Keyboard = Keyboard.Create(KeyboardFlags.CapitalizeCharacter),
			IsSpellCheckEnabled = false,
			IsTextPredictionEnabled = false,
			MaxLength = 24,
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
			Step("Type the sync code it shows here."),
			entry,
			unlock));
		_body.Add(PageParts.Caption(
			"Bought Pro on this device? Use Upgrade to Pro, then Restore Purchases, instead. " +
			"Once Pro is active you can create a code here for your other devices."));
	}

	private static Label Step(string text) => new() { Text = text, LineBreakMode = LineBreakMode.WordWrap };

	private void SetBusy(bool busy)
	{
		_busy.IsRunning = busy;
		_busy.IsVisible = busy;
	}
}
