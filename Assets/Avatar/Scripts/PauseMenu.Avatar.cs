using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using WindowsDesktopScene.FileBrowsing;

namespace WindowsDesktopScene
{
    /// <summary>
    /// The Esc menu's Avatar tab: the .vrm files in the avatars folder as tiles (thumbnail and name
    /// from the file), plus "None". Click one to show that avatar on the desktop.
    /// </summary>
    public partial class PauseMenu
    {
        const float AvatarTileW = 210f, AvatarTileH = 250f, AvatarThumb = 180f;

        class AvatarTile
        {
            public string path; // null = no avatar
            public Image background;
            public RawImage thumb;
            public TextMeshProUGUI label;
            public Texture2D ownedThumb;
        }

        DesktopAvatar avatar;
        RectTransform avatarViewport, avatarContent;
        ScrollRect avatarScroll;
        TextMeshProUGUI avatarFolderText, avatarStatus, avatarEmpty;
        Task<List<DesktopAvatar.AvatarFile>> avatarScan;
        readonly List<AvatarTile> avatarTiles = new List<AvatarTile>();

        // ================================================================== building

        float BuildAvatarPage(RectTransform panel, float y)
        {
            avatarFolderText = Label(panel, "Folder", new Vector2(0, Take(ref y, 30f)), new Vector2(1100, 30), "", 17, SubtleText, TextAlignmentOptions.Center);
            avatarFolderText.overflowMode = TextOverflowModes.Truncate;
            y -= 10f;

            var vp = new GameObject("Viewport", typeof(RectTransform), typeof(Image), typeof(RectMask2D), typeof(ScrollRect));
            avatarViewport = (RectTransform)vp.transform;
            avatarViewport.SetParent(panel, false);
            avatarViewport.anchoredPosition = new Vector2(0, Take(ref y, 560f));
            avatarViewport.sizeDelta = new Vector2(1160, 560);
            var vpImage = vp.GetComponent<Image>();
            vpImage.color = new Color(0f, 0f, 0f, 0.18f);
            vpImage.raycastTarget = true;

            var content = new GameObject("Content", typeof(RectTransform), typeof(GridLayoutGroup), typeof(ContentSizeFitter));
            avatarContent = (RectTransform)content.transform;
            avatarContent.SetParent(avatarViewport, false);
            avatarContent.anchorMin = new Vector2(0, 1);
            avatarContent.anchorMax = new Vector2(1, 1);
            avatarContent.pivot = new Vector2(0.5f, 1);
            avatarContent.anchoredPosition = Vector2.zero;
            avatarContent.sizeDelta = Vector2.zero;
            var grid = content.GetComponent<GridLayoutGroup>();
            grid.cellSize = new Vector2(AvatarTileW, AvatarTileH);
            grid.spacing = new Vector2(16, 16);
            grid.padding = new RectOffset(12, 12, 12, 12);
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = 5;
            grid.childAlignment = TextAnchor.UpperCenter;
            content.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            avatarScroll = vp.GetComponent<ScrollRect>();
            avatarScroll.content = avatarContent;
            avatarScroll.viewport = avatarViewport;
            avatarScroll.horizontal = false;
            avatarScroll.vertical = true;
            avatarScroll.movementType = ScrollRect.MovementType.Clamped;
            avatarScroll.scrollSensitivity = 0f;

            avatarEmpty = Label(avatarViewport, "Empty", new Vector2(0, -40), new Vector2(1000, 60), "", 19, SubtleText, TextAlignmentOptions.Center);
            avatarEmpty.textWrappingMode = TextWrappingModes.Normal;
            y -= 8f;
            avatarStatus = Label(panel, "Status", new Vector2(0, Take(ref y, 30f)), new Vector2(1100, 30), "", 18, TextColor, TextAlignmentOptions.Center);
            y -= 10f;

            float buttonsY = Take(ref y, 52f);
            MakeButton(panel, "Open Folder", new Vector2(-170, buttonsY), new Vector2(300, 52), "Open avatars folder", NeutralColor, OpenAvatarFolder, 20);
            MakeButton(panel, "Resume", new Vector2(170, buttonsY), new Vector2(300, 52), "Resume", AccentColor, () => SetOpen(false));
            return -y;
        }

