using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR;
using VRGame.Lipsync;

namespace VRGame.UI
{
    /// <summary>
    /// Dual PC (ScreenSpaceOverlay, bottom-center) and OpenXR VR (Camera-attached WorldSpace ZTest-Always overlay
    /// at the bottom of view) voice subtitle HUD synchronized with CharacterFaceExpressionController.ActiveClip.
    /// Layer ordering (Back -> Front):
    ///   3D in-game objects (&lt;= 3002) &lt; VoiceSubtitleHud (VR queue 3990/3991, sortingOrder 4000)
    ///   &lt; SettingsMenuUI (VR queue 4000, sortingOrder 5000) &lt; VR Pointer/Controllers/Guide (4005..4012, 5500..6000)
    ///   &lt; ClimaxCountdownHud (4100/4101, 9500) &lt; SceneTransitionFader (4500, 32000).
    /// Reads separate external subtitle JSONs via VoiceSubtitleManager (Localization/subtitles/&lt;lang&gt;.json).
    /// Zero idle GPU overdraw when hidden or when active clip has an empty subtitle string.
    /// </summary>
    [DefaultExecutionOrder(12750)]
    public class VoiceSubtitleHud : MonoBehaviour
    {
        public const string OverlayUiShaderName = "VRGame/UI/WorldSpaceOverlayDefault";
        public const string OverlayTmpShaderName = "TextMeshPro/Distance Field Overlay";
        // Strictly above all 3D scene objects (<= 3002) and strictly behind SettingsMenuUI (4000) & VR Controller UI (4005..4012)
        public const int VrOverlayGraphicRenderQueue = 3990;
        public const int VrOverlayTmpRenderQueue = 3991;
        public const int DefaultSortingOrder = 4000; // Strictly behind SettingsMenuUI (5000) & VrControllerGuideUi (6000)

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
        [SerializeField] private float maxBoxWidthPx = 1040f;
        [SerializeField] private float fontSizePx = 28f;
        [SerializeField] private Color boxBgColor = new Color(0.06f, 0.065f, 0.085f, 0.78f);
        [SerializeField] private Color boxBorderColor = new Color(0.89f, 0.78f, 0.49f, 0.42f);
        [SerializeField] private Color textColor = new Color(0.98f, 0.98f, 0.99f, 1.0f);
        [SerializeField] private int sortingOrder = DefaultSortingOrder;

        private GameObject _pcCanvasGo;
        private RectTransform _pcBoxRt;
        private TMP_Text _pcSubtitleText;

        private GameObject _vrCanvasGo;
        private RectTransform _vrBoxRt;
        private Image _vrBoxBg;
        private Image _vrBoxBorder;
        private TMP_Text _vrSubtitleText;

        private Material _runtimeVrGraphicOverlayMat;
        private Material _runtimeVrTmpOverlayMat;
        private readonly System.Collections.Generic.Dictionary<Material, Material> _runtimeVrSubMeshOverlayMats =
            new System.Collections.Generic.Dictionary<Material, Material>();
        private static Sprite _cachedPillSprite;
        private static Sprite _cachedBorderSprite;

        private bool _subtitlesEnabled = true;
        private string _lastDisplayedRaw = string.Empty;
        private bool _lastVrMode;
        private AdvancedSettingsController _subscribedAdvancedSettings;

        public bool SubtitlesEnabled => _subtitlesEnabled;
        public bool IsVisible { get; private set; }
        public string CurrentClipId { get; private set; } = string.Empty;
        public string CurrentDisplayedText { get; private set; } = string.Empty;
        public int ActiveSortingOrder => sortingOrder;
        public int VrGraphicRenderQueue => _vrBoxBg != null && _vrBoxBg.material != null ? _vrBoxBg.material.renderQueue : -1;
        public int VrTmpRenderQueue => _vrSubtitleText != null && _vrSubtitleText.fontSharedMaterial != null ? _vrSubtitleText.fontSharedMaterial.renderQueue : -1;
        public Vector2 PcBoxAnchorMin => _pcBoxRt != null ? _pcBoxRt.anchorMin : Vector2.zero;
        public float VrLocalY => _vrCanvasGo != null ? _vrCanvasGo.transform.localPosition.y : 0f;

