using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
using UnityEngine.InputSystem.UI;
#endif

namespace WindowsDesktopScene
{
    /// <summary>
    /// Esc menu: Resume, settings (anti-aliasing, resolution, display mode, shadow quality, field of view,
    /// gamma, camera sway, sounds, click sound) and Exit on the Settings tab, a wallpaper picker on the
    /// Wallpaper tab, and a VRM avatar picker on the Avatar tab. The UI is built at runtime. Settings are saved between runs and
    /// applied at startup.
    /// </summary>
    public partial class PauseMenu : MonoBehaviour
    {
        public TMP_FontAsset font;
        public Sprite rounded;
        public Camera targetCamera;

        public static bool IsOpen { get; private set; }

        /// <summary>True in the transparent overlay (a TransparentOverlay in the scene): the menu leaves out
        /// what only the 3D desktop has (wallpaper, room, resolution, display mode, camera, shadows, ambient occlusion).</summary>
        public static bool OverlayMode { get; private set; }

        /// <summary>Opens the menu (e.g. from the avatar's right-click menu).</summary>
        public static void OpenMenu() => OpenMenu(false);

        /// <summary>Opens the menu; avatarTab: on the Avatar tab (to choose a .vrm).</summary>
        public static void OpenMenu(bool avatarTab)
        {
            var menu = FindAnyObjectByType<PauseMenu>();
            if (menu == null) return;
            if (avatarTab) menu.tab = Tab.Avatar;
            if (!IsOpen) { SoundFX.Play(Sfx.Click); menu.SetOpen(true); }
            else if (avatarTab) menu.ShowTab(Tab.Avatar);
        }

        // Supports "Enter Play Mode" without domain reload (the Unity 6.6 default).
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { IsOpen = false; }

        // ------------------------------------------------------------------ options
        enum AAMode { Off, FXAA, SMAA, TAA, MSAA2x, MSAA4x, MSAA8x }

        static readonly string[] AANames = { "Off", "FXAA", "SMAA", "TAA", "MSAA 2x", "MSAA 4x", "MSAA 8x" };
        static readonly string[] AAHints =
        {
            "No anti-aliasing. Fastest, but edges look jagged.",
            "Fast Approximate AA: a quick post-process pass. Cheapest smoothing, slightly soft image.",
            "Subpixel Morphological AA: post-process edge smoothing, sharper than FXAA.",
            "Temporal AA: smooths edges and shimmer over several frames. Can ghost during fast motion.",
            "Multisample AA, 2 samples: smooths geometry edges.",
            "Multisample AA, 4 samples: smooth geometry edges with a sharp image. Default.",
            "Multisample AA, 8 samples: smoothest geometry edges, most expensive."
        };
        static readonly string[] DisplayNames = { "Borderless", "Exclusive", "Windowed" };
        static readonly string[] FrameRateNames = { "30 FPS", "60 FPS", "Unlimited" };
        static readonly int[] FrameRateCaps = { 30, 60, -1 }; // -1 = unlimited
        static readonly FullScreenMode[] DisplayModes = { FullScreenMode.FullScreenWindow, FullScreenMode.ExclusiveFullScreen, FullScreenMode.Windowed };
        static readonly string[] ShadowNames = { "Off", "Low", "Medium", "High" };
        static readonly int[] ShadowResolutions = { 0, 1024, 2048, 4096 };
        const int MinFov = 30, MaxFov = 75, FovStep = 5;
        const float MinGamma = 0.70f, MaxGamma = 1.30f;

        static readonly Color PanelColor = new Color(0.09f, 0.11f, 0.17f, 0.95f);
        static readonly Color TextColor = new Color(0.95f, 0.96f, 0.98f);
        static readonly Color SubtleText = new Color(0.68f, 0.72f, 0.80f);
        static readonly Color AccentColor = new Color(0.16f, 0.50f, 0.95f);
        static readonly Color NeutralColor = new Color(0.24f, 0.28f, 0.37f);
        static readonly Color ExitColor = new Color(0.80f, 0.24f, 0.24f);

        GameObject menuRoot, settingsPage, wallpaperPage, avatarPage, chatPage;
        RectTransform panelRect;
        Image settingsTab, wallpaperTab, avatarTab, chatTab;
        enum Tab { Settings, Wallpaper, Avatar, Chat }
        Tab tab = Tab.Settings;
        const float SettingsWidth = 700f, WallpaperWidth = 1240f;
        TextMeshProUGUI aaValue, aaHint, resolutionValue, displayValue, frameRateValue, shadowValue, aoValue, fovValue, swayValue, weatherValue, peekValue, wallsValue, floorIconsValue, soundValue, clickValue, gammaValue;

