using System;
using TMPro;
using UnityEngine;

namespace WindowsDesktopScene.FileBrowsing
{
    /// <summary>
    /// Base for resizable 3D windows floating over the desktop (file browser, search, terminal, AI chat).
    ///
    /// The window keeps a few persistent objects (body collider, title-bar drag handle, resize handles)
    /// and puts everything visible under a "Visual" child. When the window is resized, Visual is thrown
    /// away and rebuilt at the new size by BuildVisual(), while the window's state (folder, terminal
    /// session, chat...) lives in fields and carries over.
    ///
    /// During a resize drag only a light outline (frame, title bar, buttons, grip) follows the mouse;
    /// the content stays as it was, pinned to the top-left corner, and is rebuilt once when the drag ends.
    ///
    /// Windows can be minimized: they fly down into their taskbar button and fly back up when restored.
    /// </summary>
    public abstract class DesktopWindow : MonoBehaviour
    {
        protected const float TitleH = 0.5f;
        const float PreviewInterval = 0.02f; // how often the outline follows a resize drag (seconds)
        const float MinimizeTime = 0.3f;
        const float MinimizedScale = 0.03f;

        [NonSerialized] public float TargetZ;

        /// <summary>Identifies the window for "one window per shortcut" and for saving the layout.</summary>
        public string WindowKey { get; private set; }

        /// <summary>Which taskbar button this window belongs to ("Explorer", "Terminal", "AIChat", "Search").</summary>
        public abstract string TaskbarGroup { get; }

        /// <summary>True when this is the front-most visible window (it gets keyboard input).</summary>
        // While the avatar's chat balloon has the keyboard, no window takes typing.
        public bool IsFront => owner != null && owner.FrontWindow == this && !AvatarChat.HasKeyboard;

        public bool IsMinimized { get; private set; }
        public bool IsMinimizing => anim == Anim.Minimizing;
        /// <summary>Visible on the desktop (not minimized or flying down).</summary>
        public bool IsShown => !IsMinimized && anim != Anim.Minimizing;

        public float Width { get; private set; }
        public float Height { get; private set; }

        /// <summary>The size Visual was last built at. During a resize drag this stays at the old size until
        /// the drag ends, so content code should lay itself out with these, not Width/Height.</summary>
        protected float BuiltWidth { get; private set; }
        protected float BuiltHeight { get; private set; }
        protected virtual Vector2 MinSize => new Vector2(6f, 4f);

        /// <summary>Sets the size as is (no limits, no rebuild): for stand-ins such as the overlay's window ledges.</summary>
        protected void SetSizeDirect(float width, float height) { Width = width; Height = height; }
        protected virtual Vector2 MaxSize => new Vector2(18f, 10.2f);

        /// <summary>Where the window sits when it isn't minimized (used to save the layout).</summary>
        public Vector3 RestPosition => IsMinimized || anim != Anim.None ? normalPos : transform.position;

        /// <summary>Parent for everything visible; rebuilt on resize.</summary>
        protected Transform Visual { get; private set; }

        protected FileBrowser owner;
        float openAnim, lastPreview = -10f;

        // Live resize: the outline shown during the drag, and the frame it stands in for.
        bool resizing, previewPending;
        Transform framePreview, frameGroup;
        TextMeshPro frameTitle;
        Color frameColor, frameTitleColor;

        enum Anim { None, Minimizing, Restoring }
        Anim anim;
        float animT;
        Vector3 normalPos;

        BoxCollider body;
        Transform titleHandle, rightHandle, bottomHandle, cornerHandle;

        /// <summary>Subclasses build all visible parts here, under Visual, for the current Width/Height.</summary>
        protected abstract void BuildVisual();

        /// <summary>Extra state to remember between runs (folder, terminal folder, chat model...).</summary>
        public virtual string SaveData() => "";

