using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEngine;

namespace WindowsDesktopScene.FileBrowsing
{
    /// <summary>
    /// A 3D file-browser window floating over the desktop. Shows drives ("This PC") or the contents
    /// of a Shell folder as 3D folders, drives and file tiles with real icons/thumbnails.
    /// Double-click a folder to go into it, double-click a file to open it in its Windows app.
    /// Opened from the taskbar search box it becomes a search window: type to search your files by name.
    /// </summary>
    public class FileBrowserWindow : DesktopWindow
    {
        // Window size and grid (world units). The window is resizable; the grid fits as many tiles as it can.
        const float StartWidth = 12f, StartHeight = 7.4f;
        const float TileW = 1.42f, TileH = 1.82f;
        float W => BuiltWidth;  // the size the visuals were built at (see DesktopWindow)
        float H => BuiltHeight;
        int Cols => Mathf.Max(1, Mathf.FloorToInt((W - 0.6f) / TileW)); // room on the right for the scroll bar
        int Rows => Mathf.Max(1, Mathf.FloorToInt((H - 1.58f - 0.15f) / TileH));
        int PageSize => Cols * Rows;
        const int MaxItems = 2000;
        const int IconSize = 128;

        static readonly Color FrameColor = new Color(0.87f, 0.89f, 0.93f);
        static readonly Color PanelColor = new Color(0.985f, 0.987f, 0.99f);
        static readonly Color TextDark = new Color(0.13f, 0.14f, 0.17f);
        static readonly Color TextGray = new Color(0.42f, 0.44f, 0.49f);
        static readonly Color KeyColor = new Color(0.78f, 0.81f, 0.87f);
        static readonly Color SelectColor = new Color(0.78f, 0.87f, 0.99f);

        public ShortcutTarget Shortcut { get; private set; }

        class Location
        {
            public bool drives;
            public ShellItem item;
            public bool search;          // a search-results "folder"
            public string query = "";
            public List<Entry> results;  // search results collected so far
        }

        class Entry
        {
            public ShellItem item;
            public string name;
            public bool isFolder;
            public bool isDrive;
            public float used = -1f;
            public string detail;
        }

        Location current;
        readonly Stack<Location> history = new Stack<Location>();
        List<Entry> entries = new List<Entry>();
        bool truncated;
        int page;

        Transform content;
        TextMeshPro titleText, pathText, pageText, statusText, messageText;
        TextMeshPro backGlyph, upGlyph, prevGlyph, nextGlyph;
        GameObject selectedPlate;
        Coroutine iconLoader;
        int firstIndex;          // first item shown, so resizing keeps your place
        string lastMessage = "";

        // Search state
        FileSearch activeSearch;
        Location searchLocation;
        float searchDebounce = -1f, nextResultsRender;
        bool resultsDirty;
        string shownPath;

        public override string TaskbarGroup => Shortcut == ShortcutTarget.Search ? "Search" : "Explorer";

        /// <summary>Remembers where the window was: "drives", "search:&lt;query&gt;" or a folder's parsing path.</summary>
        public override string SaveData()
        {
            if (current == null) return "";
            if (current.drives) return "drives";
            if (current.search) return "search:" + current.query;
            return current.item.ParsingPath;
        }

        // ================================================================== lifecycle

        public void Init(FileBrowser browser, ShortcutTarget target, string data = null)
        {
            Shortcut = target;
            InitWindow(browser, target.ToString(), StartWidth, StartHeight);

            Location start = null;
            if (target == ShortcutTarget.Search)
                start = new Location { search = true, query = data != null && data.StartsWith("search:") ? data.Substring(7) : "" };
            else if (data == "drives")
                start = new Location { drives = true };
            else if (!string.IsNullOrEmpty(data))
            {
                var saved = ShellItem.FromPath(data); // reopen the folder it showed last time
                if (saved != null) start = new Location { item = saved };
            }

            if (start == null)
            switch (target)
            {
                case ShortcutTarget.ThisPC:
                    start = new Location { drives = true };
                    break;
                case ShortcutTarget.Documents:
                    start = new Location { item = ShellItem.FromKnownFolder(ShellItem.FolderDocuments) };
                    break;
                default:
                    start = new Location { item = ShellItem.FromKnownFolder(ShellItem.FolderRecycleBin) };
                    break;
            }

            if (!ShellItem.IsSupported)
                ShowMessage("File browsing uses the Windows Shell and only works on Windows.");
            else if (!start.drives && !start.search && start.item == null)
                ShowMessage("Couldn't find this folder.");
            else
                Navigate(start, false);
        }