        int aaMode, shadowQuality, aoLevel, fov, displayMode, resolutionIndex, frameRateMode;
        float gamma = 1f;
        Slider gammaSlider;
        float settingsHeight = 900f, wallpaperHeight = 952f, avatarHeight = 900f, chatHeight = 400f;
        TextMeshProUGUI thinkValue, thinkHint;
        bool avatarThinking;
        bool IsDefaultGamma => Mathf.Abs(gamma - 1f) < 0.005f;
        Volume gammaVolume;
        VolumeProfile gammaProfile;
        LiftGammaGain gammaOverride;
        bool sway, walls, floorIcons, sounds, clickSound, peeking;
        int weather;
        static readonly string[] WeatherNames = { "Off", "Snow", "Petals" };
        readonly List<Vector2Int> resolutions = new List<Vector2Int>();

        UniversalRenderPipelineAsset urpAsset;
        Light keyLight;
        int originalMsaa = 1, originalShadowResolution = 2048;
        LightShadows originalLightShadows = LightShadows.Soft;

        void Awake()
        {
            OverlayMode = FindAnyObjectByType<TransparentOverlay>() != null;
            if (targetCamera == null) targetCamera = Camera.main;
            if (font == null)
            {
                try { font = TMP_Settings.defaultFontAsset; } catch (Exception) { }
            }
            urpAsset = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (urpAsset != null)
            {
                originalMsaa = urpAsset.msaaSampleCount;
                originalShadowResolution = urpAsset.mainLightShadowmapResolution;
            }
            keyLight = RenderSettings.sun;
            if (keyLight == null)
            {
                var any = FindAnyObjectByType<Light>();
                if (any != null && any.type == LightType.Directional) keyLight = any;
            }
            if (keyLight != null) originalLightShadows = keyLight.shadows;

            wallpaper = DesktopWallpaper.Find();
            avatar = DesktopAvatar.Find(); // shows the saved avatar at startup
            avatar.Changed += OnAvatarChanged;
            if (wallpaper != null) wallpaper.RestoreSaved(); // so the menu shows the right name from the start
            LoadSettings();
            EnsureEventSystem();
            BuildUI();
            ApplyAll(applyDisplay: true);
            SetOpen(false);
        }

        void OnDestroy()
        {
            if (gammaProfile != null) Destroy(gammaProfile);
            if (avatar != null) avatar.Changed -= OnAvatarChanged;
#if UNITY_EDITOR
            // MSAA and shadow resolution live on the URP asset; don't leave play-mode changes in the project.
            if (urpAsset != null)
            {
                urpAsset.msaaSampleCount = originalMsaa;
                urpAsset.mainLightShadowmapResolution = originalShadowResolution;
            }
            AmbientOcclusion.Restore(); // the effect's settings live on the renderer asset too
#endif
            IsOpen = false;
        }

        void Update()
        {
            if (DesktopInput.EscapePressedThisFrame && !AvatarChat.UsesEscape) // Esc closes the avatar's chat first
            {
                SoundFX.Play(Sfx.Click);
                SetOpen(!IsOpen);
            }
            if (PickerOpen) UpdatePicker();
            if (IsOpen && tab == Tab.Avatar) UpdateAvatars();
        }

        void SetOpen(bool open)
        {
            IsOpen = open;
            if (menuRoot != null) menuRoot.SetActive(open);
            if (open)
            {
                Cursor.visible = true;
                ShowTab(tab); // reopens on the last tab (the Wallpaper tab rescans your pictures)
            }
            else
            {
                ClearPictures();
                ClearAvatars();
                DesktopSettings.Save(); // e.g. the gamma slider, which doesn't save on every move
            }
        }

