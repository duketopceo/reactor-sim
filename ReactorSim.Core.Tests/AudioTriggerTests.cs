using ReactorSim;
using ReactorSim.Instruments;
using Xunit;

public class AudioTriggerTests
{
    private static bool Pass(ChimeRule rule, AlarmTracker t) { return rule.Update(t.Seeded, t.RaisedCount); }

    [Fact]
    public void ChimeFiresOnANewUnacknowledgedAlarmOnly()
    {
        var tracker = new AlarmTracker();
        var chime = new ChimeRule();
        var raised = new System.Collections.Generic.HashSet<string>();
        var names = new[] { "a", "b" };
        System.Func<string, bool> isRaised = n => raised.Contains(n);
        int ack = 0;

        tracker.Update(names, isRaised, ack);
        Assert.False(Pass(chime, tracker));                    // first look only learns the state

        raised.Add("a");
        tracker.Update(names, isRaised, ack);
        Assert.True(Pass(chime, tracker));                     // new alarm
        tracker.Update(names, isRaised, ack);
        Assert.False(Pass(chime, tracker));                    // still raised, still flashing: no repeat
        ack++;
        tracker.Update(names, isRaised, ack);
        Assert.False(Pass(chime, tracker));                    // acknowledge: silent
        tracker.Update(names, isRaised, ack);
        Assert.False(Pass(chime, tracker));                    // acknowledged and held: silent

        raised.Add("b");
        tracker.Update(names, isRaised, ack);
        Assert.True(Pass(chime, tracker));                     // a second, new alarm chimes again

        raised.Clear();
        tracker.Update(names, isRaised, ack);
        Assert.False(Pass(chime, tracker));                    // clearing is silent

        raised.Add("a");
        tracker.Update(names, isRaised, ack);
        Assert.True(Pass(chime, tracker));                     // raised again after a clear
    }

    [Fact]
    public void ChimeIgnoresAlarmsAlreadyShowingWhenFirstSeen()
    {
        var tracker = new AlarmTracker();
        var chime = new ChimeRule();
        Assert.False(chime.Update(tracker.Seeded, tracker.RaisedCount));   // tracker not run yet
        tracker.Update(new[] { "a" }, n => true, 0);
        Assert.False(Pass(chime, tracker));
        tracker.Update(new[] { "a" }, n => true, 0);
        Assert.False(Pass(chime, tracker));
    }

    [Fact]
    public void ChimeCatchesTwoRaisesBetweenReadsOnce()
    {
        var tracker = new AlarmTracker();
        var chime = new ChimeRule();
        var names = new[] { "a", "b" };
        tracker.Update(names, n => false, 0);
        Assert.False(Pass(chime, tracker));
        tracker.Update(names, n => true, 0);                   // both rise before the rule reads
        Assert.True(Pass(chime, tracker));
        Assert.False(Pass(chime, tracker));
    }

    [Fact]
    public void ScramEdgeFiresOncePerScram()
    {
        var edge = new ScramEdgeRule();
        Assert.False(edge.Update(false));
        Assert.True(edge.Update(true));
        for (int i = 0; i < 50; i++) Assert.False(edge.Update(true));   // held scram: no repeat
        Assert.False(edge.Update(false));                                // reset: silent
        Assert.False(edge.Update(false));
        Assert.True(edge.Update(true));                                  // the next scram fires again
    }

    [Fact]
    public void ScramEdgeIgnoresAPlantAlreadyScrammedWhenFirstSeen()
    {
        var edge = new ScramEdgeRule();
        Assert.False(edge.Update(true));
        Assert.False(edge.Update(true));
        Assert.False(edge.Update(false));
        Assert.True(edge.Update(true));
    }

    [Fact]
    public void KlaxonSoundsOnTheScramRisingEdgeAndNotAgainWhileItHolds()
    {
        var horn = new HornRule();
        var s = new PlantSnapshot();
        Assert.False(horn.Update(s));
        s.Scrammed = true;
        Assert.True(horn.Update(s));                           // rising edge
        Assert.True(horn.Update(s));                           // sounds until acknowledged
        s.AlarmAckSeq = 1;
        Assert.False(horn.Update(s));                          // acknowledged
        for (int i = 0; i < 20; i++) Assert.False(horn.Update(s));   // SCRAM still held: stays quiet
        s.Scrammed = false;
        Assert.False(horn.Update(s));
        s.Scrammed = true;
        Assert.True(horn.Update(s));                           // a new SCRAM sounds it again
    }

    [Fact]
    public void KlaxonIsSilentForANullSnapshotAndForNormalOperation()
    {
        var horn = new HornRule();
        Assert.False(horn.Update(null));
        Assert.False(horn.Update(new PlantSnapshot { Power = 1.0, PrimaryPressureBar = 150 }));
    }

    [Fact]
    public void KlaxonSoundsAgainForANewConditionDuringAnAcknowledgedScram()
    {
        var horn = new HornRule();
        var s = new PlantSnapshot { Scrammed = true };
        Assert.True(horn.Update(s));
        s.AlarmAckSeq = 1;
        Assert.False(horn.Update(s));
        s.PrimaryPressureBar = 170;                            // high pressure is a new horn condition
        Assert.True(horn.Update(s));
    }
}
