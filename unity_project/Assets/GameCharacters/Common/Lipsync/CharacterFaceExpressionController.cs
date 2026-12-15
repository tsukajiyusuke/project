using System;
using System.Collections.Generic;
using UnityEngine;

namespace VRGame.Lipsync
{
    /// <summary>
    /// Runtime Japanese uLipSync + Facial Expression + Random Blink Controller.
    ///
    /// Execution Order 12700: runs deterministically after Animator, AllFours (11400),
    /// SelfHand (11500), SoftBody (12000), ExternalGrab (12400), and GPZ (12600),
    /// while remaining 100% independent of body Animator.speed / MotionSpeed.
    ///
    /// Expression Priority:
    ///   1. ExcitedFlag == true (persistent game flag for continue/outburst/climax/finish phase):
    ///      Maintains ExcitedFlag preset (eye_pleasure_3 + brow_tare + pupil_shape_heart,
    ///      blink = eye_nagomi_1) continuously even when not speaking.
    ///   2. ExcitedFlag == false && speaking a clip whose CategoryExpressionRule has an enabled
    ///      speakingPresetId (normal / change / changed):
    ///      Applies SpeakingNormal preset (eye_pleasure_1 + brow_tare, blink = eye_joy) only
    ///      while speaking, then smoothly returns to DefaultIdle.
    ///   3. Otherwise: DefaultIdle preset (neutral face, blink = eye_joy).
    ///
    /// Anti-Double-Deformation Guarantees:
    ///   - During blink (b in [0, 1]), Eye-layer preset weights are scaled by (1 - b) while
    ///     the active blink BlendShape scales to b * blinkWeight (convex blend <= 100%).
    ///   - During lipsync speech, any Mouth-layer preset weights are faded out by (1 - maxVowel01).
    /// </summary>
    [DefaultExecutionOrder(12700)]
    public class CharacterFaceExpressionController : MonoBehaviour
    {
        [Header("References")]
        public SkinnedMeshRenderer faceSmr;
        public AudioSource voiceAudioSource;
        public CharacterVoiceExpressionLibrary library;

        [Header("Game State Flag")]
        [Tooltip("Persistent game flag ON during continue/outburst/climax/finish phase (stays active even when silent).")]
        [SerializeField] private bool excitedFlag = false;

        [Header("Transition & Lipsync")]
        [Tooltip("Smooth blend duration (seconds) when transitioning between expression presets.")]
        [Min(0.01f)] public float expressionBlendSec = 0.16f;
        [Tooltip("Smooth close time (seconds) for vowel BlendShapes after speech stops.")]
        [Min(0.01f)] public float vowelReleaseSec = 0.06f;
        [Range(0f, 1f)] public float lipsyncMouthSuppressGain = 1.0f;
        [Range(0f, 1.5f)] public float vowelWeightScale = 1.0f;

        [Header("Random Auto-Blink")]
        public bool enableAutoBlink = true;
        [Min(0.2f)] public float blinkIntervalMinSec = 2.4f;
        [Min(0.2f)] public float blinkIntervalMaxSec = 5.2f;
        [Min(0.02f)] public float blinkCloseSec = 0.065f;
        [Min(0.0f)] public float blinkHoldSec = 0.025f;
        [Min(0.02f)] public float blinkOpenSec = 0.11f;
        [Tooltip("0 = non-deterministic UnityEngine.Random; >0 = deterministic System.Random for reproducible tests/previews.")]
        public int deterministicBlinkSeed = 0;

        private struct ManagedShapeState
        {
            public int blendShapeIndex;
            public string name;
            public BlendShapeLayer layer;
            public float currentWeight; // 0..100 smoothed preset weight (before blink/lipsync modulation)
        }

        private readonly Dictionary<int, int> _bsIndexToSlot = new Dictionary<int, int>();
        private readonly List<ManagedShapeState> _managedShapes = new List<ManagedShapeState>();
        private readonly HashSet<int> _managedBlinkIndices = new HashSet<int>();
        private readonly int[] _vowelIndices = { -1, -1, -1, -1, -1 };
        private readonly float[] _currentVowels = new float[5];
        private readonly Dictionary<VoiceCategory, int> _lastPlayedIndexByCategory = new Dictionary<VoiceCategory, int>();

        private bool _initialized;
        private System.Random _detRng;