        void ShowTab(Tab t)
        {
            tab = t;
            if (settingsPage == null) return;
            settingsPage.SetActive(t == Tab.Settings);
            wallpaperPage.SetActive(t == Tab.Wallpaper);
            avatarPage.SetActive(t == Tab.Avatar);
            chatPage.SetActive(t == Tab.Chat);
            panelRect.sizeDelta = t == Tab.Settings ? new Vector2(SettingsWidth, settingsHeight)
                : t == Tab.Chat ? new Vector2(SettingsWidth, chatHeight)
                : new Vector2(WallpaperWidth, t == Tab.Wallpaper ? wallpaperHeight : avatarHeight);
            settingsTab.color = t == Tab.Settings ? AccentColor : NeutralColor;
            wallpaperTab.color = t == Tab.Wallpaper ? AccentColor : NeutralColor;
            avatarTab.color = t == Tab.Avatar ? AccentColor : NeutralColor;
            chatTab.color = t == Tab.Chat ? AccentColor : NeutralColor;
            if (t == Tab.Wallpaper && IsOpen) LoadPictures();
            else ClearPictures();
            if (t == Tab.Avatar && IsOpen) LoadAvatars();
            else ClearAvatars();
            RefreshValues();
        }

        // ================================================================== settings

        void LoadSettings()
        {
            aaMode = Mathf.Clamp(DesktopSettings.AntiAliasing, 0, AANames.Length - 1);
            shadowQuality = Mathf.Clamp(DesktopSettings.ShadowQuality, 0, ShadowNames.Length - 1);
            aoLevel = Mathf.Clamp(DesktopSettings.AmbientOcclusion, 0, AmbientOcclusion.Names.Length - 1);
            if (OverlayMode) aoLevel = 0; // nothing for it to shade but her
            fov = Mathf.Clamp(DesktopSettings.FieldOfView, MinFov, MaxFov);
            gamma = Mathf.Clamp(DesktopSettings.Gamma, MinGamma, MaxGamma);
            sway = DesktopSettings.CameraSway;
            walls = DesktopSettings.Walls;
            weather = Mathf.Clamp(DesktopSettings.Weather, 0, WeatherNames.Length - 1);
            peeking = DesktopSettings.Peeking;
            floorIcons = DesktopSettings.FloorDesktopIcons;
            avatarThinking = DesktopSettings.AvatarThinking;
            sounds = DesktopSettings.Sounds;
            clickSound = DesktopSettings.ClickSound;
            displayMode = Mathf.Clamp(DesktopSettings.DisplayMode, 0, DisplayModes.Length - 1);
            frameRateMode = Array.IndexOf(FrameRateCaps, DesktopSettings.FrameRateLimit);
            if (frameRateMode < 0) frameRateMode = Array.IndexOf(FrameRateCaps, 60);

            // Distinct screen sizes the monitor supports, smallest first.
            resolutions.Clear();
            foreach (var r in Screen.resolutions)
            {
                var size = new Vector2Int(r.width, r.height);
                if (!resolutions.Contains(size)) resolutions.Add(size);
            }
            if (resolutions.Count == 0) resolutions.Add(new Vector2Int(Screen.width, Screen.height));
            resolutions.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.y.CompareTo(b.y));

            var wanted = DesktopSettings.ResolutionWidth > 0
                ? new Vector2Int(DesktopSettings.ResolutionWidth, DesktopSettings.ResolutionHeight)
                : new Vector2Int(Screen.width, Screen.height);
            resolutionIndex = resolutions.IndexOf(wanted);
            if (resolutionIndex < 0) resolutionIndex = resolutions.Count - 1;
        }

        void SaveSettings()
        {
            DesktopSettings.AntiAliasing = aaMode;
            DesktopSettings.ShadowQuality = shadowQuality;
            DesktopSettings.AmbientOcclusion = aoLevel;
            DesktopSettings.FieldOfView = fov;
            DesktopSettings.Gamma = gamma;
            DesktopSettings.CameraSway = sway;
            DesktopSettings.Walls = walls;
            DesktopSettings.Weather = weather;
            DesktopSettings.Peeking = peeking;
            DesktopSettings.FloorDesktopIcons = floorIcons;
            DesktopSettings.AvatarThinking = avatarThinking;
            DesktopSettings.Sounds = sounds;
            DesktopSettings.ClickSound = clickSound;
            DesktopSettings.DisplayMode = displayMode;
            DesktopSettings.FrameRateLimit = FrameRateCaps[frameRateMode];
            DesktopSettings.Save();
        }

        void ApplyAll(bool applyDisplay)
        {
            ApplyAntiAliasing();
            ApplyShadows();
            AmbientOcclusion.Apply(aoLevel);
            DesktopWalls.SetEnabled(walls);
            ApplyCamera();
            ApplyGamma();
            ApplyFrameRate();
            SoundFX.Enabled = sounds;
            SoundFX.ClickEnabled = clickSound;
            if (applyDisplay && !Application.isEditor && DesktopSettings.ResolutionWidth > 0) ApplyDisplay();
            RefreshValues();
        }

