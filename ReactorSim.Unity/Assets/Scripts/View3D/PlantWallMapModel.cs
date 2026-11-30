using System;
using System.Globalization;
using ReactorSim;
using ReactorSim.Instruments;

// Read-only state for the planned whole-plant wall. Missing data is never shown as healthy.
public static class PlantWallMapModel
{
    public enum Status { Unavailable, Offline, Normal, Warning, Alarm }

    public static string Reading(double value, string unit, int decimals = 1)
    {
        if (double.IsNaN(value) || double.IsInfinity(value)) return "N/M";
        return value.ToString("F" + decimals, CultureInfo.InvariantCulture) + " " + unit;
    }

    public static string Summary(PlantSnapshot s, LampContext context)
    {
        if (s == null) return "PLANT DATA UNAVAILABLE";
        int alarms = 0;
        foreach (string name in LampPredicates.AlarmNames)
            if (LampPredicates.Evaluate(name, s, context)) alarms++;
        return (string.IsNullOrEmpty(s.Mode) ? "N/M" : s.Mode.ToUpperInvariant()) + "   ALARMS " + alarms + "   " + (s.Scrammed ? "SCRAM" : "NO SCRAM") + "\n" +
            "POWER " + Reading(s.Power * 100, "%") + "   FUEL " + Reading(s.FuelTempC, "C") +
            "   PRIMARY " + Reading(s.PrimaryPressureBar, "bar") + "   SG " + Reading(s.SecondaryPressureBar, "bar") + "\n" +
            "PRIMARY FLOW " + Reading(s.PrimaryFlowFrac * 100, "%") + "   TURBINE " + Reading(s.TurbineRpm, "rpm", 0) +
            "   GRID " + Reading(s.GridFrequencyHz, "Hz") + "   COND " + Reading(s.CondenserPressureBar, "bar", 2) + "\n" +
            "RHO " + Reading(s.TotalReactivityPcm, "pcm", 0) + "   BORON " + Reading(s.BoronPpm, "ppm", 0) +
            "   FEED " + Reading(s.FeedwaterDeliveredFrac * 100, "% rated") + "   OUTPUT " + Reading(s.GeneratorKw, "kW", 0);
    }

    // Returns NaN for routes without a directly modeled flow/output reading.
    public static double RouteActivity(string name, PlantSnapshot s)
    {
        if (s == null) return double.NaN;
        double value;
        switch (name)
        {
            case "PrimaryHot": case "PrimaryCold": value = s.PrimaryFlowFrac; break;
            case "Feedwater": value = s.FeedwaterDeliveredFrac; break;
            case "CoolingSupply": case "CoolingReturn": value = s.CoolingWaterFrac; break;
            case "Grid": value = s.GridOutputFrac; break;
            case "Steam": case "TurbineExhaust": value = s.TurbineSteamKW / Physics.RatedThermalKW; break;
            case "SteamDump": value = s.DumpSteamKW / Physics.RatedThermalKW; break;
            case "SteamHeader": value = (s.TurbineSteamKW + s.DumpSteamKW) / Physics.RatedThermalKW; break;
            case "Shaft": value = s.TurbineRpm / Physics.TurbineRatedRpm; break;
            default: return double.NaN;
        }
        return Finite(value) ? Math.Max(0, Math.Min(1, value)) : double.NaN;
    }

    // Original gameplay design choice: below this activity a route shows no direction cue, so numerical dust near zero never draws an
    // arrow on a route that is not carrying anything.
    public const double FlowDirectionMin = 0.005;

    // Routes whose flow sign the model knows: the snapshot value behind each is a non-negative magnitude (loop flow, delivered feed,
    // steam heat rate, grid output) of a one-way process stream, and the drawn polyline runs from source to sink. The cooling circuit
    // is left out (its drawn order is not a modeled sign), as are Shaft (rotation), Surge, Chemistry and Safety (no flow source).
    public static readonly string[] DirectedRoutes =
        { "PrimaryHot", "PrimaryCold", "SteamHeader", "Steam", "SteamDump", "TurbineExhaust", "Feedwater", "Grid" };

