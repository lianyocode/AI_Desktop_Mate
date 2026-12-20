using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using WindowsDesktopScene.FileBrowsing;

namespace WindowsDesktopScene
{
    /// <summary>
    /// The Esc menu's wallpaper picker: a scrolling grid of the pictures in the user's Pictures folder
    /// (newest first, subfolders not included), plus a "Default" tile for the built-in wallpaper, and the
    /// "Room walls" switch for the room around the desktop.
    /// </summary>
    public partial class PauseMenu
    {
        const int MaxPictures = 100;       // shown in the picker (the newest)
        const int MaxScannedFiles = 20000; // safety limit for huge libraries
        const float TileW = 210f, TileH = 170f, ThumbW = 194f, ThumbH = 112f;
        static readonly Color TileColor = new Color(0.15f, 0.18f, 0.25f);
        static readonly Color ThumbPlaceholder = new Color(0.10f, 0.12f, 0.17f);

        class PictureTile
        {
            public string path; // null = the built-in wallpaper
            public Image background;
            public RawImage thumb;
            public TextMeshProUGUI label;
            public bool thumbRequested;
            public Texture2D ownedThumb;
        }

        DesktopWallpaper wallpaper;

        // Which surface a picture goes on: 0 the desktop's wallpaper, 1.. the room's surfaces
        // (DesktopWalls.SurfaceNames: left wall, right wall, ceiling, floor).
        int pictureTarget;
        TextMeshProUGUI targetValue, targetHint;
        static readonly string[] TargetNames = { "Desktop", "Left wall", "Right wall", "Ceiling", "Floor" };
        int WallSurface => pictureTarget - 1;   // the DesktopWalls surface, when pictureTarget > 0
        RectTransform pickerViewport, pickerContent;
        ScrollRect pickerScroll;
        TextMeshProUGUI pickerStatus, pickerFolder;
        Task<List<string>> scanTask;
        readonly List<PictureTile> tiles = new List<PictureTile>();

        bool PickerOpen => IsOpen && tab == Tab.Wallpaper;

        // ================================================================== building

        // The Wallpaper tab: the pictures folder's path, a scrolling grid of pictures, and Resume.
        // Laid out downward from 'y' (measured from the panel top); returns how far down it reaches.
        float BuildWallpaperPage(RectTransform panel, float y)
        {
            // Where a picked picture goes: the desktop, or one of the room's walls, ceiling or floor.
            targetValue = SelectorRow(panel, "Apply to", Take(ref y, 48f), StepPictureTarget);
            targetHint = Label(panel, "Target Hint", new Vector2(0, Take(ref y, 26f)), new Vector2(1100, 26), "", 15, SubtleText, TextAlignmentOptions.Center);
            y -= 6f;

            pickerFolder = Label(panel, "Folder", new Vector2(0, Take(ref y, 30f)), new Vector2(1100, 30), "", 17, SubtleText, TextAlignmentOptions.Center);
            y -= 10f;
            pickerFolder.overflowMode = TextOverflowModes.Truncate;

            // Scrolling area: viewport (clips) > content (grid that grows with the tiles).
            var vp = new GameObject("Viewport", typeof(RectTransform), typeof(Image), typeof(RectMask2D), typeof(ScrollRect));
            pickerViewport = (RectTransform)vp.transform;
            pickerViewport.SetParent(panel, false);
            pickerViewport.anchoredPosition = new Vector2(0, Take(ref y, 600f));
            pickerViewport.sizeDelta = new Vector2(1160, 600);
            y -= 14f;
            var vpImage = vp.GetComponent<Image>();
            vpImage.color = new Color(0f, 0f, 0f, 0.18f);
            vpImage.raycastTarget = true; // lets the empty space between tiles be dragged

            var content = new GameObject("Content", typeof(RectTransform), typeof(GridLayoutGroup), typeof(ContentSizeFitter));
            pickerContent = (RectTransform)content.transform;
            pickerContent.SetParent(pickerViewport, false);
            pickerContent.anchorMin = new Vector2(0, 1);
            pickerContent.anchorMax = new Vector2(1, 1);
            pickerContent.pivot = new Vector2(0.5f, 1);
            pickerContent.anchoredPosition = Vector2.zero;
            pickerContent.sizeDelta = Vector2.zero;
            var grid = content.GetComponent<GridLayoutGroup>();
            grid.cellSize = new Vector2(TileW, TileH);
            grid.spacing = new Vector2(16, 16);
            grid.padding = new RectOffset(12, 12, 12, 12);
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = 5;
            grid.childAlignment = TextAnchor.UpperCenter;
            content.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            pickerScroll = vp.GetComponent<ScrollRect>();
            pickerScroll.content = pickerContent;
            pickerScroll.viewport = pickerViewport;
            pickerScroll.horizontal = false;
            pickerScroll.vertical = true;
            pickerScroll.movementType = ScrollRect.MovementType.Clamped;
            pickerScroll.scrollSensitivity = 0f; // the mouse wheel is handled in UpdatePicker (same speed with either input system)

            pickerStatus = Label(pickerViewport, "Status", new Vector2(0, -60), new Vector2(1000, 40), "", 20, SubtleText, TextAlignmentOptions.Center);

            // The room around the desktop (DesktopWalls): walls, ceiling and floor with your desktop's icons.
            wallsValue = SelectorRow(panel, "Room walls", Take(ref y, 48f), ToggleWalls);
            y -= 10f;
            floorIconsValue = SelectorRow(panel, "Floor desktop icons", Take(ref y, 48f), ToggleFloorIcons);
            y -= 14f;

            MakeButton(panel, "Resume", new Vector2(0, Take(ref y, 52f)), new Vector2(400, 52), "Resume", AccentColor, () => SetOpen(false));
            return -y;
        }