        void ApplyAntiAliasing()
        {
            var m = (AAMode)aaMode;
            int msaa = m == AAMode.MSAA2x ? 2 : m == AAMode.MSAA4x ? 4 : m == AAMode.MSAA8x ? 8 : 1;

            // MSAA and the post-process modes are exclusive (URP turns TAA off whenever MSAA is on).
            if (urpAsset != null) urpAsset.msaaSampleCount = msaa;
            if (targetCamera != null)
            {
                targetCamera.allowMSAA = msaa > 1;
                var data = targetCamera.GetUniversalAdditionalCameraData();
                data.antialiasing =
                    m == AAMode.FXAA ? AntialiasingMode.FastApproximateAntialiasing :
                    m == AAMode.SMAA ? AntialiasingMode.SubpixelMorphologicalAntiAliasing :
                    m == AAMode.TAA ? AntialiasingMode.TemporalAntiAliasing :
                    AntialiasingMode.None;
                data.antialiasingQuality = AntialiasingQuality.High;
                // Post-processing is needed for FXAA/SMAA/TAA, for a gamma other than the default, and for bloom.
                data.renderPostProcessing = data.antialiasing != AntialiasingMode.None || !IsDefaultGamma || SceneBloom.NeedsPostProcessing;
            }
        }

        void ApplyShadows()
        {
            if (keyLight != null) keyLight.shadows = shadowQuality == 0 ? LightShadows.None : (originalLightShadows == LightShadows.None ? LightShadows.Soft : originalLightShadows);
            if (urpAsset != null && shadowQuality > 0) urpAsset.mainLightShadowmapResolution = ShadowResolutions[shadowQuality];
        }

        // Gamma through a global post-processing volume (URP Lift, Gamma, Gain). Higher = brighter midtones.
        void ApplyGamma()
        {
            if (gammaProfile == null)
            {
                gammaProfile = ScriptableObject.CreateInstance<VolumeProfile>();
                gammaProfile.name = "Gamma (runtime)";
                gammaOverride = gammaProfile.Add<LiftGammaGain>(true);
                var go = new GameObject("Gamma Volume");
                go.transform.SetParent(transform, false);
                gammaVolume = go.AddComponent<Volume>();
                gammaVolume.isGlobal = true;
                gammaVolume.priority = 10f;
                gammaVolume.sharedProfile = gammaProfile;
            }
            gammaOverride.gamma.Override(new Vector4(1f, 1f, 1f, gamma - 1f));
            gammaVolume.enabled = !IsDefaultGamma;
            ApplyAntiAliasing(); // turns post-processing on or off as needed
        }

        void ApplyCamera()
        {
            if (targetCamera == null) return;
            targetCamera.fieldOfView = fov;
            var orbit = targetCamera.GetComponent<OrbitCameraController>();
            if (orbit != null) orbit.idleSway = sway;
        }

        void ApplyDisplay()
        {
            var size = resolutions[Mathf.Clamp(resolutionIndex, 0, resolutions.Count - 1)];
            Screen.SetResolution(size.x, size.y, DisplayModes[displayMode]);
            DesktopSettings.ResolutionWidth = size.x;
            DesktopSettings.ResolutionHeight = size.y;
            DesktopSettings.Save();
        }

        void Change(ref int value, int delta, int count)
        {
            value = (value + delta + count) % count;
        }

        void RefreshValues()
        {
            if (aaValue == null) return;
            aaValue.text = AANames[aaMode];
            aaHint.text = AAHints[aaMode];
            var size = resolutions[Mathf.Clamp(resolutionIndex, 0, resolutions.Count - 1)];
            resolutionValue.text = size.x + " x " + size.y;
            displayValue.text = DisplayNames[displayMode];
            frameRateValue.text = FrameRateNames[frameRateMode];
            shadowValue.text = ShadowNames[shadowQuality] + (shadowQuality > 0 ? "  (" + ShadowResolutions[shadowQuality] + ")" : "");
            aoValue.text = AmbientOcclusion.Available ? AmbientOcclusion.Names[aoLevel] : "Not set up";
            fovValue.text = fov + "°";
            gammaValue.text = gamma.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
            if (gammaSlider != null) gammaSlider.SetValueWithoutNotify(gamma);
            swayValue.text = sway ? "On" : "Off";
            wallsValue.text = walls ? "On" : "Off";
            weatherValue.text = WeatherNames[weather];
            peekValue.text = peeking ? "On" : "Off";
            floorIconsValue.text = floorIcons ? "On" : "Off";
            thinkValue.text = avatarThinking ? "On" : "Off";
            thinkHint.text = avatarThinking
                ? "She reasons before answering. Smarter, but much slower (minutes on a small GPU). Replies stop after about 1500 tokens."
                : "She answers straight away. Much faster. Replies stop after about 300 tokens.";
            soundValue.text = sounds ? "On" : "Off";
            clickValue.text = clickSound ? "On" : "Off";
        }

