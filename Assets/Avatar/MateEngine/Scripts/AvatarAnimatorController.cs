using System.Collections;
using System.Collections.Generic;
using UnityEngine;
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
using NAudio.CoreAudioApi;
#endif

namespace WindowsDesktopScene
{
    /// <summary>
    /// Port of Mate Engine's AvatarAnimatorController. It drives the "MateEngineAvatarAnimator" Animator
    /// controller (in a Resources folder) on the avatar that <see cref="DesktopAvatar"/> loads:
    /// - cycles through the idle animations (IdleIndex) every few seconds,
    /// - shows the drag animation while the avatar is dragged or dropping back onto the taskbar,
    /// - dances (DanceIndex) while one of the <see cref="allowedApps"/> is playing sound (Windows only).
    /// DesktopAvatar adds this component to the loaded model and calls <see cref="Bind"/>.
    /// </summary>
    [DisallowMultipleComponent]
    public class AvatarAnimatorController : MonoBehaviour
    {
        /// <summary>Resources path of the Animator controller ported from Mate Engine.</summary>
        public const string ControllerResource = "MateEngineAvatarAnimator";

        [Header("References (set by DesktopAvatar)")]
        public Animator animator;
        public DesktopAvatar avatar;

        [Header("Idle")]
        [Tooltip("How many idle animations the controller's idle blend tree holds.")]
        public int totalIdleAnimations = 20;
        [Tooltip("Seconds before switching to the next idle animation.")]
        public float IDLE_SWITCH_TIME = 10f;
        [Tooltip("Seconds the blend to the next idle takes.")]
        public float IDLE_TRANSITION_TIME = 1f;

        [Header("Dancing")]
        public bool enableDancing = true;
        [Tooltip("How many dances the controller's dance blend tree holds.")]
        public int DANCE_CLIP_COUNT = 14;
        [Tooltip("Switch to another dance every DANCE_SWITCH_TIME seconds while dancing.")]
        public bool enableDanceSwitch = false;
        public float DANCE_SWITCH_TIME = 15f;
        public float DANCE_TRANSITION_TIME = 2f;
        [Tooltip("How loud (peak, 0 to 1) an app must be for the avatar to dance.")]
        [Range(0f, 1f)] public float SOUND_THRESHOLD = 0.2f;
        [Tooltip("Process names (start of the name, any case) whose sound makes the avatar dance. Empty = any app.")]
        public List<string> allowedApps = new List<string>
        {
            "Spotify", "cloudmusic", "QQMusic", "KuGou", "KwMusic", "foobar2000", "MusicBee", "AIMP",
            "AppleMusic", "iTunes", "Music.UI", "Microsoft.Media.Player", "vlc", "TIDAL", "Deezer"
        };

        [Header("Lying down")]
        [Tooltip("Slots of the controller's WindowSit blend tree (WindowSitIndex) that hold the window-lay animation.")]
        public int[] windowLaySlots = { 10, 12 };
        [Tooltip("WindowSit blend-tree slots that are sitting poses (legs dangling over the window's edge).")]
        public int[] windowSitSlots = { 0, 1, 2, 3, 4, 5, 11 };

        [Header("Dancing to the beat")]
        [Tooltip("While dancing to music, switch to another dance on a strong beat after this many seconds.")]
        public bool switchDanceOnBeat = true;
        public float beatSwitchSeconds = 20f;
        [Tooltip("A beat is a peak this many times above the recent average loudness.")]
        public float beatSensitivity = 1.35f;

        [Header("Character")]
        [Tooltip("Use the male (husbando) versions of the idle and dance animations.")]
        public bool enableHusbandoMode = false;

        [Header("State (read only)")]
        public bool isDragging;
        public bool isDancing;
        public bool isIdle;

