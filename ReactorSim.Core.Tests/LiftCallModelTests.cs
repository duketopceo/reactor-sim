using Xunit;

namespace ReactorSim.Core.Tests
{
    // The lift call point (Phase 2 U3, KTD7): the prompt shows only where the operator stands on a landing of the car, and names the way the car goes.
    public class LiftCallModelTests
    {
        private static RouteGraph.LiftLanding Lower { get { return RouteGraph.FindLanding("landing.lift_lower"); } }
        private static RouteGraph.LiftLanding Upper { get { return RouteGraph.FindLanding("landing.lift_upper"); } }

        [Fact]
        public void StandingOnTheLowerLandingOffersTheLowerLanding()
        {
            var l = LiftCallModel.Nearest(Lower.X, Lower.Y, Lower.FloorH);
            Assert.NotNull(l);
            Assert.Equal("landing.lift_lower", l.Id);
        }

        [Fact]
        public void StandingOnTheUpperLandingOffersTheUpperLanding()
        {
            var l = LiftCallModel.Nearest(Upper.X, Upper.Y, Upper.FloorH);
            Assert.NotNull(l);
            Assert.Equal("landing.lift_upper", l.Id);
        }

        [Fact]
        public void BothLandingsShareAPlanPositionSoTheFloorDecidesWhich()
        {
            Assert.Equal(Lower.X, Upper.X);
            Assert.Equal(Lower.Y, Upper.Y);
            Assert.Equal("landing.lift_upper", LiftCallModel.Nearest(Lower.X, Lower.Y, Upper.FloorH - 0.1f).Id);
        }

        [Fact]
        public void FarFromTheCarOrBetweenFloorsOffersNothing()
        {
            Assert.Null(LiftCallModel.Nearest(Lower.X + 3f, Lower.Y, Lower.FloorH));
            Assert.Null(LiftCallModel.Nearest(Lower.X, Lower.Y, Lower.FloorH + 5f));
            Assert.Null(LiftCallModel.Nearest(float.NaN, Lower.Y, Lower.FloorH));
            Assert.Null(LiftCallModel.Nearest(Lower.X, Lower.Y, float.PositiveInfinity));
        }

        [Fact]
        public void ReachIsInsideTheCarWithAMetreOfMargin()
        {
            Assert.NotNull(LiftCallModel.Nearest(Lower.X + LiftCallModel.ReachM - 0.01f, Lower.Y, Lower.FloorH));
            Assert.Null(LiftCallModel.Nearest(Lower.X + LiftCallModel.ReachM + 0.01f, Lower.Y, Lower.FloorH));
            var car = RouteGraph.FindRoom("room.lift");
            Assert.True(LiftCallModel.ReachM <= 0.5f * (car.Interior.MaxX - car.Interior.MinX));
        }

        [Fact]
        public void PromptNamesTheDirectionAndUnknownLandingsHaveNone()
        {
            Assert.Contains("deck", LiftCallModel.Prompt("landing.lift_lower"));
            Assert.Contains("corridor", LiftCallModel.Prompt("landing.lift_upper"));
            Assert.StartsWith("E", LiftCallModel.Prompt("landing.lift_lower"));
            Assert.Null(LiftCallModel.Prompt("landing.nowhere"));
            Assert.Null(LiftCallModel.Prompt(null));
        }

        [Fact]
        public void LiftIsUnavailableWhileAnOverlayHoldsTheInputGate()
        {
            Assert.True(LiftCallModel.Available(true, false));
            Assert.False(LiftCallModel.Available(false, false));
            Assert.False(LiftCallModel.Available(true, true));
            Assert.False(LiftCallModel.Available(false, true));
        }
    }
}
