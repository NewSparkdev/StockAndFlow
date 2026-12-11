using System.Text.RegularExpressions;
using FluentAssertions;
using StockAndFlow.Services;

namespace StockAndFlow.Tests.Unit.Services;

public class PairingCodeTests
{
    // Made up for the tests; not a licence anyone holds.
    private const string Licence = "SF-K7Q2-M9X4-PDW3";

    private static readonly DateTime Made = new(2026, 12, 10, 9, 2, 30, DateTimeKind.Utc);

    private static PairingStatus StatusAfter(TimeSpan wait) =>
        PairingCode.Read(PairingCode.Create(Licence, Made), Made + wait).Status;

    [Fact]
    public void Create_MakesACodeOfFourGroups_ThatReadsBackToTheLicence()
    {
        var code = PairingCode.Create(Licence, Made);

        code.Should().MatchRegex("^SF(-[A-HJ-NP-Z2-9]{4}){4}$");
        var read = PairingCode.Read(code, Made);
        read.Status.Should().Be(PairingStatus.Valid);
        read.LicenceId.Should().Be(Licence);
    }

    [Fact]
    public void Create_EveryLicenceAndEveryMoment_ReadsBack()
    {
        for (var i = 0; i < 300; i++)
        {
            var licence = SyncCode.Generate();
            var when = Made.AddMinutes(i * 7919);

            var read = PairingCode.Read(PairingCode.Create(licence, when), when);

            read.Status.Should().Be(PairingStatus.Valid);
            read.LicenceId.Should().Be(licence);
        }
    }

    [Fact]
    public void Create_DoesNotShowTheLicence_AndChangesOverTime()
    {
        var first = PairingCode.Create(Licence, Made);
        var later = PairingCode.Create(Licence, Made.AddMinutes(5));

        later.Should().NotBe(first);
        foreach (var code in new[] { first, later })
        {
            code.Should().NotContain("K7Q2");
            code.Should().NotContain("M9X4");
            code.Should().NotContain("PDW3");
        }

        // The two codes share almost nothing, so one cannot be turned into the other by hand.
        var same = first.Zip(later).Skip(3).Count(pair => pair.First == pair.Second && pair.First != '-');
        same.Should().BeLessThan(8);
    }

    [Fact]
    public void Create_IsTheSameOnEveryDevice()
    {
        // Phone and computer must agree for good: this pins the format and the key.
        PairingCode.Create(Licence, Made).Should().Be(KnownCode);
    }

    // For the made-up licence above at a moment already past, so it unlocks nothing.
    private const string KnownCode = "SF-SR2F-U4QC-4JD3-MPPT";

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(14)]
    [InlineData(15)]
    public void Read_WithinTheLifetime_IsValid(int minutes)
    {
        StatusAfter(TimeSpan.FromMinutes(minutes)).Should().Be(PairingStatus.Valid);
    }

    [Theory]
    [InlineData(25)]
    [InlineData(60)]
    [InlineData(60 * 24)]
    [InlineData(60 * 24 * 30)]
    [InlineData(60 * 24 * 365)]
    public void Read_AfterTheLifetime_IsExpired(int minutes)
    {
        StatusAfter(TimeSpan.FromMinutes(minutes)).Should().Be(PairingStatus.Expired);
    }

    [Fact]
    public void Read_NeverLastsMuchLongerThanItSays()
    {
        // Whenever in a five-minute step the code is made, it is dead 25 minutes later.
        for (var second = 0; second < 600; second += 7)
        {
            var made = Made.AddSeconds(second);
            var code = PairingCode.Create(Licence, made);

            PairingCode.Read(code, made + PairingCode.Lifetime).Status.Should().Be(PairingStatus.Valid);
            PairingCode.Read(code, made.AddMinutes(25)).Status.Should().Be(PairingStatus.Expired);
        }
    }

    [Fact]
    public void Read_OnADeviceWhoseClockIsALittleSlow_IsStillValid()
    {
        StatusAfter(TimeSpan.FromMinutes(-5)).Should().Be(PairingStatus.Valid);
        StatusAfter(TimeSpan.FromMinutes(-30)).Should().Be(PairingStatus.Expired);
    }

    [Fact]
    public void Read_AcceptsACodeHoweverItWasTyped()
    {
        var code = PairingCode.Create(Licence, Made);
        var bare = code.Substring(3).Replace("-", string.Empty);

        foreach (var typed in new[]
                 {
                     code.ToLowerInvariant(), "  " + code.Replace('-', ' ') + " ", code.Replace("-", string.Empty),
                     bare, bare.ToLowerInvariant(), code.Replace('-', '–')
                 })
        {
            var read = PairingCode.Read(typed, Made);
            read.Status.Should().Be(PairingStatus.Valid, "typed as '{0}'", typed);
            read.LicenceId.Should().Be(Licence);
        }
    }

    [Theory]
    [InlineData("SF-K7Q2-M9X4-PDW3")]
    [InlineData("sf k7q2 m9x4 pdw3")]
    [InlineData("K7Q2M9X4PDW3")]
    public void Read_TheOldKindOfCode_IsToldApart(string typed)
    {
        var read = PairingCode.Read(typed, Made);

        read.Status.Should().Be(PairingStatus.OldCode);
        read.LicenceId.Should().BeNull();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("hello")]
    [InlineData("SF-K7Q2-M9X4")]
    [InlineData("SF-K7Q2-M9X4-PDW3-AAA")]
    [InlineData("SF-K7Q2-M9X4-PDW3-AAAA-BBBB")]
    [InlineData("SF-K7Q2-M9X4-PDW3-AAA0")] // zero is not in the alphabet
    [InlineData("SF-K7Q2-M9X4-PD/3-AAAA")]
    [InlineData("../../v1/receipts")]
    public void Read_RejectsWhatCannotBeACode(string? typed)
    {
        var read = PairingCode.Read(typed, Made);

        read.Status.Should().Be(PairingStatus.NotACode);
        read.LicenceId.Should().BeNull();
    }

    [Fact]
    public void Read_ACodeWithOneLetterChanged_NeverUnlocksAnything()
    {
        var code = PairingCode.Create(Licence, Made);
        var valid = 0;

        for (var position = 3; position < code.Length; position++)
        {
            if (code[position] == '-')
                continue;
            foreach (var letter in SyncCode.Alphabet)
            {
                if (letter == code[position])
                    continue;
                var changed = code.Substring(0, position) + letter + code.Substring(position + 1);
                var read = PairingCode.Read(changed, Made);
                read.LicenceId.Should().NotBe(Licence);
                if (read.Status == PairingStatus.Valid)
                    valid++;
            }
        }

        // A changed letter scrambles the time too, so it reads as run out.
        valid.Should().Be(0);
    }

    [Fact]
    public void Create_RefusesSomethingThatIsNotALicence()
    {
        var act = () => PairingCode.Create("hello", Made);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void TheWrittenLifetime_IsFifteenMinutes()
    {
        // The screens say "15 minutes" in words in two places; keep them honest.
        PairingCode.Lifetime.Should().Be(TimeSpan.FromMinutes(15));
        Regex.IsMatch(PairingCode.Create(Licence, DateTime.UtcNow), "^SF").Should().BeTrue();
    }
}
