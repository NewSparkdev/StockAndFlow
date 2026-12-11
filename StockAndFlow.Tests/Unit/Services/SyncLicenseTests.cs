using System.Net;
using System.Text;
using FluentAssertions;
using StockAndFlow.Services;

namespace StockAndFlow.Tests.Unit.Services;

public class SyncLicenseTests
{
    private const string Code = "SF-K7Q2-M9X4-PDW3";

    // ---- the code itself ----

    [Fact]
    public void Generate_MakesACodeThatNormalizesToItself()
    {
        var codes = Enumerable.Range(0, 200).Select(_ => SyncCode.Generate()).ToList();

        codes.Should().OnlyContain(c => SyncCode.Normalize(c) == c);
        codes.Should().OnlyHaveUniqueItems();
        codes[0].Should().MatchRegex("^SF-[A-Z2-9]{4}-[A-Z2-9]{4}-[A-Z2-9]{4}$");
    }

    [Theory]
    [InlineData("sf-k7q2-m9x4-pdw3")]
    [InlineData("  SF K7Q2 M9X4 PDW3 ")]
    [InlineData("SFK7Q2M9X4PDW3")]
    [InlineData("K7Q2-M9X4-PDW3")]
    [InlineData("k7q2m9x4pdw3")]
    public void Normalize_AcceptsACodeHoweverItWasTyped(string typed)
    {
        SyncCode.Normalize(typed).Should().Be(Code);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("SF-K7Q2-M9X4")]
    [InlineData("SF-K7Q2-M9X4-PDW3-AAAA")]
    [InlineData("SF-K7Q2-M9X4-PDW0")] // zero is not in the alphabet
    [InlineData("SF-K7Q2-M9X4-PD/3")]
    [InlineData("../../v1/receipts")]
    public void Normalize_RejectsWhatCannotBeACode(string? typed)
    {
        SyncCode.Normalize(typed).Should().BeNull();
    }

    // ---- reading RevenueCat's answer ----

    private static string Customer(string subscriptions = "{}", string oneTime = "{}", string entitlements = "{}") =>
        "{\"request_date\":\"2026-12-09T12:00:00Z\",\"request_date_ms\":1,\"subscriber\":{" +
        $"\"entitlements\":{entitlements},\"non_subscriptions\":{oneTime},\"subscriptions\":{subscriptions}," +
        "\"original_app_user_id\":\"x\"}}";

    private static string Subscription(string product, string expires, string refunded = "null", string grace = "null") =>
        $"{{\"{product}\":{{\"expires_date\":\"{expires}\",\"refunded_at\":{refunded},\"grace_period_expires_date\":{grace},\"store\":\"app_store\"}}}}";

    [Fact]
    public void Read_UnknownCode_IsNotEntitled()
    {
        ProLicenseClient.Read(Customer()).Answer.Should().Be(LicenseAnswer.NotEntitled);
    }

    [Fact]
    public void Read_LifetimePurchase_IsEntitledWithNoEnd()
    {
        var check = ProLicenseClient.Read(Customer(
            oneTime: "{\"stockandflow.pro.lifetime\":[{\"id\":\"a\",\"purchase_date\":\"2026-01-01T00:00:00Z\",\"store\":\"play_store\"}]}"));

        check.Answer.Should().Be(LicenseAnswer.Entitled);
        check.Plan.Should().Be("Lifetime");
        check.ExpiresUtc.Should().BeNull();
    }

    [Fact]
    public void Read_SomeOtherOneTimePurchase_IsNotEntitled()
    {
        ProLicenseClient.Read(Customer(oneTime: "{\"tip.jar\":[{\"id\":\"a\"}]}"))
            .Answer.Should().Be(LicenseAnswer.NotEntitled);
    }

    [Fact]
    public void Read_RunningSubscription_IsEntitledUntilItsDate()
    {
        var check = ProLicenseClient.Read(Customer(Subscription("stockandflow.pro.yearly", "2027-06-01T00:00:00Z")));

        check.Answer.Should().Be(LicenseAnswer.Entitled);
        check.Plan.Should().Be("Yearly");
        check.ExpiresUtc.Should().Be(new DateTime(2027, 6, 1, 0, 0, 0, DateTimeKind.Utc));
    }

    [Fact]
    public void Read_PlaySubscriptionWithBasePlan_IsRecognised()
    {
        ProLicenseClient.Read(Customer(Subscription("stockandflow.pro.monthly:monthly", "2026-12-20T00:00:00Z")))
            .Plan.Should().Be("Monthly");
    }

    [Fact]
    public void Read_ExpiredSubscription_IsNotEntitled()
    {
        ProLicenseClient.Read(Customer(Subscription("stockandflow.pro.monthly", "2026-12-01T00:00:00Z")))
            .Answer.Should().Be(LicenseAnswer.NotEntitled);
    }

    [Fact]
    public void Read_ExpiredSubscriptionInBillingGrace_IsStillEntitled()
    {
        ProLicenseClient.Read(Customer(Subscription("stockandflow.pro.monthly", "2026-12-01T00:00:00Z",
                grace: "\"2026-12-15T00:00:00Z\"")))
            .Answer.Should().Be(LicenseAnswer.Entitled);
    }

