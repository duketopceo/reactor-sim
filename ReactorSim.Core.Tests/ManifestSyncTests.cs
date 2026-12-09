using System.IO;
using System.Linq;
using Xunit;

namespace ReactorSim.Core.Tests
{
    // The Blender manifest and the copy Unity imports must stay identical; sync-blender-to-unity.sh is the only thing that should write the copy.
    public class ManifestSyncTests
    {
        [Fact]
        public void UnityManifestCopyIsByteEqualToTheBlenderManifest()
        {
            string source = TestRepo.Find("assets", "manifest.csv");
            string copy = TestRepo.Find("ReactorSim.Unity", "Assets", "Blender", "ReactorManifest.csv");
            Assert.True(File.ReadAllBytes(source).SequenceEqual(File.ReadAllBytes(copy)),
                source + " and " + copy + " differ; run Blender/scripts/sync-blender-to-unity.sh");
        }
    }
}