        // Called on open and after every resize: rebuild everything visible at the current size.
        protected override void BuildVisual()
        {
            BuildChrome();
            if (current != null)
            {
                RefreshHeader();
                page = firstIndex / PageSize;
                Render();
            }
            else
            {
                titleText.text = "File Explorer";
                ShowMessage(lastMessage);
            }
        }

        protected override void Update()
        {
            base.Update();
            if (current != null && current.search && IsFront && !PauseMenu.IsOpen) HandleSearchTyping();
            // Keyboard paging (front window only): Up / Page Up for the previous page, Down / Page Down for the next.
            if (IsFront && !PauseMenu.IsOpen)
            {
                if (DesktopInput.KeyDown(DesktopInput.Key3D.Up) || DesktopInput.KeyDown(DesktopInput.Key3D.PageUp)) ChangePage(-1);
                else if (DesktopInput.KeyDown(DesktopInput.Key3D.Down) || DesktopInput.KeyDown(DesktopInput.Key3D.PageDown)) ChangePage(1);
            }
            PumpSearch();
            if (current != null && current.search) UpdateSearchBar();
        }

        void OnDestroy()
        {
            if (activeSearch != null) activeSearch.Cancel();
        }

        // Mouse wheel over the window flips pages.
        public override void OnScroll(float delta) => ChangePage(delta < 0f ? 1 : -1);

        // The scroll bar: one step per page.
        protected override bool ScrollInfo(out float visible, out float position)
        {
            int pages = entries != null ? PageCount() : 1;
            visible = 1f / pages;
            position = pages > 1 ? page / (float)(pages - 1) : 0f;
            return pages > 1;
        }

        protected override void ScrollTo(float position)
        {
            if (entries == null) return;
            int pages = PageCount();
            int target = Mathf.Clamp(Mathf.RoundToInt(position * (pages - 1)), 0, pages - 1);
            if (target != page) ChangePage(target - page);
        }

        // ================================================================== chrome

        void BuildChrome()
        {
            titleText = BuildFrame(FrameColor, TextDark);

            // Toolbar: back, up, path bar, paging
            float barY = H * 0.5f - TitleH - 0.34f;
            backGlyph = MakeKey("Back", new Vector3(-W * 0.5f + 0.45f, barY, -0.12f), new Vector2(0.5f, 0.44f), KeyColor, "<", TextDark, GoBack);
            upGlyph = MakeKey("Up", new Vector3(-W * 0.5f + 1.03f, barY, -0.12f), new Vector2(0.5f, 0.44f), KeyColor, "^", TextDark, GoUp);

            float pathLeft = -W * 0.5f + 1.42f, pathRight = W * 0.5f - 2.55f;
            RuntimeModels.RoundedBox("Path Bar", Visual, new Vector3((pathLeft + pathRight) * 0.5f, barY, -0.1f), pathRight - pathLeft, 0.44f, 0.05f, 0.1f, RuntimeModels.Mat(Color.white, 0.5f));
            pathText = RuntimeModels.Text("Path", Visual, new Vector3(pathLeft + 0.18f, barY, -0.13f), "", 0.18f, TextDark, TextAlignmentOptions.Left, pathRight - pathLeft - 0.36f);
            pathText.rectTransform.pivot = new Vector2(0f, 0.5f);

            prevGlyph = MakeKey("Previous Page", new Vector3(W * 0.5f - 2.2f, barY, -0.12f), new Vector2(0.44f, 0.44f), KeyColor, "<", TextDark, () => ChangePage(-1));
            pageText = RuntimeModels.Text("Page", Visual, new Vector3(W * 0.5f - 1.45f, barY, -0.11f), "", 0.17f, TextGray, TextAlignmentOptions.Center);
            nextGlyph = MakeKey("Next Page", new Vector3(W * 0.5f - 0.7f, barY, -0.12f), new Vector2(0.44f, 0.44f), KeyColor, ">", TextDark, () => ChangePage(1));

            // Content panel and status line
            float panelTop = barY - 0.32f, panelBottom = -H * 0.5f + 0.42f;
            RuntimeModels.Box("Content Panel", Visual, new Vector3(0, (panelTop + panelBottom) * 0.5f, -0.08f), new Vector3(W - 0.24f, panelTop - panelBottom, 0.02f), RuntimeModels.Mat(PanelColor, 0.4f));
            content = RuntimeModels.Group("Content", Visual, new Vector3(0, panelTop, 0));
            BuildScrollBar(panelTop - 0.08f, panelBottom + 0.08f);
            statusText = RuntimeModels.Text("Status", Visual, new Vector3(-W * 0.5f + 0.3f, -H * 0.5f + 0.21f, -0.09f), "", 0.15f, TextGray, TextAlignmentOptions.Left);
            messageText = RuntimeModels.Text("Message", Visual, new Vector3(0, (panelTop + panelBottom) * 0.5f, -0.12f), "", 0.22f, TextGray, TextAlignmentOptions.Center);
        }

