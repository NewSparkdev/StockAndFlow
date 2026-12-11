using StockAndFlow.Mobile.Pages;
#if ANDROID || IOS
using Maui.RevenueCat.InAppBilling.Enums;
using Maui.RevenueCat.InAppBilling.Models;
using Maui.RevenueCat.InAppBilling.Services;
#endif

namespace StockAndFlow.Mobile.Services;

/// <summary>
/// Tracks whether the user owns Stock &amp; Flow Pro (subscription or lifetime unlock) and
/// wraps all store-billing calls. Free-tier rules come from MONETIZATION_PLAN.md (locked
/// 2026-08-02): a 30-item setup cap plus monthly-reset invoice/import allowances — sales
/// recording and Excel export are never gated.
///
/// Billing backend: RevenueCat on both Android and iOS (the plan's licensing architecture).
///  - iOS: server-side receipt validation gives exact subscription expiry, which the raw
///    StoreKit receipt path cannot (a cancelled sub/trial would stay Pro).
///  - Android: RevenueCat's SDK carries Google Play Billing Library 8+, required by Play
///    for all updates from 2026-08-30 (Plugin.InAppBilling capped out at Billing v7 and
///    was removed).
///  - Windows: desktop edition, licensed separately — never gated.
///
/// The entitlement is cached in SecureStorage so Pro keeps working offline; RefreshAsync
/// re-verifies against the store when a connection is available and only revokes Pro on a
/// definitive "no active purchases" answer, never on a network error. Monthly counters live
/// in Preferences on-device (plan-accepted risk: wiping app data resets them).
/// </summary>
public sealed class EntitlementService
{
	public const string MonthlyProductId = "stockandflow.pro.monthly";
	public const string YearlyProductId = "stockandflow.pro.yearly";
	public const string LifetimeProductId = "stockandflow.pro.lifetime";

	// RevenueCat public SDK keys (public by design — safe to embed).
	private const string RevenueCatAppleApiKey = "appl_LneDRhuYQGRVHyrllMTYpswqlWO";
	private const string RevenueCatGoogleApiKey = "goog_yXYLRkkkbUeRxqZEXcbqLZFjQzi";

	// Free-tier limits (MONETIZATION_PLAN.md §2).
	public const int FreeMaxInventoryItems = 30;   // Setup-time cap, includes BOM raw materials.
	public const int FreeMaxInvoicesPerMonth = 5;  // Resets monthly.
	public const int FreeMaxImportsPerMonth = 2;   // Resets monthly.

	public const string InvoiceQuota = "invoices";
	public const string ImportQuota = "imports";

	private const string ProStorageKey = "pro_entitlement_active";
	private const string SyncCodeStorageKey = "pro_sync_code";
	private bool? _isProCache;

	private readonly IServiceProvider _services;

	public EntitlementService(IServiceProvider services)
	{
		_services = services;
	}

	/// <summary>
	/// Cached answer without touching SecureStorage — for synchronous call sites after
	/// RefreshAsync has run at startup.
	/// </summary>
	public bool IsProCached =>
		DeviceInfo.Platform == DevicePlatform.WinUI || (_isProCache ?? false);

	public async Task<bool> IsProAsync()
	{
		if (DeviceInfo.Platform == DevicePlatform.WinUI)
			return true;
		await EnsureLoadedAsync();
		return _isProCache == true;
	}

	/// <summary>Re-verifies the entitlement against the store. Safe to fire-and-forget at startup.</summary>
	public async Task RefreshAsync()
	{
		if (DeviceInfo.Platform == DevicePlatform.WinUI)
			return;

		await EnsureLoadedAsync();

		// Screenshot CI seeds the Pro flag directly (see DemoDataSeeder.cs) so Reports shows real
		// content instead of the paywall; a live RevenueCat check would immediately find no
		// purchase on this anonymous simulator user and overwrite it back to false.
		if (Environment.GetEnvironmentVariable("SEED_DEMO_DATA") == "1")
			return;

#if ANDROID || IOS
		try
		{
			var owns = await RevenueCatHasProAsync();
			await SetProAsync(owns);
		}
		catch
		{
			// Offline or RevenueCat hiccup — keep the cached answer.
		}
#endif
	}

