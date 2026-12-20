using System;
using System.IO;
using UnityEngine;
using WindowsDesktopScene.FileBrowsing;

namespace WindowsDesktopScene
{
    /// <summary>
    /// The wallpaper image on the desktop slab. It can be swapped at runtime for any picture file;
    /// the choice is saved, and if that file is gone at the next start the built-in wallpaper is used.
    /// The image fills the screen (cropped to 16:9, centred) and phone photos are turned upright.
    /// </summary>
    [RequireComponent(typeof(Renderer))]
    public class DesktopWallpaper : MonoBehaviour
    {
        public static readonly string[] Extensions = { ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".webp", ".tif", ".tiff", ".heic", ".jfif" };
        const int MaxSize = 4096;
        static readonly string[] TextureProps = { "_BaseMap", "_MainTex", "_EmissionMap" };
        static readonly string[] TilingProps = { "_BaseMap", "_MainTex" };

        public static DesktopWallpaper Instance { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { Instance = null; }

        Material material;
        Texture defaultTexture;
        Texture2D custom;
        float screenAspect = 16f / 9f;
        bool restored;

        /// <summary>The built-in wallpaper (used by the picker's "Default" tile).</summary>
        public Texture DefaultTexture { get { Init(); return defaultTexture; } }

        /// <summary>Path of the image in use, or "" for the built-in wallpaper.</summary>
        public string CurrentPath { get; private set; } = "";

        /// <summary>The scene's wallpaper. Scenes built before this component existed get it added here.</summary>
        public static DesktopWallpaper Find()
        {
            if (Instance != null) return Instance;
            var any = FindAnyObjectByType<DesktopWallpaper>();
            if (any != null) return any;
            var wall = GameObject.Find("Wallpaper");
            var image = wall != null ? wall.transform.Find("Image") : null;
            return image != null && image.GetComponent<Renderer>() != null ? image.gameObject.AddComponent<DesktopWallpaper>() : null;
        }

        public static bool IsImageFile(string path)
        {
            string ext = Path.GetExtension(path);
            foreach (var e in Extensions)
                if (string.Equals(ext, e, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        void Awake() => Init();

        // Lazy, so other scripts can use this before its own Awake has run.
        void Init()
        {
            if (material != null) return;
            Instance = this;
            var r = GetComponent<Renderer>();
            material = r.material; // own copy, so the project's Wallpaper.mat is never changed
            defaultTexture = material.HasProperty("_BaseMap") ? material.GetTexture("_BaseMap") : material.mainTexture;
            var s = transform.lossyScale;
            if (Mathf.Abs(s.y) > 1e-4f) screenAspect = Mathf.Abs(s.x / s.y);
        }

        void Start() => RestoreSaved();

        /// <summary>Loads the saved wallpaper. A missing or unreadable file falls back to the built-in one.</summary>
        public void RestoreSaved()
        {
            if (restored) return;
            restored = true;
            Init();
            string saved = DesktopSettings.WallpaperPath;
            if (string.IsNullOrEmpty(saved)) return;
            if (File.Exists(saved) && TrySet(saved)) return;
            Debug.Log("[Wallpaper] " + saved + " is no longer available. Using the default wallpaper.");
            ResetToDefault();
        }

        void OnDestroy()
        {
            if (custom != null) Destroy(custom);
            if (material != null) Destroy(material);
            if (Instance == this) Instance = null;
        }

        /// <summary>Shows the image at <paramref name="path"/> and remembers it. Returns false if it can't be read.</summary>
        public bool TrySet(string path)
        {
            Init();
            Texture2D tex = null;
            try { tex = LoadTexture(path); }
            catch (Exception e) { Debug.LogWarning("[Wallpaper] Couldn't load " + path + ": " + e.Message); }
            if (tex == null) return false;

            Apply(tex);
            if (custom != null) Destroy(custom);
            custom = tex;
            CurrentPath = path;
            DesktopSettings.WallpaperPath = path;
            DesktopSettings.Save();
            return true;
        }

        public void ResetToDefault()
        {
            Init();
            Apply(defaultTexture);
            if (custom != null) Destroy(custom);
            custom = null;
            CurrentPath = "";
            DesktopSettings.WallpaperPath = "";
            DesktopSettings.Save();
        }

        // Puts the texture on the material, cropped to fill the screen.
        void Apply(Texture tex)
        {
            if (material == null || tex == null) return;
            foreach (var p in TextureProps)
                if (material.HasProperty(p)) material.SetTexture(p, tex);

            float a = tex.height > 0 ? (float)tex.width / tex.height : screenAspect;
            var scale = Vector2.one;
            if (a > screenAspect) scale.x = screenAspect / a;
            else scale.y = a / screenAspect;
            var offset = (Vector2.one - scale) * 0.5f;
            foreach (var p in TilingProps)
            {
                if (!material.HasProperty(p)) continue;
                material.SetTextureScale(p, scale);
                material.SetTextureOffset(p, offset);
            }
        }

        // ------------------------------------------------------------ loading

        /// <summary>Loads a picture the way the wallpaper does (any format Windows can show, phone photos
        /// turned upright, at most 4096 px). Null if it can't be read. The caller owns the texture.</summary>
        public static Texture2D LoadImage(string path)
        {
            try { return File.Exists(path) ? LoadTexture(path) : null; }
            catch (Exception e) { Debug.LogWarning("[Wallpaper] Couldn't load " + path + ": " + e.Message); return null; }
        }

        static Texture2D LoadTexture(string path)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            Texture2D decoded = null;
            int orientation = 1;

            // PNG and JPEG at full quality.
            if (ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".jfif")
            {
                byte[] bytes = File.ReadAllBytes(path);
                decoded = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (decoded.LoadImage(bytes, false))
                {
                    if (ext != ".png") orientation = JpegOrientation(bytes);
                }
                else
                {
                    Destroy(decoded);
                    decoded = null;
                }
            }

            // Other formats (and anything Unity couldn't decode) through Windows' own image decoders.
            if (decoded == null)
            {
                var item = ShellItem.FromPath(path);
                decoded = item != null ? item.GetImage(2560) : null;
            }
            return decoded != null ? Prepare(decoded, orientation) : null;
        }

        // Scales the image down to MaxSize, turns it upright, and makes the final mipmapped texture.
        static Texture2D Prepare(Texture2D src, int orientation)
        {
            // Shell images arrive finished (upright, mipmapped, no CPU copy).
            if (!src.isReadable) { src.name = "Wallpaper (custom)"; return src; }

            int w = src.width, h = src.height;
            float k = Mathf.Min(1f, (float)MaxSize / Mathf.Max(w, h));
            int tw = Mathf.Max(1, Mathf.RoundToInt(w * k)), th = Mathf.Max(1, Mathf.RoundToInt(h * k));

            Color32[] px;
            if (k < 1f)
            {
                var rt = RenderTexture.GetTemporary(tw, th, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                Graphics.Blit(src, rt);
                var prev = RenderTexture.active;
                RenderTexture.active = rt;
                var tmp = new Texture2D(tw, th, TextureFormat.RGBA32, false);
                tmp.ReadPixels(new Rect(0, 0, tw, th), 0, 0, false);
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
                px = tmp.GetPixels32();
                Destroy(tmp);
            }
            else
            {
                px = src.GetPixels32();
            }
            Destroy(src);

            int ow = tw, oh = th;
            if (orientation == 3 || orientation == 6 || orientation == 8)
            {
                var r = new Color32[px.Length];
                if (orientation == 3)
                {
                    for (int y = 0; y < th; y++)
                        for (int x = 0; x < tw; x++)
                            r[(th - 1 - y) * tw + (tw - 1 - x)] = px[y * tw + x];
                }
                else
                {
                    ow = th;
                    oh = tw;
                    for (int y = 0; y < th; y++)
                        for (int x = 0; x < tw; x++)
                        {
                            // Rows run bottom-up. 6 = rotate 90° clockwise, 8 = 90° counter-clockwise.
                            int dst = orientation == 6 ? (tw - 1 - x) * ow + y : x * ow + (th - 1 - y);
                            r[dst] = px[y * tw + x];
                        }
                }
                px = r;
            }

            var tex = new Texture2D(ow, oh, TextureFormat.RGBA32, true)
            {
                name = "Wallpaper (custom)",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 8
            };
            tex.SetPixels32(px);
            tex.Apply(true, true); // mipmaps, then free the CPU copy
            return tex;
        }

        // EXIF orientation of a JPEG (1 = upright), read from its APP1 block.
        static int JpegOrientation(byte[] b)
        {
            try
            {
                if (b.Length < 4 || b[0] != 0xFF || b[1] != 0xD8) return 1;
                int i = 2;
                while (i + 4 < b.Length)
                {
                    if (b[i] != 0xFF) return 1;
                    int marker = b[i + 1];
                    int len = (b[i + 2] << 8) | b[i + 3];
                    if (marker == 0xDA || len < 2) return 1; // image data starts: no EXIF found
                    if (marker == 0xE1 && i + 10 < b.Length && b[i + 4] == 'E' && b[i + 5] == 'x' && b[i + 6] == 'i' && b[i + 7] == 'f')
                    {
                        int tiff = i + 10;
                        bool little = b[tiff] == 'I';
                        int ifd = tiff + Read32(b, tiff + 4, little);
                        int count = Read16(b, ifd, little);
                        for (int n = 0; n < count; n++)
                        {
                            int e = ifd + 2 + n * 12;
                            if (e + 10 > b.Length) return 1;
                            if (Read16(b, e, little) == 0x0112) return Read16(b, e + 8, little);
                        }
                        return 1;
                    }
                    i += 2 + len;
                }
            }
            catch (Exception) { }
            return 1;
        }

        static int Read16(byte[] b, int i, bool little) =>
            little ? b[i] | (b[i + 1] << 8) : (b[i] << 8) | b[i + 1];

        static int Read32(byte[] b, int i, bool little) =>
            little ? b[i] | (b[i + 1] << 8) | (b[i + 2] << 16) | (b[i + 3] << 24)
                   : (b[i] << 24) | (b[i + 1] << 16) | (b[i + 2] << 8) | b[i + 3];
    }
}