    // Source-to-sink polyline of a directed route in board coordinates (x right, z up), as authored in
    // Blender/scripts/make_plant_overview.py; PlantWallMapModelTests compares it with that script. Null for undirected routes.
    public static double[][] RoutePath(string name)
    {
        switch (name)
        {
            case "PrimaryHot": return new[] { P(-2.35, 2.15), P(-1.45, 2.15) };
            case "PrimaryCold": return new[] { P(-1.15, 1.45), P(-1.15, 0.72), P(-1.80, 0.72), P(-2.65, 0.72), P(-2.65, 1.33) };
            case "SteamHeader": return new[] { P(-0.85, 2.15), P(-0.55, 2.15) };
            case "Steam": return new[] { P(-0.55, 2.15), P(-0.05, 2.15) };
            case "SteamDump": return new[] { P(-0.55, 2.15), P(-0.55, 1.15), P(-0.05, 1.15), P(-0.05, 1.10) };
            case "TurbineExhaust": return new[] { P(0.28, 1.83), P(0.28, 1.10) };
            case "Feedwater": return new[] { P(-0.06, 0.95), P(-0.70, 0.95), P(-0.70, 1.65), P(-0.85, 1.65) };
            case "Grid": return new[] { P(1.50, 2.15), P(2.35, 2.15) };
            default: return null;
        }
    }

    private static double[] P(double x, double z) { return new[] { x, z }; }

    // +1 = flowing forward along RoutePath, 0 = no direction cue. Only a directed route with a finite activity above FlowDirectionMin
    // gets one; an unknown, missing or idle route never does.
    public static int RouteDirection(string name, PlantSnapshot s)
    {
        if (Array.IndexOf(DirectedRoutes, name) < 0) return 0;
        double activity = RouteActivity(name, s);
        return Finite(activity) && activity > FlowDirectionMin ? 1 : 0;
    }

    // The snapshot orders banks D, C, B, A; the asset labels them A, B, C, D.
    public static double BankInsertion(string bank, PlantSnapshot s)
    {
        int index;
        switch (bank) { case "A": index = 3; break; case "B": index = 2; break;
            case "C": index = 1; break; case "D": index = 0; break; default: return double.NaN; }
        if (s == null || s.BankInsertion == null || index >= s.BankInsertion.Length || !Finite(s.BankInsertion[index])) return double.NaN;
        return Math.Max(0, Math.Min(1, s.BankInsertion[index]));
    }

    // Visual rotor speed 0..1 for the authored rotor assets; missing or non-finite readings stop the rotor, never poison its transform.
    public static double RotorSpeed(bool turbine, PlantSnapshot s)
    {
        if (s == null) return 0;
        double value = turbine ? s.TurbineRpm / Physics.TurbineRatedRpm : s.PrimaryFlowFrac;
        return Finite(value) ? Math.Max(0, Math.Min(1, value)) : 0;
    }

