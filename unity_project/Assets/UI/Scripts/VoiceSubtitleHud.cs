using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR;
using VRGame.Lipsync;

namespace VRGame.UI
{
    /// <summary>
    /// Text-only (no background box/window) dual PC (ScreenSpaceOverlay, bottom-center) and OpenXR VR
    /// (Camera-attached WorldSpace ZTest-Always overlay at the bottom of view) voice subtitle HUD
    /// synchronized with CharacterFaceExpressionController.ActiveClip.
    /// Layer ordering (Back -> Front):
    ///   3D in-game objects (&lt;= 3002) &lt; VoiceSubtitleHud (VR queue 3991, sortingOrder 4000)
    ///   &lt; SettingsMenuUI (VR queue 4000, sortingOrder 5000) &lt; VR Pointer/Controllers/Guide (4005..4012, 5500..6000)
    ///   &lt; ClimaxCountdownHud (4100/4101, 9500) &lt; SceneTransitionFader (4500, 32000).
    /// Reads separate external subtitle JSONs via VoiceSubtitleManager (Localization/subtitles/&lt;lang&gt;.json).
    /// Uses SDF outline + soft drop shadow on cloned runtime TMP materials so text stays legible against
    /// both bright and dark scenes without any background window.
    /// </summary>
    [DefaultExecutionOrder(12750)]
    public class VoiceSubtitleHud : MonoBehaviour
    {
        public const string OverlayTmpShaderName = "TextMeshPro/Distance Field Overlay";
        // Strictly above all 3D scene objects (<= 3002) and strictly behind SettingsMenuUI (4000) & VR Controller UI (4005..4012)
        public const int VrOverlayTmpRenderQueue = 3991;
        public const int DefaultSortingOrder = 4000; // Strictly behind SettingsMenuUI (5000) & VrControllerGuideUi (6000)

        private static readonly int IdOutlineColor = Shader.PropertyToID("_OutlineColor");
        private static readonly int IdOutlineWidth = Shader.PropertyToID("_OutlineWidth");
        private static readonly int IdUnderlayColor = Shader.PropertyToID("_UnderlayColor");
        private static readonly int IdUnderlayOffsetX = Shader.PropertyToID("_UnderlayOffsetX");
        private static readonly int IdUnderlayOffsetY = Shader.PropertyToID("_UnderlayOffsetY");
        private static readonly int IdUnderlayDilate = Shader.PropertyToID("_UnderlayDilate");
        private static readonly int IdUnderlaySoftness = Shader.PropertyToID("_UnderlaySoftness");

        [Header("References")]
        [SerializeField] private Camera targetCamera;
        [SerializeField] private CharacterFaceExpressionController faceController;
        [SerializeField] private AdvancedSettingsController advancedSettings;
        [SerializeField] private TMP_FontAsset subtitleFont;
        [SerializeField] private Material vrOverlayGraphicMaterial;
        [SerializeField] private Material vrOverlayTmpMaterial;

        [Header("Layout & Visuals")]
        [SerializeField] private float vrDistanceMeters = 0.95f;
        [SerializeField] private float vrVerticalOffsetMeters = -0.32f;
        [SerializeField] private float vrPitchDegrees = 14f;
        [SerializeField] private float vrCanvasScale = 0.00072f;
        [SerializeField] private float pcBottomMarginPx = 38f;
        [SerializeField] private float maxBoxWidthPx = 1120f;
        [SerializeField] private float fontSizePx = 32f;
        [SerializeField] private Color textColor = new Color(0.99f, 0.99f, 1.0f, 1.0f);
        [SerializeField] private Color outlineColor = new Color(0.03f, 0.035f, 0.05f, 0.96f);
        [SerializeField] private float outlineWidth = 0.18f;
        [SerializeField] private int sortingOrder = DefaultSortingOrder;

        private GameObject _pcCanvasGo;
        private RectTransform _pcTextRt;
        private TMP_Text _pcSubtitleText;

        private GameObject _vrCanvasGo;
        private RectTransform _vrTextRt;
        private TMP_Text _vrSubtitleText;

        private Material _runtimePcTmpMat;
        private Material _runtimeVrTmpOverlayMat;
        private readonly Dictionary<Material, Material> _runtimeSubMeshMats = new Dictionary<Material, Material>();

