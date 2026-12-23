using LaunchDeck.Shared;
using Xunit;

namespace LaunchDeck.Tests;

public class WidgetOpacityTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(0.2, 51)]
    [InlineData(0.8, 204)]
    [InlineData(1, 255)]
    [InlineData(20, 51)]
    [InlineData(80, 204)]
    [InlineData(100, 255)]
    public void ToAlpha_AcceptsFractionsAndPercentages(double requestedOpacity, byte expected)
    {
        Assert.Equal(expected, WidgetOpacity.ToAlpha(requestedOpacity));
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(150, 255)]
    public void ToAlpha_OutOfRange_IsClamped(double requestedOpacity, byte expected)
    {
        Assert.Equal(expected, WidgetOpacity.ToAlpha(requestedOpacity));
    }
}