	/// <summary>Buys the given product. Returns true when the user ends up entitled.</summary>
	public async Task<(bool Success, string? Error)> PurchaseAsync(string productId)
	{
#if ANDROID || IOS
		try
		{
			return await RevenueCatPurchaseAsync(productId);
		}
		catch (Exception)
		{
			// Billing library missing/broken on this device must never crash the app.
			return (false, "Purchases aren't available on this device right now. Please try again later.");
		}
#else
		await Task.CompletedTask;
		return (false, "Purchases aren't available on this platform.");
#endif
	}

	/// <summary>Restores previous purchases (reinstall / new device). Returns true when Pro was found.</summary>
	public async Task<(bool Success, string? Error)> RestoreAsync()
	{
#if ANDROID || IOS
		try
		{
			var rc = GetRevenueCat();
			await rc.RestoreTransactions();
			var owns = await RevenueCatHasProAsync();
			await SetProAsync(owns);
			return (owns, owns ? null : "No previous Pro purchase was found for this account.");
		}
		catch (Exception ex)
		{
			return (false, ex.Message);
		}
#else
		await Task.CompletedTask;
		return (false, "Purchases aren't available on this platform.");
#endif
	}

	/// <summary>
	/// A code to type on another device, good for <see cref="StockAndFlow.Services.PairingCode.Lifetime"/>
	/// from now, or null when this device has no licence to share yet. Each call gives a new one.
	/// </summary>
	public async Task<string?> GetPairingCodeAsync()
	{
		var licence = await GetSyncCodeAsync();
		return licence == null ? null : StockAndFlow.Services.PairingCode.Create(licence, DateTime.UtcNow);
	}

	/// <summary>
	/// The licence id this device's Pro lives under, or null when it has none. It never runs
	/// out, so it is not shown to anyone: see <see cref="GetPairingCodeAsync"/>.
	/// </summary>
	public async Task<string?> GetSyncCodeAsync()
	{
		try
		{
			return StockAndFlow.Services.SyncCode.Normalize(await SecureStorage.Default.GetAsync(SyncCodeStorageKey));
		}
		catch
		{
			return null;
		}
	}

	/// <summary>
	/// Makes the licence id that carries this device's Pro purchase to a computer or another
	/// phone. The purchase is moved under the id at RevenueCat, so the other device finds
	/// it there. A device keeps one id for good: making a second would strand the purchase
	/// under the first. The codes people type are made from it by <see cref="GetPairingCodeAsync"/>.
	/// </summary>
	public async Task<(string? Code, string? Error)> CreateSyncCodeAsync()
	{
		var existing = await GetSyncCodeAsync();
		if (existing != null)
			return (existing, null);

#if ANDROID || IOS
		try
		{
			var rc = GetRevenueCat();
			if (!await RevenueCatHasProAsync())
				return (null, "Pro isn't active on this device. Buy Pro or restore your purchase first.");

			var code = StockAndFlow.Services.SyncCode.Generate();
			await LoginAsAsync(rc, code);

			var owns = await RevenueCatHasProAsync();
			if (!owns)
			{
				// The purchase should have followed the code; ask the store to attach it.
				await rc.RestoreTransactions();
				owns = await RevenueCatHasProAsync();
			}
			if (!owns)
			{
				// Put things back as they were rather than leave Pro stranded.
				await rc.Logout();
				await rc.RestoreTransactions();
				return (null, "The code could not be linked to your purchase. Nothing was changed. Please try again later.");
			}

			await SecureStorage.Default.SetAsync(SyncCodeStorageKey, code);
			await SetProAsync(true);
			return (code, null);
		}
		catch (Exception)
		{
			return (null, "The code could not be created. Check your connection and try again.");
		}
#else
		await Task.CompletedTask;
		return (null, "Sync codes are created in the phone app.");
#endif
	}

