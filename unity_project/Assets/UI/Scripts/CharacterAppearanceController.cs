using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using UnityEngine.XR;
using VRM;
using VRGame.SoftBody;

namespace VRGame.UI
{
    /// <summary>
    /// Runtime driver for Settings UI Tab 2 (キャラクター):
    ///   - Outfit presets (Default slot 0 + extensible empty slots 1..7) & live outfit part chips
    ///     (Unequipped slots such as トップス & スカート are completely hidden; equipped parts pack into clean rows)
    ///   - Hairstyle presets (Default slot 0 + extensible empty slots 1..7) & live hair part chips
    ///     (Unequipped slots such as アホ毛 are completely hidden; equipped parts pack into clean rows)
    ///   - 3-Variant Body Shape switching (体型 1 = Cow0, 体型 2 = Cow100, 体型 3 = PlusXL) with Blackout Fade
    ///     and full T-pose Animator Rebind + clean socket recalibration (0.00mm previous-motion residue!)
    ///   - Non-destructive HSV Hair Color dyeing on Milltina's 5 hair SkinnedMeshRenderers (excluding cow horns/ears/tail)
    ///     using HideFlags.DontSave runtime material clones and exact shared-material restoration on Reset / OnDestroy.
    /// </summary>
    public class CharacterAppearanceController : MonoBehaviour
    {
        public enum ColorEditTarget
        {
            Hair = 0,
            Eye = 1
        }

        [Serializable]
        public struct ColorTargetTabRefs
        {
            public Button button;
            public Image background;
            public Image border;
            public Image swatchDot;
            public TMP_Text label;
        }

        [Serializable]
        public struct PresetSlotRefs
        {
            public GameObject root;
            public Button button;
            public Image background;
            public Image border;
            public TMP_Text label;
            public bool isPopulated;
        }

        [Serializable]
        public struct PartChipRefs
        {
            public string partId;
            public string displayName;
            public GameObject root;
            public Button button;
            public Image background;
            public Image border;
            public TMP_Text label;
        }

        [Serializable]
        public struct BodyVariantButtonRefs
        {
            public GameObject root;
            public Button button;
            public Image background;
            public Image border;
            public TMP_Text label;
        }

        private sealed class HairMaterialCloneEntry
        {
            public Material originalShared;
            public Material runtimeClone;
            public Color origColor = Color.white;
            public Color origShadowColor = new Color(0.75f, 0.68f, 0.76f, 1f);
            public Color origShadow2ndColor = new Color(0.79f, 0.87f, 0.93f, 1f);
            public Color origMatCapColor = new Color(2.0f, 1.9f, 1.8f, 0.4f);
            public Color origRimColor = new Color(0.44f, 0.47f, 0.72f, 1f);
            public Color origOutlineColor = new Color(0.38f, 0.38f, 0.38f, 1f);
        }

        private sealed class HairRendererBinding
        {
            public Renderer renderer;
            public Material[] originalSharedMaterials;
        }

        private sealed class EyeMaterialCloneEntry
        {
            public Material originalShared;
            public Material runtimeClone;
            public Vector4 origHsvg = new Vector4(0f, 1f, 1f, 1f);
            public Texture origAdjustMask;
        }

        private sealed class PartTargetGroup
        {
            public string partId = string.Empty;
            public readonly List<GameObject> targetObjects = new List<GameObject>(4);
            public readonly List<bool> targetDefaultActive = new List<bool>(4);
            public bool isVirtualBlendShapePart;
            public bool hasExplicitDefault;
            public bool explicitDefaultActive;
            public bool defaultActive;
            public bool currentActive;
            public bool HasTargets => targetObjects.Count > 0 || isVirtualBlendShapePart;
        }

        private sealed class OutfitPresetRuntimeGroup
        {
            public int presetIndex;
            public PartTargetGroup[] partBindings = Array.Empty<PartTargetGroup>();
            public GameObject springContainer;
            public readonly List<VRMSpringBone> directSprings = new List<VRMSpringBone>(4);
        }

        private sealed class HairPresetRuntimeGroup
        {
            public int presetIndex;
            public readonly List<GameObject> baseObjects = new List<GameObject>(4);
            public readonly List<Renderer> hairRenderers = new List<Renderer>(8);
            public PartTargetGroup[] partBindings = Array.Empty<PartTargetGroup>();
            public GameObject springContainer;
            public readonly List<VRMSpringBone> directSprings = new List<VRMSpringBone>(4);
        }

        [Header("UI Slot References")]
        [SerializeField] private PresetSlotRefs[] outfitPresetSlots = Array.Empty<PresetSlotRefs>();
        [SerializeField] private PartChipRefs[] outfitPartChips = Array.Empty<PartChipRefs>();
        [SerializeField] private RectTransform outfitChipRow1;
        [SerializeField] private RectTransform outfitChipRow2;
        [SerializeField] private RectTransform outfitChipRow3;
        [SerializeField] private RectTransform outfitChipRow4;
        [SerializeField] private PresetSlotRefs[] hairPresetSlots = Array.Empty<PresetSlotRefs>();
        [SerializeField] private PartChipRefs[] hairPartChips = Array.Empty<PartChipRefs>();
        [SerializeField] private RectTransform hairChipRow1;
        [SerializeField] private RectTransform hairChipRow2;
        [SerializeField] private BodyVariantButtonRefs[] bodyVariantButtons = Array.Empty<BodyVariantButtonRefs>();
        [SerializeField] private ColorTargetTabRefs hairColorTab;
        [SerializeField] private ColorTargetTabRefs eyeColorTab;
        [SerializeField] private HairColorWheelControl hairColorWheel;

        [Header("Eye Color Tinting (Non-Destructive Iris Mask)")]
        [SerializeField] private Texture2D eyeColorMask;
        [SerializeField] private Color defaultHairPreviewSwatch = new Color(0.86f, 0.85f, 0.88f, 1f);
        [SerializeField] private Color defaultEyePreviewSwatch = new Color(0.483f, 0.267f, 0.355f, 1f);
        [SerializeField] private float defaultEyeHue = 0.911f;
        [SerializeField] private float defaultEyeSat = 0.536f;
        [SerializeField] private float defaultEyeVal = 0.485f;

        [Header("Transition Behavior")]
        [SerializeField] private bool useBlackoutOnVariantSwitch = true;
        [SerializeField] private bool prewarmAppearanceOnPlayStart = true;
        [SerializeField] private ShaderVariantCollection appearanceShaderVariants;
        [SerializeField] private float chipMaxRowWidthPx = 496f;
        [SerializeField] private float chipRowSpacingPx = 8f;

        [Header("Visual Theme (Matches SettingsMenuController)")]
        [SerializeField] private Color slotActiveBg = new Color(0.185f, 0.168f, 0.125f, 1.00f);
        [SerializeField] private Color slotInactiveBg = new Color(0.145f, 0.148f, 0.165f, 0.985f);
        [SerializeField] private Color slotEmptyBg = new Color(0.105f, 0.108f, 0.120f, 0.92f);
        [SerializeField] private Color slotActiveBorder = new Color(0.91f, 0.80f, 0.51f, 1.00f);
        [SerializeField] private Color slotInactiveBorder = new Color(0.40f, 0.40f, 0.44f, 0.62f);
        [SerializeField] private Color slotEmptyBorder = new Color(0.33f, 0.33f, 0.36f, 0.40f);
        [SerializeField] private Color slotActiveText = new Color(0.97f, 0.89f, 0.63f, 1f);
        [SerializeField] private Color slotInactiveText = new Color(0.92f, 0.92f, 0.95f, 1f);

        [SerializeField] private Color chipActiveBg = new Color(0.185f, 0.168f, 0.125f, 1.00f);
        [SerializeField] private Color chipOffBg = new Color(0.145f, 0.148f, 0.165f, 0.98f);
        [SerializeField] private Color chipActiveBorder = new Color(0.91f, 0.80f, 0.51f, 1.00f);
        [SerializeField] private Color chipOffBorder = new Color(0.40f, 0.40f, 0.44f, 0.56f);
        [SerializeField] private Color chipActiveText = new Color(0.97f, 0.89f, 0.63f, 1f);
        [SerializeField] private Color chipOffText = new Color(0.88f, 0.88f, 0.92f, 1f);

        private static readonly MilltinaNoBraBodyShape[] VariantOrder =
        {
            MilltinaNoBraBodyShape.NoBra_Big100_Cow0,          // 体型 1 (Cow0)
            MilltinaNoBraBodyShape.NoBra_Big100_Cow100,        // 体型 2 (Cow100)
            MilltinaNoBraBodyShape.NoBra_Big100_Cow100_PlusXL  // 体型 3 (PlusXL)
        };

        private SettingsMenuController _menuController;
        private GameObject _targetCharacterRoot;
        private Animator _animator;
        private SoftBodyBreastController _softBody;
        private SelfHandBreastRigController _handRig;
        private GPZOpenXRContactBridge _gpz;
        private MotionTransitionPoseBlender _poseBlender;
        private SeizaSupinePartnerController _seizaCtrl;
        private ForearmLegGrabPartnerController _forearmCtrl;
        private KneelUprightPartnerController _kneelCtrl;
        private Kneel02PartnerController _kneel02Ctrl;
        private AllFoursUpperBodyPostureController _allFoursCtrl;
        private SupineStraddlePartnerController _supineCtrl;
        private NeckLengthController _neckLength;
        private VrmSpringBoneLateDriver _springDriver;
        private VRMSpringBone[] _springBones = Array.Empty<VRMSpringBone>();

        private SkinnedMeshRenderer _bodySmr;
        private SkinnedMeshRenderer _faceSmr;
        private SkinnedMeshRenderer _socksSmr;
        private SkinnedMeshRenderer _garterSmr;
        private SkinnedMeshRenderer _hatSmr;
        private SkinnedMeshRenderer _hairBaseSmr;
        private SkinnedMeshRenderer _kiriha27BaseSmr;
        private SkinnedMeshRenderer _odangoBaseSmr;
        private SkinnedMeshRenderer _odangoFrontSmr;
        private SkinnedMeshRenderer _odangoSideSmr;
        private SkinnedMeshRenderer _odangoTailSmr;

        private readonly List<HairRendererBinding> _hairRenderers = new List<HairRendererBinding>(32);
        private readonly Dictionary<Material, HairMaterialCloneEntry> _hairMatClones = new Dictionary<Material, HairMaterialCloneEntry>(12);
        private readonly List<HairRendererBinding> _eyeRenderers = new List<HairRendererBinding>(4);
        private readonly Dictionary<Material, EyeMaterialCloneEntry> _eyeMatClones = new Dictionary<Material, EyeMaterialCloneEntry>(4);
        private PartTargetGroup[] _outfitPartBindings = Array.Empty<PartTargetGroup>();
        private OutfitPresetRuntimeGroup[] _outfitPresetGroups = Array.Empty<OutfitPresetRuntimeGroup>();
        private PartTargetGroup[] _hairPartBindings = Array.Empty<PartTargetGroup>();
        private HairPresetRuntimeGroup[] _hairPresetGroups = Array.Empty<HairPresetRuntimeGroup>();
        private VRMSpringBone _catEarSpring;
        private VRMSpringBone _catTailSpring;
        private VRMSpringBone _nutsBunnyEarSpring;
        private VRMSpringBone _nutsBunnyTailSpring;
        private VRMSpringBone _liliaFoxEarSpring;
        private VRMSpringBone _liliaFoxTailSpring;
        private readonly List<SkinnedMeshRenderer> _outfitFitSmrs = new List<SkinnedMeshRenderer>(16);
        private bool _listenersBound;
        private int _pendingBlackoutVariantIndex = -1;
        private bool _topsForcedOffByScene;
        private bool[] _savedTopsActiveBeforeSceneLock;
        private string _lastDefaultEarPartId = "ear_cow";
        private bool _cowTailSuppressedByCatTail;

        // Strictly isolated per-target HSV states so switching Hair <-> Eye NEVER leaks colors across targets!
        private float _hairHue = 0.58f;
        private float _hairSat = 0f;
        private float _hairVal = 1f;
        private float _eyeHue = 0.911f;
        private float _eyeSat = 0.536f;
        private float _eyeVal = 0.485f;
        private bool _suppressWheelCallback;

        public int ActiveOutfitPresetIndex { get; private set; }
        public bool IsTopsForcedOffByScene => _topsForcedOffByScene;
        public int ActiveHairPresetIndex { get; private set; }
        public int ActiveBodyVariantIndex { get; private set; }
        public ColorEditTarget ActiveColorTarget { get; private set; } = ColorEditTarget.Hair;
        public bool IsVariantBlackoutPending => _pendingBlackoutVariantIndex >= 0;
        public bool IsHairColorDefault { get; private set; } = true;
        private bool _hasPrewarmedAssets;
        private Coroutine _prewarmCoroutine;
        private GameObject _prewarmTempCamGo;
        private GameObject _prewarmTempQuadGo;
        private RenderTexture _prewarmTempRt;
        private RenderTexture _prewarmTempBounceRt;
        private readonly Dictionary<Mesh, Dictionary<string, int>> _blendShapeIndexCache = new Dictionary<Mesh, Dictionary<string, int>>(32);

        public bool HasPrewarmedAppearanceAssets => _hasPrewarmedAssets;
        public bool IsPrewarmingAppearanceAssets => _prewarmCoroutine != null;
        public ShaderVariantCollection AppearanceShaderVariants => appearanceShaderVariants;
        public Color CurrentAppliedHairColor { get; private set; } = Color.white;
        public bool IsEyeColorDefault { get; private set; } = true;
        public Color CurrentAppliedEyeColor { get; private set; } = new Color(0.483f, 0.267f, 0.355f, 1f);
        public GameObject TargetCharacterRoot => _targetCharacterRoot;
        public HairColorWheelControl ColorWheel => hairColorWheel;
        public int BoundHairRendererCount => _hairRenderers.Count;
        public int ActiveHairPresetRendererCount =>
            (_hairPresetGroups != null && ActiveHairPresetIndex >= 0 && ActiveHairPresetIndex < _hairPresetGroups.Length && _hairPresetGroups[ActiveHairPresetIndex] != null)
                ? _hairPresetGroups[ActiveHairPresetIndex].hairRenderers.Count
                : _hairRenderers.Count;
        public int PopulatedOutfitPresetCount
        {
            get
            {
                if (outfitPresetSlots == null) return 0;
                int c = 0;
                for (int i = 0; i < outfitPresetSlots.Length; i++)
                    if (outfitPresetSlots[i].isPopulated) c++;
                return c;
            }
        }
        public int PopulatedHairPresetCount
        {
            get
            {
                if (hairPresetSlots == null) return 0;
                int c = 0;
                for (int i = 0; i < hairPresetSlots.Length; i++)
                    if (hairPresetSlots[i].isPopulated) c++;
                return c;
            }
        }
        public int BoundEyeRendererCount => _eyeRenderers.Count;

        public event Action<int, MilltinaNoBraBodyShape> OnBodyVariantChanged;
        public event Action<int> OnOutfitPresetChanged;
        public event Action<int> OnHairPresetChanged;
        public event Action<Color, bool> OnHairColorApplied;
        public event Action<Color, bool> OnEyeColorApplied;

        private void Awake()
        {
            _menuController = GetComponent<SettingsMenuController>();
            BindListeners();
        }

        private void OnEnable()
        {
            if (Application.isPlaying && prewarmAppearanceOnPlayStart && !_hasPrewarmedAssets &&
                _prewarmCoroutine == null && _targetCharacterRoot != null)
            {
                _prewarmCoroutine = StartCoroutine(PrewarmAppearanceAssetsProgressiveCoroutine());
            }
        }

        private void OnDisable()
        {
            _pendingBlackoutVariantIndex = -1;
            StopAndCleanupPrewarmResources();
        }

        private void OnDestroy()
        {
            StopAndCleanupPrewarmResources();
            if (hairColorWheel != null)
                hairColorWheel.OnHairHsvChanged -= HandleWheelHsvChanged;

            RestoreAndDisposeRuntimeHairClones();
            RestoreAndDisposeRuntimeEyeClones();
        }

        public void InitializeState()
        {
            if (_menuController == null)
                _menuController = GetComponent<SettingsMenuController>();
            BindListeners();
            ActiveOutfitPresetIndex = 0;
            ActiveHairPresetIndex = 0;
            if (IsEyeColorDefault)
            {
                _eyeHue = defaultEyeHue;
                _eyeSat = defaultEyeSat;
                _eyeVal = defaultEyeVal;
                CurrentAppliedEyeColor = defaultEyePreviewSwatch;
            }
            SelectColorTarget(ActiveColorTarget);
            RefreshAllVisuals();
            if (hairColorWheel != null)
                hairColorWheel.EnsureSvTextureAndVisuals();
        }

