using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace StockAndFlow.Services
{
    /// <summary>
    /// The code that carries a Pro purchase from the phone it was bought on to another
    /// device. It is the purchase's customer id at RevenueCat, so anyone who knows it can use
    /// the licence: it has to be long and random, never derived from anything about the user.
    /// </summary>
    public static class SyncCode
    {
        /// <summary>Letters and digits that cannot be mistaken for each other (no 0/O, 1/I).</summary>
        public const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

        public const string Prefix = "SF";
        private const int Groups = 3;
        private const int GroupLength = 4;

        /// <summary>A new code such as <c>SF-K7Q2-M9X4-PDW3</c>: 60 random bits.</summary>
        public static string Generate()
        {
            var text = new StringBuilder(Prefix);
            for (var group = 0; group < Groups; group++)
            {
                text.Append('-');
                for (var i = 0; i < GroupLength; i++)
                    text.Append(Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)]);
            }
            return text.ToString();
        }

        /// <summary>
        /// Reads a code however it was typed (lower case, spaces, missing dashes or prefix) and
        /// returns it in its one written form, or null when it cannot be a code.
        /// </summary>
        public static string? Normalize(string? typed)
        {
            if (string.IsNullOrWhiteSpace(typed))
                return null;

            var letters = new StringBuilder();
            foreach (var c in typed.Trim().ToUpperInvariant())
            {
                if (c == '-' || c == ' ' || c == '–' || c == '—')
                    continue;
                letters.Append(c);
            }

            var body = letters.ToString();
            const int length = Groups * GroupLength;
            if (body.Length == length + Prefix.Length && body.StartsWith(Prefix, StringComparison.Ordinal))
                body = body.Substring(Prefix.Length);
            if (body.Length != length)
                return null;

            foreach (var c in body)
            {
                if (Alphabet.IndexOf(c) < 0)
                    return null;
            }

            var code = new StringBuilder(Prefix);
            for (var group = 0; group < Groups; group++)
                code.Append('-').Append(body, group * GroupLength, GroupLength);
            return code.ToString();
        }
    }

    public enum LicenseAnswer
    {
        /// <summary>The code owns Pro right now.</summary>
        Entitled,

        /// <summary>The licence service answered, and the code does not own Pro.</summary>
        NotEntitled,

        /// <summary>No answer (offline, timeout, server error). Says nothing about the code.</summary>
        Unreachable
    }

    public sealed class LicenseCheck
    {
        public LicenseCheck(LicenseAnswer answer, string? plan = null, DateTime? expiresUtc = null)
        {
            Answer = answer;
            Plan = plan;
            ExpiresUtc = expiresUtc;
        }

        public LicenseAnswer Answer { get; }

        /// <summary>"Lifetime", "Yearly", "Monthly" or "Pro" when entitled.</summary>
        public string? Plan { get; }

        /// <summary>When a subscription runs out; null for lifetime.</summary>
        public DateTime? ExpiresUtc { get; }
    }

    /// <summary>
    /// Asks RevenueCat whether a sync code owns Pro. Desktop has no store SDK, so this reads
    /// the same customer record the phone apps use over RevenueCat's REST API.
    /// </summary>
    public sealed class ProLicenseClient
    {
        public const string MonthlyProductId = "stockandflow.pro.monthly";
        public const string YearlyProductId = "stockandflow.pro.yearly";
        public const string LifetimeProductId = "stockandflow.pro.lifetime";

        // RevenueCat public SDK key (public by design; the phone apps ship the same one).
        private const string PublicApiKey = "goog_yXYLRkkkbUeRxqZEXcbqLZFjQzi";
        private const string Endpoint = "https://api.revenuecat.com/v1/subscribers/";

        private readonly HttpClient _http;

        public ProLicenseClient(HttpClient? http = null)
        {
            _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        }

        public async Task<LicenseCheck> CheckAsync(string code, CancellationToken cancellation = default)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, Endpoint + Uri.EscapeDataString(code));
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", PublicApiKey);
                using var response = await _http.SendAsync(request, cancellation).ConfigureAwait(false);

                // 200 for a known customer, 201 when the id was new (an unknown code).
                if (response.StatusCode != HttpStatusCode.OK && response.StatusCode != HttpStatusCode.Created)
                    return new LicenseCheck(LicenseAnswer.Unreachable);

                var body = await response.Content.ReadAsStringAsync(cancellation).ConfigureAwait(false);
                return Read(body);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException
                                           or InvalidOperationException or KeyNotFoundException or FormatException)
            {
                return new LicenseCheck(LicenseAnswer.Unreachable);
            }
        }

        /// <summary>Decides from a customer record. The server's own clock is used, not this PC's.</summary>
        public static LicenseCheck Read(string json)
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var now = root.GetProperty("request_date").GetDateTime().ToUniversalTime();
            var subscriber = root.GetProperty("subscriber");

            // A one-time purchase never runs out.
            if (subscriber.TryGetProperty("non_subscriptions", out var oneTime) && oneTime.ValueKind == JsonValueKind.Object)
            {
                foreach (var product in oneTime.EnumerateObject())
                {
                    if (Product(product.Name) == LifetimeProductId
                        && product.Value.ValueKind == JsonValueKind.Array && product.Value.GetArrayLength() > 0)
                        return new LicenseCheck(LicenseAnswer.Entitled, "Lifetime");
                }
            }

            LicenseCheck? best = null;

            if (subscriber.TryGetProperty("subscriptions", out var subscriptions) && subscriptions.ValueKind == JsonValueKind.Object)
            {
                foreach (var product in subscriptions.EnumerateObject())
                {
                    var id = Product(product.Name);
                    if (id != MonthlyProductId && id != YearlyProductId)
                        continue;
                    if (Date(product.Value, "refunded_at") != null)
                        continue;

                    // A store's billing grace period keeps the subscription alive past its date.
                    var until = Later(Date(product.Value, "expires_date"), Date(product.Value, "grace_period_expires_date"));
                    if (until == null || until <= now)
                        continue;
                    if (best == null || until > best.ExpiresUtc)
                        best = new LicenseCheck(LicenseAnswer.Entitled, id == YearlyProductId ? "Yearly" : "Monthly", until);
                }
            }

            if (best != null)
                return best;

            // Anything granted by hand in RevenueCat (a tester's promotional Pro) shows up only here.
            if (subscriber.TryGetProperty("entitlements", out var entitlements) && entitlements.ValueKind == JsonValueKind.Object)
            {
                foreach (var entitlement in entitlements.EnumerateObject())
                {
                    var until = Later(Date(entitlement.Value, "expires_date"), Date(entitlement.Value, "grace_period_expires_date"));
                    var hasEnd = entitlement.Value.TryGetProperty("expires_date", out var end) && end.ValueKind != JsonValueKind.Null;
                    if (!hasEnd)
                        return new LicenseCheck(LicenseAnswer.Entitled, "Pro");
                    if (until > now)
                        return new LicenseCheck(LicenseAnswer.Entitled, "Pro", until);
                }
            }

            return new LicenseCheck(LicenseAnswer.NotEntitled);
        }

        // Play reports "productId:basePlanId"; the App Store reports the bare id.
        private static string Product(string key)
        {
            var colon = key.IndexOf(':');
            return colon < 0 ? key : key.Substring(0, colon);
        }

        private static DateTime? Date(JsonElement parent, string name) =>
            parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetDateTime().ToUniversalTime()
                : null;

        private static DateTime? Later(DateTime? a, DateTime? b) =>
            a == null ? b : b == null ? a : a > b ? a : b;
    }

    /// <summary>Where the desktop keeps its licence between runs. Null when nothing is stored.</summary>
    public interface ILicenseStore
    {
        string? Load();
        void Save(string? content);
    }

    /// <summary>How entering a code went.</summary>
    public enum ActivationResult
    {
        Unlocked,
        NotACode,
        NoProOnThisCode,
        CouldNotCheck
    }

    /// <summary>
    /// Pro on the desktop: a sync code from the phone, checked with RevenueCat and remembered.
    /// The remembered answer keeps Pro working offline; it is checked again when the app
    /// starts, and only a definite "no" from the licence service takes Pro away. If the
    /// service cannot be reached for longer than <see cref="GracePeriod"/>, Pro pauses until
    /// it can.
    /// </summary>
    public sealed class DesktopLicenseService
    {
        public static readonly TimeSpan GracePeriod = TimeSpan.FromDays(30);

        private readonly ProLicenseClient _client;
        private readonly ILicenseStore _store;
        private readonly Func<DateTime> _utcNow;
        private State _state;

        public DesktopLicenseService(ProLicenseClient client, ILicenseStore store, Func<DateTime>? utcNow = null)
        {
            _client = client;
            _store = store;
            _utcNow = utcNow ?? (() => DateTime.UtcNow);
            _state = LoadState();
        }

        /// <summary>Raised after Pro is gained, lost or the code is removed.</summary>
        public event EventHandler? Changed;

        /// <summary>The code entered on this computer, if any.</summary>
        public string? Code => _state.Code;

        public string? Plan => _state.Plan;
        public DateTime? ExpiresUtc => _state.ExpiresUtc;
        public DateTime? LastVerifiedUtc => _state.LastVerifiedUtc;

        public bool IsPro
        {
            get
            {
                if (!_state.IsPro || _state.Code == null || _state.LastVerifiedUtc == null)
                    return false;

                // A clock set back cannot stretch the grace period.
                var sinceCheck = _utcNow() - _state.LastVerifiedUtc.Value;
                return sinceCheck <= GracePeriod && sinceCheck >= TimeSpan.FromDays(-1);
            }
        }

        /// <summary>True when a code is stored but the last definite answer for it was "no Pro".</summary>
        public bool HasLapsed => _state.Code != null && !_state.IsPro;

        /// <summary>Checks a typed code and, when it owns Pro, keeps it.</summary>
        public async Task<ActivationResult> ActivateAsync(string? typed, CancellationToken cancellation = default)
        {
            var code = SyncCode.Normalize(typed);
            if (code == null)
                return ActivationResult.NotACode;

            var check = await _client.CheckAsync(code, cancellation).ConfigureAwait(false);
            switch (check.Answer)
            {
                case LicenseAnswer.Unreachable:
                    return ActivationResult.CouldNotCheck;
                case LicenseAnswer.NotEntitled:
                    return ActivationResult.NoProOnThisCode;
                default:
                    Apply(code, check);
                    return ActivationResult.Unlocked;
            }
        }

        /// <summary>Re-checks the stored code. Safe to fire and forget at startup.</summary>
        public async Task RefreshAsync(CancellationToken cancellation = default)
        {
            var code = _state.Code;
            if (code == null)
                return;

            var check = await _client.CheckAsync(code, cancellation).ConfigureAwait(false);
            if (check.Answer == LicenseAnswer.Unreachable || _state.Code != code)
                return; // Keep what we knew.

            Apply(code, check);
        }

        /// <summary>Forgets the code on this computer. The purchase itself is untouched.</summary>
        public void Remove()
        {
            _state = new State();
            _store.Save(null);
            Changed?.Invoke(this, EventArgs.Empty);
        }

        private void Apply(string code, LicenseCheck check)
        {
            var wasPro = IsPro;
            _state = new State
            {
                Code = code,
                IsPro = check.Answer == LicenseAnswer.Entitled,
                Plan = check.Plan,
                ExpiresUtc = check.ExpiresUtc,
                LastVerifiedUtc = _utcNow()
            };
            _store.Save(JsonSerializer.Serialize(_state));
            if (wasPro != IsPro || check.Answer == LicenseAnswer.Entitled)
                Changed?.Invoke(this, EventArgs.Empty);
        }

        private State LoadState()
        {
            try
            {
                var content = _store.Load();
                if (string.IsNullOrWhiteSpace(content))
                    return new State();
                var state = JsonSerializer.Deserialize<State>(content) ?? new State();
                state.Code = SyncCode.Normalize(state.Code);
                return state.Code == null ? new State() : state;
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException)
            {
                return new State();
            }
        }

        private sealed class State
        {
            public string? Code { get; set; }
            public bool IsPro { get; set; }
            public string? Plan { get; set; }
            public DateTime? ExpiresUtc { get; set; }
            public DateTime? LastVerifiedUtc { get; set; }
        }
    }
}