    [Fact]
    public void Read_RefundedSubscription_IsNotEntitled()
    {
        ProLicenseClient.Read(Customer(Subscription("stockandflow.pro.yearly", "2027-06-01T00:00:00Z",
                refunded: "\"2026-12-02T00:00:00Z\"")))
            .Answer.Should().Be(LicenseAnswer.NotEntitled);
    }

    [Fact]
    public void Read_GrantedEntitlement_IsEntitled()
    {
        ProLicenseClient.Read(Customer(
                entitlements: "{\"pro\":{\"expires_date\":null,\"product_identifier\":\"rc_promo_pro_lifetime\"}}"))
            .Answer.Should().Be(LicenseAnswer.Entitled);

        ProLicenseClient.Read(Customer(
                entitlements: "{\"pro\":{\"expires_date\":\"2026-11-01T00:00:00Z\",\"product_identifier\":\"x\"}}"))
            .Answer.Should().Be(LicenseAnswer.NotEntitled);
    }

    // ---- the desktop licence ----

    private sealed class FakeHandler : HttpMessageHandler
    {
        public string Body = Customer();
        public HttpStatusCode Status = HttpStatusCode.OK;
        public bool Offline;
        public List<(string Url, string? Authorization)> Requests { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add((request.RequestUri!.ToString(), request.Headers.Authorization?.ToString()));
            if (Offline)
                throw new HttpRequestException("No such host is known.");
            return Task.FromResult(new HttpResponseMessage(Status)
            {
                Content = new StringContent(Body, Encoding.UTF8, "application/json")
            });
        }
    }

    private sealed class MemoryStore : ILicenseStore
    {
        public string? Content;
        public string? Load() => Content;
        public void Save(string? content) => Content = content;
    }

    private readonly FakeHandler _handler = new();
    private readonly MemoryStore _store = new();
    private DateTime _now = new(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc);

    private DesktopLicenseService NewService() =>
        new(new ProLicenseClient(new HttpClient(_handler)), _store, () => _now);

    /// <summary>The code a phone would be showing right now for a licence.</summary>
    private string Pairing(string licenceId = Code) => PairingCode.Create(licenceId, _now);

    private static readonly string Lifetime = Customer(
        oneTime: "{\"stockandflow.pro.lifetime\":[{\"id\":\"a\",\"store\":\"app_store\"}]}");

    [Fact]
    public async Task Activate_WithACodeThatOwnsPro_UnlocksAndIsRemembered()
    {
        _handler.Body = Lifetime;
        var service = NewService();
        var raised = 0;
        service.Changed += (_, _) => raised++;

        var result = await service.ActivateAsync(Pairing().ToLowerInvariant().Replace('-', ' '));

        result.Should().Be(ActivationResult.Unlocked);
        service.IsPro.Should().BeTrue();
        service.Code.Should().Be(Code);
        service.Plan.Should().Be("Lifetime");
        raised.Should().Be(1);
        _handler.Requests.Should().ContainSingle();
        _handler.Requests[0].Url.Should().EndWith("/v1/subscribers/" + Code);
        _handler.Requests[0].Authorization.Should().StartWith("Bearer ");

        // A new run of the app reads it back without asking again.
        var restarted = NewService();
        restarted.IsPro.Should().BeTrue();
        restarted.Code.Should().Be(Code);
        _handler.Requests.Should().ContainSingle();
    }

    [Fact]
    public async Task Activate_WithSomethingThatIsNotACode_NeverCallsTheService()
    {
        var service = NewService();

        (await service.ActivateAsync("hello")).Should().Be(ActivationResult.NotACode);

        _handler.Requests.Should().BeEmpty();
        service.IsPro.Should().BeFalse();
    }

    [Fact]
    public async Task Activate_WithACodeThatHasRunOut_NeverCallsTheService()
    {
        _handler.Body = Lifetime;
        var service = NewService();
        var code = Pairing();

        _now = _now.AddMinutes(30);

        (await service.ActivateAsync(code)).Should().Be(ActivationResult.Expired);
        _handler.Requests.Should().BeEmpty();
        service.IsPro.Should().BeFalse();
        service.Code.Should().BeNull();
    }

    [Fact]
    public async Task Activate_WithTheOldKindOfCode_IsRefusedWithoutCallingTheService()
    {
        _handler.Body = Lifetime;
        var service = NewService();

        (await service.ActivateAsync(Code)).Should().Be(ActivationResult.OldCode);

        _handler.Requests.Should().BeEmpty();
        service.IsPro.Should().BeFalse();
    }

    [Fact]
    public async Task AComputerUnlockedInTime_StaysUnlockedLongAfterTheCodeHasRunOut()
    {
        _handler.Body = Lifetime;
        var service = NewService();
        var code = Pairing();
        await service.ActivateAsync(code);

        _now = _now.AddDays(20);
        (await service.RefreshAsync()).Should().Be(LicenseAnswer.Entitled);

        service.IsPro.Should().BeTrue();
        NewService().IsPro.Should().BeTrue();

        // The same code typed again now is refused, and does not disturb what is there.
        (await service.ActivateAsync(code)).Should().Be(ActivationResult.Expired);
        service.IsPro.Should().BeTrue();
    }