        protected void InitWindow(FileBrowser browser, string key, float width, float height)
        {
            owner = browser;
            WindowKey = key;
            TargetZ = transform.position.z;
            transform.localScale = Vector3.one * 0.85f;
            Width = Mathf.Clamp(width, MinSize.x, MaxSize.x);
            Height = Mathf.Clamp(height, MinSize.y, MaxSize.y);
            CreateHandles();
            RebuildNow();
            SoundFX.Play(Sfx.Open);
        }

        protected virtual void Update()
        {
            if (anim != Anim.None)
            {
                UpdateMinimizeAnimation();
                return;
            }
            if (IsMinimized) return;

            // Slide to the stacking depth and play a small open animation.
            var p = transform.position;
            p.z = Mathf.Lerp(p.z, TargetZ, 1f - Mathf.Exp(-12f * Time.unscaledDeltaTime));
            transform.position = p;
            if (openAnim < 1f)
            {
                openAnim = Mathf.Min(1f, openAnim + Time.unscaledDeltaTime * 5f);
                float e = 1f - Mathf.Pow(1f - openAnim, 3f);
                transform.localScale = Vector3.one * Mathf.Lerp(0.85f, 1f, e);
            }

            if (previewPending && Time.unscaledTime - lastPreview >= PreviewInterval) BuildFramePreview();
            UpdateScrollBar();
        }

        /// <summary>Called by DesktopInteraction when the mouse presses anywhere on this window.</summary>
        public void Press()
        {
            if (owner != null) owner.Focus(this);
        }

        /// <summary>Mouse wheel over the window (positive = wheel up).</summary>
        public virtual void OnScroll(float delta) { }

        public virtual void Close()
        {
            SoundFX.Play(Sfx.Close);
            if (owner != null) owner.Closed(this);
            Destroy(gameObject);
        }

        // ================================================================== minimize / restore

        public void Minimize()
        {
            if (IsMinimized || anim == Anim.Minimizing) return;
            if (anim == Anim.None)
            {
                normalPos = transform.position;
                animT = 0f;
            }
            else animT = 1f - Mathf.Clamp01(animT); // reverse a restore that's still playing
            openAnim = 1f;
            anim = Anim.Minimizing;
            SetCollidersEnabled(false);
            SoundFX.Play(Sfx.Minimize);
            if (owner != null) owner.Restack();
        }

        public void Restore()
        {
            if (!IsMinimized && anim != Anim.Minimizing)
            {
                if (owner != null) owner.Focus(this);
                return;
            }
            if (IsMinimized)
            {
                SetPartsActive(true);
                SetCollidersEnabled(false);
                animT = 0f;
            }
            else animT = 1f - Mathf.Clamp01(animT); // reverse a minimize that's still playing
            IsMinimized = false;
            anim = Anim.Restoring;
            SoundFX.Play(Sfx.Restore);
            if (owner != null) owner.Focus(this);
        }

        /// <summary>Starts minimized without animating (used when restoring the saved layout).</summary>
        public void MinimizeImmediately()
        {
            normalPos = transform.position;
            openAnim = 1f;
            anim = Anim.None;
            IsMinimized = true;
            transform.position = TaskbarTarget();
            transform.localScale = Vector3.one * MinimizedScale;
            SetPartsActive(false);
            if (owner != null) owner.Restack();
        }

        void UpdateMinimizeAnimation()
        {
            animT += Time.unscaledDeltaTime / MinimizeTime;
            float k = Mathf.Clamp01(animT);
            float e = k * k * (3f - 2f * k);
            var dock = TaskbarTarget();
            var home = new Vector3(normalPos.x, normalPos.y, TargetZ);

            if (anim == Anim.Minimizing)
            {
                transform.position = Vector3.Lerp(home, dock, e);
                transform.localScale = Vector3.one * Mathf.Lerp(1f, MinimizedScale, e);
                if (k >= 1f)
                {
                    anim = Anim.None;
                    IsMinimized = true;
                    SetPartsActive(false);
                }
            }
            else
            {
                transform.position = Vector3.Lerp(dock, home, e);
                transform.localScale = Vector3.one * Mathf.Lerp(MinimizedScale, 1f, e);
                if (k >= 1f)
                {
                    anim = Anim.None;
                    transform.position = home;
                    transform.localScale = Vector3.one;
                    SetCollidersEnabled(true);
                }
            }
        }

