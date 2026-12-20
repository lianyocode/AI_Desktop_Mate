using System;
using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;

namespace WindowsDesktopScene.FileBrowsing
{
    /// <summary>
    /// Creates TextMesh Pro fonts from fonts installed in Windows at runtime: a monospaced font for the
    /// terminal and chat, and fallbacks so text that the main font lacks shows instead of empty boxes:
    /// Microsoft YaHei (Chinese/Japanese/Korean and the "…" used to shorten long names), then Segoe UI Emoji
    /// (emoji, drawn in the text's colour: TextMesh Pro can't draw colour emoji) and Segoe UI Symbol
    /// (other symbols such as ★ and ♪).
    /// Fonts are loaded from their files in C:\Windows\Fonts first, then by family name.
    /// What loaded (or didn't) is written to the log as "[Fonts] ...".
    /// </summary>
    public static class FontLibrary
    {
        static TMP_FontAsset mono, cjk;
        // After the CJK font: emoji and symbols, in that order.
        static readonly List<TMP_FontAsset> extras = new List<TMP_FontAsset>();
        // Full-colour emoji (Segoe UI Emoji drawn in colour), searched first for emoji characters.
        static TMP_FontAsset colorEmoji;
        static bool monoTried, cjkTried, cjkTested;
        static readonly List<TMP_FontAsset> patchedFonts = new List<TMP_FontAsset>(); // fonts we added the fallback to

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            mono = cjk = colorEmoji = null;
            extras.Clear();
            monoTried = cjkTried = cjkTested = false;
            patchedFonts.Clear();
        }

        /// <summary>A monospaced font (Consolas, then Cascadia Mono, then Courier New), or 'fallback'.</summary>
        public static TMP_FontAsset Mono(TMP_FontAsset fallback)
        {
            if (!monoTried)
            {
                monoTried = true;
                mono = Load("Consolas", "consola.ttf", 0) ?? Load("Cascadia Mono", "CascadiaMono.ttf", 0) ?? Load("Courier New", "cour.ttf", 0);
                if (mono != null) AddFallback(mono, temporary: false);
            }
            return mono != null ? mono : fallback;
        }

        /// <summary>Loads the CJK font once and adds it as a fallback to TMP's global list and to 'fonts'.</summary>
        public static void EnsureCjkFallback(params TMP_FontAsset[] fonts)
        {
            if (!cjkTried)
            {
                cjkTried = true;
                cjk = Load("Microsoft YaHei", "msyh.ttc", 0) ?? Load("Microsoft YaHei UI", "msyh.ttc", 1) ?? Load("SimSun", "simsun.ttc", 0)
                      ?? Load("Yu Gothic", "YuGothR.ttc", 0) ?? Load("Malgun Gothic", "malgun.ttf", 0);
                var emoji = Load("Segoe UI Emoji", "seguiemj.ttf", 0);
                var symbol = Load("Segoe UI Symbol", "seguisym.ttf", 0);
                if (emoji != null) extras.Add(emoji);
                if (symbol != null) extras.Add(symbol);
                if (cjk == null && extras.Count > 0) { cjk = extras[0]; extras.RemoveAt(0); } // no CJK font: emoji still help
                SetUpColorEmoji();
                if (cjk != null)
                {
                    try
                    {
                        var global = TMP_Settings.fallbackFontAssets;
                        if (global != null && !global.Contains(cjk)) global.Add(cjk);
                        if (global != null) foreach (var x in extras) if (!global.Contains(x)) global.Add(x);
                    }
                    catch (Exception e)
                    {
                        Debug.LogWarning("[Fonts] Couldn't add the CJK font to TMP Settings: " + e.Message);
                    }
                }
            }
            if (cjk != null && !cjkTested)
            {
                cjkTested = true;
                // Self-test for the log: can the fallback actually supply these characters?
                bool dots = cjk.HasCharacter('\u2026', false, true);
                bool chinese = cjk.HasCharacter('\u4E2D', false, true); // 中
                bool smile = false;
                foreach (var x in extras) smile |= x.TryAddCharacters("\U0001F60A"); // 😊
                bool colour = colorEmoji != null && colorEmoji.TryAddCharacters("\U0001F60A");
                Debug.Log("[Fonts] CJK fallback self-test: ellipsis " + (dots ? "OK" : "MISSING") + ", Chinese " + (chinese ? "OK" : "MISSING")
                          + ", emoji " + (smile ? "OK" : "MISSING") + ", colour emoji " + (colour ? "OK" : "MISSING")
                          + " (atlas mode " + cjk.atlasPopulationMode + ")");
            }
            if (cjk == null || fonts == null) return;
            foreach (var f in fonts)
                if (f != null) AddFallback(f, temporary: true);
            if (mono != null) AddFallback(mono, temporary: false);
        }

