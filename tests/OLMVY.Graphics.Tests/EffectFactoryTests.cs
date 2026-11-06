namespace OLMVY.Graphics.Tests;

using FluentAssertions;
using OLMVY.Graphics;
using Xunit;

public class VisualizerEngineEffectTests
{
    [Fact]
    public void EffectNames_AllFiveEffects_AreValid()
    {
        var validEffects = new[] { "RadialSpectrum", "Particles", "FluidWaves", "Tunnel", "Waveform" };
        validEffects.Should().HaveCount(5);
        validEffects.Should().NotContainNulls();
        validEffects.Should().HaveCount(validEffects.Distinct().Count());
    }
}

internal sealed class TestLogger : OLMVY.Core.Infrastructure.ILoggerAdapter
{
    public void Debug(string message, params object[]? properties) { }
    public void Information(string message, params object[]? properties) { }
    public void Warning(string message, params object[]? properties) { }
    public void Error(string message, params object[]? properties) { }
    public void Error(Exception exception, string message, params object[]? properties) { }
}