        PictureTile AddTile(string path)
        {
            var go = new GameObject(path == null ? "Default" : "Picture", typeof(RectTransform), typeof(Image), typeof(Button));
            var rt = (RectTransform)go.transform;
            rt.SetParent(pickerContent, false);

            var bg = go.GetComponent<Image>();
            bg.color = TileColor;
            if (rounded != null)
            {
                bg.sprite = rounded;
                bg.type = Image.Type.Sliced;
                bg.pixelsPerUnitMultiplier = 0.6f;
            }

            var button = go.GetComponent<Button>();
            button.targetGraphic = bg;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            var colors = button.colors;
            colors.normalColor = new Color(0.88f, 0.88f, 0.88f);
            colors.highlightedColor = Color.white;
            colors.pressedColor = new Color(0.70f, 0.70f, 0.70f);
            colors.selectedColor = colors.normalColor;
            colors.colorMultiplier = 1.25f;
            button.colors = colors;

            var thumbGo = new GameObject("Thumb", typeof(RectTransform), typeof(RawImage));
            var thumbRt = (RectTransform)thumbGo.transform;
            thumbRt.SetParent(rt, false);
            thumbRt.anchoredPosition = new Vector2(0, 18);
            thumbRt.sizeDelta = new Vector2(ThumbW, ThumbH);
            var thumb = thumbGo.GetComponent<RawImage>();
            thumb.color = ThumbPlaceholder;
            thumb.raycastTarget = false;

            string name = path == null ? "Default" : Path.GetFileNameWithoutExtension(path);
            var label = Label(rt, "Name", new Vector2(0, -60), new Vector2(ThumbW, 28), name, 15, TextColor, TextAlignmentOptions.Center);
            label.overflowMode = TextOverflowModes.Truncate; // shortened with "..." when its thumbnail loads

            var tile = new PictureTile { path = path, background = bg, thumb = thumb, label = label };
            if (path == null)
            {
                tile.thumbRequested = true;
                ShowDefaultTile(tile);
            }
            button.onClick.AddListener(() => SoundFX.Play(Sfx.Click));
            button.onClick.AddListener(() => ChooseWallpaper(tile));
            tiles.Add(tile);
            return tile;
        }

