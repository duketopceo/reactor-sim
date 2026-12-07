using System.Collections.Generic;
using Xunit;

public class AudioCategoryTests
{
    [Fact]
    public void AbsentStoredValuesGiveFullUnmutedDefaults()
    {
        var c = AudioCategories.FromStore(key => null);
        foreach (AudioGroup g in AudioGroups.All)
        {
            Assert.Equal(1f, c.Level(g));
            Assert.False(c.Muted(g));
            Assert.Equal(1f, c.Gain(g));
            Assert.Equal(0f, c.Decibels(g));
        }
    }

    [Fact]
    public void DefaultStructAndNullStoreReadAsDefaults()
    {
        Assert.Equal(1f, default(AudioCategories).Level(AudioGroup.Plant));
        Assert.False(default(AudioCategories).Muted(AudioGroup.Alarms));
        Assert.Equal(1f, AudioCategories.FromStore(null).Level(AudioGroup.Voice));
    }

    [Theory]
    [InlineData(-0.5f, 0f)]
    [InlineData(0f, 0f)]
    [InlineData(0.4f, 0.4f)]
    [InlineData(1f, 1f)]
    [InlineData(7f, 1f)]
    [InlineData(float.PositiveInfinity, 1f)]
    [InlineData(float.NegativeInfinity, 0f)]
    [InlineData(float.NaN, 1f)]
    public void StoredValuesClampToUnitRange(float stored, float expected)
    {
        var c = AudioCategories.FromStore(key => key.Contains("volume") ? stored : (float?)null);
        foreach (AudioGroup g in AudioGroups.All) Assert.Equal(expected, c.Level(g));
    }

    [Fact]
    public void DecibelMappingIsSilentAtZeroZeroDbAtOneAndMonotonic()
    {
        Assert.Equal(AudioCategories.SilenceDb, AudioCategories.ToDecibels(0f));
        Assert.Equal(0f, AudioCategories.ToDecibels(1f));
        Assert.Equal(0f, AudioCategories.ToDecibels(float.NaN));
        float previous = AudioCategories.ToDecibels(0f);
        for (int i = 1; i <= 1000; i++)
        {
            float db = AudioCategories.ToDecibels(i / 1000f);
            Assert.True(db >= previous, "not monotonic at " + i);
            Assert.True(db <= 0f && db >= AudioCategories.SilenceDb);
            previous = db;
        }
        Assert.True(AudioCategories.ToDecibels(0.5f) < AudioCategories.ToDecibels(0.9f));
        Assert.True(AudioCategories.ToDecibels(0.01f) > AudioCategories.SilenceDb);
        Assert.Equal(-6.02f, AudioCategories.ToDecibels(0.5f), 1);
    }

    [Fact]
    public void LoweringAlarmsToZeroSilencesAlarmsOnly()
    {
        var c = AudioCategories.Defaults.WithLevel(AudioGroup.Alarms, 0f);
        Assert.Equal(AudioCategories.SilenceDb, c.Decibels(AudioGroup.Alarms));
        Assert.Equal(0f, c.Decibels(AudioGroup.Plant));
        Assert.Equal(0f, c.Decibels(AudioGroup.Voice));
        Assert.Equal(0f, c.Decibels(AudioGroup.Ambience));
        Assert.Equal(0f, c.Decibels(AudioGroup.Master));
    }

    [Theory]
    [InlineData(AudioGroup.Master)]
    [InlineData(AudioGroup.Plant)]
    [InlineData(AudioGroup.Alarms)]
    [InlineData(AudioGroup.Ambience)]
    [InlineData(AudioGroup.Voice)]
    public void MutingAGroupSilencesOnlyThatGroupAndKeepsItsSlider(AudioGroup muted)
    {
        var c = AudioCategories.Defaults.WithLevel(muted, 0.6f).WithMuted(muted, true);
        foreach (AudioGroup g in AudioGroups.All)
        {
            if (g == muted)
            {
                Assert.Equal(AudioCategories.SilenceDb, c.Decibels(g));
                Assert.Equal(0f, c.Gain(g));
                Assert.Equal(0.6f, c.Level(g));
            }
            else
            {
                Assert.Equal(0f, c.Decibels(g));
                Assert.Equal(1f, c.Gain(g));
            }
        }
        Assert.Equal(AudioCategories.ToDecibels(0.6f), c.WithMuted(muted, false).Decibels(muted));
    }

    [Fact]
    public void LevelsAndMutesSurviveARestartThroughTheStore()
    {
        var store = new Dictionary<string, float>();
        var c = AudioCategories.Defaults
            .WithLevel(AudioGroup.Master, 0.8f).WithLevel(AudioGroup.Ambience, 0.25f).WithMuted(AudioGroup.Alarms, true)
            .WithMuted(AudioGroup.Plant, true).WithMuted(AudioGroup.Plant, false);
        c.ToStore((k, v) => store[k] = v);

        var restored = AudioCategories.FromStore(k => store.ContainsKey(k) ? store[k] : (float?)null);
        foreach (AudioGroup g in AudioGroups.All)
        {
            Assert.Equal(c.Level(g), restored.Level(g));
            Assert.Equal(c.Muted(g), restored.Muted(g));
        }
        Assert.True(restored.Muted(AudioGroup.Alarms));
        Assert.False(restored.Muted(AudioGroup.Plant));
        Assert.Equal(0.25f, restored.Level(AudioGroup.Ambience));
    }

    [Fact]
    public void PartialStoreFillsTheRestWithDefaults()
    {
        var restored = AudioCategories.FromStore(k => k == AudioGroups.VolumeKey(AudioGroup.Voice) ? 0.3f : (float?)null);
        Assert.Equal(0.3f, restored.Level(AudioGroup.Voice));
        Assert.Equal(1f, restored.Level(AudioGroup.Plant));
        Assert.False(restored.Muted(AudioGroup.Voice));
    }

    [Fact]
    public void EachGroupHasItsOwnMixerNameParameterAndKeys()
    {
        var names = new HashSet<string>();
        var parameters = new HashSet<string>();
        var keys = new HashSet<string>();
        foreach (AudioGroup g in AudioGroups.All)
        {
            Assert.True(names.Add(AudioGroups.Name(g)));
            Assert.True(parameters.Add(AudioGroups.ExposedParameter(g)));
            Assert.True(keys.Add(AudioGroups.VolumeKey(g)));
            Assert.True(keys.Add(AudioGroups.MuteKey(g)));
        }
        Assert.Equal("Master", AudioGroups.MixerPath(AudioGroup.Master));
        Assert.Equal("Master/Ambience", AudioGroups.MixerPath(AudioGroup.Ambience));
        Assert.Equal("AmbienceVolume", AudioGroups.ExposedParameter(AudioGroup.Ambience));
    }

    [Fact]
    public void MasterLevelIsNotFoldedIntoTheOtherGroups()
    {
        var c = AudioCategories.Defaults.WithLevel(AudioGroup.Master, 0.2f);
        Assert.Equal(AudioCategories.ToDecibels(0.2f), c.Decibels(AudioGroup.Master));
        Assert.Equal(0f, c.Decibels(AudioGroup.Plant));
        Assert.Equal(1f, c.Level(AudioGroup.Plant));
    }
}
