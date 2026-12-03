using Android.App;
using Android.Content.PM;
using Android.OS;
using Android.Content;
using AndroidX.Core.View;
using StockAndFlow.Mobile.Services;

namespace StockAndFlow.Mobile;

[Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, LaunchMode = LaunchMode.SingleTop, ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
public class MainActivity : MauiAppCompatActivity
{
	protected override void OnCreate(Bundle? savedInstanceState)
	{
		base.OnCreate(savedInstanceState);
		NoteScreenToOpen(Intent);

		// Android 15+ draws edge-to-edge, so the purple navigation bar shows behind the system
		// status bar. Force light (white) status-bar icons so the clock/battery/signal stay
		// legible on the purple instead of being dark-on-dark and appearing cut off.
		if (Window?.DecorView is Android.Views.View decorView)
		{
			var controller = WindowCompat.GetInsetsController(Window, decorView);
			controller.AppearanceLightStatusBars = false;
		}
	}

	protected override void OnNewIntent(Intent? intent)
	{
		base.OnNewIntent(intent);
		NoteScreenToOpen(intent);
	}

	// A tapped restock reminder asks for the reorder list; the app opens it once it is ready.
	private static void NoteScreenToOpen(Intent? intent)
	{
		var screen = intent?.GetStringExtra(LocalNotifier.OpenExtra);
		if (string.IsNullOrEmpty(screen))
			return;

		LocalNotifier.PendingOpen = screen;
		// Consumed: a later rotation or relaunch from Recents must not reopen it.
		intent!.RemoveExtra(LocalNotifier.OpenExtra);
		App.OpenPendingScreen();
	}
}
