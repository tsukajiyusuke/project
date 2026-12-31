using System;
using System.Collections.Generic;
using UnityEngine;

namespace VRGame.Lipsync
{
    /// <summary>
    /// Runtime Japanese uLipSync + Dual-Scene Facial Expression + Random Blink + Eye Pitch Controller.
    ///
    /// Execution Order 12700: runs deterministically after Animator, AllFours (11400),
    /// SelfHand (11500), SoftBody (12000), ExternalGrab (12400), and GPZ (12600),
    /// independently of body Animator.speed / MotionSpeed.
    ///
    /// Two Scene Modes (Normal vs NSeries):
    ///   1. ExpressionSceneMode.Normal (Voices/):
    ///      - Vowels: あ/い/う/え/お
    ///      - Blink: eye_close (01)
    ///      - Flag OFF silent -> DefaultIdle
    ///      - Flag OFF speaking (normal/change/changed) -> SpeakingNormal (eye_pleasure_1 + brow_tare)
    ///      - Flag ON persistent (continue/outburst/climax/finish phase) -> ExcitedFlag (eye_pleasure_3 + brow_tare + pupil_shape_heart)
    ///   2. ExpressionSceneMode.NSeries (Voices_N/):
    ///      - Vowels: mouth_a_1 (01), mouth_unwilling_1 (22), mouth_u_3 (08), mouth_e_1 (10), mouth_o_2 (14)
    ///      - Blink: eye_close (01)
    ///      - Flag OFF persistent -> N_Base (eye_pleasure_3 + brow_tare + mouth_awawa + option_tear_top_1/3 + pupil_shape_heart)
    ///      - Flag ON persistent (n_outburst/n_climax/n_finish phase) -> N_ExcitedFlag (eye_pleasure_3 + brow_tare + mouth_awawa + option_tear_top_1/3 + option_heart_small; pupil_shape_heart OFF)
    ///      - While n_outburst / n_climax speaking ONLY -> N_ClimaxOverlay (eye_pleasure_3=30% + brow_tsuri + mouth_anger_2 + option_kasumi_1 + LeftEye/RightEye smoothly pitched 30 deg upward)
    ///      - Eye/Brow shapes and eyeball pitch all use synchronized smooth S-curve transitions (0.32s) in both Normal and NSeries scenes.
    /// </summary>
    [DefaultExecutionOrder(12700)]
    public class CharacterFaceExpressionController : MonoBehaviour
    {
        [Header("References")]
        public SkinnedMeshRenderer faceSmr;
        public AudioSource voiceAudioSource;
        public CharacterVoiceExpressionLibrary library;
        public Transform headBone;
        public Transform leftEyeBone;
        public Transform rightEyeBone;

        [Header("Scene & Game State Flags")]
        [SerializeField] private ExpressionSceneMode sceneMode = ExpressionSceneMode.Normal;
        [Tooltip("Persistent game flag ON during high-arousal phase (Normal: continue/outburst/climax/finish; NSeries: n_outburst/n_climax/n_finish).")]
        [SerializeField] private bool excitedFlag = false;

        [Header("Transition & Lipsync")]
        [Tooltip("Smooth S-curve duration (seconds) for Eye and Brow shape transitions.")]
        [Min(0.05f)] public float eyeBrowTransitionSec = 0.32f;
        [Tooltip("Smooth S-curve duration (seconds) for Mouth and Effect preset transitions.")]
        [Min(0.05f)] public float expressionBlendSec = 0.22f;
        [Tooltip("Smooth S-curve transition duration (seconds) for upward eyeball pitch (synchronized with eyeBrowTransitionSec).")]
        [Min(0.05f)] public float eyePitchTransitionSec = 0.32f;
        [Tooltip("Smooth close time (seconds) for vowel BlendShapes after speech stops.")]
        [Min(0.01f)] public float vowelReleaseSec = 0.06f;
        [Tooltip("Resting weight (0..100) for Normal-series vowel A ('あ') when not speaking.")]
        [Range(0f, 100f)] public float normalSilentVowelAWeight = 90f;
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

        [Header("Camera Eye Gaze (Tab 3 視線追従)")]
        [Tooltip("When true, rotates LeftEye and RightEye toward the active camera while keeping Head/Neck orientation untouched.")]
        public bool enableCameraEyeGaze = false;
        public Camera overrideGazeCamera;
        [Range(5f, 40f)] public float maxEyeGazeYawDeg = 26f;
        [Range(5f, 40f)] public float maxEyeGazePitchUpDeg = 28f;
        [Range(5f, 35f)] public float maxEyeGazePitchDownDeg = 22f;
        [Range(0.01f, 0.35f)] public float eyeGazeSmoothTimeSec = 0.075f;

        private struct ManagedShapeState
        {
            public int blendShapeIndex;
            public string name;
            public BlendShapeLayer layer;
            public float currentWeight;      // 0..100 smoothed preset weight (before blink/lipsync modulation)
            public float startWeight;        // S-curve start weight
            public float targetWeight;       // S-curve target weight
            public float transitionProgress; // 0..1
        }

        private readonly Dictionary<int, int> _bsIndexToSlot = new Dictionary<int, int>();
        private readonly List<ManagedShapeState> _managedShapes = new List<ManagedShapeState>();
        private readonly HashSet<int> _managedBlinkIndices = new HashSet<int>();
        private readonly HashSet<int> _allVowelIndices = new HashSet<int>();
        private readonly int[] _normalVowelIndices = { -1, -1, -1, -1, -1 };
        private readonly int[] _nSeriesVowelIndices = { -1, -1, -1, -1, -1 };
        private readonly float[] _currentVowels = new float[5];
        private readonly Dictionary<VoiceCategory, int> _lastPlayedIndexByCategory = new Dictionary<VoiceCategory, int>();