        public void BindCharacter(GameObject characterRoot)
        {
            if (_menuController == null)
                _menuController = GetComponent<SettingsMenuController>();

            if (_targetCharacterRoot == characterRoot && _hairRenderers.Count > 0)
            {
                SyncActiveBodyVariantFromCharacter();
                RefreshAllVisuals();
                return;
            }

            StopAndCleanupPrewarmResources();
            _hasPrewarmedAssets = false;
            RestoreAndDisposeRuntimeHairClones();
            RestoreAndDisposeRuntimeEyeClones();

            _targetCharacterRoot = characterRoot;
            _animator = null;
            _softBody = null;
            _handRig = null;
            _gpz = null;
            _poseBlender = null;
            _seizaCtrl = null;
            _forearmCtrl = null;
            _kneelCtrl = null;
            _kneel02Ctrl = null;
            _allFoursCtrl = null;
            _supineCtrl = null;
            _neckLength = null;
            _springDriver = null;
            _springBones = Array.Empty<VRMSpringBone>();
            _bodySmr = null;
            _faceSmr = null;
            _socksSmr = null;
            _garterSmr = null;
            _hatSmr = null;
            _hairBaseSmr = null;
            _kiriha27BaseSmr = null;
            _odangoBaseSmr = null;
            _odangoFrontSmr = null;
            _odangoSideSmr = null;
            _odangoTailSmr = null;
            _hairRenderers.Clear();
            _eyeRenderers.Clear();
            _catEarSpring = null;
            _catTailSpring = null;
            _nutsBunnyEarSpring = null;
            _nutsBunnyTailSpring = null;
            _liliaFoxEarSpring = null;
            _liliaFoxTailSpring = null;
            _outfitFitSmrs.Clear();
            _lastDefaultEarPartId = "ear_cow";
            _cowTailSuppressedByCatTail = false;

            const int outfitPresetGroupCount = 8;
            const int hairPresetGroupCount = 8;
            int outfitChipLen = outfitPartChips != null ? outfitPartChips.Length : 0;
            int hairChipLen = hairPartChips != null ? hairPartChips.Length : 0;

            // Persistent trait bindings (ears / horns / tails) are shared across all outfit presets so user traits
            // remain intact when switching between Default, Lunabelle, and future outfits!
            var sharedTraitBindings = new PartTargetGroup[outfitChipLen];
            for (int i = 0; i < outfitChipLen; i++)
            {
                string pid = outfitPartChips[i].partId;
                if (IsPersistentTraitPartId(pid))
                    sharedTraitBindings[i] = new PartTargetGroup { partId = pid };
            }

            _outfitPresetGroups = new OutfitPresetRuntimeGroup[outfitPresetGroupCount];
            for (int p = 0; p < outfitPresetGroupCount; p++)
            {
                var ogrp = new OutfitPresetRuntimeGroup
                {
                    presetIndex = p,
                    partBindings = new PartTargetGroup[outfitChipLen]
                };
                for (int i = 0; i < outfitChipLen; i++)
                {
                    ogrp.partBindings[i] = sharedTraitBindings[i] ?? new PartTargetGroup { partId = outfitPartChips[i].partId };
                }
                _outfitPresetGroups[p] = ogrp;
            }
            int initOutfitPreset = Mathf.Clamp(ActiveOutfitPresetIndex, 0, outfitPresetGroupCount - 1);
            _outfitPartBindings = _outfitPresetGroups[initOutfitPreset].partBindings;

            _hairPresetGroups = new HairPresetRuntimeGroup[hairPresetGroupCount];
            for (int p = 0; p < hairPresetGroupCount; p++)
            {
                var grp = new HairPresetRuntimeGroup
                {
                    presetIndex = p,
                    partBindings = new PartTargetGroup[hairChipLen]
                };
                for (int i = 0; i < hairChipLen; i++)
                    grp.partBindings[i] = new PartTargetGroup { partId = hairPartChips[i].partId };
                _hairPresetGroups[p] = grp;
            }
            int initPreset = Mathf.Clamp(ActiveHairPresetIndex, 0, hairPresetGroupCount - 1);
            _hairPartBindings = _hairPresetGroups[initPreset].partBindings;

            if (_targetCharacterRoot == null)
            {
                RefreshAllVisuals();
                return;
            }

            _animator = _targetCharacterRoot.GetComponentInChildren<Animator>(true);
            _softBody = _targetCharacterRoot.GetComponentInChildren<SoftBodyBreastController>(true);
            _handRig = _targetCharacterRoot.GetComponentInChildren<SelfHandBreastRigController>(true);
            _gpz = _targetCharacterRoot.GetComponentInChildren<GPZOpenXRContactBridge>(true);
            _poseBlender = _targetCharacterRoot.GetComponentInChildren<MotionTransitionPoseBlender>(true);
            _seizaCtrl = _targetCharacterRoot.GetComponentInChildren<SeizaSupinePartnerController>(true);
            _forearmCtrl = _targetCharacterRoot.GetComponentInChildren<ForearmLegGrabPartnerController>(true);
            _kneelCtrl = _targetCharacterRoot.GetComponentInChildren<KneelUprightPartnerController>(true);
            _kneel02Ctrl = _targetCharacterRoot.GetComponentInChildren<Kneel02PartnerController>(true);
            _allFoursCtrl = _targetCharacterRoot.GetComponentInChildren<AllFoursUpperBodyPostureController>(true);
            _supineCtrl = _targetCharacterRoot.GetComponentInChildren<SupineStraddlePartnerController>(true);
            _neckLength = _targetCharacterRoot.GetComponentInChildren<NeckLengthController>(true);
            _springDriver = _targetCharacterRoot.GetComponentInChildren<VrmSpringBoneLateDriver>(true);
            _springBones = _targetCharacterRoot.GetComponentsInChildren<VRMSpringBone>(true);

            for (int si = 0; si < _springBones.Length; si++)
            {
                VRMSpringBone sp = _springBones[si];
                if (sp == null) continue;
                string cmt = sp.m_comment ?? string.Empty;
                if (string.Equals(cmt, "Hair_Front_Bangs", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(cmt, "Hair_Default_Side", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(cmt, "Hair_TwinTails", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(cmt, "Hair_TwinTail_Ribbons", StringComparison.OrdinalIgnoreCase))
                {
                    _hairPresetGroups[0].directSprings.Add(sp);
                }
                else if (string.Equals(cmt, "CatTraits_Ear", StringComparison.OrdinalIgnoreCase))
                {
                    _catEarSpring = sp;
                }
                else if (string.Equals(cmt, "CatTraits_Tail", StringComparison.OrdinalIgnoreCase))
                {
                    _catTailSpring = sp;
                }
                else if (string.Equals(cmt, "NutsBunny_Ear", StringComparison.OrdinalIgnoreCase))
                {
                    _nutsBunnyEarSpring = sp;
                }
                else if (string.Equals(cmt, "NutsBunny_Tail", StringComparison.OrdinalIgnoreCase))
                {
                    _nutsBunnyTailSpring = sp;
                }
                else if (string.Equals(cmt, "LiliaMare_FoxEar", StringComparison.OrdinalIgnoreCase))
                {
                    _liliaFoxEarSpring = sp;
                }
                else if (string.Equals(cmt, "LiliaMare_FoxTail", StringComparison.OrdinalIgnoreCase))
                {
                    _liliaFoxTailSpring = sp;
                }
            }
            Transform[] allChildTrs = _targetCharacterRoot.GetComponentsInChildren<Transform>(true);
            for (int ti = 0; ti < allChildTrs.Length; ti++)
            {
                Transform t = allChildTrs[ti];
                if (t == null) continue;
                if (string.Equals(t.name, "SpringBones_Lunabelle", StringComparison.OrdinalIgnoreCase))
                    _outfitPresetGroups[1].springContainer = t.gameObject;
                else if (string.Equals(t.name, "SpringBones_NutsBunny", StringComparison.OrdinalIgnoreCase))
                    _outfitPresetGroups[2].springContainer = t.gameObject;
                else if (string.Equals(t.name, "SpringBones_MhWitch", StringComparison.OrdinalIgnoreCase))
                    _outfitPresetGroups[3].springContainer = t.gameObject;
                else if (string.Equals(t.name, "SpringBones_LiliaMare", StringComparison.OrdinalIgnoreCase))
                    _outfitPresetGroups[4].springContainer = t.gameObject;
                else if (string.Equals(t.name, "SpringBones_Kiriha22", StringComparison.OrdinalIgnoreCase))
                    _hairPresetGroups[1].springContainer = t.gameObject;
                else if (string.Equals(t.name, "SpringBones_Kiriha25", StringComparison.OrdinalIgnoreCase))
                    _hairPresetGroups[2].springContainer = t.gameObject;
                else if (string.Equals(t.name, "SpringBones_Kiriha27", StringComparison.OrdinalIgnoreCase))
                    _hairPresetGroups[3].springContainer = t.gameObject;
                else if (string.Equals(t.name, "SpringBones_Odango", StringComparison.OrdinalIgnoreCase))
                    _hairPresetGroups[4].springContainer = t.gameObject;
                else if (string.Equals(t.name, "SpringBones_Kurage", StringComparison.OrdinalIgnoreCase))
                    _hairPresetGroups[5].springContainer = t.gameObject;
                else if (string.Equals(t.name, "SpringBones_Kusekke", StringComparison.OrdinalIgnoreCase))
                    _hairPresetGroups[6].springContainer = t.gameObject;
                else if (string.Equals(t.name, "SpringBones_Sarasara", StringComparison.OrdinalIgnoreCase))
                    _hairPresetGroups[7].springContainer = t.gameObject;
            }

            if (_softBody != null)
                _softBody.deactivateBraMeshForNoBra = true;

            Renderer[] allRenderers = _targetCharacterRoot.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < allRenderers.Length; i++)
            {
                Renderer r = allRenderers[i];
                if (r == null) continue;
                // Prevent Unity frustum culling from hiding hair, outfit parts, or body in close-up VR/PC POV
                // when animations displace bones far outside the bind-pose T-pose AABB (especially Supine/Kneel).
                if (r is SkinnedMeshRenderer anySmr && !anySmr.updateWhenOffscreen)
                    anySmr.updateWhenOffscreen = true;
                string goName = r.gameObject.name;

                if (string.Equals(goName, "Milltina_body", StringComparison.OrdinalIgnoreCase) && r is SkinnedMeshRenderer bSmr)
                    _bodySmr = bSmr;
                else if (string.Equals(goName, "Milltina_cloth_bra", StringComparison.OrdinalIgnoreCase))
                    r.gameObject.SetActive(false); // トップス is unequipped on this preset

                // Bind hair renderers across Default (Milltina_hair_*) and Kiriha (Kiriha22/25/27_hair_*),
                // excluding Milltina_cloth_hair_ribbon, Milltina_cloth_hat, and Milltina_cow_ears/horns/tail!
                // Note: Kiriha22_hair_ribbon is a hair-bow made of hair strands, so it IS dyed with hair color.
                bool isDefaultHairMesh =
                    goName.IndexOf("Milltina_hair", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    goName.IndexOf("cloth", StringComparison.OrdinalIgnoreCase) < 0 &&
                    goName.IndexOf("ribbon", StringComparison.OrdinalIgnoreCase) < 0;
                bool isKiriha22HairMesh = goName.StartsWith("Kiriha22_hair_", StringComparison.OrdinalIgnoreCase);
                bool isKiriha25HairMesh = goName.StartsWith("Kiriha25_hair_", StringComparison.OrdinalIgnoreCase);
                bool isKiriha27HairMesh = goName.StartsWith("Kiriha27_hair_", StringComparison.OrdinalIgnoreCase);
                bool isOdangoHairMesh = goName.StartsWith("Odango_hair_", StringComparison.OrdinalIgnoreCase);
                bool isKurageHairMesh = goName.StartsWith("Kurage_hair_", StringComparison.OrdinalIgnoreCase);
                bool isKusekkeHairMesh = goName.StartsWith("Kusekke_hair_", StringComparison.OrdinalIgnoreCase);
                bool isSarasaraHairMesh = goName.StartsWith("Sarasara_hair_", StringComparison.OrdinalIgnoreCase);

                if (isDefaultHairMesh || isKiriha22HairMesh || isKiriha25HairMesh || isKiriha27HairMesh ||
                    isOdangoHairMesh || isKurageHairMesh || isKusekkeHairMesh || isSarasaraHairMesh)
                {
                    var shared = r.sharedMaterials;
                    var copy = new Material[shared.Length];
                    Array.Copy(shared, copy, shared.Length);
                    _hairRenderers.Add(new HairRendererBinding
                    {
                        renderer = r,
                        originalSharedMaterials = copy
                    });

                    if (isDefaultHairMesh) _hairPresetGroups[0].hairRenderers.Add(r);
                    else if (isKiriha22HairMesh) _hairPresetGroups[1].hairRenderers.Add(r);
                    else if (isKiriha25HairMesh) _hairPresetGroups[2].hairRenderers.Add(r);
                    else if (isKiriha27HairMesh) _hairPresetGroups[3].hairRenderers.Add(r);
                    else if (isOdangoHairMesh) _hairPresetGroups[4].hairRenderers.Add(r);
                    else if (isKurageHairMesh) _hairPresetGroups[5].hairRenderers.Add(r);
                    else if (isKusekkeHairMesh) _hairPresetGroups[6].hairRenderers.Add(r);
                    else if (isSarasaraHairMesh) _hairPresetGroups[7].hairRenderers.Add(r);

                    if (string.Equals(goName, "Milltina_hair_base", StringComparison.OrdinalIgnoreCase) && r is SkinnedMeshRenderer hSmr)
                        _hairBaseSmr = hSmr;
                    else if (string.Equals(goName, "Kiriha27_hair_base", StringComparison.OrdinalIgnoreCase) && r is SkinnedMeshRenderer k27Smr)
                        _kiriha27BaseSmr = k27Smr;
                    else if (string.Equals(goName, "Odango_hair_base", StringComparison.OrdinalIgnoreCase) && r is SkinnedMeshRenderer odBaseSmr)
                        _odangoBaseSmr = odBaseSmr;
                    else if (string.Equals(goName, "Odango_hair_front", StringComparison.OrdinalIgnoreCase) && r is SkinnedMeshRenderer odFrontSmr)
                        _odangoFrontSmr = odFrontSmr;
                    else if (string.Equals(goName, "Odango_hair_side", StringComparison.OrdinalIgnoreCase) && r is SkinnedMeshRenderer odSideSmr)
                        _odangoSideSmr = odSideSmr;
                    else if (string.Equals(goName, "Odango_hair_tail", StringComparison.OrdinalIgnoreCase) && r is SkinnedMeshRenderer odTailSmr)
                        _odangoTailSmr = odTailSmr;
                }

                // Bind face/eye renderer (Body with Milltina_Face / Milltina_Face_Alpha) strictly for masked iris tinting
                if (string.Equals(goName, "Body", StringComparison.OrdinalIgnoreCase) && r.sharedMaterials != null)
                {
                    bool hasFaceMat = false;
                    for (int mi = 0; mi < r.sharedMaterials.Length; mi++)
                    {
                        Material m = r.sharedMaterials[mi];
                        if (m != null && (m.name.IndexOf("Face", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                          m.name.IndexOf("Eye", StringComparison.OrdinalIgnoreCase) >= 0))
                        {
                            hasFaceMat = true;
                            break;
                        }
                    }

                    if (hasFaceMat)
                    {
                        if (r is SkinnedMeshRenderer fSmr)
                        {
                            _faceSmr = fSmr;
                            // Ensure PlayMode MSAA 4x/8x inner-mouth SubMesh split (2 -> 3 slots) runs BEFORE
                            // snapshotting originalSharedMaterials so eye-color tinting & reset preserve SubMesh 2!
                            if (Application.isPlaying)
                            {
                                var faceExprCtrl = fSmr.GetComponentInParent<VRGame.Lipsync.CharacterFaceExpressionController>(true);
                                if (faceExprCtrl != null)
                                    faceExprCtrl.EnsureRuntimeFaceMsaaSubmeshSplit();
                            }
                        }
                        var shared = r.sharedMaterials;
                        var copy = new Material[shared.Length];
                        Array.Copy(shared, copy, shared.Length);
                        _eyeRenderers.Add(new HairRendererBinding
                        {
                            renderer = r,
                            originalSharedMaterials = copy
                        });
                    }
                }

                MapRendererToPartChips(r);
            }

            if (_faceSmr != null)
            {
                RegisterVirtualOutfitPart("ear_human", defaultActive: false);
                RegisterVirtualOutfitPart("ear_elf", defaultActive: false);
            }
            if (_odangoFrontSmr != null && _odangoFrontSmr.sharedMesh != null &&
                _odangoFrontSmr.sharedMesh.GetBlendShapeIndex("Ahoge_×") >= 0)
            {
                RegisterVirtualHairPart(4, "ahoge", defaultActive: true);
            }

            for (int p = 0; p < _outfitPresetGroups.Length; p++)
                FinalizePartBindingDefaults(_outfitPresetGroups[p].partBindings);
            for (int p = 0; p < _hairPresetGroups.Length; p++)
                FinalizePartBindingDefaults(_hairPresetGroups[p].partBindings);

            SyncActiveBodyVariantFromCharacter();
            ApplyActiveOutfitPresetState(resetPartsToDefault: true, resetSprings: false, preservePersistentTraits: false);
            ApplyActiveHairPresetState(resetPartsToDefault: true, resetSprings: false);

            if (!IsHairColorDefault)
                ApplyHairHsvInternal(_hairHue, _hairSat, _hairVal, false);
            if (!IsEyeColorDefault)
                ApplyEyeHsvInternal(_eyeHue, _eyeSat, _eyeVal, false);

            RefreshAllVisuals();

            if (Application.isPlaying && prewarmAppearanceOnPlayStart && !_hasPrewarmedAssets && _prewarmCoroutine == null && isActiveAndEnabled)
                _prewarmCoroutine = StartCoroutine(PrewarmAppearanceAssetsProgressiveCoroutine());
        }

        /// <summary>
        /// TDR-safe progressive startup prewarm: waits for initial PlayMode frames to settle, then warms
        /// 1 material per frame on a tiny 16x16 Depth16 no-MSAA 2-triangle quad isolated at (0,-500,0)
        /// (plus 1 ShaderVariantCollection variant/frame via WarmUpProgressively on Standalone/VR).
        /// Never stacks 121 overlapping skinned meshes or forces synchronous blocking compiles on Frame 0,
        /// preventing RTX 50-series Windows WDDM 2-second GPU TDR resets while eliminating outfit switch hitches.
        /// </summary>
        private IEnumerator PrewarmAppearanceAssetsProgressiveCoroutine()
        {
            // Let Frame 0..3 (MainCamera, LilSSRTBounceCameraRig, SettingsMenuUI) finish cleanly first
            for (int w = 0; w < 4; w++)
                yield return null;

            IEnumerator steps = CreateProgressivePrewarmSequence(waitPerStep: true);
            try
            {
                while (steps.MoveNext())
                    yield return steps.Current;
            }
            finally
            {
                (steps as IDisposable)?.Dispose();
                _prewarmCoroutine = null;
            }
        }

#if UNITY_EDITOR
        /// <summary>
        /// Deterministic step enumerator for EditMode/batchmode verification of the exact same
        /// 1-material-per-step 16x16 progressive prewarm path (calls GL.Flush between steps).
        /// </summary>
        public IEnumerator CreateProgressivePrewarmSequenceForTesting()
        {
            return CreateProgressivePrewarmSequence(waitPerStep: false);
        }
#endif

        private static int GetOutfitPrewarmPriority(string goName)
        {
            if (string.IsNullOrEmpty(goName)) return 99;
            if (goName.StartsWith("LiliaMare_", StringComparison.OrdinalIgnoreCase)) return 0;
            if (goName.StartsWith("Lunabelle_", StringComparison.OrdinalIgnoreCase)) return 1;
            if (goName.StartsWith("MhWitch_", StringComparison.OrdinalIgnoreCase)) return 2;
            if (goName.StartsWith("NutsBunny_", StringComparison.OrdinalIgnoreCase)) return 3;
            if (goName.StartsWith("Milltina_cloth_", StringComparison.OrdinalIgnoreCase)) return 4;
            return 10; // Hairstyles / body / other
        }

        private IEnumerator CreateProgressivePrewarmSequence(bool waitPerStep)
        {
            if (_targetCharacterRoot == null)
                yield break;

            // 1) Collect unique materials + inactive outfit SkinnedMeshRenderers + inactive outfit VRMSpringBones,
            //    strictly prioritizing LiliaMare (sole user of CutoutOutline, 11,860 bones, 70 spring roots) FIRST
            //    and ALL extra outfits BEFORE inactive hairstyles!
            Renderer[] allRenderers = _targetCharacterRoot.GetComponentsInChildren<Renderer>(true);
            var primaryMats = new List<(Material mat, Renderer src, int prio)>(16);
            var secondaryMats = new List<(Material mat, Renderer src, int prio)>(48);
            var outfitSmrs = new List<(SkinnedMeshRenderer smr, int prio)>(64);
            var seenMats = new HashSet<Material>();
            var seenShaderSigs = new HashSet<string>();

            for (int i = 0; i < allRenderers.Length; i++)
            {
                Renderer r = allRenderers[i];
                if (r == null) continue;
                int prio = GetOutfitPrewarmPriority(r.gameObject.name);
                if (prio <= 3 && r is SkinnedMeshRenderer smr && !smr.gameObject.activeInHierarchy && smr.sharedMesh != null)
                    outfitSmrs.Add((smr, prio));

                Material[] mats = r.sharedMaterials;
                if (mats == null) continue;
                for (int m = 0; m < mats.Length; m++)
                {
                    Material mat = mats[m];
                    if (mat == null || mat.shader == null || !seenMats.Add(mat)) continue;
                    string[] kws = mat.shaderKeywords;
                    if (kws != null && kws.Length > 1) Array.Sort(kws, StringComparer.Ordinal);
                    string sig = mat.shader.name + "|" + (kws != null ? string.Join(",", kws) : string.Empty);
                    if (seenShaderSigs.Add(sig))
                        primaryMats.Add((mat, r, prio));
                    else
                        secondaryMats.Add((mat, r, prio));
                }
            }

            primaryMats.Sort((a, b) => a.prio.CompareTo(b.prio));
            secondaryMats.Sort((a, b) => a.prio.CompareTo(b.prio));
            outfitSmrs.Sort((a, b) => a.prio.CompareTo(b.prio));

            var outfitSprings = new List<VRMSpringBone>(24);
            int[] springPresetOrder = { 4, 1, 3, 2 }; // LiliaMare -> Lunabelle -> MhWitch -> NutsBunny
            if (_outfitPresetGroups != null)
            {
                for (int oi = 0; oi < springPresetOrder.Length; oi++)
                {
                    int pidx = springPresetOrder[oi];
                    if (pidx < 0 || pidx >= _outfitPresetGroups.Length) continue;
                    var grp = _outfitPresetGroups[pidx];
                    if (grp == null || grp.springContainer == null) continue;
                    var sps = grp.springContainer.GetComponentsInChildren<VRMSpringBone>(true);
                    for (int si = 0; si < sps.Length; si++)
                        if (sps[si] != null) outfitSprings.Add(sps[si]);
                }
            }

            const int isolatedPrewarmLayer = 31;
            var warmedMats = new HashSet<Material>();

            try
            {
                Camera mainCam = Camera.main;
                var mainUrp = mainCam != null ? mainCam.GetComponent<UniversalAdditionalCameraData>() : null;
                bool useHdr = mainCam != null && mainCam.allowHDR;
                bool mainRenderShadows = mainUrp != null ? mainUrp.renderShadows : true;
                CameraOverrideOption mainDepthOpt = mainUrp != null ? mainUrp.requiresDepthOption : CameraOverrideOption.UsePipelineSettings;
                CameraOverrideOption mainColorOpt = mainUrp != null ? mainUrp.requiresColorOption : CameraOverrideOption.UsePipelineSettings;

                // 2) Create isolated 16x16 Depth16 (RenderGraph-compliant) no-MSAA warmup camera + 2-tri quad
                var rtDesc = new RenderTextureDescriptor(16, 16, useHdr ? RenderTextureFormat.ARGBHalf : RenderTextureFormat.ARGB32, 16)
                {
                    msaaSamples = 1,
                    useMipMap = false,
                    autoGenerateMips = false,
                    depthStencilFormat = GraphicsFormat.D16_UNorm
                };
                _prewarmTempRt = new RenderTexture(rtDesc)
                {
                    name = "AppearancePrewarm16x16_RT",
                    hideFlags = HideFlags.DontSave
                };
                _prewarmTempRt.Create();

                var bounceRtDesc = new RenderTextureDescriptor(16, 16, RenderTextureFormat.ARGB32, 16)
                {
                    msaaSamples = 1,
                    useMipMap = false,
                    autoGenerateMips = false,
                    depthStencilFormat = GraphicsFormat.D16_UNorm
                };
                _prewarmTempBounceRt = new RenderTexture(bounceRtDesc)
                {
                    name = "AppearancePrewarmBounce16x16_RT",
                    hideFlags = HideFlags.DontSave
                };
                _prewarmTempBounceRt.Create();

                _prewarmTempCamGo = new GameObject("AppearancePrewarmCamera_Temp") { hideFlags = HideFlags.DontSave };
                _prewarmTempCamGo.transform.position = new Vector3(0f, -500f, 0f);
                _prewarmTempCamGo.transform.rotation = Quaternion.identity;

                Camera warmupCam = _prewarmTempCamGo.AddComponent<Camera>();
                warmupCam.enabled = false;
                warmupCam.targetTexture = _prewarmTempRt;
                warmupCam.stereoTargetEye = StereoTargetEyeMask.None;
                warmupCam.nearClipPlane = 0.1f;
                warmupCam.farClipPlane = 5.0f;
                warmupCam.fieldOfView = 45f;
                warmupCam.allowMSAA = false;
                warmupCam.allowHDR = useHdr;
                warmupCam.useOcclusionCulling = false;
                warmupCam.clearFlags = CameraClearFlags.SolidColor;
                warmupCam.backgroundColor = Color.black;
                warmupCam.cullingMask = 1 << isolatedPrewarmLayer;

                var urpData = _prewarmTempCamGo.AddComponent<UniversalAdditionalCameraData>();
                urpData.renderPostProcessing = false;
                urpData.antialiasing = AntialiasingMode.None;
                urpData.requiresDepthOption = mainDepthOpt;
                urpData.requiresColorOption = mainColorOpt;
                urpData.dithering = false;
                urpData.stopNaN = false;
                urpData.renderShadows = mainRenderShadows;

                _prewarmTempQuadGo = GameObject.CreatePrimitive(PrimitiveType.Quad);
                _prewarmTempQuadGo.name = "AppearancePrewarmQuad_Temp";
                _prewarmTempQuadGo.hideFlags = HideFlags.DontSave;
                _prewarmTempQuadGo.layer = isolatedPrewarmLayer;
                Collider col = _prewarmTempQuadGo.GetComponent<Collider>();
                if (col != null)
                {
                    if (Application.isPlaying) Destroy(col);
                    else DestroyImmediate(col);
                }
                _prewarmTempQuadGo.transform.position = new Vector3(0f, -500f, 1.0f);
                _prewarmTempQuadGo.transform.rotation = Quaternion.identity;
                _prewarmTempQuadGo.transform.localScale = new Vector3(0.5f, 0.5f, 1f);
                MeshRenderer quadMr = _prewarmTempQuadGo.GetComponent<MeshRenderer>();

                // Phase A1: Unique shader combos with MainCamera HDR/Shadows/Depth (1 tiny 16x16 quad/frame; LiliaMare CutoutOutline first!)
                for (int i = 0; i < primaryMats.Count; i++)
                {
                    if (_prewarmTempCamGo == null || _prewarmTempQuadGo == null || _prewarmTempRt == null)
                        yield break;
                    var entry = primaryMats[i];
                    if (entry.src != null)
                    {
                        quadMr.shadowCastingMode = entry.src.shadowCastingMode;
                        quadMr.receiveShadows = entry.src.receiveShadows;
                        quadMr.lightProbeUsage = entry.src.lightProbeUsage;
                        quadMr.reflectionProbeUsage = entry.src.reflectionProbeUsage;
                    }
                    quadMr.sharedMaterial = entry.mat;
                    warmupCam.Render();
                    warmedMats.Add(entry.mat);
                    if (!waitPerStep) GL.Flush();
                    yield return null;
                }

                // Phase A2: Same unique shader combos with LilSSRTBounceCameraRig config (no-HDR, no-shadows, no-depth)
                // so CutoutOutline & outfit shaders never recompile on the first BounceRig capture frame!
                warmupCam.targetTexture = _prewarmTempBounceRt;
                warmupCam.allowHDR = false;
                urpData.renderShadows = false;
                urpData.requiresDepthOption = CameraOverrideOption.Off;
                urpData.requiresColorOption = CameraOverrideOption.Off;
                for (int i = 0; i < primaryMats.Count; i++)
                {
                    if (_prewarmTempCamGo == null || _prewarmTempQuadGo == null || _prewarmTempBounceRt == null)
                        yield break;
                    var entry = primaryMats[i];
                    quadMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    quadMr.receiveShadows = false;
                    quadMr.sharedMaterial = entry.mat;
                    warmupCam.Render();
                    if (!waitPerStep) GL.Flush();
                    yield return null;
                }

                // Phase B: Warm 1 inactive outfit SkinnedMeshRenderer per frame (LiliaMare FIRST!) in real scene lighting
                // on isolated layer 31 into 16x16 no-MSAA RT (<0.3ms GPU/frame, zero visual flash, uploads VBOs/bones/textures
                // and warms skinned ShadowCaster + Depth + Outline passes without any RTX 50-series TDR burst!).
                _prewarmTempQuadGo.SetActive(false);
                warmupCam.targetTexture = _prewarmTempRt;
                warmupCam.allowHDR = useHdr;
                urpData.renderShadows = mainRenderShadows;
                urpData.requiresDepthOption = mainDepthOpt;
                urpData.requiresColorOption = mainColorOpt;

                for (int i = 0; i < outfitSmrs.Count; i++)
                {
                    if (_prewarmTempCamGo == null || _prewarmTempRt == null || _targetCharacterRoot == null)
                        yield break;
                    SkinnedMeshRenderer smr = outfitSmrs[i].smr;
                    if (smr == null || smr.gameObject == null || smr.gameObject.activeInHierarchy)
                        continue;

                    Vector3 charPos = _targetCharacterRoot.transform.position;
                    _prewarmTempCamGo.transform.position = charPos + new Vector3(0f, 0.95f, 1.85f);
                    _prewarmTempCamGo.transform.LookAt(charPos + new Vector3(0f, 0.85f, 0f));

                    GameObject go = smr.gameObject;
                    int origLayer = go.layer;
                    bool origActiveSelf = go.activeSelf;
                    try
                    {
                        go.layer = isolatedPrewarmLayer;
                        if (!origActiveSelf) go.SetActive(true);
                        warmupCam.Render();
                    }
                    finally
                    {
                        go.SetActive(origActiveSelf);
                        go.layer = origLayer;
                    }

                    Material[] smrMats = smr.sharedMaterials;
                    if (smrMats != null)
                    {
                        for (int m = 0; m < smrMats.Length; m++)
                            if (smrMats[m] != null) warmedMats.Add(smrMats[m]);
                    }
                    if (!waitPerStep) GL.Flush();
                    yield return null;
                }

                // Phase C: Pre-initialize 1 inactive outfit VRMSpringBone per frame (SpringBones_LiliaMare's 70 roots first!)
                for (int i = 0; i < outfitSprings.Count; i++)
                {
                    VRMSpringBone sp = outfitSprings[i];
                    if (sp == null) continue;
                    sp.Setup(force: false);
                    yield return null;
                }

                // Phase D: Warm remaining unwarmed materials (inactive hairstyles) 1 quad/frame at Y=-500
                _prewarmTempQuadGo.SetActive(true);
                _prewarmTempCamGo.transform.position = new Vector3(0f, -500f, 0f);
                _prewarmTempCamGo.transform.rotation = Quaternion.identity;
                for (int i = 0; i < secondaryMats.Count; i++)
                {
                    if (_prewarmTempCamGo == null || _prewarmTempQuadGo == null || _prewarmTempRt == null)
                        yield break;
                    var entry = secondaryMats[i];
                    if (warmedMats.Contains(entry.mat))
                        continue;
                    if (entry.src != null)
                    {
                        quadMr.shadowCastingMode = entry.src.shadowCastingMode;
                        quadMr.receiveShadows = entry.src.receiveShadows;
                        quadMr.lightProbeUsage = entry.src.lightProbeUsage;
                        quadMr.reflectionProbeUsage = entry.src.reflectionProbeUsage;
                    }
                    quadMr.sharedMaterial = entry.mat;
                    warmupCam.Render();
                    warmedMats.Add(entry.mat);
                    if (!waitPerStep) GL.Flush();
                    yield return null;
                }

                // Phase E: Progressive 1-variant/frame SVC warmup for Standalone builds & OpenXR VR stereo passes
                bool shouldWarmSvc = !Application.isEditor || XRSettings.isDeviceActive;
                if (shouldWarmSvc && appearanceShaderVariants != null && !appearanceShaderVariants.isWarmedUp)
                {
                    int safety = 0;
                    while (!appearanceShaderVariants.WarmUpProgressively(1) && safety < 256)
                    {
                        safety++;
                        yield return null;
                    }
                }

                _hasPrewarmedAssets = true;
            }
            finally
            {
                CleanupPrewarmTempObjects();
            }
        }

        private void StopAndCleanupPrewarmResources()
        {
            if (_prewarmCoroutine != null)
            {
                StopCoroutine(_prewarmCoroutine);
                _prewarmCoroutine = null;
            }
            CleanupPrewarmTempObjects();
        }

        private void CleanupPrewarmTempObjects()
        {
            if (_prewarmTempCamGo != null)
            {
                Camera c = _prewarmTempCamGo.GetComponent<Camera>();
                if (c != null) c.targetTexture = null;
            }
            if (_prewarmTempQuadGo != null)
            {
                if (Application.isPlaying) Destroy(_prewarmTempQuadGo);
                else DestroyImmediate(_prewarmTempQuadGo);
                _prewarmTempQuadGo = null;
            }
            if (_prewarmTempCamGo != null)
            {
                if (Application.isPlaying) Destroy(_prewarmTempCamGo);
                else DestroyImmediate(_prewarmTempCamGo);
                _prewarmTempCamGo = null;
            }
            if (_prewarmTempBounceRt != null)
            {
                if (RenderTexture.active == _prewarmTempBounceRt) RenderTexture.active = null;
                _prewarmTempBounceRt.Release();
                if (Application.isPlaying) Destroy(_prewarmTempBounceRt);
                else DestroyImmediate(_prewarmTempBounceRt);
                _prewarmTempBounceRt = null;
            }
            if (_prewarmTempRt != null)
            {
                if (RenderTexture.active == _prewarmTempRt) RenderTexture.active = null;
                _prewarmTempRt.Release();
                if (Application.isPlaying) Destroy(_prewarmTempRt);
                else DestroyImmediate(_prewarmTempRt);
                _prewarmTempRt = null;
            }
        }

        private void MapRendererToPartChips(Renderer r)
        {
            string n = r.gameObject.name;
            var defOutfit = _outfitPresetGroups[0].partBindings;
            var lunaOutfit = _outfitPresetGroups[1].partBindings;
            var nutsOutfit = _outfitPresetGroups[2].partBindings;
            var mhWitchOutfit = _outfitPresetGroups[3].partBindings;
            var liliaOutfit = _outfitPresetGroups[4].partBindings;

            if ((n.StartsWith("Lunabelle_", StringComparison.OrdinalIgnoreCase) ||
                 n.StartsWith("NutsBunny_", StringComparison.OrdinalIgnoreCase) ||
                 n.StartsWith("MhWitch_", StringComparison.OrdinalIgnoreCase) ||
                 n.StartsWith("LiliaMare_", StringComparison.OrdinalIgnoreCase)) &&
                r is SkinnedMeshRenderer fitSmr)
            {
                if (fitSmr.sharedMesh != null &&
                    (fitSmr.sharedMesh.GetBlendShapeIndex("Fit_Cow0") >= 0 ||
                     fitSmr.sharedMesh.GetBlendShapeIndex("Fit_Cow100") >= 0 ||
                     fitSmr.sharedMesh.GetBlendShapeIndex("Fit_PlusXL") >= 0))
                {
                    _outfitFitSmrs.Add(fitSmr);
                }
            }

            // --- Default Outfit Preset 0 + Persistent Character Traits ---
            if (string.Equals(n, "Milltina_cloth_panties", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(outfitPartChips, defOutfit, "inner", r.gameObject);
            }
            else if (string.Equals(n, "Milltina_cloth_socks", StringComparison.OrdinalIgnoreCase))
            {
                if (r is SkinnedMeshRenderer smr) _socksSmr = smr;
                AddTargetToChip(outfitPartChips, defOutfit, "socks", r.gameObject);
            }
            else if (string.Equals(n, "Milltina_cloth_shoes", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(outfitPartChips, defOutfit, "shoes", r.gameObject);
            }
            else if (string.Equals(n, "Milltina_cloth_tail_ribbon", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(outfitPartChips, defOutfit, "ribbon", r.gameObject);
            }
            else if (string.Equals(n, "Milltina_cloth_collar", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(n, "Milltina_cloth_neck_ribbon", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(outfitPartChips, defOutfit, "choker", r.gameObject);
            }
            else if (string.Equals(n, "Milltina_cloth_wrist_cuffs", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(outfitPartChips, defOutfit, "cuffs", r.gameObject);
            }
            else if (string.Equals(n, "Milltina_cloth_garterbelt", StringComparison.OrdinalIgnoreCase))
            {
                if (r is SkinnedMeshRenderer smr) _garterSmr = smr;
                AddTargetToChip(outfitPartChips, defOutfit, "belt", r.gameObject);
            }
            else if (string.Equals(n, "Milltina_cow_horns", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(outfitPartChips, defOutfit, "horn_small", r.gameObject, true);
            }
            else if (string.Equals(n, "Milltina_cow_horns_big", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(outfitPartChips, defOutfit, "horn_big", r.gameObject, false);
            }
            else if (string.Equals(n, "Milltina_cow_ears", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(outfitPartChips, defOutfit, "ear_cow", r.gameObject, true);
            }
            else if (string.Equals(n, "Milltina_cow_tail", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(outfitPartChips, defOutfit, "cowtail", r.gameObject, true);
            }
            else if (string.Equals(n, "Lunabelle_Neko_Ear", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(outfitPartChips, lunaOutfit, "ear_cat", r.gameObject, false);
            }
            else if (string.Equals(n, "Lunabelle_Neko_Tail", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(outfitPartChips, lunaOutfit, "cattail", r.gameObject, false);
            }
            // --- Outfit Preset 1: ルナベル (Lunabelle) ---
            else if (string.Equals(n, "Lunabelle_Bolero", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(outfitPartChips, lunaOutfit, "bolero", r.gameObject, true);
            }
            else if (string.Equals(n, "Lunabelle_Maid_Top", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(n, "Lunabelle_NameCard", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(outfitPartChips, lunaOutfit, "tops", r.gameObject, true);
            }
            else if (string.Equals(n, "Lunabelle_Apron_Top", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(n, "Lunabelle_Apron_Bottom", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(n, "Lunabelle_Apron_Bottom_Ribbon", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(outfitPartChips, lunaOutfit, "apron", r.gameObject, true);
            }
            else if (string.Equals(n, "Lunabelle_Skirt", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(outfitPartChips, lunaOutfit, "skirt", r.gameObject, true);
            }
            else if (string.Equals(n, "Lunabelle_Panty", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(outfitPartChips, lunaOutfit, "inner", r.gameObject, true);
            }
            else if (string.Equals(n, "Lunabelle_Stocking", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(outfitPartChips, lunaOutfit, "socks", r.gameObject, true);
            }
            else if (string.Equals(n, "Lunabelle_Heel", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(outfitPartChips, lunaOutfit, "shoes", r.gameObject, true);
            }
            else if (string.Equals(n, "Lunabelle_Waist_Ribbon", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(outfitPartChips, lunaOutfit, "ribbon", r.gameObject, true);
            }
            else if (string.Equals(n, "Lunabelle_Neck_Collar", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(outfitPartChips, lunaOutfit, "choker", r.gameObject, true);
            }
            else if (string.Equals(n, "Lunabelle_Sleeve_Belt", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(outfitPartChips, lunaOutfit, "cuffs", r.gameObject, true);
            }
            else if (string.Equals(n, "Lunabelle_Waist_Belt", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(n, "Lunabelle_Garter", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(outfitPartChips, lunaOutfit, "belt", r.gameObject, true);
            }
            else if (string.Equals(n, "Lunabelle_Hairband", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(n, "Lunabelle_Head_Ribbon", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(n, "Lunabelle_HairPin", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(outfitPartChips, lunaOutfit, "hairpin", r.gameObject, true);
            }
            else if (string.Equals(n, "Lunabelle_Glasses", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(outfitPartChips, lunaOutfit, "glasses", r.gameObject, false);
            }
            // --- Outfit Preset 2: ナッツバニー (Nuts Bunny) ---
            else if (string.Equals(n, "NutsBunny_Body", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(outfitPartChips, nutsOutfit, "tops", r.gameObject, true);
            }
            else if (string.Equals(n, "NutsBunny_Collar", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(outfitPartChips, nutsOutfit, "choker", r.gameObject, true);
            }
            else if (string.Equals(n, "NutsBunny_Tie_2", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(outfitPartChips, nutsOutfit, "ribbon", r.gameObject, true);
            }
            else if (string.Equals(n, "NutsBunny_Tie", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(outfitPartChips, nutsOutfit, "necktie", r.gameObject, false);
            }
            else if (string.Equals(n, "NutsBunny_Cuffs", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(outfitPartChips, nutsOutfit, "cuffs", r.gameObject, true);
            }
            else if (string.Equals(n, "NutsBunny_Heel", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(outfitPartChips, nutsOutfit, "shoes", r.gameObject, true);
            }
            else if (string.Equals(n, "NutsBunny_Ear", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(outfitPartChips, nutsOutfit, "bunny_ear", r.gameObject, true);
            }
            else if (string.Equals(n, "NutsBunny_Tail", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(outfitPartChips, nutsOutfit, "bunny_tail", r.gameObject, true);
            }
            // --- Outfit Preset 3: ウィッチ (MH_Witch) ---
            else if (string.Equals(n, "MhWitch_Bikini", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(outfitPartChips, mhWitchOutfit, "tops", r.gameObject, true);
            }
            else if (string.Equals(n, "MhWitch_Cloak", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(outfitPartChips, mhWitchOutfit, "cape", r.gameObject, true);
            }
            else if (string.Equals(n, "MhWitch_Hat", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(outfitPartChips, mhWitchOutfit, "hat", r.gameObject, true);
            }
            else if (string.Equals(n, "MhWitch_Choker", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(outfitPartChips, mhWitchOutfit, "choker", r.gameObject, true);
            }
            else if (string.Equals(n, "MhWitch_Strap", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(outfitPartChips, mhWitchOutfit, "cuffs", r.gameObject, true);
            }
            else if (string.Equals(n, "MhWitch_Band", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(outfitPartChips, mhWitchOutfit, "belt", r.gameObject, true);
            }
            else if (string.Equals(n, "MhWitch_Shoes", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(outfitPartChips, mhWitchOutfit, "shoes", r.gameObject, true);
            }
            // --- Outfit Preset 4: リリアマーレ (Lilia Mare) ---
            else if (string.Equals(n, "LiliaMare_Bikini_Top", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(outfitPartChips, liliaOutfit, "tops", r.gameObject, true);
            }
            else if (string.Equals(n, "LiliaMare_Bikini_Panty", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(outfitPartChips, liliaOutfit, "inner", r.gameObject, true);
            }
            else if (string.Equals(n, "LiliaMare_Robe", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(outfitPartChips, liliaOutfit, "bolero", r.gameObject, true);
            }
            else if (string.Equals(n, "LiliaMare_Shawl", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(outfitPartChips, liliaOutfit, "cape", r.gameObject, true);
            }
            else if (string.Equals(n, "LiliaMare_Hat", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(outfitPartChips, liliaOutfit, "hat", r.gameObject, true);
            }
            else if (string.Equals(n, "LiliaMare_Necklace1", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(n, "LiliaMare_Necklace2", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(outfitPartChips, liliaOutfit, "choker", r.gameObject, true);
            }
            else if (string.Equals(n, "LiliaMare_Arm_Frill", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(n, "LiliaMare_Arm_Ribbon_Strap", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(n, "LiliaMare_Arm_Rope", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(n, "LiliaMare_Bracelet1", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(n, "LiliaMare_Bracelet2", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(outfitPartChips, liliaOutfit, "cuffs", r.gameObject, true);
            }
            else if (string.Equals(n, "LiliaMare_Chain_Waist", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(n, "LiliaMare_Leg_L", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(n, "LiliaMare_Leg_R", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(outfitPartChips, liliaOutfit, "belt", r.gameObject, true);
            }
            else if (string.Equals(n, "LiliaMare_Shoes", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(outfitPartChips, liliaOutfit, "shoes", r.gameObject, true);
            }
            else if (string.Equals(n, "LiliaMare_Fox_Ear", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(outfitPartChips, liliaOutfit, "fox_ear", r.gameObject, false);
            }
            else if (string.Equals(n, "LiliaMare_Fox_Tail", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(n, "LiliaMare_Fox_Tail_Flower", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(n, "LiliaMare_Fox_Tail_Ribbon", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(outfitPartChips, liliaOutfit, "fox_tail", r.gameObject, false);
            }
            else if (string.Equals(n, "Milltina_hair_base", StringComparison.OrdinalIgnoreCase))
            {
                _hairPresetGroups[0].baseObjects.Add(r.gameObject);
            }
            else if (string.Equals(n, "Milltina_hair_front", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(hairPartChips, _hairPresetGroups[0].partBindings, "bangs", r.gameObject, true);
            }
            else if (string.Equals(n, "Milltina_hair_side", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(hairPartChips, _hairPresetGroups[0].partBindings, "side", r.gameObject, true);
            }
            else if (string.Equals(n, "Milltina_hair_front_side", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(hairPartChips, _hairPresetGroups[0].partBindings, "wisp", r.gameObject, true);
            }
            else if (string.Equals(n, "Milltina_hair_twintail", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(hairPartChips, _hairPresetGroups[0].partBindings, "tail", r.gameObject, true);
            }
            else if (string.Equals(n, "Milltina_cloth_hat", StringComparison.OrdinalIgnoreCase))
            {
                if (r is SkinnedMeshRenderer smr) _hatSmr = smr;
                // Maid headdress / hairpin belongs to Default Costume Preset 0 so it toggles independently of hairstyle
                AddTargetToChip(outfitPartChips, defOutfit, "hairpin", r.gameObject);
            }
            else if (string.Equals(n, "Milltina_cloth_hair_ribbon", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(hairPartChips, _hairPresetGroups[0].partBindings, "ornament", r.gameObject, true);
            }
            // --- Preset 1: ハーフツイン (Kiriha22) ---
            else if (string.Equals(n, "Kiriha22_hair_back", StringComparison.OrdinalIgnoreCase))
            {
                _hairPresetGroups[1].baseObjects.Add(r.gameObject);
            }
            else if (string.Equals(n, "Kiriha22_hair_front", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(hairPartChips, _hairPresetGroups[1].partBindings, "bangs", r.gameObject, true);
            }
            else if (string.Equals(n, "Kiriha22_hair_side", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(hairPartChips, _hairPresetGroups[1].partBindings, "side", r.gameObject, true);
            }
            else if (string.Equals(n, "Kiriha22_hair_wisp", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(hairPartChips, _hairPresetGroups[1].partBindings, "wisp", r.gameObject, true);
            }
            else if (string.Equals(n, "Kiriha22_hair_tail_main", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(n, "Kiriha22_hair_tail_sub", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(hairPartChips, _hairPresetGroups[1].partBindings, "tail", r.gameObject, true);
            }
            else if (string.Equals(n, "Kiriha22_hair_ribbon", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(hairPartChips, _hairPresetGroups[1].partBindings, "ornament", r.gameObject, true);
            }
            // --- Preset 2: シルキーロング (Kiriha25) ---
            else if (string.Equals(n, "Kiriha25_hair_back", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(n, "Kiriha25_hair_back_option", StringComparison.OrdinalIgnoreCase))
            {
                _hairPresetGroups[2].baseObjects.Add(r.gameObject);
            }
            else if (string.Equals(n, "Kiriha25_hair_front", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(hairPartChips, _hairPresetGroups[2].partBindings, "bangs", r.gameObject, true);
            }
            else if (string.Equals(n, "Kiriha25_hair_side", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(hairPartChips, _hairPresetGroups[2].partBindings, "side", r.gameObject, true);
            }
            else if (string.Equals(n, "Kiriha25_hair_wisp", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(hairPartChips, _hairPresetGroups[2].partBindings, "wisp", r.gameObject, true);
            }
            else if (string.Equals(n, "Kiriha25_hair_ahoge", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(hairPartChips, _hairPresetGroups[2].partBindings, "ahoge", r.gameObject, true);
            }
            // --- Preset 3: ポニーテール (Kiriha27) ---
            else if (string.Equals(n, "Kiriha27_hair_base", StringComparison.OrdinalIgnoreCase))
            {
                _hairPresetGroups[3].baseObjects.Add(r.gameObject);
            }
            else if (string.Equals(n, "Kiriha27_hair_front", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(hairPartChips, _hairPresetGroups[3].partBindings, "bangs", r.gameObject, true);
            }
            else if (string.Equals(n, "Kiriha27_hair_side", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(hairPartChips, _hairPresetGroups[3].partBindings, "side", r.gameObject, true);
            }
            else if (string.Equals(n, "Kiriha27_hair_wisp", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(hairPartChips, _hairPresetGroups[3].partBindings, "wisp", r.gameObject, true);
            }
            else if (string.Equals(n, "Kiriha27_hair_ahoge", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(hairPartChips, _hairPresetGroups[3].partBindings, "ahoge", r.gameObject, true);
            }
            else if (string.Equals(n, "Kiriha27_hair_tail", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(n, "Kiriha27_hair_tail_core", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(hairPartChips, _hairPresetGroups[3].partBindings, "tail", r.gameObject, true);
            }
            // --- Preset 4: お団子ポニー (Odango) — fine-grained 7-part control (前髪 / サイド髪 / 後れ毛 / 後ろ髪 / お団子 / テール / アホ毛) ---
            else if (string.Equals(n, "Odango_hair_base", StringComparison.OrdinalIgnoreCase))
            {
                _hairPresetGroups[4].baseObjects.Add(r.gameObject);
            }
            else if (string.Equals(n, "Odango_hair_back", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(hairPartChips, _hairPresetGroups[4].partBindings, "back_hair", r.gameObject, true);
            }
            else if (string.Equals(n, "Odango_hair_front", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(hairPartChips, _hairPresetGroups[4].partBindings, "bangs", r.gameObject, true);
            }
            else if (string.Equals(n, "Odango_hair_side", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(hairPartChips, _hairPresetGroups[4].partBindings, "side", r.gameObject, true);
            }
            else if (string.Equals(n, "Odango_hair_wisp", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(hairPartChips, _hairPresetGroups[4].partBindings, "wisp", r.gameObject, true);
            }
            else if (string.Equals(n, "Odango_hair_bun", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(hairPartChips, _hairPresetGroups[4].partBindings, "bun", r.gameObject, true);
            }
            else if (string.Equals(n, "Odango_hair_tail", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(hairPartChips, _hairPresetGroups[4].partBindings, "tail", r.gameObject, true);
            }
            // --- Preset 5: クラゲロング (Kurage) ---
            else if (string.Equals(n, "Kurage_hair_back", StringComparison.OrdinalIgnoreCase))
            {
                _hairPresetGroups[5].baseObjects.Add(r.gameObject);
            }
            else if (string.Equals(n, "Kurage_hair_front", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(hairPartChips, _hairPresetGroups[5].partBindings, "bangs", r.gameObject, true);
            }
            else if (string.Equals(n, "Kurage_hair_side", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(hairPartChips, _hairPresetGroups[5].partBindings, "side", r.gameObject, true);
            }
            else if (string.Equals(n, "Kurage_hair_wisp", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(hairPartChips, _hairPresetGroups[5].partBindings, "wisp", r.gameObject, true);
            }
            else if (string.Equals(n, "Kurage_hair_ear", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(hairPartChips, _hairPresetGroups[5].partBindings, "hair_ear", r.gameObject, true);
            }
            // --- Preset 6: くせ毛ボブ (Kusekke) ---
            else if (string.Equals(n, "Kusekke_hair_back", StringComparison.OrdinalIgnoreCase))
            {
                _hairPresetGroups[6].baseObjects.Add(r.gameObject);
            }
            else if (string.Equals(n, "Kusekke_hair_front", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(hairPartChips, _hairPresetGroups[6].partBindings, "bangs", r.gameObject, true);
            }
            else if (string.Equals(n, "Kusekke_hair_side", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(hairPartChips, _hairPresetGroups[6].partBindings, "side", r.gameObject, true);
            }
            else if (string.Equals(n, "Kusekke_earrings", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(hairPartChips, _hairPresetGroups[6].partBindings, "ornament", r.gameObject, true);
            }
            // --- Preset 7: さらさらショート (Sarasara) ---
            else if (string.Equals(n, "Sarasara_hair_base", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(n, "Sarasara_hair_back", StringComparison.OrdinalIgnoreCase))
            {
                _hairPresetGroups[7].baseObjects.Add(r.gameObject);
            }
            else if (string.Equals(n, "Sarasara_hair_front", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(hairPartChips, _hairPresetGroups[7].partBindings, "bangs", r.gameObject, true);
            }
            else if (string.Equals(n, "Sarasara_hair_side", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(hairPartChips, _hairPresetGroups[7].partBindings, "side", r.gameObject, true);
            }
            else if (string.Equals(n, "Sarasara_hair_ear", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(hairPartChips, _hairPresetGroups[7].partBindings, "hair_ear", r.gameObject, true);
            }
            else if (string.Equals(n, "Sarasara_ear_akuse", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(hairPartChips, _hairPresetGroups[7].partBindings, "ornament", r.gameObject, true);
            }
            else if (string.Equals(n, "Sarasara_hairpin", StringComparison.OrdinalIgnoreCase))
            {
                AddTargetToChip(hairPartChips, _hairPresetGroups[7].partBindings, "hair_hairpin", r.gameObject, true);
            }
        }

        private static void AddTargetToChip(PartChipRefs[] chips, PartTargetGroup[] groups, string partId, GameObject go, bool? explicitDefault = null)
        {
            if (chips == null || groups == null) return;
            for (int i = 0; i < chips.Length && i < groups.Length; i++)
            {
                if (string.Equals(chips[i].partId, partId, StringComparison.OrdinalIgnoreCase))
                {
                    groups[i].targetObjects.Add(go);
                    groups[i].targetDefaultActive.Add(go != null && go.activeSelf);
                    if (explicitDefault.HasValue)
                    {
                        groups[i].hasExplicitDefault = true;
                        groups[i].explicitDefaultActive = explicitDefault.Value;
                    }
                    break;
                }
            }
        }

        private void RegisterVirtualOutfitPart(string partId, bool defaultActive)
        {
            if (outfitPartChips == null || _outfitPartBindings == null) return;
            for (int i = 0; i < outfitPartChips.Length && i < _outfitPartBindings.Length; i++)
            {
                if (string.Equals(outfitPartChips[i].partId, partId, StringComparison.OrdinalIgnoreCase))
                {
                    _outfitPartBindings[i].isVirtualBlendShapePart = true;
                    _outfitPartBindings[i].hasExplicitDefault = true;
                    _outfitPartBindings[i].explicitDefaultActive = defaultActive;
                    break;
                }
            }
        }

        private void RegisterVirtualHairPart(int presetIndex, string partId, bool defaultActive)
        {
            if (hairPartChips == null || _hairPresetGroups == null || presetIndex < 0 || presetIndex >= _hairPresetGroups.Length)
                return;
            var bindings = _hairPresetGroups[presetIndex].partBindings;
            if (bindings == null) return;
            for (int i = 0; i < hairPartChips.Length && i < bindings.Length; i++)
            {
                if (string.Equals(hairPartChips[i].partId, partId, StringComparison.OrdinalIgnoreCase))
                {
                    bindings[i].isVirtualBlendShapePart = true;
                    bindings[i].hasExplicitDefault = true;
                    bindings[i].explicitDefaultActive = defaultActive;
                    break;
                }
            }
        }

        private static void FinalizePartBindingDefaults(PartTargetGroup[] groups)
        {
            if (groups == null) return;
            for (int i = 0; i < groups.Length; i++)
            {
                PartTargetGroup g = groups[i];
                if (!g.HasTargets) continue;
                bool defActive;
                if (g.hasExplicitDefault)
                {
                    defActive = g.explicitDefaultActive;
                }
                else
                {
                    defActive = false;
                    for (int k = 0; k < g.targetObjects.Count; k++)
                    {
                        if (g.targetObjects[k] != null && g.targetObjects[k].activeSelf)
                        {
                            defActive = true;
                            break;
                        }
                    }
                }
                g.defaultActive = defActive;
                g.currentActive = defActive;
            }
        }

        private void SyncActiveBodyVariantFromCharacter()
        {
            if (_softBody == null) return;
            for (int i = 0; i < VariantOrder.Length; i++)
            {
                if (_softBody.bodyShape == VariantOrder[i])
                {
                    ActiveBodyVariantIndex = i;
                    return;
                }
            }
        }

        public void SelectOutfitPreset(int slotIndex)
        {
            if (outfitPresetSlots == null || slotIndex < 0 || slotIndex >= outfitPresetSlots.Length) return;
            if (!outfitPresetSlots[slotIndex].isPopulated) return;

            bool switchingPreset = ActiveOutfitPresetIndex != slotIndex;
            ActiveOutfitPresetIndex = slotIndex;

            if (_targetCharacterRoot != null)
            {
                ApplyActiveOutfitPresetState(resetPartsToDefault: true, resetSprings: true, preservePersistentTraits: true);
            }
            else if (_outfitPresetGroups != null && slotIndex < _outfitPresetGroups.Length && _outfitPresetGroups[slotIndex] != null)
            {
                _outfitPartBindings = _outfitPresetGroups[slotIndex].partBindings;
            }

            RefreshPresetGridVisuals(outfitPresetSlots, ActiveOutfitPresetIndex);
            RefreshPartChipVisuals(outfitPartChips, _outfitPartBindings, outfitChipRow1, outfitChipRow2, outfitChipRow3, outfitChipRow4);
            if (switchingPreset)
                OnOutfitPresetChanged?.Invoke(ActiveOutfitPresetIndex);
        }

        private void ApplyActiveOutfitPresetState(bool resetPartsToDefault, bool resetSprings, bool preservePersistentTraits)
        {
            if (_outfitPresetGroups == null || _outfitPresetGroups.Length == 0)
                return;

            int activeIdx = Mathf.Clamp(ActiveOutfitPresetIndex, 0, _outfitPresetGroups.Length - 1);
            OutfitPresetRuntimeGroup activeGrp = _outfitPresetGroups[activeIdx];
            _outfitPartBindings = activeGrp.partBindings;

            if (resetPartsToDefault && _outfitPartBindings != null)
            {
                for (int i = 0; i < _outfitPartBindings.Length; i++)
                {
                    PartTargetGroup g = _outfitPartBindings[i];
                    if (!g.HasTargets) continue;
                    if (preservePersistentTraits && IsPersistentTraitPartId(g.partId))
                        continue;
                    g.currentActive = g.defaultActive;
                    if (_topsForcedOffByScene && !OutfitAllowsTopsInKneelB(activeIdx) &&
                        string.Equals(g.partId, "tops", StringComparison.OrdinalIgnoreCase))
                    {
                        EnsureSavedTopsLockArray();
                        _savedTopsActiveBeforeSceneLock[activeIdx] = g.defaultActive;
                        g.currentActive = false;
                    }
                }
            }
            else if (_topsForcedOffByScene && !OutfitAllowsTopsInKneelB(activeIdx) && _outfitPartBindings != null)
            {
                for (int i = 0; i < _outfitPartBindings.Length; i++)
                {
                    PartTargetGroup g = _outfitPartBindings[i];
                    if (g != null && g.HasTargets && string.Equals(g.partId, "tops", StringComparison.OrdinalIgnoreCase))
                        g.currentActive = false;
                }
            }

            // Restore default ear & cow tail whenever leaving an outfit whose exclusive ear/tail (e.g. Lunabelle Cat Ear/Tail)
            // had replaced the persistent default ear/tail, so switching outfits never leaves Milltina with zero ears!
            if (_outfitPartBindings != null)
            {
                bool anyEarActive = false;
                for (int i = 0; i < _outfitPartBindings.Length; i++)
                {
                    PartTargetGroup g = _outfitPartBindings[i];
                    if (g != null && g.HasTargets && IsEarExclusivePartId(g.partId) && g.currentActive)
                    {
                        anyEarActive = true;
                        break;
                    }
                }
                if (!anyEarActive)
                {
                    string fallbackEar = !string.IsNullOrEmpty(_lastDefaultEarPartId) ? _lastDefaultEarPartId : "ear_cow";
                    for (int i = 0; i < _outfitPartBindings.Length; i++)
                    {
                        PartTargetGroup g = _outfitPartBindings[i];
                        if (g != null && g.HasTargets && string.Equals(g.partId, fallbackEar, StringComparison.OrdinalIgnoreCase))
                        {
                            g.currentActive = true;
                            break;
                        }
                    }
                }
                if (activeIdx != 1 && activeIdx != 4 && _cowTailSuppressedByCatTail)
                {
                    for (int i = 0; i < _outfitPartBindings.Length; i++)
                    {
                        PartTargetGroup g = _outfitPartBindings[i];
                        if (g != null && g.HasTargets && string.Equals(g.partId, "cowtail", StringComparison.OrdinalIgnoreCase))
                        {
                            g.currentActive = true;
                            break;
                        }
                    }
                    _cowTailSuppressedByCatTail = false;
                }
                else if ((activeIdx == 1 && !IsOutfitPartEnabledById("cattail") && _cowTailSuppressedByCatTail) ||
                         (activeIdx == 4 && !IsOutfitPartEnabledById("fox_tail") && _cowTailSuppressedByCatTail))
                {
                    for (int i = 0; i < _outfitPartBindings.Length; i++)
                    {
                        PartTargetGroup g = _outfitPartBindings[i];
                        if (g != null && g.HasTargets && string.Equals(g.partId, "cowtail", StringComparison.OrdinalIgnoreCase))
                        {
                            g.currentActive = true;
                            break;
                        }
                    }
                    _cowTailSuppressedByCatTail = false;
                }
            }

            // 1) Deactivate all non-persistent outfit meshes & SpringBone containers belonging to inactive outfit presets
            for (int p = 0; p < _outfitPresetGroups.Length; p++)
            {
                if (p == activeIdx) continue;
                OutfitPresetRuntimeGroup grp = _outfitPresetGroups[p];
                if (grp == null) continue;

                if (grp.partBindings != null)
                {
                    for (int i = 0; i < grp.partBindings.Length; i++)
                    {
                        PartTargetGroup g = grp.partBindings[i];
                        if (g == null || IsPersistentTraitPartId(g.partId)) continue;
                        var objs = g.targetObjects;
                        for (int k = 0; k < objs.Count; k++)
                            if (objs[k] != null) objs[k].SetActive(false);
                    }
                }

                if (grp.springContainer != null)
                    grp.springContainer.SetActive(false);
                for (int s = 0; s < grp.directSprings.Count; s++)
                    if (grp.directSprings[s] != null) grp.directSprings[s].enabled = false;
            }

            // 2) Activate selected outfit preset's parts (and shared persistent traits) + SpringBone container
            if (_outfitPartBindings != null)
            {
                for (int i = 0; i < _outfitPartBindings.Length; i++)
                {
                    PartTargetGroup g = _outfitPartBindings[i];
                    if (g != null && g.HasTargets)
                        SetPartGroupActiveInternal(g, g.currentActive);
                }
            }

            if (activeGrp.springContainer != null)
                activeGrp.springContainer.SetActive(true);
            for (int s = 0; s < activeGrp.directSprings.Count; s++)
                if (activeGrp.directSprings[s] != null) activeGrp.directSprings[s].enabled = true;

            SyncCatTraitSprings();
            SyncNutsBunnyTailAndSprings();

            if (resetSprings)
            {
                if (_springDriver != null)
                {
                    _springDriver.ResetHairSpringSnapshots();
                }
                else if (_springBones != null)
                {
                    for (int i = 0; i < _springBones.Length; i++)
                    {
                        VRMSpringBone sp = _springBones[i];
                        if (sp == null || !sp.isActiveAndEnabled) continue;
                        sp.Setup(force: false);
                        sp.ExternalForce = Vector3.zero;
                        sp.ReinitializeRotation();
                    }
                }
            }

            SyncCoupledPartBlendShapes();
        }

        private void SyncCatTraitSprings()
        {
            bool isLunabelle = ActiveOutfitPresetIndex == 1;
            bool catEarOn = isLunabelle && IsOutfitPartEnabledById("ear_cat");
            bool catTailOn = isLunabelle && IsOutfitPartEnabledById("cattail");
            if (_catEarSpring != null && _catEarSpring.enabled != catEarOn)
            {
                _catEarSpring.enabled = catEarOn;
                if (catEarOn) { _catEarSpring.Setup(force: false); _catEarSpring.ReinitializeRotation(); }
            }
            if (_catTailSpring != null && _catTailSpring.enabled != catTailOn)
            {
                _catTailSpring.enabled = catTailOn;
                if (catTailOn) { _catTailSpring.Setup(force: false); _catTailSpring.ReinitializeRotation(); }
            }

            bool isLilia = ActiveOutfitPresetIndex == 4;
            bool foxEarOn = isLilia && IsOutfitPartEnabledById("fox_ear");
            bool foxTailOn = isLilia && IsOutfitPartEnabledById("fox_tail");
            if (_liliaFoxEarSpring != null && _liliaFoxEarSpring.enabled != foxEarOn)
            {
                _liliaFoxEarSpring.enabled = foxEarOn;
                if (foxEarOn) { _liliaFoxEarSpring.Setup(force: false); _liliaFoxEarSpring.ReinitializeRotation(); }
            }
            if (_liliaFoxTailSpring != null && _liliaFoxTailSpring.enabled != foxTailOn)
            {
                _liliaFoxTailSpring.enabled = foxTailOn;
                if (foxTailOn) { _liliaFoxTailSpring.Setup(force: false); _liliaFoxTailSpring.ReinitializeRotation(); }
            }
        }

        /// <summary>
        /// When Outfit Preset 2 (ナッツバニー) has its own fluffy bunny tail active, suppress overlapping
        /// Cow/Cat tail meshes (without overwriting the user's persistent trait state) and gate NutsBunny springs.
        /// </summary>
        private void SyncNutsBunnyTailAndSprings()
        {
            bool isNuts = ActiveOutfitPresetIndex == 2;
            bool bunnyEarOn = isNuts && IsOutfitPartEnabledById("bunny_ear");
            bool bunnyTailOn = isNuts && IsOutfitPartEnabledById("bunny_tail");

            if (_outfitPartBindings != null)
            {
                for (int i = 0; i < _outfitPartBindings.Length; i++)
                {
                    PartTargetGroup g = _outfitPartBindings[i];
                    if (g == null || !g.HasTargets || !IsTailExclusivePartId(g.partId)) continue;
                    bool showTail = g.currentActive && !bunnyTailOn;
                    for (int k = 0; k < g.targetObjects.Count; k++)
                        if (g.targetObjects[k] != null) g.targetObjects[k].SetActive(showTail);
                }
            }

            if (_catTailSpring != null)
            {
                bool enableCatTail = IsOutfitPartEnabledById("cattail") && !bunnyTailOn;
                if (_catTailSpring.enabled != enableCatTail)
                {
                    _catTailSpring.enabled = enableCatTail;
                    if (enableCatTail) { _catTailSpring.Setup(force: false); _catTailSpring.ReinitializeRotation(); }
                }
            }

            if (_nutsBunnyEarSpring != null && _nutsBunnyEarSpring.enabled != bunnyEarOn)
            {
                _nutsBunnyEarSpring.enabled = bunnyEarOn;
                if (bunnyEarOn) { _nutsBunnyEarSpring.Setup(force: false); _nutsBunnyEarSpring.ReinitializeRotation(); }
            }
            if (_nutsBunnyTailSpring != null && _nutsBunnyTailSpring.enabled != bunnyTailOn)
            {
                _nutsBunnyTailSpring.enabled = bunnyTailOn;
                if (bunnyTailOn) { _nutsBunnyTailSpring.Setup(force: false); _nutsBunnyTailSpring.ReinitializeRotation(); }
            }
        }

        public void SelectHairPreset(int slotIndex)
        {
            if (hairPresetSlots == null || slotIndex < 0 || slotIndex >= hairPresetSlots.Length) return;
            if (!hairPresetSlots[slotIndex].isPopulated) return;

            bool changed = ActiveHairPresetIndex != slotIndex;
            ActiveHairPresetIndex = slotIndex;

            if (_targetCharacterRoot != null)
            {
                ApplyActiveHairPresetState(resetPartsToDefault: true, resetSprings: true);
            }
            else if (_hairPresetGroups != null && slotIndex < _hairPresetGroups.Length && _hairPresetGroups[slotIndex] != null)
            {
                _hairPartBindings = _hairPresetGroups[slotIndex].partBindings;
            }

            RefreshPresetGridVisuals(hairPresetSlots, ActiveHairPresetIndex);
            RefreshPartChipVisuals(hairPartChips, _hairPartBindings, hairChipRow1, hairChipRow2);
            RefreshPartChipVisuals(outfitPartChips, _outfitPartBindings, outfitChipRow1, outfitChipRow2, outfitChipRow3, outfitChipRow4);
            if (changed)
                OnHairPresetChanged?.Invoke(ActiveHairPresetIndex);
        }

        private void ApplyActiveHairPresetState(bool resetPartsToDefault, bool resetSprings)
        {
            if (_hairPresetGroups == null || _hairPresetGroups.Length == 0)
                return;

            int activeIdx = Mathf.Clamp(ActiveHairPresetIndex, 0, _hairPresetGroups.Length - 1);
            HairPresetRuntimeGroup activeGrp = _hairPresetGroups[activeIdx];
            _hairPartBindings = activeGrp.partBindings;

            if (resetPartsToDefault && _hairPartBindings != null)
            {
                for (int i = 0; i < _hairPartBindings.Length; i++)
                {
                    if (_hairPartBindings[i].HasTargets)
                        _hairPartBindings[i].currentActive = _hairPartBindings[i].defaultActive;
                }
            }

            // 1) Deactivate all inactive hairstyle presets first (meshes + SpringBone containers)
            for (int p = 0; p < _hairPresetGroups.Length; p++)
            {
                if (p == activeIdx) continue;
                HairPresetRuntimeGroup grp = _hairPresetGroups[p];
                if (grp == null) continue;

                for (int b = 0; b < grp.baseObjects.Count; b++)
                    if (grp.baseObjects[b] != null) grp.baseObjects[b].SetActive(false);

                if (grp.partBindings != null)
                {
                    for (int i = 0; i < grp.partBindings.Length; i++)
                    {
                        var objs = grp.partBindings[i].targetObjects;
                        for (int k = 0; k < objs.Count; k++)
                            if (objs[k] != null) objs[k].SetActive(false);
                    }
                }

                if (grp.springContainer != null)
                    grp.springContainer.SetActive(false);
                for (int s = 0; s < grp.directSprings.Count; s++)
                    if (grp.directSprings[s] != null) grp.directSprings[s].enabled = false;
            }

            // 2) Activate the selected hairstyle preset (base scalp/back meshes + part toggles + SpringBones)
            for (int b = 0; b < activeGrp.baseObjects.Count; b++)
                if (activeGrp.baseObjects[b] != null) activeGrp.baseObjects[b].SetActive(true);

            if (_hairPartBindings != null)
            {
                for (int i = 0; i < _hairPartBindings.Length; i++)
                {
                    PartTargetGroup g = _hairPartBindings[i];
                    if (g.HasTargets)
                        SetPartGroupActiveInternal(g, g.currentActive);
                }
            }

            if (activeGrp.springContainer != null)
                activeGrp.springContainer.SetActive(true);
            for (int s = 0; s < activeGrp.directSprings.Count; s++)
                if (activeGrp.directSprings[s] != null) activeGrp.directSprings[s].enabled = true;

            if (resetSprings)
            {
                if (_springDriver != null)
                {
                    _springDriver.ResetHairSpringSnapshots();
                }
                else if (_springBones != null)
                {
                    for (int i = 0; i < _springBones.Length; i++)
                    {
                        VRMSpringBone sp = _springBones[i];
                        if (sp == null || !sp.isActiveAndEnabled) continue;
                        sp.Setup(force: false);
                        sp.ExternalForce = Vector3.zero;
                        sp.ReinitializeRotation();
                    }
                }
            }

            // When a hairstyle provides its own animal ears (e.g. クラゲロング / さらさらショート) and they are active,
            // automatically force Milltina's Outfit ear to 人耳 (ear_human) so cow/elf ears never double-stack!
            if (IsHairPartEnabledById("hair_ear"))
                ForceOutfitEarToHumanInternal();

            SyncCoupledPartBlendShapes();
        }

        public bool IsOutfitPartAvailable(int index) =>
            _outfitPartBindings != null && index >= 0 && index < _outfitPartBindings.Length && _outfitPartBindings[index].HasTargets;

        public bool IsOutfitPartEnabled(int index) =>
            IsOutfitPartAvailable(index) && _outfitPartBindings[index].currentActive;

        public bool IsOutfitPartEnabledById(string partId)
        {
            if (_outfitPartBindings == null) return false;
            for (int i = 0; i < _outfitPartBindings.Length; i++)
            {
                if (string.Equals(_outfitPartBindings[i].partId, partId, StringComparison.OrdinalIgnoreCase))
                    return _outfitPartBindings[i].HasTargets && _outfitPartBindings[i].currentActive;
            }
            return false;
        }

        public bool IsOutfitPartAvailableById(string partId)
        {
            if (_outfitPartBindings == null) return false;
            for (int i = 0; i < _outfitPartBindings.Length; i++)
            {
                if (string.Equals(_outfitPartBindings[i].partId, partId, StringComparison.OrdinalIgnoreCase))
                    return _outfitPartBindings[i].HasTargets;
            }
            return false;
        }

        private static bool IsDefaultEarPartId(string partId) =>
            string.Equals(partId, "ear_human", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(partId, "ear_cow", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(partId, "ear_elf", StringComparison.OrdinalIgnoreCase);

        private static bool IsEarExclusivePartId(string partId) =>
            IsDefaultEarPartId(partId) ||
            string.Equals(partId, "ear_cat", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(partId, "fox_ear", StringComparison.OrdinalIgnoreCase);

        private static bool IsHornExclusivePartId(string partId) =>
            string.Equals(partId, "horn_small", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(partId, "horn_big", StringComparison.OrdinalIgnoreCase);

        private static bool IsTailExclusivePartId(string partId) =>
            string.Equals(partId, "cowtail", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(partId, "cattail", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(partId, "fox_tail", StringComparison.OrdinalIgnoreCase);

        // Strictly ONLY Milltina's default ears / horns / cow tail persist across outfits.
        // Outfit-specific ears & tails (e.g. Lunabelle Cat Ear/Tail, Nuts Bunny Ear/Tail) are selectable ONLY on their own outfit!
        private static bool IsPersistentTraitPartId(string partId) =>
            IsDefaultEarPartId(partId) ||
            IsHornExclusivePartId(partId) ||
            string.Equals(partId, "cowtail", StringComparison.OrdinalIgnoreCase);

        public bool ToggleOutfitPartById(string partId)
        {
            if (_outfitPartBindings == null) return false;
            for (int i = 0; i < _outfitPartBindings.Length; i++)
            {
                if (string.Equals(_outfitPartBindings[i].partId, partId, StringComparison.OrdinalIgnoreCase))
                    return ToggleOutfitPart(i);
            }
            return false;
        }

        /// <summary>
        /// Outfits whose "tops" remain selectable during 膝立ち B (Scene_Kneel_NSeries),
        /// applying their 3-variant breast-exposure BlendShapes instead of forcing the top OFF:
        ///   - Preset 2 (ナッツバニー / Nuts Bunny): chest folds downward (KneelB_Mekuri_*)
        ///   - Preset 3 (ウィッチ / MH_Witch): bikini top shifts outward (KneelB_Shift_*)
        /// </summary>
        public static bool OutfitAllowsTopsInKneelB(int presetIndex)
        {
            return presetIndex == 2 || presetIndex == 3;
        }

        public bool IsOutfitPartLockedDisabled(string partId)
        {
            return _topsForcedOffByScene &&
                   !OutfitAllowsTopsInKneelB(ActiveOutfitPresetIndex) &&
                   string.Equals(partId, "tops", StringComparison.OrdinalIgnoreCase);
        }

        private void EnsureSavedTopsLockArray()
        {
            int len = (_outfitPresetGroups != null && _outfitPresetGroups.Length > 0) ? _outfitPresetGroups.Length : 8;
            if (_savedTopsActiveBeforeSceneLock == null || _savedTopsActiveBeforeSceneLock.Length != len)
            {
                _savedTopsActiveBeforeSceneLock = new bool[len];
                for (int i = 0; i < len; i++) _savedTopsActiveBeforeSceneLock[i] = true;
            }
        }

        /// <summary>
        /// Forces the "tops" outfit part OFF and locks its UI chip unselectable for restricted outfits
        /// (e.g., during 膝立ち B / Scene_Kneel_NSeries), while allowing Nuts Bunny (Preset 2) and MH_Witch (Preset 3)
        /// to remain selectable with their Kneel B mekuri/shift BlendShapes, and restoring prior user preferences
        /// cleanly when leaving the restricted scene.
        /// </summary>
        public void SetSceneTopsForcedOff(bool forcedOff)
        {
            bool prev = _topsForcedOffByScene;
            _topsForcedOffByScene = forcedOff;

            if (_outfitPresetGroups != null && _outfitPresetGroups.Length > 0)
            {
                EnsureSavedTopsLockArray();
                int activeIdx = Mathf.Clamp(ActiveOutfitPresetIndex, 0, _outfitPresetGroups.Length - 1);

                if (forcedOff)
                {
                    for (int p = 0; p < _outfitPresetGroups.Length; p++)
                    {
                        if (OutfitAllowsTopsInKneelB(p)) continue;
                        var grp = _outfitPresetGroups[p];
                        if (grp == null || grp.partBindings == null) continue;
                        for (int i = 0; i < grp.partBindings.Length; i++)
                        {
                            PartTargetGroup g = grp.partBindings[i];
                            if (g == null || !g.HasTargets || !string.Equals(g.partId, "tops", StringComparison.OrdinalIgnoreCase))
                                continue;
                            if (!prev)
                                _savedTopsActiveBeforeSceneLock[p] = g.currentActive;
                            if (p == activeIdx)
                                SetPartGroupActiveInternal(g, false);
                            else
                                g.currentActive = false;
                        }
                    }
                }
                else if (prev)
                {
                    for (int p = 0; p < _outfitPresetGroups.Length; p++)
                    {
                        if (OutfitAllowsTopsInKneelB(p)) continue;
                        var grp = _outfitPresetGroups[p];
                        if (grp == null || grp.partBindings == null) continue;
                        for (int i = 0; i < grp.partBindings.Length; i++)
                        {
                            PartTargetGroup g = grp.partBindings[i];
                            if (g == null || !g.HasTargets || !string.Equals(g.partId, "tops", StringComparison.OrdinalIgnoreCase))
                                continue;
                            bool restored = _savedTopsActiveBeforeSceneLock[p];
                            if (p == activeIdx)
                                SetPartGroupActiveInternal(g, restored);
                            else
                                g.currentActive = restored;
                        }
                    }
                }
            }

            if (_targetCharacterRoot != null)
            {
                SyncCoupledPartBlendShapes();
            }
            RefreshPartChipVisuals(outfitPartChips, _outfitPartBindings, outfitChipRow1, outfitChipRow2, outfitChipRow3, outfitChipRow4);
        }

        public bool ToggleOutfitPart(int index)
        {
            if (!IsOutfitPartAvailable(index)) return false;
            PartTargetGroup g = _outfitPartBindings[index];
            string pid = g.partId;
            if (IsOutfitPartLockedDisabled(pid)) return false;

            if (IsEarExclusivePartId(pid))
            {
                // Radio-select among default ears (and 猫耳 on Lunabelle); keep one ear style active
                if (IsDefaultEarPartId(pid))
                    _lastDefaultEarPartId = pid;
                if (!g.currentActive)
                {
                    for (int i = 0; i < _outfitPartBindings.Length; i++)
                    {
                        PartTargetGroup other = _outfitPartBindings[i];
                        if (other != g && other.HasTargets && IsEarExclusivePartId(other.partId))
                            SetPartGroupActiveInternal(other, false);
                    }
                    SetPartGroupActiveInternal(g, true);
                }
                // If user switches Outfit ears to 牛耳/エルフ耳/猫耳 while hairstyle ears are active, disable hairstyle ears (and ear earrings on Sarasara) to prevent 4 ears
                if (!string.Equals(pid, "ear_human", StringComparison.OrdinalIgnoreCase) && IsHairPartEnabledById("hair_ear"))
                {
                    SetHairPartByIdInternal("hair_ear", false);
                    if (ActiveHairPresetIndex == 7)
                        SetHairPartByIdInternal("ornament", false);
                    RefreshPartChipVisuals(hairPartChips, _hairPartBindings, hairChipRow1, hairChipRow2);
                }
            }
            else if (IsHornExclusivePartId(pid))
            {
                // Exclusive-or-none between 角(小) / 角(大): activating one turns the other OFF; tapping active turns it OFF
                bool nextActive = !g.currentActive;
                if (nextActive)
                {
                    for (int i = 0; i < _outfitPartBindings.Length; i++)
                    {
                        PartTargetGroup other = _outfitPartBindings[i];
                        if (other != g && other.HasTargets && IsHornExclusivePartId(other.partId))
                            SetPartGroupActiveInternal(other, false);
                    }
                }
                SetPartGroupActiveInternal(g, nextActive);
            }
            else if (IsTailExclusivePartId(pid))
            {
                // Exclusive-or-none between 牛尻尾 / (猫尻尾 on Lunabelle) / (うさ尻尾 on Nuts Bunny) / (狐尻尾 on Lilia Mare)
                bool nextActive = !g.currentActive;
                if (string.Equals(pid, "cattail", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(pid, "fox_tail", StringComparison.OrdinalIgnoreCase))
                {
                    _cowTailSuppressedByCatTail = nextActive && IsOutfitPartEnabledById("cowtail");
                }
                else if (string.Equals(pid, "cowtail", StringComparison.OrdinalIgnoreCase))
                {
                    _cowTailSuppressedByCatTail = false;
                }
                if (nextActive)
                {
                    for (int i = 0; i < _outfitPartBindings.Length; i++)
                    {
                        PartTargetGroup other = _outfitPartBindings[i];
                        if (other != g && other.HasTargets &&
                            (IsTailExclusivePartId(other.partId) ||
                             (ActiveOutfitPresetIndex == 2 && string.Equals(other.partId, "bunny_tail", StringComparison.OrdinalIgnoreCase))))
                            SetPartGroupActiveInternal(other, false);
                    }
                }
                SetPartGroupActiveInternal(g, nextActive);
            }
            else if (ActiveOutfitPresetIndex == 2 &&
                     (string.Equals(pid, "ribbon", StringComparison.OrdinalIgnoreCase) ||
                      string.Equals(pid, "necktie", StringComparison.OrdinalIgnoreCase)))
            {
                // On ナッツバニー, bow tie (リボン) and long necktie (ネクタイ) are exclusive-or-none
                bool nextActive = !g.currentActive;
                if (nextActive)
                {
                    string otherId = string.Equals(pid, "ribbon", StringComparison.OrdinalIgnoreCase) ? "necktie" : "ribbon";
                    for (int i = 0; i < _outfitPartBindings.Length; i++)
                    {
                        PartTargetGroup other = _outfitPartBindings[i];
                        if (other != g && other.HasTargets && string.Equals(other.partId, otherId, StringComparison.OrdinalIgnoreCase))
                            SetPartGroupActiveInternal(other, false);
                    }
                }
                SetPartGroupActiveInternal(g, nextActive);
            }
            else
            {
                SetPartGroupActiveInternal(g, !g.currentActive);
            }

            SyncCatTraitSprings();
            SyncNutsBunnyTailAndSprings();
            SyncCoupledPartBlendShapes();
            RefreshPartChipVisuals(outfitPartChips, _outfitPartBindings, outfitChipRow1, outfitChipRow2, outfitChipRow3, outfitChipRow4);
            return g.currentActive;
        }

        public bool IsHairPartAvailable(int index) =>
            _hairPartBindings != null && index >= 0 && index < _hairPartBindings.Length && _hairPartBindings[index].HasTargets;

        public bool IsHairPartEnabled(int index) =>
            IsHairPartAvailable(index) && _hairPartBindings[index].currentActive;

        public bool IsHairPartEnabledById(string partId)
        {
            if (_hairPartBindings == null) return false;
            for (int i = 0; i < _hairPartBindings.Length; i++)
            {
                if (string.Equals(_hairPartBindings[i].partId, partId, StringComparison.OrdinalIgnoreCase))
                    return _hairPartBindings[i].HasTargets && _hairPartBindings[i].currentActive;
            }
            return false;
        }

        public bool IsHairPartLockedDisabled(string partId)
        {
            // On さらさらショート (Preset 7), ear-mounted earrings ("ornament") are disabled unless hairstyle ears ("hair_ear") are ON.
            return ActiveHairPresetIndex == 7 &&
                   string.Equals(partId, "ornament", StringComparison.OrdinalIgnoreCase) &&
                   !IsHairPartEnabledById("hair_ear");
        }

        public bool ToggleHairPart(int index)
        {
            if (!IsHairPartAvailable(index)) return false;
            PartTargetGroup g = _hairPartBindings[index];
            if (IsHairPartLockedDisabled(g.partId)) return false;
            SetPartGroupActiveInternal(g, !g.currentActive);
            if (string.Equals(g.partId, "hair_ear", StringComparison.OrdinalIgnoreCase))
            {
                if (g.currentActive)
                {
                    ForceOutfitEarToHumanInternal();
                    SyncCatTraitSprings();
                    RefreshPartChipVisuals(outfitPartChips, _outfitPartBindings, outfitChipRow1, outfitChipRow2, outfitChipRow3, outfitChipRow4);
                }
                else if (ActiveHairPresetIndex == 7)
                {
                    // On さらさらショート, hide ear-mounted earrings and lock the 髪飾り chip while hairstyle ears are OFF
                    SetHairPartByIdInternal("ornament", false);
                }
            }
            SyncCoupledPartBlendShapes();
            RefreshPartChipVisuals(hairPartChips, _hairPartBindings, hairChipRow1, hairChipRow2);
            return g.currentActive;
        }

        public bool ToggleHairPartById(string partId)
        {
            if (_hairPartBindings == null) return false;
            for (int i = 0; i < _hairPartBindings.Length; i++)
            {
                if (string.Equals(_hairPartBindings[i].partId, partId, StringComparison.OrdinalIgnoreCase))
                    return ToggleHairPart(i);
            }
            return false;
        }

        private void ForceOutfitEarToHumanInternal()
        {
            if (_outfitPartBindings == null) return;
            _lastDefaultEarPartId = "ear_human";
            PartTargetGroup humanGroup = null;
            for (int i = 0; i < _outfitPartBindings.Length; i++)
            {
                PartTargetGroup og = _outfitPartBindings[i];
                if (!og.HasTargets) continue;
                if (IsEarExclusivePartId(og.partId))
                {
                    if (string.Equals(og.partId, "ear_human", StringComparison.OrdinalIgnoreCase))
                        humanGroup = og;
                    else
                        SetPartGroupActiveInternal(og, false);
                }
                else if (IsHornExclusivePartId(og.partId))
                {
                    // Hide cow horns (小/大) whenever hairstyle animal ears are active
                    SetPartGroupActiveInternal(og, false);
                }
            }
            if (humanGroup != null)
                SetPartGroupActiveInternal(humanGroup, true);
        }

        private void SetHairPartByIdInternal(string partId, bool active)
        {
            if (_hairPartBindings == null) return;
            for (int i = 0; i < _hairPartBindings.Length; i++)
            {
                if (string.Equals(_hairPartBindings[i].partId, partId, StringComparison.OrdinalIgnoreCase) &&
                    _hairPartBindings[i].HasTargets)
                {
                    SetPartGroupActiveInternal(_hairPartBindings[i], active);
                    break;
                }
            }
        }

        private static void SetPartGroupActiveInternal(PartTargetGroup g, bool active)
        {
            g.currentActive = active;
            bool anyDefaultOn = false;
            if (active && !g.hasExplicitDefault)
            {
                for (int i = 0; i < g.targetDefaultActive.Count; i++)
                {
                    if (g.targetDefaultActive[i]) { anyDefaultOn = true; break; }
                }
            }
            for (int i = 0; i < g.targetObjects.Count; i++)
            {
                if (g.targetObjects[i] == null) continue;
                bool objActive = active
                    ? (g.hasExplicitDefault || !anyDefaultOn || (i < g.targetDefaultActive.Count && g.targetDefaultActive[i]))
                    : false;
                g.targetObjects[i].SetActive(objActive);
            }
        }

        private void ReapplyAllCurrentPartStates()
        {
            if (_outfitPresetGroups != null && _outfitPresetGroups.Length > 0)
            {
                ApplyActiveOutfitPresetState(resetPartsToDefault: false, resetSprings: false, preservePersistentTraits: true);
            }
            else if (_outfitPartBindings != null)
            {
                for (int i = 0; i < _outfitPartBindings.Length; i++)
                    if (_outfitPartBindings[i].HasTargets)
                        SetPartGroupActiveInternal(_outfitPartBindings[i], _outfitPartBindings[i].currentActive);
            }
            if (_hairPresetGroups != null && _hairPresetGroups.Length > 0)
            {
                ApplyActiveHairPresetState(resetPartsToDefault: false, resetSprings: false);
            }
            else if (_hairPartBindings != null)
            {
                for (int i = 0; i < _hairPartBindings.Length; i++)
                    if (_hairPartBindings[i].HasTargets)
                        SetPartGroupActiveInternal(_hairPartBindings[i], _hairPartBindings[i].currentActive);
                SyncCoupledPartBlendShapes();
            }
        }

        /// <summary>
        /// Synchronizes creator-authored anti-clipping & flesh-indentation BlendShapes across Milltina_body,
        /// socks, garterbelt, hair_base, Kiriha27 scalp cap, and maid headdress whenever parts or body shapes change.
        /// </summary>
        public void SyncFitAndCoupledBlendShapes()
        {
            SyncCoupledPartBlendShapes();
        }

        private void SyncCoupledPartBlendShapes()
        {
            bool innerOn = IsOutfitPartEnabledById("inner");
            bool socksOn = IsOutfitPartEnabledById("socks");
            bool shoesOn = IsOutfitPartEnabledById("shoes");
            bool beltOn = IsOutfitPartEnabledById("belt");
            bool nutsLeotardOn = ActiveOutfitPresetIndex == 2 && IsOutfitPartEnabledById("tops");
            bool nutsHeelOn = ActiveOutfitPresetIndex == 2 && shoesOn;
            bool mhWitchBikiniOn = ActiveOutfitPresetIndex == 3 && IsOutfitPartEnabledById("tops");
            bool heelOn = shoesOn && ActiveOutfitPresetIndex != 3; // MH_Witch uses flat shoes
            bool earHumanOn = IsOutfitPartEnabledById("ear_human");
            bool earCowOn = IsOutfitPartEnabledById("ear_cow");
            bool earElfOn = IsOutfitPartEnabledById("ear_elf");
            bool tailOn = IsHairPartEnabledById("tail");
            bool sideOn = IsHairPartEnabledById("side");

            SetNamedBlendShape(_bodySmr, "Panty_squeeze", (innerOn || nutsLeotardOn || mhWitchBikiniOn) ? 100f : 0f);
            SetNamedBlendShape(_bodySmr, "Shrink_Sock_on", socksOn ? 100f : 0f);
            SetNamedBlendShape(_bodySmr, "Sock_squeeze", socksOn ? 100f : 0f);
            SetNamedBlendShape(_bodySmr, "Garters_squeeze", beltOn ? 100f : 0f);
            SetNamedBlendShape(_bodySmr, "Foot_heel", heelOn ? 100f : 0f);
            SetNamedBlendShape(_bodySmr, "Foot_heel2", nutsHeelOn ? 100f : 0f);

            SetNamedBlendShape(_socksSmr, "Panty_squeeze", innerOn ? 100f : 0f);
            SetNamedBlendShape(_socksSmr, "Sock_squeeze", socksOn ? 100f : 0f);
            SetNamedBlendShape(_socksSmr, "Garters_squeeze", beltOn ? 100f : 0f);
            SetNamedBlendShape(_socksSmr, "Foot_heel", shoesOn ? 100f : 0f);

            SetNamedBlendShape(_garterSmr, "Panty_squeeze", innerOn ? 100f : 0f);
            SetNamedBlendShape(_garterSmr, "Garters_squeeze", beltOn ? 100f : 0f);

            // Mutually exclusive ears: show head ear mesh only for 人耳 / エルフ耳 (hide via ear_x when 牛耳 is active to avoid 4 ears)
            bool showHeadEarMesh = earHumanOn || earElfOn;
            SetNamedBlendShape(_faceSmr, "ear_x", showHeadEarMesh ? 0f : 100f);
            SetNamedBlendShape(_faceSmr, "ear_elf1", 0f);
            SetNamedBlendShape(_faceSmr, "ear_elf2", earElfOn ? 100f : 0f);
            SetNamedBlendShape(_faceSmr, "ear_elf3", 0f);

            SetNamedBlendShape(_hairBaseSmr, "Ears_off", earCowOn ? 0f : 100f);
            SetNamedBlendShape(_hatSmr, "Option_Twin tail", (ActiveHairPresetIndex == 0 && tailOn) ? 100f : 0f);
            SetNamedBlendShape(_kiriha27BaseSmr, "Head.SidePartOFF", (ActiveHairPresetIndex == 3 && !sideOn) ? 100f : 0f);
            if (ActiveHairPresetIndex == 4)
            {
                bool odBackOn = IsHairPartEnabledById("back_hair");
                bool odAhogeOn = IsHairPartEnabledById("ahoge");
                float backOnWeight = odBackOn ? 100f : 0f;
                SetNamedBlendShape(_odangoBaseSmr, "Back_on", backOnWeight);
                SetNamedBlendShape(_odangoSideSmr, "Back_on", backOnWeight);
                SetNamedBlendShape(_odangoTailSmr, "Back_on", backOnWeight);
                SetNamedBlendShape(_odangoFrontSmr, "Ahoge_×", odAhogeOn ? 0f : 100f);
            }

            // Apply baked 3-variant chest/waist/collar/leotard fit BlendShapes for grafted outfit meshes
            // and Kneel B (Scene_Kneel_NSeries) breast-exposure BlendShapes for MH_Witch (outward shift) & Nuts Bunny (downward mekuri)
            float fitCow0W = ActiveBodyVariantIndex == 0 ? 100f : 0f;
            float fitCow100W = ActiveBodyVariantIndex == 1 ? 100f : 0f;
            float fitPlusXlW = ActiveBodyVariantIndex == 2 ? 100f : 0f;
            bool mhKneelBShift = _topsForcedOffByScene && mhWitchBikiniOn;
            bool nbKneelBMekuri = _topsForcedOffByScene && nutsLeotardOn;
            float mhShiftCow0 = (mhKneelBShift && ActiveBodyVariantIndex == 0) ? 100f : 0f;
            float mhShiftCow100 = (mhKneelBShift && ActiveBodyVariantIndex == 1) ? 100f : 0f;
            float mhShiftPlusXl = (mhKneelBShift && ActiveBodyVariantIndex == 2) ? 100f : 0f;
            float nbMekuriCow0 = (nbKneelBMekuri && ActiveBodyVariantIndex == 0) ? 100f : 0f;
            float nbMekuriCow100 = (nbKneelBMekuri && ActiveBodyVariantIndex == 1) ? 100f : 0f;
            float nbMekuriPlusXl = (nbKneelBMekuri && ActiveBodyVariantIndex == 2) ? 100f : 0f;

            for (int li = 0; li < _outfitFitSmrs.Count; li++)
            {
                SkinnedMeshRenderer lsmr = _outfitFitSmrs[li];
                if (lsmr == null) continue;
                SetNamedBlendShape(lsmr, "Fit_Cow0", fitCow0W);
                SetNamedBlendShape(lsmr, "Fit_Cow100", fitCow100W);
                SetNamedBlendShape(lsmr, "Fit_PlusXL", fitPlusXlW);
                SetNamedBlendShape(lsmr, "KneelB_Shift_Cow0", mhShiftCow0);
                SetNamedBlendShape(lsmr, "KneelB_Shift_Cow100", mhShiftCow100);
                SetNamedBlendShape(lsmr, "KneelB_Shift_PlusXL", mhShiftPlusXl);
                SetNamedBlendShape(lsmr, "KneelB_Mekuri_Cow0", nbMekuriCow0);
                SetNamedBlendShape(lsmr, "KneelB_Mekuri_Cow100", nbMekuriCow100);
                SetNamedBlendShape(lsmr, "KneelB_Mekuri_PlusXL", nbMekuriPlusXl);
                SetNamedBlendShape(lsmr, "-", 0f);
                SetNamedBlendShape(lsmr, "--", 0f);
                SetNamedBlendShape(lsmr, "Mekuri_1_L", 0f);
                SetNamedBlendShape(lsmr, "Mekuri_1_R", 0f);
                SetNamedBlendShape(lsmr, "Mekuri_2_L", 0f);
                SetNamedBlendShape(lsmr, "Mekuri_2_R", 0f);
                SetNamedBlendShape(lsmr, "(No bra)Breasts_Cow", 0f);
                SetNamedBlendShape(lsmr, "(No bra)Breasts_Small", 0f);
                SetNamedBlendShape(lsmr, "(Wear bra)Breasts_Big", 0f);
                SetNamedBlendShape(lsmr, "(Wear bra)Breasts_Cow", 0f);
                SetNamedBlendShape(lsmr, "(No bra)Nipple_ON", 0f);
                SetNamedBlendShape(lsmr, "(No bra)Nipple_big", 0f);
                SetNamedBlendShape(lsmr, "(Wear bra)Nipple_ON", 0f);
                SetNamedBlendShape(lsmr, "(Wear bra)Nipple_big", 0f);
            }

            SyncCatTraitSprings();
            SyncNutsBunnyTailAndSprings();
        }

        private void SetNamedBlendShape(SkinnedMeshRenderer smr, string bsName, float weight)
        {
            if (smr == null || smr.sharedMesh == null || string.IsNullOrEmpty(bsName)) return;
            Mesh mesh = smr.sharedMesh;
            if (!_blendShapeIndexCache.TryGetValue(mesh, out Dictionary<string, int> map))
            {
                int count = mesh.blendShapeCount;
                map = new Dictionary<string, int>(count, StringComparer.Ordinal);
                for (int i = 0; i < count; i++)
                {
                    string n = mesh.GetBlendShapeName(i);
                    if (!map.ContainsKey(n)) map[n] = i;
                }
                _blendShapeIndexCache[mesh] = map;
            }
            if (map.TryGetValue(bsName, out int idx) && idx >= 0)
                smr.SetBlendShapeWeight(idx, weight);
        }

        /// <summary>
        /// Switches between 体型 1 (Cow0), 体型 2 (Cow100), and 体型 3 (PlusXL).
        /// In PlayMode, runs a smooth blackout fade (SceneTransitionFader) and performs a complete
        /// T-pose Animator Rebind + clean socket recalibration at mid-black so zero previous-motion residue remains!
        /// </summary>
        public void SelectBodyVariant(int variantIndex, bool allowBlackout = true)
        {
            int clamped = Mathf.Clamp(variantIndex, 0, VariantOrder.Length - 1);
            if (_pendingBlackoutVariantIndex >= 0 && clamped == _pendingBlackoutVariantIndex)
                return;

            bool isDifferent = clamped != ActiveBodyVariantIndex || (_softBody != null && _softBody.bodyShape != VariantOrder[clamped]);
            SceneTransitionFader fader = _menuController != null ? _menuController.SceneFader : null;

            if (Application.isPlaying && allowBlackout && useBlackoutOnVariantSwitch && isDifferent && fader != null)
            {
                _pendingBlackoutVariantIndex = clamped;
                RefreshBodyVariantVisuals();

                fader.RunBlackoutTransition(
                    onMidBlackSwitch: () =>
                    {
                        ApplyBodyVariantCleanImmediate(clamped);
                    },
                    settleFramesAtBlack: 3,
                    onPostSettleAtBlack: () =>
                    {
                        if (_menuController != null && _menuController.EyeViewpoint != null)
                            _menuController.EyeViewpoint.SnapImmediatelyNow();
                    });
                return;
            }

            ApplyBodyVariantCleanImmediate(clamped);
        }

        private void ApplyBodyVariantCleanImmediate(int clampedVariantIndex)
        {
            _pendingBlackoutVariantIndex = -1;
            bool changed = clampedVariantIndex != ActiveBodyVariantIndex || (_softBody != null && _softBody.bodyShape != VariantOrder[clampedVariantIndex]);
            ActiveBodyVariantIndex = clampedVariantIndex;
            MilltinaNoBraBodyShape targetShape = VariantOrder[clampedVariantIndex];

            if (_targetCharacterRoot != null)
            {
                // 1) Cancel any in-flight blends & completely clear all 6 partner controllers back to baseline Z=0
                if (_poseBlender != null) _poseBlender.CancelBlend();
                if (_kneel02Ctrl != null) _kneel02Ctrl.CancelWithdrawTransition();

                if (_seizaCtrl != null) _seizaCtrl.ForceClearSeizaStates(immediateRootReset: true);
                if (_forearmCtrl != null) _forearmCtrl.ForceClearForearmLegGrabStates(immediate: true);
                if (_kneelCtrl != null) _kneelCtrl.ForceClearKneelStates(immediate: true);
                if (_kneel02Ctrl != null) _kneel02Ctrl.ForceClearKneel02States(resetBaseline: true);
                if (_allFoursCtrl != null) _allFoursCtrl.ForceClearAllFoursStates();
                if (_supineCtrl != null) _supineCtrl.ForceClearSupineStraddleStates(immediate: true);
                if (_handRig != null) _handRig.ClearAllSupineFloorGuardOwners();

                // 2) Rebind Animator to 100% pure upright T-pose so zero bone/chest/arm residue from old variant survives!
                if (_animator != null && _animator.isActiveAndEnabled && _animator.runtimeAnimatorController != null)
                {
                    _animator.Rebind();
                    _animator.Update(0f);
                }
                if (_neckLength != null && _neckLength.isActiveAndEnabled)
                    _neckLength.ApplyNeckLength();

                // 3) Apply exact target body shape (including PlusXL 1.40x1.20x1.40 breast bone scale & droop!) in pure T-pose
                if (_softBody != null)
                {
                    _softBody.deactivateBraMeshForNoBra = true;
                    _softBody.SetBodyShape(targetShape, reinitializeRest: true);
                }

                // 4) Clear all HandRig latches and recalibrate surface/cleavage/nipple sockets on the clean T-pose mesh
                if (_handRig != null)
                {
                    _handRig.ResetTransitionLatches();
                    _handRig.CalibrateSurfaceSockets(forceRecalibrate: true);
                }
                if (_gpz != null)
                {
                    _gpz.CalibrateCleavageSockets(force: true);
                    _gpz.CalibrateNippleSockets(force: true);
                }

                // 5) Restore active outfit/hair part states & coupled anti-clipping BlendShapes
                ReapplyAllCurrentPartStates();

                // 6) Reset hair/accessory + breast SpringBone velocities so T-pose rebind leaves 0.000mm residue
                if (_softBody != null)
                {
                    if (_softBody.springProxyLeft != null) _softBody.springProxyLeft.localRotation = Quaternion.identity;
                    if (_softBody.springProxyRight != null) _softBody.springProxyRight.localRotation = Quaternion.identity;
                    if (_softBody.breastSpringBone != null)
                    {
                        _softBody.breastSpringBone.Setup(force: true);
                        _softBody.breastSpringBone.ExternalForce = Vector3.zero;
                        _softBody.breastSpringBone.ReinitializeRotation();
                    }
                    _softBody.ResetSimulationState();
                }
                if (_springDriver != null)
                {
                    _springDriver.ResetHairSpringSnapshots();
                }
                else if (_springBones != null)
                {
                    for (int i = 0; i < _springBones.Length; i++)
                    {
                        VRMSpringBone sp = _springBones[i];
                        if (sp == null || !sp.isActiveAndEnabled) continue;
                        sp.Setup(force: false);
                        sp.ExternalForce = Vector3.zero;
                        sp.ReinitializeRotation();
                    }
                }

                // 7) Re-enter the active scene/motion/BPM cleanly on the rebound Animator
                if (_menuController != null)
                    _menuController.ReapplyCurrentStateAfterRebind();

                // 8) Re-sync breast SoftBody & spring proxy to the destination posture so the T-pose -> destination jump injects zero impulse!
                if (_softBody != null)
                {
                    if (_softBody.springProxyLeft != null) _softBody.springProxyLeft.localRotation = Quaternion.identity;
                    if (_softBody.springProxyRight != null) _softBody.springProxyRight.localRotation = Quaternion.identity;
                    if (_softBody.breastSpringBone != null)
                    {
                        _softBody.breastSpringBone.Setup(force: true);
                        _softBody.breastSpringBone.ExternalForce = Vector3.zero;
                        _softBody.breastSpringBone.ReinitializeRotation();
                    }
                    _softBody.ResetSimulationState();
                }
            }

            RefreshBodyVariantVisuals();
            if (changed)
                OnBodyVariantChanged?.Invoke(ActiveBodyVariantIndex, targetShape);
        }

        /// <summary>
        /// Switches the color picker between Hair (髪色) and Eye (瞳の色) without leaking either target's color
        /// onto the other target's materials or saved HSV state.
        /// </summary>
        public void SelectColorTarget(ColorEditTarget target)
        {
            ActiveColorTarget = target;
            if (hairColorWheel != null)
            {
                _suppressWheelCallback = true;
                try
                {
                    if (target == ColorEditTarget.Hair)
                    {
                        hairColorWheel.SetDefaultHsv(0.58f, 0f, 1f);
                        hairColorWheel.SetHsv(_hairHue, _hairSat, _hairVal, isDefault: IsHairColorDefault, notify: false);
                    }
                    else
                    {
                        hairColorWheel.SetDefaultHsv(defaultEyeHue, defaultEyeSat, defaultEyeVal);
                        hairColorWheel.SetHsv(_eyeHue, _eyeSat, _eyeVal, isDefault: IsEyeColorDefault, notify: false);
                    }
                }
                finally
                {
                    _suppressWheelCallback = false;
                }
            }

            RefreshColorTargetToggleVisuals();
        }

        public void SetHairColorHsv(float h, float s, float v, bool isDefault = false)
        {
            _hairHue = Mathf.Repeat(h, 1f);
            _hairSat = Mathf.Clamp01(s);
            _hairVal = Mathf.Clamp01(v);
            ApplyHairHsvInternal(_hairHue, _hairSat, _hairVal, isDefault);

            if (ActiveColorTarget == ColorEditTarget.Hair && hairColorWheel != null)
            {
                _suppressWheelCallback = true;
                try
                {
                    hairColorWheel.SetHsv(_hairHue, _hairSat, _hairVal, isDefault: isDefault, notify: false);
                }
                finally
                {
                    _suppressWheelCallback = false;
                }
            }
            RefreshColorTargetToggleVisuals();
        }

        public void ResetHairColor()
        {
            SetHairColorHsv(0.58f, 0f, 1f, isDefault: true);
        }

        public void SetEyeColorHsv(float h, float s, float v, bool isDefault = false)
        {
            _eyeHue = Mathf.Repeat(h, 1f);
            _eyeSat = Mathf.Clamp01(s);
            _eyeVal = Mathf.Clamp01(v);
            ApplyEyeHsvInternal(_eyeHue, _eyeSat, _eyeVal, isDefault);

            if (ActiveColorTarget == ColorEditTarget.Eye && hairColorWheel != null)
            {
                _suppressWheelCallback = true;
                try
                {
                    hairColorWheel.SetHsv(_eyeHue, _eyeSat, _eyeVal, isDefault: isDefault, notify: false);
                }
                finally
                {
                    _suppressWheelCallback = false;
                }
            }
            RefreshColorTargetToggleVisuals();
        }

        public void ResetEyeColor()
        {
            SetEyeColorHsv(defaultEyeHue, defaultEyeSat, defaultEyeVal, isDefault: true);
        }

        private void HandleWheelHsvChanged(float h, float s, float v, bool isDefault)
        {
            if (_suppressWheelCallback)
                return;

            if (ActiveColorTarget == ColorEditTarget.Hair)
            {
                _hairHue = Mathf.Repeat(h, 1f);
                _hairSat = Mathf.Clamp01(s);
                _hairVal = Mathf.Clamp01(v);
                ApplyHairHsvInternal(_hairHue, _hairSat, _hairVal, isDefault);
            }
            else
            {
                _eyeHue = Mathf.Repeat(h, 1f);
                _eyeSat = Mathf.Clamp01(s);
                _eyeVal = Mathf.Clamp01(v);
                ApplyEyeHsvInternal(_eyeHue, _eyeSat, _eyeVal, isDefault);
            }

            RefreshColorTargetToggleVisuals();
        }

        private void ApplyHairHsvInternal(float h, float s, float v, bool isDefault)
        {
            IsHairColorDefault = isDefault;
            if (isDefault)
            {
                CurrentAppliedHairColor = Color.white;
                RestoreAndDisposeRuntimeHairClones();
                OnHairColorApplied?.Invoke(CurrentAppliedHairColor, true);
                return;
            }

            Color baseRgb = Color.HSVToRGB(Mathf.Repeat(h, 1f), Mathf.Clamp01(s), Mathf.Clamp01(v));
            CurrentAppliedHairColor = baseRgb;

            if (_hairRenderers.Count == 0)
            {
                OnHairColorApplied?.Invoke(CurrentAppliedHairColor, false);
                return;
            }

            float vividBoost = Mathf.Lerp(1.0f, 1.18f, s * v);
            Color mainTint = new Color(
                Mathf.Clamp(baseRgb.r * vividBoost, 0f, 1.15f),
                Mathf.Clamp(baseRgb.g * vividBoost, 0f, 1.15f),
                Mathf.Clamp(baseRgb.b * vividBoost, 0f, 1.15f),
                1f);

            Color shadowHue = Color.HSVToRGB(Mathf.Repeat(h + 0.02f, 1f), Mathf.Clamp01(s * 1.12f), Mathf.Clamp01(v * 0.82f));
            Color shadow2Hue = Color.HSVToRGB(Mathf.Repeat(h - 0.03f, 1f), Mathf.Clamp01(s * 0.95f), Mathf.Clamp01(v * 0.90f));
            float matCapGain = Mathf.Lerp(0.22f, 1.0f, v);

            for (int ri = 0; ri < _hairRenderers.Count; ri++)
            {
                HairRendererBinding bind = _hairRenderers[ri];
                if (bind.renderer == null || bind.originalSharedMaterials == null) continue;

                var assigned = new Material[bind.originalSharedMaterials.Length];
                for (int mi = 0; mi < bind.originalSharedMaterials.Length; mi++)
                {
                    Material orig = bind.originalSharedMaterials[mi];
                    if (orig == null)
                    {
                        assigned[mi] = null;
                        continue;
                    }
                    // Preserve forehead translucent hair-shadow submeshes untouched during HSV hair dyeing
                    if (orig.name.IndexOf("HairShadow", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        assigned[mi] = orig;
                        continue;
                    }

                    if (!_hairMatClones.TryGetValue(orig, out HairMaterialCloneEntry entry) || entry.runtimeClone == null)
                    {
                        var clone = new Material(orig)
                        {
                            name = orig.name + "_RuntimeHairTint",
                            hideFlags = HideFlags.DontSave
                        };
                        entry = new HairMaterialCloneEntry
                        {
                            originalShared = orig,
                            runtimeClone = clone,
                            origColor = orig.HasProperty("_Color") ? orig.GetColor("_Color") : Color.white,
                            origShadowColor = orig.HasProperty("_ShadowColor") ? orig.GetColor("_ShadowColor") : new Color(0.75f, 0.68f, 0.76f, 1f),
                            origShadow2ndColor = orig.HasProperty("_Shadow2ndColor") ? orig.GetColor("_Shadow2ndColor") : new Color(0.79f, 0.87f, 0.93f, 1f),
                            origMatCapColor = orig.HasProperty("_MatCapColor") ? orig.GetColor("_MatCapColor") : new Color(2.0f, 1.9f, 1.8f, 0.4f),
                            origRimColor = orig.HasProperty("_RimColor") ? orig.GetColor("_RimColor") : new Color(0.44f, 0.47f, 0.72f, 1f),
                            origOutlineColor = orig.HasProperty("_OutlineColor") ? orig.GetColor("_OutlineColor") : new Color(0.38f, 0.38f, 0.38f, 1f)
                        };
                        _hairMatClones[orig] = entry;
                    }

                    Material m = entry.runtimeClone;
                    Color newCol = new Color(
                        entry.origColor.r * mainTint.r,
                        entry.origColor.g * mainTint.g,
                        entry.origColor.b * mainTint.b,
                        entry.origColor.a);
                    if (m.HasProperty("_Color")) m.SetColor("_Color", newCol);
                    if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", newCol);

                    if (m.HasProperty("_ShadowColor"))
                    {
                        Color sh = Color.Lerp(entry.origShadowColor * v, entry.origShadowColor * shadowHue, Mathf.Clamp01(s * 1.15f));
                        sh.a = entry.origShadowColor.a;
                        m.SetColor("_ShadowColor", sh);
                    }
                    if (m.HasProperty("_Shadow2ndColor"))
                    {
                        Color sh2 = Color.Lerp(entry.origShadow2ndColor * v, entry.origShadow2ndColor * shadow2Hue, Mathf.Clamp01(s));
                        sh2.a = entry.origShadow2ndColor.a;
                        m.SetColor("_Shadow2ndColor", sh2);
                    }
                    if (m.HasProperty("_MatCapColor"))
                    {
                        Color mcTint = Color.Lerp(Color.white, baseRgb, 0.50f * s);
                        Color mc = new Color(
                            entry.origMatCapColor.r * mcTint.r * matCapGain,
                            entry.origMatCapColor.g * mcTint.g * matCapGain,
                            entry.origMatCapColor.b * mcTint.b * matCapGain,
                            entry.origMatCapColor.a);
                        m.SetColor("_MatCapColor", mc);
                    }
                    if (m.HasProperty("_RimColor"))
                    {
                        Color rim = Color.Lerp(entry.origRimColor * Mathf.Lerp(0.35f, 1f, v), baseRgb * 0.72f, 0.55f * s);
                        rim.a = entry.origRimColor.a;
                        m.SetColor("_RimColor", rim);
                    }
                    if (m.HasProperty("_OutlineColor"))
                    {
                        Color ol = Color.Lerp(entry.origOutlineColor * Mathf.Lerp(0.25f, 1f, v), baseRgb * 0.44f, 0.78f);
                        ol.a = entry.origOutlineColor.a;
                        m.SetColor("_OutlineColor", ol);
                    }

                    assigned[mi] = m;
                }

                bind.renderer.sharedMaterials = assigned;
            }

            OnHairColorApplied?.Invoke(CurrentAppliedHairColor, false);
        }

        private void RestoreAndDisposeRuntimeHairClones()
        {
            for (int ri = 0; ri < _hairRenderers.Count; ri++)
            {
                HairRendererBinding bind = _hairRenderers[ri];
                if (bind.renderer != null && bind.originalSharedMaterials != null)
                    bind.renderer.sharedMaterials = bind.originalSharedMaterials;
            }

            foreach (var kv in _hairMatClones)
            {
                Material clone = kv.Value != null ? kv.Value.runtimeClone : null;
                if (clone != null)
                {
                    if (Application.isPlaying)
                        Destroy(clone);
                    else
                        DestroyImmediate(clone);
                }
            }
            _hairMatClones.Clear();
        }

        private void ApplyEyeHsvInternal(float h, float s, float v, bool isDefault)
        {
            IsEyeColorDefault = isDefault;
            if (isDefault)
            {
                CurrentAppliedEyeColor = defaultEyePreviewSwatch;
                RestoreAndDisposeRuntimeEyeClones();
                OnEyeColorApplied?.Invoke(CurrentAppliedEyeColor, true);
                return;
            }

            Color targetRgb = Color.HSVToRGB(Mathf.Repeat(h, 1f), Mathf.Clamp01(s), Mathf.Clamp01(v));
            CurrentAppliedEyeColor = targetRgb;

            if (_eyeRenderers.Count == 0 || eyeColorMask == null)
            {
                OnEyeColorApplied?.Invoke(CurrentAppliedEyeColor, false);
                return;
            }

            // Compute exact lilToon _MainTexHSVG offset from Milltina's measured default iris HSV
            // masked strictly by Milltina_Eye_ColorMask.png so skin, lips, sclera, and highlights stay untouched!
            float hueDelta = Mathf.DeltaAngle(defaultEyeHue * 360f, Mathf.Repeat(h, 1f) * 360f) / 360f;
            float satScale = Mathf.Clamp(Mathf.Clamp01(s) / Mathf.Max(0.15f, defaultEyeSat), 0f, 3.0f);
            float valScale = Mathf.Clamp(Mathf.Clamp01(v) / Mathf.Max(0.18f, defaultEyeVal), 0.15f, 2.1f);
            var hsvg = new Vector4(hueDelta, satScale, valScale, 1.0f);

            for (int ri = 0; ri < _eyeRenderers.Count; ri++)
            {
                HairRendererBinding bind = _eyeRenderers[ri];
                if (bind.renderer == null || bind.originalSharedMaterials == null) continue;

                var assigned = new Material[bind.originalSharedMaterials.Length];
                for (int mi = 0; mi < bind.originalSharedMaterials.Length; mi++)
                {
                    Material orig = bind.originalSharedMaterials[mi];
                    if (orig == null)
                    {
                        assigned[mi] = null;
                        continue;
                    }
                    // Preserve forehead translucent hair-shadow submeshes untouched during HSV hair dyeing
                    if (orig.name.IndexOf("HairShadow", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        assigned[mi] = orig;
                        continue;
                    }

                    bool isFaceOrEyeMat =
                        orig.name.IndexOf("Face", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        orig.name.IndexOf("Eye", StringComparison.OrdinalIgnoreCase) >= 0;
                    if (!isFaceOrEyeMat)
                    {
                        assigned[mi] = orig;
                        continue;
                    }

                    if (!_eyeMatClones.TryGetValue(orig, out EyeMaterialCloneEntry entry) || entry.runtimeClone == null)
                    {
                        var clone = new Material(orig)
                        {
                            name = orig.name + "_RuntimeEyeTint",
                            hideFlags = HideFlags.DontSave
                        };
                        entry = new EyeMaterialCloneEntry
                        {
                            originalShared = orig,
                            runtimeClone = clone,
                            origHsvg = orig.HasProperty("_MainTexHSVG") ? orig.GetVector("_MainTexHSVG") : new Vector4(0f, 1f, 1f, 1f),
                            origAdjustMask = orig.HasProperty("_MainColorAdjustMask") ? orig.GetTexture("_MainColorAdjustMask") : null
                        };
                        _eyeMatClones[orig] = entry;
                    }

                    Material m = entry.runtimeClone;
                    if (m.HasProperty("_MainColorAdjustMask"))
                        m.SetTexture("_MainColorAdjustMask", eyeColorMask);
                    if (m.HasProperty("_MainTexHSVG"))
                        m.SetVector("_MainTexHSVG", hsvg);

                    assigned[mi] = m;
                }

                bind.renderer.sharedMaterials = assigned;
            }

            OnEyeColorApplied?.Invoke(CurrentAppliedEyeColor, false);
        }

        private void RestoreAndDisposeRuntimeEyeClones()
        {
            for (int ri = 0; ri < _eyeRenderers.Count; ri++)
            {
                HairRendererBinding bind = _eyeRenderers[ri];
                if (bind.renderer != null && bind.originalSharedMaterials != null)
                    bind.renderer.sharedMaterials = bind.originalSharedMaterials;
            }

            foreach (var kv in _eyeMatClones)
            {
                Material clone = kv.Value != null ? kv.Value.runtimeClone : null;
                if (clone != null)
                {
                    if (Application.isPlaying)
                        Destroy(clone);
                    else
                        DestroyImmediate(clone);
                }
            }
            _eyeMatClones.Clear();
        }

        private void RefreshAllVisuals()
        {
            RefreshPresetGridVisuals(outfitPresetSlots, ActiveOutfitPresetIndex);
            RefreshPresetGridVisuals(hairPresetSlots, ActiveHairPresetIndex);
            RefreshPartChipVisuals(outfitPartChips, _outfitPartBindings, outfitChipRow1, outfitChipRow2, outfitChipRow3, outfitChipRow4);
            RefreshPartChipVisuals(hairPartChips, _hairPartBindings, hairChipRow1, hairChipRow2);
            RefreshBodyVariantVisuals();
            RefreshColorTargetToggleVisuals();
        }

        private void RefreshColorTargetToggleVisuals()
        {
            bool hairActive = ActiveColorTarget == ColorEditTarget.Hair;
            ApplyColorTargetTabVisual(hairColorTab, hairActive, IsHairColorDefault ? defaultHairPreviewSwatch : CurrentAppliedHairColor);
            ApplyColorTargetTabVisual(eyeColorTab, !hairActive, IsEyeColorDefault ? defaultEyePreviewSwatch : CurrentAppliedEyeColor);
        }

        private void ApplyColorTargetTabVisual(ColorTargetTabRefs tab, bool active, Color swatchColor)
        {
            if (tab.background != null)
                tab.background.color = active ? slotActiveBg : new Color(0f, 0f, 0f, 0f);
            if (tab.border != null)
            {
                tab.border.enabled = active;
                tab.border.color = active ? slotActiveBorder : Color.clear;
            }
            if (tab.label != null)
                tab.label.color = active ? slotActiveText : new Color(0.68f, 0.68f, 0.72f, 1f);
            if (tab.swatchDot != null)
                tab.swatchDot.color = new Color(swatchColor.r, swatchColor.g, swatchColor.b, 1f);
        }

        private void RefreshPresetGridVisuals(PresetSlotRefs[] slots, int activeIdx)
        {
            if (slots == null) return;
            for (int i = 0; i < slots.Length; i++)
            {
                PresetSlotRefs s = slots[i];
                if (!s.isPopulated)
                {
                    if (s.button != null) s.button.interactable = false;
                    if (s.background != null) s.background.color = slotEmptyBg;
                    if (s.border != null) s.border.color = slotEmptyBorder;
                    if (s.label != null) s.label.text = string.Empty;
                }
                else
                {
                    bool active = i == activeIdx;
                    if (s.button != null) s.button.interactable = true;
                    if (s.background != null) s.background.color = active ? slotActiveBg : slotInactiveBg;
                    if (s.border != null) s.border.color = active ? slotActiveBorder : slotInactiveBorder;
                    if (s.label != null) s.label.color = active ? slotActiveText : slotInactiveText;
                }
            }
        }

        private void RefreshPartChipVisuals(
            PartChipRefs[] chips,
            PartTargetGroup[] bindings,
            RectTransform row1Rt,
            RectTransform row2Rt,
            RectTransform row3Rt = null,
            RectTransform row4Rt = null)
        {
            if (chips == null) return;

            bool hasCharacterBound = _targetCharacterRoot != null;
            float usedRow1Width = 0f;
            float usedRow2Width = 0f;
            float usedRow3Width = 0f;
            int row1Count = 0;
            int row2Count = 0;
            int row3Count = 0;
            int row4Count = 0;
            int currentRow = 1;

            for (int i = 0; i < chips.Length; i++)
            {
                PartChipRefs c = chips[i];
                if (c.root == null) continue;

                // When unbound in standalone prefab preview, hide explicitly unequipped slots for the active preset
                bool isHairChipRow = ReferenceEquals(chips, hairPartChips);
                bool available = hasCharacterBound
                    ? (bindings != null && i < bindings.Length && bindings[i] != null && bindings[i].HasTargets)
                    : !IsPresetUnequippedPartId(c.partId, isHairChipRow, isHairChipRow ? ActiveHairPresetIndex : ActiveOutfitPresetIndex);

                if (!available)
                {
                    // Completely hide unequipped part chips so they never appear in selection!
                    c.root.SetActive(false);
                    continue;
                }

                c.root.SetActive(true);
                bool lockedDisabled = isHairChipRow
                    ? (hasCharacterBound && IsHairPartLockedDisabled(c.partId))
                    : IsOutfitPartLockedDisabled(c.partId);
                if (c.button != null) c.button.interactable = !lockedDisabled;

                // Auto-reflow visible chips cleanly across Row 1..4 without gaps (preserving exact declared order)
                if (row1Rt != null && row2Rt != null)
                {
                    RectTransform chipRt = c.root.GetComponent<RectTransform>();
                    float w = chipRt != null ? chipRt.sizeDelta.x : 84f;
                    if (currentRow == 1)
                    {
                        float needed1 = row1Count == 0 ? w : (usedRow1Width + chipRowSpacingPx + w);
                        if (needed1 <= chipMaxRowWidthPx)
                        {
                            if (c.root.transform.parent != row1Rt)
                                c.root.transform.SetParent(row1Rt, worldPositionStays: false);
                            c.root.transform.SetSiblingIndex(row1Count);
                            usedRow1Width = needed1;
                            row1Count++;
                        }
                        else
                        {
                            currentRow = 2;
                        }
                    }

                    if (currentRow == 2)
                    {
                        float needed2 = row2Count == 0 ? w : (usedRow2Width + chipRowSpacingPx + w);
                        if (row3Rt == null || needed2 <= chipMaxRowWidthPx)
                        {
                            if (c.root.transform.parent != row2Rt)
                                c.root.transform.SetParent(row2Rt, worldPositionStays: false);
                            c.root.transform.SetSiblingIndex(row2Count);
                            usedRow2Width = needed2;
                            row2Count++;
                        }
                        else
                        {
                            currentRow = 3;
                        }
                    }

                    if (currentRow == 3 && row3Rt != null)
                    {
                        float needed3 = row3Count == 0 ? w : (usedRow3Width + chipRowSpacingPx + w);
                        if (row4Rt == null || needed3 <= chipMaxRowWidthPx)
                        {
                            if (c.root.transform.parent != row3Rt)
                                c.root.transform.SetParent(row3Rt, worldPositionStays: false);
                            c.root.transform.SetSiblingIndex(row3Count);
                            usedRow3Width = needed3;
                            row3Count++;
                        }
                        else
                        {
                            currentRow = 4;
                        }
                    }

                    if (currentRow == 4 && row4Rt != null)
                    {
                        if (c.root.transform.parent != row4Rt)
                            c.root.transform.SetParent(row4Rt, worldPositionStays: false);
                        c.root.transform.SetSiblingIndex(row4Count);
                        row4Count++;
                    }
                }

                bool active = hasCharacterBound
                    ? bindings[i].currentActive
                    : !IsDefaultOffPreviewPartId(c.partId);
                if (lockedDisabled)
                {
                    if (c.background != null) c.background.color = new Color(0.14f, 0.14f, 0.17f, 0.45f);
                    if (c.border != null) c.border.color = new Color(0.28f, 0.28f, 0.34f, 0.40f);
                    if (c.label != null) c.label.color = new Color(0.42f, 0.43f, 0.48f, 0.55f);
                }
                else if (active)
                {
                    if (c.background != null) c.background.color = chipActiveBg;
                    if (c.border != null) c.border.color = chipActiveBorder;
                    if (c.label != null) c.label.color = chipActiveText;
                }
                else
                {
                    if (c.background != null) c.background.color = chipOffBg;
                    if (c.border != null) c.border.color = chipOffBorder;
                    if (c.label != null) c.label.color = chipOffText;
                }
            }

            if (row2Rt != null)
                row2Rt.gameObject.SetActive(row2Count > 0);
            if (row3Rt != null)
                row3Rt.gameObject.SetActive(row3Count > 0);
            if (row4Rt != null)
                row4Rt.gameObject.SetActive(row4Count > 0);
        }

        private static bool IsDefaultOffPreviewPartId(string partId) =>
            string.Equals(partId, "ear_human", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(partId, "ear_elf", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(partId, "ear_cat", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(partId, "fox_ear", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(partId, "horn_big", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(partId, "cattail", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(partId, "fox_tail", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(partId, "glasses", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(partId, "necktie", StringComparison.OrdinalIgnoreCase);

        private static bool IsPresetUnequippedPartId(string partId, bool isHairChip, int presetIdx)
        {
            if (!isHairChip)
            {
                if (presetIdx == 1) // ルナベル (Lunabelle)
                {
                    return string.Equals(partId, "fox_ear", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "fox_tail", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "necktie", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "bunny_ear", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "bunny_tail", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "cape", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "hat", StringComparison.OrdinalIgnoreCase);
                }
                if (presetIdx == 2) // ナッツバニー (Nuts Bunny)
                {
                    return string.Equals(partId, "ear_cat", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "cattail", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "fox_ear", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "fox_tail", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "bolero", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "apron", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "skirt", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "inner", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "socks", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "belt", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "hairpin", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "glasses", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "cape", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "hat", StringComparison.OrdinalIgnoreCase);
                }
                if (presetIdx == 3) // ウィッチ (MH_Witch)
                {
                    return string.Equals(partId, "ear_cat", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "cattail", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "fox_ear", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "fox_tail", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "bolero", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "apron", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "skirt", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "inner", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "socks", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "ribbon", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "hairpin", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "glasses", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "necktie", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "bunny_ear", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "bunny_tail", StringComparison.OrdinalIgnoreCase);
                }
                if (presetIdx == 4) // リリアマーレ (Lilia Mare)
                {
                    return string.Equals(partId, "ear_cat", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "cattail", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "apron", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "skirt", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "socks", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "ribbon", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "hairpin", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "glasses", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "necktie", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "bunny_ear", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "bunny_tail", StringComparison.OrdinalIgnoreCase);
                }
                return string.Equals(partId, "ear_cat", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(partId, "cattail", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(partId, "fox_ear", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(partId, "fox_tail", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(partId, "bolero", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(partId, "tops", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(partId, "apron", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(partId, "skirt", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(partId, "glasses", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(partId, "necktie", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(partId, "bunny_ear", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(partId, "bunny_tail", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(partId, "cape", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(partId, "hat", StringComparison.OrdinalIgnoreCase);
            }

            return !IsHairPresetEquippedPartId(presetIdx, partId);
        }

        private static bool IsHairPresetEquippedPartId(int presetIdx, string partId)
        {
            if (string.IsNullOrEmpty(partId)) return false;
            switch (presetIdx)
            {
                case 1: // ハーフツイン (Kiriha22)
                    return string.Equals(partId, "bangs", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "side", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "wisp", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "tail", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "ornament", StringComparison.OrdinalIgnoreCase);
                case 2: // シルキーロング (Kiriha25)
                    return string.Equals(partId, "bangs", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "side", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "wisp", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "ahoge", StringComparison.OrdinalIgnoreCase);
                case 3: // ポニーテール (Kiriha27)
                    return string.Equals(partId, "bangs", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "side", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "wisp", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "tail", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "ahoge", StringComparison.OrdinalIgnoreCase);
                case 4: // お団子ポニー (Odango)
                    return string.Equals(partId, "bangs", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "side", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "wisp", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "back_hair", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "tail", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "bun", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "ahoge", StringComparison.OrdinalIgnoreCase);
                case 5: // クラゲロング (Kurage)
                    return string.Equals(partId, "bangs", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "side", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "wisp", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "hair_ear", StringComparison.OrdinalIgnoreCase);
                case 6: // くせ毛ボブ (Kusekke)
                    return string.Equals(partId, "bangs", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "side", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "ornament", StringComparison.OrdinalIgnoreCase);
                case 7: // さらさらショート (Sarasara)
                    return string.Equals(partId, "bangs", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "side", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "ornament", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "hair_hairpin", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "hair_ear", StringComparison.OrdinalIgnoreCase);
                default: // デフォルト (Milltina)
                    return string.Equals(partId, "bangs", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "side", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "wisp", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "tail", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(partId, "ornament", StringComparison.OrdinalIgnoreCase);
            }
        }

        private void RefreshBodyVariantVisuals()
        {
            if (bodyVariantButtons == null) return;
            int highlighted = _pendingBlackoutVariantIndex >= 0 ? _pendingBlackoutVariantIndex : ActiveBodyVariantIndex;
            for (int i = 0; i < bodyVariantButtons.Length; i++)
            {
                bool active = i == highlighted;
                BodyVariantButtonRefs b = bodyVariantButtons[i];
                if (b.background != null) b.background.color = active ? slotActiveBg : slotInactiveBg;
                if (b.border != null) b.border.color = active ? slotActiveBorder : slotInactiveBorder;
                if (b.label != null) b.label.color = active ? slotActiveText : slotInactiveText;
            }
        }

        private void BindListeners()
        {
            if (_listenersBound) return;
            _listenersBound = true;

            if (outfitPresetSlots != null)
            {
                for (int i = 0; i < outfitPresetSlots.Length; i++)
                {
                    int idx = i;
                    if (outfitPresetSlots[i].button != null)
                        outfitPresetSlots[i].button.onClick.AddListener(() => SelectOutfitPreset(idx));
                }
            }

            if (outfitPartChips != null)
            {
                for (int i = 0; i < outfitPartChips.Length; i++)
                {
                    int idx = i;
                    if (outfitPartChips[i].button != null)
                        outfitPartChips[i].button.onClick.AddListener(() => ToggleOutfitPart(idx));
                }
            }

            if (hairPresetSlots != null)
            {
                for (int i = 0; i < hairPresetSlots.Length; i++)
                {
                    int idx = i;
                    if (hairPresetSlots[i].button != null)
                        hairPresetSlots[i].button.onClick.AddListener(() => SelectHairPreset(idx));
                }
            }

            if (hairPartChips != null)
            {
                for (int i = 0; i < hairPartChips.Length; i++)
                {
                    int idx = i;
                    if (hairPartChips[i].button != null)
                        hairPartChips[i].button.onClick.AddListener(() => ToggleHairPart(idx));
                }
            }

            if (bodyVariantButtons != null)
            {
                for (int i = 0; i < bodyVariantButtons.Length; i++)
                {
                    int idx = i;
                    if (bodyVariantButtons[i].button != null)
                        bodyVariantButtons[i].button.onClick.AddListener(() => SelectBodyVariant(idx, allowBlackout: true));
                }
            }

            if (hairColorTab.button != null)
                hairColorTab.button.onClick.AddListener(() => SelectColorTarget(ColorEditTarget.Hair));
            if (eyeColorTab.button != null)
                eyeColorTab.button.onClick.AddListener(() => SelectColorTarget(ColorEditTarget.Eye));

            if (hairColorWheel != null)
                hairColorWheel.OnHairHsvChanged += HandleWheelHsvChanged;
        }

        [Serializable]
        public struct SavedPartStateEntry
        {
            public string partId;
            public bool active;
        }

        [Serializable]
        public class CharacterAppearanceSaveSnapshot
        {
            public int bodyVariantIndex;
            public int outfitPresetIndex;
            public int hairPresetIndex;
            public int activeColorTarget;
            public bool isHairColorDefault = true;
            public float hairHue = 0.58f;
            public float hairSat = 0f;
            public float hairVal = 1f;
            public bool isEyeColorDefault = true;
            public float eyeHue = 0.911f;
            public float eyeSat = 0.536f;
            public float eyeVal = 0.485f;
            public SavedPartStateEntry[] outfitParts = Array.Empty<SavedPartStateEntry>();
            public SavedPartStateEntry[] hairParts = Array.Empty<SavedPartStateEntry>();
        }

        public CharacterAppearanceSaveSnapshot CaptureSaveSnapshot()
        {
            var snap = new CharacterAppearanceSaveSnapshot
            {
                bodyVariantIndex = ActiveBodyVariantIndex,
                outfitPresetIndex = ActiveOutfitPresetIndex,
                hairPresetIndex = ActiveHairPresetIndex,
                activeColorTarget = (int)ActiveColorTarget,
                isHairColorDefault = IsHairColorDefault,
                hairHue = _hairHue,
                hairSat = _hairSat,
                hairVal = _hairVal,
                isEyeColorDefault = IsEyeColorDefault,
                eyeHue = _eyeHue,
                eyeSat = _eyeSat,
                eyeVal = _eyeVal
            };

            if (_outfitPartBindings != null && _outfitPartBindings.Length > 0)
            {
                EnsureSavedTopsLockArray();
                int presetIdx = (_savedTopsActiveBeforeSceneLock != null && _savedTopsActiveBeforeSceneLock.Length > 0)
                    ? Mathf.Clamp(ActiveOutfitPresetIndex, 0, _savedTopsActiveBeforeSceneLock.Length - 1)
                    : 0;
                var list = new List<SavedPartStateEntry>(_outfitPartBindings.Length);
                for (int i = 0; i < _outfitPartBindings.Length; i++)
                {
                    string pid = _outfitPartBindings[i].partId;
                    if (!string.IsNullOrEmpty(pid))
                    {
                        bool activeToSave = IsOutfitPartLockedDisabled(pid) &&
                                            _savedTopsActiveBeforeSceneLock != null &&
                                            presetIdx < _savedTopsActiveBeforeSceneLock.Length
                            ? _savedTopsActiveBeforeSceneLock[presetIdx]
                            : _outfitPartBindings[i].currentActive;
                        list.Add(new SavedPartStateEntry { partId = pid, active = activeToSave });
                    }
                }
                snap.outfitParts = list.ToArray();
            }

            if (_hairPartBindings != null && _hairPartBindings.Length > 0)
            {
                var list = new List<SavedPartStateEntry>(_hairPartBindings.Length);
                for (int i = 0; i < _hairPartBindings.Length; i++)
                {
                    if (!string.IsNullOrEmpty(_hairPartBindings[i].partId))
                        list.Add(new SavedPartStateEntry { partId = _hairPartBindings[i].partId, active = _hairPartBindings[i].currentActive });
                }
                snap.hairParts = list.ToArray();
            }

            return snap;
        }

        public void ApplySaveSnapshot(CharacterAppearanceSaveSnapshot snap)
        {
            if (snap == null) return;

            SelectBodyVariant(Mathf.Clamp(snap.bodyVariantIndex, 0, VariantOrder.Length - 1), allowBlackout: false);
            SelectOutfitPreset(Mathf.Max(0, snap.outfitPresetIndex));
            SelectHairPreset(Mathf.Max(0, snap.hairPresetIndex));

            if (snap.outfitParts != null && _outfitPartBindings != null)
            {
                for (int s = 0; s < snap.outfitParts.Length; s++)
                {
                    string pid = snap.outfitParts[s].partId;
                    for (int i = 0; i < _outfitPartBindings.Length; i++)
                    {
                        if (string.Equals(_outfitPartBindings[i].partId, pid, StringComparison.OrdinalIgnoreCase) && _outfitPartBindings[i].HasTargets)
                        {
                            if (IsOutfitPartLockedDisabled(pid))
                            {
                                EnsureSavedTopsLockArray();
                                int activeIdx = Mathf.Clamp(ActiveOutfitPresetIndex, 0, _savedTopsActiveBeforeSceneLock.Length - 1);
                                _savedTopsActiveBeforeSceneLock[activeIdx] = snap.outfitParts[s].active;
                                SetPartGroupActiveInternal(_outfitPartBindings[i], false);
                            }
                            else
                            {
                                SetPartGroupActiveInternal(_outfitPartBindings[i], snap.outfitParts[s].active);
                            }
                            break;
                        }
                    }
                }
            }

            if (snap.hairParts != null && _hairPartBindings != null)
            {
                for (int s = 0; s < snap.hairParts.Length; s++)
                {
                    string pid = snap.hairParts[s].partId;
                    for (int i = 0; i < _hairPartBindings.Length; i++)
                    {
                        if (string.Equals(_hairPartBindings[i].partId, pid, StringComparison.OrdinalIgnoreCase) && _hairPartBindings[i].HasTargets)
                        {
                            SetPartGroupActiveInternal(_hairPartBindings[i], snap.hairParts[s].active);
                            break;
                        }
                    }
                }
            }

            ReapplyAllCurrentPartStates();
            SyncCoupledPartBlendShapes();
            RefreshPartChipVisuals(outfitPartChips, _outfitPartBindings, outfitChipRow1, outfitChipRow2, outfitChipRow3, outfitChipRow4);
            RefreshPartChipVisuals(hairPartChips, _hairPartBindings, hairChipRow1, hairChipRow2);

            if (snap.isHairColorDefault) ResetHairColor();
            else SetHairColorHsv(snap.hairHue, snap.hairSat, snap.hairVal, isDefault: false);

            if (snap.isEyeColorDefault) ResetEyeColor();
            else SetEyeColorHsv(snap.eyeHue, snap.eyeSat, snap.eyeVal, isDefault: false);

            ColorEditTarget target = snap.activeColorTarget == (int)ColorEditTarget.Eye ? ColorEditTarget.Eye : ColorEditTarget.Hair;
            SelectColorTarget(target);
        }

#if UNITY_EDITOR
        public void EditorBindReferences(
            PresetSlotRefs[] outfitSlots,
            PartChipRefs[] outfitChips,
            RectTransform outfitRow1,
            RectTransform outfitRow2,
            PresetSlotRefs[] hairSlots,
            PartChipRefs[] hairChips,
            RectTransform hairRow1,
            RectTransform hairRow2,
            BodyVariantButtonRefs[] bodyBtns,
            HairColorWheelControl wheel,
            ColorTargetTabRefs hairTab = default,
            ColorTargetTabRefs eyeTab = default,
            Texture2D irisMask = null,
            Color defaultEyeRgb = default,
            Vector3 defaultEyeHsv = default,
            RectTransform outfitRow3 = null,
            RectTransform outfitRow4 = null)
        {
            outfitPresetSlots = outfitSlots;
            outfitPartChips = outfitChips;
            outfitChipRow1 = outfitRow1;
            outfitChipRow2 = outfitRow2;
            outfitChipRow3 = outfitRow3;
            outfitChipRow4 = outfitRow4;
            hairPresetSlots = hairSlots;
            hairPartChips = hairChips;
            hairChipRow1 = hairRow1;
            hairChipRow2 = hairRow2;
            bodyVariantButtons = bodyBtns;
            hairColorWheel = wheel;
            hairColorTab = hairTab;
            eyeColorTab = eyeTab;
            if (irisMask != null)
                eyeColorMask = irisMask;
            if (defaultEyeRgb.a > 0.01f)
                defaultEyePreviewSwatch = defaultEyeRgb;
            if (defaultEyeHsv.sqrMagnitude > 1e-4f)
            {
                defaultEyeHue = Mathf.Repeat(defaultEyeHsv.x, 1f);
                defaultEyeSat = Mathf.Clamp01(defaultEyeHsv.y);
                defaultEyeVal = Mathf.Clamp01(defaultEyeHsv.z);
            }
        }

        public void EditorBindShaderVariantCollection(ShaderVariantCollection svc)
        {
            appearanceShaderVariants = svc;
        }
#endif
    }
}
