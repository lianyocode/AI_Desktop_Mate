using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UniVRM10;
using UniGLTF.SpringBoneJobs.Blittables;
using WindowsDesktopScene.FileBrowsing;

namespace WindowsDesktopScene
{
    /// <summary>
    /// A VRM avatar (VRM 0.x or 1.0, loaded at runtime with UniVRM) standing on the desktop.
    /// Pick one from the Esc menu's Avatar tab; the .vrm files live in an "avatars" folder.
    ///
    /// The avatar stands on the taskbar. It idles (arms down, breathing, a little sway, blinking), turns
    /// its head and eyes toward the mouse pointer, hops happily when clicked, and plays a random little
    /// animation (wave, stretch, look around, bow, spin, dance, cheer, nod) as soon as it appears and then
    /// every 1 to 3 minutes. It can be
    /// dragged anywhere; let go and it drops back onto the taskbar where it was released.
    /// Its hair and clothes swing with UniVRM's spring bones. The choice and position are remembered;
    /// if the file is gone at the next start, no avatar is shown.
    /// </summary>
    public class DesktopAvatar : MonoBehaviour, IDesktopDraggable
    {
        public const float TargetHeight = 4.0f;        // world units (the desktop is 10.8 tall)
        public const float TaskbarTop = -4.65f;        // top edge of the taskbar: the avatar's feet stand here
        static readonly Vector3 DefaultPosition = new Vector3(6.6f, TaskbarTop, -0.55f); // on the taskbar, right side
        // How far she may go (world units). The 3D desktop's edges by default; the transparent overlay sets
        // them to the screen's edges (SetScreenBounds).
        static float MinX = -9.2f, MaxX = 9.2f, MaxY = 1.5f;
        const float MinY = TaskbarTop;

        /// <summary>Her limits: left and right (where her feet may go) and the highest her feet may be dragged.</summary>
        public static void SetScreenBounds(float minX, float maxX, float maxY)
        {
            MinX = minX; MaxX = Mathf.Max(minX + 0.1f, maxX); MaxY = Mathf.Max(MinY + 0.5f, maxY);
        }

        [Header("Random animations")]
        [Tooltip("Seconds between random animations: a random time from min to max after the last one ends.")]
        public float minAnimationInterval = 60f;
        public float maxAnimationInterval = 180f;

        [Header("Mate Engine animations")]
        [Tooltip("Animate the avatar with the Animator controller ported from Mate Engine (idles, drag pose, dancing " +
                 "to music). Off: the built-in procedural idle pose and random animations are used instead. " +
                 "Applies to the next avatar loaded.")]
        public bool useMateEngineAnimations = true;

        [Header("Menu actions (right-click the avatar)")]
        [Tooltip("Seconds a dance from the menu lasts.")]
        public float menuDanceSeconds = 20f;
        [Tooltip("Walking speed in world units per second (the avatar is 4 units tall).")]
        public float walkSpeed = 0.9f;
        public Vector2 walkSecondsRange = new Vector2(3f, 6f);

        [Header("Following the pointer")]
        [Tooltip("Now and then, standing idle, she walks a few steps toward the mouse pointer.")]
        public bool chasePointer = true;
        [Tooltip("Seconds of standing idle between chances to chase the pointer...")]
        public float chaseCheckSeconds = 25f;
        [Tooltip("...and the chance each time (only when the pointer is at least 1.5 units away to the side).")]
        [Range(0f, 1f)] public float chaseChance = 0.35f;
        public Vector2 chaseSecondsRange = new Vector2(2f, 4f);

        [Header("Throwing")]
        [Tooltip("Fling her while dragging and let go: she flies, bounces off the screen edges and lands.")]
        public bool enableThrowing = true;
        [Tooltip("Mouse speed (world units per second) needed for a throw.")]
        public float throwMinSpeed = 7f;
        public float throwStrength = 1f;
        public float throwMaxSpeed = 30f;
        [Tooltip("Share of the speed kept when bouncing off a screen edge.")]
        [Range(0f, 1f)] public float edgeBounce = 0.6f;

        [Header("Dancing to the beat")]
        [Tooltip("Bounce with the music's beat while dancing to music (world units, at full loudness).")]
        public float beatBounce = 0.18f;

        [Header("Sitting")]
        [Tooltip("Landing on a window: chance to sit on its edge (legs dangling) instead of lying down.")]
        [Range(0f, 1f)] public float windowSitChance = 0.5f;
        [Tooltip("Dropped onto the taskbar: chance to sit on it for a while.")]
        [Range(0f, 1f)] public float taskbarSitOnDropChance = 0.3f;
        [Tooltip("Standing idle on the taskbar: seconds between chances to sit down...")]
        public float taskbarSitCheckSeconds = 45f;
        [Tooltip("...and the chance each time.")]
        [Range(0f, 1f)] public float taskbarSitChance = 0.2f;
        [Tooltip("How long she sits on the taskbar (seconds, random in this range).")]
        public Vector2 taskbarSitSeconds = new Vector2(20f, 60f);

        [Header("Chibi mode (right-click menu, like Mate Engine's ChibiToggle)")]
        [Tooltip("Scale of the armature (the whole skeleton) in chibi mode. Mate Engine: 0.6.")]
        public Vector3 chibiArmatureScale = new Vector3(0.6f, 0.6f, 0.6f);
        [Tooltip("Extra scale of the head in chibi mode. Mate Engine: 2.")]
        public Vector3 chibiHeadScale = new Vector3(2f, 2f, 2f);
        [Tooltip("Length of the legs in chibi mode (scale of the upper legs along the leg; Mate Engine: 0.6).")]
        public float chibiLegLength = 0.5f;
        [Tooltip("Thickness of the legs in chibi mode (Mate Engine: 0.6, the same as the length, which leaves them " +
                 "thin). Thicker gives chunky chibi legs: the leg mesh is widened around each leg's centre line.")]
        public float chibiLegWidth = 0.85f;
        [Tooltip("Length of the arms in chibi mode, on top of the body's scale (0.81: about 20% shorter). Their thickness " +
                 "stays as it was (the arm mesh is widened to make up for it).")]
        public float chibiArmLength = 0.81f;
        [Tooltip("Extra size of the feet in chibi mode (big chibi shoes).")]
        public float chibiFootScale = 1.3f;
        [Tooltip("Seconds Mate Engine's chibi sparkle effect shows when switching (its hearts live up to 6 s).")]
        public float chibiParticleSeconds = 6f;
        [Tooltip("Size of the chibi effect compared with the avatar. Mate Engine shows the avatar about twice as big on screen, so the same effect fills more of it there.")]
        public float chibiParticleScale = 1.5f;
        /// <summary>Mate Engine hides the chibi button while the avatar sits or lies on a window. Here only for
        /// turning chibi mode on: while she's chibi the button always shows, so she can always be changed back.</summary>
        public bool CanToggleChibi => HasAvatar && (IsChibi || !(animController != null && animController.InState("WindowSit")));

        [Header("Touch reactions (like Mate Engine's touch regions)")]
        [Tooltip("Seconds the shy animation (PET_POSE_3) plays after clicking the lower belly.")]
        public float shySeconds = 5f;
        [Tooltip("Head pat: rub the head (no button) in circles this many degrees in total...")]
        public float patCircleDegrees = 540f;
        [Tooltip("...or wiggle back and forth over it this many pixels in total...")]
        public float patWiggleDistance = 180f;
        [Tooltip("...with at least this many changes of direction (Mate Engine's values).")]
        public int patWiggleDirectionChanges = 3;
        [Tooltip("Size of the head's touch circle compared with Mate Engine's (the avatar is much smaller on screen here).")]
        public float headTouchSize = 1.4f;
        [Tooltip("While rubbing, the pointer may stray this far outside the head circle (times its radius) before the count resets.")]
        public float patStrayMargin = 1.6f;
        [Tooltip("Mate Engine's pixel amounts are for a big avatar: scale them down to the head's size on screen.")]
        public bool scalePatToHead = true;
        [Tooltip("Rubbing that stops (no movement) for longer than this many seconds starts the count over (Mate Engine: 0.6).")]
        public float patResetTime = 0.6f;
        [Tooltip("Once the circling or wiggling is enough, keep rubbing this many seconds more before the head pat starts.")]
        public float patExtraSeconds = 1f;
        [Tooltip("Volume of Mate Engine's touch voice lines (times the Esc menu's volume).")]
        [Range(0f, 4f)] public float voiceVolume = 2f;
        [Tooltip("Draw the touch regions in the Scene view (Gizmos).")]
        public bool showTouchRegions = true;
        [Tooltip("Write why a head pat did or didn't start to the log (Player.log) while the pointer is near the head.")]
        public bool logHeadPat = false;

        [Header("Sleeping (on the taskbar, like Mate Engine's sleep feature)")]
        public bool enableSleep = true;
        [Tooltip("After this many seconds of standing idle on the taskbar, she may fall asleep (checked again every time).")]
        public float sleepCheckSeconds = 60f;
        [Tooltip("Chance to fall asleep at each check during the day...")]
        [Range(0f, 1f)] public float daySleepChance = 0.03f;
        [Tooltip("...and at night (between nightStartHour and nightEndHour, local time).")]
        [Range(0f, 1f)] public float nightSleepChance = 0.35f;
        [Range(0, 23)] public int nightStartHour = 0;   // midnight
        [Range(0, 23)] public int nightEndHour = 8;     // 8 am
        [Tooltip("How long a nap lasts in minutes (random in this range), during the day...")]
        public Vector2 daySleepMinutes = new Vector2(1f, 3f);
        [Tooltip("...and at night. A click, a drag or the menu wakes her up sooner.")]
        public Vector2 nightSleepMinutes = new Vector2(10f, 30f);