        Vector3 TaskbarTarget()
        {
            var button = TaskbarButton.PositionFor(TaskbarGroup);
            return button ?? new Vector3(0f, -5.2f, -0.5f);
        }

        void SetPartsActive(bool active)
        {
            foreach (Transform child in transform) child.gameObject.SetActive(active);
            if (body != null) body.enabled = active;
        }

        void SetCollidersEnabled(bool enabled)
        {
            if (body != null) body.enabled = enabled;
            foreach (var handle in new[] { titleHandle, rightHandle, bottomHandle, cornerHandle })
                if (handle != null) handle.GetComponent<BoxCollider>().enabled = enabled;
        }

        // ================================================================== resizing

        /// <summary>World position of the window's top-left corner (stays put while resizing).</summary>
        public Vector3 TopLeftWorld
        {
            get
            {
                float s = transform.lossyScale.x;
                return transform.position + new Vector3(-Width * 0.5f * s, Height * 0.5f * s, 0f);
            }
        }

        /// <summary>Sets a new size during a drag, keeping the top-left corner at 'topLeft'. Only the outline
        /// follows; the content keeps its old layout (pinned to the top-left) until FinishResize.</summary>
        public void Resize(float width, float height, Vector3 topLeft)
        {
            width = Mathf.Clamp(width, MinSize.x, MaxSize.x);
            height = Mathf.Clamp(height, MinSize.y, MaxSize.y);
            if (Mathf.Approximately(width, Width) && Mathf.Approximately(height, Height)) return;
            Width = width;
            Height = height;

            float s = transform.lossyScale.x;
            var pos = topLeft + new Vector3(width * 0.5f * s, -height * 0.5f * s, 0f);
            pos.z = transform.position.z;
            transform.position = pos;
            LayoutHandles();

            if (!resizing)
            {
                resizing = true;
                if (frameGroup != null) frameGroup.gameObject.SetActive(false); // the outline replaces it
            }
            // Keep the old content where it was on screen: its top-left corner stays on the window's.
            if (Visual != null)
                Visual.localPosition = new Vector3((BuiltWidth - Width) * 0.5f, (Height - BuiltHeight) * 0.5f, 0f);
            previewPending = true;
        }

        /// <summary>Called when a resize drag ends: lay everything out once at the final size.</summary>
        public void FinishResize()
        {
            if (!resizing) return;
            RebuildNow();
        }

        /// <summary>Puts the window back where it was saved (centre position and size).</summary>
        public void ApplySavedRect(Vector2 center, float width, float height)
        {
            Width = Mathf.Clamp(width, MinSize.x, MaxSize.x);
            Height = Mathf.Clamp(height, MinSize.y, MaxSize.y);
            transform.position = new Vector3(Mathf.Clamp(center.x, -9f, 9f), Mathf.Clamp(center.y, -4.2f, 5f), transform.position.z);
            LayoutHandles();
            RebuildNow();
        }

        void RebuildNow()
        {
            resizing = false;
            previewPending = false;
            DestroyFramePreview();
            frameGroup = null;
            frameTitle = null;
            scrollTrack = scrollThumb = null;
            BuiltWidth = Width;
            BuiltHeight = Height;
            if (Visual != null)
            {
                Visual.gameObject.SetActive(false); // hide at once; Destroy happens at the end of the frame
                Destroy(Visual.gameObject);
            }
            Visual = new GameObject("Visual").transform;
            Visual.SetParent(transform, false);
            BuildVisual();
        }

