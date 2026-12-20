using UnityEngine;
using UnityEngine.Rendering;
using WindowsDesktopScene.FileBrowsing;

namespace WindowsDesktopScene
{
    /// <summary>
    /// Optional walls along the four edges of the desktop, reaching out toward the viewer, so the desktop is
    /// the back wall of a room (by default as deep as the desktop is wide, with the taskbar continuing
    /// along the foot of the side walls). Turned on and off in the Esc menu ("Walls"); built at runtime, so the scene
    /// doesn't need rebuilding.
    ///
    /// The scene has no bounced light, so the room fakes it: the walls are pale, their inner faces glow a
    /// little (brightest next to the desktop, fading toward the viewer, slightly darker into the corners),
    /// and soft lamps near the ceiling give bright patches that fall off down the walls.
    ///
    /// The walls cast no shadows (they'd block the sun and lay hard bands across the room); they still
    /// receive them, from the avatar, icons and windows. When the camera orbits outside a wall (far to one
    /// side, or high above), that wall is hidden so it never blocks the view.
    /// </summary>
    public class DesktopWalls : MonoBehaviour
    {
        [Header("Shape")]
        [Tooltip("Make the room as deep as the desktop is wide (19.2), so the side walls are as long as the screen. Off: use 'depth'.")]
        public bool depthFromScreenWidth = true;
        [Tooltip("How far the walls reach out from the desktop toward the viewer when the above is off (world units; the camera starts 13.6 away).")]
        public float depth = 8f;
        [Tooltip("Continue the taskbar along the bottom of the left and right walls.")]
        public bool extendTaskbar = true;
        [Tooltip("Allow your real Windows desktop's icons on the floor (FloorIcons). Whether they show is the Esc menu's \"Floor desktop icons\" setting.")]
        public bool desktopIconsOnFloor = true;

        FloorIcons floorIcons;

        /// <summary>Shows or hides the desktop icons on the floor (the Esc menu's setting). Takes effect when
        /// the room is built, if it isn't yet.</summary>
        public static void SetFloorIconsVisible(bool on)
        {
            if (instance != null && instance.floorIcons != null) instance.floorIcons.gameObject.SetActive(on);
        }
        [Tooltip("Thickness of each wall.")]
        public float thickness = 0.12f;

        [Header("Look")]
        [Tooltip("Wall colour (milky warm cream).")]
        public Color color = new Color(0.96f, 0.91f, 0.80f);
        [Range(0f, 1f)] public float smoothness = 0.15f;
        [Tooltip("Strength of the fake bounced light on the inner faces, next to the desktop.")]
        [Range(0f, 1f)] public float glow = 0.35f;
        [Tooltip("How much of that glow is left at the end nearest the viewer (0..1).")]
        [Range(0f, 1f)] public float glowAtFront = 0.3f;
        [Tooltip("How much darker the glow gets into the corners where two walls meet (0..1).")]
        [Range(0f, 1f)] public float cornerDarkening = 0.12f;

        [Header("Ceiling lamps")]
        [Range(0, 2)] public int lampCount = 2;
        public Color lampColor = new Color(1f, 0.95f, 0.88f);
        public float lampIntensity = 2.5f;
        public float lampRange = 14f;
        [Tooltip("How far below the ceiling the lamps hang.")]
        public float lampDrop = 1.2f;

        static DesktopWalls instance;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { instance = null; }

        // Left, right, top, bottom: the solid wall (outside faces, shadows) and its glowing inner face.
        Renderer[] walls, faces;
        Renderer taskbarLeft, taskbarRight; // the taskbar's continuation along the side walls (optional)
        float roomFace, roomNear, stripThickness;

        /// <summary>The room's floor and ceiling heights (world y), while the walls are on and built.</summary>
        public static bool TryGetRoomHeights(out float floorY, out float ceilingY)
        {
            var w = instance;
            bool ok = w != null && w.isActiveAndEnabled && w.walls != null;
            floorY = ok ? w.bottom : 0f; ceilingY = ok ? w.top : 0f;
            return ok;
        }

