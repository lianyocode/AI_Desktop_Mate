using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace WindowsDesktopScene
{
    /// <summary>
    /// Bloom like Mate Engine's (its "Bloom" setting: a post-processing volume with intensity 3, threshold 1.5,
    /// diffusion 7). Only colours brighter than the threshold glow, which in practice means the particle
    /// effects (their materials are tinted 2-4x brighter than white), so the hearts, flares and stars shine.
    /// Needs HDR (on in the URP asset). Turns on the main camera's post-processing and adds a global URP
    /// Volume with Bloom at startup; untick Enable Bloom on the "Bloom (Mate Engine)" object to turn it off.
    /// </summary>
    public class SceneBloom : MonoBehaviour
    {
        public bool enableBloom = true;
        [Tooltip("Only colours brighter than this glow (Mate Engine: 1.5, so only the particles do).")]
        public float threshold = 1.5f;
        [Tooltip("Strength of the glow. Mate Engine's 3 is on a different scale (its post-processing stack adds up " +
                 "all blur levels); about 1 here looks alike.")]
        public float intensity = 1f;
        [Tooltip("How far the glow spreads (Mate Engine's diffusion 7 is about 0.7 here).")]
        [Range(0f, 1f)] public float scatter = 0.7f;
        public Color tint = Color.white;
        [Tooltip("Quarter halves the cost, with a slightly softer glow.")]
        public BloomDownscaleMode downscale = BloomDownscaleMode.Half;
        [Range(2, 8)] public int maxIterations = 6;

        Volume volume;
        VolumeProfile profile;
        Bloom bloom;

        /// <summary>True while bloom is on, so the camera must keep post-processing on (the Esc menu checks
        /// this when it decides post-processing for anti-aliasing and gamma).</summary>
        public static bool NeedsPostProcessing { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { NeedsPostProcessing = false; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void CreateAtStartup()
        {
            if (FindAnyObjectByType<TransparentOverlay>() != null) return; // the overlay keeps its background see-through
            if (FindAnyObjectByType<SceneBloom>() == null) new GameObject("Bloom (Mate Engine)").AddComponent<SceneBloom>();
        }

        void Awake()
        {
            profile = ScriptableObject.CreateInstance<VolumeProfile>();
            profile.name = "Bloom (Mate Engine)";
            bloom = profile.Add<Bloom>(true);
            volume = gameObject.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 50f;
            volume.sharedProfile = profile;
        }

        void OnDestroy()
        {
            NeedsPostProcessing = false;
            if (profile != null) Destroy(profile);
        }

        void Update()
        {
            bloom.threshold.value = Mathf.Max(0f, threshold);
            bloom.intensity.value = Mathf.Max(0f, intensity);
            bloom.scatter.value = scatter;
            bloom.tint.value = tint;
            bloom.clamp.value = 65472f;
            bloom.highQualityFiltering.value = false;
            bloom.downscale.value = downscale;
            bloom.maxIterations.value = maxIterations;
            volume.enabled = enableBloom;
            NeedsPostProcessing = enableBloom;

            // The camera must render post-processing for the bloom. Checked every frame, so nothing else
            // (e.g. the Esc menu changing anti-aliasing) can switch it off while bloom is on. When bloom is
            // off this leaves the setting alone: the Esc menu decides it for anti-aliasing and gamma.
            var cam = Camera.main;
            if (enableBloom && cam != null)
            {
                var data = cam.GetUniversalAdditionalCameraData();
                if (!data.renderPostProcessing) data.renderPostProcessing = true;
            }
        }
    }
}
