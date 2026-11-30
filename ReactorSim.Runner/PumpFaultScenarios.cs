// Feed pump fault repair loop, headless (--scenario pump-fault): from full power, fault pump A, bring pump B on, stop A,
// inspect, lock out, prove START is refused, hold the repair across ticks with a save and restore mid-repair, test,
// remove the lockout, start A and check the feed and the repair count. Intents only, as the desk and the pump station send them.

using System;
using System.Globalization;

namespace ReactorSim
{
    internal static class PumpFaultScenarios
    {
        private static readonly string A = FeedPumps.EquipmentIds[FeedPumps.FaultablePumpIndex];
        private static readonly string B = FeedPumps.EquipmentIds[1];
        private const string Operator = "pump-fault";

        private static string F(double v) { return v.ToString("F3", CultureInfo.InvariantCulture); }

        private static void Need(bool ok, string what)
        {
            if (!ok) throw new InvalidOperationException("pump-fault scenario: " + what);
        }

        private static Simulation FullPower()
        {
            var sim = new Simulation { DevMode = true }; // LoadPreset is a Dev intent
            sim.EnqueueIntent(PlantIntent.LoadPreset("full-power", Operator));
            sim.Tick();
            sim.ApplyInteractiveTick(); // 1 s ticks, as the game runs, so the 4 Hz repair heartbeat lands once per tick
            return sim;
        }

        // Sends one intent, ticks once and returns whether the plant accepted it.
        private static bool Send(Simulation sim, PlantIntent intent)
        {
            sim.EnqueueIntent(intent);
            sim.Tick();
            var log = sim.GetIntentLogSnapshot();
            return !log[log.Count - 1].Rejected;
        }

        private static FeedPumpState StateA(Simulation sim) { return sim.Plant.Pumps.StateOf(FeedPumps.FaultablePumpIndex); }