        [Header("MSAA 4x/8x Face Overdraw Guard")]
        [Tooltip("At runtime (PlayMode), splits inner mouth/teeth/tongue triangles out of Body SubMesh 0 into SubMesh 2 " +
                 "(keeping the identical Milltina_Face material & all BlendShapes) to eliminate GPU intra-draw-call MSAA 4x/8x UV-leak lines on the philtrum/cheek.")]
        [SerializeField] private bool splitInnerMouthSubmeshForMsaa = true;

        private bool _initialized;
        private System.Random _detRng;
        private Mesh _runtimeMsaaSplitMesh;
        private Mesh _origFaceMeshBeforeSplit;
        private Material[] _origFaceMatsBeforeSplit;
        public bool IsRuntimeFaceMsaaSubmeshSplitActive => _runtimeMsaaSplitMesh != null && faceSmr != null && faceSmr.sharedMesh == _runtimeMsaaSplitMesh;

        // Cached rest local rotations for idempotent eyeball pitching (zero frame accumulation)
        private bool _eyeBaseRotCached;
        private Transform _cachedLeftEyeBone;
        private Transform _cachedRightEyeBone;
        private Quaternion _leftEyeBaseLocalRot = Quaternion.identity;
        private Quaternion _rightEyeBaseLocalRot = Quaternion.identity;
        private float _currentEyePitchUpDeg = 0f;
        private float _eyePitchStartDeg = 0f;
        private float _eyePitchTargetDeg = 0f;
        private float _eyePitchProgress = 1f;
        private Vector3 _headLocalFaceRight = Vector3.right;
        private Vector3 _headLocalFaceUp = Vector3.up;
        private Vector3 _headLocalFaceForward = Vector3.forward;
        private float _smoothedCamLeftYawDeg;
        private float _smoothedCamRightYawDeg;
        private float _smoothedCamPitchUpDeg;
        private float _lastStepDt;

        public float LastEyeGazeToCameraAngleDeg { get; private set; }
        public float LastAppliedEyeYawDeg { get; private set; }
        public float LastAppliedEyePitchUpDeg { get; private set; }
        public Vector3 LastEyeGazeDirectionWorld { get; private set; } = Vector3.forward;

        public void SetCameraEyeGazeEnabled(bool enabled, bool snapImmediate = false)
        {
            enableCameraEyeGaze = enabled;
            if (snapImmediate)
                SnapEyeGazeNow();
        }

        public void SnapEyeGazeNow()
        {
            EnsureInitialized();
            ApplyEyeGazeAndPitch(_currentEyePitchUpDeg, dt: 0f, snapImmediate: true);
        }

        // Active voice playback state
        private VoiceClipEntry _activeClip;
        private bool _virtualPlaying;
        private float _virtualTimeSec;
        private bool _wasSpeaking;
        private float _speechEntryA;
        private float _speechEntryBlend01;

        // Blink state machine
        private float _timeUntilNextBlinkSec = 1.8f;
        private bool _isBlinking;
        private float _blinkElapsedSec;
        private int _latchedBlinkBsIndex = -1;
        private string _latchedBlinkShapeName = "";
        private float _latchedBlinkMaxWeight = 100f;
        private float _currentBlink01;

        // Diagnostics / read-only state
        public ExpressionSceneMode SceneMode
        {
            get => sceneMode;
            set => SetSceneMode(value);
        }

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
        public string ActiveOverlayPresetId { get; private set; } = "";
        public string ActiveBlinkShapeName { get; private set; } = "";
        public float CurrentBlinkWeight01 => _currentBlink01;
        public float CurrentEyePitchUpDeg => _currentEyePitchUpDeg;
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
            InitializeSilentRestingVowelsIfPlaying();
        }

        private void OnEnable()
        {
            EnsureInitialized();
            InitializeSilentRestingVowelsIfPlaying();
        }

        private float GetSilentVowelATarget()
        {
            return sceneMode == ExpressionSceneMode.Normal
                ? Mathf.Clamp(normalSilentVowelAWeight, 0f, 100f)
                : 0f;
        }

        private void InitializeSilentRestingVowelsIfPlaying()
        {
            if (!Application.isPlaying || IsSpeaking)
                return;
            _currentVowels[0] = GetSilentVowelATarget();
            for (int v = 1; v < 5; v++) _currentVowels[v] = 0f;
            _wasSpeaking = false;
            _speechEntryA = 0f;
            _speechEntryBlend01 = 0f;
        }

        private void OnDisable()
        {
            StopVoice();
            if (_initialized)
                ResetAllManagedBlendShapes();
        }

        private void OnDestroy()
        {
            DisposeRuntimeFaceMsaaSubmeshSplit();
        }