        AvatarTile AddAvatarTile(string path, string title, string author, byte[] thumbnail)
        {
            var go = new GameObject(path == null ? "None" : "Avatar", typeof(RectTransform), typeof(Image), typeof(Button));
            var rt = (RectTransform)go.transform;
            rt.SetParent(avatarContent, false);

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
            thumbRt.anchoredPosition = new Vector2(0, 22);
            thumbRt.sizeDelta = new Vector2(AvatarThumb, AvatarThumb);
            var thumb = thumbGo.GetComponent<RawImage>();
            thumb.color = ThumbPlaceholder;
            thumb.raycastTarget = false;

            var tile = new AvatarTile { path = path, background = bg, thumb = thumb };
            if (path == null)
            {
                Label(thumbRt, "None Glyph", Vector2.zero, new Vector2(AvatarThumb, AvatarThumb), "None", 26, SubtleText, TextAlignmentOptions.Center, FontStyles.Bold);
            }
            else if (thumbnail != null)
            {
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (tex.LoadImage(thumbnail, true))
                {
                    tile.ownedThumb = tex;
                    SetThumb(thumb, tex, 1f);
                }
                else Destroy(tex);
            }

            tile.label = Label(rt, "Name", new Vector2(0, -88), new Vector2(AvatarThumb + 10, 26), path == null ? "No avatar" : title, 16, TextColor, TextAlignmentOptions.Center, FontStyles.Bold);
            tile.label.overflowMode = TextOverflowModes.Truncate;
            RuntimeModels.FitWithDots(tile.label, tile.label.text);
            if (!string.IsNullOrEmpty(author))
            {
                var by = Label(rt, "Author", new Vector2(0, -111), new Vector2(AvatarThumb + 10, 22), "by " + author, 13, SubtleText, TextAlignmentOptions.Center);
                by.overflowMode = TextOverflowModes.Truncate;
                RuntimeModels.FitWithDots(by, by.text);
            }

            button.onClick.AddListener(() => SoundFX.Play(Sfx.Click));
            button.onClick.AddListener(() => ChooseAvatar(tile));
            avatarTiles.Add(tile);
            return tile;
        }

        // ================================================================== behaviour

        void LoadAvatars()
        {
            if (avatarContent == null || avatarTiles.Count > 0 || avatarScan != null) return;
            ClearAvatarTiles();
            avatarContent.anchoredPosition = Vector2.zero;
            AddAvatarTile(null, null, null, null);
            string folder = DesktopAvatar.Folder;
            RuntimeModels.FitWithDots(avatarFolderText, "Avatars folder:  " + folder);
            avatarEmpty.text = "Looking for avatars...";
            avatarScan = Task.Run(() => DesktopAvatar.ListFiles(folder));
            RefreshAvatarState();
        }

        void ClearAvatars()
        {
            avatarScan = null;
            ClearAvatarTiles();
        }

        void ClearAvatarTiles()
        {
            foreach (var t in avatarTiles)
            {
                if (t.ownedThumb != null) Destroy(t.ownedThumb);
                if (t.background == null) continue;
                t.background.gameObject.SetActive(false);
                Destroy(t.background.gameObject);
            }
            avatarTiles.Clear();
        }

        void UpdateAvatars()
        {
            if (avatarScan != null && avatarScan.IsCompleted)
            {
                var list = avatarScan.Status == TaskStatus.RanToCompletion ? avatarScan.Result : null;
                avatarScan = null;
                if (list == null || list.Count == 0)
                    avatarEmpty.text = "No .vrm avatars found.\nPut .vrm files in the avatars folder (click \"Open avatars folder\"), then reopen this tab.";
                else
                {
                    avatarEmpty.text = "";
                    foreach (var f in list) AddAvatarTile(f.path, f.title, f.author, f.thumbnail);
                    LayoutRebuilder.ForceRebuildLayoutImmediate(avatarContent);
                }
                RefreshAvatarState();
            }

            float wheel = DesktopInput.Scroll;
            if (wheel != 0f)
            {
                var pos = avatarContent.anchoredPosition;
                float max = Mathf.Max(0f, avatarContent.rect.height - avatarViewport.rect.height);
                pos.y = Mathf.Clamp(pos.y - wheel * 110f, 0f, max);
                avatarContent.anchoredPosition = pos;
                avatarScroll.velocity = Vector2.zero;
            }
        }

        void ChooseAvatar(AvatarTile tile)
        {
            if (avatar == null) return;
            if (tile.path == null) avatar.Clear();
            else if (!File.Exists(tile.path)) { SoundFX.Play(Sfx.Error); avatarStatus.text = "That file is gone."; return; }
            else if (!string.Equals(tile.path, avatar.CurrentPath, StringComparison.OrdinalIgnoreCase) || avatar.LastError != null) avatar.Load(tile.path);
            RefreshAvatarState();
        }

        void OnAvatarChanged() => RefreshAvatarState();

        // Highlights the avatar in use and shows loading progress or errors.
        void RefreshAvatarState()
        {
            if (avatarStatus == null || avatar == null) return;
            string current = avatar.CurrentPath;
            foreach (var t in avatarTiles)
            {
                bool selected = t.path == null ? string.IsNullOrEmpty(current) : string.Equals(t.path, current, StringComparison.OrdinalIgnoreCase);
                t.background.color = selected ? AccentColor : TileColor;
            }
            if (avatar.IsLoading) avatarStatus.text = "Loading " + Path.GetFileName(current) + "...";
            else if (avatar.LastError != null) avatarStatus.text = "Couldn't load that avatar: " + avatar.LastError;
            else avatarStatus.text = string.IsNullOrEmpty(current) ? "" : "Drag the avatar to move it; click it to say hi.";
        }

        void OpenAvatarFolder()
        {
            string folder = DesktopAvatar.Folder;
            try
            {
                Directory.CreateDirectory(folder);
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
                System.Diagnostics.Process.Start("explorer.exe", "\"" + folder + "\"");
#else
                Application.OpenURL("file://" + folder);
#endif
            }
            catch (Exception e)
            {
                avatarStatus.text = "Couldn't open the folder: " + e.Message;
            }
        }
    }
}