        public bool HasVrOverlayAlwaysOnTop
        {
            get
            {
                if (_vrCanvasGo == null || _vrBoxBg == null || _vrSubtitleText == null)
                    return false;
                Material gMat = _vrBoxBg.material;
                Material tMat = _vrSubtitleText.fontSharedMaterial;
                bool gOk = gMat != null && gMat.shader != null &&
                           string.Equals(gMat.shader.name, OverlayUiShaderName, StringComparison.Ordinal) &&
                           gMat.renderQueue == VrOverlayGraphicRenderQueue &&
                           gMat.renderQueue > 3500 &&
                           gMat.renderQueue < SettingsMenuInputAndPlacement.VrOverlayRenderQueue;
                bool tOk = tMat != null && tMat.shader != null &&
                           string.Equals(tMat.shader.name, OverlayTmpShaderName, StringComparison.Ordinal) &&
                           tMat.renderQueue == VrOverlayTmpRenderQueue &&
                           tMat.renderQueue > gMat.renderQueue &&
                           tMat.renderQueue < SettingsMenuInputAndPlacement.VrOverlayRenderQueue;
                return gOk && tOk;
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
            if (_runtimeVrGraphicOverlayMat != null)
            {
                if (Application.isPlaying) Destroy(_runtimeVrGraphicOverlayMat);
                else DestroyImmediate(_runtimeVrGraphicOverlayMat);
                _runtimeVrGraphicOverlayMat = null;
            }
            if (_runtimeVrTmpOverlayMat != null)
            {
                if (Application.isPlaying) Destroy(_runtimeVrTmpOverlayMat);
                else DestroyImmediate(_runtimeVrTmpOverlayMat);
                _runtimeVrTmpOverlayMat = null;
            }
            foreach (var kv in _runtimeVrSubMeshOverlayMats)
            {
                if (kv.Value == null) continue;
                if (Application.isPlaying) Destroy(kv.Value);
                else DestroyImmediate(kv.Value);
            }
            _runtimeVrSubMeshOverlayMats.Clear();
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
        /// Synchronizes subtitle HUD visibility and text with the currently speaking voice clip.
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
                    ResizeBoxToFit(_pcBoxRt, _pcSubtitleText);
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
                    ResizeBoxToFit(_vrBoxRt, _vrSubtitleText);
                    SyncVrSubMeshOverlayMaterials(_vrSubtitleText);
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
            EnsureProceduralSprites();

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

                BuildSubtitleBox(_pcCanvasGo.transform, isPcBottomAnchored: true, applyVrOverlay: false, out _pcBoxRt, out _, out _, out _pcSubtitleText);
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
                    crt.sizeDelta = new Vector2(maxBoxWidthPx + 40f, 220f);

                    BuildSubtitleBox(_vrCanvasGo.transform, isPcBottomAnchored: false, applyVrOverlay: true, out _vrBoxRt, out _vrBoxBg, out _vrBoxBorder, out _vrSubtitleText);
                    _vrCanvasGo.SetActive(false);
                }
            }
        }