        // Each selector applies and saves immediately.
        void StepAA(int d) { Change(ref aaMode, d, AANames.Length); ApplyAntiAliasing(); Saved(); }
        void StepShadows(int d) { Change(ref shadowQuality, d, ShadowNames.Length); ApplyShadows(); Saved(); }
        void StepAO(int d) { Change(ref aoLevel, d, AmbientOcclusion.Names.Length); AmbientOcclusion.Apply(aoLevel); Saved(); }
        void StepFov(int d) { fov = Mathf.Clamp(fov + d * FovStep, MinFov, MaxFov); ApplyCamera(); Saved(); }
        // Slider: applies live while dragging; saved when the menu closes.
        void SetGamma(float value)
        {
            gamma = Mathf.Round(Mathf.Clamp(value, MinGamma, MaxGamma) * 100f) / 100f;
            if (Mathf.Abs(gamma - 1f) < 0.015f) gamma = 1f; // snaps to the default near the middle
            ApplyGamma();
            gammaValue.text = gamma.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
            DesktopSettings.Gamma = gamma;
        }
        void ToggleSway(int d) { sway = !sway; ApplyCamera(); Saved(); }
        void StepWeather(int d) { Change(ref weather, d, WeatherNames.Length); WeatherOverlay.SetKind(weather); Saved(); }
        void TogglePeeking(int d) { peeking = !peeking; AvatarPeek.Enabled = peeking; Saved(); }

        void ToggleWalls(int d) { walls = !walls; DesktopWalls.SetEnabled(walls); Saved(); RefreshPictureTarget(); }
        void ToggleFloorIcons(int d) { floorIcons = !floorIcons; DesktopSettings.FloorDesktopIcons = floorIcons; DesktopWalls.SetFloorIconsVisible(floorIcons); Saved(); }
        // Read when her next reply starts (a reply already coming isn't changed).
        void ToggleThinking(int d) { avatarThinking = !avatarThinking; DesktopSettings.AvatarThinking = avatarThinking; Saved(); }
        void ToggleSounds(int d) { sounds = !sounds; SoundFX.Enabled = sounds; Saved(); }
        void ToggleClick(int d) { clickSound = !clickSound; SoundFX.ClickEnabled = clickSound; Saved(); }
        void StepResolution(int d) { Change(ref resolutionIndex, d, resolutions.Count); ApplyDisplay(); Saved(); }
        void StepDisplay(int d) { Change(ref displayMode, d, DisplayModes.Length); ApplyDisplay(); Saved(); }
        void StepFrameRate(int d) { Change(ref frameRateMode, d, FrameRateNames.Length); ApplyFrameRate(); Saved(); }

