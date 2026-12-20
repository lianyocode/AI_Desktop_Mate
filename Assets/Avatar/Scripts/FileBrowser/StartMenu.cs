using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace WindowsDesktopScene.FileBrowsing
{
    /// <summary>
    /// A 3D Start menu that mirrors your real one. Put it on the taskbar's Start button.
    ///
    /// Pinned: your actual pinned apps, in your order, read with Windows' own Export-StartLayout
    /// (Windows 11). Recommended: your recent files. All apps: every app Windows lists in the Start
    /// menu (the shell's Applications folder). Icons are the real ones; clicking starts the app or
    /// opens the file. Click outside the menu, or the Start button again, to close it.
    /// </summary>
    [RequireComponent(typeof(DesktopObject))]
    public class StartMenu : MonoBehaviour
    {
        const float W = 6.6f, H = 7.4f;
        const float CellW = 1.0f, CellH = 0.98f;
        const int Cols = 6, PinnedRows = 3, AllRows = 5;
        const int RecommendedCount = 6;
        const int IconSize = 96;

        static readonly Color PanelColor = new Color(0.13f, 0.15f, 0.20f);
        static readonly Color PillColor = new Color(0.20f, 0.23f, 0.30f);
        static readonly Color KeyColor = new Color(0.24f, 0.27f, 0.35f);
        static readonly Color TextLight = new Color(0.94f, 0.95f, 0.97f);
        static readonly Color TextDim = new Color(0.66f, 0.70f, 0.78f);

        /// <summary>True while the mouse is over the open Start menu (the camera then ignores the wheel).</summary>
        public static bool PointerOver { get; private set; }
        public static bool IsOpen { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { PointerOver = false; IsOpen = false; }

        enum View { Pinned, AllApps }

        // ------------------------------------------------------------------ data
        [Serializable] class StartLayout { public List<Pin> pinnedList; }
        [Serializable] class Pin { public string packagedAppId; public string desktopAppId; public string desktopAppLink; }

        Task<string> exportTask;
        float nextExport;          // Export-StartLayout running in the background
        string exportedJson, resolvedJson, exportError;
        List<ShellItem> pinned;           // null until read
        List<ShellItem> allApps;          // cached while the menu is open
        readonly List<(ShellItem item, string when)> recommended = new List<(ShellItem, string)>();

        // ------------------------------------------------------------------ visuals
        Transform root, content;
        Vector3 homePosition;
        float shown, target;              // open animation (0 closed .. 1 open)
        View view;
        int page;
        Coroutine iconLoader;
        Camera cam;

        void Awake()
        {
            GetComponent<DesktopObject>().Clicked += Toggle;
        }

        void Start()
        {
            cam = Camera.main;
            StartExport(); // read the pinned apps early so the first open is instant
        }

        void OnDestroy()
        {
            if (root != null) Destroy(root.gameObject);
            IsOpen = false;
            PointerOver = false;
        }

        // ================================================================== open / close

        public void Toggle()
        {
            if (IsOpen) Close();
            else Open();
        }

        public void Open()
        {
            if (!RuntimeModels.Ready || PauseMenu.IsOpen) return;
            if (root == null) BuildPanel();
            IsOpen = true;
            target = 1f;
            root.gameObject.SetActive(true);
            view = View.Pinned;
            page = 0;
            allApps = null;
            ReadRecommended();
            if (exportedJson != null && exportedJson != resolvedJson) ResolvePinned();
            StartExport(); // refresh for next time (picks up changes to your pins)
            Render();
            SoundFX.Play(Sfx.Open, 0.6f);
        }

        public void Close()
        {
            if (!IsOpen) return;
            IsOpen = false;
            target = 0f;
            PointerOver = false;
            allApps = null;
        }

        void Update()
        {
            // Pinned apps arrived (or changed).
            if (exportTask != null && exportTask.IsCompleted) FinishExport();
            if (root == null) return;

            // Animate: slide up from the taskbar and grow slightly.
            shown = Mathf.MoveTowards(shown, target, Time.unscaledDeltaTime / 0.16f);
            float e = 1f - Mathf.Pow(1f - shown, 3f);
            root.position = homePosition + new Vector3(0f, -0.9f * (1f - e), 0f);
            root.localScale = Vector3.one * Mathf.Lerp(0.92f, 1f, e);
            if (shown <= 0f && target <= 0f && root.gameObject.activeSelf) root.gameObject.SetActive(false);

            if (!IsOpen) return;
            if (PauseMenu.IsOpen) { Close(); return; }

            // Hover and clicks outside.
            var hit = RaycastUnderMouse();
            PointerOver = hit != null && hit.IsChildOf(root);
            if (DesktopInput.LeftPressedThisFrame && !PointerOver && (hit == null || !hit.IsChildOf(transform))) Close();

            // Mouse wheel over the menu flips pages.
            float wheel = PointerOver ? DesktopInput.Scroll : 0f;
            if (Mathf.Abs(wheel) > 0.01f) ChangePage(wheel < 0f ? 1 : -1);
        }

        Transform RaycastUnderMouse()
        {
            if (cam == null) cam = Camera.main;
            if (cam == null || !DesktopInput.HasMouse) return null;
            var ray = cam.ScreenPointToRay(DesktopInput.MousePosition);
            return Physics.Raycast(ray, out var info, 500f) ? info.collider.transform : null;
        }

        // ================================================================== building

        void BuildPanel()
        {
            root = new GameObject("Start Menu").transform;
            // Rises from the taskbar, its left edge near the Start button.
            var p = transform.position;
            homePosition = new Vector3(p.x - 0.45f + W * 0.5f, p.y + 0.55f + H * 0.5f, -2.4f);
            root.position = homePosition;

            RuntimeModels.RoundedBox("Panel", root, Vector3.zero, W, H, 0.12f, 0.28f, RuntimeModels.Mat(PanelColor, 0.8f));
            var body = root.gameObject.AddComponent<BoxCollider>(); // clicks on empty parts stay in the menu
            body.size = new Vector3(W, H, 0.14f);

            // Search box: opens the 3D search window.
            var search = RuntimeModels.Group("Search", root, new Vector3(0f, H * 0.5f - 0.5f, -0.1f));
            RuntimeModels.RoundedBox("Pill", search, Vector3.zero, W - 0.8f, 0.46f, 0.05f, 0.23f, RuntimeModels.Mat(PillColor, 0.6f));
            var hint = RuntimeModels.Text("Hint", search, new Vector3(-(W - 0.8f) * 0.5f + 0.3f, 0f, -0.04f), "Search for apps, settings, and documents", 0.15f, TextDim, TextAlignmentOptions.Left);
            hint.rectTransform.pivot = new Vector2(0f, 0.5f);
            Clickable(search, new Vector3(W - 0.8f, 0.46f, 0.1f), () =>
            {
                Close();
                if (FileBrowser.Instance != null) FileBrowser.Instance.Open(ShortcutTarget.Search);
            }, 0.04f, 1.02f);

            // Account strip at the bottom.
            RuntimeModels.Box("Divider", root, new Vector3(0f, -H * 0.5f + 0.62f, -0.07f), new Vector3(W, 0.012f, 0.01f), RuntimeModels.Mat(new Color(0.24f, 0.27f, 0.34f), 0.4f));
            RuntimeModels.Ball("Avatar", root, new Vector3(-W * 0.5f + 0.6f, -H * 0.5f + 0.32f, -0.08f), new Vector3(0.36f, 0.36f, 0.1f), RuntimeModels.Mat(new Color(0.35f, 0.55f, 0.95f), 0.7f));
            var user = RuntimeModels.Text("User", root, new Vector3(-W * 0.5f + 0.92f, -H * 0.5f + 0.32f, -0.09f), Environment.UserName, 0.15f, TextLight, TextAlignmentOptions.Left);
            user.rectTransform.pivot = new Vector2(0f, 0.5f);

            content = RuntimeModels.Group("Content", root, Vector3.zero);
            root.gameObject.SetActive(false);
        }

        // A collider + hover/click behaviour on a group.
        static DesktopObject Clickable(Transform t, Vector3 size, Action onClick, float lift = 0.08f, float scale = 1.06f)
        {
            t.gameObject.AddComponent<BoxCollider>().size = size;
            var obj = t.gameObject.AddComponent<DesktopObject>();
            obj.hoverLift = lift;
            obj.hoverScale = scale;
            obj.spinOnClick = false;
            obj.Clicked += onClick;
            return obj;
        }

        // ================================================================== content

        void ChangePage(int delta)
        {
            int count = view == View.Pinned ? (pinned?.Count ?? 0) : (allApps?.Count ?? 0);
            int perPage = Cols * (view == View.Pinned ? PinnedRows : AllRows);
            int pages = Mathf.Max(1, Mathf.CeilToInt(count / (float)perPage));
            int next = Mathf.Clamp(page + delta, 0, pages - 1);
            if (next == page) return;
            page = next;
            Render();
        }

        void ShowAllApps()
        {
            view = View.AllApps;
            page = 0;
            if (allApps == null) allApps = ReadAllApps();
            Render();
        }

        void ShowPinned()
        {
            view = View.Pinned;
            page = 0;
            Render();
        }

        void Render()
        {
            if (iconLoader != null) StopCoroutine(iconLoader);
            iconLoader = null;
            for (int i = content.childCount - 1; i >= 0; i--)
            {
                var old = content.GetChild(i).gameObject;
                old.SetActive(false);
                Destroy(old);
            }

            var icons = new List<(ShellItem, MeshRenderer)>();
            float headerY = H * 0.5f - 1.15f;
            float gridTop = H * 0.5f - 1.45f;
            bool all = view == View.AllApps;
            var list = all ? allApps : pinned;
            int rows = all ? AllRows : PinnedRows;
            int perPage = Cols * rows;
            int count = list?.Count ?? 0;
            int pages = Mathf.Max(1, Mathf.CeilToInt(count / (float)perPage));
            page = Mathf.Clamp(page, 0, pages - 1);

            // Header: title, paging, and the All apps / Back key.
            var title = RuntimeModels.Text("Header", content, new Vector3(-W * 0.5f + 0.5f, headerY, -0.09f), all ? "All apps" : "Pinned", 0.18f, TextLight, TextAlignmentOptions.Left, 0f, 1, FontStyles.Bold);
            title.rectTransform.pivot = new Vector2(0f, 0.5f);
            if (pages > 1)
            {
                Key("Previous", new Vector3(0.75f, headerY, -0.1f), new Vector2(0.34f, 0.34f), "<", () => ChangePage(-1), page > 0);
                RuntimeModels.Text("Page", content, new Vector3(1.17f, headerY, -0.09f), (page + 1) + " / " + pages, 0.13f, TextDim, TextAlignmentOptions.Center);
                Key("Next", new Vector3(1.59f, headerY, -0.1f), new Vector2(0.34f, 0.34f), ">", () => ChangePage(1), page < pages - 1);
            }
            if (all) Key("Back", new Vector3(W * 0.5f - 0.85f, headerY, -0.1f), new Vector2(1.1f, 0.36f), "<  Back", ShowPinned, true);
            else Key("All Apps", new Vector3(W * 0.5f - 0.85f, headerY, -0.1f), new Vector2(1.1f, 0.36f), "All  >", ShowAllApps, true);

            // App grid.
            if (count == 0)
            {
                string message = all ? "No apps found."
                    : !ShellItem.IsSupported ? "The Start menu mirrors Windows and only works on Windows."
                    : exportError != null ? "Your pinned apps couldn't be read.\nClick All to see every app."
                    : pinned != null ? "You have no pinned apps."
                    : "Reading your pinned apps...";
                RuntimeModels.Text("Message", content, new Vector3(0f, gridTop - CellH * 1.3f, -0.09f), message, 0.15f, TextDim, TextAlignmentOptions.Center);
            }
            int start = page * perPage, end = Mathf.Min(count, start + perPage);
            float left = -Cols * CellW * 0.5f;
            for (int i = start; i < end; i++)
            {
                int k = i - start, col = k % Cols, row = k / Cols;
                var pos = new Vector3(left + CellW * (col + 0.5f), gridTop - CellH * (row + 0.5f), -0.1f);
                var item = list[i];
                var cell = RuntimeModels.Group("App - " + item.Name, content, pos);
                var quad = RuntimeModels.IconQuad(cell, new Vector3(0f, 0.12f, -0.02f), 0.46f);
                var label = RuntimeModels.Text("Label", cell, new Vector3(0f, -0.3f, -0.02f), item.Name, 0.12f, TextLight, TextAlignmentOptions.Center, CellW - 0.06f, 1);
                label.rectTransform.pivot = new Vector2(0.5f, 0.5f);
                Clickable(cell, new Vector3(CellW - 0.06f, CellH - 0.06f, 0.1f), () => Launch(item));
                icons.Add((item, quad));
            }

            // Recommended: your recent files.
            if (!all)
            {
                float recY = gridTop - CellH * PinnedRows - 0.3f;
                var rec = RuntimeModels.Text("Recommended", content, new Vector3(-W * 0.5f + 0.5f, recY, -0.09f), "Recommended", 0.18f, TextLight, TextAlignmentOptions.Left, 0f, 1, FontStyles.Bold);
                rec.rectTransform.pivot = new Vector2(0f, 0.5f);
                if (recommended.Count == 0)
                    RuntimeModels.Text("No Recent", content, new Vector3(0f, recY - 0.9f, -0.09f), "Files you open recently will show here.", 0.14f, TextDim, TextAlignmentOptions.Center);
                float colW = (W - 0.8f) * 0.5f;
                for (int i = 0; i < recommended.Count; i++)
                {
                    var (item, when) = recommended[i];
                    float x = -W * 0.5f + 0.4f + colW * (i % 2);
                    float y = recY - 0.5f - 0.62f * (i / 2);
                    var cell = RuntimeModels.Group("Recent - " + item.Name, content, new Vector3(x + colW * 0.5f, y, -0.1f));
                    var quad = RuntimeModels.IconQuad(cell, new Vector3(-colW * 0.5f + 0.3f, 0f, -0.02f), 0.38f);
                    var name = RuntimeModels.Text("Name", cell, new Vector3(-colW * 0.5f + 0.6f, 0.1f, -0.02f), item.Name, 0.13f, TextLight, TextAlignmentOptions.Left, colW - 0.7f, 1);
                    name.rectTransform.pivot = new Vector2(0f, 0.5f);
                    var detail = RuntimeModels.Text("When", cell, new Vector3(-colW * 0.5f + 0.6f, -0.12f, -0.02f), when, 0.1f, TextDim, TextAlignmentOptions.Left);
                    detail.rectTransform.pivot = new Vector2(0f, 0.5f);
                    Clickable(cell, new Vector3(colW - 0.1f, 0.56f, 0.1f), () => Launch(item), 0.06f, 1.03f);
                    icons.Add((item, quad));
                }
            }

            if (icons.Count > 0) iconLoader = StartCoroutine(LoadIcons(icons));
        }

        void Key(string name, Vector3 pos, Vector2 size, string glyph, Action onClick, bool enabled)
        {
            var g = RuntimeModels.Group("Key - " + name, content, pos);
            RuntimeModels.RoundedBox("Key", g, Vector3.zero, size.x, size.y, 0.05f, 0.08f, RuntimeModels.Mat(KeyColor, 0.7f));
            var text = RuntimeModels.Text("Glyph", g, new Vector3(0f, 0f, -0.04f), glyph, 0.14f, TextLight, TextAlignmentOptions.Center, 0f, 1, FontStyles.Bold);
            text.alpha = enabled ? 1f : 0.35f;
            if (enabled) Clickable(g, new Vector3(size.x, size.y, 0.1f), onClick, 0.05f, 1.06f);
        }

        void Launch(ShellItem item)
        {
            Close();
            item.Launch();
        }

        IEnumerator LoadIcons(List<(ShellItem item, MeshRenderer quad)> list)
        {
            yield return null;
            int n = 0;
            foreach (var (item, quad) in list)
            {
                if (quad == null) continue;
                RuntimeModels.SetIcon(quad, IconCache.Get(item, IconSize), quad.transform.localScale.x);
                if (++n % 4 == 0) yield return null;
            }
            iconLoader = null;
        }

        // ================================================================== reading your Start menu

        // Pinned apps: Windows 11's Export-StartLayout writes them, in order, as JSON.
        void StartExport()
        {
            if (!ShellItem.IsSupported || exportTask != null) return;
            if (Time.unscaledTime < nextExport) return; // at most every half minute
            nextExport = Time.unscaledTime + 30f;
            string path = Path.Combine(Path.GetTempPath(), "wds-start-layout.json");
            exportTask = Task.Run(() => ExportStartLayout(path));
        }

        static string ExportStartLayout(string path)
        {
            if (File.Exists(path)) File.Delete(path);
            var psi = new ProcessStartInfo("powershell.exe",
                "-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -Command \"Export-StartLayout -Path '" + path.Replace("'", "''") + "'\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true
            };
            using (var p = Process.Start(psi))
            {
                string err = p.StandardError.ReadToEnd();
                p.WaitForExit(20000);
                if (!File.Exists(path)) throw new Exception(string.IsNullOrWhiteSpace(err) ? "no layout written" : err.Trim());
            }
            return File.ReadAllText(path);
        }

        void FinishExport()
        {
            var task = exportTask;
            exportTask = null;
            if (task.Status == TaskStatus.RanToCompletion)
            {
                exportedJson = task.Result;
                exportError = null;
            }
            else
            {
                var e = task.Exception?.GetBaseException();
                if (exportedJson == null)
                {
                    exportError = e?.Message ?? "unknown error";
                    Debug.LogWarning("[Start] Couldn't read your pinned apps with Export-StartLayout: " + exportError);
                }
            }
            if (exportedJson != null && exportedJson != resolvedJson) ResolvePinned();
            if (IsOpen && view == View.Pinned) Render();
        }

        void ResolvePinned()
        {
            resolvedJson = exportedJson;
            var list = new List<ShellItem>();
            try
            {
                var layout = JsonUtility.FromJson<StartLayout>(exportedJson);
                if (layout?.pinnedList != null)
                    foreach (var pin in layout.pinnedList)
                    {
                        ShellItem item = null;
                        if (!string.IsNullOrEmpty(pin.packagedAppId)) item = ShellItem.FromPath("shell:AppsFolder\\" + pin.packagedAppId);
                        else if (!string.IsNullOrEmpty(pin.desktopAppId)) item = ShellItem.FromPath("shell:AppsFolder\\" + pin.desktopAppId);
                        else if (!string.IsNullOrEmpty(pin.desktopAppLink)) item = ShellItem.FromPath(Environment.ExpandEnvironmentVariables(pin.desktopAppLink));
                        if (item != null && !string.IsNullOrEmpty(item.Name)) list.Add(item); // apps that were uninstalled are skipped
                    }
                pinned = list;
                exportError = null;
            }
            catch (Exception e)
            {
                exportError = "unreadable layout";
                Debug.LogWarning("[Start] Couldn't understand the exported Start layout (Windows 10 exports XML; this needs Windows 11): " + e.Message);
            }
        }

        // All apps: the shell's Applications folder, alphabetically.
        static List<ShellItem> ReadAllApps()
        {
            var folder = ShellItem.FromKnownFolder(ShellItem.FolderApps);
            string error = null;
            var list = folder != null ? folder.GetChildren(3000, out error) : null;
            if (list == null)
            {
                if (error != null) Debug.LogWarning("[Start] Couldn't list your apps: " + error);
                list = new List<ShellItem>();
            }
            list.RemoveAll(i => string.IsNullOrEmpty(i.Name));
            list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
            return list;
        }

        // Recommended: the newest shortcuts in your Recent folder (files, not folders).
        void ReadRecommended()
        {
            recommended.Clear();
            if (!ShellItem.IsSupported) return;
            try
            {
                string dir = Environment.GetFolderPath(Environment.SpecialFolder.Recent);
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
                var files = new DirectoryInfo(dir).GetFiles("*.lnk");
                Array.Sort(files, (a, b) => b.LastWriteTime.CompareTo(a.LastWriteTime));
                foreach (var f in files)
                {
                    if (recommended.Count >= RecommendedCount) break;
                    var item = ShellItem.FromPath(f.FullName);
                    if (item == null || item.IsFolder) continue;
                    recommended.Add((item, Ago(f.LastWriteTime)));
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Start] Couldn't read recent files: " + e.Message);
            }
        }

        static string Ago(DateTime t)
        {
            var span = DateTime.Now - t;
            if (span.TotalMinutes < 1) return "Just now";
            if (span.TotalHours < 1) return (int)span.TotalMinutes + "m ago";
            if (span.TotalDays < 1) return (int)span.TotalHours + "h ago";
            if (span.TotalDays < 2) return "Yesterday at " + t.ToString("h:mm tt", CultureInfo.InvariantCulture);
            return t.ToString("MMM d", CultureInfo.InvariantCulture);
        }
    }
}
