using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using WindowsDesktopScene.FileBrowsing;

namespace WindowsDesktopScene
{
    /// <summary>
    /// Your real Windows desktop on the room's floor: the files, folders and shortcuts on your Desktop (and
    /// the Public desktop, which Windows shows there too) as 3D icons like the ones on the desktop screen:
    /// a 3D folder for folders, a raised tile with the real icon for files and shortcuts, each with its
    /// name. They lie flat, floating above the floor exactly as far as the desktop's icons float in front of
    /// the wallpaper (icon 0.3, name 0.11), tops toward the desktop so they read from the room's front, in a
    /// grid (columns filled from the far left corner, next to the desktop screen, toward you).
    /// Hover lifts an icon up off the floor. One click opens it, like the icons on the desktop screen: a
    /// folder opens in the app's 3D File Explorer window, an application or shortcut starts, any other file
    /// opens in its Windows app.
    /// The list is checked again every few seconds, so new and deleted files show up.
    /// DesktopWalls creates this with the room, so it shows and hides with the walls.
    /// </summary>
    public class FloorIcons : MonoBehaviour
    {
        static readonly Guid FolderDesktop = new Guid("B4BFCC3A-DB2C-424C-B029-7FE99A87C641");
        static readonly Guid FolderPublicDesktop = new Guid("C4AA340D-F20F-4863-AFEF-F87EF2E6BA25");

        [Tooltip("Size of each 3D icon (world units).")]
        public float iconSize = 0.95f;
        [Tooltip("Grid cell on the floor: width, and depth (icon plus its name), about the desktop's spacing.")]
        public Vector2 cell = new Vector2(1.45f, 1.65f);

        // The same spacing as the desktop's icons (WindowsDesktopSceneBuilder.BuildDesktopIcons): an icon
        // 0.3 in front of the wallpaper, its name 0.64 below it and 0.19 further back (0.11 in front).
        const float IconHeight = 0.3f, LabelBelow = 0.64f, LabelBack = 0.19f;
        [Tooltip("Seconds between checks for files added to or removed from the desktop.")]
        public float refreshSeconds = 8f;
        public int maxItems = 200;
        public Color labelColor = new Color(0.16f, 0.15f, 0.13f);
        public Color selectColor = new Color(0.55f, 0.70f, 0.95f);

        const int IconPixels = 128;

        Transform grid;
        float left, right, floorY, farZ, nearZ;
        string shownKey;
        float nextRefresh;
        Coroutine loader;
        GameObject selected;
        readonly List<GameObject> tiles = new List<GameObject>();

        /// <summary>The floor's extent: x from left to right, at height floorY, from farZ (by the desktop)
        /// to nearZ (the room's open front).</summary>
        public void Setup(float left, float right, float floorY, float farZ, float nearZ)
        {
            this.left = left; this.right = right; this.floorY = floorY; this.farZ = farZ; this.nearZ = nearZ;
            // A grid lying on the floor: its local +y runs toward the desktop and its local -z points up, so
            // the icons (built facing -z) lie face up with their tops toward the desktop, and the desktop
            // icons' "in front of the wallpaper" becomes "above the floor" (hover lifts them up, too).
            grid = RuntimeModels.Group("Grid", transform, new Vector3(0f, floorY, 0f));
            grid.rotation = Quaternion.Euler(90f, 0f, 0f);
            nextRefresh = 0f;
        }

        void OnEnable() { nextRefresh = 0f; }

        void Update()
        {
            if (grid == null || Time.unscaledTime < nextRefresh) return;
            nextRefresh = Time.unscaledTime + Mathf.Max(2f, refreshSeconds);
            Refresh();
        }

        // Lists the desktop; rebuilds the grid only if what's on it changed.
        void Refresh()
        {
            var items = ListDesktop();
            var key = new System.Text.StringBuilder();
            foreach (var it in items) key.Append(it.ParsingPath).Append('|');
            string k = key.ToString();
            if (k == shownKey) return;
            shownKey = k;
            Build(items);
        }

