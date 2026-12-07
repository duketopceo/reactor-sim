using System;
using ReactorSim;
using Xunit;

// View-legibility U6: the reactor status plates read only the snapshot. State word precedence, field formatting and N/M handling.
public class ReactorStatusModelTests
{
    private static PlantSnapshot Snap(Action<PlantSnapshot> edit = null)
    {
        var s = new PlantSnapshot();
        if (edit != null) edit(s);
        return s;
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void NonFinitePowerReadsNotMeasuredAndUnavailable(double power)
    {
        var s = Snap(x => x.Power = power);
        Assert.Equal("N/M", ReactorStatusModel.StateWord(s));
        Assert.Equal(PlantWallMapModel.Status.Unavailable, ReactorStatusModel.WordStatus(s));
    }

    [Fact]
    public void ScramBeatsNonFinitePower()
    {
        Assert.Equal("SCRAM", ReactorStatusModel.StateWord(Snap(x => { x.Scrammed = true; x.Power = double.NaN; })));
    }

    [Fact]
    public void ColdShutdownReadsShutdownWithRodsFullyIn()
    {
        var s = Snap(x => { x.Power = 0; x.BankInsertion = new[] { 1.0, 1.0, 1.0, 1.0 }; x.PrimaryTempC = 60; });
        Assert.Equal("SHUTDOWN", ReactorStatusModel.StateWord(s));
        Assert.Equal("RODS 100%", ReactorStatusModel.RodsField(s));
        Assert.Equal("SHUTDOWN\nPOWER 0%  RODS 100%  COOLANT 60 C", ReactorStatusModel.PlateText(s));
    }

    [Fact]
    public void HalfPowerReadsAtPowerWithAboutFiftyPercent()
    {
        var s = Snap(x => { x.Power = 0.5; x.BankInsertion = new[] { 0.1, 0.1, 0.1, 0.1 }; x.PrimaryTempC = 284.4; });
        Assert.Equal("AT POWER", ReactorStatusModel.StateWord(s));
        Assert.Equal("AT POWER\nPOWER 50%  RODS 10%  COOLANT 284 C", ReactorStatusModel.PlateText(s));
    }

    [Fact]
    public void ScramReadsScramRegardlessOfPowerOrCriticality()
    {
        Assert.Equal("SCRAM", ReactorStatusModel.StateWord(Snap(x => { x.Scrammed = true; x.Power = 1.0; x.IsCritical = true; })));
        Assert.Equal("SCRAM", ReactorStatusModel.StateWord(Snap(x => { x.Scrammed = true; x.Power = 0; })));
    }

    [Fact]
    public void PowerThresholdIsInclusiveAtTwoPercent()
    {
        Assert.Equal("AT POWER", ReactorStatusModel.StateWord(Snap(x => x.Power = ReactorStatusModel.AtPowerThreshold)));
        Assert.Equal("AT POWER", ReactorStatusModel.StateWord(Snap(x => x.Power = 0.02)));
        Assert.Equal("SHUTDOWN", ReactorStatusModel.StateWord(Snap(x => x.Power = 0.0199)));
    }

    [Fact]
    public void CriticalBelowThresholdReadsCritical()
    {
        Assert.Equal("CRITICAL", ReactorStatusModel.StateWord(Snap(x => { x.Power = 0.001; x.IsCritical = true; })));
        Assert.Equal("AT POWER", ReactorStatusModel.StateWord(Snap(x => { x.Power = 0.5; x.IsCritical = true; })));
    }

    [Fact]
    public void NonFiniteFieldsReadNotMeasured()
    {
        var s = Snap(x => { x.Power = 0.5; x.BankInsertion = new[] { 0.1, 0.1, 0.1, 0.1 }; x.PrimaryTempC = double.NaN; });
        Assert.Equal("COOLANT N/M", ReactorStatusModel.CoolantField(s));
        Assert.Equal("AT POWER\nPOWER 50%  RODS 10%  COOLANT N/M", ReactorStatusModel.PlateText(s));
        Assert.Equal("POWER N/M", ReactorStatusModel.PowerField(Snap(x => x.Power = double.PositiveInfinity)));
    }

    [Fact]
    public void ShortNullOrNonFiniteRodArraysReadNotMeasured()
    {
        Assert.Equal("RODS N/M", ReactorStatusModel.RodsField(Snap(x => x.BankInsertion = new[] { 1.0, 1.0 })));
        Assert.Equal("RODS N/M", ReactorStatusModel.RodsField(Snap(x => x.BankInsertion = null)));
        Assert.Equal("RODS N/M", ReactorStatusModel.RodsField(Snap(x => x.BankInsertion = new[] { 1.0, double.NaN, 1.0, 1.0 })));
    }

    [Fact]
    public void MissingSnapshotReadsNotMeasuredEverywhere()
    {
        Assert.Equal("N/M\nPOWER N/M  RODS N/M  COOLANT N/M", ReactorStatusModel.PlateText(null));
        Assert.Equal(PlantWallMapModel.Status.Unavailable, ReactorStatusModel.WordStatus(null));
    }

    [Fact]
    public void EachWordMapsToItsOwnStatusAndTextIsAscii()
    {
        Assert.Equal(PlantWallMapModel.Status.Alarm, ReactorStatusModel.WordStatus(Snap(x => x.Scrammed = true)));
        Assert.Equal(PlantWallMapModel.Status.Normal, ReactorStatusModel.WordStatus(Snap(x => x.Power = 0.5)));
        Assert.Equal(PlantWallMapModel.Status.Warning, ReactorStatusModel.WordStatus(Snap(x => { x.Power = 0.001; x.IsCritical = true; })));
        Assert.Equal(PlantWallMapModel.Status.Unavailable, ReactorStatusModel.WordStatus(Snap()));
        foreach (char c in ReactorStatusModel.PlateText(Snap(x => x.Power = 0.5))) Assert.True(c < 128);
    }
}