        // Shows the texture cropped to fill the thumbnail box.
        static void SetThumb(RawImage image, Texture tex, float boxAspect = ThumbW / ThumbH)
        {
            image.texture = tex;
            image.color = Color.white;
            float a = tex.height > 0 ? (float)tex.width / tex.height : boxAspect;
            if (a > boxAspect)
            {
                float w = boxAspect / a;
                image.uvRect = new Rect(0.5f - w * 0.5f, 0f, w, 1f);
            }
            else
            {
                float h = a / boxAspect;
                image.uvRect = new Rect(0f, 0.5f - h * 0.5f, 1f, h);
            }
        }

        // ================================================================== behaviour

        // Fills the Wallpaper tab: "Default" plus every picture found in your Pictures folder.
        void LoadPictures()
        {
            RefreshPictureTarget();
            if (pickerContent == null || tiles.Count > 0 || scanTask != null) return; // already showing them
            ClearTiles();
            pickerContent.anchoredPosition = Vector2.zero;
            AddTile(null);

            string folder = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            if (wallpaper == null)
            {
                pickerFolder.text = "";
                pickerStatus.text = "The wallpaper can't be changed in this scene.";
                scanTask = null;
            }
            else if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
            {
                pickerFolder.text = "";
                pickerStatus.text = "Your Pictures folder wasn't found.";
                scanTask = null;
            }
            else
            {
                RuntimeModels.FitWithDots(pickerFolder, folder);
                pickerStatus.text = "Looking for pictures...";
                scanTask = Task.Run(() => ScanPictures(folder));
            }
            HighlightCurrent();
        }

        void ClearPictures()
        {
            scanTask = null;
            ClearTiles();
        }

        void ClearTiles()
        {
            foreach (var t in tiles)
            {
                if (t.ownedThumb != null) Destroy(t.ownedThumb);
                if (t.background == null) continue;
                t.background.gameObject.SetActive(false); // out of the grid now; destroyed at the end of the frame
                Destroy(t.background.gameObject);
            }
            tiles.Clear();
        }

        // The "Default" tile: the built-in wallpaper for the desktop, a plain wall for the room's surfaces.
        void ShowDefaultTile(PictureTile tile)
        {
            if (pictureTarget == 0)
            {
                tile.label.text = "Default";
                if (wallpaper != null && wallpaper.DefaultTexture != null) SetThumb(tile.thumb, wallpaper.DefaultTexture);
            }
            else
            {
                tile.label.text = "Plain";
                tile.thumb.texture = null;
                tile.thumb.uvRect = new Rect(0f, 0f, 1f, 1f);
                tile.thumb.color = new Color(0.96f, 0.91f, 0.80f); // the walls' cream
            }
        }

        void StepPictureTarget(int d)
        {
            pictureTarget = (pictureTarget + d + TargetNames.Length) % TargetNames.Length;
            foreach (var t in tiles) if (t.path == null) ShowDefaultTile(t);
            RefreshPictureTarget();
            HighlightCurrent();
        }

        void RefreshPictureTarget()
        {
            if (targetValue == null) return;
            targetValue.text = TargetNames[pictureTarget];
            bool wallsOn = walls; // the Room walls setting (the room itself is built a frame later)
            targetHint.text = pictureTarget == 0 ? "Click a picture to use it as the desktop's wallpaper."
                : wallsOn ? "Click a picture to put it on the " + TargetNames[pictureTarget].ToLowerInvariant() + " (\"Plain\" for none)."
                : "Room walls are off: the picture shows when you turn them on (below).";
        }

        void ChooseWallpaper(PictureTile tile)
        {
            if (pictureTarget > 0)
            {
                // One of the room's surfaces.
                bool ok = tile.path == null || File.Exists(tile.path);
                if (ok) ok = DesktopWalls.SetImage(WallSurface, tile.path);
                if (!ok)
                {
                    SoundFX.Play(Sfx.Error);
                    tile.label.text = "Can't open this picture";
                    return;
                }
                HighlightCurrent();
                return;
            }
            if (wallpaper == null) return;
            if (tile.path == null)
            {
                wallpaper.ResetToDefault();
            }
            else if (!File.Exists(tile.path) || !wallpaper.TrySet(tile.path))
            {
                SoundFX.Play(Sfx.Error);
                tile.label.text = "Can't open this picture";
                return;
            }
            HighlightCurrent();
            RefreshValues();
        }