        // ================================================================== scroll bar

        // A vertical scroll bar inside the right edge of the content: a track, and a thumb sized to how
        // much of the content is visible and placed at where it is. Drag the thumb, or press anywhere on
        // the track to jump there (and keep dragging). Hidden while the content fits.
        Transform scrollTrack, scrollThumb;
        float scrollTop, scrollBottom, scrollGrab;
        const float ScrollBarWidth = 0.12f;
        static readonly Color TrackColor = new Color(0.80f, 0.82f, 0.87f);
        static readonly Color ThumbColor = new Color(0.52f, 0.56f, 0.64f);

        /// <summary>How much of the content is visible (0..1) and where the view is (0 = top, 1 = bottom).
        /// Return false if there's nothing to scroll.</summary>
        protected virtual bool ScrollInfo(out float visible, out float position) { visible = 1f; position = 0f; return false; }

        /// <summary>Moves the view to 'position' (0 = top, 1 = bottom), from the scroll bar.</summary>
        protected virtual void ScrollTo(float position) { }

        /// <summary>Builds the scroll bar under Visual, between 'top' and 'bottom' (Visual's y), just inside
        /// the window's right edge. Call from BuildVisual; content should stay left of Width/2 - 0.3.</summary>
        protected void BuildScrollBar(float top, float bottom)
        {
            if (top - bottom < 0.3f) return;
            scrollTop = top; scrollBottom = bottom;
            float x = BuiltWidth * 0.5f - 0.2f;
            scrollTrack = RuntimeModels.RoundedBox("Scroll Track", Visual, new Vector3(x, (top + bottom) * 0.5f, -0.1f),
                ScrollBarWidth, top - bottom, 0.02f, ScrollBarWidth * 0.5f, RuntimeModels.Mat(TrackColor, 0.4f));
            var col = scrollTrack.gameObject.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, 0f, -0.04f);
            col.size = new Vector3(ScrollBarWidth + 0.1f, top - bottom, 0.1f);
            scrollTrack.gameObject.AddComponent<ScrollBarHandle>().window = this;
            scrollThumb = RuntimeModels.Box("Scroll Thumb", Visual, new Vector3(x, top, -0.12f),
                new Vector3(ScrollBarWidth - 0.02f, 0.3f, 0.03f), RuntimeModels.Mat(ThumbColor, 0.5f)).transform;
            UpdateScrollBar();
        }

        void UpdateScrollBar()
        {
            if (scrollThumb == null) return;
            // Only shown when the content doesn't fit (track, thumb and its click area together).
            bool can = ScrollInfo(out float visible, out float position) && visible < 0.999f;
            if (scrollThumb.gameObject.activeSelf != can) scrollThumb.gameObject.SetActive(can);
            if (scrollTrack != null && scrollTrack.gameObject.activeSelf != can) scrollTrack.gameObject.SetActive(can);
            if (!can) return;
            float span = scrollTop - scrollBottom;
            float h = Mathf.Max(0.25f, span * Mathf.Clamp01(visible));
            float y = Mathf.Lerp(scrollTop - h * 0.5f, scrollBottom + h * 0.5f, Mathf.Clamp01(position));
            var p = scrollThumb.localPosition;
            scrollThumb.localPosition = new Vector3(p.x, y, p.z);
            var s = scrollThumb.localScale;
            scrollThumb.localScale = new Vector3(s.x, h, s.z);
        }

