using UnityEngine;
using WindowsDesktopScene.FileBrowsing;

namespace WindowsDesktopScene
{
    /// <summary>
    /// Hide and peek, like Mate Engine: now and then, when the avatar stands idle on the taskbar near the side
    /// edge of an app window (one that reaches down to the taskbar) or near the edge of the screen, she
    /// steps up to it, hides behind it and peeks out (Mate Engine's PET_HIDE_SHOW_LOOP animations), then
    /// comes back out after a while. Behind a window, an invisible mask over the window (OverlayDepthMask)
    /// keeps the hidden part of her from being drawn, so the real window shows in front of her.
    /// Picking her up, the menus, the chat or the window moving away end the hide.
    /// Turned on and off in Settings ("Peeking"). TransparentOverlay adds this at start.
    /// </summary>
    public class AvatarPeek : MonoBehaviour
    {
        public static bool Enabled = true;

        [Tooltip("Seconds between chances to hide while she stands idle.")]
        public float checkSeconds = 8f;
        [Range(0f, 1f)] public float chance = 0.4f;
        [Tooltip("How long a hide lasts (seconds, random in this range).")]
        public Vector2 hideSeconds = new Vector2(6f, 14f);
        [Tooltip("How near (world units) an edge must be for her to go and hide behind it.")]
        public float reach = 2.2f;
        [Tooltip("Where she first steps to: how far her feet stay from the edge (world units).")]
        public float edgeGap = 0.15f;
        [Tooltip("How much of her stays in view while she hides (share of her width): about her head and a shoulder.")]
        [Range(0.15f, 0.8f)] public float peekVisible = 0.4f;
        public bool screenEdges = true;
        public bool windowEdges = true;

        int side;               // -1 hiding to the left, 1 to the right, 0 not hiding
        float targetX, until, nextCheck;
        float edgeLine;         // the edge she hides behind (world x)
        float measureAt = -1f;  // when to measure her pose and slide her behind the edge
        bool returning;         // after a hide off the screen's edge: stepping back onto the screen
        bool behindWindow;
        Rect windowRect;        // the window she hides behind (world), for the mask
        Transform mask;
        Material maskMaterial;

        void OnDestroy()
        {
            if (maskMaterial != null) Destroy(maskMaterial);
        }

        void Update()
        {
            var avatar = DesktopAvatar.Instance;
            var anim = avatar != null ? avatar.AnimController : null;
            if (side != 0)
            {
                bool stop = !Enabled || anim == null || !avatar.HasAvatar || avatar.IsHeld || PauseMenu.IsOpen
                            || AvatarRadialMenu.IsOpen || (AvatarChat.Instance != null && AvatarChat.Instance.IsOpen)
                            || Time.time >= until || (behindWindow && !WindowStillThere());
                if (stop) { EndHide(); return; }
                var p = avatar.transform.position;
                // Once she's at the edge and in the hiding pose, slide her so most of her body is past the
                // edge (off the screen, or behind the window) and only peekVisible of her shows. Measured once,
                // so the animation's own leaning in and out still shows.
                if (measureAt > 0f && Time.time >= measureAt && Mathf.Abs(p.x - targetX) < 0.02f)
                {
                    measureAt = -1f;
                    if (avatar.GetBodyBounds(out var body) && body.size.x > 0.1f)
                    {
                        float show = body.size.x * peekVisible;
                        float shift = side > 0 ? (edgeLine - show) - body.min.x : (edgeLine + show) - body.max.x;
                        targetX += shift;
                    }
                }
                // Step up to (and behind) the edge.
                p.x = Mathf.MoveTowards(p.x, targetX, 1.6f * Time.deltaTime);
                avatar.transform.position = p;
                UpdateMask();
                return;
            }

            if (returning) StepBack(avatar);
            if (!Enabled || Time.time < nextCheck) return;
            nextCheck = Time.time + Mathf.Max(1f, checkSeconds);
            if (!CanStart(avatar, anim) || Random.value > chance) return;
            TryStart(avatar, anim);
        }

        // Standing idle on the taskbar, nothing else going on.
        static bool CanStart(DesktopAvatar avatar, AvatarAnimatorController anim)
        {
            if (avatar == null || anim == null || !avatar.HasAvatar || !avatar.AnimatorDriven) return false;
            if (avatar.IsHeld || avatar.OnWindow || avatar.WallSide != 0 || avatar.IsChibi) return false;
            if (Mathf.Abs(avatar.transform.position.y - DesktopAvatar.TaskbarTop) > 0.05f) return false;
            if (anim.WalkDirection != 0 || anim.IsSitting || anim.IsLying || anim.isDancing || anim.HideSide != 0) return false;
            if (PauseMenu.IsOpen || AvatarRadialMenu.IsOpen || (AvatarChat.Instance != null && AvatarChat.Instance.IsOpen)) return false;
            return anim.InState("Idle");
        }