        /// <summary>The room, while the walls are on and built: the inner faces of the left and right walls
        /// (world x), the desktop's front (z) and the open front of the room (z), and how far the side
        /// taskbars stick out from the walls (0 if there are none). The avatar uses this to stand on the walls.</summary>
        public static bool TryGetRoom(out float leftX, out float rightX, out float faceZ, out float frontZ, out float taskbarDepth)
        {
            var w = instance;
            bool ok = w != null && w.isActiveAndEnabled && w.walls != null;
            leftX = ok ? w.left : 0f; rightX = ok ? w.right : 0f;
            faceZ = ok ? w.roomFace : 0f; frontZ = ok ? w.roomNear : 0f;
            taskbarDepth = ok && w.taskbarLeft != null ? w.stripThickness : 0f;
            return ok;
        }
        float left, right, bottom, top;
        Texture2D glowTexture;
        Material faceMaterial;
        Mesh[] faceMeshes;

        /// <summary>Shows or hides the walls (created the first time they're turned on).</summary>
        public static void SetEnabled(bool on)
        {
            if (instance == null)
            {
                if (!on) return;
                instance = new GameObject("Desktop Walls").AddComponent<DesktopWalls>();
            }
            instance.gameObject.SetActive(on);
        }

        void OnDestroy()
        {
            if (instance == this) instance = null;
            if (glowTexture != null) Destroy(glowTexture);
            if (faceMaterial != null) Destroy(faceMaterial);
            for (int i = 0; i < 4; i++) ClearImage(i);
            if (faceMeshes != null) foreach (var m in faceMeshes) if (m != null) Destroy(m);
        }

        void LateUpdate()
        {
            // Built once the runtime materials are ready (set up by the File Browser at startup).
            if (walls == null && !Build()) return;

            var cam = Camera.main;
            if (cam == null) return;
            var c = cam.transform.position;
            Show(0, c.x >= left);
            Show(1, c.x <= right);
            Show(2, c.y <= top);
            Show(3, c.y >= bottom);
        }

        void Show(int i, bool visible)
        {
            // The walls cast no shadows (an indoor room: no hard sun bands), so a hidden wall simply isn't drawn.
            if (walls[i] != null && walls[i].enabled != visible) walls[i].enabled = visible;
            if (faces[i] != null && faces[i].enabled != visible) faces[i].enabled = visible;
            var bar = i == 0 ? taskbarLeft : i == 1 ? taskbarRight : null;
            if (bar != null && bar.enabled != visible) bar.enabled = visible;
        }

        // ================================================================== building

