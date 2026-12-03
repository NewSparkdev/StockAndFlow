using System.Text.Json;
using StockAndFlow.Services;

namespace StockAndFlow.Mobile.Services;

/// <summary>
/// Keeps the morning restock notification in step with the stock. The decision of whether
/// and when to notify is <see cref="RestockReminderPlanner"/>'s; this class feeds it the
/// current list, remembers its state, and hands the result to the platform.
/// Off until the user turns it on from the reorder list.
/// </summary>
public sealed class RestockReminderService
{
	private const string EnabledKey = "restock_reminders_enabled";
	private const string StateKey = "restock_reminder_state";

	private readonly ReorderService _reorder;
	private readonly SemaphoreSlim _gate = new(1, 1);
	private CancellationTokenSource? _pending;

	public RestockReminderService(ReorderService reorder, InventoryService inventory)
	{
		_reorder = reorder;

		// One sale touches several items; wait for the changes to settle, then look once.
		inventory.InventoryChanged += (_, _) =>
		{
			if (!IsEnabled)
				return;
			_pending?.Cancel();
			var cts = _pending = new CancellationTokenSource();
			_ = Task.Run(async () =>
			{
				try
				{
					await Task.Delay(3000, cts.Token);
					await RefreshAsync();
				}
				catch (TaskCanceledException)
				{
					// Superseded by a later change.
				}
			});
		};
	}

	public bool IsEnabled => Preferences.Default.Get(EnabledKey, false);

	/// <summary>Turns reminders on. Returns false when the user declined notification permission.</summary>
	public async Task<bool> EnableAsync()
	{
		if (!await LocalNotifier.RequestPermissionAsync())
			return false;

		Preferences.Default.Set(EnabledKey, true);
		await RefreshAsync();
		return true;
	}

	public void Disable()
	{
		Preferences.Default.Set(EnabledKey, false);
		Preferences.Default.Remove(StateKey);
		LocalNotifier.CancelRestockReminder();
	}

	/// <summary>Re-plans the reminder from the current stock. Safe to call at any time.</summary>
	public async Task RefreshAsync()
	{
		if (!IsEnabled)
			return;

		await _gate.WaitAsync();
		try
		{
			var now = DateTime.Now;
			var list = await _reorder.BuildAsync(now);
			var lowItems = list.Lines.Select(l => l.Item).ToList();

			var state = LoadState();
			var reminder = RestockReminderPlanner.Plan(state, lowItems, now);
			Preferences.Default.Set(StateKey, JsonSerializer.Serialize(state));

			if (reminder == null)
				LocalNotifier.CancelRestockReminder();
			else
				LocalNotifier.ScheduleRestockReminder(reminder.When, reminder.Title, reminder.Body);
		}
		catch
		{
			// Reminders are a convenience; never let one break a sale or a launch.
		}
		finally
		{
			_gate.Release();
		}
	}

	private static RestockReminderState LoadState()
	{
		try
		{
			var json = Preferences.Default.Get(StateKey, string.Empty);
			if (!string.IsNullOrEmpty(json))
				return JsonSerializer.Deserialize<RestockReminderState>(json) ?? new RestockReminderState();
		}
		catch
		{
			// Unreadable state just means starting fresh.
		}
		return new RestockReminderState();
	}
}