        // ================================================================== navigation

        /// <summary>Shows a folder in this window (Back returns to where it was), e.g. a folder icon on the
        /// room's floor. Search windows don't take folders.</summary>
        public bool ShowFolder(ShellItem folder)
        {
            if (folder == null || Shortcut == ShortcutTarget.Search) return false;
            return Navigate(new Location { item = folder }, current != null);
        }

        bool Navigate(Location target, bool remember)
        {
            string error = null;
            List<Entry> list;
            if (target.search)
            {
                if (target.results == null) target.results = new List<Entry>();
                list = target.results;
            }
            else list = target.drives ? ListDrives() : ListFolder(target.item, out error);
            if (list == null)
            {
                statusText.text = error ?? "Can't open this folder.";
                return false;
            }

            if (remember && current != null) history.Push(current);
            current = target;
            entries = list;
            page = 0;

            lastMessage = "";
            RefreshHeader();
            Render();
            if (target.search && target.results.Count == 0 && target.query.Trim().Length > 0 && activeSearch == null)
                StartSearch(); // e.g. a search restored from the saved layout
            return true;
        }

        void RefreshHeader()
        {
            string title = current.search ? "Search" : current.drives ? "This PC" : current.item.Name;
            titleText.text = title;
            shownPath = null;
            pathText.text = current.search ? SearchBarText(true) : current.drives ? "This PC" : current.item.EditingPath;
            gameObject.name = "File Window - " + title;
        }

        void GoBack()
        {
            while (history.Count > 0)
            {
                if (Navigate(history.Pop(), false)) return;
            }
        }

        void GoUp()
        {
            if (current == null || current.drives || current.search) return;
            var parent = current.item.GetParent();
            if (parent == null) return;
            Navigate(parent.IsComputerFolder ? new Location { drives = true } : new Location { item = parent }, true);
        }

        void ChangePage(int delta)
        {
            int pages = PageCount();
            int next = Mathf.Clamp(page + delta, 0, pages - 1);
            if (next == page) return;
            page = next;
            Render();
        }

        int PageCount() => Mathf.Max(1, Mathf.CeilToInt(entries.Count / (float)PageSize));

        void Activate(Entry e)
        {
            if (e.isDrive || e.isFolder) Navigate(new Location { item = e.item }, true);
            else e.item.Open();
        }

        // ================================================================== listing

        List<Entry> ListDrives()
        {
            var list = new List<Entry>();
            truncated = false;
            foreach (var d in DriveInfo.GetDrives())
            {
                var item = ShellItem.FromPath(d.Name);
                if (item == null) continue;
                var e = new Entry { item = item, name = item.Name, isDrive = true, isFolder = true };
                try
                {
                    if (d.IsReady && d.TotalSize > 0)
                    {
                        e.used = 1f - d.AvailableFreeSpace / (float)d.TotalSize;
                        e.detail = FormatSize(d.AvailableFreeSpace) + " free of " + FormatSize(d.TotalSize);
                    }
                }
                catch (Exception) { /* drive not ready (e.g. empty card reader) */ }
                list.Add(e);
            }
            return list;
        }

        List<Entry> ListFolder(ShellItem folder, out string error)
        {
            var children = folder.GetChildren(MaxItems + 1, out error);
            if (children == null) return null;
            truncated = children.Count > MaxItems;
            if (truncated) children.RemoveAt(children.Count - 1);

            var list = new List<Entry>(children.Count);
            foreach (var c in children)
                list.Add(new Entry { item = c, name = c.Name, isFolder = c.IsFolder });
            list.Sort((a, b) =>
            {
                if (a.isFolder != b.isFolder) return a.isFolder ? -1 : 1;
                return string.Compare(a.name, b.name, StringComparison.CurrentCultureIgnoreCase);
            });
            return list;
        }