        static readonly int danceIndexParam = Animator.StringToHash("DanceIndex");
        static readonly int isIdleParam = Animator.StringToHash("isIdle");
        static readonly int isDraggingParam = Animator.StringToHash("isDragging");
        static readonly int isDancingParam = Animator.StringToHash("isDancing");
        static readonly int idleIndexParam = Animator.StringToHash("IdleIndex");
        static readonly int isMaleParam = Animator.StringToHash("isMale");
        static readonly int isFemaleParam = Animator.StringToHash("isFemale");
        static readonly int isWindowSitParam = Animator.StringToHash("isWindowSit");
        static readonly int windowSitIndexParam = Animator.StringToHash("WindowSitIndex");
        static readonly int isSleepingParam = Animator.StringToHash("IsSleeping");
        static readonly int isSittingParam = Animator.StringToHash("isSitting");

        /// <summary>Sitting (on a window's edge or on the taskbar); IsLying is also true then (she rests on a surface).</summary>
        public bool IsSitting { get; private set; }
        int lastSitSlot = -1;

        /// <summary>0..1, jumps to 1 on each beat of the music she dances to and fades quickly.</summary>
        public float BeatPulse { get; private set; }
        /// <summary>0..1, the music's recent loudness while she dances to it.</summary>
        public float MusicLevel { get; private set; }
        float beatAverage, lastPeak, lastBeatTime, beatSwitchWaitFrom = -1f;
        static readonly int walkLeftParam = Animator.StringToHash("WalkLeft");
        static readonly int walkRightParam = Animator.StringToHash("WalkRight");
        static readonly int headpatParam = Animator.StringToHash("Headpat");
        static readonly int intimeParam = Animator.StringToHash("IntimeRegion");

        // Touch reactions (Mate Engine's "Head" and "Intimate Down" regions): the bool stays on until then.
        float headpatUntil = -1f, intimeUntil = -1f;

        /// <summary>True while lying down (window lay or sleeping).</summary>
        public bool IsLying { get; private set; }

        /// <summary>Lying down asleep (the Sleeping state), not in a window-lay pose.</summary>
        public bool IsAsleep { get; private set; }
        /// <summary>-1 walking left, +1 walking right, 0 not walking.</summary>
        public int WalkDirection { get; private set; }
        float manualDanceUntil = -1f;   // a dance started from the menu plays until then

        // Random window-lay animations: an override controller swaps the controller's lay clip for one
        // picked from Resources/MateEngineWindowLays.asset (WindowLayClips) each time it lies down.
        AnimatorOverrideController layOverride;
        WindowLayClips layClips;
        AnimationClip lastLay, lastTaskbarSit;
        bool musicPlaying;

        Coroutine soundCheckCoroutine, idleTransitionCoroutine, danceTransitionCoroutine;
        float idleTimer, danceTimer, dragLockTimer;
        int idleState, danceState;
        int ownProcessId;

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        MMDeviceEnumerator enumerator;
        MMDevice defaultDevice;
#endif

        /// <summary>Connects this controller to the avatar's Animator and its DesktopAvatar.</summary>
        public void Bind(Animator target, DesktopAvatar owner)
        {
            animator = target;
            avatar = owner;
            SetUpLayOverride();
            ApplyGender();
        }

        void OnEnable()
        {
            if (animator == null) animator = GetComponent<Animator>();
            ownProcessId = System.Diagnostics.Process.GetCurrentProcess().Id;
            OpenAudio();
            ApplyGender();
            soundCheckCoroutine = StartCoroutine(CheckSoundContinuously());
        }

        void OnDisable() => CleanupAudioResources();
        void OnDestroy() => CleanupAudioResources();

        bool Ready => animator != null && animator.isActiveAndEnabled && animator.runtimeAnimatorController != null;

        void ApplyGender()
        {
            if (!Ready) return;
            animator.SetFloat(isFemaleParam, enableHusbandoMode ? 0f : 1f);
            animator.SetFloat(isMaleParam, enableHusbandoMode ? 1f : 0f);
        }

