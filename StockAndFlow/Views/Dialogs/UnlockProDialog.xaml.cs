using System;
using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using StockAndFlow.Services;

namespace StockAndFlow.Views.Dialogs
{
    /// <summary>
    /// Where the desktop gets Pro: the sync code from the phone app is typed here and checked
    /// with the licence service. Also shows the licence once it is on, and removes it.
    /// </summary>
    public partial class UnlockProDialog : Window
    {
        private readonly DesktopLicenseService _license;
        private bool _busy;

        /// <param name="reason">Why the dialog opened, when a Pro feature was refused.</param>
        public UnlockProDialog(IServiceProvider services, string? reason = null)
        {
            InitializeComponent();
            _license = services.GetRequiredService<DesktopLicenseService>();

            if (!string.IsNullOrWhiteSpace(reason))
            {
                ReasonText.Text = reason;
                ReasonText.Visibility = Visibility.Visible;
            }

            Show(_license.HasLapsed
                ? $"The code {_license.Code} no longer has Pro. If the subscription was renewed, press Unlock Pro to check again."
                : null, isError: false);
            if (_license.HasLapsed)
                CodeBox.Text = _license.Code;

            Loaded += (_, _) => { if (EnterPanel.Visibility == Visibility.Visible) CodeBox.Focus(); };
        }

        /// <summary>Opens the dialog and reports whether Pro is on when it closes.</summary>
        public static bool Open(Window? owner, string? reason = null)
        {
            var dialog = new UnlockProDialog(App.Services, reason) { Owner = owner };
            dialog.ShowDialog();
            return Platform.DesktopEntitlements.IsPro;
        }

        private void Show(string? status, bool isError)
        {
            var pro = _license.IsPro;
            HeadingText.Text = pro ? "Pro is unlocked on this computer" : "Unlock Pro on this computer";
            EnterPanel.Visibility = pro ? Visibility.Collapsed : Visibility.Visible;
            ActivePanel.Visibility = pro ? Visibility.Visible : Visibility.Collapsed;
            UnlockButton.Visibility = pro ? Visibility.Collapsed : Visibility.Visible;
            RemoveButton.Visibility = _license.Code != null ? Visibility.Visible : Visibility.Collapsed;
            CloseButton.Content = pro ? "Done" : "Close";
            CloseButton.IsDefault = pro;
            if (pro)
                ReasonText.Visibility = Visibility.Collapsed;

            if (pro)
            {
                PlanText.Text = _license.Plan switch
                {
                    "Lifetime" => "Lifetime Pro",
                    "Yearly" or "Monthly" when _license.ExpiresUtc.HasValue =>
                        $"{_license.Plan} Pro, paid up to {_license.ExpiresUtc.Value.ToLocalTime():d}",
                    _ => "Pro"
                };
                CodeText.Text = $"Sync code: {_license.Code}";
                CheckedText.Text = _license.LastVerifiedUtc.HasValue
                    ? $"Last checked {_license.LastVerifiedUtc.Value.ToLocalTime():g}. It is checked again each time the app starts, " +
                      $"and keeps working offline for {DesktopLicenseService.GracePeriod.Days} days."
                    : string.Empty;
            }

            StatusText.Text = status ?? string.Empty;
            StatusText.Visibility = string.IsNullOrEmpty(status) ? Visibility.Collapsed : Visibility.Visible;
            StatusText.Foreground = Ui.Brush(isError ? "Danger" : "OnSurface");
        }

        private async void OnUnlock(object sender, RoutedEventArgs e)
        {
            if (_busy)
                return;

            _busy = true;
            UnlockButton.IsEnabled = false;
            CodeBox.IsEnabled = false;
            Show("Checking the code…", isError: false);
            try
            {
                var result = await _license.ActivateAsync(CodeBox.Text);
                switch (result)
                {
                    case ActivationResult.Unlocked:
                        Show("Pro is on. Thank you for supporting Stock & Flow.", isError: false);
                        break;
                    case ActivationResult.NotACode:
                        Show("That doesn't look like a sync code. It is SF followed by three groups of four letters and digits, " +
                             "such as SF-K7Q2-M9X4-PDW3.", isError: true);
                        break;
                    case ActivationResult.NoProOnThisCode:
                        Show("There is no Pro purchase on that code. Check it against the phone, " +
                             "and make sure the phone that shows it has Pro.", isError: true);
                        break;
                    default:
                        Show("The code could not be checked. Make sure this computer is online and try again.", isError: true);
                        break;
                }
            }
            catch (Exception ex)
            {
                Show($"The code could not be checked. {ex.Message}", isError: true);
            }
            finally
            {
                _busy = false;
                UnlockButton.IsEnabled = true;
                CodeBox.IsEnabled = true;
                if (EnterPanel.Visibility == Visibility.Visible)
                {
                    CodeBox.Focus();
                    CodeBox.SelectAll();
                }
            }
        }

        private void OnRemove(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show(this,
                    "Pro features will stop working on this computer. Your purchase and your data are not affected, " +
                    "and you can type the code in again at any time.",
                    "Remove Pro from this computer?", MessageBoxButton.YesNo, MessageBoxImage.Question,
                    MessageBoxResult.No) != MessageBoxResult.Yes)
                return;

            _license.Remove();
            CodeBox.Clear();
            Show("Pro was removed from this computer.", isError: false);
        }
    }
}
