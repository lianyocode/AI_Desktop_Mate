using System.IO;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using WindowsDesktopScene.FileBrowsing;

namespace WindowsDesktopScene.EditorTools
{
    /// <summary>
    /// Builds the avatar overlay's scene (Assets/Avatar/AvatarOverlay.unity) the first time the project is
    /// opened, and sets the player and render settings a transparent overlay window needs:
    ///   - a transparent orthographic camera with TransparentOverlay (the see-through, click-through,
    ///     always-on-top window, framed on your taskbar) and DesktopInteraction (clicks and drags);
    ///   - a key light and soft ambient light for the avatar;
    ///   - "Runtime Models" (the File Browser component, with no windows: it sets up the materials and fonts
    ///     the avatar's menu and chat balloons use, and keeps the list of real app windows she lands on);
    ///   - WindowLedges (your real app windows' top edges), a Pointer Target (her eyes follow the pointer),
    ///     and the settings menu (opened from her right-click menu's Settings icon, or Esc).
    /// The avatar herself is created at runtime (DesktopAvatar.Find); pick a .vrm in Settings > Avatar.
    /// Tools > Avatar Overlay > Rebuild Scene builds it again.
    /// </summary>
    public static class OverlaySceneBuilder
    {
        public const string ScenePath = "Assets/Avatar/AvatarOverlay.unity";
        const string GenFolder = "Assets/Avatar/Generated";
        const string TmpFontPath = "Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF.asset";

        /// <summary>Builds the scene if it's missing; on the first run of a session, opens it.</summary>
        public static void EnsureScene(bool firstRun)
        {
            if (!File.Exists(ScenePath)) { Build(); return; }
            if (firstRun && EditorSceneManager.GetActiveScene().path != ScenePath) EditorSceneManager.OpenScene(ScenePath);
        }

        [MenuItem("Tools/Avatar Overlay/Rebuild Scene")]
        public static void Build()
        {
            var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(TmpFontPath);
            if (font == null) { Debug.LogWarning("[Avatar Overlay] TextMesh Pro's font is missing; import TMP Essential Resources, then Tools > Avatar Overlay > Rebuild Scene."); return; }
            if (GraphicsSettings.defaultRenderPipeline == null) ProjectBootstrap.EnsureURP();

            ApplyPlayerSettings();
            ConfigureRendering();

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // Camera: transparent, orthographic, looking at the avatar's plane from the front.
            var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
            camGo.transform.position = new Vector3(0f, 0f, -20f);
            var cam = camGo.AddComponent<Camera>();
            cam.orthographic = true;
            cam.orthographicSize = 8f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
            cam.allowHDR = false;
            cam.allowMSAA = true;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 100f;
            var camData = cam.GetUniversalAdditionalCameraData();
            camData.renderPostProcessing = false;
            camGo.AddComponent<AudioListener>();
            camGo.AddComponent<DesktopInteraction>();
            camGo.AddComponent<TransparentOverlay>();

            // Light: a soft key light from the front left, and gentle ambient light.
            var key = new GameObject("Key Light").AddComponent<Light>();
            key.type = LightType.Directional;
            key.transform.rotation = Quaternion.Euler(30f, 25f, 0f);
            key.color = new Color(1f, 0.98f, 0.96f);
            key.intensity = 0.9f;
            key.shadows = LightShadows.None; // nothing behind her to receive a shadow
            RenderSettings.sun = key;
            RenderSettings.skybox = null;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.62f, 0.64f, 0.70f);
            RenderSettings.ambientEquatorColor = new Color(0.48f, 0.49f, 0.54f);
            RenderSettings.ambientGroundColor = new Color(0.25f, 0.25f, 0.28f);

