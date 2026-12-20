#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
#define WDS_WINDOWS
#endif

using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace WindowsDesktopScene
{
    /// <summary>
    /// Launches a real Windows program (by default Windows PowerShell) when its desktop or taskbar icon is clicked.
    /// Uses ShellExecute through P/Invoke, the same way Explorer starts programs.
    /// </summary>
    [RequireComponent(typeof(DesktopObject))]
    public class AppLauncher : MonoBehaviour
    {
        [Tooltip("Program to run. Found through the PATH / App Paths, like the Run dialog.")]
        public string fileName = "powershell.exe";
        public string arguments = "";
        [Tooltip("Start folder. Leave empty for your user folder (C:\\Users\\<you>).")]
        public string workingDirectory = "";
        [Tooltip("Ignore repeat clicks within this many seconds, so one click opens one window.")]
        public float cooldown = 1f;

        float lastLaunch = -10f;

        void Awake() { GetComponent<DesktopObject>().Clicked += Launch; }

        public void Launch()
        {
            if (Time.unscaledTime - lastLaunch < cooldown) return;
            lastLaunch = Time.unscaledTime;

            string dir = string.IsNullOrEmpty(workingDirectory)
                ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
                : Environment.ExpandEnvironmentVariables(workingDirectory);
#if WDS_WINDOWS
            IntPtr result = ShellExecuteW(IntPtr.Zero, "open", fileName, string.IsNullOrEmpty(arguments) ? null : arguments, dir, 1 /* SW_SHOWNORMAL */);
            if (result.ToInt64() <= 32)
                Debug.LogWarning("[App Launcher] Windows couldn't start " + fileName + " (code " + result.ToInt64() + ").");
#else
            Debug.LogWarning("[App Launcher] Launching " + fileName + " only works on Windows.");
#endif
        }

#if WDS_WINDOWS
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr ShellExecuteW(IntPtr hwnd, string lpOperation, string lpFile, string lpParameters, string lpDirectory, int nShowCmd);
#endif
    }
}
