using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace ReactorSim.View3D
{
    // The one place a camera is configured for post-processing (KTD6). Builders, the menu camera, the PlantBridge fallback camera and
    // every editor render tool call Configure, so a capture matches play on the same quality tier.
    // Post-processing is on only when the active URP asset's renderer supports it: UrpSetup gives the Medium-and-up pipeline assets the
    // post renderer and HDR on, and Very Low and Low the no-post renderer and HDR off, so SupportsPost reads the HDR flag.
    public static class CameraSetup
    {
        /// <summary>Anti-aliasing for every camera. None keeps the pass count of the baseline; the pipeline asset's MSAA setting still applies.</summary>
        public const AntialiasingMode Antialiasing = AntialiasingMode.None;

        /// <summary>True when the active pipeline's renderer runs post-processing (Medium quality and up).</summary>
        public static bool SupportsPost
        {
            get
            {
                var asset = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
                return asset != null && asset.supportsHDR;
            }
        }

        /// <summary>
        /// Adds or updates the camera's URP data: post-processing on when wantPost is true and the active pipeline supports it,
        /// the anti-aliasing mode, and every volume layer. wantPost is false for a camera whose scene has no global Volume.
        /// </summary>
        public static UniversalAdditionalCameraData Configure(Camera camera, bool wantPost = true)
        {
            if (camera == null) throw new System.ArgumentNullException("camera");
            var data = camera.GetUniversalAdditionalCameraData();
            bool post = wantPost && SupportsPost;
            data.renderPostProcessing = post;
            data.antialiasing = Antialiasing;
            data.volumeLayerMask = ~0;
            camera.allowHDR = post;
            return data;
        }
    }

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
        }
    }
}
