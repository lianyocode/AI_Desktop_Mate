using UnityEngine;

namespace WindowsDesktopScene.FileBrowsing
{
    public enum ShortcutTarget { ThisPC, Documents, RecycleBin, Terminal, AIChat, Search }

    /// <summary>Opens (or restores) a 3D window when its desktop icon is clicked: file browser, search, terminal or AI chat.</summary>
    [RequireComponent(typeof(DesktopObject))]
    public class DesktopShortcut : MonoBehaviour
    {
        public ShortcutTarget target;

        void Awake() { GetComponent<DesktopObject>().Clicked += OnClicked; }

        void OnClicked()
        {
            if (FileBrowser.Instance != null) FileBrowser.Instance.Open(target);
            else Debug.LogWarning("[File Browser] No FileBrowser in the scene. Rebuild the scene.");
        }
    }
}
