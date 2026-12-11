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
    /// The licence id that carries a Pro purchase from the phone it was bought on to another
    /// device. It is the purchase's customer id at RevenueCat, so anyone who knows it can use
    /// the licence: it has to be long and random, never derived from anything about the user.
    /// Devices keep it but never show it; what a person reads and types is a
    /// <see cref="PairingCode"/>, which stops working after a few minutes.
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
            var body = Letters(typed);
            if (body == null)
                return null;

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

        /// <summary>What was typed, in capitals and without spaces or dashes; null when empty.</summary>
        internal static string? Letters(string? typed)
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
            return letters.Length == 0 ? null : letters.ToString();
        }
    }

    public enum PairingStatus
    {
        /// <summary>A code made in the last few minutes.</summary>
        Valid,

        /// <summary>Not the shape of a code at all.</summary>
        NotACode,

        /// <summary>The three-group code that version 1.1.15 showed, which never ran out.</summary>
        OldCode,

        /// <summary>The right shape, but too old, or mistyped (a wrong letter reads as a wrong time).</summary>
        Expired
    }

    public sealed class PairingRead
    {
        internal PairingRead(PairingStatus status, string? licenceId = null)
        {
            Status = status;
            LicenceId = licenceId;
        }

        public PairingStatus Status { get; }

        /// <summary>The licence the code stands for; set only when <see cref="Status"/> is Valid.</summary>
        public string? LicenceId { get; }
    }

    /// <summary>
    /// The code a device with Pro shows so that another device can be unlocked:
    /// <c>SF-XXXX-XXXX-XXXX-XXXX</c>. It holds the licence id and the time it was made,
    /// scrambled together, so every code looks different and none shows the licence id. Apps
    /// refuse one older than <see cref="Lifetime"/>; a device that was unlocked in time keeps
    /// the licence id and stays unlocked.
    /// <para>
    /// The scrambling key ships inside the apps, so this stops a code being passed around or
    /// posted, not someone who takes the app apart. That would need a server.
    /// </para>
    /// </summary>
    public static class PairingCode
    {
        /// <summary>How long a code can be typed in after it was shown.</summary>
        public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);

        private const int Groups = 4;
        private const int GroupLength = 4;
        private const int Length = Groups * GroupLength;
        private const int IdLength = 12;
        private const int HalfLength = Length / 2;
        private const int Rounds = 4;

        // Time is counted in five-minute steps and wraps after about ten years.
        private static readonly TimeSpan Step = TimeSpan.FromMinutes(5);
        private const int StampSpan = 1 << 20;
        private static readonly DateTime Epoch = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        // Steps a code stays good for: the lifetime, the step it was made in, and one for a
        // clock that runs fast. A reader whose clock is up to ten minutes slow is let in too.
        private const int MaxAgeSteps = 4;
        private const int MaxEarlySteps = 2;

        // Changing this makes every device show and accept different codes: all platforms
        // must ship the same value.
        private static readonly byte[] Key =
            Convert.FromHexString("5E7B58DF329647C5BD024E2A3081E5F006E85DD3E9DDB4437A9390A767F468E3");

        /// <summary>A code for this licence that works for <see cref="Lifetime"/> from now.</summary>
        public static string Create(string licenceId, DateTime utcNow)
        {
            var id = SyncCode.Normalize(licenceId)
                     ?? throw new ArgumentException("Not a licence id.", nameof(licenceId));

            var plain = id.Substring(SyncCode.Prefix.Length).Replace("-", string.Empty) + ToLetters((ulong)StampOf(utcNow), Length - IdLength);
            var left = ToBits(plain, 0, HalfLength);
            var right = ToBits(plain, HalfLength, HalfLength);
            for (var round = 0; round < Rounds; round++)
                (left, right) = (right, left ^ Mix(round, right));

            var body = ToLetters(left, HalfLength) + ToLetters(right, HalfLength);
            var code = new StringBuilder(SyncCode.Prefix);
            for (var group = 0; group < Groups; group++)
                code.Append('-').Append(body, group * GroupLength, GroupLength);
            return code.ToString();
        }

        /// <summary>Reads a typed code (any case, with or without dashes, spaces or the SF).</summary>
        public static PairingRead Read(string? typed, DateTime utcNow)
        {
            var body = SyncCode.Letters(typed);
            if (body == null)
                return new PairingRead(PairingStatus.NotACode);

            var prefix = SyncCode.Prefix;
            if ((body.Length == Length + prefix.Length || body.Length == IdLength + prefix.Length)
                && body.StartsWith(prefix, StringComparison.Ordinal))
                body = body.Substring(prefix.Length);

            foreach (var c in body)
            {
                if (SyncCode.Alphabet.IndexOf(c) < 0)
                    return new PairingRead(PairingStatus.NotACode);
            }

            if (body.Length == IdLength)
                return new PairingRead(PairingStatus.OldCode);
            if (body.Length != Length)
                return new PairingRead(PairingStatus.NotACode);

            var left = ToBits(body, 0, HalfLength);
            var right = ToBits(body, HalfLength, HalfLength);
            for (var round = Rounds - 1; round >= 0; round--)
                (left, right) = (right ^ Mix(round, left), left);

            var plain = ToLetters(left, HalfLength) + ToLetters(right, HalfLength);
            var stamp = (int)ToBits(plain, IdLength, Length - IdLength);
            var age = (StampOf(utcNow) - stamp + StampSpan) % StampSpan;
            if (age > MaxAgeSteps && age < StampSpan - MaxEarlySteps)
                return new PairingRead(PairingStatus.Expired);

            return new PairingRead(PairingStatus.Valid, SyncCode.Normalize(plain.Substring(0, IdLength)));
        }

        private static int StampOf(DateTime utcNow)
        {
            var steps = (utcNow.ToUniversalTime() - Epoch).Ticks / Step.Ticks;
            return (int)(((steps % StampSpan) + StampSpan) % StampSpan);
        }

        private static ulong ToBits(string letters, int start, int count)
        {
            ulong bits = 0;
            for (var i = 0; i < count; i++)
                bits = (bits << 5) | (uint)SyncCode.Alphabet.IndexOf(letters[start + i]);
            return bits;
        }

        private static string ToLetters(ulong bits, int count)
        {
            var letters = new char[count];
            for (var i = count - 1; i >= 0; i--)
            {
                letters[i] = SyncCode.Alphabet[(int)(bits & 31)];
                bits >>= 5;
            }
            return new string(letters);
        }

        // One round of the scramble: 40 bits in, 40 bits out, different for each round.
        private static ulong Mix(int round, ulong half)
        {
            Span<byte> input = stackalloc byte[6];
            input[0] = (byte)round;
            for (var i = 0; i < 5; i++)
                input[1 + i] = (byte)(half >> (32 - 8 * i));

            Span<byte> hash = stackalloc byte[32];
            HMACSHA256.HashData(Key, input, hash);

            ulong mixed = 0;
            for (var i = 0; i < 5; i++)
                mixed = (mixed << 8) | hash[i];
            return mixed;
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

        /// <summary>A code from version 1.1.15 of the phone app; the phone needs updating.</summary>
        OldCode,

        /// <summary>Too old, or mistyped. The phone shows a fresh one.</summary>
        Expired,
        NoProOnThisCode,
        CouldNotCheck
    }

    /// <summary>
    /// Pro on the desktop: a sync code from the phone, checked with RevenueCat and remembered.
    /// The code only has to be fresh when it is typed; what is kept is the licence behind it.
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

        /// <summary>The licence id this computer was unlocked with, if any. Not for showing.</summary>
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
            var read = PairingCode.Read(typed, _utcNow());
            switch (read.Status)
            {
                case PairingStatus.NotACode:
                    return ActivationResult.NotACode;
                case PairingStatus.OldCode:
                    return ActivationResult.OldCode;
                case PairingStatus.Expired:
                    return ActivationResult.Expired;
            }

            var code = read.LicenceId!;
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

        /// <summary>
        /// Re-checks the stored licence. Safe to fire and forget at startup. Returns what the
        /// licence service said, or null when there is no licence here to check.
        /// </summary>
        public async Task<LicenseAnswer?> RefreshAsync(CancellationToken cancellation = default)
        {
            var code = _state.Code;
            if (code == null)
                return null;

            var check = await _client.CheckAsync(code, cancellation).ConfigureAwait(false);
            if (check.Answer == LicenseAnswer.Unreachable || _state.Code != code)
                return check.Answer; // Keep what we knew.

            Apply(code, check);
            return check.Answer;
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