        void Update()
        {
            if (!Ready) return;
            ApplyGender();

            // Dragging: while the avatar is held, or dropping back onto the taskbar after a drag.
            bool held = avatar != null && avatar.IsHeld;
            if (held)
            {
                if (!isDragging) SetDragging(true);
                dragLockTimer = 0.30f; // hold the drag pose a moment after letting go, like Mate Engine
                if (isDancing) { manualDanceUntil = -1f; SetDancing(false); }
                if (WalkDirection != 0) StopWalking();
                if (intimeUntil > 0f) { intimeUntil = -1f; animator.SetBool(intimeParam, false); }
            }
            else if (isDragging)
            {
                dragLockTimer -= Time.deltaTime;
                if (dragLockTimer <= 0f) SetDragging(false);
            }

            // Next idle animation every IDLE_SWITCH_TIME seconds, blended over IDLE_TRANSITION_TIME.
            idleTimer += Time.deltaTime;
            if (idleTimer > IDLE_SWITCH_TIME && totalIdleAnimations > 0)
            {
                idleTimer = 0f;
                int next = (idleState + 1) % totalIdleAnimations;
                if (idleTransitionCoroutine != null) StopCoroutine(idleTransitionCoroutine);
                idleTransitionCoroutine = null;
                if (next == 0) animator.SetFloat(idleIndexParam, 0f);
                else idleTransitionCoroutine = StartCoroutine(SmoothTransition(idleIndexParam, next, IDLE_TRANSITION_TIME));
                idleState = next;
            }
            UpdateIdleStatus();

            // Touch reactions end after their time.
            if (headpatUntil > 0f && Time.time >= headpatUntil) { headpatUntil = -1f; animator.SetBool(headpatParam, false); }
            if (intimeUntil > 0f && Time.time >= intimeUntil) { intimeUntil = -1f; animator.SetBool(intimeParam, false); }

            // A dance from the menu ends after its time (unless music keeps it going).
            if (manualDanceUntil > 0f && Time.time >= manualDanceUntil)
            {
                manualDanceUntil = -1f;
                if (isDancing && !musicPlaying) SetDancing(false);
            }

            UpdateBeat();

            // Next dance every DANCE_SWITCH_TIME seconds (if enabled).
            if (isDancing && enableDanceSwitch && DANCE_CLIP_COUNT > 0 && !(switchDanceOnBeat && musicPlaying))
            {
                danceTimer += Time.deltaTime;
                if (danceTimer > DANCE_SWITCH_TIME)
                {
                    danceTimer = 0f;
                    int next = (danceState + 1) % DANCE_CLIP_COUNT;
                    if (danceTransitionCoroutine != null) StopCoroutine(danceTransitionCoroutine);
                    danceTransitionCoroutine = null;
                    if (next == 0) animator.SetFloat(danceIndexParam, 0f);
                    else danceTransitionCoroutine = StartCoroutine(SmoothTransition(danceIndexParam, next, DANCE_TRANSITION_TIME));
                    danceState = next;
                }
            }
        }

        void SetDragging(bool value)
        {
            isDragging = value;
            animator.SetBool(isDraggingParam, value);
        }

        void UpdateIdleStatus()
        {
            bool inIdle = animator.GetCurrentAnimatorStateInfo(0).IsName("Idle");
            if (isIdle != inIdle)
            {
                isIdle = inIdle;
                animator.SetBool(isIdleParam, isIdle);
            }
        }

        IEnumerator SmoothTransition(int param, int target, float duration)
        {
            float elapsed = 0f, start = animator.GetFloat(param);
            while (elapsed < duration && animator != null)
            {
                elapsed += Time.deltaTime;
                animator.SetFloat(param, Mathf.Lerp(start, target, elapsed / duration));
                yield return null;
            }
            if (animator != null) animator.SetFloat(param, target);
        }

        // ------------------------------------------------------------------ actions (avatar menu, DesktopAvatar)

        /// <summary>Plays one random dance (from the dance blend tree's slots) for about 'seconds'.</summary>
        public void PlayRandomDance(float seconds)
        {
            if (!Ready) return;
            ClearReactions();
            StandUp();
            StopWalking();
            int count = Mathf.Max(1, DANCE_CLIP_COUNT);
            int pick = Random.Range(0, count);
            if (isDancing && count > 1 && pick == danceState) pick = (pick + 1) % count; // a different one
            if (danceTransitionCoroutine != null) { StopCoroutine(danceTransitionCoroutine); danceTransitionCoroutine = null; }
            danceState = pick;
            danceTimer = 0f;
            isDancing = true;
            manualDanceUntil = Time.time + seconds;
            animator.SetFloat(danceIndexParam, pick);
            animator.SetBool(isDancingParam, true);
        }