        private bool _subtitlesEnabled = true;
        private string _lastDisplayedRaw = string.Empty;
        private bool _lastVrMode;
        private AdvancedSettingsController _subscribedAdvancedSettings;

        public bool SubtitlesEnabled => _subtitlesEnabled;
        public bool IsVisible { get; private set; }
        public string CurrentClipId { get; private set; } = string.Empty;
        public string CurrentDisplayedText { get; private set; } = string.Empty;
        public int ActiveSortingOrder => sortingOrder;
        public int VrTmpRenderQueue => _vrSubtitleText != null && _vrSubtitleText.fontSharedMaterial != null ? _vrSubtitleText.fontSharedMaterial.renderQueue : -1;
        public Vector2 PcBoxAnchorMin => _pcTextRt != null ? _pcTextRt.anchorMin : Vector2.zero;
        public float VrLocalY => _vrCanvasGo != null ? _vrCanvasGo.transform.localPosition.y : 0f;

        public bool HasWindowBackground
        {
            get
            {
                bool pcHasImg = _pcCanvasGo != null && _pcCanvasGo.GetComponentInChildren<Image>(true) != null;
                bool vrHasImg = _vrCanvasGo != null && _vrCanvasGo.GetComponentInChildren<Image>(true) != null;
                return pcHasImg || vrHasImg;
            }
        }

        public bool HasVrOverlayAlwaysOnTop
        {
            get
            {
                if (_vrCanvasGo == null || _vrSubtitleText == null || HasWindowBackground)
                    return false;
                Material tMat = _vrSubtitleText.fontSharedMaterial;
                return tMat != null && tMat.shader != null &&
                       string.Equals(tMat.shader.name, OverlayTmpShaderName, StringComparison.Ordinal) &&
                       tMat.renderQueue == VrOverlayTmpRenderQueue &&
                       tMat.renderQueue > 3500 &&
                       tMat.renderQueue < SettingsMenuInputAndPlacement.VrOverlayRenderQueue;
            }
        }

        private void Awake()
        {
            ResolveReferencesIfNeeded();
            EnsureCanvases();
            HideImmediate();
        }

        private void OnEnable()
        {
            ResolveReferencesIfNeeded();
            VoiceSubtitleManager.OnSubtitlesReloaded += HandleSubtitlesReloaded;
            UiLocalizationManager.OnLocalizationReloaded += HandleSubtitlesReloaded;
            BindAdvancedSettingsIfNeeded();
            StepSubtitleSync(vrActiveOverride: null);
        }

        private void OnDisable()
        {
            VoiceSubtitleManager.OnSubtitlesReloaded -= HandleSubtitlesReloaded;
            UiLocalizationManager.OnLocalizationReloaded -= HandleSubtitlesReloaded;
            UnbindAdvancedSettings();
            HideImmediate();
        }

        private void OnDestroy()
        {
            UnbindAdvancedSettings();
            DestroyMaterialSafe(ref _runtimePcTmpMat);
            DestroyMaterialSafe(ref _runtimeVrTmpOverlayMat);
            foreach (var kv in _runtimeSubMeshMats)
            {
                Material m = kv.Value;
                DestroyMaterialSafe(ref m);
            }
            _runtimeSubMeshMats.Clear();
        }

        private void LateUpdate()
        {
            if (!Application.isPlaying)
                return;
            StepSubtitleSync(vrActiveOverride: null);
        }

        public void SetSubtitlesEnabled(bool enabled)
        {
            _subtitlesEnabled = enabled;
            if (!_subtitlesEnabled)
                HideImmediate();
            else
                StepSubtitleSync(vrActiveOverride: null);
        }