        bool Build()
        {
            if (!RuntimeModels.Ready) return false;
            var wallpaper = DesktopWallpaper.Find();
            var picture = wallpaper != null ? wallpaper.GetComponent<Renderer>() : null;
            if (picture == null) return false;

            // The desktop's edges, from the wallpaper picture (19.2 x 10.8, front face at about z = 0).
            var b = picture.bounds;
            left = b.min.x; right = b.max.x; bottom = b.min.y; top = b.max.y;
            float face = b.center.z;
            float depth = depthFromScreenWidth ? right - left : this.depth;
            float back = face + 0.3f;               // also covers the sides of the desktop slab
            float near = face - depth;              // toward the viewer
            roomFace = face;
            roomNear = near;
            float len = back - near, midZ = (back + near) * 0.5f;
            float w = right - left, h = top - bottom, t = thickness;
            float cx = b.center.x, cy = b.center.y;

            // Solid walls: plain pale colour on the outside, and they cast the shadows.
            var solid = RuntimeModels.Mat(color, smoothness);
            walls = new[]
            {
                Wall("Left Wall",   new Vector3(left - t * 0.5f, cy, midZ),   new Vector3(t, h + 2f * t, len), solid),
                Wall("Right Wall",  new Vector3(right + t * 0.5f, cy, midZ),  new Vector3(t, h + 2f * t, len), solid),
                Wall("Top Wall",    new Vector3(cx, top + t * 0.5f, midZ),    new Vector3(w, t, len), solid),
                Wall("Bottom Wall", new Vector3(cx, bottom - t * 0.5f, midZ), new Vector3(w, t, len), solid),
            };

            // Inner faces, just in front of each wall's inside, with the glow gradient. Their UVs run
            // u = along the wall, v = from the desktop (0) toward the viewer (1).
            faceMaterial = MakeFaceMaterial(solid);
            const float lift = 0.002f;
            var up = Vector3.up; var fwd = Vector3.back; var rightDir = Vector3.right;
            faceMeshes = new Mesh[4];
            faces = new[]
            {
                Face(0, "Left Wall Face",   new Vector3(left + lift, bottom, face),   up * h,       fwd * depth, Vector3.right),
                Face(1, "Right Wall Face",  new Vector3(right - lift, bottom, face),  up * h,       fwd * depth, Vector3.left),
                Face(2, "Top Wall Face",    new Vector3(left, top - lift, face),     rightDir * w, fwd * depth, Vector3.down),
                Face(3, "Bottom Wall Face", new Vector3(left, bottom + lift, face),  rightDir * w, fwd * depth, Vector3.up),
            };
            for (int i = 0; i < faces.Length; i++)
            {
                string saved = DesktopSettings.GetWallImage(i);
                if (!string.IsNullOrEmpty(saved) && !ApplyImage(i, saved))
                    Debug.Log("[Walls] " + saved + " is no longer available. The " + SurfaceNames[i].ToLowerInvariant() + " stays plain.");
            }

            if (extendTaskbar) BuildTaskbarSides(face, depth);

            if (desktopIconsOnFloor)
            {
                floorIcons = new GameObject("Floor Icons").AddComponent<FloorIcons>();
                floorIcons.transform.SetParent(transform, false);
                floorIcons.Setup(left, right, bottom, face, near);
                floorIcons.gameObject.SetActive(DesktopSettings.FloorDesktopIcons); // hidden: no desktop scans either
            }

            // Soft lamps near the ceiling, a little out from the desktop: bright patches on the ceiling
            // and upper walls that fall off downward and toward the viewer. No shadows (cheap and soft).
            float lampZ = face - depth * 0.4f, lampY = top - lampDrop;
            if (lampCount == 1) Lamp("Ceiling Lamp", new Vector3(cx, lampY, lampZ));
            else if (lampCount >= 2)
            {
                Lamp("Ceiling Lamp L", new Vector3(cx - w * 0.25f, lampY, lampZ));
                Lamp("Ceiling Lamp R", new Vector3(cx + w * 0.25f, lampY, lampZ));
            }
            return true;
        }

        // The taskbar continued along the foot of the left and right walls: same height, thickness and
        // material as the scene's taskbar bar, running from the desktop out to the front of the room.
        void BuildTaskbarSides(float face, float depth)
        {
            var taskbar = GameObject.Find("Taskbar");
            var barT = taskbar != null ? taskbar.transform.Find("Bar") : null;
            var bar = barT != null ? barT.GetComponent<Renderer>() : null;
            if (bar == null) return;

            var bb = bar.bounds;                    // y range and thickness of the real taskbar
            float thick = bb.size.z, cy = bb.center.y, h = bb.size.y;
            stripThickness = thick;
            float zBack = Mathf.Max(bb.max.z, face); // from the desktop (overlapping the bar's end) ...
            float zFront = face - depth;            // ... to the front of the room
            float len = zBack - zFront, midZ = (zBack + zFront) * 0.5f;
            var mat = bar.sharedMaterial;
            taskbarLeft = Strip("Taskbar Left", new Vector3(left + thick * 0.5f, cy, midZ), new Vector3(thick, h, len), mat);
            taskbarRight = Strip("Taskbar Right", new Vector3(right - thick * 0.5f, cy, midZ), new Vector3(thick, h, len), mat);
        }

        Renderer Strip(string name, Vector3 center, Vector3 size, Material mat)
        {
            var go = RuntimeModels.Box(name, transform, center, size, mat);
            var r = go.GetComponent<Renderer>();
            r.receiveShadows = true;
            r.shadowCastingMode = ShadowCastingMode.On;
            return r;
        }