        // Active voice playback state
        private VoiceClipEntry _activeClip;
        private bool _virtualPlaying;
        private float _virtualTimeSec;

        // Blink state machine
        private float _timeUntilNextBlinkSec = 1.8f;
        private bool _isBlinking;
        private float _blinkElapsedSec;
        private int _latchedBlinkBsIndex = -1;
        private string _latchedBlinkShapeName = "";
        private float _latchedBlinkMaxWeight = 100f;
        private float _currentBlink01;

        // Diagnostics / read-only state
        public bool ExcitedFlag
        {
            get => excitedFlag;
            set => SetExcitedFlag(value);
        }

        public bool IsSpeaking
        {
            get
            {
                if (_activeClip == null) return false;
                if (_virtualPlaying) return true;
                return voiceAudioSource != null && voiceAudioSource.isPlaying && voiceAudioSource.clip == _activeClip.audioClip;
            }
        }

        public VoiceClipEntry ActiveClip => _activeClip;

        public float ActiveClipTimeSec
        {
            get
            {
                if (_activeClip == null) return 0f;
                if (_virtualPlaying) return _virtualTimeSec;
                if (voiceAudioSource != null && voiceAudioSource.isPlaying && voiceAudioSource.clip == _activeClip.audioClip)
                    return voiceAudioSource.time;
                return 0f;
            }
        }

        public string ActivePresetId { get; private set; } = CharacterVoiceExpressionLibrary.PresetDefaultIdle;
        public string ActiveBlinkShapeName { get; private set; } = "";
        public float CurrentBlinkWeight01 => _currentBlink01;
        public int BlinkCount { get; private set; }

        public void GetCurrentVowelWeights(out float a, out float i, out float u, out float e, out float o)
        {
            a = _currentVowels[0];
            i = _currentVowels[1];
            u = _currentVowels[2];
            e = _currentVowels[3];
            o = _currentVowels[4];
        }

        private void Awake()
        {
            EnsureInitialized();
        }

        private void OnEnable()
        {
            EnsureInitialized();
        }

        public void EnsureInitialized(bool forceRebuild = false)
        {
            if (_initialized && !forceRebuild && faceSmr != null && faceSmr.sharedMesh != null)
                return;

            if (faceSmr == null)
                faceSmr = FindFaceSmr();

            if (voiceAudioSource == null)
                voiceAudioSource = GetComponentInChildren<AudioSource>(true);

            if (deterministicBlinkSeed > 0)
                _detRng = new System.Random(deterministicBlinkSeed);
            else
                _detRng = null;

            RebuildBlendShapeCache();
            ScheduleNextBlink();
            _initialized = true;
        }

