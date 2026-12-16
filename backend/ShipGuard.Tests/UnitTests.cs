using FluentAssertions;
using ShipGuard.Api.Domain;
using ShipGuard.Api.Features.Risk;
using ShipGuard.Api.Infrastructure;
using Xunit;

namespace ShipGuard.Tests;

public class RiskModelTests
{
    private readonly RiskModel _model = new();

    private RiskBand BandOf(double km, double kg, double reliability, int hour, double value, bool weather)
        => RiskModel.BandFor(_model.Score(new RiskFeatures(km, kg, reliability, hour, value, weather).Normalize()).Score);

    [Fact] public void ShortLightReliableShipmentIsAutoRouted() => BandOf(500, 20, 0.92, 14, 800, false).Should().Be(RiskBand.AUTO_ROUTE);
    [Fact] public void MediumRouteWithBadWeatherGoesToReview() => BandOf(1800, 120, 0.85, 14, 6000, true).Should().Be(RiskBand.REVIEW);
    [Fact] public void LongHeavyValuableShipmentIsHeld() => BandOf(3000, 300, 0.75, 14, 20000, true).Should().Be(RiskBand.HOLD);

    [Theory]
    [InlineData(0.00, RiskBand.AUTO_ROUTE)]
    [InlineData(0.29, RiskBand.AUTO_ROUTE)]
    [InlineData(0.30, RiskBand.REVIEW)]
    [InlineData(0.69, RiskBand.REVIEW)]
    [InlineData(0.70, RiskBand.HOLD)]
    [InlineData(1.00, RiskBand.HOLD)]
    public void BandBoundaries(double score, RiskBand expected) => RiskModel.BandFor(score).Should().Be(expected);

    [Fact]
    public void ExplainsTheTopFactors()
    {
        var r = _model.Score(new RiskFeatures(3000, 300, 0.75, 3, 20000, true).Normalize());
        r.Factors.Should().NotBeEmpty().And.HaveCountLessOrEqualTo(3);
        r.Factors.Select(f => f.Name).Should().Contain("Weather / route risk");
    }

    [Fact]
    public void SameInputsGiveTheSameCacheKeyInput()
    {
        var a = new RiskFeatures(503, 20.04, 0.921, 9, 810, false).Normalize();
        var b = new RiskFeatures(497, 20.01, 0.919, 9, 790, false).Normalize();
        a.Canonical().Should().Be(b.Canonical());
    }
}

public class WebhookSignatureTests
{
    private const string Secret = "whsec_test";
    private const string Body = "{\"id\":\"evt_1\",\"type\":\"delivered\"}";

    [Fact] public void AcceptsValid() => WebhookSignature.Verify(Secret, WebhookSignature.Header(Secret, 1_800_000_000, Body), Body, 1_800_000_010, 300).Should().BeTrue();
    [Fact] public void RejectsTamperedPayload() => WebhookSignature.Verify(Secret, WebhookSignature.Header(Secret, 1_800_000_000, Body), Body + " ", 1_800_000_010, 300).Should().BeFalse();
    [Fact] public void RejectsWrongSecret() => WebhookSignature.Verify(Secret, WebhookSignature.Header("other", 1_800_000_000, Body), Body, 1_800_000_010, 300).Should().BeFalse();
    [Fact] public void RejectsOldTimestamp() => WebhookSignature.Verify(Secret, WebhookSignature.Header(Secret, 1_799_999_000, Body), Body, 1_800_000_010, 300).Should().BeFalse();
    [Fact] public void RejectsMissingOrBrokenHeader()
    {
        WebhookSignature.Verify(Secret, null, Body, 1, 300).Should().BeFalse();
        WebhookSignature.Verify(Secret, "garbage", Body, 1, 300).Should().BeFalse();
    }
}
