using System;
using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEngine;

namespace WindowsDesktopScene.FileBrowsing
{
    /// <summary>
    /// Opens and stacks the 3D windows (file browsers, search, PowerShell terminal, AI chat).
    /// One window per shortcut; clicking the icon again brings it to the front (or restores it).
    /// Remembers the window layout between runs.
    /// </summary>
    public class FileBrowser : MonoBehaviour
    {
        public static FileBrowser Instance { get; private set; }

        [Header("Assets (set by the scene builder)")]
        public TMP_FontAsset font;
        public Material litTemplate;
        public Material iconMaterial;

        [Header("Layout")]
        [Tooltip("Z of the back-most window (a lone window sits here): just in front of the desktop icons. More negative = closer to the camera.")]
        public float backZ = -0.9f;
        [Tooltip("The front window never comes closer to the camera than this. When many windows are open, the gap between them shrinks to stay within it.")]
        public float frontZ = -1.9f;
        [Tooltip("Preferred depth gap between stacked windows.")]
        public float zStep = 0.5f;
        public bool rememberLayout = true;

        readonly List<DesktopWindow> windows = new List<DesktopWindow>(); // last = front

        /// <summary>The open windows, back to front (may contain destroyed entries until the next Restack).</summary>
        public IReadOnlyList<DesktopWindow> Windows => windows;