        /// <summary>
        /// Synchronizes text-only subtitle HUD visibility and content with the currently speaking voice clip.
        /// Public so automated EditMode verification can test PC/VR/language switching deterministically.
        /// </summary>
        public void StepSubtitleSync(bool? vrActiveOverride = null)
        {
            ResolveReferencesIfNeeded();
            BindAdvancedSettingsIfNeeded();
            if (!_subtitlesEnabled || faceController == null || !faceController.IsSpeaking || faceController.ActiveClip == null)
            {
                HideImmediate();
                return;
            }

            string clipId = faceController.ActiveClip.clipId ?? string.Empty;
            string line = VoiceSubtitleManager.GetSubtitleText(clipId);

            if (string.IsNullOrWhiteSpace(line))
            {
                CurrentClipId = clipId;
                HideImmediate();
                return;
            }

            string speaker = VoiceSubtitleManager.SpeakerName;
            string formatted = string.IsNullOrWhiteSpace(speaker)
                ? line
                : $"<color=#F2DE9C><b>{speaker}</b></color>\n{line}";

            bool vr = vrActiveOverride.HasValue ? vrActiveOverride.Value : XRSettings.isDeviceActive;
            EnsureCanvases();

            CurrentClipId = clipId;
            CurrentDisplayedText = line;
            IsVisible = true;

            bool textChanged = !string.Equals(_lastDisplayedRaw, formatted, StringComparison.Ordinal) || _lastVrMode != vr;
            _lastDisplayedRaw = formatted;
            _lastVrMode = vr;

            if (_pcCanvasGo != null)
            {
                bool showPc = !vr;
                if (_pcCanvasGo.activeSelf != showPc)
                    _pcCanvasGo.SetActive(showPc);
                if (showPc && textChanged && _pcSubtitleText != null)
                {
                    _pcSubtitleText.text = formatted;
                    SyncSubMeshMaterials(_pcSubtitleText, applyVrOverlay: false);
                }
            }

            if (_vrCanvasGo != null)
            {
                bool showVr = vr;
                if (_vrCanvasGo.activeSelf != showVr)
                    _vrCanvasGo.SetActive(showVr);
                if (showVr && textChanged && _vrSubtitleText != null)
                {
                    _vrSubtitleText.text = formatted;
                    SyncSubMeshMaterials(_vrSubtitleText, applyVrOverlay: true);
                }
            }
        }

        public void HideImmediate()
        {
            IsVisible = false;
            CurrentDisplayedText = string.Empty;
            _lastDisplayedRaw = string.Empty;
            if (_pcCanvasGo != null && _pcCanvasGo.activeSelf) _pcCanvasGo.SetActive(false);
            if (_vrCanvasGo != null && _vrCanvasGo.activeSelf) _vrCanvasGo.SetActive(false);
        }

        public void EditorBindReferences(
            Camera cam,
            CharacterFaceExpressionController face,
            AdvancedSettingsController advanced,
            TMP_FontAsset fontAsset,
            Material overlayGraphicMat = null,
            Material overlayTmpMat = null)
        {
            targetCamera = cam;
            faceController = face;
            advancedSettings = advanced;
            subtitleFont = fontAsset;
            if (overlayGraphicMat != null) vrOverlayGraphicMaterial = overlayGraphicMat;
            if (overlayTmpMat != null) vrOverlayTmpMaterial = overlayTmpMat;
            sortingOrder = DefaultSortingOrder;
            pcBottomMarginPx = 38f;
            maxBoxWidthPx = 1120f;
            fontSizePx = 32f;
            vrDistanceMeters = 0.95f;
            vrVerticalOffsetMeters = -0.32f;
            vrPitchDegrees = 14f;
        }

        private void HandleSubtitlesReloaded()
        {
            _lastDisplayedRaw = string.Empty;
            StepSubtitleSync(vrActiveOverride: null);
        }

        private void HandleSubtitlesEnabledChanged(bool enabled)
        {
            SetSubtitlesEnabled(enabled);
        }

        private void ResolveReferencesIfNeeded()
        {
            if (targetCamera == null)
                targetCamera = Camera.main;
            if (faceController == null)
                faceController = FindFirstObjectByType<CharacterFaceExpressionController>(FindObjectsInactive.Include);
            if (advancedSettings == null)
                advancedSettings = FindFirstObjectByType<AdvancedSettingsController>(FindObjectsInactive.Include);
        }

        private void BindAdvancedSettingsIfNeeded()
        {
            if (advancedSettings == null || _subscribedAdvancedSettings == advancedSettings)
                return;
            UnbindAdvancedSettings();
            _subscribedAdvancedSettings = advancedSettings;
            _subtitlesEnabled = advancedSettings.SubtitlesEnabled;
            advancedSettings.OnSubtitlesEnabledChanged += HandleSubtitlesEnabledChanged;
        }

        private void UnbindAdvancedSettings()
        {
            if (_subscribedAdvancedSettings != null)
            {
                _subscribedAdvancedSettings.OnSubtitlesEnabledChanged -= HandleSubtitlesEnabledChanged;
                _subscribedAdvancedSettings = null;
            }
        }

