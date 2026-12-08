using UnityEngine;
using UnityEngine.Rendering;

namespace ReactorSim.View3D
{
    /// <summary>
    /// Keeps a scene camera's post-processing in step with the active quality tier: a player can change quality at runtime, and the scene
    /// is built once on the top tier. Re-applies CameraSetup.Configure whenever the active render pipeline asset changes.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    public sealed class CameraPostProcessing : MonoBehaviour
    {
        private RenderPipelineAsset applied;
        private Camera cam;

        private void OnEnable() { Apply(); }

        private void Update()
        {
            if (!ReferenceEquals(applied, GraphicsSettings.currentRenderPipeline)) Apply();
        }

        private void Apply()
        {
            if (cam == null) cam = GetComponent<Camera>();
            CameraSetup.Configure(cam);
            applied = GraphicsSettings.currentRenderPipeline;
            CrtScreenRenderer.RefreshGlowGain();   // display glow follows the tier: HDR gain with post-processing, 1.0 without (DisplayGlow)
        }
    }
}
