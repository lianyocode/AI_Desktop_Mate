using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace WindowsDesktopScene
{
    /// <summary>
    /// Runtime control of URP's Screen Space Ambient Occlusion renderer feature (ProjectBootstrap adds it to
    /// the renderer): Off, Low or High, as chosen in the Esc menu. Off disables the feature, so it costs nothing.
    /// Low and High change the feature's quality settings, which URP keeps internal, so they're set by
    /// reflection; if that ever fails (a URP update renamed them) the effect still turns on and off.
    /// </summary>
    public static class AmbientOcclusion
    {
        public static readonly string[] Names = { "Off", "Low", "High" };

        // Enum values in URP's ScreenSpaceAmbientOcclusionSettings.
        const int SamplesHigh = 0, SamplesLow = 2;        // AOSampleOption: High (12), Medium (8), Low (4)
        const int BlurHigh = 0, BlurMedium = 1;           // BlurQualityOptions: High (bilateral), Medium (gaussian), Low
        const int NormalsLow = 0, NormalsMedium = 1;      // NormalQuality: Low, Medium, High

        static readonly string[] QualityFields = { "Downsample", "Samples", "BlurQuality", "NormalSamples" };
        static FieldInfo settingsField;
        static bool warned;

        // The values each feature had before the first change, so the editor can put them back after Play.
        class Original { public bool active; public object[] quality; }
        static readonly Dictionary<ScreenSpaceAmbientOcclusion, Original> originals = new Dictionary<ScreenSpaceAmbientOcclusion, Original>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { originals.Clear(); warned = false; }

        /// <summary>True if the renderer has the ambient occlusion feature (else the setting does nothing).</summary>
        public static bool Available => Resources.FindObjectsOfTypeAll<ScreenSpaceAmbientOcclusion>().Length > 0;

        /// <summary>0 Off, 1 Low, 2 High.</summary>
        public static void Apply(int level)
        {
            foreach (var feature in Resources.FindObjectsOfTypeAll<ScreenSpaceAmbientOcclusion>())
            {
                if (feature == null) continue;
                Remember(feature);
                feature.SetActive(level > 0);
                if (level > 0) SetQuality(feature, level >= 2);
            }
        }

        /// <summary>Puts the features back as they were (the editor calls this when Play stops, so the
        /// project's renderer asset isn't left changed).</summary>
        public static void Restore()
        {
            foreach (var pair in originals)
            {
                if (pair.Key == null) continue;
                pair.Key.SetActive(pair.Value.active);
                var settings = Settings(pair.Key);
                if (settings == null || pair.Value.quality == null) continue;
                for (int i = 0; i < QualityFields.Length; i++)
                {
                    var f = settings.GetType().GetField(QualityFields[i], BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    if (f != null && pair.Value.quality[i] != null) f.SetValue(settings, pair.Value.quality[i]);
                }
            }
            originals.Clear();
        }

        static void Remember(ScreenSpaceAmbientOcclusion feature)
        {
            if (originals.ContainsKey(feature)) return;
            var original = new Original { active = feature.isActive };
            var settings = Settings(feature);
            if (settings != null)
            {
                original.quality = new object[QualityFields.Length];
                for (int i = 0; i < QualityFields.Length; i++)
                {
                    var f = settings.GetType().GetField(QualityFields[i], BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    original.quality[i] = f?.GetValue(settings);
                }
            }
            originals[feature] = original;
        }

        // Low: half-resolution, 4 samples, gaussian blur. High: full resolution, 12 samples, bilateral blur.
        static void SetQuality(ScreenSpaceAmbientOcclusion feature, bool high)
        {
            try
            {
                var settings = Settings(feature);
                if (settings == null) throw new MissingFieldException("ScreenSpaceAmbientOcclusion", "m_Settings");
                Set(settings, "Downsample", !high);
                SetEnum(settings, "Samples", high ? SamplesHigh : SamplesLow);
                SetEnum(settings, "BlurQuality", high ? BlurHigh : BlurMedium);
                SetEnum(settings, "NormalSamples", high ? NormalsMedium : NormalsLow);
            }
            catch (Exception e)
            {
                if (warned) return;
                warned = true;
                Debug.LogWarning("[Ambient Occlusion] Couldn't change the quality (on/off still works): " + e.Message);
            }
        }

        static object Settings(ScreenSpaceAmbientOcclusion feature)
        {
            if (settingsField == null)
                settingsField = typeof(ScreenSpaceAmbientOcclusion).GetField("m_Settings", BindingFlags.Instance | BindingFlags.NonPublic);
            return settingsField?.GetValue(feature); // a class, so changes to it reach the feature
        }

        static void Set(object settings, string name, object value)
        {
            var f = settings.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (f == null) throw new MissingFieldException(settings.GetType().Name, name);
            f.SetValue(settings, value);
        }

        static void SetEnum(object settings, string name, int value)
        {
            var f = settings.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (f == null) throw new MissingFieldException(settings.GetType().Name, name);
            f.SetValue(settings, Enum.ToObject(f.FieldType, value));
        }
    }
}
