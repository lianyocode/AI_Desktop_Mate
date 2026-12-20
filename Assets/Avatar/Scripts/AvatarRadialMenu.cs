using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using WindowsDesktopScene.FileBrowsing;

namespace WindowsDesktopScene
{
    /// <summary>
    /// A small 3D radial menu for the avatar, like Mate Engine's right-click pie menu. Right-click the
    /// avatar (press and release without moving the mouse) to open it around the avatar's chest; it holds
    /// a Dance button (a random dance), a Chibi button (chibi mode on or off, like Mate Engine's), a Chat
    /// button (talk to the avatar; Ollama answers) and a Walk button (walks left or right for a few seconds).
    /// Left-click anywhere else, right-click again, open the Esc menu or drag the avatar to close it.
    /// DesktopAvatar creates this object; the buttons are DesktopObjects, so DesktopInteraction gives
    /// them hover and click.
    /// </summary>
    public class AvatarRadialMenu : MonoBehaviour
    {
        [Tooltip("Distance of the buttons from the menu's centre (world units; the avatar is 4 tall).")]
        public float radius = 1.7f;
        [Tooltip("Diameter of a button.")]
        public float buttonSize = 1.05f;
        [Tooltip("How far in front of the avatar's body the menu floats.")]
        public float frontOffset = 0.45f;

