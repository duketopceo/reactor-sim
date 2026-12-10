using System;
using ReactorSim.View3D;
using Xunit;

namespace ReactorSim.Core.Tests
{
    public class SurfaceDetailPolicyTests
    {
        [Theory]
        [InlineData("Ceiling")]
        [InlineData("Wall_South")]
        [InlineData("Wall_East")]
        [InlineData("Door_Leaf")]
        public void Shell_IsSoftAtOneMetrePerTile(string name)
        {
            var d = SurfaceDetailPolicy.ForShell(name);
            Assert.Equal(1.0f, d.TileMetres);
            Assert.Equal(DetailClass.Soft, d.Class);
            Assert.Equal(0.35f, d.BumpScale);
            Assert.Equal(0.5f, d.OcclusionStrength);
            Assert.Equal(1.0f, d.Tiling);
        }

        [Theory]
        [InlineData("M_PanelSlate")]
        [InlineData("M_ConsoleBeige")]
        [InlineData("M_BrushedSteel")]
        [InlineData("M_DarkRubber")]
        public void SurfaceMasters_ReliefAtHalfAMetre(string name)
        {
            var d = SurfaceDetailPolicy.ForMaterial(name);
            Assert.Equal(0.5f, d.TileMetres);
            Assert.Equal(DetailClass.Relief, d.Class);
            Assert.Equal(1f, d.BumpScale);
            Assert.Equal(2.0f, d.Tiling);
        }

        [Theory]
        [InlineData("M_CrtScreen")]
        [InlineData("M_GaugeFace")]
        [InlineData("M_AnnunciatorEmissive")]
        [InlineData("M_ContainmentGlass")]
        public void SmallPropMasters_ReliefAtAQuarterMetre(string name)
        {
            var d = SurfaceDetailPolicy.ForMaterial(name);
            Assert.Equal(0.25f, d.TileMetres);
            Assert.Equal(DetailClass.Relief, d.Class);
            Assert.True(SurfaceDetailPolicy.IsTiledMaster(name));
        }

        [Theory]
        [InlineData("M_SignPanel")]
        [InlineData("M_GaugeFaceFlat")]
        [InlineData("M_CrewCloth")]
        [InlineData("M_CrewReflective")]
        [InlineData("M_CapElectrical")]
        [InlineData("M_CapAuxiliary")]
        public void SignsPlatesGaugeFacesAndCloth_AreFlat(string name)
        {
            var d = SurfaceDetailPolicy.ForMaterial(name);
            Assert.Equal(DetailClass.Flat, d.Class);
            Assert.Equal(0f, d.BumpScale);
            Assert.Equal(0f, d.OcclusionStrength);
            Assert.True(SurfaceDetailPolicy.IsFlat(name));
            Assert.False(SurfaceDetailPolicy.IsTiledMaster(name));
        }

        [Theory]
        [InlineData("M_Unknown")]
        [InlineData("")]
        [InlineData(null)]
        public void UnknownMaterial_Throws_NotADefault(string name)
        {
            var e = Assert.Throws<ArgumentException>(() => SurfaceDetailPolicy.ForMaterial(name));
            Assert.Contains("Unknown material set", e.Message);
        }

        [Theory]
        [InlineData("Floor")]
        [InlineData("Fixture_0")]
        [InlineData(null)]
        public void NonShellObject_Throws(string name)
        {
            Assert.Throws<ArgumentException>(() => SurfaceDetailPolicy.ForShell(name));
        }
    }
}