        private void RebuildBlendShapeCache()
        {
            _bsIndexToSlot.Clear();
            _managedShapes.Clear();
            _managedBlinkIndices.Clear();
            for (int v = 0; v < 5; v++) _vowelIndices[v] = -1;

            if (faceSmr == null || faceSmr.sharedMesh == null || library == null)
                return;

            Mesh mesh = faceSmr.sharedMesh;

            // Register 5 Japanese vowel BlendShapes
            string[] vowelNames = library.vowelBlendShapeNames;
            if (vowelNames != null)
            {
                for (int v = 0; v < Mathf.Min(5, vowelNames.Length); v++)
                    _vowelIndices[v] = mesh.GetBlendShapeIndex(vowelNames[v]);
            }

            // Register all BlendShapes referenced by any expression preset
            if (library.presets != null)
            {
                for (int p = 0; p < library.presets.Count; p++)
                {
                    FacialExpressionPreset preset = library.presets[p];
                    if (preset == null) continue;

                    if (!string.IsNullOrEmpty(preset.blinkBlendShapeName))
                    {
                        int blinkIdx = mesh.GetBlendShapeIndex(preset.blinkBlendShapeName);
                        if (blinkIdx >= 0)
                            _managedBlinkIndices.Add(blinkIdx);
                    }

                    if (preset.shapes == null) continue;
                    for (int s = 0; s < preset.shapes.Count; s++)
                    {
                        BlendShapeWeightTarget target = preset.shapes[s];
                        if (target == null || string.IsNullOrEmpty(target.blendShapeName)) continue;
                        int idx = mesh.GetBlendShapeIndex(target.blendShapeName);
                        if (idx < 0) continue;
                        if (!_bsIndexToSlot.ContainsKey(idx))
                        {
                            _bsIndexToSlot[idx] = _managedShapes.Count;
                            _managedShapes.Add(new ManagedShapeState
                            {
                                blendShapeIndex = idx,
                                name = target.blendShapeName,
                                layer = target.layer,
                                currentWeight = 0f,
                            });
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Sets the persistent game excitement flag (ON during continue/outburst/climax/finish phase).
        /// </summary>
        public void SetExcitedFlag(bool active)
        {
            excitedFlag = active;
        }

        /// <summary>
        /// Plays a baked voice clip by exact clipId through AudioSource + synchronized lipsync.
        /// </summary>
        public bool PlayClip(string clipId, bool interrupt = true)
        {
            EnsureInitialized();
            if (library == null) return false;
            VoiceClipEntry entry = library.FindClip(clipId);
            if (entry == null) return false;
            return PlayClipEntry(entry, interrupt);
        }

        /// <summary>
        /// Plays a random clip from the given VoiceCategory (avoiding immediate repeat).
        /// Intended for gameplay & Workflow D World Space UI triggers.
        /// </summary>
        public bool PlayCategoryRandom(VoiceCategory category, bool avoidImmediateRepeat = true)
        {
            EnsureInitialized();
            if (library == null) return false;
            List<VoiceClipEntry> candidates = library.GetClipsByCategory(category);
            if (candidates.Count == 0) return false;

            int chosen = 0;
            if (candidates.Count > 1)
            {
                int prev = _lastPlayedIndexByCategory.TryGetValue(category, out int p) ? p : -1;
                chosen = NextRandomRangeInt(0, candidates.Count);
                if (avoidImmediateRepeat && chosen == prev)
                    chosen = (chosen + 1) % candidates.Count;
            }
            _lastPlayedIndexByCategory[category] = chosen;
            return PlayClipEntry(candidates[chosen], true);
        }

        public bool PlayCategoryClip(VoiceCategory category, int indexInCategory)
        {
            EnsureInitialized();
            if (library == null) return false;
            List<VoiceClipEntry> candidates = library.GetClipsByCategory(category);
            if (candidates.Count == 0) return false;
            int idx = Mathf.Clamp(indexInCategory, 0, candidates.Count - 1);
            _lastPlayedIndexByCategory[category] = idx;
            return PlayClipEntry(candidates[idx], true);
        }

        private bool PlayClipEntry(VoiceClipEntry entry, bool interrupt)
        {
            if (entry == null) return false;
            if (!interrupt && IsSpeaking) return false;

            _activeClip = entry;
            _virtualPlaying = false;
            _virtualTimeSec = 0f;

            if (voiceAudioSource != null && entry.audioClip != null)
            {
                voiceAudioSource.Stop();
                voiceAudioSource.clip = entry.audioClip;
                voiceAudioSource.time = 0f;
                voiceAudioSource.Play();
                return true;
            }

            // Fallback to virtual clock if AudioSource is absent or silent (e.g., headless tests)
            _virtualPlaying = true;
            _virtualTimeSec = 0f;
            return true;
        }

        /// <summary>
        /// Starts a clip driven by deterministic virtual clock (for batchmode diagnostics & video rendering).
        /// </summary>
        public bool StartVirtualClip(string clipId)
        {
            EnsureInitialized();
            if (library == null) return false;
            VoiceClipEntry entry = library.FindClip(clipId);
            if (entry == null) return false;

            if (voiceAudioSource != null && voiceAudioSource.isPlaying)
                voiceAudioSource.Stop();

            _activeClip = entry;
            _virtualPlaying = true;
            _virtualTimeSec = 0f;
            return true;
        }

        public void StopVoice()
        {
            if (voiceAudioSource != null && voiceAudioSource.isPlaying)
                voiceAudioSource.Stop();
            _virtualPlaying = false;
            _virtualTimeSec = 0f;
            _activeClip = null;
        }

        /// <summary>
        /// Immediately starts a single blink cycle using the currently active preset's blink shape.
        /// </summary>
        public void TriggerBlinkNow()
        {
            EnsureInitialized();
            FacialExpressionPreset preset = ResolveActivePreset();
            if (preset == null || !preset.enableRandomBlink || string.IsNullOrEmpty(preset.blinkBlendShapeName))
                return;
            StartBlinkForPreset(preset);
        }

        /// <summary>
        /// Snaps expression weights directly to the currently active preset (useful for deterministic resets).
        /// </summary>
        public void SnapExpressionImmediate()
        {
            EnsureInitialized();
            FacialExpressionPreset preset = ResolveActivePreset();
            ActivePresetId = preset != null ? preset.presetId : "";
            for (int i = 0; i < _managedShapes.Count; i++)
            {
                ManagedShapeState st = _managedShapes[i];
                st.currentWeight = GetPresetTargetWeight(preset, st.name);
                _managedShapes[i] = st;
            }
            ApplyAllBlendShapes(preset);
        }

        public void ResetAllManagedBlendShapes()
        {
            if (faceSmr == null || faceSmr.sharedMesh == null) return;

            for (int v = 0; v < 5; v++)
            {
                _currentVowels[v] = 0f;
                if (_vowelIndices[v] >= 0) faceSmr.SetBlendShapeWeight(_vowelIndices[v], 0f);
            }
            for (int i = 0; i < _managedShapes.Count; i++)
            {
                ManagedShapeState st = _managedShapes[i];
                st.currentWeight = 0f;
                _managedShapes[i] = st;
                faceSmr.SetBlendShapeWeight(st.blendShapeIndex, 0f);
            }
            foreach (int bIdx in _managedBlinkIndices)
                faceSmr.SetBlendShapeWeight(bIdx, 0f);

            _isBlinking = false;
            _blinkElapsedSec = 0f;
            _currentBlink01 = 0f;
        }

        private void LateUpdate()
        {
            StepSimulation(Time.deltaTime);
        }

        /// <summary>
        /// Advances voice playback (virtual or AudioSource), facial expression smoothing,
        /// auto-blink crossfade, and Japanese 5-vowel lipsync by dt seconds.
        /// </summary>
        public void StepSimulation(float dt)
        {
            EnsureInitialized();
            if (faceSmr == null || faceSmr.sharedMesh == null || library == null)
                return;

            float safeDt = Mathf.Max(0f, dt);

            // 1. Advance voice state & evaluate 5 Japanese vowels
            float targetA = 0f, targetI = 0f, targetU = 0f, targetE = 0f, targetO = 0f;
            bool speakingNow = false;

            if (_activeClip != null)
            {
                if (_virtualPlaying)
                {
                    if (_virtualTimeSec <= _activeClip.durationSec)
                    {
                        speakingNow = true;
                        _activeClip.EvaluateVowels(_virtualTimeSec, out targetA, out targetI, out targetU, out targetE, out targetO);
                        _virtualTimeSec += safeDt;
                        if (_virtualTimeSec > _activeClip.durationSec)
                        {
                            _virtualPlaying = false;
                            _activeClip = null;
                        }
                    }
                    else
                    {
                        _virtualPlaying = false;
                        _activeClip = null;
                    }
                }
                else if (voiceAudioSource != null && voiceAudioSource.isPlaying && voiceAudioSource.clip == _activeClip.audioClip)
                {
                    speakingNow = true;
                    float t = voiceAudioSource.time;
                    _activeClip.EvaluateVowels(t, out targetA, out targetI, out targetU, out targetE, out targetO);
                }
                else
                {
                    // AudioSource finished playback naturally
                    _activeClip = null;
                }
            }

            if (speakingNow)
            {
                _currentVowels[0] = Mathf.Clamp(targetA * vowelWeightScale, 0f, 100f);
                _currentVowels[1] = Mathf.Clamp(targetI * vowelWeightScale, 0f, 100f);
                _currentVowels[2] = Mathf.Clamp(targetU * vowelWeightScale, 0f, 100f);
                _currentVowels[3] = Mathf.Clamp(targetE * vowelWeightScale, 0f, 100f);
                _currentVowels[4] = Mathf.Clamp(targetO * vowelWeightScale, 0f, 100f);
            }
            else
            {
                float decayRate = vowelReleaseSec > 1e-4f ? (100f / vowelReleaseSec) * safeDt : 100f;
                for (int v = 0; v < 5; v++)
                    _currentVowels[v] = Mathf.MoveTowards(_currentVowels[v], 0f, decayRate);
            }

            // 2. Resolve active expression preset (ExcitedFlag > Speaking Category Rule > DefaultIdle)
            FacialExpressionPreset activePreset = ResolveActivePreset();
            ActivePresetId = activePreset != null ? activePreset.presetId : "";
            ActiveBlinkShapeName = activePreset != null ? activePreset.blinkBlendShapeName : "";

            // 3. Smoothly interpolate managed preset weights toward activePreset
            float blendAlpha = expressionBlendSec > 1e-4f
                ? 1f - Mathf.Exp(-safeDt * 4.5f / expressionBlendSec)
                : 1f;
            if (safeDt <= 0f) blendAlpha = 0f;

            for (int i = 0; i < _managedShapes.Count; i++)
            {
                ManagedShapeState st = _managedShapes[i];
                float targetW = GetPresetTargetWeight(activePreset, st.name);
                st.currentWeight = Mathf.Lerp(st.currentWeight, targetW, blendAlpha);
                if (Mathf.Abs(st.currentWeight - targetW) < 0.05f)
                    st.currentWeight = targetW;
                _managedShapes[i] = st;
            }

            // 4. Advance random blink state machine (latches blink shape per blink cycle)
            UpdateBlink(safeDt, activePreset);

            // 5. Write final modulated BlendShape weights to faceSmr
            ApplyAllBlendShapes(activePreset);
        }

        private FacialExpressionPreset ResolveActivePreset()
        {
            if (library == null) return null;

            // Priority 1: Persistent game flag ON (continue/outburst/climax/finish phase)
            if (excitedFlag)
            {
                FacialExpressionPreset excited = library.FindPreset(library.excitedFlagPresetId);
                if (excited != null) return excited;
            }

            // Priority 2: Speaking clip with an enabled speakingPresetId (normal / change / changed)
            if (IsSpeaking && _activeClip != null)
            {
                CategoryExpressionRule rule = library.FindCategoryRule(_activeClip.category);
                if (rule != null && rule.enabled && !string.IsNullOrEmpty(rule.speakingPresetId))
                {
                    FacialExpressionPreset speaking = library.FindPreset(rule.speakingPresetId);
                    if (speaking != null) return speaking;
                }
            }

            // Priority 3: Default idle
            return library.FindPreset(library.defaultIdlePresetId);
        }

        private static float GetPresetTargetWeight(FacialExpressionPreset preset, string shapeName)
        {
            if (preset == null || preset.shapes == null) return 0f;
            for (int i = 0; i < preset.shapes.Count; i++)
            {
                BlendShapeWeightTarget t = preset.shapes[i];
                if (t != null && string.Equals(t.blendShapeName, shapeName, StringComparison.Ordinal))
                    return Mathf.Clamp(t.weight, 0f, 100f);
            }
            return 0f;
        }

        private void UpdateBlink(float dt, FacialExpressionPreset activePreset)
        {
            bool canBlink = enableAutoBlink && activePreset != null && activePreset.enableRandomBlink && !string.IsNullOrEmpty(activePreset.blinkBlendShapeName);

            if (!_isBlinking)
            {
                _currentBlink01 = 0f;
                if (!canBlink) return;

                _timeUntilNextBlinkSec -= dt;
                if (_timeUntilNextBlinkSec <= 0f)
                {
                    StartBlinkForPreset(activePreset);
                }
                return;
            }

            // Progress active blink cycle using latched blink shape so mid-blink preset swaps never pop
            _blinkElapsedSec += dt;
            float closeEnd = Mathf.Max(0.01f, blinkCloseSec);
            float holdEnd = closeEnd + Mathf.Max(0f, blinkHoldSec);
            float openEnd = holdEnd + Mathf.Max(0.01f, blinkOpenSec);

            if (_blinkElapsedSec < closeEnd)
            {
                float t = _blinkElapsedSec / closeEnd;
                _currentBlink01 = Mathf.SmoothStep(0f, 1f, t);
            }
            else if (_blinkElapsedSec < holdEnd)
            {
                _currentBlink01 = 1f;
            }
            else if (_blinkElapsedSec < openEnd)
            {
                float t = (_blinkElapsedSec - holdEnd) / (openEnd - holdEnd);
                _currentBlink01 = Mathf.SmoothStep(1f, 0f, t);
            }
            else
            {
                _isBlinking = false;
                _blinkElapsedSec = 0f;
                _currentBlink01 = 0f;
                ScheduleNextBlink();
            }
        }

        private void StartBlinkForPreset(FacialExpressionPreset preset)
        {
            if (faceSmr == null || faceSmr.sharedMesh == null || preset == null) return;
            int idx = faceSmr.sharedMesh.GetBlendShapeIndex(preset.blinkBlendShapeName);
            if (idx < 0) return;

            _isBlinking = true;
            _blinkElapsedSec = 0f;
            _latchedBlinkBsIndex = idx;
            _latchedBlinkShapeName = preset.blinkBlendShapeName;
            _latchedBlinkMaxWeight = Mathf.Clamp(preset.blinkWeight, 0f, 100f);
            _currentBlink01 = 0f;
            BlinkCount++;
        }

        private void ScheduleNextBlink()
        {
            float lo = Mathf.Min(blinkIntervalMinSec, blinkIntervalMaxSec);
            float hi = Mathf.Max(blinkIntervalMinSec, blinkIntervalMaxSec);
            _timeUntilNextBlinkSec = NextRandomRangeFloat(lo, hi);
        }

        private void ApplyAllBlendShapes(FacialExpressionPreset activePreset)
        {
            if (faceSmr == null || faceSmr.sharedMesh == null) return;

            // Compute mouth preset suppression from active lipsync vowels
            float maxVowel = 0f;
            for (int v = 0; v < 5; v++)
            {
                if (_currentVowels[v] > maxVowel) maxVowel = _currentVowels[v];
            }
            float mouthKeepFactor = 1f - Mathf.Clamp01((maxVowel / 100f) * lipsyncMouthSuppressGain);
            float eyeKeepFactor = 1f - Mathf.Clamp01(_currentBlink01);

            // 1. Clear all managed blink BlendShapes first (so inactive blink shapes always return to 0)
            foreach (int bIdx in _managedBlinkIndices)
            {
                if (!_bsIndexToSlot.ContainsKey(bIdx))
                    faceSmr.SetBlendShapeWeight(bIdx, 0f);
            }

            // 2. Apply all managed expression preset BlendShapes with blink/lipsync crossfade
            for (int i = 0; i < _managedShapes.Count; i++)
            {
                ManagedShapeState st = _managedShapes[i];
                float w = st.currentWeight;
                switch (st.layer)
                {
                    case BlendShapeLayer.Eye:
                        w *= eyeKeepFactor;
                        break;
                    case BlendShapeLayer.Mouth:
                        w *= mouthKeepFactor;
                        break;
                    case BlendShapeLayer.Brow:
                    case BlendShapeLayer.Effect:
                    default:
                        break;
                }
                faceSmr.SetBlendShapeWeight(st.blendShapeIndex, Mathf.Clamp(w, 0f, 100f));
            }

            // 3. Apply latched blink BlendShape (convex blend with Eye-layer shapes => total <= 100%)
            if (_currentBlink01 > 1e-4f && _latchedBlinkBsIndex >= 0)
            {
                float blinkW = Mathf.Clamp(_currentBlink01 * _latchedBlinkMaxWeight, 0f, 100f);
                float existing = _bsIndexToSlot.ContainsKey(_latchedBlinkBsIndex)
                    ? faceSmr.GetBlendShapeWeight(_latchedBlinkBsIndex)
                    : 0f;
                faceSmr.SetBlendShapeWeight(_latchedBlinkBsIndex, Mathf.Max(existing, blinkW));
            }

            // 4. Apply Japanese 5-vowel lipsync BlendShapes (あ, い, う, え, お)
            for (int v = 0; v < 5; v++)
            {
                if (_vowelIndices[v] >= 0)
                    faceSmr.SetBlendShapeWeight(_vowelIndices[v], Mathf.Clamp(_currentVowels[v], 0f, 100f));
            }
        }

        private SkinnedMeshRenderer FindFaceSmr()
        {
            SkinnedMeshRenderer best = null;
            int bestCount = -1;
            foreach (var smr in GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr == null || smr.sharedMesh == null) continue;
                int c = smr.sharedMesh.blendShapeCount;
                if (c > bestCount)
                {
                    bestCount = c;
                    best = smr;
                }
            }
            return best;
        }

        private float NextRandomRangeFloat(float minVal, float maxVal)
        {
            if (_detRng != null)
                return minVal + (float)_detRng.NextDouble() * (maxVal - minVal);
            return UnityEngine.Random.Range(minVal, maxVal);
        }

        private int NextRandomRangeInt(int minInclusive, int maxExclusive)
        {
            if (_detRng != null)
                return _detRng.Next(minInclusive, maxExclusive);
            return UnityEngine.Random.Range(minInclusive, maxExclusive);
        }
    }
}