        public static DesktopAvatar Instance { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { Instance = null; soundsLoaded = false; dragClip = placeClip = null; }

        /// <summary>Path of the avatar shown (or being loaded), "" for none.</summary>
        public string CurrentPath { get; private set; } = "";
        public bool IsLoading { get; private set; }
        public string LastError { get; private set; }

        /// <summary>Fires when an avatar finishes loading, fails, or is removed.</summary>
        public event Action Changed;

        Vrm10Instance vrm;
        Transform model;          // the loaded avatar (child of this object)
        BoxCollider body;
        int loadToken;
        bool restored;

        // animation state
        float nextBlink, blinkT = -1f, hopT = -1f, happyT = -1f;
        float sleepEyes;   // 0 open .. 1 shut, while asleep
        float shyUntil = -1f, patSmile, shyFace; // expressions during touch reactions
        float idleOnTaskbar, sleepUntil = -1f;   // sleeping
        float idleForChase, idleForSit, sitUntil = -1f;
        bool walkFollow;                         // walking toward the pointer (follows it while walking)
        Vector2 flyVel;                          // falling / thrown
        int landBounces;
        Vector2 dragVel;                         // how fast the mouse drags her (for throws)
        Vector3 lastDragPoint;
        float lastDragTime;

        // Chibi mode: the model's own bones that get scaled, and their scales before.
        Transform chibiArmature, chibiHead, chibiLeftLeg, chibiRightLeg, chibiLeftFoot, chibiRightFoot, chibiLeftArm, chibiRightArm;
        Vector3 chibiLeftArmBase, chibiRightArmBase;
        Vector3 chibiArmatureBase, chibiHeadBase, chibiLeftLegBase, chibiRightLegBase, chibiLeftFootBase, chibiRightFootBase;
        // Thicker chibi legs: copies of the skinned meshes with the leg vertices pushed out from each leg's centre line.
        readonly List<(SkinnedMeshRenderer smr, Mesh original, Mesh thick)> chibiMeshes = new List<(SkinnedMeshRenderer, Mesh, Mesh)>();
        int chibiThickVertices;
        float soleOffsetFull;                    // soleOffset at full size
        static AudioClip chibiEnterClip, chibiExitClip;
        Vector3 rigHipsRest;
        bool rigHipsRestSet;
        static GameObject chibiParticlePrefab;
        static bool chibiAssetsLoaded;
        GameObject chibiParticles;
        float chibiParticlesUntil = -1f;

        /// <summary>True while the avatar is in chibi mode (small body, big head).</summary>
        public bool IsChibi { get; private set; }

        /// <summary>Set by the chat while the avatar answers: the mouth moves and the Speak layer plays.</summary>
        public bool IsTalking
        {
            get => talking;
            set
            {
                if (talking == value) return;
                talking = value;
                if (animController != null) animController.SetTalking(value);
            }
        }
        bool talking;
        float talkMouth;

        /// <summary>For the chat balloons: the top of the head, the body's sides and its front (depth).</summary>
        public bool TryGetChatAnchor(out Vector3 headTop, out float left, out float right, out float frontZ)
        {
            headTop = transform.position + Vector3.up * TargetHeight * ChibiBody;
            left = right = transform.position.x;
            frontZ = transform.position.z;
            if (!HasAvatar || !TryBodyBounds(out var b)) return false;
            headTop = new Vector3(b.center.x, b.max.y, b.min.z);
            left = b.min.x; right = b.max.x; frontZ = b.min.z;
            return true;
        }
        float ChibiBody => IsChibi ? Mathf.Abs(chibiArmatureScale.y) : 1f;                       // torso and arms
        float ChibiHeadSize => IsChibi ? Mathf.Abs(chibiArmatureScale.y * chibiHeadScale.y) : 1f; // the head
        float ChibiLegs => IsChibi ? Mathf.Abs(chibiArmatureScale.y * chibiLegLength) : 1f;     // leg length
        float nextPatLog, patScreenRadius, patReadyAt = -1f;
        bool patSmileOn;

        // Head pat by rubbing (Mate Engine's patMode): the pointer's circling and wiggling over the head.
        const float PatMinRadius = 12f, PatCooldown = 0.5f, PatMinMove = 4f;
        bool patActive, patHasLast;
        Vector2 patLastPos, patLastMove;
        float patLastAngle, patCircleAccum, patWiggleAccum, patExpireAt, patCooldownUntil;
        int patWiggleChanges;

        // Mate Engine's touch voices (Resources/MateEngineVoices) and their two sources.
        static AudioClip[] headVoices, shyVoices, sparkleClips;
        static bool voicesLoaded;
        AudioSource voiceAudio, layeredAudio;
        float dragOffAlong, dragOffUp;      // where she was grabbed, relative to her feet (along the surface, up)

        // ------------------------------------------------------------------ standing on the room's walls
        // With the room's walls on (DesktopWalls), she can be dragged onto the left or right wall and stands
        // on the taskbar that runs along its foot, facing into the room. 'Along' is her place on the current
        // surface: world x on the desktop, z on the left wall, -z on the right wall (each increases to the
        // right as seen from the room).
        int wallSide;                       // 0 the desktop, -1 the left wall, 1 the right wall, 2 the floor
        int pendingWall;                    // a saved wall (or floor) place, applied once the walls exist
        float pendingAlong, pendingZ, pendingUntil;
        const float WallGap = 0.55f;        // her distance from a wall's face (like the desktop's 0.55)
        const int Floor = 2;                // wallSide value: standing on the room's floor (anywhere on it)
        const float FloorHold = 0.6f;       // held over the floor while dragged, she dangles this high

        /// <summary>0 on the desktop, -1 on the left wall, 1 on the right wall, 2 on the room's floor.</summary>
        public int WallSide => wallSide;
        Vector2 pressScreen;
        bool dragging;
        Transform lookTarget;
        // Orientation of the control rig relative to the model. UniVRM builds the rig in the pose the
        // file was loaded in, so for some files (e.g. migrated VRM 0.x) its axes are turned 180 degrees
        // from the model's; the idle pose is written in model axes and converted with this.
        Quaternion rigToModel = Quaternion.identity, modelToRig = Quaternion.identity;

        // Mate Engine animations (see SetUpAnimator).
        static RuntimeAnimatorController mateController;
        AvatarAnimatorController animController;

        /// <summary>True while the avatar is being dragged or is dropping back onto the taskbar.</summary>
        public bool IsHeld => dragging || falling;

        /// <summary>The Mate Engine animation controller (null without one), e.g. for the overlay's hide-and-peek.</summary>
        public AvatarAnimatorController AnimController => animController;

        /// <summary>True while she's on one of the windows (sitting, lying or standing on its top edge).</summary>
        public bool OnWindow => surface != null;

        /// <summary>True when the Mate Engine Animator controller animates the body.</summary>
        public bool AnimatorDriven => animController != null && animController.isActiveAndEnabled;

        // Fitting the Mate Engine clips to this avatar (see FitAnimatedBody). The clips keep the height,
        // depth and facing of the motion they were made from, so the animated body is measured and moved
        // back onto the taskbar, to this object's depth, and turned to face the viewer.
        Vector3 animOffset;       // added to the model's position (local to this object)
        float animYaw;            // 0 or 180: extra turn so the animated body faces the viewer
        float soleOffset;         // height of the foot joints above the soles in the loaded pose
        float facingCheckTime, facingSum;
        bool facingDecided;
        float currentLift;
        float groundSnapUntil;    // until then the feet are kept on the taskbar firmly (just landed)

        // Simple depth collision (see ResolveDepth): the avatar is kept in front of the wallpaper and in
        // front of any open window it overlaps on screen.
        const float WallpaperFrontZ = 0f;   // front face of the wallpaper slab
        const float DepthMargin = 0.08f;    // gap kept between the avatar and what's behind it
        const float WindowFrontDepth = 0.16f; // how far a window's buttons stick out in front of its centre
        Renderer[] renderers;

        // Mate Engine's drag sounds (Resources/MateEngineSounds): picked up, and put down.
        static AudioClip dragClip, placeClip;
        static bool soundsLoaded;
        AudioSource avatarAudio;

        // Standing on a window (landed on its top edge): follows the window; null = on the taskbar.
        DesktopWindow surface;
        float surfaceOffsetX;
        float walkUntil;

        // Lying down: the real lowest point of the mesh where it rests on the surface (see MeasureContact).
        Mesh bakeMesh;
        readonly List<Vector3> bakeVertices = new List<Vector3>();
        // Per skinned mesh: which vertices belong to the body parts that rest when lying (see RestingMask).
        readonly Dictionary<SkinnedMeshRenderer, bool[]> restingMasks = new Dictionary<SkinnedMeshRenderer, bool[]>();
        readonly Dictionary<SkinnedMeshRenderer, bool[]> restingMasksSitting = new Dictionary<SkinnedMeshRenderer, bool[]>();
        float nextContactCheck;
        float lieReportAt = -1f;   // when to write the lying diagnostics line to the log (once per lie-down)
        // Lying on a window: the model turns (lieYaw) so the body (hips to head, seen from above) lies
        // exactly along the window's top edge; a window is only a thin slab (see AlignLyingBody).
        float lieYaw;

        bool Lying => animController != null && animController.IsLying;
        bool LyingOnWindow => surface != null && Lying;

        /// <summary>True when an avatar is shown.</summary>
        public bool HasAvatar => model != null && vrm != null;
        /// <summary>The window the avatar is on, or null (taskbar).</summary>
        public DesktopWindow Surface => surface;

        public static DesktopAvatar Find()
        {
            if (Instance != null) return Instance;
            var any = FindAnyObjectByType<DesktopAvatar>();
            if (any != null) return any;
            return new GameObject("Desktop Avatar").AddComponent<DesktopAvatar>();
        }

        void Awake()
        {
            Instance = this;
            transform.position = SavedPosition();
            if (DesktopSettings.AvatarWall != 0)
            {
                // On a wall last time: go there once the walls are built (if they're still on).
                int saved = DesktopSettings.AvatarWall;
                pendingWall = saved == Floor ? Floor : saved > 0 ? 1 : -1;
                pendingAlong = DesktopSettings.AvatarX;
                pendingZ = DesktopSettings.AvatarZ;
                pendingUntil = Time.time + 5f;
            }
            nextBlink = Time.time + 2f;
            if (FindAnyObjectByType<AvatarRadialMenu>() == null)
                new GameObject("Avatar Radial Menu").AddComponent<AvatarRadialMenu>();
            if (FindAnyObjectByType<AvatarChat>() == null)
                new GameObject("Avatar Chat").AddComponent<AvatarChat>();
        }

        void Start() => RestoreSaved();

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        // ================================================================== avatars folder

        /// <summary>Where .vrm files are looked for: an "avatars" (or "avatar") folder next to the
        /// program, or next to the project in the editor. Returns the first that exists, else the
        /// one next to the program.</summary>
        public static string Folder
        {
            get
            {
                // Build: <folder with the .exe>; editor: the project folder.
                string appDir = Path.GetDirectoryName(Application.dataPath) ?? ".";
                var candidates = new List<string>
                {
                    Path.Combine(appDir, "avatars"),
                    Path.Combine(appDir, "avatar"),
                };
                string parent = Path.GetDirectoryName(appDir);
                if (!string.IsNullOrEmpty(parent))
                {
                    candidates.Add(Path.Combine(parent, "avatars"));
                    candidates.Add(Path.Combine(parent, "avatar"));
                }
                foreach (var c in candidates)
                    if (Directory.Exists(c)) return c;
                return candidates[0];
            }
        }

        public class AvatarFile
        {
            public string path;
            public string title;
            public string author;
            public byte[] thumbnail;   // PNG/JPEG bytes from the file, or null
        }

        /// <summary>Lists the .vrm files in the folder with their names and thumbnails (call off the main thread).</summary>
        public static List<AvatarFile> ListFiles(string folder)
        {
            var list = new List<AvatarFile>();
            if (!Directory.Exists(folder)) return list;
            foreach (var path in Directory.GetFiles(folder, "*.vrm", SearchOption.TopDirectoryOnly))
            {
                var file = new AvatarFile { path = path, title = Path.GetFileNameWithoutExtension(path) };
                try { ReadMeta(path, file); }
                catch (Exception) { /* not a readable VRM: still listed by file name */ }
                list.Add(file);
            }
            list.Sort((a, b) => string.Compare(a.title, b.title, StringComparison.CurrentCultureIgnoreCase));
            return list;
        }

        // Reads the glTF JSON chunk of the .vrm (a .glb) for the VRM meta: title, author and thumbnail.
        static void ReadMeta(string path, AvatarFile file)
        {
            using (var fs = File.OpenRead(path))
            using (var br = new BinaryReader(fs))
            {
                if (br.ReadUInt32() != 0x46546C67) return; // "glTF"
                br.ReadUInt32(); br.ReadUInt32();          // version, length
                uint jsonLength = br.ReadUInt32();
                if (br.ReadUInt32() != 0x4E4F534A) return; // "JSON"
                string json = Encoding.UTF8.GetString(br.ReadBytes((int)jsonLength));
                long binStart = 20 + jsonLength + 8;        // after the JSON chunk and the BIN chunk header

                var root = MiniJson.Parse(json) as Dictionary<string, object>;
                var ext = Get(root, "extensions") as Dictionary<string, object>;
                int image = -1;
                string rawName = null, rawAuthor = null;
                if (Get(ext, "VRMC_vrm") is Dictionary<string, object> vrm1)
                {
                    var meta = Get(vrm1, "meta") as Dictionary<string, object>;
                    rawName = Get(meta, "name") as string;
                    if (Get(meta, "authors") is List<object> authors && authors.Count > 0) rawAuthor = authors[0] as string;
                    image = Int(Get(meta, "thumbnailImage"), -1);
                }
                else if (Get(ext, "VRM") is Dictionary<string, object> vrm0)
                {
                    var meta = Get(vrm0, "meta") as Dictionary<string, object>;
                    rawName = Get(meta, "title") as string;
                    rawAuthor = Get(meta, "author") as string;
                    int texture = Int(Get(meta, "texture"), -1);
                    if (texture >= 0 && Get(root, "textures") is List<object> textures && texture < textures.Count)
                        image = Int(Get(textures[texture] as Dictionary<string, object>, "source"), -1);
                }
                // The file name is used only when neither a name nor an author is filled in
                // (placeholders like "undefined" count as not filled in). Otherwise show what the file says.
                string metaName = Str(rawName), metaAuthor = Str(rawAuthor);
                if (metaName == null && metaAuthor == null) file.title = Path.GetFileNameWithoutExtension(path);
                else { file.title = rawName ?? ""; file.author = metaAuthor; }

                if (image >= 0 && Get(root, "images") is List<object> images && image < images.Count)
                {
                    int view = Int(Get(images[image] as Dictionary<string, object>, "bufferView"), -1);
                    if (view >= 0 && Get(root, "bufferViews") is List<object> views && view < views.Count)
                    {
                        var bv = views[view] as Dictionary<string, object>;
                        long offset = Int(Get(bv, "byteOffset"), 0);
                        int length = Int(Get(bv, "byteLength"), 0);
                        if (length > 0 && length < 32 * 1024 * 1024)
                        {
                            fs.Position = binStart + offset;
                            file.thumbnail = br.ReadBytes(length);
                        }
                    }
                }
            }
        }

        static object Get(Dictionary<string, object> d, string key) => d != null && d.TryGetValue(key, out var v) ? v : null;
        // Exporters sometimes write placeholders ("undefined", "null") instead of leaving a field out;
        // treat those as missing so the tile falls back to the file name.
        static string Str(object o)
        {
            var s = (o as string)?.Trim();
            if (string.IsNullOrEmpty(s) || string.Equals(s, "undefined", StringComparison.OrdinalIgnoreCase) || string.Equals(s, "null", StringComparison.OrdinalIgnoreCase) || string.Equals(s, "unknown", StringComparison.OrdinalIgnoreCase)) return null;
            return s;
        }
        static int Int(object o, int fallback) => o is double d ? (int)d : fallback;

        // ================================================================== loading

        void RestoreSaved()
        {
            if (restored) return;
            restored = true;
            string saved = DesktopSettings.AvatarPath;
            if (string.IsNullOrEmpty(saved)) return;
            if (File.Exists(saved)) Load(saved);
            else
            {
                Debug.Log("[Avatar] " + saved + " is no longer available. No avatar is shown.");
                DesktopSettings.AvatarPath = "";
                DesktopSettings.Save();
            }
        }

        /// <summary>Loads and shows the avatar in the .vrm file (replacing the current one).</summary>
        public async void Load(string path)
        {
            int token = ++loadToken;
            CurrentPath = path;
            IsLoading = true;
            LastError = null;
            DesktopSettings.AvatarPath = path;
            DesktopSettings.Save();
            Changed?.Invoke();

            Vrm10Instance loaded = null;
            try
            {
                loaded = await Vrm10.LoadPathAsync(path,
                    canLoadVrm0X: true,
                    materialGenerator: Vrm10MaterialDescriptorGeneratorUtility.GetValidVrm10MaterialDescriptorGenerator());
            }
            catch (Exception e)
            {
                if (token == loadToken)
                {
                    LastError = e.Message;
                    Debug.LogWarning("[Avatar] Couldn't load " + path + ": " + e);
                }
            }

            if (this == null || token != loadToken) // destroyed, or another avatar was picked meanwhile
            {
                if (loaded != null) Destroy(loaded.gameObject);
                return;
            }
            IsLoading = false;
            if (loaded == null)
            {
                LastError ??= "This file couldn't be loaded as a VRM avatar.";
                CurrentPath = "";
                Changed?.Invoke();
                return;
            }
            Show(loaded);
            Changed?.Invoke();
        }

        /// <summary>Removes the avatar.</summary>
        public void Clear()
        {
            loadToken++;
            IsLoading = false;
            LastError = null;
            CurrentPath = "";
            DesktopSettings.AvatarPath = "";
            DesktopSettings.Save();
            RemoveModel();
            Changed?.Invoke();
        }

        void RemoveModel()
        {
            if (model != null) Destroy(model.gameObject);
            model = null;
            vrm = null;
            animController = null;
            renderers = null;
            restingMasks.Clear();
            restingMasksSitting.Clear();
            surface = null;
            walkUntil = 0f;
            if (body != null) body.enabled = false;
            IsChibi = false;                       // a new avatar starts at full size, as in Mate Engine
            // Per-avatar state that mustn't carry over to the next avatar.
            talking = false;
            patActive = patSmileOn = false;
            ResetPat();
            shyUntil = sitUntil = sleepUntil = -1f;
            walkFollow = false;
            flyVel = Vector2.zero;
            lieYaw = 0f;
            headYaw = headPitch = 0f;
            rigHipsRestSet = false;
            chibiArmature = chibiHead = chibiLeftLeg = chibiRightLeg = chibiLeftFoot = chibiRightFoot = chibiLeftArm = chibiRightArm = null;
            foreach (var e in chibiMeshes) if (e.thick != null) Destroy(e.thick);
            chibiMeshes.Clear();
            if (chibiParticles != null) Destroy(chibiParticles);
            chibiParticles = null;
            chibiParticlesUntil = -1f;
        }

        // Puts a freshly loaded avatar on the desktop: scaled to TargetHeight, feet at this object's
        // position, facing the viewer.
        void Show(Vrm10Instance instance)
        {
            RemoveModel();
            falling = false;
            transform.position = new Vector3(transform.position.x, GroundY, transform.position.z);
            vrm = instance;
            model = instance.transform;
            // Build UniVRM's runtime (and its control rig) now, while the model still has its loaded
            // orientation. UniVRM creates the rig lazily on first use with its bones at world rotation
            // identity; built after the 180-degree turn below, the rig would face backwards, and the
            // Animator would play every clip turned around (leaning backward instead of forward).
            _ = instance.Runtime;
            model.SetParent(transform, false);
            model.localPosition = Vector3.zero;
            model.localRotation = Quaternion.Euler(0f, 180f, 0f); // VRM avatars face +Z; the camera looks from -Z
            model.localScale = Vector3.one;
            hopT = happyT = -1f;
            gesture = Gesture.None;

            renderers = model.GetComponentsInChildren<Renderer>();
            var gltf = instance.GetComponent<UniGLTF.RuntimeGltfInstance>();
            if (gltf != null) gltf.EnableUpdateWhenOffscreen(); // skinned bounds stay right while posing

            // Scale so the avatar is TargetHeight tall, feet on the ground.
            var bounds = RendererBounds();
            float height = Mathf.Max(0.01f, bounds.size.y);
            float scale = TargetHeight / height;
            model.localScale = Vector3.one * scale;
            bounds = RendererBounds();
            // Centred on this object along the surface she stands on (world x on the desktop), feet on it.
            var side = transform.right;
            model.position += side * Vector3.Dot(transform.position - bounds.center, side) + Vector3.up * (transform.position.y - bounds.min.y);
            baseModelPos = model.localPosition;
            animOffset = Vector3.zero;
            animYaw = 0f;
            facingDecided = false;
            facingCheckTime = facingSum = 0f;
            {
                var rigNow = instance.Runtime?.ControlRig;
                var lf = rigNow?.GetBoneTransform(HumanBodyBones.LeftFoot);
                var rf = rigNow?.GetBoneTransform(HumanBodyBones.RightFoot);
                float footY = lf != null && rf != null ? Mathf.Min(lf.position.y, rf.position.y) : bounds.min.y;
                soleOffset = Mathf.Clamp(footY - bounds.min.y, 0f, TargetHeight * 0.15f);
                soleOffsetFull = soleOffset;
            }

            // Hair and clothes physics: UniVRM measured the spring bones before the scaling above, so rebuild
            // them at this size, and let their stiffness and gravity follow the scale (also for chibi mode).
            RebuildSpringBones();

            // Collider for dragging and clicking.
            if (body == null) body = gameObject.AddComponent<BoxCollider>();
            body.enabled = true;
            body.center = transform.InverseTransformPoint(bounds.center);
            body.size = new Vector3(bounds.size.x * 0.75f, bounds.size.y, Mathf.Max(0.4f, bounds.size.z));

            foreach (var r in model.GetComponentsInChildren<Renderer>())
            {
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                r.receiveShadows = true;
            }

            // How the control rig's axes sit in the model's (see rigToModel).
            var rigHips = instance.Runtime?.ControlRig?.GetBoneTransform(HumanBodyBones.Hips);
            rigToModel = rigHips != null ? Quaternion.Inverse(model.rotation) * rigHips.rotation : Quaternion.identity;
            modelToRig = Quaternion.Inverse(rigToModel);
            Debug.Log("[Avatar] Loaded " + Path.GetFileName(CurrentPath) + "; control rig axes " + rigToModel.eulerAngles + " from the model's.");

            // Eyes follow the 3D mouse pointer.
            var pointer = FindAnyObjectByType<Cursor3D>();
            lookTarget = pointer != null ? pointer.transform : null;
            if (lookTarget != null)
            {
                vrm.LookAtTargetType = VRM10ObjectLookAt.LookAtTargetTypes.SpecifiedTransform;
                vrm.LookAtTarget = lookTarget;
            }
            SoundFX.Play(Sfx.Open, 0.7f);
            SetUpAnimator(instance);
            if (!AnimatorDriven) PlayRandomAnimation(); // say hello right away; the next one comes 1 to 3 minutes after it ends
        }

        // Puts the Mate Engine Animator controller on the avatar. UniVRM gives the model's Animator a humanoid
        // Avatar built for the control rig, so the humanoid clips drive the rig and UniVRM copies the rig onto
        // the skeleton in its LateUpdate (with the spring bones, look-at and expressions).
        void SetUpAnimator(Vrm10Instance instance)
        {
            animController = null;
            if (!useMateEngineAnimations) return;
            if (mateController == null)
                mateController = Resources.Load<RuntimeAnimatorController>(AvatarAnimatorController.ControllerResource);
            var anim = instance.Runtime?.ControlRig?.ControlRigAnimator;
            if (anim == null) anim = instance.GetComponent<Animator>();
            if (mateController == null || anim == null || anim.avatar == null || !anim.avatar.isHuman)
            {
                Debug.LogWarning("[Avatar] Mate Engine animations unavailable (" +
                    (mateController == null ? "controller '" + AvatarAnimatorController.ControllerResource + "' not found in Resources" : "no humanoid Animator") +
                    "); using the built-in idle animation.");
                return;
            }
            anim.runtimeAnimatorController = mateController;
            anim.applyRootMotion = false;                          // DesktopAvatar places the model itself
            anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            anim.enabled = true;
            gesture = Gesture.None;
            var host = anim.gameObject.GetComponent<AvatarAnimatorController>();
            if (host == null) host = anim.gameObject.AddComponent<AvatarAnimatorController>();
            host.Bind(anim, this);
            animController = host;
        }

        Bounds RendererBounds()
        {
            var renderers = model.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0) return new Bounds(model.position, Vector3.one);
            var b = renderers[0].bounds;
            foreach (var r in renderers) b.Encapsulate(r.bounds);
            return b;
        }

