using Android.App;
using Android.Content;
using AndroidX.Core.App;
using StockAndFlow.Mobile.Services;

namespace StockAndFlow.Mobile;

/// <summary>
/// Woken by the alarm <see cref="LocalNotifier"/> sets, and posts the restock reminder.
/// The text travels in the intent, so nothing here needs the app or its database running.
/// </summary>
[BroadcastReceiver(Enabled = true, Exported = false)]
public class RestockReminderReceiver : BroadcastReceiver
{
	private const string ChannelId = "restock_reminders";
	private const int NotificationId = 4101;

	public override void OnReceive(Context? context, Intent? intent)
	{
		if (context == null || intent == null)
			return;

		try
		{
			var title = intent.GetStringExtra(LocalNotifier.TitleExtra) ?? "Items need restocking";
			var body = intent.GetStringExtra(LocalNotifier.BodyExtra) ?? "Open Stock & Flow to see your reorder list.";

			if (OperatingSystem.IsAndroidVersionAtLeast(26)
				&& context.GetSystemService(Context.NotificationService) is NotificationManager manager)
			{
				manager.CreateNotificationChannel(new NotificationChannel(
					ChannelId, "Restock reminders", NotificationImportance.Default)
				{
					Description = "A morning reminder when items reach their low stock alert."
				});
			}

			// Tapping opens the app on the reorder list.
			var launch = context.PackageManager?.GetLaunchIntentForPackage(context.PackageName ?? string.Empty);
			PendingIntent? open = null;
			if (launch != null)
			{
				launch.PutExtra(LocalNotifier.OpenExtra, LocalNotifier.OpenReorderList);
				launch.AddFlags(ActivityFlags.SingleTop | ActivityFlags.ClearTop);
				open = PendingIntent.GetActivity(context, NotificationId, launch,
					PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);
			}

			var icon = context.Resources?.GetIdentifier("ic_stat_restock", "drawable", context.PackageName) ?? 0;
			if (icon == 0)
				icon = context.ApplicationInfo?.Icon ?? 0;

			var builder = new NotificationCompat.Builder(context, ChannelId)
				.SetSmallIcon(icon)
				.SetContentTitle(title)
				.SetContentText(body)
				.SetStyle(new NotificationCompat.BigTextStyle().BigText(body))
				.SetPriority(NotificationCompat.PriorityDefault)
				.SetAutoCancel(true);
			if (open != null)
				builder.SetContentIntent(open);

			// Shows nothing if the user has since turned notifications off for the app.
			NotificationManagerCompat.From(context).Notify(NotificationId, builder.Build());
		}
		catch
		{
			// A receiver that throws is reported as an app crash; a missed reminder is not worth one.
		}
	}
}