        void TryStart(DesktopAvatar avatar, AvatarAnimatorController anim)
        {
            float x = avatar.transform.position.x;
            float bestDist = float.PositiveInfinity;
            int bestSide = 0; float bestX = 0f, bestEdge = 0f; bool bestWindow = false; Rect bestRect = default;

            // A window's side edge reaching down to the taskbar.
            var ledges = FindAnyObjectByType<WindowLedges>();
            if (windowEdges && ledges != null && ledges.FindSideEdge(x, reach, out float edgeX, out int hide, out Rect rect))
            {
                bestDist = Mathf.Abs(edgeX - x); bestSide = hide; bestX = edgeX - hide * edgeGap; bestWindow = true; bestRect = rect; bestEdge = edgeX;
            }
            // The screen's edges (her body goes off the screen).
            var cam = Camera.main;
            if (screenEdges && cam != null && cam.orthographic)
            {
                float halfW = cam.orthographicSize * cam.aspect, cx = cam.transform.position.x;
                float left = cx - halfW, right = cx + halfW;
                if (x - left < reach && x - left < bestDist) { bestDist = x - left; bestSide = -1; bestX = left + edgeGap; bestWindow = false; bestEdge = left; }
                if (right - x < reach && right - x < bestDist) { bestDist = right - x; bestSide = 1; bestX = right - edgeGap; bestWindow = false; bestEdge = right; }
            }
            if (bestSide == 0) return;

            side = bestSide;
            targetX = bestX;
            edgeLine = bestEdge;
            measureAt = Time.time + 0.8f;   // the hiding pose has blended in by then
            returning = false;
            behindWindow = bestWindow;
            windowRect = bestRect;
            until = Time.time + Random.Range(hideSeconds.x, Mathf.Max(hideSeconds.x, hideSeconds.y));
            anim.Hide(side);
            UpdateMask();
        }

        void EndHide()
        {
            var anim = DesktopAvatar.Instance != null ? DesktopAvatar.Instance.AnimController : null;
            if (anim != null) anim.Hide(0);
            side = 0;
            measureAt = -1f;
            returning = true;   // back inside the screen's limits, if she went past them
            behindWindow = false;
            if (mask != null) mask.gameObject.SetActive(false);
            nextCheck = Time.time + Mathf.Max(1f, checkSeconds) * 2f; // not straight back in
        }

        bool WindowStillThere()
        {
            var ledges = FindAnyObjectByType<WindowLedges>();
            if (ledges == null) return false;
            float edge = side > 0 ? windowRect.xMin : windowRect.xMax;
            if (!ledges.FindSideEdge(edge, 0.3f, out float edgeX, out int hide, out Rect rect) || hide != side) return false;
            windowRect = rect;                       // follows the window if it's moved a little
            targetX += edgeX - edgeLine;
            edgeLine = edgeX;
            return true;
        }

        // After hiding past the screen's edge: slide back to where she may normally stand. Picking her up or
        // anything that moves her (walking, a new hide) takes over.
        void StepBack(DesktopAvatar avatar)
        {
            if (avatar == null || !avatar.HasAvatar || avatar.IsHeld || side != 0
                || Mathf.Abs(avatar.transform.position.y - DesktopAvatar.TaskbarTop) > 0.05f) { returning = false; return; }
            var p = avatar.transform.position;
            float x = Mathf.Clamp(p.x, DesktopAvatar.ScreenMinX, DesktopAvatar.ScreenMaxX);
            if (Mathf.Abs(x - p.x) < 0.001f) { returning = false; return; }
            p.x = Mathf.MoveTowards(p.x, x, 1.6f * Time.deltaTime);
            avatar.transform.position = p;
        }

        // The invisible mask over the window she's behind (in front of her, behind the snow).
        void UpdateMask()
        {
            if (!behindWindow) { if (mask != null) mask.gameObject.SetActive(false); return; }
            if (mask == null)
            {
                var shader = Resources.Load<Shader>("OverlayDepthMask");
                if (shader == null) { Debug.LogWarning("[Peek] The depth mask shader is missing; she'll show in front of the window."); behindWindow = false; return; }
                maskMaterial = new Material(shader) { name = "Peek Mask" };
                var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
                go.name = "Peek Mask";
                Destroy(go.GetComponent<Collider>());     // clicks go to the real window
                var r = go.GetComponent<MeshRenderer>();
                r.sharedMaterial = maskMaterial;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
                mask = go.transform;
                mask.SetParent(transform, false);
            }
            mask.gameObject.SetActive(true);
            mask.position = new Vector3(windowRect.center.x, windowRect.center.y, -6f);
            mask.localScale = new Vector3(windowRect.width, windowRect.height, 1f);
        }
    }
}
