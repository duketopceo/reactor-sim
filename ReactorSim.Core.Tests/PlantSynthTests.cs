using System;
using System.Collections.Generic;
using Xunit;

public class PlantSynthTests
{
    public static IEnumerable<object[]> Keys()
    {
        foreach (string k in PlantSynth.All) yield return new object[] { k };
    }

    [Theory]
    [MemberData(nameof(Keys))]
    public void EveryClipIsFiniteInRangeAndNotSilent(string key)
    {
        float[] d = PlantSynth.Get(key);
        Assert.NotNull(d);
        Assert.True(d.Length > PlantSynth.Rate / 100, key + " is too short");
        double sum = 0;
        for (int i = 0; i < d.Length; i++)
        {
            Assert.False(float.IsNaN(d[i]) || float.IsInfinity(d[i]), key + " has a bad sample at " + i);
            Assert.InRange(d[i], -1f, 1f);
            sum += d[i] * (double)d[i];
        }
        Assert.True(Math.Sqrt(sum / d.Length) > 0.01, key + " is silent");
    }

    [Theory]
    [MemberData(nameof(Keys))]
    public void LoopsRepeatWithoutAJumpAtTheSeam(string key)
    {
        if (!PlantSynth.IsLoop(key)) return;
        float[] d = PlantSynth.Get(key);
        // The step across the loop point must be no bigger than the clip's own largest ordinary step: 1.5 times the 99th-percentile
        // adjacent-sample step. A seam that clicks is a step well outside what the waveform does everywhere else.
        double seam = Math.Abs(d[0] - d[d.Length - 1]);
        var steps = new double[d.Length - 1];
        for (int i = 1; i < d.Length; i++) steps[i - 1] = Math.Abs(d[i] - d[i - 1]);
        Array.Sort(steps);
        double p99 = steps[(int)(steps.Length * 0.99)];
        Assert.True(seam <= 1.5 * p99, key + " seam step " + seam + " exceeds 1.5 x p99 step " + p99);
    }

    [Fact]
    public void ClipsAreBuiltOnceAndShared()
    {
        float[] a = PlantSynth.Get(PlantSynth.Keys.RodClunk);
        for (int i = 0; i < 200; i++) Assert.Same(a, PlantSynth.Get(PlantSynth.Keys.RodClunk));   // 200 rod moves
        Assert.Equal(1, PlantSynth.BuildCount(PlantSynth.Keys.RodClunk));
        foreach (string k in PlantSynth.All)
        {
            PlantSynth.Get(k);
            PlantSynth.Get(k);
            Assert.Equal(1, PlantSynth.BuildCount(k));
        }
    }

    [Fact]
    public void UnknownKeyThrowsAndBuildsNothing()
    {
        Assert.Throws<ArgumentException>(() => PlantSynth.Get("no_such_sound"));
        Assert.Equal(0, PlantSynth.BuildCount("no_such_sound"));
        Assert.False(PlantSynth.IsLoop("no_such_sound"));
    }

    [Fact]
    public void OneShotsAreMarkedAndLoopsAreLongEnough()
    {
        Assert.False(PlantSynth.IsLoop(PlantSynth.Keys.RodClunk));
        Assert.False(PlantSynth.IsLoop(PlantSynth.Keys.RodDrop));
        Assert.False(PlantSynth.IsLoop(PlantSynth.Keys.Chime));
        Assert.True(PlantSynth.IsLoop(PlantSynth.Keys.Turbine));
        Assert.True(PlantSynth.IsLoop(PlantSynth.Keys.Klaxon));
        Assert.True(PlantSynth.Get(PlantSynth.Keys.Hvac).Length >= PlantSynth.Rate * 4);
        Assert.True(PlantSynth.Get(PlantSynth.Keys.RodDrop).Length > PlantSynth.Get(PlantSynth.Keys.RodClunk).Length * 4);
    }

    [Fact]
    public void TurbineClipCarriesBrightWhineEnergy()
    {
        float[] d = PlantSynth.Get(PlantSynth.Keys.Turbine);
        // First difference emphasises high frequencies. A pure 110 Hz hum scores about 0.03 on this ratio; the whine lifts it past 0.08.
        double diff = 0, level = 0;
        for (int i = 1; i < d.Length; i++) { diff += Math.Abs(d[i] - d[i - 1]); level += Math.Abs(d[i]); }
        Assert.True(diff / level > 0.08, "turbine clip is too dull to carry a whine: " + diff / level);
    }
}
