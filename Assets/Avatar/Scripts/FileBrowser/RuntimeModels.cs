using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;

namespace WindowsDesktopScene.FileBrowsing
{
    /// <summary>Builds simple 3D models (boxes, rounded slabs, folders, drives, file tiles, text) at runtime.</summary>
    public static class RuntimeModels
    {
        static Material litTemplate;
        static Material iconMaterial;
        static TMP_FontAsset font;
        static Mesh cubeMesh, cylinderMesh, sphereMesh, quadMesh;
        static readonly Dictionary<string, Material> cache = new Dictionary<string, Material>();
        static MaterialPropertyBlock block;

        public static readonly Vector3 FacingViewer = new Vector3(90f, 0f, 0f);

        /// <summary>True once Init has run (the scene's FileBrowser does this in Awake).</summary>
        public static bool Ready => cubeMesh != null && litTemplate != null;

        public static void Init(Material lit, Material icon, TMP_FontAsset fontAsset)
        {
            litTemplate = lit;
            iconMaterial = icon;
            font = fontAsset;
            if (cubeMesh == null)
            {
                cubeMesh = PrimitiveMesh(PrimitiveType.Cube);
                cylinderMesh = PrimitiveMesh(PrimitiveType.Cylinder);
                sphereMesh = PrimitiveMesh(PrimitiveType.Sphere);
                quadMesh = BuildQuad();
            }
        }

        static Mesh PrimitiveMesh(PrimitiveType type)
        {
            var go = GameObject.CreatePrimitive(type);
            var mesh = go.GetComponent<MeshFilter>().sharedMesh;
            Object.DestroyImmediate(go);
            return mesh;
        }

        // Quad facing -z with white vertex colours (the icon shader multiplies by vertex colour).
        static Mesh BuildQuad()
        {
            var m = new Mesh { name = "IconQuad" };
            m.vertices = new[] { new Vector3(-0.5f, -0.5f, 0), new Vector3(-0.5f, 0.5f, 0), new Vector3(0.5f, 0.5f, 0), new Vector3(0.5f, -0.5f, 0) };
            m.uv = new[] { new Vector2(0, 0), new Vector2(0, 1), new Vector2(1, 1), new Vector2(1, 0) };
            m.colors = new[] { Color.white, Color.white, Color.white, Color.white };
            m.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }

        // ------------------------------------------------------------------ materials

        public static Material Mat(Color c, float smoothness = 0.6f, float emission = 0f)
        {
            string key = ColorUtility.ToHtmlStringRGBA(c) + "_" + smoothness.ToString("0.00") + "_" + emission.ToString("0.00");
            if (cache.TryGetValue(key, out var m) && m != null) return m;
            m = new Material(litTemplate) { name = "Runtime " + key };
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            if (m.HasProperty("_Color")) m.SetColor("_Color", c);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
            if (emission > 0f)
            {
                m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", c * emission);
            }
            cache[key] = m;
            return m;
        }

        // ------------------------------------------------------------------ primitives

        public static Transform Group(string name, Transform parent, Vector3 pos = default)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            t.localPosition = pos;
            return t;
        }