        void HighlightCurrent()
        {
            string current = pictureTarget > 0 ? DesktopWalls.ImagePath(WallSurface) : wallpaper != null ? wallpaper.CurrentPath : "";
            foreach (var t in tiles)
            {
                bool selected = t.path == null ? string.IsNullOrEmpty(current) : string.Equals(t.path, current, StringComparison.OrdinalIgnoreCase);
                t.background.color = selected ? AccentColor : TileColor;
            }
        }

        void UpdatePicker()
        {
            // Folder scan finished: add a tile per picture.
            if (scanTask != null && scanTask.IsCompleted)
            {
                var list = scanTask.Status == TaskStatus.RanToCompletion ? scanTask.Result : null;
                scanTask = null;
                if (list == null || list.Count == 0)
                {
                    pickerStatus.text = "No pictures found in your Pictures folder.";
                }
                else
                {
                    pickerStatus.text = "";
                    foreach (var p in list) AddTile(p);
                    HighlightCurrent();
                    LayoutRebuilder.ForceRebuildLayoutImmediate(pickerContent);
                }
            }

            // Mouse wheel: about one row per two notches.
            float wheel = DesktopInput.Scroll;
            if (wheel != 0f)
            {
                var pos = pickerContent.anchoredPosition;
                float max = Mathf.Max(0f, pickerContent.rect.height - pickerViewport.rect.height);
                pos.y = Mathf.Clamp(pos.y - wheel * 110f, 0f, max);
                pickerContent.anchoredPosition = pos;
                pickerScroll.velocity = Vector2.zero;
            }

            LoadVisibleThumbnails();
        }

        // Windows thumbnails for the tiles in (or near) view, a few milliseconds' worth per frame.
        void LoadVisibleThumbnails()
        {
            var watch = Stopwatch.StartNew();
            Rect view = pickerViewport.rect;
            foreach (var t in tiles)
            {
                if (t.thumbRequested) continue;
                var rt = (RectTransform)t.background.transform;
                float y = pickerViewport.InverseTransformPoint(rt.TransformPoint(rt.rect.center)).y;
                if (y < view.yMin - TileH || y > view.yMax + TileH) continue;

                t.thumbRequested = true;
                RuntimeModels.FitWithDots(t.label, t.label.text);
                var tex = ShellItem.FromPath(t.path)?.GetImage(256);
                if (tex != null)
                {
                    t.ownedThumb = tex;
                    SetThumb(t.thumb, tex);
                }
                if (watch.ElapsedMilliseconds > 10) break;
            }
        }

        // Runs on a worker thread: the newest picture files directly in the folder (subfolders aren't searched).
        // Each file's date comes with the folder listing (no extra request per file), so every file is
        // checked cheaply; up to MaxScannedFiles pictures are compared and the newest MaxPictures kept.
        static List<string> ScanPictures(string root)
        {
            var found = new List<KeyValuePair<string, DateTime>>();
            const FileAttributes skip = FileAttributes.Hidden | FileAttributes.System;
            try
            {
                foreach (var info in new DirectoryInfo(root).EnumerateFiles())
                {
                    if (!DesktopWallpaper.IsImageFile(info.Name)) continue;
                    try
                    {
                        if ((info.Attributes & skip) != 0) continue;
                        found.Add(new KeyValuePair<string, DateTime>(info.FullName, info.LastWriteTimeUtc));
                        if (found.Count >= MaxScannedFiles) break;
                    }
                    catch (Exception) { }
                }
            }
            catch (Exception) { } // no access: show what was found

            found.Sort((a, b) => b.Value.CompareTo(a.Value));
            int count = Math.Min(found.Count, MaxPictures);
            var paths = new List<string>(count);
            for (int i = 0; i < count; i++) paths.Add(found[i].Key);
            return paths;
        }
    }
}
