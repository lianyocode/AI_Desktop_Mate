using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;
using WindowsDesktopScene.FileBrowsing;

namespace WindowsDesktopScene
{
    /// <summary>
    /// Lets the avatar land on, sit on and ride along the top edges of your real app windows (like Mate
    /// Engine). A few times a second it lists the visible top-level windows in their stacking order, works
    /// out how much of each window's top edge isn't covered by windows above it, and keeps an invisible
    /// stand-in (OsWindowLedge) for each visible edge. The stand-ins are handed to the avatar as "windows":
    /// she already knows how to land on a window's top edge, sit or lie on it, follow it when it's moved,
    /// and fall off when it's closed, minimised or covered.
    /// Needs a TransparentOverlay (for the screen-to-world mapping). Windows only; does nothing in the editor.
    /// </summary>
    public class WindowLedges : MonoBehaviour
    {
        [Tooltip("Seconds between checks of where the windows are.")]
        public float refreshSeconds = 0.1f;
        [Tooltip("Windows narrower than this (pixels) are ignored.")]
        public int minWidth = 160;
        [Tooltip("A visible part of a top edge narrower than this (pixels) isn't offered as a ledge.")]
        public int minLedge = 120;

        readonly Dictionary<IntPtr, OsWindowLedge> ledges = new Dictionary<IntPtr, OsWindowLedge>();
        readonly List<Win> windows = new List<Win>();
        readonly HashSet<IntPtr> seen = new HashSet<IntPtr>();
        readonly StringBuilder className = new StringBuilder(64);
        float nextRefresh;

        struct Win { public IntPtr hwnd; public RECT rect; public bool ledge; }

        void Update()
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            if (Time.unscaledTime < nextRefresh) return;
            nextRefresh = Time.unscaledTime + Mathf.Max(0.03f, refreshSeconds);
            Refresh();
#endif
        }

        void OnDestroy()
        {
            var browser = FileBrowser.Instance;
            foreach (var l in ledges.Values)
                if (l != null) { if (browser != null) browser.RemoveExternal(l); Destroy(l.gameObject); }
            ledges.Clear();
        }

        void Refresh()
        {
            var overlay = TransparentOverlay.Instance;
            var browser = FileBrowser.Instance;
            if (overlay == null || browser == null) return;
            IntPtr own = overlay.WindowHandle;

            // Top-level windows, topmost first (EnumWindows gives them in z-order).
            windows.Clear();
            EnumWindows((h, _) =>
            {
                if (h == own || !IsWindowVisible(h) || IsIconic(h) || IsCloaked(h)) return true;
                if (!TryGetBounds(h, out var r) || r.right - r.left < 8 || r.bottom - r.top < 8) return true;
                long ex = GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64();
                className.Clear();
                GetClassName(h, className, className.Capacity);
                string cls = className.ToString();
                bool shell = cls == "Progman" || cls == "WorkerW" || cls == "Shell_TrayWnd" || cls == "Shell_SecondaryTrayWnd";
                if (cls == "Progman" || cls == "WorkerW") return true;              // the desktop itself: covers nothing
                bool ledge = !shell && (ex & WS_EX_TOOLWINDOW) == 0 && (ex & WS_EX_TRANSPARENT) == 0
                             && r.right - r.left >= minWidth && r.top > 2;          // not at the very top of the screen
                windows.Add(new Win { hwnd = h, rect = r, ledge = ledge });
                return true;
            }, IntPtr.Zero);

            // For each window, the longest stretch of its top edge that nothing above it covers.
            seen.Clear();
            for (int i = 0; i < windows.Count; i++)
            {
                var w = windows[i];
                if (!w.ledge) continue;
                if (!VisibleSpan(i, out int x0, out int x1) || x1 - x0 < minLedge) continue;
                seen.Add(w.hwnd);
                if (!ledges.TryGetValue(w.hwnd, out var l) || l == null)
                {
                    l = new GameObject("Window Ledge").AddComponent<OsWindowLedge>();
                    l.transform.SetParent(transform, false);
                    ledges[w.hwnd] = l;
                    browser.AddExternal(l);
                }
                if (!l.gameObject.activeSelf) l.gameObject.SetActive(true);
                var a = overlay.PixelToWorld(x0, w.rect.top);
                var b = overlay.PixelToWorld(x1, w.rect.top);
                l.Place((a.x + b.x) * 0.5f, a.y, b.x - a.x);
            }

            // Windows that closed or are now hidden: their ledges go (she falls off them).
            List<IntPtr> gone = null;
            foreach (var pair in ledges)
            {
                if (seen.Contains(pair.Key)) continue;
                if (pair.Value != null && pair.Value.gameObject.activeSelf) pair.Value.gameObject.SetActive(false);
                if (!IsWindow(pair.Key)) (gone ??= new List<IntPtr>()).Add(pair.Key);
            }
            if (gone != null)
                foreach (var h in gone)
                {
                    var l = ledges[h];
                    if (l != null) { browser.RemoveExternal(l); Destroy(l.gameObject); }
                    ledges.Remove(h);
                }
        }