        static string FormatSize(long bytes)
        {
            double gb = bytes / (1024.0 * 1024.0 * 1024.0);
            return gb >= 1000 ? (gb / 1024.0).ToString("0.0") + " TB" : gb.ToString(gb >= 100 ? "0" : "0.0") + " GB";
        }

        // ================================================================== search

        void HandleSearchTyping()
        {
            DesktopInput.SetIme(true);
            string typed = DesktopInput.ConsumeTypedText();
            string q = current.query;
            if (DesktopInput.CtrlHeld)
            {
                if (DesktopInput.KeyDown(DesktopInput.Key3D.V))
                    q += (GUIUtility.systemCopyBuffer ?? "").Replace("\r", " ").Replace("\n", " ");
            }
            else if (!string.IsNullOrEmpty(typed))
            {
                foreach (char c in typed)
                {
                    if (c == '\b') { if (q.Length > 0) q = q.Substring(0, q.Length - 1); }
                    else if (c == '\r' || c == '\n') searchDebounce = 0f; // search now
                    else if (c >= ' ') q += c;
                }
            }
            if (q != current.query)
            {
                current.query = q;
                searchDebounce = Time.unscaledTime + 0.35f; // wait for a pause in typing
            }
            if (searchDebounce >= 0f && Time.unscaledTime >= searchDebounce)
            {
                searchDebounce = -1f;
                StartSearch();
            }
        }

        void StartSearch()
        {
            if (activeSearch != null) activeSearch.Cancel();
            activeSearch = null;
            searchLocation = current;
            current.results = new List<Entry>();
            entries = current.results;
            page = 0;
            if (current.query.Trim().Length > 0) activeSearch = new FileSearch(current.query.Trim());
            Render();
        }

        // Moves finished results from the search thread into the window, a few per frame.
        void PumpSearch()
        {
            if (activeSearch == null || searchLocation == null) return;
            bool wasDone = activeSearch.Done; // read first: the thread sets Done only after its last result
            int budget = 40;
            while (budget-- > 0 && activeSearch.TryTake(out string path))
            {
                var item = ShellItem.FromPath(path);
                if (item == null) continue;
                string dir = Path.GetDirectoryName(path) ?? "";
                searchLocation.results.Add(new Entry { item = item, name = item.Name, isFolder = item.IsFolder, detail = ShortenPath(dir) });
                resultsDirty = true;
            }
            bool finished = wasDone && budget > 0;
            if ((resultsDirty || finished) && Time.unscaledTime >= nextResultsRender)
            {
                nextResultsRender = Time.unscaledTime + 0.4f;
                resultsDirty = false;
                searchLocation.results.Sort((a, b) =>
                {
                    if (a.isFolder != b.isFolder) return a.isFolder ? -1 : 1;
                    return string.Compare(a.name, b.name, StringComparison.CurrentCultureIgnoreCase);
                });
                if (current == searchLocation) Render();
                if (finished) activeSearch = null;
            }
        }

        void UpdateSearchBar()
        {
            string text = SearchBarText(IsFront && Mathf.FloorToInt(Time.unscaledTime / 0.53f) % 2 == 0);
            if (text != shownPath)
            {
                shownPath = text;
                pathText.text = text;
            }
        }

        string SearchBarText(bool caret)
        {
            string composing = IsFront ? DesktopInput.CompositionString : "";
            return "Search:  " + current.query + composing + (caret ? "|" : "");
        }

        string SearchStatus()
        {
            int n = entries.Count;
            string count = n == 1 ? "1 result" : n + " results";
            if (activeSearch != null && !activeSearch.Done) return "Searching...  " + count;
            if (searchLocation != null && current == searchLocation && n >= FileSearch.MaxResults) return count + " (showing the first " + FileSearch.MaxResults + ")";
            return current.query.Trim().Length > 0 ? count : "";
        }

        string SearchEmptyMessage()
        {
            if (current.query.Trim().Length == 0)
                return "Type to search your files by name\n(Desktop, Documents, Downloads, Pictures, Music, Videos, OneDrive)";
            return activeSearch != null ? "Searching..." : "No files found.";
        }

