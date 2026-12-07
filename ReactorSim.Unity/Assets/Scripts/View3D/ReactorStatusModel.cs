using System;
using ReactorSim;

// Pure reactor status model for the observer plates (no UnityEngine); linked into ReactorSim.Core.Tests. The window plate and the hall-deck
// plate show one state word and three fields from the same snapshot. Precedence: SCRAM, then AT POWER at or above the power threshold,
// then CRITICAL, else SHUTDOWN. Unavailable values read N/M through PlantWallMapModel.Reading, never a healthy-looking zero.
public static class ReactorStatusModel
{
    public const string Scram = "SCRAM";
    public const string AtPower = "AT POWER";
    public const string Critical = "CRITICAL";
    public const string Shutdown = "SHUTDOWN";
    public const string NotMeasured = "N/M";

    /// <summary>Power fraction (1 = rated) at or above which the plant reads AT POWER: 2 percent.</summary>
    public const double AtPowerThreshold = 0.02;

    public static string StateWord(PlantSnapshot s)
    {
        if (s == null) return NotMeasured;
        if (s.Scrammed) return Scram;
        if (double.IsNaN(s.Power) || double.IsInfinity(s.Power)) return NotMeasured;
        if (s.Power >= AtPowerThreshold) return AtPower;
        if (s.IsCritical) return Critical;
        return Shutdown;
    }

    /// <summary>Lamp status behind the word, so the theme colour is chosen in one place: SCRAM alarm, AT POWER normal, CRITICAL caution, SHUTDOWN and N/M dim.</summary>
    public static PlantWallMapModel.Status WordStatus(PlantSnapshot s)
    {
        switch (StateWord(s))
        {
            case Scram: return PlantWallMapModel.Status.Alarm;
            case AtPower: return PlantWallMapModel.Status.Normal;
            case Critical: return PlantWallMapModel.Status.Warning;
            default: return PlantWallMapModel.Status.Unavailable;
        }
    }

    public static string PowerField(PlantSnapshot s)
    {
        return "POWER " + Value(s == null ? double.NaN : s.Power * 100.0, "%");
    }

    /// <summary>Mean control-rod insertion over all four banks (inserted = 100%); N/M when the array is missing, short or has a non-finite entry.</summary>
    public static string RodsField(PlantSnapshot s)
    {
        return "RODS " + Value(MeanInsertionPercent(s), "%");
    }

    public static string CoolantField(PlantSnapshot s)
    {
        return "COOLANT " + Value(s == null ? double.NaN : s.PrimaryTempC, " C");
    }

    /// <summary>Two lines: the state word, then the three fields.</summary>
    public static string PlateText(PlantSnapshot s)
    {
        return StateWord(s) + "\n" + PowerField(s) + "  " + RodsField(s) + "  " + CoolantField(s);
    }

    private static double MeanInsertionPercent(PlantSnapshot s)
    {
        if (s == null || s.BankInsertion == null || s.BankInsertion.Length < 4) return double.NaN;
        double sum = 0;
        for (int i = 0; i < 4; i++) sum += s.BankInsertion[i];
        return sum / 4.0 * 100.0;
    }

    private static string Value(double v, string suffix)
    {
        string r = PlantWallMapModel.Reading(Math.Round(v) + 0.0, "", 0);
        if (r == NotMeasured) return r;
        return r.TrimEnd() + suffix;
    }
}