        /// <summary>Walks left (-1) or right (+1) until StopWalking. DesktopAvatar moves the avatar.</summary>
        public void Walk(int direction)
        {
            if (!Ready) return;
            StandUp();
            ClearReactions();
            if (isDancing) { manualDanceUntil = -1f; SetDancing(false); }
            WalkDirection = direction < 0 ? -1 : 1;
            animator.SetBool(walkLeftParam, WalkDirection < 0);
            animator.SetBool(walkRightParam, WalkDirection > 0);
        }

        static readonly int isTalkingParam = Animator.StringToHash("isTalking");

        /// <summary>Mate Engine's isTalking (the Speak layer) while the avatar is answering in the chat.</summary>
        public void SetTalking(bool talking)
        {
            if (Ready) animator.SetBool(isTalkingParam, talking);
        }

        static readonly int hideLeftParam = Animator.StringToHash("HideLeft");
        static readonly int hideRightParam = Animator.StringToHash("HideRight");
        static readonly int hideLeftState = Animator.StringToHash("Hide Left");
        static readonly int hideRightState = Animator.StringToHash("Hide Right");

        /// <summary>-1 hiding to the left (her body off to the left, peeking out to the right), 1 to the right, 0 not hiding.</summary>
        public int HideSide { get; private set; }

        /// <summary>Hides to the left (-1) or right (1) and peeks out (Mate Engine's PET_HIDE_SHOW_LOOP clips), or
        /// stops (0). Mate Engine only enters these states from a drag; here the body layer goes there directly,
        /// and when the hide ends the controller's own way out (Drag, then Idle) brings her back.</summary>
        public void Hide(int side)
        {
            if (!Ready) return;
            side = side < 0 ? -1 : side > 0 ? 1 : 0;
            if (side == HideSide) return;
            if (side != 0)
            {
                StandUp();
                ClearReactions();
                StopWalking();
                if (isDancing) { manualDanceUntil = -1f; SetDancing(false); }
            }
            HideSide = side;
            animator.SetBool(hideLeftParam, side < 0);
            animator.SetBool(hideRightParam, side > 0);
            if (side == 0) return;
            int state = side < 0 ? hideLeftState : hideRightState;
            for (int layer = 0; layer < animator.layerCount; layer++)
                if (animator.HasState(layer, state)) { animator.CrossFadeInFixedTime(state, 0.35f, layer); break; }
        }

        public void StopWalking()
        {
            WalkDirection = 0;
            if (!Ready) return;
            animator.SetBool(walkLeftParam, false);
            animator.SetBool(walkRightParam, false);
        }

        /// <summary>Lies down: sleeping, or the window-lay pose (a random one of windowLaySlots).</summary>
        public void LieDown(bool sleep)
        {
            if (!Ready) return;
            StopWalking();
            ClearReactions();
            if (isDancing) { manualDanceUntil = -1f; SetDancing(false); }
            IsLying = true;
            IsAsleep = sleep;
            IsSitting = false;
            animator.SetBool(isSittingParam, false);
            if (sleep)
            {
                animator.SetBool(isWindowSitParam, false);
                animator.SetBool(isSleepingParam, true);
            }
            else
            {
                PickWindowLay();
                int slot = windowLaySlots != null && windowLaySlots.Length > 0
                    ? windowLaySlots[Random.Range(0, windowLaySlots.Length)] : 10;
                animator.SetFloat(windowSitIndexParam, slot);
                animator.SetBool(isSleepingParam, false);
                animator.SetBool(isWindowSitParam, true);
            }
        }