            // Runtime models, fonts and the list of windows the avatar can land on.
            if (!AssetDatabase.IsValidFolder(GenFolder)) AssetDatabase.CreateFolder("Assets/Avatar", "Generated");
            var browser = new GameObject("Runtime Models").AddComponent<FileBrowser>();
            browser.rememberLayout = false;
            browser.font = font;
            browser.litTemplate = SavedMaterial("Runtime_Lit_Template", Shader.Find("Universal Render Pipeline/Lit"));
            browser.iconMaterial = SavedMaterial("File_Icon", Shader.Find("Sprites/Default"));

            new GameObject("Window Ledges").AddComponent<WindowLedges>();

            // Her eyes and head follow this (it follows the real pointer; the Windows pointer stays visible).
            var pointer = new GameObject("Pointer Target").AddComponent<Cursor3D>();
            pointer.hideSystemCursor = false;

            var menu = new GameObject("Settings Menu").AddComponent<PauseMenu>();
            menu.font = font;
            menu.rounded = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd");
            menu.targetCamera = cam;

            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            AssetDatabase.SaveAssets();
            Debug.Log("[Avatar Overlay] Built " + ScenePath + ". Make a build (File > Build Profiles > Windows) to see the overlay; pick a .vrm in her Settings > Avatar.");
        }

        static Material SavedMaterial(string name, Shader shader)
        {
            string path = GenFolder + "/" + name + ".mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m != null) return m;
            m = new Material(shader) { name = name };
            AssetDatabase.CreateAsset(m, path);
            return m;
        }

        // A borderless window the overlay resizes to the monitor at start; Direct3D 11 without the flip-model
        // swap chain, which is what lets Windows show the window's alpha (the see-through background).
        static void ApplyPlayerSettings()
        {
            PlayerSettings.productName = "AvatarOverlay";
            PlayerSettings.runInBackground = true;
            PlayerSettings.visibleInBackground = true;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultIsNativeResolution = false;
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 720;
            PlayerSettings.resizableWindow = false;
            PlayerSettings.allowFullscreenSwitch = false;
            PlayerSettings.forceSingleInstance = true;
            PlayerSettings.useFlipModelSwapchain = false;
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64, new[] { GraphicsDeviceType.Direct3D11 });
            PlayerSettings.SplashScreen.show = false;
        }

        // Keep the alpha channel all the way to the window: no HDR target (it has no alpha), post-processing
        // allowed to output alpha, and no screen-space ambient occlusion (nothing for it to shade but her).
        static void ConfigureRendering()
        {
            var asset = GraphicsSettings.defaultRenderPipeline as UniversalRenderPipelineAsset;
            if (asset == null) return;
            asset.supportsHDR = false;
            var so = new SerializedObject(asset);
            var alpha = so.FindProperty("m_AllowPostProcessAlphaOutput");
            if (alpha != null) alpha.boolValue = true;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(asset);

            // Removed, not just switched off: a build strips the resources of a feature that's off, but the
            // renderer still sets it up at start, fails, and then draws nothing at all.
            foreach (var guid in AssetDatabase.FindAssets("t:UniversalRendererData", new[] { "Assets/Settings" }))
            {
                var data = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(AssetDatabase.GUIDToAssetPath(guid));
                if (data == null) continue;
                var dataSo = new SerializedObject(data);
                var features = dataSo.FindProperty("m_RendererFeatures");
                var map = dataSo.FindProperty("m_RendererFeatureMap");
                for (int i = features.arraySize - 1; i >= 0; i--)
                {
                    if (!(features.GetArrayElementAtIndex(i).objectReferenceValue is ScreenSpaceAmbientOcclusion ao)) continue;
                    features.GetArrayElementAtIndex(i).objectReferenceValue = null;
                    features.DeleteArrayElementAtIndex(i);
                    if (map != null && i < map.arraySize) map.DeleteArrayElementAtIndex(i);
                    AssetDatabase.RemoveObjectFromAsset(ao);
                    Object.DestroyImmediate(ao, true);
                }
                dataSo.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(data);
            }
        }
    }
}
