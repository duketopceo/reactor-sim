using System;
using System.Linq;
using ReactorSim;
using Xunit;

public class OfflineSoundscapeTests
{
    private static readonly AudioAnchor Rod = PlantAudioModel.RodDriveAnchor;

    private static Func<PlantVoiceDef, AudioAnchor> Place = v => v.Anchor;

    [Fact]
    public void ScramScenarioFiresChimeRodDropAndKlaxonOncePerScram()
    {
        var sc = OfflineSoundscape.ScramAfterPower(20f, 1f, 8f, Rod);
        Assert.Single(sc.Shots, s => s.ClipKey == PlantSynth.Keys.Chime);
        Assert.Single(sc.Shots, s => s.ClipKey == PlantSynth.Keys.RodDrop);
        Assert.All(sc.Shots, s => Assert.InRange(s.Time, 0.9f, 1.1f));
        Assert.Single(sc.KlaxonSpans);
        Assert.InRange(sc.KlaxonSpans[0][0], 0.9f, 1.1f);
        Assert.InRange(sc.KlaxonSpans[0][1], 7.9f, 8.1f);
    }

    [Fact]
    public void SteadyScenarioPlaysNoOneShotsAndNoKlaxon()
    {
        var sc = OfflineSoundscape.SteadyPower(5f);
        Assert.Empty(sc.Shots);
        Assert.Empty(sc.KlaxonSpans);
    }

    [Fact]
    public void RenderIsFiniteBoundedAndLouderNearTheTurbine()
    {
        var sc = OfflineSoundscape.SteadyPower(4f);
        AudioAnchor turbine = PlantAudioModel.TurbineAnchor;
        var near = new AudioAnchor(turbine.X + 1.5f, 1.6f, turbine.Z);
        var far = PlantAudioModel.ControlRoomVentAnchor;
        float[] heardNear = OfflineSoundscape.Render(sc, near, Place);
        float[] heardFar = OfflineSoundscape.Render(sc, far, Place);
        Assert.Equal(4 * PlantSynth.Rate, heardNear.Length);
        foreach (float s in heardNear) { Assert.False(float.IsNaN(s) || float.IsInfinity(s)); Assert.InRange(s, -1f, 1f); }
        int from = 2 * PlantSynth.Rate, count = PlantSynth.Rate;
        Assert.True(OfflineSoundscape.Rms(heardNear, from, count) > OfflineSoundscape.Rms(heardFar, from, count));
        Assert.True(OfflineSoundscape.Rms(heardFar, from, count) > 0.0005);       // the plant is still faintly audible from the desk
    }

    [Fact]
    public void ScramRenderIsLoudAtTheKlaxonAndQuietsOnceAcknowledgedAndCoastedDown()
    {
        var sc = OfflineSoundscape.ScramAfterPower(20f, 1f, 8f, Rod);
        AudioAnchor listener = PlantAudioModel.FeedPumpAnchor(1);
        float[] mix = OfflineSoundscape.Render(sc, listener, Place);
        int rate = PlantSynth.Rate;
        double atKlaxon = OfflineSoundscape.Rms(mix, 3 * rate, rate);
        double afterAck = OfflineSoundscape.Rms(mix, 16 * rate, rate);
        Assert.True(atKlaxon > afterAck);
        Assert.True(OfflineSoundscape.Rms(mix, (int)(1.0 * rate), rate / 2) > OfflineSoundscape.Rms(mix, 0, rate / 2));   // rod drop and chime stand out
    }

    [Fact]
    public void RenderTwiceGivesIdenticalSamples()
    {
        var sc = OfflineSoundscape.SteadyPower(1f);
        var a = OfflineSoundscape.Render(sc, PlantAudioModel.TurbineAnchor, Place);
        var b = OfflineSoundscape.Render(sc, PlantAudioModel.TurbineAnchor, Place);
        Assert.Equal(a, b);
    }
}
