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

        private static readonly int IdMainTex = Shader.PropertyToID("_MainTex");
        private static readonly int IdFaceDilate = Shader.PropertyToID("_FaceDilate");
        private static readonly int IdOutlineColor = Shader.PropertyToID("_OutlineColor");
        private static readonly int IdOutlineWidth = Shader.PropertyToID("_OutlineWidth");
        private static readonly int IdOutlineSoftness = Shader.PropertyToID("_OutlineSoftness");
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
        [SerializeField] private float vrVerticalOffsetMeters = -0.46f;
        [SerializeField] private float vrPitchDegrees = 23f;
        [SerializeField] private float vrCanvasScale = 0.00122f;
        [SerializeField] private float vrMaxBoxWidthPx = 860f;
        [SerializeField] private float pcBottomMarginPx = 38f;
        [SerializeField] private float maxBoxWidthPx = 1120f;
        [SerializeField] private float fontSizePx = 32f;
        [SerializeField] private Color textColor = new Color(0.99f, 0.99f, 1.0f, 1.0f);
        [SerializeField] private Color outlineColor = new Color(0.03f, 0.035f, 0.05f, 0.96f);
        [SerializeField] private float outlineWidth = 0.16f;
        [SerializeField] private float faceDilate = 0.09f;
        [SerializeField] private float outlineSoftness = 0.04f;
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
                Canvas vrCanvas = _vrCanvasGo.GetComponent<Canvas>();
                bool channelsOk = vrCanvas != null &&
                    (vrCanvas.additionalShaderChannels & (AdditionalCanvasShaderChannels.TexCoord1 | AdditionalCanvasShaderChannels.Normal))
                        == (AdditionalCanvasShaderChannels.TexCoord1 | AdditionalCanvasShaderChannels.Normal);
                Material tMat = _vrSubtitleText.fontSharedMaterial;
                Texture atlasTex = tMat != null && tMat.HasProperty(IdMainTex) ? tMat.GetTexture(IdMainTex) : null;
                return channelsOk &&
                       tMat != null && tMat.shader != null &&
                       atlasTex != null &&
                       (_vrSubtitleText.font == null || atlasTex == _vrSubtitleText.font.atlasTexture) &&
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
            DestroyRuntimeCanvases();
            DestroyMaterialSafe(ref _runtimePcTmpMat);
            DestroyMaterialSafe(ref _runtimeVrTmpOverlayMat);
            foreach (var kv in _runtimeSubMeshMats)
            {
                Material m = kv.Value;
                DestroyMaterialSafe(ref m);
            }
            _runtimeSubMeshMats.Clear();
        }

        /// <summary>
        /// Safely destroys the dynamically generated PC/VR subtitle canvases (used by OnDestroy and EditMode diagnostics).
        /// </summary>
        public void DestroyRuntimeCanvases()
        {
            if (_pcCanvasGo != null)
            {
                if (Application.isPlaying) Destroy(_pcCanvasGo);
                else DestroyImmediate(_pcCanvasGo);
                _pcCanvasGo = null;
            }
            if (_vrCanvasGo != null)
            {
                if (Application.isPlaying) Destroy(_vrCanvasGo);
                else DestroyImmediate(_vrCanvasGo);
                _vrCanvasGo = null;
            }
            _pcTextRt = null;
            _pcSubtitleText = null;
            _vrTextRt = null;
            _vrSubtitleText = null;
            _lastDisplayedRaw = string.Empty;
            CurrentClipId = string.Empty;
            CurrentDisplayedText = string.Empty;
            IsVisible = false;
        }

        private static void DestroyExistingNamedChildren(Transform parent, string childName)
        {
            if (parent == null) return;
            for (int i = parent.childCount - 1; i >= 0; i--)
            {
                Transform ch = parent.GetChild(i);
                if (ch != null && string.Equals(ch.name, childName, StringComparison.Ordinal))
                {
                    if (Application.isPlaying) Destroy(ch.gameObject);
                    else DestroyImmediate(ch.gameObject);
                }
            }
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
            if (DemoEditionPolicy.IsDemoEdition)
            {
                HideImmediate();
                return;
            }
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
            vrMaxBoxWidthPx = 860f;
            fontSizePx = 32f;
            vrDistanceMeters = 0.95f;
            vrVerticalOffsetMeters = -0.46f;
            vrPitchDegrees = 23f;
            vrCanvasScale = 0.00122f;
            outlineWidth = 0.16f;
            faceDilate = 0.09f;
            outlineSoftness = 0.04f;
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
                DestroyExistingNamedChildren(transform, "VoiceSubtitleHud_PC");
                _pcCanvasGo = new GameObject("VoiceSubtitleHud_PC");
                _pcCanvasGo.hideFlags = HideFlags.DontSave;
                _pcCanvasGo.transform.SetParent(transform, false);

                Canvas c = _pcCanvasGo.AddComponent<Canvas>();
                c.renderMode = RenderMode.ScreenSpaceOverlay;
                c.sortingOrder = sortingOrder;
                c.additionalShaderChannels |= AdditionalCanvasShaderChannels.TexCoord1 | AdditionalCanvasShaderChannels.Normal | AdditionalCanvasShaderChannels.Tangent;

                CanvasScaler scaler = _pcCanvasGo.AddComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1920f, 1080f);
                scaler.matchWidthOrHeight = 0.5f;

                BuildSubtitleText(_pcCanvasGo.transform, maxBoxWidthPx, bottomMarginPx: pcBottomMarginPx, applyVrOverlay: false, out _pcTextRt, out _pcSubtitleText);
                _pcCanvasGo.SetActive(false);
            }

            if (_vrCanvasGo == null)
            {
                if (targetCamera == null)
                    targetCamera = Camera.main;

                if (targetCamera != null)
                {
                    DestroyExistingNamedChildren(targetCamera.transform, "VoiceSubtitleHud_VR");
                    float vrBoxWidth = Mathf.Clamp(vrMaxBoxWidthPx > 100f ? vrMaxBoxWidthPx : 860f, 360f, maxBoxWidthPx);
                    _vrCanvasGo = new GameObject("VoiceSubtitleHud_VR");
                    _vrCanvasGo.hideFlags = HideFlags.DontSave;
                    _vrCanvasGo.transform.SetParent(targetCamera.transform, false);
                    _vrCanvasGo.transform.localPosition = new Vector3(0f, vrVerticalOffsetMeters, vrDistanceMeters);
                    _vrCanvasGo.transform.localRotation = Quaternion.Euler(vrPitchDegrees, 0f, 0f);
                    _vrCanvasGo.transform.localScale = Vector3.one * vrCanvasScale;

                    Canvas c = _vrCanvasGo.AddComponent<Canvas>();
                    c.renderMode = RenderMode.WorldSpace;
                    c.worldCamera = targetCamera;
                    c.sortingOrder = sortingOrder;
                    // Required by TextMeshPro/Distance Field Overlay in perspective WorldSpace VR:
                    // without Normal, TMP's _PerspectiveFilter collapses SDF scale by (1 - 0.875) = 8x blur/crush.
                    c.additionalShaderChannels |= AdditionalCanvasShaderChannels.TexCoord1 | AdditionalCanvasShaderChannels.Normal | AdditionalCanvasShaderChannels.Tangent;

                    RectTransform crt = _vrCanvasGo.GetComponent<RectTransform>();
                    crt.pivot = new Vector2(0.5f, 0f);
                    crt.sizeDelta = new Vector2(vrBoxWidth, 220f);

                    BuildSubtitleText(_vrCanvasGo.transform, vrBoxWidth, bottomMarginPx: 0f, applyVrOverlay: true, out _vrTextRt, out _vrSubtitleText);
                    _vrCanvasGo.SetActive(false);
                }
            }
        }

        private void BuildSubtitleText(
            Transform parent,
            float boxWidthPx,
            float bottomMarginPx,
            bool applyVrOverlay,
            out RectTransform txtRt,
            out TMP_Text subText)
        {
            var txtGo = new GameObject("SubtitleText", typeof(RectTransform), typeof(TextMeshProUGUI));
            txtGo.hideFlags = HideFlags.DontSave;
            txtGo.transform.SetParent(parent, false);
            txtRt = txtGo.GetComponent<RectTransform>();
            txtRt.anchorMin = new Vector2(0.5f, 0f);
            txtRt.anchorMax = new Vector2(0.5f, 0f);
            txtRt.pivot = new Vector2(0.5f, 0f);
            txtRt.anchoredPosition = new Vector2(0f, bottomMarginPx);
            txtRt.sizeDelta = new Vector2(boxWidthPx, 200f);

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
            {
                SyncLiveFontAtlasTexture(_runtimePcTmpMat, tmp != null ? tmp.font : null);
                return _runtimePcTmpMat;
            }

            Material baseMat = tmp != null && tmp.font != null ? tmp.font.material : null;
            if (baseMat != null)
            {
                _runtimePcTmpMat = new Material(baseMat)
                {
                    name = "VoiceSubtitleHud_PcTmp_Runtime",
                    hideFlags = HideFlags.DontSave
                };
                SyncLiveFontAtlasTexture(_runtimePcTmpMat, tmp != null ? tmp.font : null);
                ApplySubtitleLegibilityStyle(_runtimePcTmpMat);
            }
            return _runtimePcTmpMat;
        }

        private Material ResolveVrTmpOverlayMaterial(TMP_Text tmp)
        {
            if (_runtimeVrTmpOverlayMat != null)
            {
                SyncLiveFontAtlasTexture(_runtimeVrTmpOverlayMat, tmp != null ? tmp.font : null);
                return _runtimeVrTmpOverlayMat;
            }

            // Always clone the live TMP_FontAsset material so _MainTex and SDF atlas metrics
            // (_TextureWidth, _TextureHeight, _GradientScale, _ScaleRatioA/B/C) are guaranteed
            // to match the active dynamic font atlas (never broken by a stale .mat sub-asset fileID).
            // Use the serialized vrOverlayTmpMaterial's shader first so Unity builds never strip
            // "TextMeshPro/Distance Field Overlay".
            Shader overlayShader = ResolveVrOverlayTmpShader();
            Material baseMat = tmp != null && tmp.font != null && tmp.font.material != null
                ? tmp.font.material
                : vrOverlayTmpMaterial;

            if (baseMat != null && overlayShader != null)
            {
                _runtimeVrTmpOverlayMat = new Material(baseMat)
                {
                    name = "VoiceSubtitleHud_VrOverlayTmp_Runtime",
                    hideFlags = HideFlags.DontSave,
                    shader = overlayShader,
                    renderQueue = VrOverlayTmpRenderQueue
                };
                SyncLiveFontAtlasTexture(_runtimeVrTmpOverlayMat, tmp != null ? tmp.font : null);
                ApplySubtitleLegibilityStyle(_runtimeVrTmpOverlayMat);
            }
            return _runtimeVrTmpOverlayMat;
        }

        private Shader ResolveVrOverlayTmpShader()
        {
            if (vrOverlayTmpMaterial != null && vrOverlayTmpMaterial.shader != null &&
                string.Equals(vrOverlayTmpMaterial.shader.name, OverlayTmpShaderName, StringComparison.Ordinal))
            {
                return vrOverlayTmpMaterial.shader;
            }
            return Shader.Find(OverlayTmpShaderName);
        }

        private static void SyncLiveFontAtlasTexture(Material mat, TMP_FontAsset fontAsset)
        {
            if (mat == null || fontAsset == null || !mat.HasProperty(IdMainTex))
                return;
            Texture liveAtlas = fontAsset.atlasTexture;
            if (liveAtlas != null && mat.GetTexture(IdMainTex) != liveAtlas)
                mat.SetTexture(IdMainTex, liveAtlas);
        }

        private void ApplySubtitleLegibilityStyle(Material mat)
        {
            if (mat == null) return;
            // Slightly dilate face outward so the SDF outline grows outward instead of eating
            // inward into thin Japanese Kanji strokes (where peak SDF alpha is ~0.66).
            if (mat.HasProperty(IdFaceDilate)) mat.SetFloat(IdFaceDilate, faceDilate);

            mat.EnableKeyword("OUTLINE_ON");
            if (mat.HasProperty(IdOutlineColor)) mat.SetColor(IdOutlineColor, outlineColor);
            if (mat.HasProperty(IdOutlineWidth)) mat.SetFloat(IdOutlineWidth, outlineWidth);
            if (mat.HasProperty(IdOutlineSoftness)) mat.SetFloat(IdOutlineSoftness, outlineSoftness);

            mat.EnableKeyword("UNDERLAY_ON");
            if (mat.HasProperty(IdUnderlayColor)) mat.SetColor(IdUnderlayColor, new Color(0f, 0f, 0f, 0.60f));
            if (mat.HasProperty(IdUnderlayOffsetX)) mat.SetFloat(IdUnderlayOffsetX, 0f);
            if (mat.HasProperty(IdUnderlayOffsetY)) mat.SetFloat(IdUnderlayOffsetY, -0.45f);
            if (mat.HasProperty(IdUnderlayDilate)) mat.SetFloat(IdUnderlayDilate, 0.08f);
            if (mat.HasProperty(IdUnderlaySoftness)) mat.SetFloat(IdUnderlaySoftness, 0.25f);
        }

        /// <summary>
        /// Ensures any TMP_SubMeshUI created for fallback glyphs (e.g. heart symbol ♡ or foreign scripts)
        /// receives the same legibility outline/shadow style and (in VR) ZTest-Always Overlay queue 3991.
        /// </summary>
        private void SyncSubMeshMaterials(TMP_Text tmp, bool applyVrOverlay)
        {
            if (tmp == null) return;
            if (applyVrOverlay && _runtimeVrTmpOverlayMat != null)
                SyncLiveFontAtlasTexture(_runtimeVrTmpOverlayMat, tmp.font);

            tmp.ForceMeshUpdate();
            TMP_SubMeshUI[] subMeshes = tmp.GetComponentsInChildren<TMP_SubMeshUI>(true);
            if (subMeshes == null || subMeshes.Length == 0) return;

            Shader overlayTmpShader = applyVrOverlay ? ResolveVrOverlayTmpShader() : null;

            for (int i = 0; i < subMeshes.Length; i++)
            {
                TMP_SubMeshUI sm = subMeshes[i];
                if (sm == null) continue;
                Material src = sm.sharedMaterial != null ? sm.sharedMaterial : (sm.fontAsset != null ? sm.fontAsset.material : null);
                if (src == null) continue;
                if (_runtimeSubMeshMats.ContainsValue(src))
                {
                    SyncLiveFontAtlasTexture(src, sm.fontAsset);
                    continue;
                }

                if (!_runtimeSubMeshMats.TryGetValue(src, out Material clone) || clone == null)
                {
                    clone = new Material(src)
                    {
                        hideFlags = HideFlags.DontSave
                    };
                    if (applyVrOverlay && overlayTmpShader != null)
                    {
                        clone.shader = overlayTmpShader;
                        clone.renderQueue = VrOverlayTmpRenderQueue;
                    }
                    SyncLiveFontAtlasTexture(clone, sm.fontAsset);
                    ApplySubtitleLegibilityStyle(clone);
                    _runtimeSubMeshMats[src] = clone;
                }
                else
                {
                    SyncLiveFontAtlasTexture(clone, sm.fontAsset);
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