        /// <summary>Sits down: on a window's edge (one of windowSitSlots of the WindowSit blend tree, legs
        /// dangling), or on the taskbar (Mate Engine's taskbar-sit state, isSitting).</summary>
        public void SitDown(bool onWindow)
        {
            if (!Ready) return;
            StopWalking();
            ClearReactions();
            if (isDancing) { manualDanceUntil = -1f; SetDancing(false); }
            IsLying = true;
            IsAsleep = false;
            IsSitting = true;
            animator.SetBool(isSleepingParam, false);
            if (onWindow)
            {
                int slot = 0;
                if (windowSitSlots != null && windowSitSlots.Length > 0)
                {
                    slot = windowSitSlots[Random.Range(0, windowSitSlots.Length)];
                    if (slot == lastSitSlot && windowSitSlots.Length > 1) slot = windowSitSlots[(System.Array.IndexOf(windowSitSlots, slot) + 1) % windowSitSlots.Length];
                }
                lastSitSlot = slot;
                animator.SetFloat(windowSitIndexParam, slot);
                animator.SetBool(isSittingParam, false);
                animator.SetBool(isWindowSitParam, true);
            }
            else
            {
                PickTaskbarSit();
                animator.SetBool(isWindowSitParam, false);
                animator.SetBool(isSittingParam, true);
            }
        }

        void SetUpLayOverride()
        {
            layOverride = null;
            layClips = Resources.Load<WindowLayClips>(WindowLayClips.ResourcePath);
            if (layClips == null || layClips.baseClip == null || animator == null || animator.runtimeAnimatorController == null) return;
            if (animator.runtimeAnimatorController is AnimatorOverrideController existing) layOverride = existing;
            else
            {
                layOverride = new AnimatorOverrideController(animator.runtimeAnimatorController) { name = "Mate Engine (window lays)" };
                animator.runtimeAnimatorController = layOverride;
            }
        }

        // Puts a random window-lay clip (a different one from last time, if there are several) in place of
        // the controller's lay clip.
        void PickWindowLay()
        {
            if (layOverride == null || layClips == null || layClips.clips == null) return;
            var options = new List<AnimationClip>();
            foreach (var c in layClips.clips) if (c != null) options.Add(c);
            if (options.Count == 0) return;
            if (options.Count > 1 && lastLay != null) options.Remove(lastLay);
            var pick = options[Random.Range(0, options.Count)];
            lastLay = pick;
            layOverride[layClips.baseClip] = pick;
            Debug.Log("[AvatarAnimator] Window lay: " + pick.name);
        }

        // Puts a random taskbar-sitting clip (a different one from last time) in place of the controller's
        // Sitting clip. The list is in Resources/MateEngineWindowLays.asset.
        void PickTaskbarSit()
        {
            if (layOverride == null || layClips == null || layClips.taskbarSitBase == null || layClips.taskbarSitClips == null) return;
            var options = new List<AnimationClip>();
            foreach (var c in layClips.taskbarSitClips) if (c != null) options.Add(c);
            if (options.Count == 0) return;
            if (options.Count > 1 && lastTaskbarSit != null) options.Remove(lastTaskbarSit);
            var pick = options[Random.Range(0, options.Count)];
            lastTaskbarSit = pick;
            layOverride[layClips.taskbarSitBase] = pick;
            Debug.Log("[AvatarAnimator] Taskbar sit: " + pick.name);
        }

        /// <summary>True when a touch reaction can play: like Mate Engine, only from the Idle state (not while
        /// dragged, dancing, walking or lying), or while one is already playing.</summary>
        public bool CanReact => Ready && !isDragging && !isDancing && WalkDirection == 0 && !IsLying
                                && (isIdle || ReactionPlaying);

        public bool ReactionPlaying => headpatUntil > 0f || intimeUntil > 0f;

        /// <summary>Head pat (Mate Engine's Headpat: PET_LAUGHING) for 'seconds'. False if it can't play now.</summary>
        public bool HeadPat(float seconds)
        {
            if (!CanReact) return false;
            if (intimeUntil > 0f) { intimeUntil = -1f; animator.SetBool(intimeParam, false); }
            headpatUntil = Time.time + Mathf.Max(0.5f, seconds);
            animator.SetBool(headpatParam, true);
            return true;
        }

        /// <summary>The shy reaction (Mate Engine's IntimeRegion: PET_POSE_3) for 'seconds'. False if it can't
        /// play now.</summary>
        public bool IntimeReaction(float seconds)
        {
            if (!CanReact) return false;
            if (headpatUntil > 0f) { headpatUntil = -1f; animator.SetBool(headpatParam, false); }
            intimeUntil = Time.time + Mathf.Max(0.5f, seconds);
            animator.SetBool(intimeParam, true);
            return true;
        }

