using System;

namespace StockAndFlow.Platform
{
    /// <summary>
    /// The one place the desktop app answers "is this a Pro user?". Pro is bought in the phone
    /// app and the desktop has no way to see that purchase yet, so the answer is no for
    /// everyone; the unlock (a sync code from the phone) plugs in here when it is built.
    /// </summary>
    public static class DesktopEntitlements
    {
        public static readonly string TaxSummaryReason = string.Join(Environment.NewLine + Environment.NewLine,
            "The tax-year summary is a Pro feature.",
            "Pro is bought in the phone app, and unlocking it on this computer " +
            "is not available yet. Until then you can open the summary on your phone.",
            "Your data is always free to export: use Backup / Export.");

        public static bool IsPro
        {
            get
            {
#if DEBUG
                // Same switch the phone app uses for screenshots; Debug builds only.
                if (Environment.GetEnvironmentVariable("GRANT_PRO_FOR_SCREENSHOTS") == "1")
                    return true;
#endif
                return false;
            }
        }
    }
}
