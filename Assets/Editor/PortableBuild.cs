
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;
using System.IO;

public static class PortableBuild
{
    [MenuItem("Build/Portable Windows Build")]
    public static void BuildWindows()
    {
        // Automatically detect Unity project root
        string projectRoot =
            Directory.GetParent(Application.dataPath).FullName;

        // Portable output path relative to project root
        string buildFolder = Path.Combine(
            projectRoot,
            "Builds",
            "Windows"
        );

        Directory.CreateDirectory(buildFolder);

        string exeName = Application.productName + ".exe";

        string buildPath = Path.Combine(
            buildFolder,
            exeName
        );

        // Collect enabled scenes
        var scenes = new System.Collections.Generic.List<string>();

        foreach (var scene in EditorBuildSettings.scenes)
        {
            if (scene.enabled)
                scenes.Add(scene.path);
        }

        if (scenes.Count == 0)
        {
            Debug.LogError("No enabled scenes in Build Settings!");
            return;
        }

        // Build Windows x64
        BuildPlayerOptions options = new BuildPlayerOptions
        {
            scenes = scenes.ToArray(),
            locationPathName = buildPath,
            target = BuildTarget.StandaloneWindows64,
            options = BuildOptions.None
        };

        BuildReport report = BuildPipeline.BuildPlayer(options);

        if (report.summary.result == BuildResult.Succeeded)
        {
            Debug.Log(
                "Portable build successful: " + buildPath
            );

            EditorUtility.RevealInFinder(buildFolder);
        }
        else
        {
            Debug.LogError("Build failed: " + report.summary.result);
        }
    }
}