        static GameObject Shape(Mesh mesh, string name, Transform parent, Vector3 pos, Vector3 scale, Material mat, Vector3? euler)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            if (euler.HasValue) go.transform.localEulerAngles = euler.Value;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = mat;
            return go;
        }

        public static GameObject Box(string name, Transform parent, Vector3 pos, Vector3 scale, Material mat, Vector3? euler = null)
            => Shape(cubeMesh, name, parent, pos, scale, mat, euler);

        public static GameObject Ball(string name, Transform parent, Vector3 pos, Vector3 scale, Material mat)
            => Shape(sphereMesh, name, parent, pos, scale, mat, null);

        public static GameObject Cyl(string name, Transform parent, Vector3 pos, float diameter, float height, Material mat, Vector3? euler = null)
            => Shape(cylinderMesh, name, parent, pos, new Vector3(diameter, height * 0.5f, diameter), mat, euler);

        public static Transform RoundedBox(string name, Transform parent, Vector3 pos, float w, float h, float d, float r, Material mat)
        {
            r = Mathf.Min(r, w * 0.5f, h * 0.5f);
            var g = Group(name, parent, pos);
            if (h - 2f * r > 0.001f) Box("Core H", g, Vector3.zero, new Vector3(w, h - 2f * r, d), mat);
            if (w - 2f * r > 0.001f) Box("Core V", g, Vector3.zero, new Vector3(w - 2f * r, h, d), mat);
            float cx = w * 0.5f - r, cy = h * 0.5f - r;
            foreach (var sx in new[] { -1f, 1f })
            foreach (var sy in new[] { -1f, 1f })
            {
                if ((cx < 0.0005f && sx > 0) || (cy < 0.0005f && sy > 0)) continue;
                Cyl("Corner", g, new Vector3(sx * cx, sy * cy, 0), 2f * r, d, mat, FacingViewer);
            }
            return g;
        }

        /// <summary>3D text. size = em height in world units. If width > 0 the text wraps in that width
        /// and is shortened with "..." if it needs more than maxLines lines.</summary>
        public static TextMeshPro Text(string name, Transform parent, Vector3 pos, string text, float size, Color color,
            TextAlignmentOptions align, float width = 0f, int maxLines = 1, FontStyles style = FontStyles.Normal)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var tmp = go.AddComponent<TextMeshPro>();
            var rt = (RectTransform)go.transform;
            rt.localPosition = pos;
            rt.sizeDelta = new Vector2(width, width > 0f ? size * 1.3f * maxLines : 0f);
            if (font != null) tmp.font = font;
            tmp.text = text;
            tmp.fontSize = size * 10f; // TMP 3D text: fontSize 10 = 1 world unit
            tmp.color = color;
            tmp.fontStyle = style;
            tmp.alignment = align;
            if (width > 0f)
            {
                tmp.textWrappingMode = maxLines > 1 ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
                // Truncate + our own "..." (TMP's Ellipsis mode needs a U+2026 glyph some fonts lack).
                tmp.overflowMode = TextOverflowModes.Truncate;
                FitWithDots(tmp, text);
            }
            else
            {
                tmp.textWrappingMode = TextWrappingModes.NoWrap;
                tmp.overflowMode = TextOverflowModes.Overflow;
            }
            var mr = go.GetComponent<MeshRenderer>();
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            return tmp;
        }

        /// <summary>Sets the text, shortening it with "..." if it doesn't fit the text's box.</summary>
        public static void FitWithDots(TMP_Text tmp, string text)
        {
            tmp.text = text;
            if (string.IsNullOrEmpty(text)) return;
            tmp.ForceMeshUpdate(true);
            if (!tmp.isTextTruncated) return;
            int lo = 0, hi = text.Length - 1; // longest prefix that fits with "..."
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                tmp.text = text.Substring(0, mid).TrimEnd() + "...";
                tmp.ForceMeshUpdate(true);
                if (tmp.isTextTruncated) hi = mid - 1; else lo = mid;
            }
            tmp.text = text.Substring(0, lo).TrimEnd() + "...";
        }

        // ------------------------------------------------------------------ models (size s, centred, facing -z)

        /// <summary>A file folder (about 0.95 x 0.8 at s = 1): a yellow back with a tab at its top left,
        /// a few white sheets (one with a blue tab) standing in it, and a brighter front panel with its own
        /// raised left section, leaning slightly toward the viewer from the folder's spine.</summary>
        public static void Folder(Transform p, float s)
        {
            // Soft pastel yellow, like the Windows 11 folder icon (front lighter than the back).
            var backMat = Mat(new Color(0.98f, 0.78f, 0.36f), 0.55f);
            var frontMat = Mat(new Color(1.00f, 0.86f, 0.47f), 0.55f);
            var spineMat = Mat(new Color(0.94f, 0.72f, 0.30f), 0.5f);
            var paper = Mat(new Color(0.98f, 0.98f, 0.97f), 0.35f);
            var paperShade = Mat(new Color(0.90f, 0.91f, 0.93f), 0.35f);
            var blueTab = Mat(new Color(0.45f, 0.70f, 0.92f), 0.5f);

            const float bottom = -0.36f;   // the spine, where back and front meet
            const float depth = 0.045f;    // panel thickness

            // Back panel and its tab (top left), with a sloped shoulder between them.
            RoundedBox("Back", p, new Vector3(0f, -0.03f * s, 0.06f * s), 0.94f * s, 0.66f * s, depth * s, 0.06f * s, backMat);
            RoundedBox("Back Tab", p, new Vector3(-0.27f * s, 0.32f * s, 0.06f * s), 0.36f * s, 0.12f * s, depth * s, 0.045f * s, backMat);
            Box("Back Tab Slope", p, new Vector3(-0.07f * s, 0.285f * s, 0.06f * s), new Vector3(0.12f * s, 0.07f * s, depth * s), backMat,
                new Vector3(0f, 0f, -38f));

            // The sheets: slightly different sizes, offsets and turns, so they read as a small stack.
            Box("Sheet Back", p, new Vector3(0.02f * s, 0.03f * s, 0.03f * s), new Vector3(0.80f * s, 0.58f * s, 0.012f * s), paperShade,
                new Vector3(0f, 0f, -1.5f));
            Box("Sheet Middle", p, new Vector3(-0.01f * s, 0.05f * s, 0.012f * s), new Vector3(0.78f * s, 0.57f * s, 0.012f * s), paper,
                new Vector3(0f, 0f, 1.2f));
            RoundedBox("Sheet Tab", p, new Vector3(0.20f * s, 0.32f * s, 0.022f * s), 0.18f * s, 0.07f * s, 0.012f * s, 0.025f * s, blueTab);
            Box("Sheet Front", p, new Vector3(0.0f, 0.02f * s, -0.004f * s), new Vector3(0.79f * s, 0.55f * s, 0.012f * s), paper);

            // The spine joining back and front along the bottom.
            Box("Spine", p, new Vector3(0f, bottom * s, 0.01f * s), new Vector3(0.92f * s, 0.035f * s, 0.11f * s), spineMat);

            // Front panel: hinged at the spine and leaning toward the viewer. Its top edge has a raised
            // section on the left that steps down (a short slope) to the lower right part.
            var front = Group("Front", p, new Vector3(0f, bottom * s, -0.04f * s));
            front.localEulerAngles = new Vector3(-9f, 0f, 0f);
            RoundedBox("Front Panel", front, new Vector3(0f, 0.265f * s, 0f), 0.94f * s, 0.53f * s, depth * s, 0.06f * s, frontMat);
            RoundedBox("Front Raised", front, new Vector3(-0.27f * s, 0.55f * s, 0f), 0.40f * s, 0.10f * s, depth * s, 0.045f * s, frontMat);
            Box("Front Step", front, new Vector3(-0.055f * s, 0.525f * s, 0f), new Vector3(0.10f * s, 0.07f * s, depth * s), frontMat,
                new Vector3(0f, 0f, -38f));
        }

        /// <summary>A drive: a slab with an activity light and a usage bar (usedFraction &lt; 0 hides the bar).</summary>
        public static void Drive(Transform p, float s, float usedFraction)
        {
            RoundedBox("Body", p, new Vector3(0, 0.08f * s, 0), 0.92f * s, 0.42f * s, 0.18f * s, 0.07f * s, Mat(new Color(0.55f, 0.58f, 0.64f), 0.8f));
            Box("Face", p, new Vector3(0, 0.08f * s, -0.092f * s), new Vector3(0.8f * s, 0.3f * s, 0.01f * s), Mat(new Color(0.30f, 0.33f, 0.38f), 0.7f));
            for (int i = 0; i < 3; i++)
                Box("Groove", p, new Vector3(-0.1f * s, (0.16f - i * 0.08f) * s, -0.1f * s), new Vector3(0.5f * s, 0.02f * s, 0.01f * s), Mat(new Color(0.20f, 0.22f, 0.26f), 0.5f));
            Ball("LED", p, new Vector3(0.3f * s, 0.08f * s, -0.1f * s), new Vector3(0.07f * s, 0.07f * s, 0.03f * s), Mat(new Color(0.3f, 0.9f, 0.5f), 0.6f, 2f));
            if (usedFraction < 0f) return;
            float barW = 0.92f * s, fill = Mathf.Clamp01(usedFraction);
            Box("Usage Track", p, new Vector3(0, -0.28f * s, 0), new Vector3(barW, 0.09f * s, 0.06f * s), Mat(new Color(0.82f, 0.84f, 0.88f), 0.5f));
            var fillColor = fill > 0.9f ? new Color(0.85f, 0.22f, 0.22f) : new Color(0.15f, 0.50f, 0.95f);
            Box("Usage Fill", p, new Vector3(-barW * 0.5f + barW * fill * 0.5f, -0.28f * s, -0.01f * s), new Vector3(barW * fill, 0.09f * s, 0.07f * s), Mat(fillColor, 0.6f));
        }

        /// <summary>A white tile with a quad on its face for the real icon/thumbnail. The quad starts hidden.</summary>
        public static MeshRenderer FileTile(Transform p, float s)
        {
            RoundedBox("Tile", p, Vector3.zero, 0.86f * s, 0.86f * s, 0.08f * s, 0.12f * s, Mat(new Color(0.97f, 0.97f, 0.98f), 0.85f));
            var icon = Shape(quadMesh, "Icon", p, new Vector3(0, 0, -0.045f * s), new Vector3(0.74f * s, 0.74f * s, 1f), iconMaterial, null);
            var r = icon.GetComponent<MeshRenderer>();
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.enabled = false;
            return r;
        }

        /// <summary>A bare quad for an app icon (hidden until SetIcon gives it a texture).</summary>
        public static MeshRenderer IconQuad(Transform p, Vector3 pos, float size)
        {
            var icon = Shape(quadMesh, "Icon", p, pos, new Vector3(size, size, 1f), iconMaterial, null);
            var r = icon.GetComponent<MeshRenderer>();
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.enabled = false;
            return r;
        }

        /// <summary>Shows a texture on a FileTile's icon quad, keeping the image's aspect ratio.</summary>
        public static void SetIcon(MeshRenderer quad, Texture2D tex, float maxSize)
        {
            if (quad == null || tex == null) return;
            if (block == null) block = new MaterialPropertyBlock();
            block.Clear();
            block.SetTexture("_MainTex", tex);
            quad.SetPropertyBlock(block);
            float aspect = tex.width / (float)tex.height;
            quad.transform.localScale = aspect >= 1f ? new Vector3(maxSize, maxSize / aspect, 1f) : new Vector3(maxSize * aspect, maxSize, 1f);
            quad.enabled = true;
        }
    }
}