        List<ShellItem> ListDesktop()
        {
            var result = new List<ShellItem>();
            if (!ShellItem.IsSupported) return result;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var id in new[] { FolderDesktop, FolderPublicDesktop })
            {
                ShellItem folder = null;
                try { folder = ShellItem.FromKnownFolder(id); } catch (Exception) { }
                var children = folder?.GetChildren(maxItems, out _);
                if (children == null) continue;
                foreach (var c in children)
                {
                    if (result.Count >= maxItems) break;
                    if (seen.Add(c.ParsingPath)) result.Add(c);
                }
            }
            // Folders first, then by name (like "Sort by name" on the desktop).
            result.Sort((a, b) =>
            {
                if (a.IsFolder != b.IsFolder) return a.IsFolder ? -1 : 1;
                return string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);
            });
            return result;
        }

        void Build(List<ShellItem> items)
        {
            if (loader != null) { StopCoroutine(loader); loader = null; }
            foreach (var t in tiles) if (t != null) { t.SetActive(false); Destroy(t); }
            tiles.Clear();
            selected = null;

            // Columns run from the far end (by the desktop) toward the front, starting at the left wall,
            // clear of the taskbars along the walls, and one empty row (an icon's worth) away from the
            // taskbar under the desktop.
            float x0 = left + 0.35f + cell.x * 0.5f;
            float start = farZ - 0.45f - cell.y;   // the first row's far edge: one cell clear of the taskbar
            float z0 = start - cell.y * 0.5f;
            int rows = Mathf.Max(1, Mathf.FloorToInt((start - (nearZ + 0.4f)) / cell.y));
            int cols = Mathf.Max(1, Mathf.FloorToInt((right - left - 0.7f) / cell.x));

            var pending = new List<(ShellItem item, MeshRenderer quad)>();
            for (int i = 0; i < items.Count && i < rows * cols; i++)
            {
                int col = i / rows, row = i % rows;
                float x = x0 + col * cell.x, z = z0 - row * cell.y;
                var quad = BuildTile(items[i], new Vector3(x, z + 0.25f, -IconHeight)); // (grid space; icon centred above its name)
                if (quad != null) pending.Add((items[i], quad));
            }
            if (pending.Count > 0) loader = StartCoroutine(LoadIcons(pending));
        }

        // One 3D icon lying above the floor at 'pos', in the grid's space: x across the floor, y toward the
        // desktop, -z up. Returns the quad that shows the real icon (null for folders: a 3D folder model).
        MeshRenderer BuildTile(ShellItem item, Vector3 pos)
        {
            float s = iconSize;
            var root = RuntimeModels.Group(item.Name, grid, pos);
            tiles.Add(root.gameObject);

            // Selection: a highlight on the floor under the icon and its name.
            var plate = RuntimeModels.Box("Selection", grid, new Vector3(pos.x, pos.y - 0.25f, -0.006f),
                new Vector3(cell.x - 0.12f, cell.y - 0.1f, 0.01f), RuntimeModels.Mat(selectColor, 0.3f));
            plate.SetActive(false);
            tiles.Add(plate);

            // The 3D icon at the item's origin, and its name below it and nearer the floor (as on the desktop).
            var model = RuntimeModels.Group("Model", root);
            MeshRenderer quad = null;
            if (item.IsFolder) RuntimeModels.Folder(model, s);
            else quad = RuntimeModels.FileTile(model, s);
            RuntimeModels.Text("Label", root, new Vector3(0f, -LabelBelow, LabelBack), item.Name, 0.17f, labelColor,
                TextAlignmentOptions.Top, cell.x - 0.08f, 2);

            var col = root.gameObject.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, -0.2f, 0.05f);
            col.size = new Vector3(cell.x - 0.12f, s + 0.75f, 0.5f);
            // Like the desktop's icons (MakeInteractive(item, 0.45, 1.1, 0.03) in the scene builder).
            var obj = root.gameObject.AddComponent<DesktopObject>();
            obj.hoverLift = 0.45f;      // the grid's -z: up off the floor
            obj.hoverScale = 1.1f;
            obj.bobAmplitude = 0.03f;
            obj.spinOnClick = true;
            obj.Clicked += () => { Select(plate); Activate(item); };
            return quad;
        }

        // One click, like the desktop screen's icons (DesktopShortcut, AppLauncher).
        float lastLaunch = -10f;
        void Activate(ShellItem item)
        {
            if (Time.unscaledTime - lastLaunch < 1f) return;   // one click opens one thing
            lastLaunch = Time.unscaledTime;
            try
            {
                if (item.IsFolder && FileBrowser.Instance != null) FileBrowser.Instance.OpenFolder(item);
                else if (!item.Launch()) item.Open();             // apps and shortcuts start; other files open
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Floor Icons] Couldn't open " + item.Name + ": " + e.Message);
            }
        }

        void Select(GameObject plate)
        {
            if (selected != null) selected.SetActive(false);
            selected = plate;
            if (plate != null) plate.SetActive(true);
        }

        // The real icons, a few per frame so a full desktop doesn't freeze the scene.
        IEnumerator LoadIcons(List<(ShellItem item, MeshRenderer quad)> pending)
        {
            yield return null;
            int budget = 0;
            foreach (var (item, quad) in pending)
            {
                if (quad == null) continue;
                Texture2D tex = null;
                try { tex = IconCache.Get(item, IconPixels); } catch (Exception) { }
                RuntimeModels.SetIcon(quad, tex, 0.74f * iconSize);   // on the tile's face
                if (++budget >= 4) { budget = 0; yield return null; }
            }
            loader = null;
        }
    }
}