        // 30 / 60 FPS: at most that many frames a second (less heat and fan noise). Unlimited: as fast as the
        // GPU can. V-Sync is off for all, so the cap is exactly what's chosen here (the quality level had V-Sync on).
        void ApplyFrameRate()
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = FrameRateCaps[frameRateMode];
        }

        void Saved()
        {
            SaveSettings();
            RefreshValues();
        }

        static void ExitApp()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        // ================================================================== UI

        void EnsureEventSystem()
        {
            if (FindAnyObjectByType<EventSystem>() != null) return;
            var es = new GameObject("EventSystem", typeof(EventSystem));
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
            es.AddComponent<InputSystemUIInputModule>();
#else
            es.AddComponent<StandaloneInputModule>();
#endif
        }

        void BuildUI()
        {
            menuRoot = new GameObject("Menu Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            menuRoot.transform.SetParent(transform, false);
            var canvas = menuRoot.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 100;
            var scaler = menuRoot.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 1f; // scale by height so the tall panel always fits
            var root = (RectTransform)menuRoot.transform;

            var dim = Img(root, "Dim", Vector2.zero, Vector2.zero, new Color(0f, 0f, 0f, 0.5f), false);
            dim.raycastTarget = true; // blocks clicks to anything behind the menu
            var drt = dim.rectTransform;
            drt.anchorMin = Vector2.zero;
            drt.anchorMax = Vector2.one;
            drt.offsetMin = Vector2.zero;
            drt.offsetMax = Vector2.zero;

            var panelImage = Img(root, "Panel", Vector2.zero, new Vector2(SettingsWidth, settingsHeight), PanelColor, true);
            panelRect = panelImage.rectTransform;

            // Everything is laid out from the panel's top edge down, and the panel's height is set to
            // fit what's on the current tab.
            var header = (RectTransform)Page(panelRect, "Header").transform;
            float y = -20f;
            Label(header, "Title", new Vector2(0, Take(ref y, 56f)), new Vector2(620, 56), "Menu", 40, TextColor, TextAlignmentOptions.Center, FontStyles.Bold);
            y -= 4f;
            float tabsY = Take(ref y, 44f);
            // Four tabs, sized to fit inside the narrowest panel (Settings and Chat, 700 wide).
            settingsTab = (Image)MakeButton(header, "Settings Tab", new Vector2(-246, tabsY), new Vector2(156, 44), "Settings", AccentColor, () => ShowTab(Tab.Settings), 20).targetGraphic;
            wallpaperTab = (Image)MakeButton(header, "Wallpaper Tab", new Vector2(-82, tabsY), new Vector2(156, 44), "Wallpaper", NeutralColor, () => ShowTab(Tab.Wallpaper), 20).targetGraphic;
            avatarTab = (Image)MakeButton(header, "Avatar Tab", new Vector2(82, tabsY), new Vector2(156, 44), "Avatar", NeutralColor, () => ShowTab(Tab.Avatar), 20).targetGraphic;
            chatTab = (Image)MakeButton(header, "Chat Tab", new Vector2(246, tabsY), new Vector2(156, 44), "Chat", NeutralColor, () => ShowTab(Tab.Chat), 20).targetGraphic;
            if (OverlayMode)
            {
                // No wallpaper or room in the overlay: three tabs, centred.
                wallpaperTab.gameObject.SetActive(false);
                settingsTab.rectTransform.anchoredPosition = new Vector2(-164, tabsY);
                avatarTab.rectTransform.anchoredPosition = new Vector2(0, tabsY);
                chatTab.rectTransform.anchoredPosition = new Vector2(164, tabsY);
            }
            y -= 20f;
            float contentTop = y;

            settingsPage = Page(panelRect, "Settings Page");
            wallpaperPage = Page(panelRect, "Wallpaper Page");
            avatarPage = Page(panelRect, "Avatar Page");
            chatPage = Page(panelRect, "Chat Page");
            var panel = (RectTransform)settingsPage.transform;
            MakeButton(panel, "Resume", new Vector2(0, Take(ref y, 56f)), new Vector2(600, 56), "Resume", AccentColor, () => SetOpen(false));
            y -= 14f;

            const float row = 48f, gap = 10f;
            aaValue = SelectorRow(panel, "Anti-aliasing", Take(ref y, row), StepAA);
            aaHint = Label(panel, "AA Hint", new Vector2(0, Take(ref y, 44f)), new Vector2(600, 44), "", 16, SubtleText, TextAlignmentOptions.Center);
            aaHint.textWrappingMode = TextWrappingModes.Normal;
            y -= gap;
            // Rows that only the 3D desktop uses are built into a hidden holder in the overlay (so the code
            // that updates them still works) and take no space.
            var hidden = (RectTransform)Page(panelRect, "Hidden (overlay)").transform;
            hidden.gameObject.SetActive(false);
            bool desk = !OverlayMode;
            RectTransform In(bool show) => show ? panel : hidden;
            float At(bool show) => show ? Take(ref y, row) : 0f;
            void Gap(bool show) { if (show) y -= gap; }
            resolutionValue = SelectorRow(In(desk), "Resolution", At(desk), StepResolution); Gap(desk);
            displayValue = SelectorRow(In(desk), "Display mode", At(desk), StepDisplay); Gap(desk);
            frameRateValue = SelectorRow(panel, "Frame rate", Take(ref y, row), StepFrameRate); y -= gap;
            shadowValue = SelectorRow(In(desk), "Shadow quality", At(desk), StepShadows); Gap(desk);
            aoValue = SelectorRow(In(desk), "Ambient occlusion", At(desk), StepAO); Gap(desk);
            gammaValue = SliderRow(panel, "Gamma", Take(ref y, row), MinGamma, MaxGamma, gamma, SetGamma, out gammaSlider); y -= gap;
            fovValue = SelectorRow(In(desk), "Field of view", At(desk), StepFov); Gap(desk);
            swayValue = SelectorRow(In(desk), "Camera sway", At(desk), ToggleSway); Gap(desk);
            soundValue = SelectorRow(panel, "Sounds", Take(ref y, row), ToggleSounds); y -= gap;
            clickValue = SelectorRow(panel, "Click sound", Take(ref y, row), ToggleClick);
            // The overlay's extras (only in the overlay). Snow is on her right-click menu instead.
            bool ov = OverlayMode;
            if (ov) y -= gap;
            weatherValue = SelectorRow(hidden, "Weather", 0f, StepWeather);
            peekValue = SelectorRow(In(ov), "Peeking", ov ? Take(ref y, row) : 0f, TogglePeeking);
            y -= 18f;

            if (Application.isEditor && !OverlayMode)
            {
                Label(panel, "Editor Note", new Vector2(0, Take(ref y, 30f)), new Vector2(600, 30), "Resolution and display mode take effect in the built app.", 15, SubtleText, TextAlignmentOptions.Center);
                y -= 12f;
            }
            MakeButton(panel, "Exit", new Vector2(0, Take(ref y, 60f)), new Vector2(600, 60), "Exit", ExitColor, ExitApp);
            settingsHeight = -y + 24f;

            wallpaperHeight = BuildWallpaperPage((RectTransform)wallpaperPage.transform, contentTop) + 24f;
            avatarHeight = BuildAvatarPage((RectTransform)avatarPage.transform, contentTop) + 24f;
            chatHeight = BuildChatPage((RectTransform)chatPage.transform, contentTop) + 24f;
            ShowTab(Tab.Settings);
        }

        // The Chat tab: options for talking to the avatar (Ollama). Laid out down from 'y'.
        float BuildChatPage(RectTransform panel, float y)
        {
            MakeButton(panel, "Resume", new Vector2(0, Take(ref y, 56f)), new Vector2(600, 56), "Resume", AccentColor, () => SetOpen(false));
            y -= 14f;
            thinkValue = SelectorRow(panel, "Thinking", Take(ref y, 48f), ToggleThinking);
            thinkHint = Label(panel, "Thinking Hint", new Vector2(0, Take(ref y, 70f)), new Vector2(600, 70), "", 16, SubtleText, TextAlignmentOptions.Center);
            thinkHint.textWrappingMode = TextWrappingModes.Normal;
            y -= 6f;
            Label(panel, "Chat Note", new Vector2(0, Take(ref y, 30f)), new Vector2(600, 30), "For the avatar's chat (right-click her > Chat).", 15, SubtleText, TextAlignmentOptions.Center);
            return -y;
        }

        // Reserves 'height' below the cursor y (measured down from the panel top) and returns its centre.
        static float Take(ref float y, float height)
        {
            float center = y - height * 0.5f;
            y -= height;
            return center;
        }

        // "Label   [=====o----]  1.00" row.
        TextMeshProUGUI SliderRow(RectTransform panel, string label, float y, float min, float max, float value, UnityAction<float> onChange, out Slider slider)
        {
            Label(panel, label + " Label", new Vector2(-160, y), new Vector2(300, 48), label, 23, TextColor, TextAlignmentOptions.Left);

            var go = new GameObject(label + " Slider", typeof(RectTransform), typeof(Slider));
            var rt = (RectTransform)go.transform;
            rt.SetParent(panel, false);
            rt.anchoredPosition = new Vector2(150, y);
            rt.sizeDelta = new Vector2(230, 28);

            var track = Img(rt, "Track", Vector2.zero, Vector2.zero, NeutralColor, false);
            Stretch(track.rectTransform, new Vector2(0, 0.35f), new Vector2(1, 0.65f));
            var fillArea = new GameObject("Fill Area", typeof(RectTransform)).GetComponent<RectTransform>();
            fillArea.SetParent(rt, false);
            Stretch(fillArea, new Vector2(0, 0.35f), new Vector2(1, 0.65f));
            fillArea.offsetMin = new Vector2(4, 0);
            fillArea.offsetMax = new Vector2(-12, 0);
            var fill = Img(fillArea, "Fill", Vector2.zero, Vector2.zero, AccentColor, false);
            Stretch(fill.rectTransform, Vector2.zero, Vector2.one);
            fill.rectTransform.sizeDelta = new Vector2(10, 0);
            var handleArea = new GameObject("Handle Area", typeof(RectTransform)).GetComponent<RectTransform>();
            handleArea.SetParent(rt, false);
            Stretch(handleArea, Vector2.zero, Vector2.one);
            handleArea.offsetMin = new Vector2(12, 0);
            handleArea.offsetMax = new Vector2(-12, 0);
            var handle = Img(handleArea, "Handle", Vector2.zero, Vector2.zero, Color.white, true);
            handle.rectTransform.anchorMin = new Vector2(0, 0);
            handle.rectTransform.anchorMax = new Vector2(0, 1);
            handle.rectTransform.sizeDelta = new Vector2(24, 4);
            handle.raycastTarget = true;

            slider = go.GetComponent<Slider>();
            slider.fillRect = fill.rectTransform;
            slider.handleRect = handle.rectTransform;
            slider.targetGraphic = handle;
            slider.direction = Slider.Direction.LeftToRight;
            slider.minValue = min;
            slider.maxValue = max;
            slider.navigation = new Navigation { mode = Navigation.Mode.None };
            slider.SetValueWithoutNotify(value);
            slider.onValueChanged.AddListener(onChange);
            track.raycastTarget = true; // clicking the track jumps there

            return Label(panel, label + " Value", new Vector2(310, y), new Vector2(70, 50), "", 21, TextColor, TextAlignmentOptions.Center, FontStyles.Bold);
        }

        static void Stretch(RectTransform rt, Vector2 min, Vector2 max)
        {
            rt.anchorMin = min;
            rt.anchorMax = max;
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = Vector2.zero;
        }

        // An empty container pinned to the panel's top centre: children use y measured down from the top.
        static GameObject Page(RectTransform panel, string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(panel, false);
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 1f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = Vector2.zero;
            return go;
        }

        // "Label   <  value  >" row. step(-1) / step(+1) are called by the arrows.
        TextMeshProUGUI SelectorRow(RectTransform panel, string label, float y, Action<int> step)
        {
            Label(panel, label + " Label", new Vector2(-160, y), new Vector2(300, 48), label, 23, TextColor, TextAlignmentOptions.Left);
            MakeButton(panel, label + " Previous", new Vector2(62, y), new Vector2(50, 50), "<", NeutralColor, () => step(-1));
            var value = Label(panel, label + " Value", new Vector2(190, y), new Vector2(200, 50), "", 21, TextColor, TextAlignmentOptions.Center, FontStyles.Bold);
            MakeButton(panel, label + " Next", new Vector2(318, y), new Vector2(50, 50), ">", NeutralColor, () => step(1));
            return value;
        }

        Image Img(RectTransform parent, string name, Vector2 pos, Vector2 size, Color color, bool roundedShape)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            var img = go.GetComponent<Image>();
            img.color = color;
            img.raycastTarget = false;
            if (roundedShape && rounded != null)
            {
                img.sprite = rounded;
                img.type = Image.Type.Sliced;
                img.pixelsPerUnitMultiplier = 0.4f; // larger corner radius
            }
            return img;
        }

        TextMeshProUGUI Label(RectTransform parent, string name, Vector2 pos, Vector2 size, string text, float fontSize, Color color,
            TextAlignmentOptions align, FontStyles style = FontStyles.Normal)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            var t = go.AddComponent<TextMeshProUGUI>();
            if (font != null) t.font = font;
            t.text = text;
            t.fontSize = fontSize;
            t.color = color;
            t.alignment = align;
            t.fontStyle = style;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.raycastTarget = false;
            return t;
        }

        Button MakeButton(RectTransform parent, string name, Vector2 pos, Vector2 size, string text, Color color, UnityAction onClick, float fontSize = 24)
        {
            var img = Img(parent, name, pos, size, color, true);
            img.raycastTarget = true;
            var button = img.gameObject.AddComponent<Button>();
            button.targetGraphic = img;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            var colors = button.colors;
            colors.normalColor = new Color(0.88f, 0.88f, 0.88f);
            colors.highlightedColor = Color.white;
            colors.pressedColor = new Color(0.70f, 0.70f, 0.70f);
            colors.selectedColor = colors.normalColor;
            colors.colorMultiplier = 1.15f;
            button.colors = colors;
            button.onClick.AddListener(() => SoundFX.Play(Sfx.Click));
            button.onClick.AddListener(onClick);
            Label(img.rectTransform, "Text", Vector2.zero, size, text, fontSize, Color.white, TextAlignmentOptions.Center, FontStyles.Bold);
            return button;
        }
    }
}
