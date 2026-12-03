#if ANDROID
using Android.App;
using Android.Content;
#elif IOS
using Foundation;
using UserNotifications;
#endif

namespace StockAndFlow.Mobile.Services;

/// <summary>
/// The one scheduled notification the app sends: the morning restock reminder. Written
/// against the platform APIs directly — a single notification doesn't justify a plugin.
///
/// Android: an inexact alarm wakes <c>RestockReminderReceiver</c>, which posts it. Alarms are
/// dropped when the phone restarts; the next app launch schedules it again.
/// iOS: a calendar trigger handed to the system, which survives restarts.
/// </summary>
public static class LocalNotifier
{
	public const string RestockReminderId = "restock_reminder";
	public const string TitleExtra = "restock_title";
	public const string BodyExtra = "restock_body";

	/// <summary>Intent extra carrying the screen a tapped notification should open.</summary>
	public const string OpenExtra = "open_screen";
	public const string OpenReorderList = "reorder";

	/// <summary>Set when the app was opened from the reminder; consumed by <see cref="App"/>.</summary>
	public static string? PendingOpen { get; set; }

	/// <summary>Asks for permission to show notifications. Returns false when the user declines.</summary>
	public static async Task<bool> RequestPermissionAsync()
	{
		try
		{
#if ANDROID
			// Android 12 and below grant this at install; 13+ shows the system prompt.
			var status = await MainThread.InvokeOnMainThreadAsync(
				() => Permissions.RequestAsync<Permissions.PostNotifications>());
			return status == PermissionStatus.Granted;
#elif IOS
			var result = await UNUserNotificationCenter.Current.RequestAuthorizationAsync(
				UNAuthorizationOptions.Alert | UNAuthorizationOptions.Sound);
			return result.Item1;
#else
			await Task.CompletedTask;
			return false;
#endif
		}
		catch
		{
			return false;
		}
	}

	/// <summary>Schedules the reminder, replacing any that is already waiting.</summary>
	public static void ScheduleRestockReminder(DateTime when, string title, string body)
	{
		try
		{
#if ANDROID
			var context = Android.App.Application.Context;
			if (context.GetSystemService(Context.AlarmService) is not AlarmManager alarms)
				return;

			var intent = new Intent(context, typeof(RestockReminderReceiver));
			intent.PutExtra(TitleExtra, title);
			intent.PutExtra(BodyExtra, body);

			// A DateTime with no kind is read as local time, which is what "9 in the morning" means.
			var triggerAt = new DateTimeOffset(when).ToUnixTimeMilliseconds();
			alarms.SetAndAllowWhileIdle(AlarmType.RtcWakeup, triggerAt, AlarmIntent(context, intent));
#elif IOS
			var content = new UNMutableNotificationContent
			{
				Title = title,
				Body = body,
				Sound = UNNotificationSound.Default
			};
			var date = new NSDateComponents
			{
				Year = when.Year,
				Month = when.Month,
				Day = when.Day,
				Hour = when.Hour,
				Minute = when.Minute
			};
			var trigger = UNCalendarNotificationTrigger.CreateTrigger(date, false);
			var request = UNNotificationRequest.FromIdentifier(RestockReminderId, content, trigger);
			UNUserNotificationCenter.Current.AddNotificationRequest(request, _ => { });
#endif
		}
		catch
		{
			// A reminder that fails to schedule must not disturb whatever the user was doing.
		}
	}

	public static void CancelRestockReminder()
	{
		try
		{
#if ANDROID
			var context = Android.App.Application.Context;
			if (context.GetSystemService(Context.AlarmService) is AlarmManager alarms)
				alarms.Cancel(AlarmIntent(context, new Intent(context, typeof(RestockReminderReceiver))));
#elif IOS
			UNUserNotificationCenter.Current.RemovePendingNotificationRequests(new[] { RestockReminderId });
#endif
		}
		catch
		{
			// Nothing to cancel, or the platform refused — either way there is nothing to do.
		}
	}

#if ANDROID
	private const int AlarmRequestCode = 4101;

	private static PendingIntent AlarmIntent(Context context, Intent intent) =>
		PendingIntent.GetBroadcast(context, AlarmRequestCode, intent,
			PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable)!;
#endif
}
