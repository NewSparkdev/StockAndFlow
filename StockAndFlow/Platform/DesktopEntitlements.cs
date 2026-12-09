using System;
using Microsoft.Extensions.DependencyInjection;
using StockAndFlow.Services;

namespace StockAndFlow.Platform
{
    /// <summary>
    /// The one place the desktop app answers "is this a Pro user?". Pro is bought in the phone
    /// app; the desktop is unlocked with the sync code that app shows (see
    /// <see cref="DesktopLicenseService"/>).
    /// </summary>
    public static class DesktopEntitlements
    {
        public const string TaxSummaryReason =
            "The tax-year summary is a Pro feature. Your data is always free to export with Backup / Export.";

        public static bool IsPro
        {
            get
            {
#if DEBUG
                // Same switch the phone app uses for screenshots; Debug builds only.
                if (Environment.GetEnvironmentVariable("GRANT_PRO_FOR_SCREENSHOTS") == "1")
                    return true;
#endif
                return App.Services.GetRequiredService<DesktopLicenseService>().IsPro;
            }
        }
    }
}