    // Compact component readouts use actual snapshot values; command values are labeled explicitly.
    // Returns N/M for missing sensors rather than filling in plausible-looking numbers.
    public static string ComponentReadout(string name, PlantSnapshot s)
    {
        if (s == null) return "N/M";
        switch (name)
        {
            case "Reactor":
                return "PWR " + Reading(s.Power * 100, "%") + "  FUEL " + Reading(s.FuelTempC, "C") +
                    "\nRHO " + Reading(s.TotalReactivityPcm, "pcm", 0) + "  PERIOD " + Reading(s.PeriodSeconds, "s") +
                    "\nRODS A " + Reading(BankInsertion("A", s) * 100, "%", 0) + " B " + Reading(BankInsertion("B", s) * 100, "%", 0) +
                    " C " + Reading(BankInsertion("C", s) * 100, "%", 0) + " D " + Reading(BankInsertion("D", s) * 100, "%", 0);
            case "Safety": return s.Scrammed ? "SCRAM ACTIVE" : "SCRAM CLEAR  |  SAFETY FLOW N/M";
            case "PrimaryPump":
                return "FLOW " + Reading(s.PrimaryFlowFrac * 100, "%") + "  TEMP " + Reading(s.PrimaryTempC, "C") +
                    "\nLEVEL " + Reading(s.PrimaryLevelFrac * 100, "%");
            case "Pressurizer":
                return "PRESS " + Reading(s.PrimaryPressureBar, "bar") + "  MARGIN " + Reading(s.PrimarySatMarginC, "C") +
                    "\nHEAT " + Reading(s.HeaterPowerFrac * 100, "%") + "  SPRAY " + Reading(s.SprayFrac * 100, "%") +
                    "  RELIEF " + (s.ReliefOpen ? "OPEN" : "CLOSED");
            case "SteamGenerator":
                return "PRESS " + Reading(s.SecondaryPressureBar, "bar") + "  TEMP " + Reading(s.SecondaryTempC, "C") +
                    "\nLEVEL " + Reading(s.SecondaryLevelFrac * 100, "%") + "  RELIEF " + (s.SecondaryReliefOpen ? "OPEN" : "CLOSED") +
                    "\nTHROTTLE " + Reading(s.SteamDemandFrac * 100, "% command") + "  DUMP " + Reading(s.DumpSteamKW, "kW heat", 0);
            case "Turbine":
                return "SPEED " + Reading(s.TurbineRpm, "rpm", 0) + "  STEAM " + Reading(s.TurbineSteamKW, "kW heat", 0) +
                    "\n" + (s.TurbineTripped ? "TRIPPED" : "NOT TRIPPED");
            case "Generator":
                return "OUTPUT " + Reading(s.GeneratorKw, "kW", 0) + "  " + (s.GeneratorSynced ? "SYNCED" : "BREAKER OPEN");
            case "Grid":
                return "FREQ " + Reading(s.GridFrequencyHz, "Hz", 2) + "  OUTPUT " + Reading(s.GridOutputFrac * 100, "% rated");
            case "Condenser":
                return "PRESS " + Reading(s.CondenserPressureBar, "bar", 2) + "  HOTWELL " + Reading(s.HotwellInventoryFrac * 100, "%") +
                    "\nVACUUM PUMP " + Reading(s.VacuumPumpFrac * 100, "% command");
            case "Cooling": return "COOLING " + Reading(s.CoolingWaterFrac * 100, "%");
            case "FeedPump":
                return "DELIVERED " + Reading(s.FeedwaterDeliveredFrac * 100, "% rated") +
                    "\nPUMP " + Reading(s.FeedwaterFlowFrac * 100, "% command") +
                    "  SUPPLY " + Reading(s.FeedwaterAvailabilityFrac * 100, "%") +
                    "\n" + PumpReadout(s);
            case "Chemistry":
                return "BORON " + Reading(s.BoronPpm, "ppm", 0) + "  PH " + Reading(s.Ph, "", 2) +
                    "\nCHEMISTRY FLOW N/M";
            default: return "N/M";
        }
    }

    // Close-view grouped readings: one line per system, real snapshot values with units. First-out and procedure
    // step have no authoritative source (the alarm list is unordered), so they are marked unavailable, never guessed.
    public static string GroupedReadout(PlantSnapshot s)
    {
        if (s == null) return "PLANT DATA UNAVAILABLE";
        string clock = Finite(s.SimSeconds) ? TimeSpan.FromSeconds(Math.Max(0, s.SimSeconds)).ToString(@"hh\:mm\:ss") : "N/M";
        return "CORE " + Reading(s.Power * 100, "%") + " " + Reading(s.FuelTempC, "C") + " RHO " + Reading(s.TotalReactivityPcm, "pcm", 0) +
                " RODS D/C/B/A " + RodPct("D", s) + "/" + RodPct("C", s) + "/" + RodPct("B", s) + "/" + RodPct("A", s) + " %\n" +
            "PRIMARY " + Reading(s.PrimaryPressureBar, "bar") + " " + Reading(s.PrimaryTempC, "C") + " MARGIN " + Reading(s.PrimarySatMarginC, "C") +
                " LEVEL " + Reading(s.PrimaryLevelFrac * 100, "%") + " FLOW " + Reading(s.PrimaryFlowFrac * 100, "%") + "\n" +
            "SG " + Reading(s.SecondaryPressureBar, "bar") + " LEVEL " + Reading(s.SecondaryLevelFrac * 100, "%") +
                " FEED " + Reading(s.FeedwaterDeliveredFrac * 100, "% rated") + "\n" +
            "TURBINE " + Reading(s.TurbineRpm, "rpm", 0) + " " + (s.TurbineTripped ? "TRIPPED" : "NOT TRIPPED") +
                " GEN " + Reading(s.GeneratorKw, "kW", 0) + " GRID " + Reading(s.GridFrequencyHz, "Hz", 2) + "\n" +
            "COND " + Reading(s.CondenserPressureBar, "bar", 2) + " HOTWELL " + Reading(s.HotwellInventoryFrac * 100, "%") +
                " COOLING " + Reading(s.CoolingWaterFrac * 100, "%") + "\n" +
            "BORON " + Reading(s.BoronPpm, "ppm", 0) + " PH " + Reading(s.Ph, "", 2) + " CLOCK " + clock +
                " FIRST-OUT N/M PROCEDURE N/M";
    }