        private void BuildSubtitleBox(
            Transform parent,
            bool isPcBottomAnchored,
            bool applyVrOverlay,
            out RectTransform boxRt,
            out Image bgImg,
            out Image borderImg,
            out TMP_Text subText)
        {
            var boxGo = new GameObject("SubtitleBox", typeof(RectTransform), typeof(Image));
            boxGo.transform.SetParent(parent, false);
            boxRt = boxGo.GetComponent<RectTransform>();
            if (isPcBottomAnchored)
            {
                boxRt.anchorMin = new Vector2(0.5f, 0f);
                boxRt.anchorMax = new Vector2(0.5f, 0f);
                boxRt.pivot = new Vector2(0.5f, 0f);
                boxRt.anchoredPosition = new Vector2(0f, pcBottomMarginPx);
            }
            else
            {
                // Anchor bottom-center inside VR canvas too so multi-line subtitles expand slightly upward
                // without dipping below the lower lens edge.
                boxRt.anchorMin = new Vector2(0.5f, 0f);
                boxRt.anchorMax = new Vector2(0.5f, 0f);
                boxRt.pivot = new Vector2(0.5f, 0f);
                boxRt.anchoredPosition = Vector2.zero;
            }
            boxRt.sizeDelta = new Vector2(maxBoxWidthPx, 74f);

            Material graphicOverlayMat = applyVrOverlay ? ResolveVrGraphicOverlayMaterial() : null;

            bgImg = boxGo.GetComponent<Image>();
            bgImg.sprite = _cachedPillSprite;
            bgImg.type = Image.Type.Sliced;
            bgImg.color = boxBgColor;
            bgImg.raycastTarget = false;
            if (graphicOverlayMat != null) bgImg.material = graphicOverlayMat;

            var borderGo = new GameObject("Border", typeof(RectTransform), typeof(Image));
            borderGo.transform.SetParent(boxGo.transform, false);
            RectTransform bdrRt = borderGo.GetComponent<RectTransform>();
            bdrRt.anchorMin = Vector2.zero;
            bdrRt.anchorMax = Vector2.one;
            bdrRt.offsetMin = Vector2.zero;
            bdrRt.offsetMax = Vector2.zero;
            borderImg = borderGo.GetComponent<Image>();
            borderImg.sprite = _cachedBorderSprite;
            borderImg.type = Image.Type.Sliced;
            borderImg.color = boxBorderColor;
            borderImg.raycastTarget = false;
            if (graphicOverlayMat != null) borderImg.material = graphicOverlayMat;

            var txtGo = new GameObject("SubtitleText", typeof(RectTransform), typeof(TextMeshProUGUI));
            txtGo.transform.SetParent(boxGo.transform, false);
            RectTransform txtRt = txtGo.GetComponent<RectTransform>();
            txtRt.anchorMin = Vector2.zero;
            txtRt.anchorMax = Vector2.one;
            txtRt.offsetMin = new Vector2(28f, 14f);
            txtRt.offsetMax = new Vector2(-28f, -14f);

            subText = txtGo.GetComponent<TextMeshProUGUI>();
            TMP_FontAsset resolvedFont = subtitleFont != null ? subtitleFont : TMP_Settings.defaultFontAsset;
            if (resolvedFont != null)
                subText.font = resolvedFont;
            subText.fontSize = fontSizePx;
            subText.color = textColor;
            subText.alignment = TextAlignmentOptions.Center;
            subText.textWrappingMode = TextWrappingModes.Normal;
            subText.overflowMode = TextOverflowModes.Overflow;
            subText.richText = true;
            subText.raycastTarget = false;
            subText.text = string.Empty;

            if (applyVrOverlay)
            {
                Material tmpOverlay = ResolveVrTmpOverlayMaterial(subText);
                if (tmpOverlay != null)
                    subText.fontSharedMaterial = tmpOverlay;
            }
        }

        private void ResizeBoxToFit(RectTransform boxRt, TMP_Text tmp)
        {
            if (boxRt == null || tmp == null) return;
            float maxTextWidth = Mathf.Max(200f, maxBoxWidthPx - 56f);
            Vector2 pref = tmp.GetPreferredValues(tmp.text, maxTextWidth, 240f);
            float w = Mathf.Clamp(pref.x + 64f, 240f, maxBoxWidthPx);
            float h = Mathf.Clamp(pref.y + 30f, 62f, 210f);
            boxRt.sizeDelta = new Vector2(w, h);
        }

        private Material ResolveVrGraphicOverlayMaterial()
        {
            if (_runtimeVrGraphicOverlayMat != null)
                return _runtimeVrGraphicOverlayMat;

            if (vrOverlayGraphicMaterial != null)
            {
                _runtimeVrGraphicOverlayMat = new Material(vrOverlayGraphicMaterial);
                _runtimeVrGraphicOverlayMat.renderQueue = VrOverlayGraphicRenderQueue;
                return _runtimeVrGraphicOverlayMat;
            }

            Shader sh = Shader.Find(OverlayUiShaderName);
            if (sh != null)
            {
                _runtimeVrGraphicOverlayMat = new Material(sh);
                _runtimeVrGraphicOverlayMat.renderQueue = VrOverlayGraphicRenderQueue;
            }
            return _runtimeVrGraphicOverlayMat;
        }