	/// <summary>
	/// Unlocks Pro on this device with a code made on the device that bought it. Returns
	/// true when the code owns Pro.
	/// </summary>
	public async Task<(bool Success, string? Error)> UseSyncCodeAsync(string? typed)
	{
		var read = StockAndFlow.Services.PairingCode.Read(typed, DateTime.UtcNow);
		switch (read.Status)
		{
			case StockAndFlow.Services.PairingStatus.NotACode:
				return (false, "That doesn't look like a sync code. It is SF followed by four groups of four letters and digits.");
			case StockAndFlow.Services.PairingStatus.OldCode:
				return (false, "That is an older kind of code that is no longer accepted. Update Stock & Flow on the device with Pro, then open Use Pro on another device there for a new one.");
			case StockAndFlow.Services.PairingStatus.Expired:
				return (false, $"That code has run out or has a typing mistake. A code works for {StockAndFlow.Services.PairingCode.Lifetime.TotalMinutes:0} minutes: check it against the other device, or open Use Pro on another device there again for a fresh one.");
		}
		var code = read.LicenceId!;

#if ANDROID || IOS
		try
		{
			// Signing in under someone else's code would leave this device's own purchase behind.
			if (await RevenueCatHasProAsync())
				return (false, "This device already has Pro. To use it elsewhere, create a sync code here instead.");

			var rc = GetRevenueCat();
			await LoginAsAsync(rc, code);
			if (await RevenueCatHasProAsync())
			{
				await SecureStorage.Default.SetAsync(SyncCodeStorageKey, code);
				await SetProAsync(true);
				return (true, null);
			}

			await rc.Logout();
			return (false, "There is no Pro purchase on that code. Check it against the device that shows it.");
		}
		catch (Exception)
		{
			return (false, "The code could not be checked. Check your connection and try again.");
		}
#else
		await Task.CompletedTask;
		return (false, "Sync codes are used in the phone app.");
#endif
	}

	/// <summary>Store-localized display prices keyed by product id; empty on failure.</summary>
	public async Task<IReadOnlyDictionary<string, string>> GetDisplayPricesAsync()
	{
		var prices = new Dictionary<string, string>();
#if ANDROID || IOS
		try
		{
			var packages = await RevenueCatGetCurrentPackagesAsync();
			foreach (var package in packages)
			{
				var id = NormalizeProductId(package.Product?.Sku);
				var price = package.Product?.Pricing?.PriceLocalized;
				if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(price))
					prices[id] = price;
			}
		}
		catch
		{
			// Paywall falls back to its static price labels.
		}
#else
		await Task.CompletedTask;
#endif
		return prices;
	}

	/// <summary>
	/// Consumes one unit of a monthly free allowance (invoices, imports). Pro users always
	/// pass without consuming. Returns false when the allowance for this month is used up.
	/// </summary>
	public async Task<bool> TryConsumeMonthlyAllowanceAsync(string feature, int monthlyLimit)
	{
		if (await IsProAsync())
			return true;

		var key = $"quota_{feature}_{DateTime.Now:yyyyMM}";
		var used = Preferences.Get(key, 0);
		if (used >= monthlyLimit)
			return false;

		Preferences.Set(key, used + 1);
		return true;
	}

	/// <summary>
	/// Returns true when the caller may proceed; otherwise shows the paywall and returns false.
	/// </summary>
	public async Task<bool> EnsureProAsync(string reason)
	{
		if (await IsProAsync())
			return true;

		await ShowPaywallAsync(reason);
		return false;
	}

	/// <summary>Shows the upsell without any entitlement check (for exhausted monthly allowances).</summary>
	public static Task ShowPaywallAsync(string reason) =>
		MainThread.InvokeOnMainThreadAsync(() =>
		{
			var nav = Shell.Current?.Navigation
				?? Application.Current?.Windows[0].Page?.Navigation;
			return nav?.PushModalAsync(new NavigationPage(new PaywallPage(reason))) ?? Task.CompletedTask;
		});