        static string ShortenPath(string dir)
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrEmpty(home) && dir.StartsWith(home, StringComparison.OrdinalIgnoreCase)) dir = "~" + dir.Substring(home.Length);
            return dir;
        }

        // ================================================================== rendering

        void Render()
        {
            if (iconLoader != null) StopCoroutine(iconLoader);
            for (int i = content.childCount - 1; i >= 0; i--)
            {
                var old = content.GetChild(i).gameObject;
                old.SetActive(false); // gone now (Destroy only happens at the end of the frame)
                Destroy(old);
            }
            selectedPlate = null;

            int pages = PageCount();
            page = Mathf.Clamp(page, 0, pages - 1);
            pageText.text = (page + 1) + " / " + pages;
            SetEnabled(prevGlyph, page > 0);
            SetEnabled(nextGlyph, page < pages - 1);
            SetEnabled(backGlyph, history.Count > 0);
            SetEnabled(upGlyph, current != null && !current.drives && !current.search);

            if (current != null && current.search)
            {
                statusText.text = SearchStatus();
                messageText.text = entries.Count == 0 ? SearchEmptyMessage() : "";
            }
            else
            {
                string count = entries.Count == 1 ? "1 item" : entries.Count + " items";
                statusText.text = truncated ? count + " (showing the first " + MaxItems + ")" : count;
                messageText.text = entries.Count == 0 ? "This folder is empty." : "";
            }

            var pending = new List<(ShellItem item, MeshRenderer quad)>();
            int start = page * PageSize, end = Mathf.Min(entries.Count, start + PageSize);
            firstIndex = start;
            int cols = Cols;
            float gridLeft = -cols * TileW * 0.5f;
            for (int i = start; i < end; i++)
            {
                int index = i - start, col = index % cols, row = index / cols;
                var pos = new Vector3(gridLeft + TileW * (col + 0.5f), -0.1f - TileH * (row + 0.5f), -0.14f);
                var quad = BuildTile(entries[i], pos);
                if (quad != null) pending.Add((entries[i].item, quad));
            }
            if (pending.Count > 0) iconLoader = StartCoroutine(LoadIcons(pending));
        }

        MeshRenderer BuildTile(Entry e, Vector3 pos)
        {
            var root = RuntimeModels.Group(e.name, content, pos);
            var plate = RuntimeModels.Box("Selection", root, new Vector3(0, -0.05f, 0.04f), new Vector3(TileW - 0.08f, TileH - 0.08f, 0.01f), RuntimeModels.Mat(SelectColor, 0.3f));
            plate.SetActive(false);

            var model = RuntimeModels.Group("Model", root, new Vector3(0, 0.28f, 0));
            MeshRenderer quad = null;
            if (e.isDrive) RuntimeModels.Drive(model, 1.0f, e.used);
            else if (e.isFolder) RuntimeModels.Folder(model, 0.9f);
            else quad = RuntimeModels.FileTile(model, 0.9f);

            RuntimeModels.Text("Label", root, new Vector3(0, -0.36f, 0.02f), e.name, 0.15f, TextDark, TextAlignmentOptions.Top, TileW - 0.12f, 2);
            if (!string.IsNullOrEmpty(e.detail))
                RuntimeModels.Text("Detail", root, new Vector3(0, -0.74f, 0.02f), e.detail, 0.12f, TextGray, TextAlignmentOptions.Top, TileW - 0.06f, 1);

            var col = root.gameObject.AddComponent<BoxCollider>();
            col.center = new Vector3(0, -0.05f, -0.1f);
            col.size = new Vector3(TileW - 0.12f, TileH - 0.12f, 0.35f);
            var obj = root.gameObject.AddComponent<DesktopObject>();
            obj.hoverLift = 0.25f;
            obj.hoverScale = 1.06f;
            obj.spinOnClick = false;
            obj.Clicked += () => Select(plate);
            obj.DoubleClicked += () => Activate(e);
            return quad;
        }

        void Select(GameObject plate)
        {
            if (selectedPlate != null) selectedPlate.SetActive(false);
            selectedPlate = plate;
            if (plate != null) plate.SetActive(true);
        }

        static void SetEnabled(TextMeshPro glyph, bool enabled)
        {
            if (glyph != null) glyph.alpha = enabled ? 1f : 0.3f;
        }

        void ShowMessage(string text)
        {
            lastMessage = text;
            messageText.text = text;
            statusText.text = "";
        }

        // Loads real icons/thumbnails a few per frame so big folders don't freeze the scene.
        IEnumerator LoadIcons(List<(ShellItem item, MeshRenderer quad)> pending)
        {
            yield return null;
            int budget = 0;
            foreach (var (item, quad) in pending)
            {
                if (quad == null) continue;
                var tex = IconCache.Get(item, IconSize);
                RuntimeModels.SetIcon(quad, tex, 0.74f * 0.9f);
                if (++budget >= 3)
                {
                    budget = 0;
                    yield return null;
                }
            }
            iconLoader = null;
        }
    }
}