        public static bool IsOpen { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { IsOpen = false; }

        static readonly Color Accent = new Color(0.23f, 0.48f, 1f);
        static readonly Color Face = new Color(0.96f, 0.97f, 0.99f);

        struct Item
        {
            public string label;
            public float angle;          // degrees, 0 = right, 90 = up
            public Color iconColor;
            public Action<Transform, Material> buildIcon;
            public Action action;
        }

        Transform root;
        readonly List<DesktopObject> buttons = new List<DesktopObject>();
        bool open;
        float openT;                     // 0 closed .. 1 open
        bool rightDown, rightPressOnAvatar;
        Vector2 rightPressPos;
        Camera cam;

        void Update()
        {
            var avatar = DesktopAvatar.Instance;
            bool usable = avatar != null && avatar.HasAvatar && !avatar.IsHeld && !PauseMenu.IsOpen;
            if (open && !usable) Close();

            if (!PauseMenu.IsOpen && DesktopInput.HasMouse)
            {
                var mouse = DesktopInput.MousePosition;
                if (DesktopInput.RightPressedThisFrame)
                {
                    rightDown = true;
                    rightPressPos = mouse;
                    rightPressOnAvatar = HitsAvatar(mouse);
                }
                if (DesktopInput.RightReleasedThisFrame && rightDown)
                {
                    rightDown = false;
                    bool click = (mouse - rightPressPos).sqrMagnitude < 64f; // not an orbit drag
                    if (click)
                    {
                        if (open) Close();
                        else if (rightPressOnAvatar && usable) Open();
                    }
                }
                if (open && DesktopInput.LeftPressedThisFrame && !HitsMenu(mouse)) Close();
            }

            Animate();
        }

        void LateUpdate()
        {
            // Follow the avatar (after it has moved and been animated this frame).
            if (root == null || !root.gameObject.activeSelf) return;
            var avatar = DesktopAvatar.Instance;
            if (avatar != null && avatar.TryGetMenuAnchor(out var anchor))
                root.position = anchor + Vector3.back * frontOffset;
        }

        // ------------------------------------------------------------------ open / close

        public void Open()
        {
            if (!RuntimeModels.Ready) return; // the desktop's materials and font aren't set up yet
            if (root == null) Build();
            // Like Mate Engine: no Chibi button while the avatar sits or lies on a window.
            var avatar = DesktopAvatar.Instance;
            foreach (var b in buttons)
                if (b != null && b.name == "Chibi") b.gameObject.SetActive(avatar == null || avatar.CanToggleChibi);
            open = IsOpen = true;
            root.gameObject.SetActive(true);
            LateUpdate();
            SoundFX.Play(Sfx.Open, 0.6f);
        }

        public void Close()
        {
            if (!open) return;
            open = IsOpen = false;
            SoundFX.Play(Sfx.Close, 0.5f);
        }

        void Animate()
        {
            if (root == null) return;
            float target = open ? 1f : 0f;
            if (Mathf.Approximately(openT, target))
            {
                if (!open && root.gameObject.activeSelf) root.gameObject.SetActive(false);
                return;
            }
            openT = Mathf.MoveTowards(openT, target, Time.unscaledDeltaTime / 0.16f);
            float e = open ? 1f - Mathf.Pow(1f - openT, 3f) : openT * openT;
            root.localScale = Vector3.one * Mathf.Max(0.001f, e);
            if (!open && openT <= 0f) root.gameObject.SetActive(false);
        }

        // ------------------------------------------------------------------ input helpers

        Camera Cam => cam != null ? cam : (cam = Camera.main);

        bool HitsAvatar(Vector2 mouse)
        {
            if (Cam == null) return false;
            if (!Physics.Raycast(Cam.ScreenPointToRay(mouse), out var hit, 500f)) return false;
            return hit.collider.GetComponentInParent<DesktopAvatar>() != null;
        }

        bool HitsMenu(Vector2 mouse)
        {
            if (Cam == null || root == null) return false;
            if (!Physics.Raycast(Cam.ScreenPointToRay(mouse), out var hit, 500f)) return false;
            return hit.collider.transform.IsChildOf(root);
        }

        // ------------------------------------------------------------------ building

        void Build()
        {
            root = RuntimeModels.Group("Menu", transform);
            root.localScale = Vector3.one * 0.001f;

            // A thin ring of small segments: the "pie".
            var ringMat = RuntimeModels.Mat(new Color(1f, 1f, 1f, 1f), 0.3f, 0.35f);
            const int segments = 36;
            for (int i = 0; i < segments; i++)
            {
                float a = (i + 0.5f) / segments * Mathf.PI * 2f;
                var pos = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f) * radius;
                float len = 2f * Mathf.PI * radius / segments * 0.62f;
                RuntimeModels.Box("Ring", root, pos, new Vector3(len, 0.045f, 0.03f), ringMat,
                    new Vector3(0f, 0f, a * Mathf.Rad2Deg + 90f));
            }

            // Six buttons spread evenly around the whole ring, 60 degrees apart (0 = right, 90 = up).
            var items = new[]
            {
                new Item
                {
                    label = "Dance", angle = 150f, iconColor = new Color(0.58f, 0.36f, 0.98f),
                    buildIcon = BuildNotesIcon,
                    action = () => { var a = DesktopAvatar.Instance; if (a != null) a.MenuDance(); }
                },
                new Item
                {
                    label = "Chibi", angle = 90f, iconColor = new Color(0.98f, 0.42f, 0.66f),
                    buildIcon = BuildChibiIcon,
                    action = () => { var a = DesktopAvatar.Instance; if (a != null) a.MenuChibi(); }
                },
                new Item
                {
                    label = "Chat", angle = 30f, iconColor = new Color(0.16f, 0.55f, 0.98f),
                    buildIcon = BuildChatIcon,
                    action = () => { var c = AvatarChat.Instance; if (c != null) c.Toggle(); }
                },
                new Item
                {
                    label = "Walk", angle = -30f, iconColor = new Color(0.08f, 0.68f, 0.58f),
                    buildIcon = BuildFeetIcon,
                    action = () => { var a = DesktopAvatar.Instance; if (a != null) a.MenuWalk(); }
                },
                new Item
                {
                    // Snow over the desktop, settling on the windows (WeatherOverlay): on, or off again.
                    label = "Snow", angle = -90f, iconColor = new Color(0.40f, 0.72f, 0.98f),
                    buildIcon = BuildSnowflakeIcon,
                    action = WeatherOverlay.ToggleSnow
                },
                new Item
                {
                    // The settings menu (VRM avatar, frame rate, sounds, chat thinking, Exit).
                    label = "Settings", angle = -150f, iconColor = new Color(0.45f, 0.50f, 0.60f),
                    buildIcon = BuildGearIcon,
                    action = () => PauseMenu.OpenMenu()
                },
            };
            foreach (var item in items) BuildButton(item);
        }

