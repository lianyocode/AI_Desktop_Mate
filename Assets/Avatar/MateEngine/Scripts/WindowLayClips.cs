using System.Collections.Generic;
using UnityEngine;

namespace WindowsDesktopScene
{
    /// <summary>
    /// The window-lay animations the avatar picks from when it lies down on a window (one at random each
    /// time). The Animator controller plays <see cref="baseClip"/> in its WindowSit state; at runtime it is
    /// swapped for the picked clip. Edit the list in the Inspector (Resources/MateEngineWindowLays.asset)
    /// to drop clips that don't look right.
    /// </summary>
    [CreateAssetMenu(fileName = "MateEngineWindowLays", menuName = "Windows Desktop Scene/Window Lay Clips")]
    public class WindowLayClips : ScriptableObject
    {
        public const string ResourcePath = "MateEngineWindowLays";

        [Tooltip("The clip the controller's WindowSit blend tree uses for lying (it gets replaced).")]
        public AnimationClip baseClip;

        [Tooltip("Window-lay animations to pick from at random.")]
        public List<AnimationClip> clips = new List<AnimationClip>();

        [Tooltip("The clip the controller's Sitting state (sitting on the taskbar) uses (it gets replaced).")]
        public AnimationClip taskbarSitBase;

        [Tooltip("Taskbar-sitting animations to pick from at random.")]
        public List<AnimationClip> taskbarSitClips = new List<AnimationClip>();
    }
}