        private void EnsureCanvases()
        {
            UiLocalizationManager.EnsureLoaded();

            if (_pcCanvasGo == null)
            {
                _pcCanvasGo = new GameObject("VoiceSubtitleHud_PC");
                _pcCanvasGo.transform.SetParent(transform, false);

                Canvas c = _pcCanvasGo.AddComponent<Canvas>();
                c.renderMode = RenderMode.ScreenSpaceOverlay;
                c.sortingOrder = sortingOrder;

                CanvasScaler scaler = _pcCanvasGo.AddComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1920f, 1080f);
                scaler.matchWidthOrHeight = 0.5f;

                BuildSubtitleText(_pcCanvasGo.transform, bottomMarginPx: pcBottomMarginPx, applyVrOverlay: false, out _pcTextRt, out _pcSubtitleText);
                _pcCanvasGo.SetActive(false);
            }

            if (_vrCanvasGo == null)
            {
                if (targetCamera == null)
                    targetCamera = Camera.main;

                if (targetCamera != null)
                {
                    _vrCanvasGo = new GameObject("VoiceSubtitleHud_VR");
                    _vrCanvasGo.transform.SetParent(targetCamera.transform, false);
                    _vrCanvasGo.transform.localPosition = new Vector3(0f, vrVerticalOffsetMeters, vrDistanceMeters);
                    _vrCanvasGo.transform.localRotation = Quaternion.Euler(vrPitchDegrees, 0f, 0f);
                    _vrCanvasGo.transform.localScale = Vector3.one * vrCanvasScale;

                    Canvas c = _vrCanvasGo.AddComponent<Canvas>();
                    c.renderMode = RenderMode.WorldSpace;
                    c.worldCamera = targetCamera;
                    c.sortingOrder = sortingOrder;

                    RectTransform crt = _vrCanvasGo.GetComponent<RectTransform>();
                    crt.pivot = new Vector2(0.5f, 0f);
                    crt.sizeDelta = new Vector2(maxBoxWidthPx, 200f);

                    BuildSubtitleText(_vrCanvasGo.transform, bottomMarginPx: 0f, applyVrOverlay: true, out _vrTextRt, out _vrSubtitleText);
                    _vrCanvasGo.SetActive(false);
                }
            }
        }

        private void BuildSubtitleText(
            Transform parent,
            float bottomMarginPx,
            bool applyVrOverlay,
            out RectTransform txtRt,
            out TMP_Text subText)
        {
            var txtGo = new GameObject("SubtitleText", typeof(RectTransform), typeof(TextMeshProUGUI));
            txtGo.transform.SetParent(parent, false);
            txtRt = txtGo.GetComponent<RectTransform>();
            txtRt.anchorMin = new Vector2(0.5f, 0f);
            txtRt.anchorMax = new Vector2(0.5f, 0f);
            txtRt.pivot = new Vector2(0.5f, 0f);
            txtRt.anchoredPosition = new Vector2(0f, bottomMarginPx);
            txtRt.sizeDelta = new Vector2(maxBoxWidthPx, 180f);

            subText = txtGo.GetComponent<TextMeshProUGUI>();
            TMP_FontAsset resolvedFont = subtitleFont != null ? subtitleFont : TMP_Settings.defaultFontAsset;
            if (resolvedFont != null)
                subText.font = resolvedFont;
            subText.fontSize = fontSizePx;
            subText.color = textColor;
            subText.alignment = TextAlignmentOptions.Bottom;
            subText.textWrappingMode = TextWrappingModes.Normal;
            subText.overflowMode = TextOverflowModes.Overflow;
            subText.richText = true;
            subText.raycastTarget = false;
            subText.text = string.Empty;

            Material mat = applyVrOverlay ? ResolveVrTmpOverlayMaterial(subText) : ResolvePcTmpMaterial(subText);
            if (mat != null)
                subText.fontSharedMaterial = mat;
        }

        private Material ResolvePcTmpMaterial(TMP_Text tmp)
        {
            if (_runtimePcTmpMat != null)
                return _runtimePcTmpMat;

            Material baseMat = tmp != null && tmp.font != null ? tmp.font.material : null;
            if (baseMat != null)
            {
                _runtimePcTmpMat = new Material(baseMat);
                ApplySubtitleLegibilityStyle(_runtimePcTmpMat);
            }
            return _runtimePcTmpMat;
        }

