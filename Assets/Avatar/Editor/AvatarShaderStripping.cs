using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.Rendering;
using UnityEngine;
using UnityEngine.Rendering;

namespace WindowsDesktopScene.EditorTools
{
    /// <summary>
    /// Shortens builds by compiling only the avatar-shader variants your avatars actually use.
    ///
    /// The VRM shaders (MToon10, UniUnlit) are Always Included because avatars load at runtime, and
    /// their material options (alpha mode, normal map, emission, rim, outline...) are multi_compile
    /// keywords, so normally every combination is compiled for every lighting variant. Before each
    /// build this loads every .vrm in the avatars folder, records which combinations its materials
    /// use, and strips the other combinations from the build. URP's own lighting/shadow variants are
    /// untouched.
    ///
    /// Safe by default: with no avatars, or if any avatar fails to load, nothing is stripped. A .vrm
    /// added after the build still shows, but a material option no avatar used at build time falls
    /// back to the nearest compiled variant (for example, no emission) until you build again.
    /// </summary>
    public class AvatarShaderStripping : IPreprocessBuildWithReport, IPreprocessShaders, IPostprocessBuildWithReport
    {
        public int callbackOrder => 10;

        // The keywords each avatar shader uses for material options (from the shaders' #pragma lines).
        static readonly Dictionary<string, string[]> MaterialKeywords = new Dictionary<string, string[]>
        {
            ["VRM10/Universal Render Pipeline/MToon10"] = new[]
            {
                "_ALPHATEST_ON", "_ALPHABLEND_ON", "_NORMALMAP", "_MTOON_EMISSIVEMAP",
                "_MTOON_RIMMAP", "_MTOON_PARAMETERMAP", "_MTOON_OUTLINE_WORLD", "_MTOON_OUTLINE_SCREEN",
            },
            ["UniGLTF/UniUnlit"] = new[] { "_ALPHATEST_ON", "_ALPHABLEND_ON", "_VERTEXCOL_MUL" },
        };

        // shader name -> keyword combinations used ("" = none). null: don't strip.
        static Dictionary<string, HashSet<string>> used;
        static int kept, removed;

        // ================================================================== build hooks

        public void OnPreprocessBuild(BuildReport report)
        {
            kept = removed = 0;
            used = Collect(out string summary);
            Debug.Log("[Avatar shaders] " + summary);
        }

        public void OnPostprocessBuild(BuildReport report)
        {
            if (used != null)
                Debug.Log($"[Avatar shaders] Compiled {kept} avatar-shader variants and skipped {removed} that no avatar uses.");
            used = null;
        }

        public void OnProcessShader(Shader shader, ShaderSnippetData snippet, IList<ShaderCompilerData> data)
        {
            if (used == null || shader == null || data.Count == 0) return;
            if (!MaterialKeywords.TryGetValue(shader.name, out var universe)) return;

            // Material keywords that exist in this pass: whichever appear in any of its variants
            // (the shadow pass, for example, only has the alpha ones).
            var passKeywords = new HashSet<string>();
            foreach (var variant in data)
                foreach (var k in variant.shaderKeywordSet.GetShaderKeywords())
                    if (Array.IndexOf(universe, k.name) >= 0) passKeywords.Add(k.name);

            // The combinations to keep, as seen from this pass. The plain variant is always kept.
            var allowed = new HashSet<string> { "" };
            if (used.TryGetValue(shader.name, out var combos))
                foreach (var combo in combos)
                    allowed.Add(Key(combo.Split(' ').Where(passKeywords.Contains)));

            for (int i = data.Count - 1; i >= 0; i--)
            {
                var names = data[i].shaderKeywordSet.GetShaderKeywords().Select(k => k.name).Where(passKeywords.Contains);
                if (allowed.Contains(Key(names))) kept++;
                else
                {
                    data.RemoveAt(i);
                    removed++;
                }
            }
        }

        // ================================================================== collecting

        [MenuItem("Tools/Windows Desktop Scene/Show Avatar Shader Variants")]
        static void ShowVariants()
        {
            var result = Collect(out string summary);
            Debug.Log("[Avatar shaders] " + summary);
            if (result == null) return;
            foreach (var pair in result)
                Debug.Log("[Avatar shaders] " + pair.Key + ":\n  " + string.Join("\n  ", pair.Value.Select(c => c.Length == 0 ? "(no options)" : c)));
        }

        // Loads each avatar (without showing it) and records its materials' keyword combinations.
        static Dictionary<string, HashSet<string>> Collect(out string summary)
        {
            string folder = AvatarsFolder();
            var files = folder != null ? Directory.GetFiles(folder, "*.vrm") : new string[0];
            if (files.Length == 0)
            {
                summary = "No .vrm avatars found next to the project, so all avatar-shader variants will be built.";
                return null;
            }

            var result = new Dictionary<string, HashSet<string>>();
            foreach (var path in files)
            {
                UniVRM10.Vrm10Instance instance = null;
                try
                {
                    var task = UniVRM10.Vrm10.LoadPathAsync(path,
                        canLoadVrm0X: true,
                        showMeshes: false,
                        awaitCaller: new UniGLTF.ImmediateCaller(),
                        materialGenerator: UniVRM10.Vrm10MaterialDescriptorGeneratorUtility.GetValidVrm10MaterialDescriptorGenerator());
                    if (!task.IsCompleted)
                    {
                        summary = "Couldn't read " + Path.GetFileName(path) + " during the build, so all avatar-shader variants will be built.";
                        return null;
                    }
                    instance = task.Result;
                    if (instance == null)
                    {
                        summary = Path.GetFileName(path) + " couldn't be loaded, so all avatar-shader variants will be built.";
                        return null;
                    }

                    foreach (var renderer in instance.GetComponentsInChildren<Renderer>(true))
                        foreach (var material in renderer.sharedMaterials)
                        {
                            if (material == null || material.shader == null) continue;
                            if (!MaterialKeywords.TryGetValue(material.shader.name, out var universe)) continue;
                            if (!result.TryGetValue(material.shader.name, out var set)) result[material.shader.name] = set = new HashSet<string>();
                            set.Add(Key(material.shaderKeywords.Where(k => Array.IndexOf(universe, k) >= 0)));
                        }
                }
                catch (Exception e)
                {
                    summary = "Couldn't read " + Path.GetFileName(path) + " (" + e.Message + "), so all avatar-shader variants will be built.";
                    return null;
                }
                finally
                {
                    if (instance != null) UnityEngine.Object.DestroyImmediate(instance.gameObject);
                }
            }

            int combos = result.Values.Sum(s => s.Count);
            summary = $"Read {files.Length} avatar(s) in {folder}: {combos} material combination(s) used. Other combinations will be left out of the build.";
            return result;
        }

        // Same places the app looks (in the editor: next to the project).
        static string AvatarsFolder()
        {
            string project = Path.GetDirectoryName(Application.dataPath);
            foreach (var name in new[] { "avatars", "avatar" })
            {
                string dir = Path.Combine(project, name);
                if (Directory.Exists(dir)) return dir;
            }
            return null;
        }

        static string Key(IEnumerable<string> keywords) => string.Join(" ", keywords.Distinct().OrderBy(k => k, StringComparer.Ordinal));
    }
}