#if ANDROID || IOS
	/// <summary>
	/// Signs in to RevenueCat under a sync code and makes sure it took. The wrapper reports a
	/// failed sign-in as an empty result rather than an error, and carrying on as the old
	/// customer would make a failed link look like a working one.
	/// </summary>
	private static async Task LoginAsAsync(IRevenueCatBilling rc, string code)
	{
		await rc.Login(code);
		if (!string.Equals(rc.GetAppUserId(), code, StringComparison.Ordinal))
			throw new InvalidOperationException("RevenueCat did not sign in under the sync code.");
	}

	private IRevenueCatBilling GetRevenueCat()
	{
		var rc = (IRevenueCatBilling)_services.GetService(typeof(IRevenueCatBilling))!;
		if (!rc.IsInitialized())
		{
			var apiKey = DeviceInfo.Platform == DevicePlatform.Android
				? RevenueCatGoogleApiKey
				: RevenueCatAppleApiKey;
			rc.Initialize(apiKey);
		}
		return rc;
	}

	// Play products come back as "productId:basePlanId" (e.g. "stockandflow.pro.monthly:monthly");
	// App Store products are the bare id. Strip the base plan so both stores key identically.
	private static string? NormalizeProductId(string? sku)
	{
		if (string.IsNullOrEmpty(sku))
			return sku;
		var colon = sku.IndexOf(':');
		return colon < 0 ? sku : sku[..colon];
	}

	private async Task<bool> RevenueCatHasProAsync()
	{
		var rc = GetRevenueCat();
		var info = await rc.GetCustomerInfo();
		if (info == null)
			throw new InvalidOperationException("RevenueCat returned no customer info.");

		// ActiveSubscriptions is receipt-validated by RevenueCat: expired/cancelled subs
		// are excluded. Lifetime is a non-consumable so any past purchase of it counts.
		if (info.ActiveSubscriptions?.Any(p => NormalizeProductId(p) is MonthlyProductId or YearlyProductId) == true)
			return true;

		return info.AllPurchasedIdentifiers?.Any(p => NormalizeProductId(p) == LifetimeProductId) == true;
	}

	private async Task<List<PackageDto>> RevenueCatGetCurrentPackagesAsync()
	{
		var rc = GetRevenueCat();
		var offerings = await rc.GetOfferings();
		var current = offerings?.FirstOrDefault(o => o.IsCurrent) ?? offerings?.FirstOrDefault();
		return current?.AvailablePackages ?? [];
	}

	private async Task<(bool Success, string? Error)> RevenueCatPurchaseAsync(string productId)
	{
		try
		{
			var packages = await RevenueCatGetCurrentPackagesAsync();
			var package = packages.FirstOrDefault(p => NormalizeProductId(p.Product?.Sku) == productId);
			if (package == null)
				return (false, "This product is not available right now. Please try again later.");

			var rc = GetRevenueCat();
			var result = await rc.PurchaseProduct(package);
			if (result.IsSuccess)
			{
				await SetProAsync(true);
				return (true, null);
			}

			if (result.ErrorStatus == PurchaseErrorStatus.PurchaseCancelledError)
				return (false, null);

			return (false, $"The purchase could not be completed ({result.ErrorStatus}).");
		}
		catch (Exception ex)
		{
			return (false, ex.Message);
		}
	}
#endif

	private async Task EnsureLoadedAsync()
	{
		if (_isProCache != null)
			return;
		try
		{
			_isProCache = await SecureStorage.Default.GetAsync(ProStorageKey) == "1";
		}
		catch
		{
			_isProCache = false;
		}
	}

	private async Task SetProAsync(bool value)
	{
		_isProCache = value;
		try
		{
			if (value)
				await SecureStorage.Default.SetAsync(ProStorageKey, "1");
			else
				SecureStorage.Default.Remove(ProStorageKey);
		}
		catch
		{
			// SecureStorage unavailable — the in-memory cache still covers this session.
		}
	}
}