        // ================================================================== animation

        // A bone pose built each frame (rotations in model axes), then written to the control rig.
        readonly Dictionary<HumanBodyBones, Quaternion> pose = new Dictionary<HumanBodyBones, Quaternion>();
        Vector3 baseModelPos;
        float headYaw, headPitch;
        bool falling;


        void Update()
        {
            UpdateWallPlace();
            UpdateFall();
            UpdateSurface();
            UpdateWalk();
            ResolveDepth();
            UpdateBodyCollider();
            if (vrm == null || vrm.Runtime == null) return;
            var rig = vrm.Runtime.ControlRig;
            float t = Time.time;
            UpdateHeadPat();
            UpdateHeadPatParticles();
            UpdateSleep();
            UpdateChibi();
            UpdateChaseAndSit();

            // Hop when clicked.
            float lift = 0f;
            if (hopT >= 0f)
            {
                hopT += Time.deltaTime / 0.45f;
                lift = hopT < 1f ? Mathf.Sin(hopT * Mathf.PI) * 0.6f : 0f;
                if (hopT >= 1f) hopT = -1f;
            }
            // Dancing to music: a little bounce on each beat, bigger when the music is louder.
            if (animController != null && animController.isDancing && !IsHeld)
            {
                float pulse = animController.BeatPulse;
                lift += Mathf.Sin(pulse * Mathf.PI * 0.5f) * beatBounce * (0.4f + 0.6f * animController.MusicLevel) * ChibiBody;
            }

            // A random animation every so often (not while being dragged or dropped). If the interval was
            // shortened (e.g. in the Inspector), the wait already scheduled is shortened to match.
            bool animated = AnimatorDriven; // the Mate Engine Animator poses the body (head look: LateUpdate)
            if (!animated && gesture == Gesture.None && nextGestureAt - t > Mathf.Max(minAnimationInterval, maxAnimationInterval) + 0.01f) ScheduleNextGesture();
            if (!animated && gesture == Gesture.None && !dragging && !falling && !IsLoading && t >= nextGestureAt) PlayRandomAnimation();
            float gw = 0f, u = 0f, gt = 0f;
            if (gesture != Gesture.None)
            {
                gestureT += Time.deltaTime;
                float len = GestureLength(gesture);
                if (gestureT >= len) { gesture = Gesture.None; ScheduleNextGesture(); }
                else
                {
                    gt = gestureT;
                    u = gestureT / len;
                    gw = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(Mathf.Min(gestureT, len - gestureT) / 0.35f));
                }
            }

            pose.Clear();
            if (rig != null && !animated)
            {
                // Idle: arms down, breathing and a little sway. The model faces +Z, its left hand is at -X.
                float breathe = Mathf.Sin(t * 1.7f);
                float sway = Mathf.Sin(t * 0.55f);
                pose[HumanBodyBones.LeftUpperArm] = Quaternion.Euler(0f, 0f, 72f + breathe * 1.5f);
                pose[HumanBodyBones.RightUpperArm] = Quaternion.Euler(0f, 0f, -72f - breathe * 1.5f);
                pose[HumanBodyBones.LeftLowerArm] = Quaternion.Euler(0f, 14f, 0f);
                pose[HumanBodyBones.RightLowerArm] = Quaternion.Euler(0f, -14f, 0f);
                pose[HumanBodyBones.LeftHand] = Quaternion.identity;
                pose[HumanBodyBones.RightHand] = Quaternion.identity;
                pose[HumanBodyBones.Spine] = Quaternion.Euler(breathe * 0.8f, 0f, sway * 1.6f);
                pose[HumanBodyBones.Chest] = Quaternion.Euler(breathe * 1.2f, 0f, 0f);
                pose[HumanBodyBones.Neck] = Quaternion.identity;
                pose[HumanBodyBones.Head] = Quaternion.Euler(0f, 0f, sway * 2f);

                // Head turns a little toward the pointer (the eyes do the rest).
                if (lookTarget != null)
                {
                    var head = rig.GetBoneTransform(HumanBodyBones.Head);
                    var from = head != null ? head.position : model.position + Vector3.up * TargetHeight * 0.85f;
                    var d = model.InverseTransformDirection(lookTarget.position - from);
                    float yaw = Mathf.Clamp(Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg, -40f, 40f) * 0.45f;
                    float pitch = Mathf.Clamp(-Mathf.Atan2(d.y, new Vector2(d.x, d.z).magnitude) * Mathf.Rad2Deg, -25f, 25f) * 0.45f;
                    headYaw = Mathf.Lerp(headYaw, yaw, 1f - Mathf.Exp(-5f * Time.deltaTime));
                    headPitch = Mathf.Lerp(headPitch, pitch, 1f - Mathf.Exp(-5f * Time.deltaTime));
                    pose[HumanBodyBones.Neck] = Quaternion.Euler(headPitch * 0.4f, headYaw * 0.4f, 0f);
                    pose[HumanBodyBones.Head] = Quaternion.Euler(headPitch * 0.6f, headYaw * 0.6f, sway * 2f);
                }
            }

            float spin = 0f, gestureHappy = 0f;
            if (gesture != Gesture.None) PoseGesture(gt, u, gw, ref lift, ref spin, ref gestureHappy);

            if (rig != null && !animated)
                foreach (var kv in pose) SetBone(rig, kv.Key, kv.Value);
            currentLift = lift;
            bool fit = AnimatorDriven;
            model.localPosition = baseModelPos + Vector3.up * lift + (fit ? animOffset : Vector3.zero);
            if (!Lying || (animController != null && animController.IsSitting)) lieYaw = Mathf.MoveTowards(lieYaw, 0f, 360f * Time.deltaTime); // turn back when getting up (or sitting)
            model.localRotation = Quaternion.Euler(0f, 180f + spin + (fit ? animYaw + lieYaw : 0f), 0f); // VRM avatars face +Z; the camera looks from -Z

            // Blink every few seconds; smile for a moment after a click and in the happy animations.
            var expression = vrm.Runtime.Expression;
            if (expression != null)
            {
                if (blinkT < 0f && t >= nextBlink) blinkT = 0f;
                float blink = 0f;
                if (blinkT >= 0f)
                {
                    blinkT += Time.deltaTime / 0.16f;
                    blink = blinkT < 1f ? Mathf.Sin(blinkT * Mathf.PI) : 0f;
                    if (blinkT >= 1f) { blinkT = -1f; nextBlink = t + UnityEngine.Random.Range(2f, 5.5f); }
                }
                float happy = 0f;
                if (happyT >= 0f)
                {
                    happyT += Time.deltaTime / 1.4f;
                    happy = happyT < 1f ? Mathf.Clamp01(Mathf.Sin(happyT * Mathf.PI) * 1.6f) : 0f;
                    if (happyT >= 1f) happyT = -1f;
                }
                happy = Mathf.Max(happy, gestureHappy * gw);

                // Touch reactions: a big smile for a head pat; for the shy one, wide eyes, then a small smile.
                float dt = Time.deltaTime;
                patSmile = Mathf.MoveTowards(patSmile, patSmileOn ? 1f : 0f, dt * 4f);
                shyFace = Mathf.MoveTowards(shyFace, t < shyUntil ? 1f : 0f, dt * 3f);
                float shyStart = shyUntil - shySeconds;             // when the shy reaction began
                float surprised = shyFace * (t - shyStart < 1.2f ? 0.6f : 0f);
                happy = Mathf.Max(happy, Mathf.Max(patSmile, shyFace * (t - shyStart < 1.2f ? 0f : 0.45f)));
                // Asleep: the eyes ease shut (about half a second) and stay shut until she wakes.
                bool asleep = animController != null && AnimatorDriven && animController.IsAsleep;
                sleepEyes = Mathf.MoveTowards(sleepEyes, asleep ? 1f : 0f, dt / 0.6f);
                float eyesShut = Mathf.Max(happy > 0.3f ? 0f : blink, sleepEyes);
                expression.SetWeight(ExpressionKey.Blink, eyesShut);
                expression.SetWeight(ExpressionKey.Happy, happy);
                expression.SetWeight(ExpressionKey.Surprised, surprised);
                // Talking in the chat: the mouth opens and closes ("aa").
                talkMouth = Mathf.MoveTowards(talkMouth, IsTalking ? 0.15f + 0.55f * Mathf.Abs(Mathf.Sin(t * 13f)) * (0.6f + 0.4f * Mathf.Sin(t * 5.3f)) : 0f, Time.deltaTime * 8f);
                expression.SetWeight(ExpressionKey.Aa, Mathf.Clamp01(talkMouth));
            }
        }

        // With the Mate Engine Animator, the head and neck turn toward the pointer on top of the animation.
        // This runs after the Animator has posed the control rig and before UniVRM copies the rig onto the
        // skeleton (Vrm10Instance updates at execution order 11000).
        void LateUpdate()
        {
            LateUpdateBody();
            ApplyChibiHips();   // last, just before UniVRM copies the rig onto the model's bones
        }

        void LateUpdateBody()
        {
            if (!AnimatorDriven || vrm == null || vrm.Runtime == null || model == null) return;
            FitAnimatedBody();
            if (lookTarget == null) return;
            var rig = vrm.Runtime.ControlRig;
            var head = rig?.GetBoneTransform(HumanBodyBones.Head);
            if (head == null) return;
            var neck = rig.GetBoneTransform(HumanBodyBones.Neck);

            var d = model.InverseTransformDirection(lookTarget.position - head.position);
            float yaw = Mathf.Clamp(Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg, -40f, 40f) * 0.45f;
            // Up to look up at a pointer above her (more than down).
            float rawPitch = -Mathf.Atan2(d.y, new Vector2(d.x, d.z).magnitude) * Mathf.Rad2Deg;
            float pitch = rawPitch < 0f ? Mathf.Clamp(rawPitch, -60f, 0f) * 0.6f : Mathf.Clamp(rawPitch, 0f, 25f) * 0.45f;
            bool lyingFlat = animController != null && animController.IsLying && !animController.IsSitting;
            if (IsHeld || lyingFlat) yaw = pitch = 0f; // drag / lying poses play as they are
            float k = 1f - Mathf.Exp(-5f * Time.deltaTime);
            headYaw = Mathf.Lerp(headYaw, yaw, k);
            headPitch = Mathf.Lerp(headPitch, pitch, k);

            if (neck != null) neck.rotation = Turn(0.4f) * neck.rotation;
            head.rotation = Turn(0.6f) * head.rotation;
        }

        // Keeps the animated body facing the viewer, standing on the taskbar and in front of the wallpaper.
        void FitAnimatedBody()
        {
            var rig = vrm.Runtime.ControlRig;
            if (rig == null) return;
            var hips = rig.GetBoneTransform(HumanBodyBones.Hips);
            var lLeg = rig.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
            var rLeg = rig.GetBoneTransform(HumanBodyBones.RightUpperLeg);
            var lFoot = rig.GetBoneTransform(HumanBodyBones.LeftFoot);
            var rFoot = rig.GetBoneTransform(HumanBodyBones.RightFoot);
            if (hips == null || lLeg == null || rLeg == null || lFoot == null || rFoot == null) return;
            // Where the body really is: in chibi mode the model's own (scaled) bones; the rig stays full size.
            var posHips = PosBone(rig, HumanBodyBones.Hips) ?? hips;
            var posLFoot = PosBone(rig, HumanBodyBones.LeftFoot) ?? lFoot;
            var posRFoot = PosBone(rig, HumanBodyBones.RightFoot) ?? rFoot;

            // 1. Facing: for the first moments after loading, see which way the hips face (the camera looks
            //    from -Z, so the body should face -Z). If they face away, turn the model around once.
            if (!facingDecided && !IsHeld)
            {
                var right = rLeg.position - lLeg.position;
                var forward = Vector3.Cross(right, Vector3.up);
                facingSum += Vector3.Dot(forward.normalized, transform.forward); // > 0: facing away from the room
                facingCheckTime += Time.deltaTime;
                if (facingCheckTime >= 0.5f)
                {
                    facingDecided = true;
                    if (facingSum > 0f)
                    {
                        animYaw = 180f;
                        model.localRotation = Quaternion.Euler(0f, 180f + animYaw, 0f);
                    }
                    Debug.Log("[Avatar] Mate Engine animations: body faced " + (facingSum > 0f ? "away, turned around" : "the viewer") + ".");
                }
            }

            if (Lying && !animController.IsSitting) AlignLyingBody(rig, hips); // on a window or the taskbar: lie along it

            // Only the clips' steady offsets are taken out (slowly), so their own movement (bobbing, jumps,
            // leaning, swaying) plays as in Mate Engine.
            float slow = 1f - Mathf.Exp(-Time.deltaTime / 2f);  // ~2 s
            float fast = 1f - Mathf.Exp(-15f * Time.deltaTime);

            // 2. Depth: ease the hips back to this object's depth; never let them go far toward the wallpaper.
            // Measured along this object's forward axis (into the desktop or the wall she stands on).
            const float maxBack = 0.15f;                        // world units behind this object's depth
            var fwd = transform.forward;
            float selfDepth = Vector3.Dot(transform.position, fwd), hipsDepth = Vector3.Dot(posHips.position, fwd);
            float dz = (selfDepth - hipsDepth) * slow;
            float behind = hipsDepth + dz - (selfDepth + maxBack);
            if (behind > 0f) dz -= behind;

            // 3. Height: a foot below the taskbar is lifted at once; above it (a jump, a bounce) the body is
            //    only eased down. Not while held or dropping, so the drag animation can dangle.
            float dy = 0f;
            if (!IsHeld)
            {
                bool lying = animController != null && animController.IsLying;
                if (lying)
                {
                    // Lying: a few times a second, put the mesh's real lowest point (over the surface) on it.
                    if (Time.time >= nextContactCheck)
                    {
                        nextContactCheck = Time.time + 0.12f;
                        bool meshOk = MeasureContact(out float contact, out int counted);
                        bool boneOk = BoneContact(rig, out float boneContact);
                        if (meshOk) dy = (transform.position.y - contact) * 0.85f;
                        else if (boneOk) dy = (transform.position.y - boneContact) * 0.85f;
                        if (lieReportAt > 0f && Time.time >= lieReportAt)
                        {
                            lieReportAt = -1f;
                            float wTop = 0f, wl = 0f, wr = 0f;
                            if (surface != null) WindowTop(surface, out wTop, out wl, out wr);
                            Debug.Log($"[Avatar] Lying check: surface={(surface != null ? surface.name : "taskbar")} " +
                                      $"windowTop={wTop:F3} windowZ={(surface != null ? surface.transform.position.z : 0f):F3} x=[{wl:F2},{wr:F2}] | " +
                                      $"avatar pos={transform.position.ToString("F3")} | meshContact={(meshOk ? contact.ToString("F3") : "none")} " +
                                      $"({counted} vertices) boneContact={(boneOk ? boneContact.ToString("F3") : "none")} hipsY={hips.position.y:F3} " +
                                      $"animOffset={animOffset.ToString("F3")} bodyBox={(TryBodyBounds(out var bb) ? bb.min.ToString("F2") + ".." + bb.max.ToString("F2") : "none")} rendererBounds={(TryRendererBounds(out var rb) ? rb.min.ToString("F2") + ".." + rb.max.ToString("F2") : "none")}");
                        }
                    }
                }
                else
                {
                    float sole = Mathf.Min(posLFoot.position.y, posRFoot.position.y) - soleOffset;
                    float error = transform.position.y + currentLift - sole;   // > 0: sole below the ground
                    bool firm = error > 0f || Time.time < groundSnapUntil;     // below the ground, or just landed
                    dy = error * (firm ? fast : slow);
                }
            }

            var move = Vector3.up * dy + fwd * dz;
            if (move.sqrMagnitude < 1e-10f) return;
            animOffset += transform.InverseTransformVector(move);
            model.position += move;
        }

        // Turns the lying body until it is parallel to the window's top edge or the taskbar (world X): the hips-to-head
        // direction seen from above is brought onto +X or -X, whichever is nearer, so the body never sticks
        // out toward the viewer or into the wallpaper.
        void AlignLyingBody(Vrm10RuntimeControlRig rig, Transform hips)
        {
            var head = rig.GetBoneTransform(HumanBodyBones.Head) ?? rig.GetBoneTransform(HumanBodyBones.Neck);
            if (head == null) return;
            var d = transform.InverseTransformDirection(head.position - hips.position); // along the surface = local X
            d.y = 0f;
            if (d.sqrMagnitude < 0.04f) return;                        // body upright: nothing to align
            float angle = Mathf.Atan2(d.z, d.x) * Mathf.Rad2Deg;       // 0 = along +X, 90 = along +Z
            float error = Mathf.DeltaAngle(0f, angle);                 // offset from +X ...
            if (Mathf.Abs(error) > 90f) error = Mathf.DeltaAngle(180f, angle); // ... or from -X, whichever is nearer
            // A turn of +a about Y moves a horizontal direction from angle φ to φ - a.
            lieYaw += error * (1f - Mathf.Exp(-10f * Time.deltaTime));
            model.localRotation = Quaternion.Euler(0f, 180f + animYaw + lieYaw, 0f);
        }