        public static void Verify()
        {
            var sim = FullPower();
            sim.RunGameMinutes(2.0, null);
            double feedBefore = sim.Plant.Thermal.FeedwaterDeliveredFrac;
            Need(feedBefore > 0.5, "full power must be feeding, got " + F(feedBefore));

            Need(Send(sim, PlantIntent.InjectPumpFault(A, 1.0, Operator)), "fault injection refused on a healthy running pump A");
            Need(StateA(sim) == FeedPumpState.Faulted, "pump A must be Faulted after injection");

            // Unassisted interval: with B still on standby the fault alone must limit the feed.
            int ia = FeedPumps.FaultablePumpIndex;
            double capA = 1.0, feedFaulted = feedBefore, sgFaulted = sim.Plant.Thermal.SecondaryLevelFrac;
            for (int minute = 0; minute < 80 && !sim.Plant.Scrammed; minute++)
            {
                sim.RunGameMinutes(0.25, null);
                capA = sim.Plant.Pumps.CapacityFrac(ia);
                feedFaulted = sim.Plant.Thermal.FeedwaterDeliveredFrac;
                sgFaulted = sim.Plant.Thermal.SecondaryLevelFrac;
                if (minute % 4 == 3) Console.WriteLine("  [pump-fault] t+" + (0.25 * (minute + 1)).ToString("F1", CultureInfo.InvariantCulture) + "min cap=" + F(capA) + " feed=" + F(feedFaulted) + " sg=" + F(sgFaulted) + " vib=" + F(sim.Plant.Pumps.VibrationMmS(ia)));
                if (feedFaulted < feedBefore - 0.02 || sgFaulted < 0.6 - 0.005) break;
            }
            Console.WriteLine("  [pump-fault] unassisted: pumpA capacity=" + F(capA) + " feed=" + F(feedFaulted) + " sgLevel=" + F(sgFaulted));
            Need(capA < 1.0 - 1e-6, "pump A capacity must fall below rated under the fault, got " + F(capA));
            Need(feedFaulted < feedBefore - 0.02 || sgFaulted < 0.6 - 0.005, "the fault must limit feed (feed " + F(feedFaulted) + " vs " + F(feedBefore) + ", SG " + F(sgFaulted) + ")");
            Need(!sim.Plant.Scrammed, "the plant must survive the unassisted interval");
            Need(Send(sim, PlantIntent.StartPumpAtDesk(B, Operator)), "starting standby pump B was refused");
            Need(Send(sim, PlantIntent.StopPumpAtDesk(A, Operator)), "stopping faulted pump A was refused");
            Need(StateA(sim) == FeedPumpState.Stopped, "pump A must be Stopped");
            Need(!Send(sim, PlantIntent.StartPumpAtDesk(A, Operator)), "START of a faulted, unrepaired pump A must be refused");
            Need(Send(sim, PlantIntent.InspectPump(A, Operator)), "inspect refused on a stopped pump A");
            Need(Send(sim, PlantIntent.LockoutPump(A, "field")), "lockout refused on an inspected pump A");
            Need(StateA(sim) == FeedPumpState.LockedOut, "pump A must be LockedOut");
            Need(!Send(sim, PlantIntent.StartPumpAtDesk(A, Operator)), "START while locked out must be refused");
            Need(StateA(sim) == FeedPumpState.LockedOut && !sim.Plant.Pumps.IsRunning(FeedPumps.FaultablePumpIndex), "a refused START must leave pump A locked out and stopped");
            Need(!Send(sim, PlantIntent.TestPump(A, "field")), "test before repair must be refused");

            int held = 0;
            Simulation restored = null;
            while (StateA(sim) == FeedPumpState.LockedOut && held < 100)
            {
                Need(Send(sim, PlantIntent.RepairPump(A, "field")), "repair heartbeat refused at hold " + held);
                held++;
                if (restored == null && sim.Plant.Maintenance.RepairProgress >= 0.4)
                {
                    double progress = sim.Plant.Maintenance.RepairProgress;
                    string json = sim.Plant.CaptureState(sim.SimSeconds).ToJson();
                    var other = new Simulation { DevMode = true };
                    other.ApplyInteractiveTick();
                    other.RestoreSnapshot(PlantSnapshot.FromJson(json));
                    Need(Math.Abs(other.Plant.Maintenance.RepairProgress - progress) < 1e-9, "restore lost the repair progress");
                    Need(other.Plant.Maintenance.RepairHolder == "field", "restore lost the repair holder");
                    Need(other.Plant.Maintenance.LockoutHolder == "field", "restore lost the lockout holder");
                    Console.WriteLine("  [pump-fault] save/restore mid-repair  progress=" + F(progress) + " holder=" + other.Plant.Maintenance.RepairHolder);
                    sim = other; // carry on from the restored plant
                    restored = other;
                }
            }
            Need(restored != null, "never reached the mid-repair save point");
            Need(StateA(sim) == FeedPumpState.Repaired, "pump A must be Repaired after the full hold, state " + StateA(sim));
            Need(sim.Plant.Pumps.RepairCount == 1 && !sim.Plant.Pumps.IsFaulted(FeedPumps.FaultablePumpIndex) && !sim.Plant.Pumps.IsTripped(FeedPumps.FaultablePumpIndex), "repair must count once and clear the fault and the trip");
            Console.WriteLine("  [pump-fault] repair held for " + held + " heartbeats, repairCount=" + sim.Plant.Pumps.RepairCount);

            Need(Send(sim, PlantIntent.TestPump(A, "field")), "test refused on a repaired pump A");
            Need(!Send(sim, PlantIntent.StartPumpAtDesk(A, Operator)), "START during the test must be refused");
            Need(!Send(sim, PlantIntent.RemovePumpLockout(A, Operator)), "lockout removal before the test passes must be refused");
            int guard = 0;
            while (StateA(sim) == FeedPumpState.Testing && guard++ < 100) sim.Tick();
            Need(StateA(sim) == FeedPumpState.TestPassed, "test must pass, state " + StateA(sim));
            Need(Send(sim, PlantIntent.RemovePumpLockout(A, Operator)), "lockout removal refused after a passed test");
            Need(StateA(sim) == FeedPumpState.Available, "pump A must be Available");
            Need(Send(sim, PlantIntent.StartPumpAtDesk(A, Operator)), "desk START refused on an available pump A");
            Need(StateA(sim) == FeedPumpState.Running, "pump A must be Running");

            Need(Send(sim, PlantIntent.StopPumpAtDesk(B, Operator)), "returning pump B to standby was refused");
            sim.RunGameMinutes(3.0, null);
            double feedAfter = sim.Plant.Thermal.FeedwaterDeliveredFrac;
            Console.WriteLine("  [pump-fault] feed before=" + F(feedBefore) + " after=" + F(feedAfter) + " scram=" + (sim.Plant.Scrammed ? 1 : 0)
                              + " repairCount=" + sim.Plant.Pumps.RepairCount);
            Need(Math.Abs(feedAfter - feedBefore) < 0.05, "delivered feed must return to its pre-fault value");
            Need(!sim.Plant.Scrammed, "the plant must not trip during the loop");
            Need(sim.Plant.Pumps.RepairCount == 1, "repair count must end at 1");
        }
    }
}
