using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace WindowsDesktopScene
{
    /// <summary>
    /// Turns the app into a transparent overlay over your real Windows desktop: a borderless window covering
    /// the primary monitor, always on top, with a see-through background, so only the avatar (and her menus
    /// and chat balloons) shows. Clicks pass through to the windows underneath everywhere except on her,
    /// her menus and balloons, and while the settings menu is open.
    ///
    /// The orthographic camera on this object frames the screen so that the avatar's ground (the
    /// DesktopAvatar's TaskbarTop) lines up with the top of your Windows taskbar, and her walking and
    /// dragging limits are the screen's edges. Put it on the main camera. Windows only; in the editor
    /// the window stays as it is (use a build to see the overlay).
    /// </summary>
    [DefaultExecutionOrder(-200)]
    [RequireComponent(typeof(Camera))]
    public class TransparentOverlay : MonoBehaviour
    {
        public enum Transparency
        {
            /// <summary>Real see-through background with soft edges (DWM). Needs Direct3D 11 without the flip-model swap chain (set by the project's scene builder).</summary>
            PerPixelAlpha,
            /// <summary>Fallback if the background shows black: one colour (magenta) is made invisible. Hard edges.</summary>
            ColorKey
        }

        [Tooltip("How the background is made see-through. Try ColorKey if PerPixelAlpha shows a black background on your PC.")]
        public Transparency transparency = Transparency.PerPixelAlpha;
        [Tooltip("The screen's height in world units. The avatar is about 4 units tall, so bigger = smaller avatar (16: about a quarter of the screen).")]
        public float screenHeightUnits = 16f;
        public bool alwaysOnTop = true;
        [Tooltip("Let clicks through to the windows underneath except on the avatar and her menus.")]
        public bool clickThrough = true;
        [Tooltip("Keep the app's button off the taskbar (then quit from her right-click menu > Settings > Exit).")]
        public bool hideFromTaskbar = false;

        public static TransparentOverlay Instance { get; private set; }

        /// <summary>Pixel row (from the screen's top) of the taskbar's top edge: where the avatar stands.</summary>
        public int WorkBottomPixel => workBottom > 0 ? workBottom : Screen.height;

        /// <summary>World units per screen pixel.</summary>
        public float UnitsPerPixel { get; private set; } = 0.01f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { Instance = null; }

        Camera cam;
        int screenW, screenH;          // the overlay window's size in pixels (the primary monitor)
        int workBottom;                // pixel row (from the top) of the taskbar's top edge
        float camY, halfW, halfH;
        IntPtr hwnd = IntPtr.Zero;
        bool windowReady, passingClicks;
        int setupFrames;
        float avatarCheckAt = 1.5f;   // when to make sure there's an avatar to see (seconds after start)

        void Awake()
        {
            Instance = this;
            cam = GetComponent<Camera>();
            cam.orthographic = true;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = transparency == Transparency.ColorKey ? new Color(1f, 0f, 1f, 1f) : new Color(0f, 0f, 0f, 0f);
            cam.allowHDR = false; // keeps the alpha channel (HDR targets drop it)
            var p = transform.position;
            transform.SetPositionAndRotation(new Vector3(0f, p.y, -20f), Quaternion.identity);

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            screenW = Native.GetSystemMetrics(Native.SM_CXSCREEN);
            screenH = Native.GetSystemMetrics(Native.SM_CYSCREEN);
            var work = new Native.RECT();
            workBottom = Native.SystemParametersInfo(Native.SPI_GETWORKAREA, 0, ref work, 0) ? work.bottom : screenH;
            Screen.SetResolution(screenW, screenH, FullScreenMode.Windowed);
            // The avatar's head and eyes follow the real pointer even while clicks pass through this window.
            DesktopInput.MousePositionOverride = GlobalPointer;
#endif
            Frame();

            // The overlay's extras: snow (off until her menu's Snow button), hide-and-peek at window edges,
            // and mood particles (Zs while she sleeps, notes while she dances).
            if (FindAnyObjectByType<WeatherOverlay>() == null) new GameObject("Weather").AddComponent<WeatherOverlay>();
            if (FindAnyObjectByType<AvatarPeek>() == null) new GameObject("Peek").AddComponent<AvatarPeek>();
            if (FindAnyObjectByType<MoodParticles>() == null) new GameObject("Mood Particles").AddComponent<MoodParticles>();
            AvatarPeek.Enabled = DesktopSettings.Peeking;
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (DesktopInput.MousePositionOverride == (Func<Vector2>)GlobalPointer) DesktopInput.MousePositionOverride = null;
        }

        // The camera and the avatar's limits for the current screen size.
        void Frame()
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            int w = screenW > 0 ? screenW : Screen.width, h = screenH > 0 ? screenH : Screen.height;
            int ground = workBottom > 0 ? workBottom : h;
#else
            int w = Screen.width, h = Screen.height;
            int ground = Mathf.RoundToInt(h * 0.955f); // the editor: as if there were a taskbar at the bottom
            workBottom = ground;
#endif
            if (w <= 0 || h <= 0) return;
            UnitsPerPixel = screenHeightUnits / h;
            halfH = screenHeightUnits * 0.5f;
            halfW = halfH * w / h;
            // Put the avatar's ground (TaskbarTop) on the taskbar's top edge.
            camY = DesktopAvatar.TaskbarTop - halfH + ground * UnitsPerPixel;
            cam.orthographicSize = halfH;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 100f;
            transform.position = new Vector3(0f, camY, -20f);
            DesktopAvatar.SetScreenBounds(-halfW + 0.9f, halfW - 0.9f, camY + halfH - DesktopAvatar.TargetHeight * 0.75f);
        }

        // An overlay with no avatar shows nothing, and leaves nothing to right-click for the settings. So on
        // the first run (no avatar chosen yet) show one from the avatars folder, preferring the one the 3D
        // desktop app used; with none there, or if the chosen one won't load, open Settings on the Avatar tab.
        void EnsureAvatar()
        {
            var avatar = DesktopAvatar.Instance;
            if (avatar == null || avatar.HasAvatar || avatar.IsLoading) return;
            if (string.IsNullOrEmpty(DesktopSettings.AvatarPath))
            {
                string pick = null;
                try
                {
                    var files = System.IO.Directory.Exists(DesktopAvatar.Folder)
                        ? System.IO.Directory.GetFiles(DesktopAvatar.Folder, "*.vrm") : new string[0];
                    System.Array.Sort(files, System.StringComparer.OrdinalIgnoreCase);
                    foreach (var f in files) if (System.IO.Path.GetFileName(f) == "626590257011287498.vrm") pick = f;
                    if (pick == null && files.Length > 0) pick = files[0];
                }
                catch (System.Exception e) { Debug.LogWarning("[Overlay] Couldn't look in the avatars folder: " + e.Message); }
                if (pick != null)
                {
                    Debug.Log("[Overlay] No avatar chosen yet: showing " + pick);
                    avatar.Load(pick);
                    avatarCheckAt = Time.unscaledTime + 15f;   // check again once it has had time to load
                    return;
                }
            }
            Debug.Log("[Overlay] No avatar to show: opening Settings > Avatar. Put .vrm files in " + DesktopAvatar.Folder);
            PauseMenu.OpenMenu(true);
        }

        /// <summary>A screen pixel (x from the left, y from the top) as a world position on the avatar's plane.</summary>
        public Vector2 PixelToWorld(float x, float yFromTop) =>
            new Vector2(-halfW + x * UnitsPerPixel, camY + halfH - yFromTop * UnitsPerPixel);

        void Update()
        {
            if (avatarCheckAt > 0f && Time.unscaledTime >= avatarCheckAt) { avatarCheckAt = -1f; EnsureAvatar(); }
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            if (!windowReady)
            {
                // A couple of frames after start, once Unity has made and sized its window.
                if (++setupFrames >= 3) SetUpWindow();
                return;
            }
            UpdateClickThrough();
#endif
        }

        // Clicks go to the avatar while the pointer is on something of hers (or a menu is open), and through
        // to the desktop everywhere else.
        void UpdateClickThrough()
        {
            var avatar = DesktopAvatar.Instance;
            bool interactive = PauseMenu.IsOpen || AvatarRadialMenu.IsOpen || DesktopInteraction.IsHoveringObject
                               || (avatar != null && avatar.IsHeld && DesktopInput.LeftHeld);
            bool pass = clickThrough && !interactive;
            if (pass == passingClicks) return;
            passingClicks = pass;
            SetExStyle();
        }

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        Vector2 GlobalPointer()
        {
            if (!Native.GetCursorPos(out var pt)) return Vector2.zero;
            return new Vector2(pt.x, (screenH > 0 ? screenH : Screen.height) - pt.y);
        }

        void SetUpWindow()
        {
            windowReady = true;
            hwnd = Native.FindOwnWindow();
            if (hwnd == IntPtr.Zero)
            {
                Debug.LogWarning("[Overlay] Couldn't find the app's window; it stays a normal window.");
                return;
            }
            // Borderless, covering the primary monitor.
            Native.SetWindowLongPtr(hwnd, Native.GWL_STYLE, (IntPtr)(Native.WS_POPUP | Native.WS_VISIBLE));
            passingClicks = clickThrough;
            SetExStyle();
            if (transparency == Transparency.PerPixelAlpha)
            {
                // The see-through background: let the window's alpha show the desktop behind it.
                var margins = new Native.MARGINS { left = -1, right = -1, top = -1, bottom = -1 };
                Native.DwmExtendFrameIntoClientArea(hwnd, ref margins);
            }
            Native.SetWindowPos(hwnd, alwaysOnTop ? Native.HWND_TOPMOST : Native.HWND_NOTOPMOST, 0, 0, screenW, screenH,
                Native.SWP_FRAMECHANGED | Native.SWP_SHOWWINDOW);
            Frame();
            Debug.Log($"[Overlay] Transparent overlay on: {screenW}x{screenH}, taskbar top at {workBottom}px ({transparency}).");
        }
#else
        Vector2 GlobalPointer() => Vector2.zero;
#endif

        void SetExStyle()
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            if (hwnd == IntPtr.Zero) return;
            long ex = Native.WS_EX_LAYERED;
            if (passingClicks) ex |= Native.WS_EX_TRANSPARENT;
            if (hideFromTaskbar) ex |= Native.WS_EX_TOOLWINDOW;
            Native.SetWindowLongPtr(hwnd, Native.GWL_EXSTYLE, (IntPtr)ex);
            if (transparency == Transparency.ColorKey)
                Native.SetLayeredWindowAttributes(hwnd, 0x00FF00FF, 0, Native.LWA_COLORKEY); // magenta = invisible
            else
                Native.SetLayeredWindowAttributes(hwnd, 0, 255, Native.LWA_ALPHA);           // fully opaque layer; alpha from DWM
#endif
        }

        // ================================================================== Win32

        internal static class Native
        {
            public const int GWL_STYLE = -16, GWL_EXSTYLE = -20;
            public const long WS_POPUP = 0x80000000L, WS_VISIBLE = 0x10000000L;
            public const long WS_EX_LAYERED = 0x00080000L, WS_EX_TRANSPARENT = 0x00000020L, WS_EX_TOOLWINDOW = 0x00000080L;
            public const uint LWA_COLORKEY = 0x1, LWA_ALPHA = 0x2;
            public const uint SWP_FRAMECHANGED = 0x0020, SWP_SHOWWINDOW = 0x0040;
            public const int SM_CXSCREEN = 0, SM_CYSCREEN = 1;
            public const uint SPI_GETWORKAREA = 0x0030;
            public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1), HWND_NOTOPMOST = new IntPtr(-2);

            [StructLayout(LayoutKind.Sequential)] public struct MARGINS { public int left, right, top, bottom; }
            [StructLayout(LayoutKind.Sequential)] public struct RECT { public int left, top, right, bottom; }
            [StructLayout(LayoutKind.Sequential)] public struct POINT { public int x, y; }

            public delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

            [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] public static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);
            [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] public static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
            [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
            [DllImport("user32.dll")] public static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint key, byte alpha, uint flags);
            [DllImport("dwmapi.dll")] public static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref MARGINS margins);
            [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT point);
            [DllImport("user32.dll")] public static extern int GetSystemMetrics(int index);
            [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")] public static extern bool SystemParametersInfo(uint action, uint param, ref RECT rect, uint winIni);
            [DllImport("user32.dll")] public static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);
            [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
            [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hwnd);
            [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr hwnd, System.Text.StringBuilder name, int max);
            [DllImport("kernel32.dll")] public static extern uint GetCurrentProcessId();

            /// <summary>This app's main window (Unity's window class, in this process).</summary>
            public static IntPtr FindOwnWindow()
            {
                uint pid = GetCurrentProcessId();
                IntPtr found = IntPtr.Zero;
                var name = new System.Text.StringBuilder(64);
                EnumWindows((h, _) =>
                {
                    GetWindowThreadProcessId(h, out uint owner);
                    if (owner != pid || !IsWindowVisible(h)) return true;
                    name.Clear();
                    GetClassName(h, name, name.Capacity);
                    if (name.ToString() != "UnityWndClass") return true;
                    found = h;
                    return false;
                }, IntPtr.Zero);
                return found;
            }
        }

        /// <summary>The overlay's own window (for WindowLedges to leave it out).</summary>
        public IntPtr WindowHandle => hwnd;
    }
}
