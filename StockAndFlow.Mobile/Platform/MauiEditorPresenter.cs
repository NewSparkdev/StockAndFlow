using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using StockAndFlow.Mobile.Pages;
using StockAndFlow.Mobile.Services;
using StockAndFlow.Models;
using StockAndFlow.Platform;
using StockAndFlow.Services;
using StockAndFlow.ViewModels;

namespace StockAndFlow.Mobile.Platform;

/// <summary>
/// MAUI implementation of <see cref="IEditorPresenter"/>. Builds editor ViewModels from DI
/// (mirroring WpfEditorPresenter) and pushes the matching ContentPage modally. Each editor page
/// pops itself when its ViewModel raises CloseRequested.
/// </summary>
public sealed class MauiEditorPresenter : IEditorPresenter
{
	private readonly IServiceProvider _services;

	public MauiEditorPresenter(IServiceProvider services)
	{
		_services = services;
	}

	private static INavigation Nav =>
		Shell.Current?.Navigation
		?? Application.Current?.Windows[0].Page?.Navigation
		?? throw new InvalidOperationException("No navigation available.");

	private T Create<T>(params object[] args) => ActivatorUtilities.CreateInstance<T>(_services, args);

	private Task PushAsync(Page page) =>
		MainThread.InvokeOnMainThreadAsync(() => Nav.PushModalAsync(new NavigationPage(page)));

	public async Task ShowAddInventoryAsync()
	{
		// MONETIZATION_PLAN.md: free tier caps setup at 30 items (incl. BOM raw materials).
		var entitlements = _services.GetRequiredService<EntitlementService>();
		if (!await entitlements.IsProAsync())
		{
			var items = await _services.GetRequiredService<InventoryService>().GetAllItemsAsync();
			if (items.Count >= EntitlementService.FreeMaxInventoryItems
				&& !await entitlements.EnsureProAsync(
					$"The free plan includes {EntitlementService.FreeMaxInventoryItems} inventory items — you're using all of them. Pro removes the cap."))
				return;
		}

		await PushAsync(new AddEditInventoryPage(Create<AddEditInventoryViewModel>()));
	}

	public Task ShowEditInventoryAsync(InventoryItem item) =>
		PushAsync(new AddEditInventoryPage(Create<AddEditInventoryViewModel>(item)));

	public Task ShowInventoryDetailsAsync(InventoryItem item) =>
		PushAsync(new InventoryDetailsPage(
			item,
			this,
			_services.GetRequiredService<BomService>(),
			_services.GetRequiredService<InventoryService>(),
			_services.GetRequiredService<VariantService>(),
			_services.GetRequiredService<EntitlementService>()));

	public Task ShowAddExpenseAsync() =>
		PushAsync(new AddEditExpensePage(Create<AddEditExpenseViewModel>()));

	public Task ShowEditExpenseAsync(Expense expense)
	{
		var vm = Create<AddEditExpenseViewModel>();
		vm.LoadExpense(expense);
		return PushAsync(new AddEditExpensePage(vm));
	}

	public Task ShowExpenseDetailsAsync(Expense expense) =>
		PushAsync(new ExpenseDetailsPage(Create<ExpenseDetailsViewModel>(expense)));

	public Task ShowRecordAdjustmentAsync() =>
		PushAsync(new RecordAdjustmentPage(Create<RecordAdjustmentViewModel>()));

	public Task ShowAdjustmentDetailsAsync(InventoryAdjustment adjustment) =>
		PushAsync(new AdjustmentDetailsPage(Create<AdjustmentDetailsViewModel>(adjustment)));

	// Recording a sale is the app's heartbeat — MONETIZATION_PLAN.md forbids ever gating it.
	public Task ShowRecordSaleAsync() =>
		PushAsync(new RecordSalePage(Create<RecordSaleViewModel>()));

	public async Task ShowEditSaleAsync(SaleTransaction sale)
	{
		// Completes when the editor goes away, not when it opens: the details page underneath
		// refreshes as soon as this returns, and must show the saved fees, discount and
		// channel rather than the values from before the edit.
		var page = new EditSalePage(Create<EditSaleViewModel>(sale));
		var closed = new TaskCompletionSource();
		page.Disappearing += (_, _) => closed.TrySetResult();
		await PushAsync(page);
		await closed.Task;
	}

	public Task ShowSaleDetailsAsync(SaleTransaction sale) =>
		PushAsync(new SaleDetailsPage(Create<SaleDetailsViewModel>(sale)));

	// Export is always free (the data is the user's); the page itself meters imports monthly.
	public async Task<bool> ShowExportImportAsync()
	{
		await PushAsync(new ExportImportPage(_services.GetRequiredService<ExportImportService>()));
		// Imports raise service-change events that dependent views react to; no explicit refresh signal needed.
		return false;
	}
}