    public static Status Primary(PlantSnapshot s)
    {
        if (s == null || !Finite(s.PrimaryPressureBar) || !Finite(s.PrimaryFlowFrac) || !Finite(s.PrimarySatMarginC)) return Status.Unavailable;
        var context = LampContext.Default;
        if (LampPredicates.Evaluate("PRI_PRESS_HI", s, context)) return Status.Alarm;
        if (LampPredicates.Evaluate("PRI_PRESS_LO", s, context) ||
            LampPredicates.Evaluate("SUBCOOL_LO", s, context)) return Status.Warning;
        return s.PrimaryFlowFrac <= 0 ? Status.Offline : Status.Normal;
    }

    public static Status Turbine(PlantSnapshot s)
    {
        if (s == null || !Finite(s.TurbineRpm)) return Status.Unavailable;
        if (s.TurbineTripped) return Status.Alarm;
        return s.TurbineRpm <= 0 ? Status.Offline : Status.Normal;
    }

    public static Status Component(string name, PlantSnapshot s)
    {
        if (s == null) return Status.Unavailable;
        var c = LampContext.Default;
        switch (name)
        {
            case "Reactor":
                if (!Finite(s.Power) || !Finite(s.FuelTempC)) return Status.Unavailable;
                return s.Scrammed || LampPredicates.Evaluate("FUEL_TEMP_HI", s, c) || LampPredicates.Evaluate("HIGH_FLUX", s, c) ? Status.Alarm : Status.Normal;
            case "Safety": return s.Scrammed ? Status.Alarm : Status.Unavailable;
            case "PrimaryPump":
                if (!Finite(s.PrimaryFlowFrac)) return Status.Unavailable;
                if (s.PrimaryFlowFrac <= 0) return Status.Offline;
                return LampPredicates.Evaluate("RCP_LOW_FLOW", s, c) || LampPredicates.Evaluate("FLOW_LO", s, c) ? Status.Warning : Status.Normal;
            case "Pressurizer":
                if (!Finite(s.PrimaryPressureBar) || !Finite(s.PrimarySatMarginC)) return Status.Unavailable;
                if (LampPredicates.Evaluate("PRI_PRESS_HI", s, c)) return Status.Alarm;
                return LampPredicates.Evaluate("PRI_PRESS_LO", s, c) || LampPredicates.Evaluate("SUBCOOL_LO", s, c) ||
                    s.ReliefOpen ? Status.Warning : Status.Normal;
            case "SteamGenerator":
                if (!Finite(s.SecondaryPressureBar) || !Finite(s.SecondaryLevelFrac)) return Status.Unavailable;
                if (LampPredicates.Evaluate("SG_LOW_LEVEL_TRIP", s, c)) return Status.Alarm;
                return LampPredicates.Evaluate("SG_PRESS_HI", s, c) || LampPredicates.Evaluate("SG_LVL_LO", s, c) || s.SecondaryReliefOpen ? Status.Warning : Status.Normal;
            case "Turbine": return Turbine(s);
            case "Generator": return s.TurbineTripped ? Status.Alarm : s.GeneratorSynced ? Status.Normal : Status.Offline;
            case "Grid":
                if (!Finite(s.GridFrequencyHz)) return Status.Unavailable;
                return LampPredicates.Evaluate("GRID_FREQ_OFF", s, c) ? Status.Warning : Status.Normal;
            case "Condenser":
                if (!Finite(s.CondenserPressureBar) || !Finite(s.HotwellInventoryFrac)) return Status.Unavailable;
                if (LampPredicates.Evaluate("COND_LOW_VACUUM", s, c)) return Status.Alarm;
                return LampPredicates.Evaluate("COND_VAC_WARN", s, c) || LampPredicates.Evaluate("HOTWELL_LOW", s, c) ? Status.Warning : Status.Normal;
            case "Cooling":
                if (!Finite(s.CoolingWaterFrac)) return Status.Unavailable;
                return LampPredicates.Evaluate("COOLING_LOSS", s, c) ? Status.Warning : Status.Normal;
            case "FeedPump":
                if (!Finite(s.FeedwaterFlowFrac) || !Finite(s.Power)) return Status.Unavailable;
                return LampPredicates.Evaluate("FEED_FAIL", s, c) || LampPredicates.Evaluate("FW_PUMP_A_VIB", s, c) ? Status.Warning : s.FeedwaterFlowFrac <= 0 ? Status.Offline : Status.Normal;
            case "Chemistry":
                if (!Finite(s.BoronPpm) || !Finite(s.Ph)) return Status.Unavailable;
                return LampPredicates.Evaluate("BORON_LOW", s, c) || LampPredicates.Evaluate("PH_DRIFT", s, c) ? Status.Warning : Status.Normal;
            default: return Status.Unavailable;
        }
    }