    [Fact]
    public async Task Refresh_WithNoLicenceStored_AsksNothing()
    {
        var service = NewService();

        (await service.RefreshAsync()).Should().BeNull();

        _handler.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task Activate_WithACodeThatHasNoPro_KeepsNothing()
    {
        _handler.Status = HttpStatusCode.Created; // RevenueCat's answer for an id it has never seen
        var service = NewService();

        (await service.ActivateAsync(Pairing())).Should().Be(ActivationResult.NoProOnThisCode);

        service.IsPro.Should().BeFalse();
        service.Code.Should().BeNull();
        _store.Content.Should().BeNull();
    }

    [Theory]
    [InlineData(true, HttpStatusCode.OK)]
    [InlineData(false, HttpStatusCode.InternalServerError)]
    [InlineData(false, HttpStatusCode.TooManyRequests)]
    [InlineData(false, HttpStatusCode.Unauthorized)]
    public async Task Activate_WhenTheServiceCannotAnswer_SaysSoAndChangesNothing(bool offline, HttpStatusCode status)
    {
        _handler.Offline = offline;
        _handler.Status = status;
        var service = NewService();

        (await service.ActivateAsync(Pairing())).Should().Be(ActivationResult.CouldNotCheck);
        service.IsPro.Should().BeFalse();
    }

    [Fact]
    public async Task Activate_AWrongCode_DoesNotThrowAwayAWorkingOne()
    {
        _handler.Body = Lifetime;
        var service = NewService();
        await service.ActivateAsync(Pairing());

        _handler.Body = Customer();
        (await service.ActivateAsync(Pairing("SF-AAAA-BBBB-CCCC"))).Should().Be(ActivationResult.NoProOnThisCode);

        service.IsPro.Should().BeTrue();
        service.Code.Should().Be(Code);
    }

    [Fact]
    public async Task Refresh_Offline_KeepsProThroughTheGracePeriod_ThenPausesIt()
    {
        _handler.Body = Lifetime;
        var service = NewService();
        await service.ActivateAsync(Pairing());

        _handler.Offline = true;
        _now = _now.AddDays(29);
        await service.RefreshAsync();
        service.IsPro.Should().BeTrue();

        _now = _now.AddDays(2);
        await service.RefreshAsync();
        service.IsPro.Should().BeFalse();
        service.Code.Should().Be(Code, "the code is kept so Pro comes back by itself");

        // Back online: Pro returns without typing the code again.
        _handler.Offline = false;
        await service.RefreshAsync();
        service.IsPro.Should().BeTrue();
    }

    [Fact]
    public async Task Refresh_WhenTheSubscriptionHasEnded_TakesProAwayButKeepsTheCode()
    {
        _handler.Body = Customer(Subscription("stockandflow.pro.monthly", "2026-12-20T00:00:00Z"));
        var service = NewService();
        await service.ActivateAsync(Pairing());
        service.IsPro.Should().BeTrue();

        _handler.Body = Customer(Subscription("stockandflow.pro.monthly", "2026-12-01T00:00:00Z"));
        var raised = 0;
        service.Changed += (_, _) => raised++;
        await service.RefreshAsync();

        service.IsPro.Should().BeFalse();
        service.HasLapsed.Should().BeTrue();
        service.Code.Should().Be(Code);
        raised.Should().Be(1);

        // Renewed on the phone: the next check brings it back.
        _handler.Body = Customer(Subscription("stockandflow.pro.monthly", "2027-01-20T00:00:00Z"));
        await service.RefreshAsync();
        service.IsPro.Should().BeTrue();
    }

    [Fact]
    public async Task ClockSetBack_DoesNotExtendTheGracePeriod()
    {
        _handler.Body = Lifetime;
        var service = NewService();
        await service.ActivateAsync(Pairing());

        _now = _now.AddDays(-10);

        service.IsPro.Should().BeFalse();
    }

    [Fact]
    public async Task Remove_ForgetsTheCode()
    {
        _handler.Body = Lifetime;
        var service = NewService();
        await service.ActivateAsync(Pairing());

        service.Remove();

        service.IsPro.Should().BeFalse();
        service.Code.Should().BeNull();
        NewService().IsPro.Should().BeFalse();
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"Code\":\"hello\",\"IsPro\":true,\"LastVerifiedUtc\":\"2026-12-09T12:00:00Z\"}")]
    [InlineData("{\"IsPro\":true,\"LastVerifiedUtc\":\"2026-12-09T12:00:00Z\"}")]
    public void DamagedOrHandEditedLicenceFile_IsTreatedAsNoLicence(string content)
    {
        _store.Content = content;

        var service = NewService();

        service.IsPro.Should().BeFalse();
        service.Code.Should().BeNull();
    }
}