        static void AddFallback(TMP_FontAsset font, bool temporary)
        {
            if (cjk == null || font == null || font == cjk || extras.Contains(font)) return;
            if (font.fallbackFontAssetTable == null) font.fallbackFontAssetTable = new List<TMP_FontAsset>();
            if (font.fallbackFontAssetTable.Contains(cjk)) return;
            font.fallbackFontAssetTable.Add(cjk);
            foreach (var x in extras) if (!font.fallbackFontAssetTable.Contains(x)) font.fallbackFontAssetTable.Add(x);
            if (temporary) patchedFonts.Add(font);
        }

        /// <summary>Removes the runtime font from project assets again (so play mode doesn't leave it in them).</summary>
        public static void RemoveRuntimeFallbacks()
        {
            if (cjk == null) return;
            try
            {
                var global = TMP_Settings.fallbackFontAssets;
                if (global != null) { global.Remove(cjk); foreach (var x in extras) global.Remove(x); }
                var emojiList = TMP_Settings.emojiFallbackTextAssets;
                if (emojiList != null && colorEmoji != null) emojiList.Remove(colorEmoji);
            }
            catch (Exception) { }
            foreach (var f in patchedFonts)
                if (f != null && f.fallbackFontAssetTable != null)
                {
                    f.fallbackFontAssetTable.Remove(cjk);
                    foreach (var x in extras) f.fallbackFontAssetTable.Remove(x);
                }
            extras.Clear();
            patchedFonts.Clear();
            cjkTried = false;
            cjk = null;
        }

        // Colour emoji like in Ollama's own window: Windows' Segoe UI Emoji rendered in colour (TextCore's COLOR
        // mode, RGBA atlas, drawn with TMP's sprite shader and never tinted by the text colour), put first in
        // TMP's emoji fallback list, which is searched before the normal fonts for emoji characters. If any of
        // that isn't available, the one-colour Segoe UI Emoji in the normal fallbacks still draws them.
        static void SetUpColorEmoji()
        {
            try
            {
                if (Shader.Find("TextMeshPro/Sprite") == null)
                {
                    Debug.LogWarning("[Fonts] TMP's sprite shader isn't in this build: emoji stay one colour.");
                    return;
                }
                string fontsDir = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
                string path = string.IsNullOrEmpty(fontsDir) ? null : Path.Combine(fontsDir, "seguiemj.ttf");
                if (path == null || !File.Exists(path)) return;
                colorEmoji = TMP_FontAsset.CreateFontAsset(path, 0, 64, 4, GlyphRenderMode.COLOR, 1024, 1024);
                if (colorEmoji == null) return;
                colorEmoji.name = "Segoe UI Emoji (colour, runtime)";
                var list = TMP_Settings.emojiFallbackTextAssets;
                if (list == null) TMP_Settings.emojiFallbackTextAssets = list = new List<TMP_Asset>();
                if (!list.Contains(colorEmoji)) list.Insert(0, colorEmoji);
                Debug.Log("[Fonts] Colour emoji from " + path);
            }
            catch (Exception e)
            {
                colorEmoji = null;
                Debug.LogWarning("[Fonts] Colour emoji unavailable (" + e.Message + "): emoji stay one colour.");
            }
        }

        // Font file in C:\Windows\Fonts first (reliable), otherwise ask Windows for the family by name.
        static TMP_FontAsset Load(string family, string fileName, int faceIndex)
        {
            try
            {
                string fontsDir = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
                string path = string.IsNullOrEmpty(fontsDir) ? null : Path.Combine(fontsDir, fileName);
                TMP_FontAsset font = null;
                if (path != null && File.Exists(path))
                    font = TMP_FontAsset.CreateFontAsset(path, faceIndex, 90, 9, GlyphRenderMode.SDFAA, 1024, 1024);
                if (font == null)
                    font = TMP_FontAsset.CreateFontAsset(family, "Regular");
                if (font != null)
                {
                    font.name = family + " (runtime)";
                    Debug.Log("[Fonts] Loaded " + family + (path != null && File.Exists(path) ? " from " + path : ""));
                }
                return font;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Fonts] Couldn't load " + family + ": " + e.Message);
                return null;
            }
        }
    }
}