        void BuildButton(Item item)
        {
            float a = item.angle * Mathf.Deg2Rad;
            var pos = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f) * radius + new Vector3(0f, 0f, -0.08f);
            var b = RuntimeModels.Group(item.label, root, pos);
            float d = buttonSize;

            RuntimeModels.Cyl("Rim", b, new Vector3(0f, 0f, 0.03f), d * 1.08f, 0.1f, RuntimeModels.Mat(Accent, 0.6f, 0.25f), RuntimeModels.FacingViewer);
            RuntimeModels.Cyl("Disc", b, Vector3.zero, d, 0.14f, RuntimeModels.Mat(Face, 0.7f), RuntimeModels.FacingViewer);

            var icon = RuntimeModels.Group("Icon", b, new Vector3(0f, 0.05f, -0.09f));
            icon.localScale = Vector3.one * (d / 1.05f);
            item.buildIcon(icon, RuntimeModels.Mat(item.iconColor, 0.55f, 0.15f));

            var label = RuntimeModels.Text("Label", b, new Vector3(0f, -d * 0.5f - 0.24f, -0.06f), item.label, 0.26f,
                Color.white, TextAlignmentOptions.Center, 0f, 1, FontStyles.Bold);
            label.outlineWidth = 0.2f;
            label.outlineColor = new Color32(20, 24, 36, 255);

            var col = b.gameObject.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, -0.1f, 0f);
            col.size = new Vector3(d * 1.1f, d * 1.3f, 0.3f);