        /// <summary>
        /// Idempotently splits inner-mouth / teeth / tongue triangles from Body SubMesh 0 into SubMesh 2
        /// in PlayMode while preserving all 737+ BlendShapes, bone weights, and identical Milltina_Face material.
        /// Eliminates intra-draw-call MSAA 4x/8x sub-sample UV-leak lines below the nose without lowering MSAA.
        /// </summary>
        public bool EnsureRuntimeFaceMsaaSubmeshSplit()
        {
            if (!Application.isPlaying || !splitInnerMouthSubmeshForMsaa)
                return false;

            if (faceSmr == null)
                faceSmr = FindFaceSmr();
            if (faceSmr == null || faceSmr.sharedMesh == null)
                return false;

            if (_runtimeMsaaSplitMesh != null && faceSmr.sharedMesh == _runtimeMsaaSplitMesh)
                return true;

            Mesh srcMesh = faceSmr.sharedMesh;
            Material[] srcMats = faceSmr.sharedMaterials;
            if (srcMesh.subMeshCount != 2 || srcMats == null || srcMats.Length != 2)
                return false;
            if (srcMesh.blendShapeCount <= 500 || srcMats[0] == null)
                return false;
            if (srcMats[0].name.IndexOf("Face", StringComparison.OrdinalIgnoreCase) < 0)
                return false;

            Vector2[] uvs = srcMesh.uv;
            int[] tris0 = srcMesh.GetTriangles(0);
            if (uvs == null || uvs.Length == 0 || tris0 == null || tris0.Length < 3)
                return false;

            var outerTris = new List<int>(tris0.Length);
            var innerTris = new List<int>(tris0.Length / 4);
            for (int i = 0; i < tris0.Length; i += 3)
            {
                int a = tris0[i];
                int b = tris0[i + 1];
                int c = tris0[i + 2];
                if (IsInnerMouthOrTeethUv(uvs[a]) || IsInnerMouthOrTeethUv(uvs[b]) || IsInnerMouthOrTeethUv(uvs[c]))
                {
                    innerTris.Add(a);
                    innerTris.Add(b);
                    innerTris.Add(c);
                }
                else
                {
                    outerTris.Add(a);
                    outerTris.Add(b);
                    outerTris.Add(c);
                }
            }

            if (innerTris.Count == 0 || outerTris.Count == 0)
                return false;

            // Snapshot every BlendShape weight so assigning the cloned mesh preserves exact facial morphs (12 base shapes + any active expression).
            int bsCount = srcMesh.blendShapeCount;
            float[] savedWeights = new float[bsCount];
            for (int i = 0; i < bsCount; i++)
                savedWeights[i] = faceSmr.GetBlendShapeWeight(i);

            int[] tris1 = srcMesh.GetTriangles(1);
            Mesh splitMesh = Instantiate(srcMesh);
            splitMesh.name = srcMesh.name + "_RuntimeMsaaSplit";
            splitMesh.hideFlags = HideFlags.DontSave;
            splitMesh.subMeshCount = 3;
            splitMesh.SetTriangles(outerTris, 0);
            splitMesh.SetTriangles(tris1, 1);
            splitMesh.SetTriangles(innerTris, 2);

            _origFaceMeshBeforeSplit = srcMesh;
            _origFaceMatsBeforeSplit = (Material[])srcMats.Clone();
            _runtimeMsaaSplitMesh = splitMesh;

            faceSmr.sharedMesh = splitMesh;
            faceSmr.sharedMaterials = new[] { srcMats[0], srcMats[1], srcMats[0] };
            for (int i = 0; i < bsCount; i++)
                faceSmr.SetBlendShapeWeight(i, savedWeights[i]);

            return true;
        }

        private static bool IsInnerMouthOrTeethUv(Vector2 uv)
        {
            // Milltina_Face UV islands for tongue (u=0.10..0.23, v=0.71..0.80), upper/lower teeth (u=0.02..0.07, v=0.68..0.73),
            // and inner mouth cavity (u=0.03..0.10, v=0.75..0.80).
            return uv.x < 0.24f && uv.y > 0.67f && uv.y < 0.81f;
        }

        private void DisposeRuntimeFaceMsaaSubmeshSplit()
        {
            if (_runtimeMsaaSplitMesh == null)
                return;

            if (faceSmr != null && faceSmr.sharedMesh == _runtimeMsaaSplitMesh)
            {
                if (_origFaceMeshBeforeSplit != null)
                    faceSmr.sharedMesh = _origFaceMeshBeforeSplit;
                if (_origFaceMatsBeforeSplit != null)
                    faceSmr.sharedMaterials = _origFaceMatsBeforeSplit;
            }

            if (Application.isPlaying)
                Destroy(_runtimeMsaaSplitMesh);
            else
                DestroyImmediate(_runtimeMsaaSplitMesh);

            _runtimeMsaaSplitMesh = null;
            _origFaceMeshBeforeSplit = null;
            _origFaceMatsBeforeSplit = null;
        }

        public void EnsureInitialized(bool forceRebuild = false)
        {
            if (_initialized && !forceRebuild && faceSmr != null && faceSmr.sharedMesh != null)
            {
                EnsureRuntimeFaceMsaaSubmeshSplit();
                return;
            }

            if (faceSmr == null)
                faceSmr = FindFaceSmr();

            EnsureRuntimeFaceMsaaSubmeshSplit();

            if (voiceAudioSource == null)
                voiceAudioSource = GetComponentInChildren<AudioSource>(true);

            // Restore previously cached eye bones to neutral 0-deg rotation before re-caching
            // so forceRebuild during an active upward pitch never overwrites base rotation.
            if (_eyeBaseRotCached && forceRebuild)
                RestoreCachedEyeBonesToBase();

            ResolveHeadAndEyeBones();
            if (!_eyeBaseRotCached || forceRebuild)
                CacheEyeBaseRotations();

            if (deterministicBlinkSeed > 0)
                _detRng = new System.Random(deterministicBlinkSeed);
            else
                _detRng = null;

            RebuildBlendShapeCache();
            ScheduleNextBlink();
            _initialized = true;
        }

        private void ResolveHeadAndEyeBones()
        {
            var anim = GetComponentInChildren<Animator>(true);
            if (anim != null && anim.isHuman)
            {
                if (headBone == null) headBone = anim.GetBoneTransform(HumanBodyBones.Head);
                if (leftEyeBone == null) leftEyeBone = anim.GetBoneTransform(HumanBodyBones.LeftEye);
                if (rightEyeBone == null) rightEyeBone = anim.GetBoneTransform(HumanBodyBones.RightEye);
            }

            if (headBone == null || leftEyeBone == null || rightEyeBone == null)
            {
                foreach (var t in GetComponentsInChildren<Transform>(true))
                {
                    if (headBone == null && string.Equals(t.name, "Head", StringComparison.OrdinalIgnoreCase))
                        headBone = t;
                    else if (leftEyeBone == null && string.Equals(t.name, "LeftEye", StringComparison.OrdinalIgnoreCase))
                        leftEyeBone = t;
                    else if (rightEyeBone == null && string.Equals(t.name, "RightEye", StringComparison.OrdinalIgnoreCase))
                        rightEyeBone = t;
                }
            }
        }

