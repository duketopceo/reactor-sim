using Xunit;

namespace ReactorSim.Core.Tests
{
    // World rework U1: the perf JSON the editor probe writes and the later budget check reads.
    public class PerfReportTests
    {
        private static PerfReport Sample()
        {
            return new PerfReport
            {
                View = "hall-deck",
                Frames = 300,
                FrameMsP50 = PerfValue.Of(8.25),
                FrameMsP95 = PerfValue.Of(11.5),
                Batches = PerfValue.Of(412),
                SetPassCalls = PerfValue.Of(37),
                DrawCalls = PerfValue.Of(455),
                Triangles = PerfValue.Of(182340),
                Vertices = PerfValue.Of(121000),
            };
        }

        [Fact]
        public void RoundTripsEveryCounter()
        {
            var back = PerfReport.Parse(Sample().ToJson());
            Assert.Equal("hall-deck", back.View);
            Assert.Equal(300, back.Frames);
            Assert.Equal(PerfReport.SchemaVersion, back.Schema);
            Assert.Equal(8.25, back.FrameMsP50.Value);
            Assert.Equal(11.5, back.FrameMsP95.Value);
            Assert.Equal(412, back.Batches.Value);
            Assert.Equal(37, back.SetPassCalls.Value);
            Assert.Equal(455, back.DrawCalls.Value);
            Assert.Equal(182340, back.Triangles.Value);
            Assert.Equal(121000, back.Vertices.Value);
            Assert.True(back.Batches.Available && back.Vertices.Available);
        }

        [Fact]
        public void UnavailableRoundTripsAsUnavailableNotZero()
        {
            var r = Sample();
            r.Triangles = PerfValue.Unavailable;
            r.SetPassCalls = PerfValue.Unavailable;
            string json = r.ToJson();
            Assert.Contains("\"triangles\": null", json);
            var back = PerfReport.Parse(json);
            Assert.False(back.Triangles.Available);
            Assert.False(back.SetPassCalls.Available);
            Assert.True(back.Batches.Available);
        }

        [Fact]
        public void ZeroIsAValueOnlyWhenWrittenAsZero()
        {
            var r = Sample();
            r.DrawCalls = PerfValue.Of(0);
            Assert.True(PerfReport.Parse(r.ToJson()).DrawCalls.Available);
        }

        [Fact]
        public void WrongSchemaIsRejected()
        {
            string json = Sample().ToJson().Replace("\"schema\": " + PerfReport.SchemaVersion, "\"schema\": 999");
            Assert.False(PerfReport.TryParse(json, out _, out string error));
            Assert.Contains("schema", error);
            Assert.Throws<System.FormatException>(() => PerfReport.Parse(json));
        }

        [Theory]
        [InlineData("")]
        [InlineData("not json")]
        [InlineData("{\"schema\": 1,")]
        [InlineData("[1,2,3]")]
        [InlineData("{\"schema\": 1, \"view\": \"x\", \"batches\": \"many\"}")]
        public void MalformedJsonIsRejected(string json)
        {
            Assert.False(PerfReport.TryParse(json, out var r, out string error));
            Assert.Null(r);
            Assert.False(string.IsNullOrEmpty(error));
        }

        [Fact]
        public void MissingCounterKeyIsUnavailable()
        {
            string json = "{\"schema\": " + PerfReport.SchemaVersion + ", \"view\": \"seat\", \"frames\": 300}";
            var back = PerfReport.Parse(json);
            Assert.False(back.Batches.Available);
            Assert.False(back.FrameMsP95.Available);
        }
    }
}
