using System.IO;
#if ANDROID || IOS
using Maui.RevenueCat.InAppBilling;
#endif
using LiveChartsCore.SkiaSharpView.Maui;
using Microsoft.Extensions.Logging;
using SkiaSharp.Views.Maui.Controls.Hosting;
using StockAndFlow.Data;
using StockAndFlow.Mobile.Platform;
using StockAndFlow.Platform;
using StockAndFlow.Services;
using StockAndFlow.ViewModels;
namespace StockAndFlow.Mobile;

public static class MauiProgram
{
	public static MauiApp CreateMauiApp()
	{
		// Must be set before any EF Core type is accessed.
		// The 10 MB stack thread used by the compiled model's static constructor
		// is blocked on iOS; this switch makes it initialize inline instead.
		AppContext.SetSwitch("Microsoft.EntityFrameworkCore.Issue31751", true);

		var builder = MauiApp.CreateBuilder();
		builder
			.UseMauiApp<App>()
			.UseSkiaSharp()
			// LiveCharts 2.0 registers its chart handlers explicitly (rc4 did this
			// implicitly) — without this call every chart renders blank.
			.UseLiveCharts()
			.ConfigureFonts(fonts =>
			{
				fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
				fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
			});


#if IOS
		// UISearchBar paints an opaque bar behind the rounded field (a black block against
		// our dark surface); BackgroundColor=Transparent from the style can't remove it.
		// Minimal style keeps only the rounded field, so the bar blends with any page.
		Microsoft.Maui.Handlers.SearchBarHandler.Mapper.AppendToMapping("MinimalSearchBar",
			(handler, _) => handler.PlatformView.SearchBarStyle = UIKit.UISearchBarStyle.Minimal);
#endif

		var services = builder.Services;

		// Platform abstractions (MAUI implementations of the Core interfaces)
		var pathProvider = new MauiPathProvider();
		services.AddSingleton<IPathProvider>(pathProvider);
		services.AddSingleton<IDialogService, MauiDialogService>();
		services.AddSingleton<IFilePickerService, MauiFilePickerService>();
		services.AddSingleton<IEditorPresenter, MauiEditorPresenter>();

		// Data layer - SQLite under the app sandbox
		var databasePath = Path.Combine(pathProvider.DataDirectory, "stockandflow.db");
		var settingsPath = Path.Combine(pathProvider.DataDirectory, "settings.json");
		services.AddSingleton<IDataService>(_ => new SQLiteDataService(databasePath, settingsPath));

		// Business services
		services.AddSingleton<InventoryService>();
		services.AddSingleton<BomService>();
		services.AddSingleton<SalesService>();
		services.AddSingleton<ExpenseService>();
		services.AddSingleton<CalculationService>();
		services.AddSingleton<ShopifyService>();
		services.AddSingleton<ExportImportService>();
		services.AddSingleton<BackupService>();
		services.AddSingleton<ReorderService>();
		services.AddSingleton<TaxReportService>();
		services.AddSingleton<MileageService>();
		services.AddSingleton<BusinessSettingsService>();
		services.AddSingleton<InvoiceService>();
		services.AddSingleton<InventoryAdjustmentService>();
		services.AddSingleton<StockCountService>();
		services.AddSingleton<VariantService>();
		services.AddSingleton<CustomerService>();
		services.AddSingleton<Services.EntitlementService>();
		services.AddSingleton<Services.RestockReminderService>();
#if ANDROID || IOS
		// RevenueCat billing on both stores. On Android its SDK carries Play Billing
		// Library 8+, which Play requires for all app updates from 2026-08-30.
		services.AddRevenueCatBilling();
#endif

		// ViewModels
		services.AddSingleton<MainViewModel>();
		services.AddSingleton<InventoryViewModel>();
		services.AddSingleton<SalesViewModel>();
		services.AddSingleton<ExpensesViewModel>();
		services.AddSingleton<ReportsViewModel>();
		services.AddSingleton<AdjustmentsViewModel>();
		services.AddSingleton<CustomersViewModel>();
		services.AddTransient<BusinessSettingsViewModel>();
		services.AddTransient<ShopifySettingsViewModel>();
		services.AddTransient<AddEditCustomerViewModel>();

		// Pages
		services.AddSingleton<MainPage>();
		services.AddSingleton<Pages.InventoryPage>();
		services.AddSingleton<Pages.SalesPage>();
		services.AddSingleton<Pages.ExpensesPage>();
		services.AddSingleton<Pages.AdjustmentsPage>();
		services.AddSingleton<Pages.ReportsPage>();
		services.AddSingleton<Pages.CustomersPage>();

		// Single host page: persistent bottom bar + swappable section views.
		services.AddSingleton<HostPage>();

#if DEBUG
		builder.Logging.AddDebug();
#endif

		// Note: database initialization happens asynchronously in App.CreateWindow (behind a loading
		// screen) so the UI thread is never blocked during startup (which would trigger an ANR).
		return builder.Build();
	}
}