        private void CacheEyeBaseRotations()
        {
            _cachedLeftEyeBone = leftEyeBone;
            _cachedRightEyeBone = rightEyeBone;
            if (leftEyeBone != null) _leftEyeBaseLocalRot = leftEyeBone.localRotation;
            if (rightEyeBone != null) _rightEyeBaseLocalRot = rightEyeBone.localRotation;
            _eyeBaseRotCached = leftEyeBone != null || rightEyeBone != null;
            CacheHeadAnatomicalAxes();
        }

        private void CacheHeadAnatomicalAxes()
        {
            _headLocalFaceRight = Vector3.right;
            _headLocalFaceUp = Vector3.up;
            _headLocalFaceForward = Vector3.forward;
            if (headBone == null) return;

            var anim = GetComponentInChildren<Animator>(true);
            if (anim != null && anim.avatar != null && anim.avatar.isHuman)
            {
                SkeletonBone[] skel = anim.avatar.humanDescription.skeleton;
                if (skel != null && skel.Length > 0)
                {
                    var chain = new List<Transform>(8);
                    Transform cur = headBone;
                    while (cur != null && cur != anim.transform)
                    {
                        chain.Add(cur);
                        cur = cur.parent;
                    }
                    Quaternion tPoseHeadRot = Quaternion.identity;
                    bool allFound = chain.Count > 0;
                    for (int i = chain.Count - 1; i >= 0; i--)
                    {
                        string bn = chain[i].name;
                        bool found = false;
                        for (int s = 0; s < skel.Length; s++)
                        {
                            if (string.Equals(skel[s].name, bn, StringComparison.Ordinal))
                            {
                                tPoseHeadRot = tPoseHeadRot * skel[s].rotation;
                                found = true;
                                break;
                            }
                        }
                        if (!found) { allFound = false; break; }
                    }
                    if (allFound)
                    {
                        Quaternion invHead = Quaternion.Inverse(tPoseHeadRot);
                        _headLocalFaceRight = (invHead * Vector3.right).normalized;
                        _headLocalFaceUp = (invHead * Vector3.up).normalized;
                        _headLocalFaceForward = (invHead * Vector3.forward).normalized;
                        return;
                    }
                }
            }

            _headLocalFaceRight = headBone.InverseTransformDirection(transform.right).normalized;
            _headLocalFaceUp = headBone.InverseTransformDirection(transform.up).normalized;
            _headLocalFaceForward = headBone.InverseTransformDirection(transform.forward).normalized;
        }

        private void RestoreCachedEyeBonesToBase()
        {
            if (!_eyeBaseRotCached) return;
            if (_cachedLeftEyeBone != null) _cachedLeftEyeBone.localRotation = _leftEyeBaseLocalRot;
            if (_cachedRightEyeBone != null) _cachedRightEyeBone.localRotation = _rightEyeBaseLocalRot;
            _currentEyePitchUpDeg = 0f;
            _eyePitchStartDeg = 0f;
            _eyePitchTargetDeg = 0f;
            _eyePitchProgress = 1f;
            _smoothedCamLeftYawDeg = 0f;
            _smoothedCamRightYawDeg = 0f;
            _smoothedCamPitchUpDeg = 0f;
        }

        private void RebuildBlendShapeCache()
        {
            _bsIndexToSlot.Clear();
            _managedShapes.Clear();
            _managedBlinkIndices.Clear();
            _allVowelIndices.Clear();
            for (int v = 0; v < 5; v++)
            {
                _normalVowelIndices[v] = -1;
                _nSeriesVowelIndices[v] = -1;
            }

            if (faceSmr == null || faceSmr.sharedMesh == null || library == null)
                return;

            Mesh mesh = faceSmr.sharedMesh;

            // Register Normal scene 5 vowel BlendShapes
            if (library.vowelBlendShapeNames != null)
            {
                for (int v = 0; v < Mathf.Min(5, library.vowelBlendShapeNames.Length); v++)
                {
                    int idx = mesh.GetBlendShapeIndex(library.vowelBlendShapeNames[v]);
                    _normalVowelIndices[v] = idx;
                    if (idx >= 0) _allVowelIndices.Add(idx);
                }
            }

            // Register N-series scene 5 vowel BlendShapes
            if (library.nSeriesVowelBlendShapeNames != null)
            {
                for (int v = 0; v < Mathf.Min(5, library.nSeriesVowelBlendShapeNames.Length); v++)
                {
                    int idx = mesh.GetBlendShapeIndex(library.nSeriesVowelBlendShapeNames[v]);
                    _nSeriesVowelIndices[v] = idx;
                    if (idx >= 0) _allVowelIndices.Add(idx);
                }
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
                                startWeight = 0f,
                                targetWeight = 0f,
                                transitionProgress = 1f,
                            });
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Switches between Normal voice scene and N-series voice scene cleanly.
        /// Stops active speech, resets vowel buffers/BlendShapes, and optionally resets excitedFlag (default true)
        /// so no expression overlay or arousal state leaks across scenes.
        /// </summary>
        public void SetSceneMode(ExpressionSceneMode mode, bool resetExcitedFlag = true)
        {
            if (sceneMode == mode) return;
            sceneMode = mode;
            StopVoice();
            for (int v = 0; v < 5; v++) _currentVowels[v] = 0f;
            _wasSpeaking = false;
            _speechEntryA = 0f;
            _speechEntryBlend01 = 0f;
            if (resetExcitedFlag)
                excitedFlag = false;
            if (faceSmr != null && faceSmr.sharedMesh != null)
            {
                foreach (int vIdx in _allVowelIndices)
                    faceSmr.SetBlendShapeWeight(vIdx, 0f);
            }
        }

