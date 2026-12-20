using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace WindowsDesktopScene.EditorTools
{
    /// <summary>
    /// Project setup that runs when the editor loads: makes sure URP is set up (with post-processing
    /// data so FXAA/SMAA/TAA work), uses Linear color space, and builds the overlay scene (OverlaySceneBuilder) when
    /// it is missing.
    /// </summary>
    [InitializeOnLoad]
    public static class ProjectBootstrap
    {
        const string SettingsFolder = "Assets/Settings";
        const string RanKey = "AvatarOverlay.BootstrapRan.v1";
        const string DefaultPostProcessData = "Packages/com.unity.render-pipelines.universal/Runtime/Data/PostProcessData.asset";

        static ProjectBootstrap()
        {
            EditorApplication.delayCall += Run;
            EditorApplication.delayCall += SwitchToInputSystem;
        }

        // Once the Input System package is installed, make it the active input handler (instead of the
        // deprecated Input Manager). Same as Project Settings > Player > Active Input Handling, which needs
        // an editor restart. Only switches away from "Input Manager (Old)"; "Both" is left alone.
        static void SwitchToInputSystem()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                EditorApplication.delayCall += SwitchToInputSystem;
                return;
            }
            if (System.Type.GetType("UnityEngine.InputSystem.Keyboard, Unity.InputSystem") == null) return; // package not installed

            var settings = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset");
            if (settings == null || settings.Length == 0) return;
            var so = new SerializedObject(settings[0]);
            var handler = so.FindProperty("activeInputHandler");
            if (handler == null || handler.intValue != 0) return; // already the Input System (1) or Both (2)

            handler.intValue = 1; // Input System Package (New)
            so.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssets();
            Debug.Log("[Windows Desktop Scene] Switched Active Input Handling to the Input System package.");

            if (EditorUtility.DisplayDialog("Restart Unity",
                    "The project now uses the Input System package instead of the deprecated Input Manager.\n\n" +
                    "Unity needs to restart for this to take effect.", "Restart now", "Later"))
                EditorApplication.OpenProject(System.IO.Directory.GetCurrentDirectory());
        }

        static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                EditorApplication.delayCall += Run;
                return;
            }
            bool firstRun = !SessionState.GetBool(RanKey, false);
            SessionState.SetBool(RanKey, true);

            if (firstRun)
            {
                EnsureURP();
                if (PlayerSettings.colorSpace != ColorSpace.Linear) PlayerSettings.colorSpace = ColorSpace.Linear;
            }

            EnsureVrmRendering();

            // The overlay's scene and player settings (see OverlaySceneBuilder): built if it's missing.
            OverlaySceneBuilder.EnsureScene(firstRun);
        }

        [MenuItem("Tools/Windows Desktop Scene/Set Up URP")]
        public static void EnsureURP()
        {
            if (!AssetDatabase.IsValidFolder(SettingsFolder)) AssetDatabase.CreateFolder("Assets", "Settings");

            var asset = GraphicsSettings.defaultRenderPipeline as UniversalRenderPipelineAsset;
            if (asset == null)
            {
                var rendererPath = SettingsFolder + "/URP_Renderer.asset";
                var assetPath = SettingsFolder + "/URP_Asset.asset";

                var rendererData = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(rendererPath);
                if (rendererData == null)
                {
                    rendererData = ScriptableObject.CreateInstance<UniversalRendererData>();
                    AssetDatabase.CreateAsset(rendererData, rendererPath);
                }

                asset = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(assetPath);
                if (asset == null)
                {
                    asset = UniversalRenderPipelineAsset.Create(rendererData);
                    asset.supportsHDR = true;
                    asset.msaaSampleCount = 4; // default; the Esc menu can change anti-aliasing at runtime
                    // Sharp shadows: the whole desktop is ~12-16 units from the camera, so a 4096 map with a
                    // near cascade covering the first 60% of 32 units gives dense shadow texels.
                    asset.mainLightShadowmapResolution = 4096;
                    asset.shadowDistance = 32f;
                    asset.shadowCascadeCount = 2;
                    asset.cascade2Split = 0.6f;
                    AssetDatabase.CreateAsset(asset, assetPath);

                    // Soft shadows (smooth edges) aren't settable from script, so set the serialized fields.
                    var so = new SerializedObject(asset);
                    var soft = so.FindProperty("m_SoftShadowsSupported");
                    if (soft != null) soft.boolValue = true;
                    var quality = so.FindProperty("m_SoftShadowQuality");
                    if (quality != null) quality.intValue = 3; // High
                    so.ApplyModifiedPropertiesWithoutUndo();
                }

                GraphicsSettings.defaultRenderPipeline = asset;
                QualitySettings.renderPipeline = null; // use the default for the current quality level
                Debug.Log("[Windows Desktop Scene] URP set up: " + assetPath);
            }

            EnsurePostProcessData();
            AssetDatabase.SaveAssets();
        }

        // VRM avatars are loaded at runtime, so their shaders must be in the build (nothing in the scene
        // references them), and URP needs MToon's outline pass as a renderer feature.
        // (Also TextMesh Pro's sprite shader: colour emoji are drawn with it, see FontLibrary, and nothing in
        // the scenes references it, so a build would leave it out.)
        static readonly string[] VrmShaders = { "VRM10/Universal Render Pipeline/MToon10", "UniGLTF/UniUnlit", "TextMeshPro/Sprite" };

        static void EnsureVrmRendering()
        {
            if (System.Type.GetType("UniVRM10.Vrm10, VRM10") == null) return; // UniVRM not installed (yet)

            // Always Included Shaders
            var graphics = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset");
            if (graphics != null && graphics.Length > 0)
            {
                var so = new SerializedObject(graphics[0]);
                var list = so.FindProperty("m_AlwaysIncludedShaders");
                bool changed = false;
                foreach (var name in VrmShaders)
                {
                    var shader = Shader.Find(name);
                    if (shader == null || list == null) continue;
                    bool present = false;
                    for (int i = 0; i < list.arraySize; i++)
                        if (list.GetArrayElementAtIndex(i).objectReferenceValue == shader) { present = true; break; }
                    if (present) continue;
                    list.InsertArrayElementAtIndex(list.arraySize);
                    list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = shader;
                    changed = true;
                }
                if (changed)
                {
                    so.ApplyModifiedPropertiesWithoutUndo();
                    AssetDatabase.SaveAssets();
                    Debug.Log("[Windows Desktop Scene] Added the VRM avatar shaders to Always Included Shaders.");
                }
            }

            // MToon outline renderer feature on every URP renderer in Assets/Settings
            var featureType = System.Type.GetType("VRM10.MToon10.MToonOutlineRenderFeature, VRM10.MToon10");
            if (featureType == null) return;
            foreach (var guid in AssetDatabase.FindAssets("t:UniversalRendererData", new[] { SettingsFolder }))
            {
                var data = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(AssetDatabase.GUIDToAssetPath(guid));
                if (data == null || data.rendererFeatures.Exists(f => f != null && f.GetType() == featureType)) continue;
                var feature = (ScriptableRendererFeature)ScriptableObject.CreateInstance(featureType);
                feature.name = "MToon Outline";
                AssetDatabase.AddObjectToAsset(feature, data);
                AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feature, out _, out long localId);
                var so = new SerializedObject(data);
                var features = so.FindProperty("m_RendererFeatures");
                var map = so.FindProperty("m_RendererFeatureMap");
                features.InsertArrayElementAtIndex(features.arraySize);
                features.GetArrayElementAtIndex(features.arraySize - 1).objectReferenceValue = feature;
                if (map != null)
                {
                    map.InsertArrayElementAtIndex(map.arraySize);
                    map.GetArrayElementAtIndex(map.arraySize - 1).longValue = localId;
                }
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(data);
                AssetDatabase.SaveAssets();
                Debug.Log("[Windows Desktop Scene] Added the MToon outline feature to " + data.name + ".");
            }
        }

        // URP's Screen Space Ambient Occlusion on every renderer in Assets/Settings, tuned for this scene
        // (the desktop is ~12-16 units from the camera). The Esc menu turns it off or changes its quality at
        // runtime (AmbientOcclusion.cs). It stays in the renderer even when off, so its shaders are built.
        static void EnsureAmbientOcclusion()
        {
            foreach (var guid in AssetDatabase.FindAssets("t:UniversalRendererData", new[] { SettingsFolder }))
            {
                var data = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(AssetDatabase.GUIDToAssetPath(guid));
                if (data == null || data.rendererFeatures.Exists(f => f is ScreenSpaceAmbientOcclusion)) continue;

                var feature = ScriptableObject.CreateInstance<ScreenSpaceAmbientOcclusion>();
                feature.name = "Ambient Occlusion";
                AssetDatabase.AddObjectToAsset(feature, data);
                AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feature, out _, out long localId);

                var fs = new SerializedObject(feature);
                void SetFloat(string name, float v) { var p = fs.FindProperty("m_Settings." + name); if (p != null) p.floatValue = v; }
                void SetInt(string name, int v) { var p = fs.FindProperty("m_Settings." + name); if (p != null) p.enumValueIndex = v; }
                void SetBool(string name, bool v) { var p = fs.FindProperty("m_Settings." + name); if (p != null) p.boolValue = v; }
                SetInt("Source", 1);                    // depth + normals (better quality)
                SetInt("NormalSamples", 1);             // medium
                SetFloat("Intensity", 0.8f);            // soft contact shading (URP default 3 is heavy here)
                SetFloat("DirectLightingStrength", 0.1f); // barely darkens directly lit surfaces
                SetFloat("Radius", 0.25f);              // world units: about a window's thickness
                SetFloat("Falloff", 60f);               // fades out well behind the desktop
                SetInt("Samples", 0);                   // high
                SetInt("BlurQuality", 0);               // high (bilateral)
                SetBool("Downsample", false);
                SetBool("AfterOpaque", false);
                fs.ApplyModifiedPropertiesWithoutUndo();

                var so = new SerializedObject(data);
                var features = so.FindProperty("m_RendererFeatures");
                var map = so.FindProperty("m_RendererFeatureMap");
                features.InsertArrayElementAtIndex(features.arraySize);
                features.GetArrayElementAtIndex(features.arraySize - 1).objectReferenceValue = feature;
                if (map != null)
                {
                    map.InsertArrayElementAtIndex(map.arraySize);
                    map.GetArrayElementAtIndex(map.arraySize - 1).longValue = localId;
                }
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(data);
                AssetDatabase.SaveAssets();
                Debug.Log("[Windows Desktop Scene] Added Screen Space Ambient Occlusion to " + data.name + ".");
            }
        }

        // Post-processing anti-aliasing (FXAA, SMAA, TAA) needs the renderer to have PostProcessData.
        static void EnsurePostProcessData()
        {
            var guids = AssetDatabase.FindAssets("t:UniversalRendererData", new[] { SettingsFolder });
            var ppd = AssetDatabase.LoadAssetAtPath<PostProcessData>(DefaultPostProcessData);
            if (ppd == null)
            {
                var found = AssetDatabase.FindAssets("t:PostProcessData");
                if (found.Length > 0) ppd = AssetDatabase.LoadAssetAtPath<PostProcessData>(AssetDatabase.GUIDToAssetPath(found[0]));
            }
            if (ppd == null)
            {
                Debug.LogWarning("[Windows Desktop Scene] Couldn't find URP PostProcessData. FXAA, SMAA and TAA won't work until one is assigned to the renderer.");
                return;
            }
            foreach (var guid in guids)
            {
                var data = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(AssetDatabase.GUIDToAssetPath(guid));
                if (data == null || data.postProcessData != null) continue;
                data.postProcessData = ppd;
                EditorUtility.SetDirty(data);
            }
        }
    }
}