        // A turn by part of the current head yaw/pitch, about the model's up and right axes.
        Quaternion Turn(float part) =>
            Quaternion.AngleAxis(headYaw * part, model.up) * Quaternion.AngleAxis(headPitch * part, model.right);

        // Sets a bone's rotation from its T-pose, given in the model's axes (the model faces +Z, its
        // left hand is at -X).
        void SetBone(Vrm10RuntimeControlRig rig, HumanBodyBones bone, Quaternion rotation)
        {
            var t = rig.GetBoneTransform(bone);
            if (t != null) t.localRotation = modelToRig * rotation * rigToModel;
        }

        // Dropped after a drag: falls back onto the taskbar.
        void UpdateFall()
        {
            if (!falling) return;
            float dt = Time.deltaTime;
            flyVel.y -= 32f * dt;
            var p = transform.position;

            // Thrown: fly sideways (a little air drag), bouncing off the screen edges and the top.
            if (flyVel.x != 0f)
            {
                flyVel.x *= Mathf.Exp(-0.6f * dt);
                AlongRange(wallSide, out float lo, out float hi);
                float a = Along(p) + flyVel.x * dt;
                if (a < lo) { a = lo; flyVel.x = Mathf.Abs(flyVel.x) * edgeBounce; PlayPlaceSound(); }
                else if (a > hi) { a = hi; flyVel.x = -Mathf.Abs(flyVel.x) * edgeBounce; PlayPlaceSound(); }
                p = WithAlong(p, a);
                if (Mathf.Abs(flyVel.x) < 0.05f) flyVel.x = 0f;
            }
            if (flyVel.y > 0f)
            {
                p.y += flyVel.y * dt;
                if (p.y > MaxY) { p.y = MaxY; flyVel.y = -flyVel.y * 0.4f; PlayPlaceSound(); }
                transform.position = p;
                return;
            }
            float fallSpeed = -flyVel.y;
            float step = fallSpeed * dt;

            // How far there is to fall: with the Mate Engine animations the feet hang below (or above) this
            // object in the drag pose, so the fall ends when the soles reach the taskbar.
            float soleY = p.y;
            if (AnimatorDriven && TryGetSoleY(out float sole)) soleY = sole;

            // Ground: the taskbar, or the top edge of an open window the feet are still above.
            float ground = GroundY;
            DesktopWindow landOn = null;
            var browser = FileBrowser.Instance;
            if (browser != null && wallSide == 0) // windows are on the desktop only
            {
                var list = browser.Windows;
                for (int i = 0; i < list.Count; i++)
                {
                    var w = list[i];
                    if (!WindowTop(w, out float top, out float left, out float right)) continue;
                    if (p.x < left + 0.3f || p.x > right - 0.3f) continue;   // not over this window
                    if (soleY < top - 0.02f || top <= ground) continue;      // already below its top edge
                    ground = top;
                    landOn = w;
                }
            }
            float gap = soleY - ground;

            if (step < gap)
            {
                p.y -= step;
                transform.position = p;
                return;
            }

            // A hard landing after a throw bounces once or twice.
            if (fallSpeed > 14f && landBounces < 2 && (flyVel.x != 0f || landBounces > 0 || fallSpeed > 22f))
            {
                landBounces++;
                p.y -= Mathf.Max(0f, gap);
                flyVel.y = fallSpeed * 0.32f;
                flyVel.x *= 0.6f;
                transform.position = p;
                PlayPlaceSound();
                return;
            }

            // Landed: the soles are on the ground (taskbar or window).
            p.y -= Mathf.Max(0f, gap);
            falling = false;
            flyVel = Vector2.zero;
            if (model != null) PlayPlaceSound();
            if (AnimatorDriven)
            {
                // This object rests on the ground; keep the body exactly where it landed and hold the
                // feet down while the drag pose blends back to standing.
                float above = p.y - ground;
                animOffset += transform.InverseTransformVector(Vector3.up * above);
                groundSnapUntil = Time.time + 1.2f;
            }
            p.y = ground;
            transform.position = p;

            if (landOn != null)
            {
                // On a window: ride along with it, and lie down on it right away.
                surface = landOn;
                surfaceOffsetX = p.x - landOn.transform.position.x;
                // Sit on its edge (legs dangling) or lie down on it.
                if (animController != null)
                {
                    if (UnityEngine.Random.value < windowSitChance) animController.SitDown(onWindow: true);
                    else animController.LieDown(sleep: false);
                }
                lieReportAt = Time.time + 1.5f;
            }
            else
            {
                SavePlace();
                MaybeSitAfterDrop();
            }
        }

        // Dropped (or landed) on the taskbar: sometimes she sits down there for a while (Mate Engine sits on
        // the taskbar when dropped onto it).
        void MaybeSitAfterDrop()
        {
            if (animController == null || !AnimatorDriven || surface != null) return;
            if (UnityEngine.Random.value < taskbarSitOnDropChance) SitOnTaskbar();
        }

        // The top edge of a visible window (world y) and its left/right ends.
        static bool WindowTop(DesktopWindow w, out float top, out float left, out float right)
        {
            top = left = right = 0f;
            if (w == null || !w.isActiveAndEnabled || !w.IsShown) return false;
            var s = w.transform.lossyScale;
            var c = w.transform.position;
            float halfW = w.Width * 0.5f * s.x, halfH = w.Height * 0.5f * s.y;
            top = c.y + halfH;
            left = c.x - halfW;
            right = c.x + halfW;
            return true;
        }

        // While on a window: follow it (it can be dragged or resized); fall off if it closes, minimizes,
        // or no longer reaches under the avatar.
        void UpdateSurface()
        {
            if (surface == null || falling || dragging) return;
            if (!WindowTop(surface, out float top, out float left, out float right))
            {
                LeaveSurface(true);
                return;
            }
            // Lying: nudge the body so it stays within the window's ends (if it fits).
            if (LyingOnWindow && TryBodyBounds(out var bb) && bb.size.x < (right - left) - 0.3f)
            {
                float shift = 0f;
                if (bb.min.x < left + 0.15f) shift = left + 0.15f - bb.min.x;
                else if (bb.max.x > right - 0.15f) shift = right - 0.15f - bb.max.x;
                surfaceOffsetX += shift * (1f - Mathf.Exp(-8f * Time.deltaTime));
            }

            float x = surface.transform.position.x + surfaceOffsetX;
            if (x < left + 0.15f || x > right - 0.15f)
            {
                LeaveSurface(true);
                return;
            }
            var p = transform.position;
            p.x = Mathf.Clamp(x, MinX, MaxX);
            p.y = top;
            transform.position = p;
        }

        // Steps off the window. fall: drop to whatever is below.
        void LeaveSurface(bool fall = false)
        {
            if (surface == null) return;
            surface = null;
            if (animController != null) animController.StandUp();
            if (fall && transform.position.y > TaskbarTop + 0.001f)
            {
                falling = true;
                flyVel = Vector2.zero;
                landBounces = 0;
            }
        }

        // ================================================================== menu actions

        /// <summary>Dances one random dance (Mate Engine animations only).</summary>
        public void MenuDance()
        {
            if (!HasAvatar || IsHeld || animController == null) return;
            walkUntil = 0f;
            animController.PlayRandomDance(Mathf.Max(1f, menuDanceSeconds));
        }

        /// <summary>Walks a few seconds to the left or right (toward the side with more room).</summary>
        public void MenuWalk()
        {
            if (!HasAvatar || IsHeld || animController == null) return;
            float left, right;
            if (surface != null && WindowTop(surface, out _, out float wl, out float wr)) { left = wl; right = wr; }
            else AlongRange(wallSide, out left, out right);
            float x = surface != null ? transform.position.x : Along(transform.position);
            float roomLeft = x - left, roomRight = right - x;   // to the screen edges (or the window's ends)
            int dir = Mathf.Abs(roomRight - roomLeft) < 0.05f ? (UnityEngine.Random.value < 0.5f ? -1 : 1)
                    : (roomRight > roomLeft ? 1 : -1);   // toward the side with more room (the farther edge)
            walkFollow = false;
            StartWalk(dir, walkSecondsRange);
        }

        void StartWalk(int dir, Vector2 secondsRange)
        {
            sitUntil = -1f;
            animController.Walk(dir);
            walkUntil = Time.time + UnityEngine.Random.Range(secondsRange.x, Mathf.Max(secondsRange.x, secondsRange.y));
        }

        // Where the mouse pointer is along the surface she stands on (the desktop's x at her depth, or her wall).
        float PointerX()
        {
            var cam = Camera.main;
            float self = Along(transform.position);
            if (cam == null || !DesktopInput.HasMouse) return self;
            var ray = cam.ScreenPointToRay(DesktopInput.MousePosition);
            var plane = new Plane(transform.forward, transform.position);
            return plane.Raycast(ray, out float d) ? Along(ray.GetPoint(d)) : self;
        }

        // Standing idle: now and then chase the pointer a few steps, or (on the taskbar) sit down for a while.
        // A sit on the taskbar ends after its time.
        void UpdateChaseAndSit()
        {
            if (animController == null || !AnimatorDriven) return;
            if (sitUntil > 0f)
            {
                if (!animController.IsSitting || surface != null) sitUntil = -1f;   // got up some other way
                else if (Time.time >= sitUntil) { sitUntil = -1f; animController.StandUp(); }
                return;
            }
            bool idle = !IsHeld && !Lying && walkUntil <= 0f && animController.InState("Idle") && !animController.ReactionPlaying
                        && !AvatarRadialMenu.IsOpen && !PauseMenu.IsOpen && !(AvatarChat.Instance != null && AvatarChat.Instance.IsOpen);
            if (!idle) { idleForChase = idleForSit = 0f; return; }

            idleForChase += Time.deltaTime;
            if (chasePointer && idleForChase >= Mathf.Max(3f, chaseCheckSeconds))
            {
                idleForChase = 0f;
                float toPointer = PointerX() - Along(transform.position);
                if (Mathf.Abs(toPointer) >= 1.5f && UnityEngine.Random.value < chaseChance)
                {
                    walkFollow = true;
                    StartWalk(toPointer > 0f ? 1 : -1, chaseSecondsRange);
                    return;
                }
            }

            if (surface != null) { idleForSit = 0f; return; }
            idleForSit += Time.deltaTime;
            if (idleForSit >= Mathf.Max(5f, taskbarSitCheckSeconds))
            {
                idleForSit = 0f;
                if (UnityEngine.Random.value < taskbarSitChance) SitOnTaskbar();
            }
        }

        void SitOnTaskbar()
        {
            animController.SitDown(onWindow: false);
            sitUntil = Time.time + UnityEngine.Random.Range(taskbarSitSeconds.x, Mathf.Max(taskbarSitSeconds.x, taskbarSitSeconds.y));
            nextContactCheck = 0f;
        }

        void UpdateWalk()
        {
            if (animController == null || (animController.WalkDirection == 0 && walkUntil <= 0f)) return;
            if (IsHeld || Time.time >= walkUntil || !HasAvatar || animController.WalkDirection == 0)
            {
                StopWalk();
                return;
            }
            if (walkFollow)
            {
                // Following the pointer: stop on reaching it, turn around if it goes the other way.
                float toPointer = PointerX() - Along(transform.position);
                if (Mathf.Abs(toPointer) < 0.35f) { StopWalk(); return; }
                int want = toPointer > 0f ? 1 : -1;
                if (want != animController.WalkDirection && Mathf.Abs(toPointer) > 0.6f) animController.Walk(want);
            }
            float dx = animController.WalkDirection * walkSpeed * ChibiLegs * Time.deltaTime; // shorter legs, shorter steps
            if (surface != null)
            {
                surfaceOffsetX += dx; // UpdateSurface moves the avatar (and drops it off the edge)
                return;
            }
            var p = transform.position;
            AlongRange(wallSide, out float lo, out float hi);
            float x = Along(p) + dx;
            if (x <= lo || x >= hi)
            {
                transform.position = WithAlong(p, Mathf.Clamp(x, lo, hi));
                StopWalk();
                return;
            }
            transform.position = WithAlong(p, x);
        }

        void StopWalk()
        {
            walkUntil = 0f;
            walkFollow = false;
            if (animController != null) animController.StopWalking();
            if (surface == null && !falling) SavePlace();
        }

        /// <summary>Where the avatar menu centres (the chest), and how far in front of the body it goes.</summary>
        public bool TryGetMenuAnchor(out Vector3 anchor)
        {
            anchor = transform.position + Vector3.up * TargetHeight * 0.6f * ChibiBody;
            if (!HasAvatar) return false;
            var rig = vrm.Runtime?.ControlRig;
            var chest = PosBone(rig, HumanBodyBones.UpperChest) ?? PosBone(rig, HumanBodyBones.Chest)
                        ?? PosBone(rig, HumanBodyBones.Spine);
            if (chest != null) anchor = chest.position;
            if (TryBodyBounds(out var b)) anchor.z = b.min.z;
            return true;
        }

        // The lowest point of the skinned mesh that rests on the surface: vertices over the window (or
        // anywhere, on the taskbar) and within its depth, so hair or a skirt hanging over the front or back
        // edge doesn't count. Skinned bounds can't be used for this: they are boxes around the bones and
        // reach below the body.
        bool MeasureContact(out float lowest, out int counted)
        {
            lowest = float.PositiveInfinity;
            counted = 0;
            if (renderers == null) return false;
            float minX = float.NegativeInfinity, maxX = float.PositiveInfinity;
            // Depth: around the body's own depth (this object's z), not the window's. Normally they're the same,
            // but when another window overlaps her, ResolveDepth brings her in front of it; measured at the
            // window's depth, nothing of her would count any more, the contact would jump to the joints (the
            // dangling feet), she'd pop up off the overlap, sink back onto it, and bounce like that for ever.
            var fwd = transform.forward;   // depth: into the desktop, or into her wall
            float selfDepth = Vector3.Dot(transform.position, fwd);
            float z0 = selfDepth - 0.2f, z1 = selfDepth + 0.2f;
            // On the room's floor nothing hangs over an edge: every part of her (arms, head, hair, all of
            // her depth) rests on it, so the lowest point of the whole body goes on the floor.
            bool onFloor = wallSide == Floor;
            if (onFloor) { z0 = float.NegativeInfinity; z1 = float.PositiveInfinity; }
            if (surface != null && WindowTop(surface, out _, out float left, out float right))
            {
                minX = left; maxX = right;
            }
            float lowestAny = float.PositiveInfinity; // any vertex, in case no resting-part vertex is over the surface
            if (bakeMesh == null) bakeMesh = new Mesh { name = "Avatar contact bake" };
            foreach (var r in renderers)
            {
                if (!(r is SkinnedMeshRenderer smr) || !smr.enabled || !smr.gameObject.activeInHierarchy || smr.sharedMesh == null) continue;
                var mask = RestingMask(smr, sitting: animController != null && animController.IsSitting);
                // useScale: true bakes the vertices in the renderer's fully scaled local space, so the
                // renderer's local-to-world matrix gives world positions. (Without it the vertices keep the
                // world scale and only need position and rotation; mixing the two scales the body twice.)
                smr.BakeMesh(bakeMesh, true);
                bakeMesh.GetVertices(bakeVertices);
                var toWorld = smr.transform.localToWorldMatrix;
                for (int i = 0; i < bakeVertices.Count; i++)
                {
                    var v = toWorld.MultiplyPoint3x4(bakeVertices[i]);
                    float vd = Vector3.Dot(v, fwd);
                    if (v.x < minX || v.x > maxX || vd < z0 || vd > z1) continue;
                    if (v.y < lowestAny) lowestAny = v.y;
                    if (mask == null || i >= mask.Length || !mask[i]) continue; // hands, head, hair, skirt...: they hang
                    counted++;
                    if (v.y < lowest) lowest = v.y;
                }
            }
            if (onFloor || float.IsPositiveInfinity(lowest)) lowest = lowestAny;
            return !float.IsPositiveInfinity(lowest);
        }

        // Body parts that carry the weight when lying (prone, on the back or on the side). Not the head,
        // neck, forearms, hands or feet, nor hair, skirts and other swinging parts: those hang down over the
        // edge and would hold the body up off the surface.
        static readonly HumanBodyBones[] RestingBones =
        {
            HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest,
            HumanBodyBones.LeftShoulder, HumanBodyBones.RightShoulder, HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperArm,
            HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightLowerLeg,
        };