        /// <summary>The front-most window that is visible (not minimized); it gets keyboard input.</summary>
        public DesktopWindow FrontWindow
        {
            get
            {
                for (int i = windows.Count - 1; i >= 0; i--)
                    if (windows[i] != null && windows[i].IsShown) return windows[i];
                return null;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { Instance = null; }

        void Awake()
        {
            Instance = this;
            RuntimeModels.Init(litTemplate, iconMaterial, font);
            // Chinese/Japanese/Korean names, terminal output and chat, plus the "…" for shortened names.
            TMP_FontAsset defaultFont = null;
            try { defaultFont = TMP_Settings.defaultFontAsset; } catch (Exception) { }
            FontLibrary.EnsureCjkFallback(font, defaultFont);
        }

        void Start()
        {
            if (rememberLayout) RestoreLayout();
        }

        void Update()
        {
            if (rememberLayout && Time.unscaledTime >= nextSave)
            {
                nextSave = Time.unscaledTime + 2f;
                SaveLayout();
            }
        }

        void OnApplicationQuit()
        {
            if (rememberLayout) SaveLayout();
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
            FontLibrary.RemoveRuntimeFallbacks();
        }

        // ================================================================== opening and stacking

        public DesktopWindow Open(ShortcutTarget target, string data = null)
        {
            string key = target.ToString();
            var existing = windows.Find(w => w != null && w.WindowKey == key);
            if (existing != null)
            {
                if (existing.IsMinimized || existing.IsMinimizing) existing.Restore();
                else Focus(existing);
                return existing;
            }

            int slot = windows.Count;
            var go = new GameObject("Window - " + key);
            go.transform.SetParent(transform, false);
            go.transform.position = new Vector3(0.4f + 0.7f * (slot % 4), 0.55f - 0.45f * (slot % 4), FrontMostZ(ShownCount() + 1)); // starts in front, settles into the stack

            DesktopWindow window;
            switch (target)
            {
                case ShortcutTarget.Terminal:
                {
                    var w = go.AddComponent<TerminalWindow>();
                    windows.Add(w);
                    w.Init(this, data);
                    window = w;
                    break;
                }
                case ShortcutTarget.AIChat:
                {
                    var w = go.AddComponent<ChatWindow>();
                    windows.Add(w);
                    w.Init(this, data);
                    window = w;
                    break;
                }
                default:
                {
                    var w = go.AddComponent<FileBrowserWindow>();
                    windows.Add(w);
                    w.Init(this, target, data);
                    window = w;
                    break;
                }
            }
            Focus(window);
            return window;
        }

        /// <summary>Opens a folder in a 3D File Explorer window: the most recent Explorer window goes there
        /// (restored and brought to the front), or a new one opens on it.</summary>
        public DesktopWindow OpenFolder(ShellItem folder)
        {
            if (folder == null) return null;
            if (LatestInGroup("Explorer") is FileBrowserWindow existing && existing.ShowFolder(folder))
            {
                if (existing.IsMinimized || existing.IsMinimizing) existing.Restore();
                else Focus(existing);
                return existing;
            }
            // No Explorer window yet: open the Documents one on this folder (it remembers the folder).
            return Open(ShortcutTarget.Documents, folder.ParsingPath);
        }

        /// <summary>Adds a window that isn't one of the 3D windows (e.g. the overlay's stand-in for a real app
        /// window) to the list the avatar lands on. It goes behind the 3D windows.</summary>
        public void AddExternal(DesktopWindow window)
        {
            if (window != null && !windows.Contains(window)) windows.Insert(0, window);
        }

        public void RemoveExternal(DesktopWindow window) => windows.Remove(window);

        public void Focus(DesktopWindow window)
        {
            windows.Remove(window);
            windows.Add(window);
            Restack();
        }

        public void Closed(DesktopWindow window)
        {
            windows.Remove(window);
            Restack();
        }

        public DesktopWindow LatestInGroup(string group)
        {
            for (int i = windows.Count - 1; i >= 0; i--)
                if (windows[i] != null && windows[i].TaskbarGroup == group) return windows[i];
            return null;
        }

        public int CountInGroup(string group)
        {
            int n = 0;
            foreach (var w in windows) if (w != null && w.TaskbarGroup == group) n++;
            return n;
        }

        // Gives every visible window its depth. The back-most sits at backZ, close to the wallpaper, and each
        // window in front of it is one step nearer the camera. With many windows the step shrinks so the
        // front one stays no closer than frontZ. Minimized windows don't take a layer (they get one again
        // when restored, since Restore focuses them).
        public void Restack()
        {
            windows.RemoveAll(w => w == null);
            int n = ShownCount();
            float step = StepFor(n);
            int layer = 0; // 0 = back
            foreach (var w in windows)
            {
                if (!w.IsShown) continue;
                w.TargetZ = backZ - step * layer;
                layer++;
            }
        }

        int ShownCount()
        {
            int n = 0;
            foreach (var w in windows) if (w != null && w.IsShown) n++;
            return n;
        }

        float StepFor(int count)
        {
            if (count <= 1) return zStep;
            float room = Mathf.Max(0f, backZ - frontZ); // depth available between the back and front limits
            return Mathf.Min(zStep, room / (count - 1));
        }

        float FrontMostZ(int count) => backZ - StepFor(count) * Mathf.Max(0, count - 1);

        // ================================================================== remember layout

        [Serializable]
        class WindowState
        {
            public string key;
            public float x, y, width, height;
            public bool minimized;
            public string data;
        }

        [Serializable]
        class LayoutData
        {
            public List<WindowState> windows = new List<WindowState>();
        }

        static string LayoutPath => Path.Combine(Application.persistentDataPath, "window-layout.json");
        float nextSave;
        string lastSaved;
        bool restoring;

        void SaveLayout()
        {
            if (restoring) return;
            var layout = new LayoutData();
            foreach (var w in windows)
            {
                if (w == null) continue;
                var p = w.RestPosition;
                layout.windows.Add(new WindowState
                {
                    key = w.WindowKey, x = p.x, y = p.y, width = w.Width, height = w.Height,
                    minimized = w.IsMinimized || w.IsMinimizing, data = w.SaveData()
                });
            }
            string json = JsonUtility.ToJson(layout, true);
            if (json == lastSaved) return;
            try
            {
                File.WriteAllText(LayoutPath, json);
                lastSaved = json;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Windows] Couldn't save the window layout: " + e.Message);
            }
        }

        void RestoreLayout()
        {
            LayoutData layout = null;
            try
            {
                if (File.Exists(LayoutPath))
                {
                    lastSaved = File.ReadAllText(LayoutPath);
                    layout = JsonUtility.FromJson<LayoutData>(lastSaved);
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Windows] Couldn't read the saved window layout: " + e.Message);
            }
            if (layout == null || layout.windows == null) return;

            restoring = true;
            bool sounds = SoundFX.Enabled;
            SoundFX.Enabled = false; // reopen quietly
            try
            {
                foreach (var state in layout.windows) // saved back-to-front, so the last becomes the front
                {
                    if (!Enum.TryParse(state.key, out ShortcutTarget target)) continue;
                    var window = Open(target, state.data);
                    if (window == null) continue;
                    window.ApplySavedRect(new Vector2(state.x, state.y), state.width, state.height);
                    if (state.minimized) window.MinimizeImmediately();
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Windows] Couldn't restore a window: " + e.Message);
            }
            finally
            {
                restoring = false;
                SoundFX.Enabled = sounds;
            }
        }
    }
}