        /// <summary>True when the base layer is in the state with this name (e.g. "Idle", "WindowSit").</summary>
        public bool InState(string stateName) => Ready && animator.GetCurrentAnimatorStateInfo(0).IsName(stateName);

        /// <summary>The avatar counts as male (Mate Engine's isMale float), as for its gender-specific regions.</summary>
        public bool IsMale => Ready ? animator.GetFloat(isMaleParam) > 0.5f : enableHusbandoMode;

        /// <summary>Sets Mate Engine's Headpat bool and keeps it on until StopHeadPat (no state checks: the
        /// caller does those, like Mate Engine's PetVoiceReactionHandler).</summary>
        public void HoldHeadPat()
        {
            if (!Ready) return;
            if (intimeUntil > 0f) { intimeUntil = -1f; animator.SetBool(intimeParam, false); }
            headpatUntil = Mathf.Infinity;
            animator.SetBool(headpatParam, true);
        }

        /// <summary>True while the head-pat animation is on.</summary>
        public bool HeadPatting => headpatUntil > 0f;

        /// <summary>Ends the head pat (back to Idle over Mate Engine's 1 s blend).</summary>
        public void StopHeadPat()
        {
            if (headpatUntil < 0f) return;
            headpatUntil = -1f;
            if (Ready) animator.SetBool(headpatParam, false);
        }

        void ClearReactions()
        {
            if (headpatUntil < 0f && intimeUntil < 0f) return;
            headpatUntil = intimeUntil = -1f;
            if (!Ready) return;
            animator.SetBool(headpatParam, false);
            animator.SetBool(intimeParam, false);
        }

        /// <summary>Gets up from lying down (if lying).</summary>
        public void StandUp()
        {
            if (!IsLying) return;
            IsLying = false;
            IsAsleep = false;
            IsSitting = false;
            if (!Ready) return;
            animator.SetBool(isSittingParam, false);
            animator.SetBool(isSleepingParam, false);
            animator.SetBool(isWindowSitParam, false);
        }

        // ------------------------------------------------------------------ dancing to music

        // ------------------------------------------------------------------ the beat

        // While she dances to music: the output's loudness every frame; a beat is a rising peak well above the
        // recent average. Beats make her bounce (DesktopAvatar reads BeatPulse) and, after beatSwitchSeconds,
        // a strong one switches to the next dance.
        void UpdateBeat()
        {
            BeatPulse = Mathf.MoveTowards(BeatPulse, 0f, Time.deltaTime * 7f);
            if (!isDancing || !musicPlaying)
            {
                MusicLevel = Mathf.MoveTowards(MusicLevel, 0f, Time.deltaTime);
                beatSwitchWaitFrom = -1f;
                return;
            }
            float peak = OutputPeak();
            beatAverage = Mathf.Lerp(beatAverage, peak, 1f - Mathf.Exp(-Time.deltaTime * 1.5f));
            MusicLevel = Mathf.Lerp(MusicLevel, Mathf.Clamp01(beatAverage * 2f), 1f - Mathf.Exp(-Time.deltaTime * 3f));
            bool rising = peak > lastPeak;
            lastPeak = peak;
            bool beat = rising && peak > 0.04f && peak > beatAverage * beatSensitivity + 0.01f && Time.time - lastBeatTime > 0.28f;
            if (!beat) return;
            lastBeatTime = Time.time;
            BeatPulse = Mathf.Clamp01((peak - beatAverage) / Mathf.Max(0.05f, beatAverage) + 0.5f);

            // Switch dances on a strong beat (to a neighbouring slot, so the blend passes no other dance).
            if (!switchDanceOnBeat || DANCE_CLIP_COUNT < 2 || Time.time < manualDanceUntil) return;
            if (beatSwitchWaitFrom < 0f) beatSwitchWaitFrom = Time.time;
            if (Time.time - beatSwitchWaitFrom < beatSwitchSeconds || peak < beatAverage * (beatSensitivity + 0.3f)) return;
            beatSwitchWaitFrom = Time.time;
            int next = danceState + 1 < DANCE_CLIP_COUNT ? danceState + 1 : danceState - 1;
            if (danceTransitionCoroutine != null) StopCoroutine(danceTransitionCoroutine);
            danceTransitionCoroutine = StartCoroutine(SmoothTransition(danceIndexParam, next, 0.5f));
            danceState = next;
        }