        /// <summary>From the scroll bar's handle: the pointer pressed (begin) or moved on the track.</summary>
        public void ScrollFromPointer(Ray ray, bool begin)
        {
            if (scrollThumb == null || Visual == null) return;
            if (!ScrollInfo(out float visible, out _) || visible >= 0.999f) return;
            var plane = new Plane(Vector3.back, scrollThumb.position);
            if (!plane.Raycast(ray, out float d)) return;
            float y = Visual.InverseTransformPoint(ray.GetPoint(d)).y;
            float h = scrollThumb.localScale.y, thumbY = scrollThumb.localPosition.y;
            if (begin) scrollGrab = Mathf.Abs(y - thumbY) <= h * 0.5f ? thumbY - y : 0f; // on the thumb: keep the grab
            float top = scrollTop - h * 0.5f, bottom = scrollBottom + h * 0.5f;
            ScrollTo(top - bottom > 1e-4f ? Mathf.Clamp01((top - (y + scrollGrab)) / (top - bottom)) : 0f);
            UpdateScrollBar();
        }

        // ================================================================== persistent handles

        void CreateHandles()
        {
            body = gameObject.AddComponent<BoxCollider>(); // blocks clicks to the desktop behind the window

            titleHandle = HandleObject("Title Bar (drag)");
            titleHandle.gameObject.AddComponent<WindowDragHandle>().target = transform;

            rightHandle = HandleObject("Resize Right");
            rightHandle.gameObject.AddComponent<WindowResizeHandle>().Setup(this, true, false);
            bottomHandle = HandleObject("Resize Bottom");
            bottomHandle.gameObject.AddComponent<WindowResizeHandle>().Setup(this, false, true);
            cornerHandle = HandleObject("Resize Corner");
            cornerHandle.gameObject.AddComponent<WindowResizeHandle>().Setup(this, true, true);

            LayoutHandles();
        }

        Transform HandleObject(string name)
        {
            var go = new GameObject(name, typeof(BoxCollider));
            go.transform.SetParent(transform, false);
            return go.transform;
        }

        // Positions the persistent colliders for the current size. Resize handles sit slightly in front of
        // the window and reach a little past its edges so they're easy to grab.
        void LayoutHandles()
        {
            float w = Width, h = Height;
            body.center = Vector3.zero;
            body.size = new Vector3(w, h, 0.16f);

            // Title bar: everything left of the minimize and close buttons.
            Place(titleHandle, new Vector3(-0.7f, h * 0.5f - TitleH * 0.5f, -0.1f), new Vector3(w - 1.4f, TitleH, 0.06f));

            float rightTop = h * 0.5f - TitleH, rightBottom = -h * 0.5f + 0.3f;
            Place(rightHandle, new Vector3(w * 0.5f + 0.04f, (rightTop + rightBottom) * 0.5f, -0.12f), new Vector3(0.24f, rightTop - rightBottom, 0.1f));
            Place(bottomHandle, new Vector3(-0.15f, -h * 0.5f - 0.04f, -0.12f), new Vector3(w - 0.3f, 0.24f, 0.1f));
            Place(cornerHandle, new Vector3(w * 0.5f - 0.1f, -h * 0.5f + 0.1f, -0.13f), new Vector3(0.5f, 0.5f, 0.1f));
        }

        static void Place(Transform handle, Vector3 center, Vector3 size)
        {
            handle.localPosition = center;
            handle.GetComponent<BoxCollider>().size = size;
        }

        // ================================================================== building blocks (under Visual)

        /// <summary>Builds the frame, title, minimize and close buttons and resize grip under Visual. Returns the title text.</summary>
        protected TextMeshPro BuildFrame(Color frameColor, Color titleColor)
        {
            this.frameColor = frameColor;
            frameTitleColor = titleColor;
            frameGroup = RuntimeModels.Group("Frame", Visual);
            frameTitle = BuildFrameParts(frameGroup, Width, Height, frameColor, titleColor, true);
            return frameTitle;
        }