        private Material ResolveVrTmpOverlayMaterial(TMP_Text tmp)
        {
            if (_runtimeVrTmpOverlayMat != null)
                return _runtimeVrTmpOverlayMat;

            if (vrOverlayTmpMaterial != null)
            {
                _runtimeVrTmpOverlayMat = new Material(vrOverlayTmpMaterial);
                _runtimeVrTmpOverlayMat.renderQueue = VrOverlayTmpRenderQueue;
                return _runtimeVrTmpOverlayMat;
            }

            Shader sh = Shader.Find(OverlayTmpShaderName);
            if (sh != null && tmp != null && tmp.font != null && tmp.font.material != null)
            {
                _runtimeVrTmpOverlayMat = new Material(tmp.font.material);
                _runtimeVrTmpOverlayMat.shader = sh;
                _runtimeVrTmpOverlayMat.renderQueue = VrOverlayTmpRenderQueue;
            }
            return _runtimeVrTmpOverlayMat;
        }

        /// <summary>
        /// Ensures any TMP_SubMeshUI created for fallback glyphs (e.g. heart symbol ♡ or foreign scripts)
        /// also uses ZTest-Always Distance Field Overlay at VrOverlayTmpRenderQueue (3991), keeping all
        /// subtitle glyphs strictly in front of 3D world objects and strictly behind Menu &amp; Controller UI.
        /// </summary>
        private void SyncVrSubMeshOverlayMaterials(TMP_Text tmp)
        {
            if (tmp == null) return;
            tmp.ForceMeshUpdate();
            TMP_SubMeshUI[] subMeshes = tmp.GetComponentsInChildren<TMP_SubMeshUI>(true);
            if (subMeshes == null || subMeshes.Length == 0) return;

            Shader overlayTmpShader = Shader.Find(OverlayTmpShaderName);
            if (overlayTmpShader == null) return;

            for (int i = 0; i < subMeshes.Length; i++)
            {
                TMP_SubMeshUI sm = subMeshes[i];
                if (sm == null) continue;
                Material src = sm.sharedMaterial != null ? sm.sharedMaterial : (sm.fontAsset != null ? sm.fontAsset.material : null);
                if (src == null) continue;
                if (src.shader == overlayTmpShader && src.renderQueue == VrOverlayTmpRenderQueue)
                    continue;

                if (!_runtimeVrSubMeshOverlayMats.TryGetValue(src, out Material clone) || clone == null)
                {
                    clone = new Material(src);
                    clone.shader = overlayTmpShader;
                    clone.renderQueue = VrOverlayTmpRenderQueue;
                    _runtimeVrSubMeshOverlayMats[src] = clone;
                }
                sm.sharedMaterial = clone;
            }
        }

        private static void EnsureProceduralSprites()
        {
            if (_cachedPillSprite != null && _cachedBorderSprite != null)
                return;

            const int size = 32;
            const int r = 10;
            var fillTex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var bdrTex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var fillPx = new Color32[size * size];
            var bdrPx = new Color32[size * size];

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = Mathf.Max(0f, Mathf.Max(r - x, x - (size - 1 - r)));
                    float dy = Mathf.Max(0f, Mathf.Max(r - y, y - (size - 1 - r)));
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    float alphaFill = Mathf.Clamp01(r - dist + 0.5f);
                    float alphaInner = Mathf.Clamp01((r - 1.5f) - dist + 0.5f);
                    float alphaBorder = Mathf.Clamp01(alphaFill - alphaInner);

                    fillPx[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(alphaFill * 255f));
                    bdrPx[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(alphaBorder * 255f));
                }
            }

            fillTex.SetPixels32(fillPx);
            fillTex.Apply();
            bdrTex.SetPixels32(bdrPx);
            bdrTex.Apply();

            var border = new Vector4(r, r, r, r);
            _cachedPillSprite = Sprite.Create(fillTex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, border);
            _cachedBorderSprite = Sprite.Create(bdrTex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, border);
        }
    }
}