        private Material ResolveVrTmpOverlayMaterial(TMP_Text tmp)
        {
            if (_runtimeVrTmpOverlayMat != null)
                return _runtimeVrTmpOverlayMat;

            if (vrOverlayTmpMaterial != null)
            {
                _runtimeVrTmpOverlayMat = new Material(vrOverlayTmpMaterial);
                _runtimeVrTmpOverlayMat.renderQueue = VrOverlayTmpRenderQueue;
                ApplySubtitleLegibilityStyle(_runtimeVrTmpOverlayMat);
                return _runtimeVrTmpOverlayMat;
            }

            Shader sh = Shader.Find(OverlayTmpShaderName);
            if (sh != null && tmp != null && tmp.font != null && tmp.font.material != null)
            {
                _runtimeVrTmpOverlayMat = new Material(tmp.font.material);
                _runtimeVrTmpOverlayMat.shader = sh;
                _runtimeVrTmpOverlayMat.renderQueue = VrOverlayTmpRenderQueue;
                ApplySubtitleLegibilityStyle(_runtimeVrTmpOverlayMat);
            }
            return _runtimeVrTmpOverlayMat;
        }

        private void ApplySubtitleLegibilityStyle(Material mat)
        {
            if (mat == null) return;
            mat.EnableKeyword("OUTLINE_ON");
            if (mat.HasProperty(IdOutlineColor)) mat.SetColor(IdOutlineColor, outlineColor);
            if (mat.HasProperty(IdOutlineWidth)) mat.SetFloat(IdOutlineWidth, outlineWidth);

            mat.EnableKeyword("UNDERLAY_ON");
            if (mat.HasProperty(IdUnderlayColor)) mat.SetColor(IdUnderlayColor, new Color(0f, 0f, 0f, 0.72f));
            if (mat.HasProperty(IdUnderlayOffsetX)) mat.SetFloat(IdUnderlayOffsetX, 0f);
            if (mat.HasProperty(IdUnderlayOffsetY)) mat.SetFloat(IdUnderlayOffsetY, -0.6f);
            if (mat.HasProperty(IdUnderlayDilate)) mat.SetFloat(IdUnderlayDilate, 0.15f);
            if (mat.HasProperty(IdUnderlaySoftness)) mat.SetFloat(IdUnderlaySoftness, 0.25f);
        }

        /// <summary>
        /// Ensures any TMP_SubMeshUI created for fallback glyphs (e.g. heart symbol ♡ or foreign scripts)
        /// receives the same legibility outline/shadow style and (in VR) ZTest-Always Overlay queue 3991.
        /// </summary>
        private void SyncSubMeshMaterials(TMP_Text tmp, bool applyVrOverlay)
        {
            if (tmp == null) return;
            tmp.ForceMeshUpdate();
            TMP_SubMeshUI[] subMeshes = tmp.GetComponentsInChildren<TMP_SubMeshUI>(true);
            if (subMeshes == null || subMeshes.Length == 0) return;

            Shader overlayTmpShader = applyVrOverlay ? Shader.Find(OverlayTmpShaderName) : null;

            for (int i = 0; i < subMeshes.Length; i++)
            {
                TMP_SubMeshUI sm = subMeshes[i];
                if (sm == null) continue;
                Material src = sm.sharedMaterial != null ? sm.sharedMaterial : (sm.fontAsset != null ? sm.fontAsset.material : null);
                if (src == null) continue;
                if (_runtimeSubMeshMats.ContainsValue(src))
                    continue;

                if (!_runtimeSubMeshMats.TryGetValue(src, out Material clone) || clone == null)
                {
                    clone = new Material(src);
                    if (applyVrOverlay && overlayTmpShader != null)
                    {
                        clone.shader = overlayTmpShader;
                        clone.renderQueue = VrOverlayTmpRenderQueue;
                    }
                    ApplySubtitleLegibilityStyle(clone);
                    _runtimeSubMeshMats[src] = clone;
                }
                sm.sharedMaterial = clone;
            }
        }

        private static void DestroyMaterialSafe(ref Material mat)
        {
            if (mat == null) return;
            if (Application.isPlaying) Destroy(mat);
            else DestroyImmediate(mat);
            mat = null;
        }
    }
}