            // Added last: DesktopObject remembers the rest pose in Awake.
            var obj = b.gameObject.AddComponent<DesktopObject>();
            obj.hoverLift = 0.18f;
            obj.hoverScale = 1.14f;
            obj.spinOnClick = false;
            var action = item.action;
            obj.Clicked += () => { action(); Close(); };
            buttons.Add(obj);
        }

        // Two beamed eighth notes.
        static void BuildNotesIcon(Transform p, Material m)
        {
            RuntimeModels.Ball("Head L", p, new Vector3(-0.17f, -0.2f, 0f), new Vector3(0.21f, 0.16f, 0.08f), m);
            RuntimeModels.Ball("Head R", p, new Vector3(0.17f, -0.13f, 0f), new Vector3(0.21f, 0.16f, 0.08f), m);
            RuntimeModels.Box("Stem L", p, new Vector3(-0.075f, 0.03f, 0f), new Vector3(0.045f, 0.46f, 0.05f), m);
            RuntimeModels.Box("Stem R", p, new Vector3(0.265f, 0.1f, 0f), new Vector3(0.045f, 0.46f, 0.05f), m);
            RuntimeModels.Box("Beam", p, new Vector3(0.095f, 0.28f, 0f), new Vector3(0.39f, 0.085f, 0.05f), m, new Vector3(0f, 0f, 11.6f));
        }

        // A speech balloon with three dots.
        static void BuildChatIcon(Transform p, Material m)
        {
            RuntimeModels.Ball("Balloon", p, new Vector3(0f, 0.05f, 0f), new Vector3(0.56f, 0.42f, 0.08f), m);
            RuntimeModels.Box("Tail", p, new Vector3(-0.15f, -0.17f, 0f), new Vector3(0.13f, 0.13f, 0.07f), m, new Vector3(0f, 0f, 35f));
            var dot = RuntimeModels.Mat(Color.white, 0.6f, 0.4f);
            for (int i = -1; i <= 1; i++)
                RuntimeModels.Ball("Dot", p, new Vector3(i * 0.13f, 0.05f, -0.05f), new Vector3(0.075f, 0.075f, 0.03f), dot);
        }

        // A little chibi figure: a big round head with eyes on a small body.
        static void BuildChibiIcon(Transform p, Material m)
        {
            RuntimeModels.Ball("Head", p, new Vector3(0f, 0.09f, 0f), new Vector3(0.44f, 0.4f, 0.1f), m);
            RuntimeModels.Ball("Body", p, new Vector3(0f, -0.2f, 0f), new Vector3(0.2f, 0.2f, 0.08f), m);
            RuntimeModels.Ball("Foot L", p, new Vector3(-0.06f, -0.31f, 0f), new Vector3(0.08f, 0.06f, 0.06f), m);
            RuntimeModels.Ball("Foot R", p, new Vector3(0.06f, -0.31f, 0f), new Vector3(0.08f, 0.06f, 0.06f), m);
            var eye = RuntimeModels.Mat(new Color(0.16f, 0.12f, 0.22f), 0.6f, 0.1f);
            RuntimeModels.Ball("Eye L", p, new Vector3(-0.09f, 0.07f, -0.055f), new Vector3(0.06f, 0.08f, 0.03f), eye);
            RuntimeModels.Ball("Eye R", p, new Vector3(0.09f, 0.07f, -0.055f), new Vector3(0.06f, 0.08f, 0.03f), eye);
        }

        // A snowflake: three crossed bars with small branches near each tip.
        static void BuildSnowflakeIcon(Transform p, Material m)
        {
            for (int i = 0; i < 3; i++)
            {
                float a = i * 60f;
                RuntimeModels.Box("Arm", p, Vector3.zero, new Vector3(0.07f, 0.62f, 0.06f), m, new Vector3(0f, 0f, a));
                for (int end = -1; end <= 1; end += 2)
                {
                    float r = a * Mathf.Deg2Rad;
                    var tip = new Vector3(-Mathf.Sin(r), Mathf.Cos(r), 0f) * 0.2f * end;
                    RuntimeModels.Box("Branch", p, tip, new Vector3(0.05f, 0.16f, 0.05f), m, new Vector3(0f, 0f, a + 40f));
                    RuntimeModels.Box("Branch", p, tip, new Vector3(0.05f, 0.16f, 0.05f), m, new Vector3(0f, 0f, a - 40f));
                }
            }
            RuntimeModels.Ball("Centre", p, Vector3.zero, new Vector3(0.12f, 0.12f, 0.07f), m);
        }

        // A gear: a ring with eight teeth around a hole.
        static void BuildGearIcon(Transform p, Material m)
        {
            RuntimeModels.Cyl("Wheel", p, Vector3.zero, 0.5f, 0.08f, m, RuntimeModels.FacingViewer);
            for (int i = 0; i < 8; i++)
            {
                float a = i * 45f * Mathf.Deg2Rad;
                RuntimeModels.Box("Tooth", p, new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f) * 0.28f, new Vector3(0.13f, 0.13f, 0.08f), m,
                    new Vector3(0f, 0f, i * 45f));
            }
            RuntimeModels.Cyl("Hole", p, new Vector3(0f, 0f, -0.045f), 0.2f, 0.02f, RuntimeModels.Mat(new Color(0.93f, 0.94f, 0.97f), 0.5f), RuntimeModels.FacingViewer);
        }

        // Two footprints, one a step ahead of the other.
        static void BuildFeetIcon(Transform p, Material m)
        {
            Foot(p, m, new Vector3(-0.14f, -0.12f, 0f));
            Foot(p, m, new Vector3(0.14f, 0.06f, 0f));
        }

        static void Foot(Transform p, Material m, Vector3 at)
        {
            RuntimeModels.Ball("Sole", p, at + new Vector3(0f, 0.02f, 0f), new Vector3(0.15f, 0.24f, 0.06f), m);
            RuntimeModels.Ball("Heel", p, at + new Vector3(0f, -0.15f, 0f), new Vector3(0.12f, 0.12f, 0.06f), m);
            RuntimeModels.Ball("Toe", p, at + new Vector3(-0.055f, 0.17f, 0f), new Vector3(0.055f, 0.055f, 0.05f), m);
            RuntimeModels.Ball("Toe", p, at + new Vector3(0f, 0.19f, 0f), new Vector3(0.055f, 0.055f, 0.05f), m);
            RuntimeModels.Ball("Toe", p, at + new Vector3(0.055f, 0.17f, 0f), new Vector3(0.05f, 0.05f, 0.05f), m);
        }
    }
}