        // Loudness (0..1) of the default output device right now.
        float OutputPeak()
        {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            try { return defaultDevice != null ? defaultDevice.AudioMeterInformation.MasterPeakValue : 0f; }
            catch { return 0f; }
#else
            return 0f;
#endif
        }

        IEnumerator CheckSoundContinuously()
        {
            var wait = new WaitForSeconds(2f);
            while (true)
            {
                CheckForSound();
                yield return wait;
            }
        }

        void CheckForSound()
        {
            if (!Ready) return;
            if (!enableDancing || PauseMenu.IsOpen)
            {
                if (isDancing) SetDancing(false);
                return;
            }
            if (isDragging) return;
            bool playing = musicPlaying = IsAllowedAppPlaying();
            if (Time.time < manualDanceUntil) return;          // a dance from the menu plays to its end
            if (IsLying || WalkDirection != 0) return;          // don't jump up to dance while lying or walking
            if (playing && !isDancing) StartDancing();
            else if (!playing && isDancing) SetDancing(false);
        }

        void StartDancing()
        {
            isDancing = true;
            danceTimer = 0f;
            danceState = Random.Range(0, Mathf.Max(1, DANCE_CLIP_COUNT));
            animator.SetFloat(danceIndexParam, danceState);
            animator.SetBool(isDancingParam, true);
        }

        void SetDancing(bool value)
        {
            isDancing = value;
            animator.SetBool(isDancingParam, value);
            if (!value && danceTransitionCoroutine != null)
            {
                StopCoroutine(danceTransitionCoroutine);
                danceTransitionCoroutine = null;
            }
        }

        void OpenAudio()
        {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            try { enumerator ??= new MMDeviceEnumerator(); }
            catch (System.Exception e)
            {
                enumerator = null;
                Debug.LogWarning("[AvatarAnimator] Can't watch for music, so the avatar won't dance: " + e.Message);
            }
#endif
        }

        /// <summary>True while an allowed app (or any app, if the list is empty) plays sound above the threshold.</summary>
        bool IsAllowedAppPlaying()
        {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            if (enumerator == null) return false;
            try
            {
                defaultDevice?.Dispose();
                defaultDevice = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                var sessions = defaultDevice.AudioSessionManager.Sessions;
                for (int i = 0, count = sessions.Count; i < count; i++)
                {
                    var s = sessions[i];
                    if (s.AudioMeterInformation.MasterPeakValue <= SOUND_THRESHOLD) continue;
                    int pid = (int)s.GetProcessID;
                    if (pid == 0 || pid == ownProcessId) continue; // system sounds and our own clicks don't count
                    if (allowedApps == null || allowedApps.Count == 0) return true;
                    string name;
                    try
                    {
                        using (var p = System.Diagnostics.Process.GetProcessById(pid)) name = p.ProcessName;
                    }
                    catch { continue; } // the process just ended
                    if (string.IsNullOrEmpty(name)) continue;
                    for (int j = 0; j < allowedApps.Count; j++)
                        if (!string.IsNullOrEmpty(allowedApps[j]) &&
                            name.StartsWith(allowedApps[j], System.StringComparison.OrdinalIgnoreCase)) return true;
                }
            }
            catch
            {
                defaultDevice?.Dispose();
                defaultDevice = null; // no output device right now; try again next time
            }
#endif
            return false;
        }

        void CleanupAudioResources()
        {
            if (soundCheckCoroutine != null) { StopCoroutine(soundCheckCoroutine); soundCheckCoroutine = null; }
            if (idleTransitionCoroutine != null) { StopCoroutine(idleTransitionCoroutine); idleTransitionCoroutine = null; }
            if (danceTransitionCoroutine != null) { StopCoroutine(danceTransitionCoroutine); danceTransitionCoroutine = null; }
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            defaultDevice?.Dispose(); defaultDevice = null;
            enumerator?.Dispose(); enumerator = null;
#endif
        }
    }
}