    // One short entry per feed pump: run state and delivered capacity as a share of full-power feed. A pump whose state or
    // capacity the snapshot cannot supply reads N/M (bare, no unit).
    public static string PumpReadout(PlantSnapshot s)
    {
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < FeedPumps.Count; i++)
        {
            if (i > 0) sb.Append("  ");
            sb.Append("FW ").Append((char)('A' + i)).Append(' ').Append(PumpStateText(s, i)).Append(' ')
                .Append(Reading(PumpCapacityPct(s, i), "%", 0));
        }
        return sb.ToString();
    }

    private static double PumpStateValue(PlantSnapshot s, int i)
    {
        if (s == null || s.PumpState == null || i < 0 || i >= s.PumpState.Length || !Finite(s.PumpState[i])) return double.NaN;
        return s.PumpState[i];
    }

    private static string PumpStateText(PlantSnapshot s, int i)
    {
        double raw = PumpStateValue(s, i);
        if (double.IsNaN(raw)) return "N/M";
        bool tripped = s.PumpTripped != null && i < s.PumpTripped.Length && s.PumpTripped[i] > 0.5;
        switch ((FeedPumpState)(int)Math.Round(raw))
        {
            case FeedPumpState.Running: return "RUN";
            case FeedPumpState.Faulted: return "FAULT";
            case FeedPumpState.Stopped: return tripped ? "TRIP" : "STOP";
            case FeedPumpState.Inspected: return tripped ? "TRIP" : "INSP";
            case FeedPumpState.LockedOut: return "LOCKED";
            case FeedPumpState.Repaired: return "REPAIRED";
            case FeedPumpState.Testing: return "TEST";
            case FeedPumpState.TestPassed: return "TESTED";
            case FeedPumpState.Available: return "AVAIL";
            case FeedPumpState.Standby: return "STBY";
            default: return "N/M";
        }
    }

    private static double PumpCapacityPct(PlantSnapshot s, int i)
    {
        double raw = PumpStateValue(s, i);
        if (double.IsNaN(raw)) return double.NaN;
        var state = (FeedPumpState)(int)Math.Round(raw);
        if (state != FeedPumpState.Running && state != FeedPumpState.Faulted) return 0.0;
        if (s.PumpCondition == null || i >= s.PumpCondition.Length || !Finite(s.PumpCondition[i])) return double.NaN;
        return FeedPumps.RatedCapacityFrac * s.PumpCondition[i] * 100.0;
    }

    private static string RodPct(string bank, PlantSnapshot s)
    {
        double v = BankInsertion(bank, s);
        return double.IsNaN(v) ? "N/M" : (v * 100).ToString("F0", CultureInfo.InvariantCulture);
    }

    private static bool Finite(double value) { return !double.IsNaN(value) && !double.IsInfinity(value); }
}