        Renderer Wall(string name, Vector3 center, Vector3 size, Material mat)
        {
            // No collider: clicks and the avatar's mouse picking pass straight through.
            // No shadow either: the walls would block the sun and lay hard-edged bands across the room.
            var go = RuntimeModels.Box(name, transform, center, size, mat);
            var r = go.GetComponent<Renderer>();
            r.receiveShadows = true;
            r.shadowCastingMode = ShadowCastingMode.Off;
            return r;
        }

        // A rectangle from 'origin' spanning 'along' (u) and 'outward' (v), facing 'normal'.
        Renderer Face(int index, string name, Vector3 origin, Vector3 along, Vector3 outward, Vector3 normal)
        {
            var p0 = origin; var p1 = origin + along; var p2 = origin + along + outward; var p3 = origin + outward;
            var mesh = new Mesh { name = name };
            mesh.vertices = new[] { p0, p1, p2, p3 };
            mesh.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) };
            mesh.normals = new[] { normal, normal, normal, normal };
            mesh.tangents = new[] { Tangent(along), Tangent(along), Tangent(along), Tangent(along) };
            // Wind the triangles so their front side faces 'normal' (into the room).
            bool flip = Vector3.Dot(Vector3.Cross(p1 - p0, p2 - p0), normal) < 0f;
            mesh.triangles = flip ? new[] { 0, 2, 1, 0, 3, 2 } : new[] { 0, 1, 2, 0, 2, 3 };
            mesh.RecalculateBounds();
            faceMeshes[index] = mesh;

            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = faceMaterial;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = true;
            return r;
        }

        // ================================================================== pictures on the walls

        /// <summary>The room's surfaces that can show a picture, in DesktopWalls' order.</summary>
        public static readonly string[] SurfaceNames = { "Left wall", "Right wall", "Ceiling", "Floor" };

        readonly Texture2D[] images = new Texture2D[4];
        readonly Material[] imageMaterials = new Material[4];

        /// <summary>The picture on a surface (0 left, 1 right, 2 ceiling, 3 floor), or "" for the plain wall.</summary>
        public static string ImagePath(int surface) => DesktopSettings.GetWallImage(surface);

        /// <summary>Puts a picture on a surface (null or "" = back to the plain wall) and remembers it. Shown
        /// now if the walls are on, otherwise when they're turned on. False if the picture can't be read.</summary>
        public static bool SetImage(int surface, string path)
        {
            if (surface < 0 || surface > 3) return false;
            if (instance != null && instance.faces != null && !instance.ApplyImage(surface, path)) return false;
            DesktopSettings.SetWallImage(surface, path);
            DesktopSettings.Save();
            return true;
        }

        // Shows the picture at 'path' on a surface's inner face (or the plain glowing wall for none).
        bool ApplyImage(int surface, string path)
        {
            var face = faces[surface];
            var mesh = faceMeshes[surface];
            if (face == null || mesh == null) return false;
            if (string.IsNullOrEmpty(path))
            {
                ClearImage(surface);
                face.sharedMaterial = faceMaterial;
                mesh.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) }; // the glow gradient's
                return true;
            }

            var tex = DesktopWallpaper.LoadImage(path);
            if (tex == null) return false;
            ClearImage(surface);
            images[surface] = tex;

            // Lit by the room's lights, and partly self-lit (like the desktop's wallpaper) so it shows even
            // where the lamps don't reach. No glow gradient: it would wash the picture out.
            var m = new Material(RuntimeModels.Mat(Color.white, 0.2f)) { name = SurfaceNames[surface] + " Picture" };
            foreach (var prop in new[] { "_BaseMap", "_MainTex" }) if (m.HasProperty(prop)) m.SetTexture(prop, tex);
            m.EnableKeyword("_EMISSION");
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            if (m.HasProperty("_EmissionMap")) m.SetTexture("_EmissionMap", tex);
            m.SetColor("_EmissionColor", Color.white * 0.45f);
            imageMaterials[surface] = m;

            // UVs as seen from inside the room: x to the viewer's right, y up (on the floor and ceiling, "up"
            // is toward the desktop), and the picture cropped to fill the surface.
            var uv = ImageUVs(surface, mesh.vertices, out float surfaceAspect);
            mesh.uv = uv;
            float a = tex.height > 0 ? (float)tex.width / tex.height : surfaceAspect;
            var scale = Vector2.one;
            if (a > surfaceAspect) scale.x = surfaceAspect / a;
            else scale.y = a / surfaceAspect;
            var offset = (Vector2.one - scale) * 0.5f;
            foreach (var prop in new[] { "_BaseMap", "_MainTex" })
            {
                if (!m.HasProperty(prop)) continue;
                m.SetTextureScale(prop, scale);
                m.SetTextureOffset(prop, offset);
            }
            face.sharedMaterial = m;
            return true;
        }

        void ClearImage(int surface)
        {
            if (images[surface] != null) Destroy(images[surface]);
            if (imageMaterials[surface] != null) Destroy(imageMaterials[surface]);
            images[surface] = null;
            imageMaterials[surface] = null;
        }

        // Picture coordinates for a surface's four corners, as someone in the room facing it sees it.
        static Vector2[] ImageUVs(int surface, Vector3[] v, out float aspect)
        {
            float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
            foreach (var p in v)
            {
                minX = Mathf.Min(minX, p.x); maxX = Mathf.Max(maxX, p.x);
                minY = Mathf.Min(minY, p.y); maxY = Mathf.Max(maxY, p.y);
                minZ = Mathf.Min(minZ, p.z); maxZ = Mathf.Max(maxZ, p.z);
            }
            float w = Mathf.Max(1e-4f, maxX - minX), h = Mathf.Max(1e-4f, maxY - minY), d = Mathf.Max(1e-4f, maxZ - minZ);
            var uv = new Vector2[v.Length];
            for (int i = 0; i < v.Length; i++)
            {
                var p = v[i];
                switch (surface)
                {
                    case 0: uv[i] = new Vector2((p.z - minZ) / d, (p.y - minY) / h); break;  // left wall: right = toward the desktop
                    case 1: uv[i] = new Vector2((maxZ - p.z) / d, (p.y - minY) / h); break;  // right wall: right = toward the front
                    case 2: uv[i] = new Vector2((maxX - p.x) / w, (p.z - minZ) / d); break;  // ceiling, seen from below
                    default: uv[i] = new Vector2((p.x - minX) / w, (p.z - minZ) / d); break; // floor, seen from above
                }
            }
            aspect = surface <= 1 ? d / h : w / d;
            return uv;
        }

        static Vector4 Tangent(Vector3 along)
        {
            var d = along.normalized;
            return new Vector4(d.x, d.y, d.z, 1f);
        }

        // The wall colour plus a glow from a small gradient texture (the fake bounced light).
        Material MakeFaceMaterial(Material solid)
        {
            const int W = 32, H = 64;
            glowTexture = new Texture2D(W, H, TextureFormat.RGBA32, false, false)
            {
                name = "Wall Glow",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            var px = new Color32[W * H];
            for (int y = 0; y < H; y++)
            {
                float v = y / (H - 1f);                                     // 0 at the desktop, 1 toward the viewer
                float depthFade = Mathf.Lerp(1f, glowAtFront, Mathf.SmoothStep(0f, 1f, v));
                for (int x = 0; x < W; x++)
                {
                    float u = x / (W - 1f);
                    float edge = Mathf.Sin(u * Mathf.PI);                 // 0 in the corners, 1 mid-wall
                    float k = depthFade * (1f - cornerDarkening * (1f - Mathf.Sqrt(edge)));
                    byte g = (byte)Mathf.RoundToInt(Mathf.Clamp01(k) * 255f);
                    px[y * W + x] = new Color32(g, g, g, 255);
                }
            }
            glowTexture.SetPixels32(px);
            glowTexture.Apply(false, true);

            var m = new Material(solid) { name = "Wall Face (glow)" };
            m.EnableKeyword("_EMISSION");
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            if (m.HasProperty("_EmissionMap")) m.SetTexture("_EmissionMap", glowTexture);
            m.SetColor("_EmissionColor", color * glow);
            return m;
        }

        void Lamp(string name, Vector3 position)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            go.transform.position = position;
            var light = go.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = lampColor;
            light.intensity = lampIntensity;
            light.range = lampRange;
            light.shadows = LightShadows.None;
        }
    }
}