        // The frame itself. 'interactive' = real buttons; false = look-alikes for the resize outline.
        TextMeshPro BuildFrameParts(Transform parent, float w, float h, Color frameColor, Color titleColor, bool interactive)
        {
            RuntimeModels.RoundedBox("Frame", parent, Vector3.zero, w, h, 0.14f, 0.14f, RuntimeModels.Mat(frameColor, 0.75f));

            float titleY = h * 0.5f - TitleH * 0.5f;
            var title = RuntimeModels.Text("Title", parent, new Vector3(-w * 0.5f + 0.3f, titleY, -0.09f), "", 0.2f, titleColor,
                TextAlignmentOptions.Left, w - 2.6f, 1, FontStyles.Bold);
            title.rectTransform.pivot = new Vector2(0f, 0.5f);

            MakeKey(parent, "Minimize", new Vector3(w * 0.5f - 1.0f, titleY, -0.12f), new Vector2(0.56f, 0.38f), new Color(0.76f, 0.79f, 0.85f), "_", new Color(0.13f, 0.14f, 0.17f), interactive ? Minimize : (Action)null);
            MakeKey(parent, "Close", new Vector3(w * 0.5f - 0.38f, titleY, -0.12f), new Vector2(0.56f, 0.38f), new Color(0.86f, 0.22f, 0.20f), "X", Color.white, interactive ? Close : (Action)null);

            // Resize grip: a triangle of small dots in the bottom-right corner.
            var dot = RuntimeModels.Mat(new Color(0.62f, 0.65f, 0.72f), 0.6f);
            for (int row = 0; row < 3; row++)
                for (int col = 0; col <= row; col++)
                    RuntimeModels.Box("Grip", parent, new Vector3(w * 0.5f - 0.13f - col * 0.1f, -h * 0.5f + 0.13f + (2 - row) * 0.1f, -0.1f),
                        new Vector3(0.05f, 0.05f, 0.03f), dot);
            return title;
        }

        // The outline shown while a resize drag is in progress: the frame at the new size, with the
        // current title, but no working buttons. Cheap (a few boxes), so it's redone as the mouse moves.
        void BuildFramePreview()
        {
            previewPending = false;
            lastPreview = Time.unscaledTime;
            DestroyFramePreview();
            if (!resizing) return;
            framePreview = RuntimeModels.Group("Frame (resizing)", transform);
            var title = BuildFrameParts(framePreview, Width, Height, frameColor, frameTitleColor, false);
            if (frameTitle != null) title.text = frameTitle.text;
        }

        void DestroyFramePreview()
        {
            if (framePreview == null) return;
            framePreview.gameObject.SetActive(false); // hide at once; Destroy happens at the end of the frame
            Destroy(framePreview.gameObject);
            framePreview = null;
        }

        /// <summary>A clickable 3D key with a text glyph, under Visual. Returns the glyph so it can be greyed out.</summary>
        protected TextMeshPro MakeKey(string name, Vector3 pos, Vector2 size, Color color, string glyph, Color glyphColor, Action onClick, float glyphSize = 0.24f)
            => MakeKey(Visual, name, pos, size, color, glyph, glyphColor, onClick, glyphSize);

        // onClick == null makes a look-alike with no collider (for the resize outline).
        TextMeshPro MakeKey(Transform parent, string name, Vector3 pos, Vector2 size, Color color, string glyph, Color glyphColor, Action onClick, float glyphSize = 0.24f)
        {
            var root = RuntimeModels.Group("Button - " + name, parent, pos);
            RuntimeModels.RoundedBox("Key", root, Vector3.zero, size.x, size.y, 0.06f, 0.09f, RuntimeModels.Mat(color, 0.75f));
            var text = RuntimeModels.Text("Glyph", root, new Vector3(0, 0, -0.04f), glyph, glyphSize, glyphColor, TextAlignmentOptions.Center, 0f, 1, FontStyles.Bold);
            if (onClick == null) return text;
            root.gameObject.AddComponent<BoxCollider>().size = new Vector3(size.x, size.y, 0.1f);
            var obj = root.gameObject.AddComponent<DesktopObject>();
            obj.hoverLift = 0.06f;
            obj.hoverScale = 1.08f;
            obj.spinOnClick = false;
            obj.Clicked += onClick;
            return text;
        }
    }
}
