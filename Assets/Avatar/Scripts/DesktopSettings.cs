using UnityEngine;

namespace WindowsDesktopScene
{
    /// <summary>Settings from the Esc menu, saved between runs (PlayerPrefs).</summary>
    public static class DesktopSettings
    {
        const string Prefix = "WindowsDesktopScene.";

        /// <summary>Index into the Esc menu's anti-aliasing list (default MSAA 4x).</summary>
        public static int AntiAliasing { get => GetInt("AntiAliasing", 5); set => SetInt("AntiAliasing", value); }

        /// <summary>Screen space ambient occlusion: 0 Off, 1 Low, 2 High.</summary>
        public static int AmbientOcclusion { get => GetInt("AmbientOcclusion", 2); set => SetInt("AmbientOcclusion", value); }

        /// <summary>0 Off, 1 Low (1024), 2 Medium (2048), 3 High (4096).</summary>
        public static int ShadowQuality { get => GetInt("ShadowQuality", 3); set => SetInt("ShadowQuality", value); }

        /// <summary>Gamma, 0.70 .. 1.30 (1 = default). Falls back to the older stepped setting.</summary>
        public static float Gamma
        {
            get => PlayerPrefs.GetFloat(Prefix + "GammaValue", 1f + GetInt("Gamma", 0) * 0.05f);
            set => PlayerPrefs.SetFloat(Prefix + "GammaValue", value);
        }

        public static int FieldOfView { get => GetInt("FieldOfView", 45); set => SetInt("FieldOfView", value); }
        public static bool CameraSway { get => GetInt("CameraSway", 1) != 0; set => SetInt("CameraSway", value ? 1 : 0); }
        /// <summary>Walls along the desktop's edges (off by default).</summary>
        public static bool Walls { get => GetInt("Walls", 0) != 0; set => SetInt("Walls", value ? 1 : 0); }
        /// <summary>Your real desktop's icons on the room's floor (on by default; only with the walls on).</summary>
        public static bool FloorDesktopIcons { get => GetInt("FloorDesktopIcons", 1) != 0; set => SetInt("FloorDesktopIcons", value ? 1 : 0); }
        public static bool Sounds { get => GetInt("Sounds", 1) != 0; set => SetInt("Sounds", value ? 1 : 0); }
        public static bool ClickSound { get => GetInt("ClickSound", 1) != 0; set => SetInt("ClickSound", value ? 1 : 0); }
        /// <summary>Frame-rate cap in frames per second (e.g. 30 or 60); -1 = unlimited. Falls back to the
        /// older setting ("FrameRate": 0 = 60 FPS, 1 = unlimited).</summary>
        public static int FrameRateLimit
        {
            get => GetInt("FrameRateLimit", GetInt("FrameRate", 0) == 1 ? -1 : 60);
            set => SetInt("FrameRateLimit", value);
        }

        /// <summary>Full path of the chosen wallpaper image; empty means the built-in wallpaper.</summary>
        public static string WallpaperPath { get => PlayerPrefs.GetString(Prefix + "WallpaperPath", ""); set => PlayerPrefs.SetString(Prefix + "WallpaperPath", value ?? ""); }

        /// <summary>0 borderless fullscreen, 1 exclusive fullscreen, 2 windowed.</summary>
        public static int DisplayMode { get => GetInt("DisplayMode", 0); set => SetInt("DisplayMode", value); }

        /// <summary>Saved resolution; 0 means "use the current one".</summary>
        public static int ResolutionWidth { get => GetInt("ResolutionWidth", 0); set => SetInt("ResolutionWidth", value); }
        public static int ResolutionHeight { get => GetInt("ResolutionHeight", 0); set => SetInt("ResolutionHeight", value); }

        /// <summary>Full path of the chosen .vrm avatar; empty means none.</summary>
        public static string AvatarPath { get => PlayerPrefs.GetString(Prefix + "AvatarPath", ""); set => PlayerPrefs.SetString(Prefix + "AvatarPath", value ?? ""); }
        /// <summary>Where the avatar stands (world units); NaN until it has been moved.</summary>
        public static float AvatarX { get => PlayerPrefs.GetFloat(Prefix + "AvatarX", float.NaN); set => PlayerPrefs.SetFloat(Prefix + "AvatarX", value); }
        /// <summary>Where the avatar stands: 0 the desktop, -1 the left wall, 1 the right wall, 2 the room's floor
        /// (when the walls are on). On a wall, AvatarX is her place along it; on the floor, AvatarX and AvatarZ.</summary>
        public static int AvatarWall { get => GetInt("AvatarWall", 0); set => SetInt("AvatarWall", value); }
        public static float AvatarZ { get => PlayerPrefs.GetFloat(Prefix + "AvatarZ", float.NaN); set => PlayerPrefs.SetFloat(Prefix + "AvatarZ", value); }
        public static float AvatarY { get => PlayerPrefs.GetFloat(Prefix + "AvatarY", float.NaN); set => PlayerPrefs.SetFloat(Prefix + "AvatarY", value); }

        /// <summary>Let the avatar's model reason ("think") before answering. Off by default: much faster.</summary>
        public static bool AvatarThinking { get => GetInt("AvatarThinking", 0) != 0; set => SetInt("AvatarThinking", value ? 1 : 0); }

        public static string ChatModel { get => PlayerPrefs.GetString(Prefix + "ChatModel", ""); set => PlayerPrefs.SetString(Prefix + "ChatModel", value ?? ""); }

        /// <summary>Picture on one of the room's surfaces (0 left wall, 1 right wall, 2 ceiling, 3 floor); empty = plain.</summary>
        public static string GetWallImage(int surface) => PlayerPrefs.GetString(Prefix + "WallImage" + surface, "");
        public static void SetWallImage(int surface, string path) => PlayerPrefs.SetString(Prefix + "WallImage" + surface, path ?? "");

        /// <summary>The overlay's weather: 0 off, 1 snow, 2 petals.</summary>
        public static int Weather { get => GetInt("Weather", 1); set => SetInt("Weather", value); }
        /// <summary>The overlay's hide-and-peek at window and screen edges.</summary>
        public static bool Peeking { get => GetInt("Peeking", 1) != 0; set => SetInt("Peeking", value ? 1 : 0); }

        public static void Save() => PlayerPrefs.Save();

        static int GetInt(string key, int fallback) => PlayerPrefs.GetInt(Prefix + key, fallback);
        static void SetInt(string key, int value) => PlayerPrefs.SetInt(Prefix + key, value);
    }
}