        private bool IsClipMatchingCurrentScene(VoiceClipEntry entry)
        {
            return entry != null && entry.isNSeries == (sceneMode == ExpressionSceneMode.NSeries);
        }

        /// <summary>
        /// Sets the persistent game excitement flag for the active scene.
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
            if (!PlayClipEntry(candidates[chosen], true)) return false;
            _lastPlayedIndexByCategory[category] = chosen;
            return true;
        }

        public bool PlayCategoryClip(VoiceCategory category, int indexInCategory)
        {
            EnsureInitialized();
            if (library == null) return false;
            List<VoiceClipEntry> candidates = library.GetClipsByCategory(category);
            if (candidates.Count == 0) return false;
            int idx = Mathf.Clamp(indexInCategory, 0, candidates.Count - 1);
            if (!PlayClipEntry(candidates[idx], true)) return false;
            _lastPlayedIndexByCategory[category] = idx;
            return true;
        }

        private bool PlayClipEntry(VoiceClipEntry entry, bool interrupt)
        {
            if (entry == null) return false;
            if (!IsClipMatchingCurrentScene(entry))
            {
                Debug.LogWarning($"[CharacterFaceExpressionController] Rejected clip '{entry.clipId}' (isNSeries={entry.isNSeries}) in sceneMode={sceneMode}.");
                return false;
            }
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
            if (!IsClipMatchingCurrentScene(entry))
            {
                Debug.LogWarning($"[CharacterFaceExpressionController] Rejected virtual clip '{entry.clipId}' (isNSeries={entry.isNSeries}) in sceneMode={sceneMode}.");
                return false;
            }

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
            ResolveActivePresets(out FacialExpressionPreset basePreset, out _);
            if (basePreset == null || !basePreset.enableRandomBlink || string.IsNullOrEmpty(basePreset.blinkBlendShapeName))
                return;
            StartBlinkForPreset(basePreset);
        }

        /// <summary>
        /// Snaps expression weights & eyeball pitch directly to the currently active preset(s).
        /// </summary>
        public void SnapExpressionImmediate()
        {
            EnsureInitialized();
            ResolveActivePresets(out FacialExpressionPreset basePreset, out FacialExpressionPreset overlayPreset);
            ActivePresetId = basePreset != null ? basePreset.presetId : "";
            ActiveOverlayPresetId = overlayPreset != null ? overlayPreset.presetId : "";

            for (int i = 0; i < _managedShapes.Count; i++)
            {
                ManagedShapeState st = _managedShapes[i];
                float w = GetCombinedTargetWeight(basePreset, overlayPreset, st.name);
                st.currentWeight = w;
                st.startWeight = w;
                st.targetWeight = w;
                st.transitionProgress = 1f;
                _managedShapes[i] = st;
            }
            _currentEyePitchUpDeg = GetCombinedTargetEyePitchUpDeg(basePreset, overlayPreset);
            _eyePitchStartDeg = _currentEyePitchUpDeg;
            _eyePitchTargetDeg = _currentEyePitchUpDeg;
            _eyePitchProgress = 1f;
            if (!IsSpeaking)
            {
                _currentVowels[0] = GetSilentVowelATarget();
                for (int v = 1; v < 5; v++) _currentVowels[v] = 0f;
                _wasSpeaking = false;
                _speechEntryA = 0f;
                _speechEntryBlend01 = 0f;
            }
            ApplyAllBlendShapesAndEyes();
        }

        public void ResetAllManagedBlendShapes()
        {
            for (int v = 0; v < 5; v++) _currentVowels[v] = 0f;
            _wasSpeaking = false;
            _speechEntryA = 0f;
            _speechEntryBlend01 = 0f;

            if (faceSmr != null && faceSmr.sharedMesh != null)
            {
                foreach (int vIdx in _allVowelIndices)
                    faceSmr.SetBlendShapeWeight(vIdx, 0f);

                for (int i = 0; i < _managedShapes.Count; i++)
                {
                    ManagedShapeState st = _managedShapes[i];
                    st.currentWeight = 0f;
                    st.startWeight = 0f;
                    st.targetWeight = 0f;
                    st.transitionProgress = 1f;
                    _managedShapes[i] = st;
                    faceSmr.SetBlendShapeWeight(st.blendShapeIndex, 0f);
                }
                foreach (int bIdx in _managedBlinkIndices)
                    faceSmr.SetBlendShapeWeight(bIdx, 0f);
            }

            _isBlinking = false;
            _blinkElapsedSec = 0f;
            _currentBlink01 = 0f;
            _currentEyePitchUpDeg = 0f;
            _eyePitchStartDeg = 0f;
            _eyePitchTargetDeg = 0f;
            _eyePitchProgress = 1f;
            RestoreCachedEyeBonesToBase();
        }

        private void LateUpdate()
        {
            StepSimulation(Time.deltaTime);
        }

        /// <summary>
        /// Advances voice playback, facial expression smoothing, additive speaking overlay,
        /// eyeball pitch-up, auto-blink crossfade, and scene-specific 5-vowel lipsync by dt seconds.
        /// </summary>
        public void StepSimulation(float dt)
        {
            EnsureInitialized();
            if (faceSmr == null || faceSmr.sharedMesh == null || library == null)
                return;

            float safeDt = Mathf.Max(0f, dt);
            _lastStepDt = safeDt;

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
                    _activeClip = null;
                }
            }

            if (speakingNow)
            {
                if (!_wasSpeaking && sceneMode == ExpressionSceneMode.Normal && _currentVowels[0] > 1e-3f)
                {
                    _speechEntryA = _currentVowels[0];
                    _speechEntryBlend01 = 1f;
                }
                if (_speechEntryBlend01 > 0f)
                {
                    float entryDecay = vowelReleaseSec > 1e-4f ? safeDt / vowelReleaseSec : 1f;
                    _speechEntryBlend01 = Mathf.MoveTowards(_speechEntryBlend01, 0f, entryDecay);
                }

                float spokenA = Mathf.Clamp(targetA * vowelWeightScale, 0f, 100f);
                _currentVowels[0] = Mathf.Max(spokenA, _speechEntryA * _speechEntryBlend01);
                _currentVowels[1] = Mathf.Clamp(targetI * vowelWeightScale, 0f, 100f);
                _currentVowels[2] = Mathf.Clamp(targetU * vowelWeightScale, 0f, 100f);
                _currentVowels[3] = Mathf.Clamp(targetE * vowelWeightScale, 0f, 100f);
                _currentVowels[4] = Mathf.Clamp(targetO * vowelWeightScale, 0f, 100f);
                float vowelSum = _currentVowels[0] + _currentVowels[1] + _currentVowels[2] + _currentVowels[3] + _currentVowels[4];
                if (vowelSum > 100f)
                {
                    float norm = 100f / vowelSum;
                    for (int v = 0; v < 5; v++)
                        _currentVowels[v] *= norm;
                }
                _wasSpeaking = true;
            }
            else
            {
                _wasSpeaking = false;
                _speechEntryA = 0f;
                _speechEntryBlend01 = 0f;
                float releaseRate = vowelReleaseSec > 1e-4f ? (100f / vowelReleaseSec) * safeDt : 100f;
                float silentOpenRate = (100f / Mathf.Max(0.05f, expressionBlendSec)) * safeDt;
                float restA = GetSilentVowelATarget();
                _currentVowels[0] = Mathf.MoveTowards(_currentVowels[0], restA, restA > _currentVowels[0] ? silentOpenRate : releaseRate);
                for (int v = 1; v < 5; v++)
                    _currentVowels[v] = Mathf.MoveTowards(_currentVowels[v], 0f, releaseRate);
            }

            // 2. Resolve active base preset + optional speaking overlay preset
            ResolveActivePresets(out FacialExpressionPreset basePreset, out FacialExpressionPreset overlayPreset);
            ActivePresetId = basePreset != null ? basePreset.presetId : "";
            ActiveOverlayPresetId = overlayPreset != null ? overlayPreset.presetId : "";
            ActiveBlinkShapeName = basePreset != null ? basePreset.blinkBlendShapeName : "";

            // 3. Smooth S-curve interpolation for Eye/Brow (eyeBrowTransitionSec) and Mouth/Effect (expressionBlendSec)
            float eyeBrowDur = Mathf.Max(0.05f, eyeBrowTransitionSec);
            for (int i = 0; i < _managedShapes.Count; i++)
            {
                ManagedShapeState st = _managedShapes[i];
                float targetW = GetCombinedTargetWeight(basePreset, overlayPreset, st.name);
                if (Mathf.Abs(targetW - st.targetWeight) > 1e-3f)
                {
                    st.startWeight = st.currentWeight;
                    st.targetWeight = targetW;
                    st.transitionProgress = 0f;
                }
                if (st.transitionProgress < 1f)
                {
                    float dur = (st.layer == BlendShapeLayer.Eye || st.layer == BlendShapeLayer.Brow)
                        ? eyeBrowDur
                        : Mathf.Max(0.05f, expressionBlendSec);
                    st.transitionProgress = Mathf.Clamp01(st.transitionProgress + safeDt / dur);
                    float smoothT = Mathf.SmoothStep(0f, 1f, st.transitionProgress);
                    st.currentWeight = Mathf.Lerp(st.startWeight, st.targetWeight, smoothT);
                }
                else
                {
                    st.currentWeight = st.targetWeight;
                }
                _managedShapes[i] = st;
            }

            float targetPitchUp = GetCombinedTargetEyePitchUpDeg(basePreset, overlayPreset);
            if (Mathf.Abs(targetPitchUp - _eyePitchTargetDeg) > 1e-3f)
            {
                _eyePitchStartDeg = _currentEyePitchUpDeg;
                _eyePitchTargetDeg = targetPitchUp;
                _eyePitchProgress = 0f;
            }
            if (_eyePitchProgress < 1f)
            {
                float dur = Mathf.Max(0.05f, eyePitchTransitionSec);
                _eyePitchProgress = Mathf.Clamp01(_eyePitchProgress + safeDt / dur);
                float smoothT = Mathf.SmoothStep(0f, 1f, _eyePitchProgress);
                _currentEyePitchUpDeg = Mathf.Lerp(_eyePitchStartDeg, _eyePitchTargetDeg, smoothT);
            }
            else
            {
                _currentEyePitchUpDeg = _eyePitchTargetDeg;
            }

            // 4. Advance random blink state machine (latches blink shape per blink cycle)
            UpdateBlink(safeDt, basePreset);

            // 5. Write final modulated BlendShape weights & eyeball rotation
            ApplyAllBlendShapesAndEyes();
        }

        private void ResolveActivePresets(out FacialExpressionPreset basePreset, out FacialExpressionPreset overlayPreset)
        {
            basePreset = null;
            overlayPreset = null;
            if (library == null) return;

            CategoryExpressionRule activeRule = (IsSpeaking && _activeClip != null && IsClipMatchingCurrentScene(_activeClip))
                ? library.FindCategoryRule(_activeClip.category)
                : null;

            // Additive speaking overlay (applies ONLY while speaking that category, regardless of ExcitedFlag)
            if (activeRule != null && activeRule.enabled && !string.IsNullOrEmpty(activeRule.speakingOverlayPresetId))
                overlayPreset = library.FindPreset(activeRule.speakingOverlayPresetId);

            if (sceneMode == ExpressionSceneMode.NSeries)
            {
                // N-Series Scene: persistent ExcitedFlag (N_ExcitedFlag) vs persistent base (N_Base)
                if (excitedFlag)
                {
                    basePreset = library.FindPreset(library.nExcitedFlagPresetId);
                    if (basePreset != null) return;
                }

                if (activeRule != null && activeRule.enabled && !string.IsNullOrEmpty(activeRule.speakingPresetId))
                {
                    basePreset = library.FindPreset(activeRule.speakingPresetId);
                    if (basePreset != null) return;
                }

                basePreset = library.FindPreset(library.nBasePresetId);
                return;
            }

            // Normal Scene: ExcitedFlag > Speaking Category Rule > DefaultIdle
            if (excitedFlag)
            {
                basePreset = library.FindPreset(library.excitedFlagPresetId);
                if (basePreset != null) return;
            }

            if (activeRule != null && activeRule.enabled && !string.IsNullOrEmpty(activeRule.speakingPresetId))
            {
                basePreset = library.FindPreset(activeRule.speakingPresetId);
                if (basePreset != null) return;
            }

            basePreset = library.FindPreset(library.defaultIdlePresetId);
        }

        private static bool TryGetPresetTargetWeight(FacialExpressionPreset preset, string shapeName, out float weight)
        {
            weight = 0f;
            if (preset == null || preset.shapes == null) return false;
            for (int i = 0; i < preset.shapes.Count; i++)
            {
                BlendShapeWeightTarget t = preset.shapes[i];
                if (t != null && string.Equals(t.blendShapeName, shapeName, StringComparison.Ordinal))
                {
                    weight = Mathf.Clamp(t.weight, 0f, 100f);
                    return true;
                }
            }
            return false;
        }

        private static float GetPresetTargetWeight(FacialExpressionPreset preset, string shapeName)
        {
            return TryGetPresetTargetWeight(preset, shapeName, out float w) ? w : 0f;
        }

        private static float GetCombinedTargetWeight(FacialExpressionPreset basePreset, FacialExpressionPreset overlayPreset, string shapeName)
        {
            // Explicit overlay entries take precedence over base preset weights (e.g. n_climax setting eye_pleasure_3 to 30%).
            if (TryGetPresetTargetWeight(overlayPreset, shapeName, out float overW))
                return overW;
            return GetPresetTargetWeight(basePreset, shapeName);
        }

        private static float GetCombinedTargetEyePitchUpDeg(FacialExpressionPreset basePreset, FacialExpressionPreset overlayPreset)
        {
            float baseDeg = basePreset != null ? basePreset.eyePitchUpDeg : 0f;
            float overDeg = overlayPreset != null ? overlayPreset.eyePitchUpDeg : 0f;
            return Mathf.Max(baseDeg, overDeg);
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

        private void ApplyAllBlendShapesAndEyes()
        {
            if (faceSmr == null || faceSmr.sharedMesh == null) return;

            float vowelSumRaw = 0f;
            for (int v = 0; v < 5; v++)
                vowelSumRaw += Mathf.Clamp(_currentVowels[v], 0f, 100f);
            float vowelNormScale = vowelSumRaw > 100f ? (100f / vowelSumRaw) : 1f;
            float effectiveVowelSum = Mathf.Min(vowelSumRaw, 100f);
            float mouthKeepFactor = 1f - Mathf.Clamp01((effectiveVowelSum / 100f) * lipsyncMouthSuppressGain);
            float eyeKeepFactor = 1f - Mathf.Clamp01(_currentBlink01);

            // 1. Clear all managed blink BlendShapes first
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

            // 4. Clear inactive scene vowel BlendShapes, then apply active scene 5-vowel weights
            int[] activeVowelIndices = sceneMode == ExpressionSceneMode.NSeries ? _nSeriesVowelIndices : _normalVowelIndices;
            foreach (int vIdx in _allVowelIndices)
                faceSmr.SetBlendShapeWeight(vIdx, 0f);

            for (int v = 0; v < 5; v++)
            {
                int idx = activeVowelIndices[v];
                if (idx >= 0)
                {
                    float w = Mathf.Clamp(_currentVowels[v], 0f, 100f) * vowelNormScale;
                    float prev = faceSmr.GetBlendShapeWeight(idx);
                    faceSmr.SetBlendShapeWeight(idx, Mathf.Max(prev, w));
                }
            }

            // 5. Apply idempotent eyeball bone rotation (camera 2D eye gaze + preset upward pitch, zero frame accumulation)
            ApplyEyeGazeAndPitch(_currentEyePitchUpDeg, _lastStepDt, snapImmediate: false);
        }

        private void ApplyEyeGazeAndPitch(float presetPitchUpDeg, float dt, bool snapImmediate)
        {
            if (!_eyeBaseRotCached) return;

            Vector3 rightWorld = Vector3.zero;
            if (leftEyeBone != null && rightEyeBone != null)
                rightWorld = rightEyeBone.position - leftEyeBone.position;
            if (rightWorld.sqrMagnitude < 1e-6f && headBone != null)
                rightWorld = headBone.TransformDirection(_headLocalFaceRight);
            if (rightWorld.sqrMagnitude < 1e-6f)
                rightWorld = transform.right;
            rightWorld.Normalize();

            Vector3 upWorld = headBone != null ? headBone.TransformDirection(_headLocalFaceUp) : transform.up;
            upWorld = (upWorld - rightWorld * Vector3.Dot(upWorld, rightWorld));
            if (upWorld.sqrMagnitude < 1e-6f)
                upWorld = Vector3.up;
            upWorld.Normalize();
            Vector3 fwdWorld = Vector3.Cross(rightWorld, upWorld).normalized;

            float targetLYaw = 0f;
            float targetRYaw = 0f;
            float targetCamPitchUp = 0f;
            Vector3 eyeMidW = (leftEyeBone != null && rightEyeBone != null)
                ? 0.5f * (leftEyeBone.position + rightEyeBone.position)
                : (headBone != null ? headBone.position : transform.position);

            Camera cam = overrideGazeCamera != null ? overrideGazeCamera : Camera.main;
            bool validCamTarget = false;
            Vector3 midToCamNorm = fwdWorld;

            if (enableCameraEyeGaze && cam != null && cam.isActiveAndEnabled)
            {
                Vector3 midToCam = cam.transform.position - eyeMidW;
                float dist = midToCam.magnitude;
                if (dist >= 0.08f && dist <= 10.0f)
                {
                    midToCamNorm = midToCam / dist;
                    float zMid = Vector3.Dot(midToCamNorm, fwdWorld);
                    if (zMid >= -0.15f)
                    {
                        validCamTarget = true;
                        Vector3 focusW = eyeMidW + midToCamNorm * Mathf.Max(0.55f, dist);
                        ComputeSingleEyeAngles(leftEyeBone != null ? leftEyeBone.position : eyeMidW, focusW, rightWorld, upWorld, fwdWorld, out targetLYaw, out float lPitch);
                        ComputeSingleEyeAngles(rightEyeBone != null ? rightEyeBone.position : eyeMidW, focusW, rightWorld, upWorld, fwdWorld, out targetRYaw, out float rPitch);
                        targetCamPitchUp = 0.5f * (lPitch + rPitch);
                    }
                }
            }

            float alpha = (snapImmediate || eyeGazeSmoothTimeSec <= 1e-4f || dt <= 0f)
                ? 1f
                : (1f - Mathf.Exp(-dt / eyeGazeSmoothTimeSec));
            if (!snapImmediate && dt <= 0f)
                alpha = 1f;

            _smoothedCamLeftYawDeg = Mathf.Lerp(_smoothedCamLeftYawDeg, targetLYaw, alpha);
            _smoothedCamRightYawDeg = Mathf.Lerp(_smoothedCamRightYawDeg, targetRYaw, alpha);
            _smoothedCamPitchUpDeg = Mathf.Lerp(_smoothedCamPitchUpDeg, targetCamPitchUp, alpha);

            float finalPitchL = Mathf.Clamp(_smoothedCamPitchUpDeg + presetPitchUpDeg, -maxEyeGazePitchDownDeg, Mathf.Max(maxEyeGazePitchUpDeg, presetPitchUpDeg));
            float finalPitchR = finalPitchL;

            ApplySingleEyeYawPitch(leftEyeBone, _leftEyeBaseLocalRot, rightWorld, upWorld, _smoothedCamLeftYawDeg, finalPitchL);
            ApplySingleEyeYawPitch(rightEyeBone, _rightEyeBaseLocalRot, rightWorld, upWorld, _smoothedCamRightYawDeg, finalPitchR);

            float avgYaw = 0.5f * (_smoothedCamLeftYawDeg + _smoothedCamRightYawDeg);
            Quaternion midDeltaW = Quaternion.AngleAxis(avgYaw, upWorld) * Quaternion.AngleAxis(-finalPitchL, rightWorld);
            LastEyeGazeDirectionWorld = (midDeltaW * fwdWorld).normalized;
            LastAppliedEyeYawDeg = avgYaw;
            LastAppliedEyePitchUpDeg = finalPitchL;
            LastEyeGazeToCameraAngleDeg = validCamTarget
                ? Vector3.Angle(LastEyeGazeDirectionWorld, midToCamNorm)
                : Vector3.Angle(LastEyeGazeDirectionWorld, fwdWorld);
        }

        private void ComputeSingleEyeAngles(
            Vector3 eyePosW,
            Vector3 focusW,
            Vector3 rightWorld,
            Vector3 upWorld,
            Vector3 fwdWorld,
            out float clampedYawDeg,
            out float clampedPitchUpDeg)
        {
            Vector3 dir = focusW - eyePosW;
            if (dir.sqrMagnitude < 1e-6f)
            {
                clampedYawDeg = 0f;
                clampedPitchUpDeg = 0f;
                return;
            }
            dir.Normalize();
            float x = Vector3.Dot(dir, rightWorld);
            float y = Vector3.Dot(dir, upWorld);
            float z = Mathf.Max(0.05f, Vector3.Dot(dir, fwdWorld));
            float rawYaw = Mathf.Atan2(x, z) * Mathf.Rad2Deg;
            float horiz = Mathf.Sqrt(x * x + z * z);
            float rawPitchUp = Mathf.Atan2(y, horiz) * Mathf.Rad2Deg;
            clampedYawDeg = Mathf.Clamp(rawYaw, -maxEyeGazeYawDeg, maxEyeGazeYawDeg);
            clampedPitchUpDeg = Mathf.Clamp(rawPitchUp, -maxEyeGazePitchDownDeg, maxEyeGazePitchUpDeg);
        }

        private static void ApplySingleEyeYawPitch(
            Transform eye,
            Quaternion baseLocalRot,
            Vector3 rightWorld,
            Vector3 upWorld,
            float yawDeg,
            float pitchUpDeg)
        {
            if (eye == null) return;
            if (Mathf.Abs(yawDeg) < 1e-3f && Mathf.Abs(pitchUpDeg) < 1e-3f)
            {
                eye.localRotation = baseLocalRot;
                return;
            }

            Quaternion deltaW = Quaternion.AngleAxis(yawDeg, upWorld) * Quaternion.AngleAxis(-pitchUpDeg, rightWorld);
            if (eye.parent != null)
            {
                Quaternion parentRot = eye.parent.rotation;
                Quaternion deltaLocal = Quaternion.Inverse(parentRot) * deltaW * parentRot;
                eye.localRotation = deltaLocal * baseLocalRot;
            }
            else
            {
                eye.localRotation = deltaW * baseLocalRot;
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