        // For each vertex of the mesh: is it skinned mostly to one of the RestingBones? Cached per mesh. Sitting,
        // the lower legs hang over the edge, so they don't count.
        bool[] RestingMask(SkinnedMeshRenderer smr, bool sitting)
        {
            var cache = sitting ? restingMasksSitting : restingMasks;
            if (cache.TryGetValue(smr, out var cached)) return cached;
            bool[] mask = null;
            try
            {
                var resting = new HashSet<Transform>();
                foreach (var hb in RestingBones)
                {
                    if (sitting && (hb == HumanBodyBones.LeftLowerLeg || hb == HumanBodyBones.RightLowerLeg)) continue;
                    if (vrm != null && vrm.TryGetBoneTransform(hb, out var bt) && bt != null) resting.Add(bt);
                }
                var bones = smr.bones;
                var weights = smr.sharedMesh.boneWeights; // strongest influence per vertex
                if (resting.Count > 0 && bones != null && weights != null && weights.Length == smr.sharedMesh.vertexCount)
                {
                    var boneIsResting = new bool[bones.Length];
                    for (int b = 0; b < bones.Length; b++) boneIsResting[b] = bones[b] != null && resting.Contains(bones[b]);
                    mask = new bool[weights.Length];
                    for (int i = 0; i < weights.Length; i++)
                    {
                        var w = weights[i];
                        int top = w.boneIndex0; float tw = w.weight0;
                        if (w.weight1 > tw) { top = w.boneIndex1; tw = w.weight1; }
                        if (w.weight2 > tw) { top = w.boneIndex2; tw = w.weight2; }
                        if (w.weight3 > tw) { top = w.boneIndex3; }
                        mask[i] = top >= 0 && top < boneIsResting.Length && boneIsResting[top];
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Avatar] Couldn't read the skin weights of " + smr.name + ": " + e.Message);
                mask = null;
            }
            cache[smr] = mask;
            return mask;
        }

        static readonly HumanBodyBones[] ContactBones =
        {
            HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest, HumanBodyBones.Neck,
            HumanBodyBones.Head, HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg, HumanBodyBones.LeftLowerLeg,
            HumanBodyBones.RightLowerLeg, HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot, HumanBodyBones.LeftUpperArm,
            HumanBodyBones.RightUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.RightLowerArm,
            HumanBodyBones.LeftHand, HumanBodyBones.RightHand,
        };

        // Backup for MeasureContact: the lowest joint over the surface, minus a limb's thickness.
        bool BoneContact(Vrm10RuntimeControlRig rig, out float lowest)
        {
            lowest = float.PositiveInfinity;
            float minX = float.NegativeInfinity, maxX = float.PositiveInfinity;
            if (surface != null && WindowTop(surface, out _, out float left, out float right)) { minX = left; maxX = right; }
            bool sitting = animController != null && animController.IsSitting && wallSide != Floor; // on the floor the legs rest too
            foreach (var bone in ContactBones)
            {
                if (sitting && (bone == HumanBodyBones.LeftLowerLeg || bone == HumanBodyBones.RightLowerLeg ||
                                bone == HumanBodyBones.LeftFoot || bone == HumanBodyBones.RightFoot)) continue; // they hang
                var b = PosBone(rig, bone);
                if (b == null) continue;
                var p = b.position;
                if (p.x < minX || p.x > maxX) continue;
                if (p.y < lowest) lowest = p.y;
            }
            if (float.IsPositiveInfinity(lowest)) return false;
            lowest -= TargetHeight * 0.03f * ChibiBody; // about the radius of a leg or arm
            return true;
        }

        // The rendered body's bounds (they follow the animation; a frame behind).
        // The click/drag collider follows the animated body (lying on a window, dancing...), so the avatar
        // can always be clicked where it is drawn.
        void UpdateBodyCollider()
        {
            if (body == null || !body.enabled || model == null) return;
            if (!TryBodyBounds(out var b)) return;
            body.center = transform.InverseTransformPoint(b.center);
            var s = transform.InverseTransformVector(b.size);
            body.size = new Vector3(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Max(0.4f, Mathf.Abs(s.z)));
        }

        // ================================================================== drag sounds (from Mate Engine)

        void PlayDragSound() => PlayAvatarSound(DragClip, Sfx.Pick);
        void PlayPlaceSound() => PlayAvatarSound(PlaceClip, Sfx.Drop);

        static AudioClip DragClip { get { LoadSounds(); return dragClip; } }
        static AudioClip PlaceClip { get { LoadSounds(); return placeClip; } }

        static void LoadSounds()
        {
            if (soundsLoaded) return;
            soundsLoaded = true;
            dragClip = Resources.Load<AudioClip>("MateEngineSounds/Drag_v2");
            placeClip = Resources.Load<AudioClip>("MateEngineSounds/Place_v2");
        }

        // Like Mate Engine: a random pitch from 40% lower to 20% higher each time. Follows the Esc menu's
        // sound switch and volume; falls back to the built-in tone if the clip is missing.
        void PlayAvatarSound(AudioClip clip, Sfx fallback, bool randomPitch = true)
        {
            if (!SoundFX.Enabled) return;
            if (clip == null) { SoundFX.Play(fallback); return; }
            if (avatarAudio == null)
            {
                avatarAudio = gameObject.AddComponent<AudioSource>();
                avatarAudio.playOnAwake = false;
                avatarAudio.spatialBlend = 0f;
            }
            avatarAudio.pitch = randomPitch ? UnityEngine.Random.Range(0.6f, 1.2f) : 1f;
            avatarAudio.PlayOneShot(clip, 0.5f * SoundFX.Volume);
        }

        // The body's box for collision: built from the joints (this frame's pose) with a limb's thickness
        // around each, and a head-sized sphere around the head. Unity's own bounds for skinned meshes are
        // boxes around every bone and come out far too big (a lying body measured over 3 units deep).
        static readonly HumanBodyBones[] BoundsBones =
        {
            HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest, HumanBodyBones.Neck,
            HumanBodyBones.LeftShoulder, HumanBodyBones.RightShoulder,
            HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.RightLowerArm,
            HumanBodyBones.LeftHand, HumanBodyBones.RightHand, HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg,
            HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot,
            HumanBodyBones.LeftToes, HumanBodyBones.RightToes,
        };

        /// <summary>World box around her body as it's posed right now (bones and head), for AvatarPeek.</summary>
        public bool GetBodyBounds(out Bounds b) => TryBodyBounds(out b);

        /// <summary>How far left and right she may normally stand (the screen's edges, less a margin).</summary>
        public static float ScreenMinX => MinX;
        public static float ScreenMaxX => MaxX;

        bool TryBodyBounds(out Bounds b)
        {
            b = default;
            var rig = vrm != null ? vrm.Runtime?.ControlRig : null;
            if (rig == null) return TryRendererBounds(out b);
            float limb = TargetHeight * 0.04f * ChibiBody; // about a leg's radius
            bool any = false;
            foreach (var bone in BoundsBones)
            {
                var t = PosBone(rig, bone);
                if (t == null) continue;
                var cube = new Bounds(t.position, Vector3.one * (2f * limb));
                if (!any) { b = cube; any = true; } else b.Encapsulate(cube);
            }
            var head = PosBone(rig, HumanBodyBones.Head);
            if (head != null)
            {
                float hs = ChibiHeadSize;
                float r = TargetHeight * 0.11f * hs;       // anime heads are big (bigger in chibi mode)
                var centre = head.position + head.rotation * Vector3.up * (TargetHeight * 0.07f * hs);
                var sphere = new Bounds(centre, Vector3.one * (2f * r));
                if (!any) { b = sphere; any = true; } else b.Encapsulate(sphere);
            }
            return any || TryRendererBounds(out b);
        }

        bool TryRendererBounds(out Bounds b)
        {
            b = default;
            if (renderers == null) return false;
            bool any = false;
            foreach (var r in renderers)
            {
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
            }
            return any;
        }

        // Height of the lowest sole (animated control rig), or false if the feet aren't known.
        bool TryGetSoleY(out float sole)
        {
            sole = 0f;
            var rig = vrm != null ? vrm.Runtime?.ControlRig : null;
            var lf = PosBone(rig, HumanBodyBones.LeftFoot);
            var rf = PosBone(rig, HumanBodyBones.RightFoot);
            if (lf == null || rf == null) return false;
            sole = Mathf.Min(lf.position.y, rf.position.y) - soleOffset;
            return true;
        }

        // Keeps the avatar from cutting into the wallpaper or an open window: its depth (this object's z)
        // is pulled toward the viewer until the back of its body (rendered bounds, which follow the
        // animation) is in front of the wallpaper and of every window it overlaps on screen. When nothing
        // is in the way it eases back to its normal depth.
        void ResolveDepth()
        {
            if (model == null || !TryBodyBounds(out var b)) return;
            if (wallSide == Floor) return;                 // out on the floor: nothing behind her
            if (wallSide != 0) { ResolveWallDepth(b); return; }

            var p = transform.position;
            float back = b.max.z - p.z;                      // how far the body reaches behind this object
            float home = surface != null ? surface.transform.position.z : DefaultPosition.z; // on a window: its depth
            float target = Mathf.Min(home, WallpaperFrontZ - DepthMargin - back);

            var browser = FileBrowser.Instance;
            if (browser != null)
            {
                var list = browser.Windows;
                for (int i = 0; i < list.Count; i++)
                {
                    var w = list[i];
                    if (w == null || w == surface || !w.isActiveAndEnabled || !w.IsShown) continue;
                    var wt = w.transform;
                    var s = wt.lossyScale;
                    float halfW = w.Width * 0.5f * s.x + 0.1f, halfH = w.Height * 0.5f * s.y + 0.1f;
                    var c = wt.position;
                    bool overlaps = b.max.x > c.x - halfW && b.min.x < c.x + halfW &&
                                    b.max.y > c.y - halfH && b.min.y < c.y + halfH;
                    if (!overlaps) continue;
                    float windowFront = c.z - WindowFrontDepth * s.z;
                    target = Mathf.Min(target, windowFront - DepthMargin - back);
                }
            }

            // Out of the way at once (no visible clipping); back to the normal depth gently.
            float k = target < p.z ? (surface != null ? 1f - Mathf.Exp(-10f * Time.deltaTime) : 1f)
                                   : 1f - Mathf.Exp(-4f * Time.deltaTime);
            p.z = Mathf.Lerp(p.z, target, k);
            transform.position = p;
        }

        // ================================================================== random animations

        enum Gesture { None, Wave, Stretch, LookAround, Bow, Spin, Dance, Cheer, Nod }

        Gesture gesture, lastGesture;
        float gestureT, nextGestureAt = float.PositiveInfinity;

        /// <summary>Name of the random animation playing, or null.</summary>
        public string CurrentAnimation => gesture == Gesture.None ? null : gesture.ToString();

        static float GestureLength(Gesture g)
        {
            switch (g)
            {
                case Gesture.Wave: return 2.8f;
                case Gesture.Stretch: return 3.2f;
                case Gesture.LookAround: return 3.6f;
                case Gesture.Bow: return 2.4f;
                case Gesture.Spin: return 1.3f;
                case Gesture.Dance: return 4.4f;
                case Gesture.Cheer: return 1.9f;
                case Gesture.Nod: return 1.6f;
                default: return 0f;
            }
        }

        void ScheduleNextGesture()
        {
            float min = Mathf.Max(1f, minAnimationInterval);
            float max = Mathf.Max(min, maxAnimationInterval);
            nextGestureAt = Time.time + UnityEngine.Random.Range(min, max);
        }

        /// <summary>Plays one of the random animations now (a different one from last time).</summary>
        [ContextMenu("Play random animation")]
        public void PlayRandomAnimation()
        {
            if (vrm == null || AnimatorDriven) return; // the Mate Engine Animator has its own idles
            var g = lastGesture;
            while (g == lastGesture) g = (Gesture)UnityEngine.Random.Range(1, 9);
            gesture = lastGesture = g;
            gestureT = 0f;
            Debug.Log("[Avatar] Animation: " + g);
            nextGestureAt = float.PositiveInfinity;
        }

        void StopGesture()
        {
            if (gesture == Gesture.None) return;
            gesture = Gesture.None;
            ScheduleNextGesture();
        }

        // Blends a bone toward the animation's rotation (model axes) by w.
        void Blend(HumanBodyBones bone, Quaternion target, float w)
        {
            pose[bone] = Quaternion.Slerp(pose.TryGetValue(bone, out var q) ? q : Quaternion.identity, target, w);
        }

        // gt: seconds into the animation; u: 0..1 through it; w: blend weight (eases in and out).
        void PoseGesture(float gt, float u, float w, ref float lift, ref float spin, ref float happy)
        {
            const float Tau = Mathf.PI * 2f;
            switch (gesture)
            {
                case Gesture.Wave: // right hand up, waving
                {
                    float wag = Mathf.Sin(gt * Tau * 2.2f);
                    Blend(HumanBodyBones.RightUpperArm, Quaternion.Euler(0f, -20f, 30f), w);  // out to the side, a little up
                    Blend(HumanBodyBones.RightLowerArm, Quaternion.Euler(0f, 0f, 50f + wag * 25f), w); // forearm up, waving
                    Blend(HumanBodyBones.RightHand, Quaternion.Euler(0f, 0f, wag * 10f), w);
                    Blend(HumanBodyBones.Head, Quaternion.Euler(0f, 10f, -7f), w);
                    happy = 1f;
                    break;
                }
                case Gesture.Stretch: // both arms up, leaning back, on tiptoe
                    Blend(HumanBodyBones.LeftUpperArm, Quaternion.Euler(0f, 0f, -155f), w);
                    Blend(HumanBodyBones.RightUpperArm, Quaternion.Euler(0f, 0f, 155f), w);
                    Blend(HumanBodyBones.LeftLowerArm, Quaternion.identity, w);
                    Blend(HumanBodyBones.RightLowerArm, Quaternion.identity, w);
                    Blend(HumanBodyBones.Spine, Quaternion.Euler(-7f, 0f, 0f), w);
                    Blend(HumanBodyBones.Chest, Quaternion.Euler(-6f, 0f, 0f), w);
                    Blend(HumanBodyBones.Head, Quaternion.Euler(-12f, 0f, 0f), w);
                    lift += 0.06f * w;
                    happy = 0.5f;
                    break;
                case Gesture.LookAround: // head turns left, then right
                {
                    float yaw = Mathf.Sin(u * Tau) * 38f;
                    Blend(HumanBodyBones.Chest, Quaternion.Euler(0f, yaw * 0.15f, 0f), w);
                    Blend(HumanBodyBones.Neck, Quaternion.Euler(0f, yaw * 0.4f, 0f), w);
                    Blend(HumanBodyBones.Head, Quaternion.Euler(-3f, yaw * 0.6f, 0f), w);
                    break;
                }
                case Gesture.Bow: // hands together in front, bow
                    Blend(HumanBodyBones.Spine, Quaternion.Euler(18f, 0f, 0f), w);
                    Blend(HumanBodyBones.Chest, Quaternion.Euler(14f, 0f, 0f), w);
                    Blend(HumanBodyBones.Neck, Quaternion.Euler(6f, 0f, 0f), w);
                    Blend(HumanBodyBones.Head, Quaternion.Euler(10f, 0f, 0f), w);
                    Blend(HumanBodyBones.LeftUpperArm, Quaternion.Euler(0f, 22f, 72f), w);
                    Blend(HumanBodyBones.RightUpperArm, Quaternion.Euler(0f, -22f, -72f), w);
                    Blend(HumanBodyBones.LeftLowerArm, Quaternion.Euler(0f, 40f, 0f), w);
                    Blend(HumanBodyBones.RightLowerArm, Quaternion.Euler(0f, -40f, 0f), w);
                    break;
                case Gesture.Spin: // a hop with a full turn, arms out
                    spin = 360f * Mathf.SmoothStep(0f, 1f, u);
                    lift += Mathf.Sin(u * Mathf.PI) * 0.35f;
                    Blend(HumanBodyBones.LeftUpperArm, Quaternion.Euler(0f, 0f, 35f), w);
                    Blend(HumanBodyBones.RightUpperArm, Quaternion.Euler(0f, 0f, -35f), w);
                    happy = 1f;
                    break;
                case Gesture.Dance: // bouncing, swaying, arms pumping
                {
                    float beat = gt * Tau * 1.6f;
                    float s = Mathf.Sin(beat);
                    Blend(HumanBodyBones.Spine, Quaternion.Euler(0f, 0f, s * 8f), w);
                    Blend(HumanBodyBones.Chest, Quaternion.Euler(0f, 0f, s * 5f), w);
                    Blend(HumanBodyBones.Head, Quaternion.Euler(0f, 0f, -s * 9f), w);
                    Blend(HumanBodyBones.LeftUpperArm, Quaternion.Euler(0f, 20f + s * 25f, 70f), w);
                    Blend(HumanBodyBones.RightUpperArm, Quaternion.Euler(0f, -20f + s * 25f, -70f), w);
                    Blend(HumanBodyBones.LeftLowerArm, Quaternion.Euler(0f, 75f, 0f), w);
                    Blend(HumanBodyBones.RightLowerArm, Quaternion.Euler(0f, -75f, 0f), w);
                    lift += Mathf.Abs(s) * 0.12f * w;
                    spin = Mathf.Sin(beat * 0.5f) * 12f * w;
                    happy = 1f;
                    break;
                }
                case Gesture.Cheer: // arms up, two little jumps
                    Blend(HumanBodyBones.LeftUpperArm, Quaternion.Euler(0f, 10f, -140f), w);
                    Blend(HumanBodyBones.RightUpperArm, Quaternion.Euler(0f, -10f, 140f), w);
                    Blend(HumanBodyBones.LeftLowerArm, Quaternion.Euler(0f, 0f, -15f), w);
                    Blend(HumanBodyBones.RightLowerArm, Quaternion.Euler(0f, 0f, 15f), w);
                    lift += Mathf.Abs(Mathf.Sin(u * Tau)) * 0.4f;
                    happy = 1f;
                    break;
                case Gesture.Nod: // two nods with a smile
                    Blend(HumanBodyBones.Head, Quaternion.Euler(4f + Mathf.Sin(u * Tau * 2f) * 12f, 0f, 0f), w);
                    happy = 0.7f;
                    break;
            }
        }

        // ================================================================== dragging and clicking (DesktopInteraction)

        public void BeginDrag(Ray ray)
        {
            // Where she was grabbed, on the surface she stands on, so she doesn't jump to the pointer.
            var grabPlane = new Plane(transform.forward, transform.position);
            dragOffAlong = dragOffUp = 0f;
            if (grabPlane.Raycast(ray, out float d))
            {
                var hit = ray.GetPoint(d);
                dragOffAlong = Along(transform.position) - Along(hit);
                dragOffUp = transform.position.y - hit.y;
            }
            pressScreen = DesktopInput.MousePosition;
            dragging = false;
            falling = false;
        }

        public void Drag(Ray ray)
        {
            if (!PickDragTarget(ray, out int side, out float along, out float up, out float floorZ)) return;
            if (!dragging && (DesktopInput.MousePosition - pressScreen).sqrMagnitude < 36f) return;
            if (!dragging)
            {
                dragging = true;
                StopGesture();
                LeaveSurface();
                if (animController != null) { animController.StandUp(); animController.StopWalking(); }
                walkUntil = 0f; walkFollow = false; sitUntil = -1f;
                PlayDragSound();
                dragVel = Vector2.zero;
                lastDragTime = 0f;
            }
            AlongRange(side, out float lo, out float hi);
            along = Mathf.Clamp(along + dragOffAlong, lo, hi);
            if (side == Floor) up = FloorY() + FloorHold;   // over the floor she dangles just above it
            else up = Mathf.Clamp(up + dragOffUp, MinY, MaxY);
            if (side != wallSide)
            {
                // Onto another surface (a wall, the floor, back onto the desktop): move there at once, turned
                // to face the room.
                SetSide(side, along, up, floorZ);
                dragVel = Vector2.zero;
                lastDragTime = 0f;
                return;
            }
            var p = WithAlong(new Vector3(transform.position.x, up, side == Floor ? floorZ : transform.position.z), along);
            // How fast the mouse moves her (smoothed, along the surface and up), for a throw when she's let go.
            float now = Time.unscaledTime;
            var flat = new Vector3(along, up, 0f);
            if (lastDragTime > 0f && now - lastDragTime > 1e-4f)
                dragVel = Vector2.Lerp(dragVel, (Vector2)(flat - lastDragPoint) / (now - lastDragTime), 0.35f);
            lastDragPoint = flat;
            lastDragTime = now;
            transform.position = Vector3.Lerp(transform.position, p, 1f - Mathf.Exp(-20f * Time.unscaledDeltaTime));
        }

        public void EndDrag()
        {
            if (dragging)
            {
                // Let go: drop back onto the taskbar (the sound plays on landing). Flung: she flies.
                bool thrown = enableThrowing && dragVel.magnitude > throwMinSpeed && Time.unscaledTime - lastDragTime < 0.12f;
                flyVel = thrown ? Vector2.ClampMagnitude(dragVel * throwStrength, throwMaxSpeed) : Vector2.zero;
                landBounces = 0;
                bool onGround = transform.position.y <= GroundY + 0.01f;
                if (thrown && onGround && flyVel.y <= 0f) flyVel.y = Mathf.Abs(flyVel.x) * 0.3f + 2f; // a sideways fling along the taskbar: a hop
                falling = thrown || !onGround;
                if (!falling) { PlayPlaceSound(); MaybeSitAfterDrop(); }
                DesktopSettings.AvatarY = TaskbarTop;
                SavePlace();
            }
            else if (vrm != null)
            {
                // A click on the lower belly plays Mate Engine's shy reaction (the head pat is by rubbing:
                // see UpdateHeadPat).
                var region = TouchRegionAt(DesktopInput.MousePosition);
                if (animController != null && region == TouchRegion.Intimate && animController.IntimeReaction(shySeconds))
                {
                    EndHeadPat();
                    shyUntil = Time.time + shySeconds;
                    PlayTouchVoice(head: false);
                    dragging = false;
                    return;
                }

                // Any other click: wake up if lying down, hop and smile.
                if (animController != null && animController.IsLying) animController.StandUp();
                SoundFX.Play(Sfx.Bounce);
                hopT = 0f;
                happyT = 0f;
            }
            // Caught in mid-air (falling or thrown) and let go again without dragging: keep falling.
            if (!dragging && surface == null && transform.position.y > GroundY + 0.01f && !falling)
            {
                falling = true;
                flyVel = Vector2.zero;
                landBounces = 0;
            }
            dragging = false;
        }

        // ------------------------------------------------------------------ touch regions

        enum TouchRegion { None, Head, Intimate }

        // Mate Engine's regions (PetVoiceReactionHandler in its main scene): a circle around a point on a bone,
        // its radius scaled by the bone's world scale and measured on screen.
        //   Head:          Head bone, 0.1 up (bone space),    radius 0.12
        //   Intimate Down: Spine bone, 0.1 down (bone space), radius 0.06
        static readonly (TouchRegion region, HumanBodyBones bone, Vector3 offset, float radius)[] TouchRegions =
        {
            (TouchRegion.Head, HumanBodyBones.Head, new Vector3(0f, 0.1f, 0f), 0.12f),
            (TouchRegion.Intimate, HumanBodyBones.Spine, new Vector3(0f, -0.1f, 0f), 0.06f),
        };

        bool TryTouchCircle(int i, Camera cam, out Vector3 world, out float worldRadius)
        {
            world = default; worldRadius = 0f;
            // The model's own bone (as Mate Engine uses the avatar's Animator bones).
            if (vrm == null || !vrm.TryGetBoneTransform(TouchRegions[i].bone, out var bone) || bone == null) return false;
            world = bone.position + bone.TransformVector(TouchRegions[i].offset);
            worldRadius = TouchRegions[i].radius * bone.lossyScale.magnitude;
            if (TouchRegions[i].region == TouchRegion.Head) worldRadius *= Mathf.Max(0.1f, headTouchSize);
            return true;
        }

        // The region's circle on screen (pixels), as Mate Engine measures it.
        bool TryScreenCircle(int i, Camera cam, out Vector2 center, out float radius)
        {
            center = default; radius = 0f;
            if (cam == null || !TryTouchCircle(i, cam, out var world, out float r)) return false;
            Vector3 s = cam.WorldToScreenPoint(world);
            if (s.z <= 0f) return false;
            Vector3 e = cam.WorldToScreenPoint(world + cam.transform.right * r);
            center = s;
            radius = ((Vector2)e - center).magnitude;
            return radius > 0f;
        }

        // Head pat, as Mate Engine's PetVoiceReactionHandler does it for its "Head" and "Head While Sit"
        // regions (pat mode): with the pointer over the head, rub in circles or wiggle back and forth. It can
        // start only in the Idle state ("Head") or the WindowSit state ("Head While Sit"), for a female avatar,
        // with no menu open and nothing in front of the avatar. Then Headpat turns on (Idle: the PET_LAUGHING
        // head pat; WindowSit: Mate Engine only changes the face, here a smile), a voice line and a sparkle
        // sound play and a burst of hearts appears at the head. It stays on until the pointer leaves the head.
        void UpdateHeadPat()
        {
            if (animController == null || !AnimatorDriven) { EndHeadPat(); return; }
            bool genderAllowed = !animController.IsMale;          // both regions are for female avatars
            Vector2 mouse = DesktopInput.MousePosition;
            bool hovering = false;
            Vector2 center = default;
            if (TryScreenCircle(0, Camera.main, out center, out float r))
            {
                // On the head; once rubbing has begun (or the pat is on), a little outside still counts, so a
                // wiggle over a small head (or one that moves while idling) doesn't keep resetting.
                float reach = (patHasLast || patActive) ? r * Mathf.Max(1f, patStrayMargin) : r;
                hovering = (mouse - center).sqrMagnitude <= reach * reach;
            }
            patScreenRadius = r;
            // (The covered check casts a ray, so only while the pointer is on the head.)
            bool blocked = AvatarRadialMenu.IsOpen || PauseMenu.IsOpen || (hovering && PointerCovered());

            bool idle = animController.InState("Idle");
            bool windowSit = animController.InState("WindowSit");
            if (logHeadPat) LogHeadPat(mouse, center, r, hovering, idle, windowSit, genderAllowed);
            if (hovering && !patActive && (idle || windowSit) && !blocked && genderAllowed)
            {
                if (ProcessPat(center, mouse))
                {
                    if (logHeadPat) Debug.Log("[HeadPat] Head pat started" + (windowSit ? " (lying on a window: smile only)" : "") + ".");
                    patActive = true;
                    animController.HoldHeadPat();                // Mate Engine sets Headpat in both regions
                    shyUntil = -1f;
                    patSmileOn = true;
                    PlayTouchVoice(head: true);
                    SpawnHeadPatParticles();
                }
            }
            else if (patActive && (!hovering || blocked || !genderAllowed || !animController.HeadPatting))
            {
                EndHeadPat();
            }

            if (!hovering || blocked)
            {
                if (logHeadPat && patHasLast && (patCircleAccum > 0f || patWiggleAccum > 0f))
                    Debug.Log($"[HeadPat] Count reset: {(blocked ? "blocked (menu or covered)" : "pointer left the head")} (had {patCircleAccum:F0}deg, {patWiggleAccum:F0}px, {patWiggleChanges} turns).");
                ResetPat();
            }
        }

        // Diagnostics: twice a second while the pointer is within twice the head circle, why a pat can or
        // can't start (written to the Console / Player.log).
        void LogHeadPat(Vector2 mouse, Vector2 center, float radius, bool hovering, bool idle, bool windowSit, bool genderAllowed)
        {
            if (Time.unscaledTime < nextPatLog) return;
            var cam = Camera.main;
            if (cam == null || radius <= 0f)
            {
                nextPatLog = Time.unscaledTime + 5f;
                Debug.Log("[HeadPat] No head circle: " + (cam == null ? "no camera tagged MainCamera" : "head bone not found"));
                return;
            }
            float dist = (mouse - center).magnitude;
            if (dist > radius * 2f) return;
            nextPatLog = Time.unscaledTime + 0.5f;
            string covered = "no";
            if (TryTouchCircle(0, cam, out var head, out _))
            {
                var ray = cam.ScreenPointToRay(mouse);
                float headDistance = Vector3.Dot(head - ray.origin, ray.direction);
                int n = Physics.RaycastNonAlloc(ray, rayHits, headDistance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < n; i++)
                    if (!rayHits[i].collider.transform.IsChildOf(transform)) { covered = rayHits[i].collider.name; break; }
            }
            Debug.Log($"[HeadPat] pointer {mouse.x:F0},{mouse.y:F0} | head circle centre {center.x:F0},{center.y:F0} radius {radius:F0}px " +
                      $"distance {dist:F0}px ({(hovering ? "on the head" : "outside")}) | state Idle={idle} WindowSit={windowSit} " +
                      $"female={genderAllowed} | menu={AvatarRadialMenu.IsOpen} esc={PauseMenu.IsOpen} covered by={covered} | " +
                      $"active={patActive} circled={patCircleAccum:F0}/{patCircleDegrees:F0}deg wiggled={patWiggleAccum:F0}/{(scalePatToHead ? Mathf.Min(patWiggleDistance, radius * 2.5f) : patWiggleDistance):F0}px " +
                      $"turns={patWiggleChanges}/{patWiggleDirectionChanges} | screen {Screen.width}x{Screen.height} cam {cam.pixelWidth}x{cam.pixelHeight}");
        }

        // Sleeping, like Mate Engine's AvatarSleepController (fall asleep after standing idle a while; dragging
        // wakes her), with a chance at each check that is much higher at night, and a nap length.
        void UpdateSleep()
        {
            if (!enableSleep || animController == null || !AnimatorDriven) { idleOnTaskbar = 0f; return; }

            if (animController.IsAsleep)
            {
                idleOnTaskbar = 0f;
                if (sleepUntil > 0f && Time.time >= sleepUntil)
                {
                    sleepUntil = -1f;
                    animController.StandUp();
                }
                return;
            }
            sleepUntil = -1f;

            bool idleOnBar = surface == null && !IsHeld && !Lying && animController.InState("Idle")
                             && !animController.ReactionPlaying && !AvatarRadialMenu.IsOpen && !PauseMenu.IsOpen;
            if (!idleOnBar) { idleOnTaskbar = 0f; return; }

            idleOnTaskbar += Time.deltaTime;
            if (idleOnTaskbar < Mathf.Max(5f, sleepCheckSeconds)) return;
            idleOnTaskbar = 0f;

            bool night = IsNight(DateTime.Now.Hour);
            if (UnityEngine.Random.value >= (night ? nightSleepChance : daySleepChance)) return;

            var minutes = night ? nightSleepMinutes : daySleepMinutes;
            float m = UnityEngine.Random.Range(Mathf.Max(0.1f, minutes.x), Mathf.Max(minutes.x, minutes.y));
            sleepUntil = Time.time + m * 60f;
            animController.LieDown(sleep: true);
            Debug.Log($"[Avatar] Fell asleep ({(night ? "night" : "day")}) for {m:F1} min.");
        }

        bool IsNight(int hour)
        {
            if (nightStartHour == nightEndHour) return false;
            return nightStartHour < nightEndHour ? hour >= nightStartHour && hour < nightEndHour
                                                 : hour >= nightStartHour || hour < nightEndHour;
        }

        void EndHeadPat()
        {
            if (!patActive) return;
            patActive = false;
            patSmileOn = false;
            if (animController != null) animController.StopHeadPat();
        }

        // Mate Engine's "blockWhenCovered": no head pat when something else is under the pointer in front of
        // the head (here: another object's collider between the camera and the head).
        bool PointerCovered()
        {
            var cam = Camera.main;
            if (cam == null || !TryTouchCircle(0, cam, out var head, out _)) return false;
            var ray = cam.ScreenPointToRay(DesktopInput.MousePosition);
            float headDistance = Vector3.Dot(head - ray.origin, ray.direction);
            int n = Physics.RaycastNonAlloc(ray, rayHits, headDistance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
                if (!rayHits[i].collider.transform.IsChildOf(transform)) return true;
            return false;
        }
        readonly RaycastHit[] rayHits = new RaycastHit[16];

        // Mate Engine's hover object for the head regions: its "Particle Group" (hearts, flares and a shine,
        // from CooGee's HeartParticle gimmick), 4 copies on the head bone, each shown for 5 seconds.
        const int HeadPatParticleCopies = 4;
        const float HeadPatParticleSeconds = 5f;
        static GameObject headPatParticlePrefab;
        static bool headPatParticleLoaded;
        readonly List<GameObject> headPatParticles = new List<GameObject>();
        readonly List<float> headPatParticleUntil = new List<float>();

        void SpawnHeadPatParticles()
        {
            if (!headPatParticleLoaded)
            {
                headPatParticleLoaded = true;
                headPatParticlePrefab = Resources.Load<GameObject>("MateEngineHeadPatParticles");
            }
            if (headPatParticlePrefab == null || vrm == null || !vrm.TryGetBoneTransform(HumanBodyBones.Head, out var head)) return;

            headPatParticles.RemoveAll(g => g == null);
            if (headPatParticles.Count == 0 || headPatParticles[0].transform.parent != head)
            {
                foreach (var g in headPatParticles) Destroy(g);
                headPatParticles.Clear();
                headPatParticleUntil.Clear();
                for (int k = 0; k < HeadPatParticleCopies; k++)
                {
                    var clone = Instantiate(headPatParticlePrefab, head, false);
                    clone.transform.localPosition = Vector3.zero;
                    clone.SetActive(false);
                    headPatParticles.Add(clone);
                    headPatParticleUntil.Add(-1f);
                }
            }

            // An unused copy, or else the one that would end first (as Mate Engine picks).
            int pick = -1;
            for (int k = 0; k < headPatParticles.Count; k++)
                if (!headPatParticles[k].activeSelf) { pick = k; break; }
            if (pick < 0)
            {
                float oldest = float.MaxValue;
                for (int k = 0; k < headPatParticles.Count; k++)
                    if (headPatParticleUntil[k] < oldest) { oldest = headPatParticleUntil[k]; pick = k; }
            }
            if (pick < 0) return;
            headPatParticles[pick].SetActive(false);
            headPatParticles[pick].SetActive(true);
            headPatParticleUntil[pick] = Time.time + HeadPatParticleSeconds;
        }

        void UpdateHeadPatParticles()
        {
            for (int k = 0; k < headPatParticles.Count; k++)
            {
                var g = headPatParticles[k];
                if (g != null && g.activeSelf && Time.time >= headPatParticleUntil[k])
                {
                    g.SetActive(false);
                    headPatParticleUntil[k] = -1f;
                }
            }
        }

        // Mate Engine's pat detection (PetVoiceReactionHandler.ProcessPat): true once the pointer has circled
        // the head patCircleDegrees, or wiggled patWiggleDistance pixels with patWiggleDirectionChanges turns.
        bool ProcessPat(Vector2 center, Vector2 mouse)
        {
            float now = Time.time;
            if (now >= patExpireAt)
            {
                if (logHeadPat && patHasLast && (patCircleAccum > 0f || patWiggleAccum > 0f))
                    Debug.Log($"[HeadPat] Count reset: paused longer than {patResetTime:F1}s (had {patCircleAccum:F0}deg, {patWiggleAccum:F0}px, {patWiggleChanges} turns).");
                ResetPat();
            }
            if (!patHasLast)
            {
                patHasLast = true;
                patLastPos = mouse;
                patLastMove = Vector2.zero;
                patLastAngle = Mathf.Atan2(mouse.y - center.y, mouse.x - center.x) * Mathf.Rad2Deg;
                patExpireAt = now + Mathf.Max(0.1f, patResetTime);
                return false;
            }

            Vector2 delta = mouse - patLastPos;
            float minRadius = PatMinRadius, minMove = PatMinMove, wiggleNeeded = patWiggleDistance;
            if (scalePatToHead && patScreenRadius > 0f)
            {
                minRadius = Mathf.Min(PatMinRadius, patScreenRadius * 0.3f);
                minMove = Mathf.Min(PatMinMove, Mathf.Max(1.5f, patScreenRadius * 0.08f));
                wiggleNeeded = Mathf.Min(patWiggleDistance, patScreenRadius * 2.5f);
            }
            if (delta.sqrMagnitude >= minMove * minMove)
            {
                float ang = Mathf.Atan2(mouse.y - center.y, mouse.x - center.x) * Mathf.Rad2Deg;
                if ((patLastPos - center).magnitude >= minRadius || (mouse - center).magnitude >= minRadius)
                    patCircleAccum += Mathf.Abs(Mathf.DeltaAngle(patLastAngle, ang));
                if (patLastMove.sqrMagnitude > 0f && Vector2.Dot(delta.normalized, patLastMove.normalized) < -0.2f)
                    patWiggleChanges++;
                patWiggleAccum += delta.magnitude;
                patLastAngle = ang;
                patLastMove = delta;
                patLastPos = mouse;
                patExpireAt = now + Mathf.Max(0.1f, patResetTime);
            }

            bool circled = patCircleAccum >= patCircleDegrees;
            bool wiggled = patWiggleAccum >= wiggleNeeded && patWiggleChanges >= patWiggleDirectionChanges;
            if ((circled || wiggled) && patReadyAt < 0f)
                patReadyAt = now + Mathf.Max(0f, patExtraSeconds);   // enough rubbing: now keep going a moment
            if (patReadyAt >= 0f && now >= patReadyAt && now >= patCooldownUntil)
            {
                patCooldownUntil = now + PatCooldown;
                ResetPat();
                return true;
            }
            return false;
        }

        void ResetPat()
        {
            patHasLast = false;
            patLastPos = patLastMove = Vector2.zero;
            patLastAngle = patCircleAccum = patWiggleAccum = 0f;
            patWiggleChanges = 0;
            patReadyAt = -1f;
        }

        // Like Mate Engine: a random voice line (unless one is still playing); the head also gets a sparkle
        // sound on top. Mate Engine's volumes (0.25 voice, 0.1 sparkle) times voiceVolume and the Esc menu's.
        void PlayTouchVoice(bool head)
        {
            if (!SoundFX.Enabled) return;
            if (!voicesLoaded)
            {
                voicesLoaded = true;
                headVoices = Resources.LoadAll<AudioClip>("MateEngineVoices/TouchHead");
                shyVoices = Resources.LoadAll<AudioClip>("MateEngineVoices/TouchSensitive");
                sparkleClips = Resources.LoadAll<AudioClip>("MateEngineVoices/Sparkles");
            }
            var voices = head ? headVoices : shyVoices;
            if (voices == null || voices.Length == 0) { SoundFX.Play(Sfx.Pick); return; }
            if (voiceAudio == null) voiceAudio = NewAudioSource();
            if (!voiceAudio.isPlaying)
            {
                voiceAudio.clip = voices[UnityEngine.Random.Range(0, voices.Length)];
                voiceAudio.volume = Mathf.Clamp01(0.25f * voiceVolume * SoundFX.Volume);
                voiceAudio.Play();
            }
            if (head && sparkleClips != null && sparkleClips.Length > 0)
            {
                if (layeredAudio == null) layeredAudio = NewAudioSource();
                layeredAudio.PlayOneShot(sparkleClips[UnityEngine.Random.Range(0, sparkleClips.Length)],
                                         Mathf.Clamp01(0.1f * voiceVolume * SoundFX.Volume));
            }
        }

        AudioSource NewAudioSource()
        {
            var source = gameObject.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 0f;
            return source;
        }

        TouchRegion TouchRegionAt(Vector2 mouse)
        {
            var cam = Camera.main;
            if (cam == null) return TouchRegion.None;
            TouchRegion best = TouchRegion.None;
            float bestRatio = float.MaxValue;
            for (int i = 0; i < TouchRegions.Length; i++)
            {
                if (!TryTouchCircle(i, cam, out var world, out float r)) continue;
                Vector3 s = cam.WorldToScreenPoint(world);
                if (s.z <= 0f) continue;
                Vector3 e = cam.WorldToScreenPoint(world + cam.transform.right * r);
                float screenR = ((Vector2)e - (Vector2)s).magnitude;
                if (screenR <= 0f) continue;
                float ratio = (mouse - (Vector2)s).magnitude / screenR;
                if (ratio <= 1f && ratio < bestRatio) { bestRatio = ratio; best = TouchRegions[i].region; }
            }
            return best;
        }

        void OnDrawGizmosSelected()
        {
            if (!showTouchRegions || !Application.isPlaying) return;
            var cam = Camera.main;
            for (int i = 0; i < TouchRegions.Length; i++)
            {
                if (!TryTouchCircle(i, cam, out var world, out float r)) continue;
                Gizmos.color = TouchRegions[i].region == TouchRegion.Head ? new Color(0.3f, 0.8f, 1f, 0.35f) : new Color(1f, 0.4f, 0.6f, 0.35f);
                Gizmos.DrawSphere(world, r);
            }
        }

        // ================================================================== chibi mode

        // Where a bone really is: the control rig's bone normally; in chibi mode the model's own bone, since the
        // rig keeps the full-size proportions (UniVRM copies only its rotations, and the hips' position).
        Transform PosBone(Vrm10RuntimeControlRig rig, HumanBodyBones bone)
        {
            if (IsChibi && vrm != null && vrm.TryGetBoneTransform(bone, out var t) && t != null) return t;
            return rig?.GetBoneTransform(bone);
        }

        /// <summary>Right-click menu: switches chibi mode on or off (Mate Engine's ChibiToggle).</summary>
        public void MenuChibi()
        {
            if (!CanToggleChibi) return;
            SetChibi(!IsChibi);
        }

        // Like Mate Engine: the armature (the whole skeleton) shrinks, the head grows and the upper legs shrink,
        // the feet go back on the ground, a sound plays and a sparkle effect shows.
        void SetChibi(bool on)
        {
            if (on == IsChibi || !FindChibiBones()) return;
            // Limb lengths before switching (for the log): shoulder to hand, hip to ankle.
            float armL0 = LimbLength(HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftHand);
            float armR0 = LimbLength(HumanBodyBones.RightUpperArm, HumanBodyBones.RightHand);
            float legL0 = LimbLength(HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftFoot);
            float body0 = chibiArmature.lossyScale.y;
            SetChibiLegMeshes(on);   // before any scaling: it reads the leg bones' rest offsets

            chibiArmature.localScale = on ? Vector3.Scale(chibiArmatureBase, chibiArmatureScale) : chibiArmatureBase;
            chibiHead.localScale = on ? Vector3.Scale(chibiHeadBase, chibiHeadScale) : chibiHeadBase;
            if (chibiLeftLeg != null) chibiLeftLeg.localScale = on ? chibiLeftLegBase * chibiLegLength : chibiLeftLegBase;
            if (chibiRightLeg != null) chibiRightLeg.localScale = on ? chibiRightLegBase * chibiLegLength : chibiRightLegBase;
            if (chibiLeftArm != null) chibiLeftArm.localScale = on ? chibiLeftArmBase * chibiArmLength : chibiLeftArmBase;
            if (chibiRightArm != null) chibiRightArm.localScale = on ? chibiRightArmBase * chibiArmLength : chibiRightArmBase;
            if (chibiLeftFoot != null) chibiLeftFoot.localScale = on ? chibiLeftFootBase * chibiFootScale : chibiLeftFootBase;
            if (chibiRightFoot != null) chibiRightFoot.localScale = on ? chibiRightFootBase * chibiFootScale : chibiRightFootBase;
            IsChibi = on;

            // The feet sit under the armature and the upper legs, so the soles are that much nearer the ankles.
            soleOffset = soleOffsetFull * ChibiLegs * (on ? chibiFootScale : 1f);
            groundSnapUntil = Time.time + 1.2f;   // put the feet back on the ground firmly (Mate Engine: next frame)
            nextContactCheck = 0f;                // lying: measure the contact again right away
            RebuildSpringBones();

            LoadChibiAssets();
            PlayAvatarSound(on ? chibiEnterClip : chibiExitClip, on ? Sfx.Pick : Sfx.Drop, randomPitch: false);
            ShowChibiParticles();
            Debug.Log("[Avatar] Chibi mode " + (on ? "on" : "off") + (on ? $" ({chibiMeshes.Count} mesh(es) with reshaped legs and arms, {chibiThickVertices} vertices)." : "."));

            // Measured limb lengths, before -> after (world units), and the arm's change apart from the body's.
            float armL1 = LimbLength(HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftHand);
            float armR1 = LimbLength(HumanBodyBones.RightUpperArm, HumanBodyBones.RightHand);
            float legL1 = LimbLength(HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftFoot);
            float bodyRatio = body0 > 1e-6f ? chibiArmature.lossyScale.y / body0 : 1f;
            string Ratio(float a, float b) => a > 1e-6f ? (b / a).ToString("F2") : "?";
            string Own(float a, float b) => a > 1e-6f && bodyRatio > 1e-6f ? (b / a / bodyRatio).ToString("F2") : "?";
            Debug.Log($"[Avatar] Chibi limb lengths: left arm {armL0:F3} -> {armL1:F3} ({Ratio(armL0, armL1)}x; {Own(armL0, armL1)}x apart from the body's {bodyRatio:F2}x), " +
                      $"right arm {armR0:F3} -> {armR1:F3} ({Ratio(armR0, armR1)}x; {Own(armR0, armR1)}x apart from the body), " +
                      $"left leg {legL0:F3} -> {legL1:F3} ({Ratio(legL0, legL1)}x; {Own(legL0, legL1)}x apart from the body).");
        }

        // Length of a limb along its joints (e.g. shoulder, elbow, wrist), in world units.
        float LimbLength(HumanBodyBones top, HumanBodyBones end)
        {
            if (vrm == null || !vrm.TryGetBoneTransform(top, out var a) || a == null || !vrm.TryGetBoneTransform(end, out var b) || b == null) return 0f;
            float length = 0f;
            for (var t = b; t != null && t != a; t = t.parent)
            {
                if (t.parent == null) return 0f;
                length += Vector3.Distance(t.position, t.parent.position);
            }
            return length;
        }

        // The armature root (the top bone above the hips, under the model), the head and the upper legs.
        bool FindChibiBones()
        {
            if (vrm == null || model == null) return false;
            if (chibiArmature != null && chibiHead != null) return true;
            if (!vrm.TryGetBoneTransform(HumanBodyBones.Hips, out var hips) || hips == null) return false;
            if (!vrm.TryGetBoneTransform(HumanBodyBones.Head, out var head) || head == null) return false;
            var root = hips;
            while (root.parent != null && root.parent != model) root = root.parent;
            if (root.parent != model) return false;
            chibiArmature = root;
            chibiHead = head;
            vrm.TryGetBoneTransform(HumanBodyBones.LeftUpperLeg, out chibiLeftLeg);
            vrm.TryGetBoneTransform(HumanBodyBones.RightUpperLeg, out chibiRightLeg);
            vrm.TryGetBoneTransform(HumanBodyBones.LeftUpperArm, out chibiLeftArm);
            vrm.TryGetBoneTransform(HumanBodyBones.RightUpperArm, out chibiRightArm);
            chibiLeftArmBase = chibiLeftArm != null ? chibiLeftArm.localScale : Vector3.one;
            chibiRightArmBase = chibiRightArm != null ? chibiRightArm.localScale : Vector3.one;
            vrm.TryGetBoneTransform(HumanBodyBones.LeftFoot, out chibiLeftFoot);
            vrm.TryGetBoneTransform(HumanBodyBones.RightFoot, out chibiRightFoot);
            chibiLeftFootBase = chibiLeftFoot != null ? chibiLeftFoot.localScale : Vector3.one;
            chibiRightFootBase = chibiRightFoot != null ? chibiRightFoot.localScale : Vector3.one;
            chibiArmatureBase = chibiArmature.localScale;
            chibiHeadBase = chibiHead.localScale;
            chibiLeftLegBase = chibiLeftLeg != null ? chibiLeftLeg.localScale : Vector3.one;
            chibiRightLegBase = chibiRightLeg != null ? chibiRightLeg.localScale : Vector3.one;
            return true;
        }

        // Chunky chibi legs. Scaling the leg bones unevenly would need their axes to line up with the knee (they
        // don't in every model, and a bent knee would then stretch the shin), so the legs are scaled evenly to
        // chibiLegLength and the leg mesh is widened instead: every vertex skinned to an upper or lower leg is
        // pushed out from that leg's centre line (hip to knee, knee to ankle, in the mesh's bind pose) by
        // chibiLegWidth / chibiLegLength, in proportion to its weight on the leg, so it blends into the hips and
        // feet. Copies of the meshes are used; switching back restores the originals.
        static readonly (HumanBodyBones from, HumanBodyBones to, bool arm)[] LegSegments =
        {
            (HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, false), (HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, false),
            (HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, false), (HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, false),
            // The arms: shortened evenly by chibiArmLength, then widened back to their old thickness.
            (HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, true), (HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand, true),
            (HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, true), (HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand, true),
        };

        void SetChibiLegMeshes(bool on)
        {
            foreach (var e in chibiMeshes)
            {
                if (e.smr != null) e.smr.sharedMesh = e.original;
                if (e.thick != null) Destroy(e.thick);
            }
            chibiMeshes.Clear();
            chibiThickVertices = 0;
            if (!on || renderers == null || vrm == null) return;
            float legK = chibiLegWidth / Mathf.Max(0.05f, chibiLegLength);   // widening, on top of the even scale
            float armK = 1f / Mathf.Max(0.05f, chibiArmLength);
            if (Mathf.Abs(legK - 1f) < 0.01f && Mathf.Abs(armK - 1f) < 0.01f) return;

            foreach (var r in renderers)
            {
                if (!(r is SkinnedMeshRenderer smr) || smr.sharedMesh == null) continue;
                try
                {
                    var mesh = smr.sharedMesh;
                    var bones = smr.bones;
                    var bindposes = mesh.bindposes;
                    if (bones == null || bindposes == null || bindposes.Length != bones.Length) continue;

                    // Each leg bone's centre line in mesh space (bind pose).
                    var segments = new Dictionary<int, (Vector3 a, Vector3 b, float k)>();
                    foreach (var (from, to, arm) in LegSegments)
                    {
                        float k = arm ? armK : legK;
                        if (Mathf.Abs(k - 1f) < 0.01f) continue;
                        if (!vrm.TryGetBoneTransform(from, out var tf) || tf == null || !vrm.TryGetBoneTransform(to, out var tt) || tt == null) continue;
                        int i = Array.IndexOf(bones, tf);
                        if (i < 0) continue;
                        var boneToMesh = bindposes[i].inverse;
                        Vector3 a = boneToMesh.MultiplyPoint3x4(Vector3.zero);
                        int j = Array.IndexOf(bones, tt);
                        Vector3 b = j >= 0 ? bindposes[j].inverse.MultiplyPoint3x4(Vector3.zero)
                                           : boneToMesh.MultiplyPoint3x4(tt.parent == tf ? tt.localPosition : tf.InverseTransformPoint(tt.position));
                        if ((b - a).sqrMagnitude < 1e-8f) continue;
                        segments[i] = (a, b, k);
                    }
                    if (segments.Count == 0) continue;

                    var weights = mesh.boneWeights;
                    if (weights == null || weights.Length != mesh.vertexCount) continue;
                    var verts = mesh.vertices;
                    int moved = 0;
                    for (int v = 0; v < verts.Length; v++)
                    {
                        var w = weights[v];
                        var p = verts[v];
                        var d = Widen(segments, w.boneIndex0, w.weight0, p) + Widen(segments, w.boneIndex1, w.weight1, p)
                              + Widen(segments, w.boneIndex2, w.weight2, p) + Widen(segments, w.boneIndex3, w.weight3, p);
                        if (d.sqrMagnitude < 1e-12f) continue;
                        verts[v] = p + d;
                        moved++;
                    }
                    if (moved == 0) continue;
                    var thick = Instantiate(mesh);
                    thick.name = mesh.name + " (chibi legs)";
                    thick.vertices = verts;
                    thick.RecalculateBounds();
                    smr.sharedMesh = thick;
                    chibiMeshes.Add((smr, mesh, thick));
                    chibiThickVertices += moved;
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[Avatar] Couldn't thicken the legs of " + smr.name + ": " + e.Message);
                }
            }
        }

        // How far a vertex moves for one of its bone weights: away from the bone's centre line, times k - 1.
        static Vector3 Widen(Dictionary<int, (Vector3 a, Vector3 b, float k)> segments, int bone, float weight, Vector3 p)
        {
            if (weight <= 0f || !segments.TryGetValue(bone, out var s)) return Vector3.zero;
            float k = s.k;
            var ab = s.b - s.a;
            float t = Mathf.Clamp01(Vector3.Dot(p - s.a, ab) / ab.sqrMagnitude);
            var onLine = s.a + ab * t;
            return (p - onLine) * ((k - 1f) * weight);
        }

        // Every frame UniVRM puts the model's hips where the rig's hips are (a world position). The rig stays full
        // size, so in chibi mode the rig's hips are first brought toward the armature root by the armature's scale;
        // the shrunken skeleton then hangs from there. Runs after everything else that poses the rig this frame
        // (the Animator overwrites the rig's hips again next frame).
        void ApplyChibiHips()
        {
            if (vrm == null || vrm.Runtime == null) return;
            var rigHips = vrm.Runtime.ControlRig?.GetBoneTransform(HumanBodyBones.Hips);
            if (rigHips == null) return;
            // Without the Mate Engine Animator nothing rewrites the rig's hips each frame, so start from where
            // they rest; otherwise the scaling below would add up frame after frame.
            if (!AnimatorDriven)
            {
                if (!rigHipsRestSet) { rigHipsRest = rigHips.localPosition; rigHipsRestSet = true; }
                rigHips.localPosition = rigHipsRest;
            }
            if (!IsChibi || chibiArmature == null) return;
            var pivot = chibiArmature.position;
            var rot = chibiArmature.rotation;
            var local = Quaternion.Inverse(rot) * (rigHips.position - pivot);
            rigHips.position = pivot + rot * Vector3.Scale(local, chibiArmatureScale);
        }

        // UniVRM measures the spring bones (hair, clothes) in world units when it builds them: rebuild after a
        // change of scale, and have their stiffness and gravity follow the scale.
        void RebuildSpringBones()
        {
            var springs = vrm != null ? vrm.Runtime?.SpringBone : null;
            if (springs == null) return;
            try { springs.ReconstructSpringBone(); }
            catch (Exception e) { Debug.LogWarning("[Avatar] Couldn't rebuild the spring bones: " + e.Message); }
        }

        // The scale setting lives in UniVRM's combined spring-bone buffer, which is rebuilt (and reset) when a
        // model's springs are rebuilt, so it is set again every frame.
        void UpdateSpringScaling()
        {
            var springs = vrm != null ? vrm.Runtime?.SpringBone : null;
            if (springs == null || model == null) return;
            springs.SetModelLevel(model, new BlittableModelLevel(supportsScalingAtRuntime: true));
        }

        static void LoadChibiAssets()
        {
            if (chibiAssetsLoaded) return;
            chibiAssetsLoaded = true;
            chibiEnterClip = Resources.Load<AudioClip>("MateEngineSounds/Drag_01");   // Mate Engine's chibiEnterSounds
            chibiExitClip = Resources.Load<AudioClip>("MateEngineSounds/Place_01");   // and chibiExitSounds
            chibiParticlePrefab = Resources.Load<GameObject>("MateEngineChibiParticles");
        }

        // Mate Engine's "Chibi Particles" (its heart, flare and shine burst) at the avatar's feet for a few seconds.
        void ShowChibiParticles()
        {
            if (chibiParticlePrefab == null || model == null) return;
            if (chibiParticles == null)
            {
                chibiParticles = Instantiate(chibiParticlePrefab, transform, false);
                chibiParticles.SetActive(false);
            }
            // Sized with the avatar. Its hearts shoot toward
            // the camera; Mate Engine's camera is orthographic, so there they stay around the avatar. Here the
            // camera has perspective (and can orbit), so the effect is flattened in depth to look the same.
            var t = chibiParticles.transform;
            // At her head (the effect is flattened in depth, so it stays around her).
            var at = new Vector3(transform.position.x, transform.position.y + TargetHeight * 0.8f * ChibiBody, transform.position.z);
            if (vrm != null && vrm.TryGetBoneTransform(HumanBodyBones.Head, out var headBone) && headBone != null) at = headBone.position;
            if (TryBodyBounds(out var bb)) at.z = bb.min.z;
            t.position = at;
            t.rotation = Quaternion.Euler(0f, 180f, 0f);
            float k = Mathf.Abs(model.lossyScale.x) * Mathf.Max(0.1f, chibiParticleScale);
            t.localScale = new Vector3(k, k, k * 0.04f);
            chibiParticles.SetActive(false);
            chibiParticles.SetActive(true);
            chibiParticlesUntil = Time.time + Mathf.Max(0.5f, chibiParticleSeconds);
        }

        void UpdateChibi()
        {
            UpdateSpringScaling();
            if (chibiParticles != null && chibiParticles.activeSelf && Time.time >= chibiParticlesUntil)
                chibiParticles.SetActive(false);
        }

        // ================================================================== standing on the room's walls

        // Her place along a surface (see 'Along' at wallSide), and a position with that place set.
        float Along(Vector3 p) => wallSide == 0 || wallSide == Floor ? p.x : wallSide < 0 ? p.z : -p.z;
        Vector3 WithAlong(Vector3 p, float along)
        {
            if (wallSide == 0 || wallSide == Floor) p.x = along;
            else p.z = wallSide < 0 ? along : -along;
            return p;
        }

        // The height her feet stand at: the room's floor when she's on it, otherwise the taskbar.
        float GroundY => wallSide == Floor ? FloorY() : TaskbarTop;
        static float FloorY() => DesktopWalls.TryGetRoomHeights(out float y, out _) ? y : TaskbarTop;

        // The part of the floor she may stand on (x and z): clear of the walls' taskbars and the desktop.
        static bool FloorArea(out float x0, out float x1, out float z0, out float z1)
        {
            x0 = x1 = z0 = z1 = 0f;
            if (!DesktopWalls.TryGetRoom(out float l, out float r, out float face, out float front, out float strip)) return false;
            x0 = l + strip + 0.6f; x1 = r - strip - 0.6f;
            z0 = front + 0.8f; z1 = face - 1.0f;
            return x1 > x0 && z1 > z0;
        }

        // How far along a surface she may go: the desktop's ends, or a wall from near the room's open front
        // to a little short of the desktop (so she doesn't stand in the corner, inside the windows).
        void AlongRange(int side, out float lo, out float hi)
        {
            lo = MinX; hi = MaxX;
            if (side == Floor) { if (FloorArea(out float fx0, out float fx1, out _, out _)) { lo = fx0; hi = fx1; } return; }
            if (side == 0 || !DesktopWalls.TryGetRoom(out _, out _, out float face, out float front, out _)) return;
            float zNear = front + 0.8f, zFar = face - 1.2f;
            if (zFar < zNear) zFar = zNear;
            if (side < 0) { lo = zNear; hi = zFar; }
            else { lo = -zFar; hi = -zNear; }
        }

        // Her depth on a wall (world x): in front of the wall and its taskbar, like on the desktop.
        static float WallPlaneX(int side, float leftX, float rightX) =>
            side < 0 ? leftX + WallGap : rightX - WallGap;

        static Quaternion SideRotation(int side) =>
            side == 0 || side == Floor ? Quaternion.identity : Quaternion.Euler(0f, side < 0 ? -90f : 90f, 0f); // face into the room

        // Puts her on a surface at a place along it and a height, turned to face the room. On the floor,
        // floorZ is how far out into the room (world z).
        void SetSide(int side, float along, float up, float floorZ = 0f)
        {
            if (side != 0 && !DesktopWalls.TryGetRoom(out _, out _, out _, out _, out _)) side = 0;
            LeaveSurface();
            if (side != wallSide && animController != null && animController.IsLying) animController.StandUp();
            wallSide = side;
            transform.rotation = SideRotation(side);
            Vector3 p;
            if (side == 0) p = new Vector3(along, up, DefaultPosition.z);
            else if (side == Floor) p = new Vector3(along, up, floorZ);
            else
            {
                DesktopWalls.TryGetRoom(out float l, out float r, out _, out _, out _);
                p = new Vector3(WallPlaneX(side, l, r), up, side < 0 ? along : -along);
            }
            transform.position = p;
            nextContactCheck = 0f;
        }

        // Which surface the pointer is over while she's dragged, and where on it: the desktop, or (with the
        // room's walls on) the left or right wall, whichever the pointer's ray reaches first.
        bool PickDragTarget(Ray ray, out int side, out float along, out float up, out float floorZ)
        {
            side = 0; along = up = 0f;
            floorZ = transform.position.z;
            float deskZ = wallSide == 0 ? transform.position.z : DefaultPosition.z;
            bool room = DesktopWalls.TryGetRoom(out float leftX, out float rightX, out _, out float front, out _);
            float best = float.PositiveInfinity;
            bool found = false;

            if (new Plane(Vector3.back, new Vector3(0f, 0f, deskZ)).Raycast(ray, out float dd))
            {
                var q = ray.GetPoint(dd);
                if (!room || (q.x >= leftX && q.x <= rightX)) { best = dd; side = 0; along = q.x; up = q.y; found = true; }
            }
            if (!room) return found;
            for (int s = -1; s <= 1; s += 2)
            {
                float x = WallPlaneX(s, leftX, rightX);
                if (!new Plane(Vector3.right, new Vector3(x, 0f, 0f)).Raycast(ray, out float d) || d >= best) continue;
                var q = ray.GetPoint(d);
                if (q.z > deskZ || q.z < front) continue;    // past the desktop, or outside the room's open front
                best = d; side = s; along = s < 0 ? q.z : -q.z; up = q.y; found = true;
            }
            // The floor: anywhere on it (her feet go where the pointer is).
            if (FloorArea(out float fx0, out float fx1, out float fz0, out float fz1)
                && new Plane(Vector3.up, new Vector3(0f, FloorY(), 0f)).Raycast(ray, out float df) && df < best)
            {
                var q = ray.GetPoint(df);
                if (q.x >= fx0 - 0.5f && q.x <= fx1 + 0.5f && q.z >= fz0 && q.z <= fz1 + 0.6f)
                {
                    side = Floor; along = q.x; up = q.y; floorZ = Mathf.Clamp(q.z, fz0, fz1); found = true;
                }
            }
            return found;
        }

        // Every frame: put her on her saved wall once the walls exist; bring her back to the desktop if the
        // walls are turned off while she's on one.
        void UpdateWallPlace()
        {
            if (pendingWall != 0)
            {
                if (DesktopWalls.TryGetRoom(out _, out _, out _, out _, out _) && !IsHeld)
                {
                    AlongRange(pendingWall, out float lo, out float hi);
                    float z = 0f;
                    if (pendingWall == Floor && FloorArea(out _, out _, out float z0, out float z1))
                        z = float.IsNaN(pendingZ) ? (z0 + z1) * 0.5f : Mathf.Clamp(pendingZ, z0, z1);
                    float along = float.IsNaN(pendingAlong) ? (lo + hi) * 0.5f : Mathf.Clamp(pendingAlong, lo, hi);
                    SetSide(pendingWall, along, pendingWall == Floor ? FloorY() : TaskbarTop, z);
                    pendingWall = 0;
                }
                else if (Time.time > pendingUntil) pendingWall = 0;    // walls are off: stay on the desktop
            }
            if (wallSide != 0 && !DesktopWalls.TryGetRoom(out _, out _, out _, out _, out _))
            {
                // Back onto the desktop: at the end of the taskbar nearest her wall (from the floor: above
                // where she stood), and she drops onto it.
                float y = wallSide == Floor ? TaskbarTop + 1f : transform.position.y;
                float x = wallSide == Floor ? Mathf.Clamp(transform.position.x, MinX, MaxX) : wallSide < 0 ? MinX : MaxX;
                SetSide(0, x, y);
                if (y > TaskbarTop + 0.01f && !dragging) { falling = true; flyVel = Vector2.zero; landBounces = 0; }
                SavePlace();
            }
        }

        // On a wall: keep her depth (world x) in front of the wall, like ResolveDepth does for the desktop.
        void ResolveWallDepth(Bounds b)
        {
            if (!DesktopWalls.TryGetRoom(out float leftX, out float rightX, out _, out _, out _)) return;
            var p = transform.position;
            float home = WallPlaneX(wallSide, leftX, rightX);
            float target;
            if (wallSide < 0) target = Mathf.Max(home, leftX + DepthMargin + (p.x - b.min.x));    // body reaches toward -x
            else target = Mathf.Min(home, rightX - DepthMargin - (b.max.x - p.x));               // ... toward +x
            bool outward = wallSide < 0 ? target > p.x : target < p.x;                           // away from the wall
            float k = outward ? 1f : 1f - Mathf.Exp(-4f * Time.deltaTime);
            p.x = Mathf.Lerp(p.x, target, k);
            transform.position = p;
        }

        // Remembers where she stands: the surface (desktop or a wall) and her place along it.
        void SavePlace()
        {
            DesktopSettings.AvatarWall = wallSide;
            DesktopSettings.AvatarX = Along(transform.position);
            if (wallSide == Floor) DesktopSettings.AvatarZ = transform.position.z;
            DesktopSettings.Save();
        }

        static Vector3 SavedPosition()
        {
            float x = DesktopSettings.AvatarX; // only the place along the taskbar is remembered
            if (DesktopSettings.AvatarWall != 0) return DefaultPosition; // on a wall: placed there once the walls exist
            if (float.IsNaN(x)) return DefaultPosition;
            return new Vector3(Mathf.Clamp(x, MinX, MaxX), TaskbarTop, DefaultPosition.z);
        }
    }

    /// <summary>A small JSON reader: objects become Dictionary&lt;string, object&gt;, arrays List&lt;object&gt;,
    /// numbers double, plus string, bool and null.</summary>
    public static class MiniJson
    {
        public static object Parse(string json)
        {
            int i = 0;
            return Value(json, ref i);
        }

        static void Skip(string s, ref int i) { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }

        static object Value(string s, ref int i)
        {
            Skip(s, ref i);
            if (i >= s.Length) return null;
            char c = s[i];
            if (c == '{')
            {
                var d = new Dictionary<string, object>();
                i++;
                Skip(s, ref i);
                if (i < s.Length && s[i] == '}') { i++; return d; }
                while (i < s.Length)
                {
                    Skip(s, ref i);
                    string key = String(s, ref i);
                    Skip(s, ref i);
                    i++; // ':'
                    d[key] = Value(s, ref i);
                    Skip(s, ref i);
                    if (i < s.Length && s[i] == ',') { i++; continue; }
                    i++; // '}'
                    break;
                }
                return d;
            }
            if (c == '[')
            {
                var l = new List<object>();
                i++;
                Skip(s, ref i);
                if (i < s.Length && s[i] == ']') { i++; return l; }
                while (i < s.Length)
                {
                    l.Add(Value(s, ref i));
                    Skip(s, ref i);
                    if (i < s.Length && s[i] == ',') { i++; continue; }
                    i++; // ']'
                    break;
                }
                return l;
            }
            if (c == '"') return String(s, ref i);
            if (s.Length - i >= 4 && string.CompareOrdinal(s, i, "true", 0, 4) == 0) { i += 4; return true; }
            if (s.Length - i >= 5 && string.CompareOrdinal(s, i, "false", 0, 5) == 0) { i += 5; return false; }
            if (s.Length - i >= 4 && string.CompareOrdinal(s, i, "null", 0, 4) == 0) { i += 4; return null; }
            int start = i;
            while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0) i++;
            double.TryParse(s.Substring(start, i - start), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double n);
            if (i == start) i++; // unexpected character: skip it
            return n;
        }

        static string String(string s, ref int i)
        {
            if (i >= s.Length || s[i] != '"') return "";
            i++;
            var sb = new StringBuilder();
            while (i < s.Length && s[i] != '"')
            {
                char c = s[i++];
                if (c != '\\' || i >= s.Length) { sb.Append(c); continue; }
                char e = s[i++];
                switch (e)
                {
                    case 'n': sb.Append('\n'); break;
                    case 't': sb.Append('\t'); break;
                    case 'r': sb.Append('\r'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'u':
                        if (i + 4 <= s.Length && int.TryParse(s.Substring(i, 4), System.Globalization.NumberStyles.HexNumber, null, out int code)) sb.Append((char)code);
                        i += 4;
                        break;
                    default: sb.Append(e); break;
                }
            }
            i++; // closing quote
            return sb.ToString();
        }
    }
}