        // The widest run of window i's top edge not covered by any window above it (i.e. earlier in the list).
        bool VisibleSpan(int i, out int bestStart, out int bestEnd)
        {
            var r = windows[i].rect;
            const int samples = 48;
            int y = r.top + 2;
            bestStart = bestEnd = 0;
            int runStart = -1;
            float step = (r.right - r.left) / (float)samples;
            for (int s = 0; s <= samples; s++)
            {
                int x = s == samples ? r.right : r.left + Mathf.RoundToInt(s * step);
                bool covered = false;
                for (int j = 0; j < i && !covered; j++)
                {
                    var o = windows[j].rect;
                    covered = x >= o.left && x < o.right && y >= o.top && y < o.bottom;
                }
                bool end = covered || s == samples;
                if (!covered && runStart < 0) runStart = x;
                if (end && runStart >= 0)
                {
                    int runEnd = covered ? x : r.right;
                    if (runEnd - runStart > bestEnd - bestStart) { bestStart = runStart; bestEnd = runEnd; }
                    runStart = -1;
                }
            }
            // A little in from the window's own corners.
            bestStart = Mathf.Max(bestStart, r.left + 6);
            bestEnd = Mathf.Min(bestEnd, r.right - 6);
            return bestEnd > bestStart;
        }

        /// <summary>The nearest side edge of an app window that reaches down to the taskbar, within maxDistance
        /// (world units) of worldX, for the avatar to hide behind (AvatarPeek). hideSide: 1 if the window is to
        /// the right of the edge (she hides to the right), -1 if to the left. windowRect: the window, in world
        /// units. Only edges that no window above covers near the taskbar, with open space beside them.</summary>
        public bool FindSideEdge(float worldX, float maxDistance, out float edgeX, out int hideSide, out Rect windowRect)
        {
            edgeX = 0f; hideSide = 0; windowRect = default;
            var overlay = TransparentOverlay.Instance;
            if (overlay == null || windows.Count == 0) return false;
            int ground = overlay.WorkBottomPixel;
            float best = maxDistance;
            for (int i = 0; i < windows.Count; i++)
            {
                var w = windows[i];
                if (!w.ledge) continue;
                var r = w.rect;
                if (r.bottom < ground - 40 || r.top > ground - 200) continue;   // must reach down to the taskbar, and be tall
                int y = ground - 60;                                            // about her waist
                for (int s = -1; s <= 1; s += 2)
                {
                    int ex = s > 0 ? r.left : r.right;                          // window to the right: its left edge
                    int inside = ex + s * 4, outside = ex - s * 30;
                    if (Covered(i, inside, y) || Covered(i, outside, y)) continue;
                    if (InsideAny(i, outside, y)) continue;                     // something below at that spot? fine; above: covered
                    float wx = overlay.PixelToWorld(ex, y).x;
                    float d = Mathf.Abs(wx - worldX);
                    if (d > best) continue;
                    best = d;
                    edgeX = wx; hideSide = s;
                    var a = overlay.PixelToWorld(r.left, r.bottom);
                    var b = overlay.PixelToWorld(r.right, r.top);
                    windowRect = Rect.MinMaxRect(a.x, a.y, b.x, b.y);
                }
            }
            return hideSide != 0;
        }

        // Is the screen point covered by a window above window i (earlier in the stacking order)?
        bool Covered(int i, int x, int y)
        {
            for (int j = 0; j < i; j++)
            {
                var o = windows[j].rect;
                if (x >= o.left && x < o.right && y >= o.top && y < o.bottom) return true;
            }
            return false;
        }

        // Is the point inside window i itself (the open space beside an edge must be outside it)?
        bool InsideAny(int i, int x, int y)
        {
            var r = windows[i].rect;
            return x >= r.left && x < r.right && y >= r.top && y < r.bottom;
        }

        static bool TryGetBounds(IntPtr h, out RECT r)
        {
            // The visible frame (without the invisible resize borders of Windows 10/11).
            if (DwmGetWindowAttribute(h, DWMWA_EXTENDED_FRAME_BOUNDS, out r, Marshal.SizeOf(typeof(RECT))) == 0) return true;
            return GetWindowRect(h, out r);
        }

        static bool IsCloaked(IntPtr h)
        {
            // Hidden store apps and windows on other virtual desktops are "cloaked": visible but not shown.
            return DwmGetWindowAttribute(h, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0;
        }

        // ================================================================== Win32

        const int GWL_EXSTYLE = -20;
        const long WS_EX_TOOLWINDOW = 0x00000080L, WS_EX_TRANSPARENT = 0x00000020L;
        const int DWMWA_EXTENDED_FRAME_BOUNDS = 9, DWMWA_CLOAKED = 14;

        [StructLayout(LayoutKind.Sequential)] struct RECT { public int left, top, right, bottom; }
        delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

        [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, StringBuilder name, int max);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out RECT value, int size);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);
    }

    /// <summary>
    /// An invisible stand-in for the visible top edge of a real app window, so the avatar can land on it
    /// (she treats it like one of the 3D desktop's windows). Placed and sized by WindowLedges; no visuals,
    /// no colliders (clicks go to the real window).
    /// </summary>
    public class OsWindowLedge : DesktopWindow
    {
        const float Thickness = 0.4f;   // world units below the edge (only the top edge matters)

        public override string TaskbarGroup => "Ledge";
        protected override void BuildVisual() { }
        protected override void Update() { }  // no window animations

        /// <summary>The ledge's top edge: centred at x, at height topY, this wide (world units).</summary>
        public void Place(float x, float topY, float width)
        {
            SetSizeDirect(Mathf.Max(0.1f, width), Thickness);
            transform.position = new Vector3(x, topY - Thickness * 0.5f, 0f);
            transform.localScale = Vector3.one;
        }
    }
}
