using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR;

namespace VRGame.UI
{
    /// <summary>
    /// Centered circular countdown HUD for the 10-second Climax sequence, supporting BOTH
    /// Desktop PC (ScreenSpaceOverlay) and OpenXR VR (Camera-attached WorldSpace HUD).
    /// Visual style: translucent dark circle backdrop, crisp coral-red radial ring shrinking
    /// clockwise-to-zero as time counts down (10 -> 1), bold white centered integer,
    /// disappearing cleanly at 0 (zero idle GPU overdraw).
    /// </summary>
    public class ClimaxCountdownHud : MonoBehaviour
    {
        public const string OverlayUiShaderName = "VRGame/UI/WorldSpaceOverlayDefault";
        public const string OverlayTmpShaderName = "TextMeshPro/Distance Field Overlay";
        public const int VrOverlayGraphicRenderQueue = 4100; // Strictly above all 3D models & SettingsMenuUI (4000), below SceneTransitionFader (4500)
        public const int VrOverlayTmpRenderQueue = 4101;

        [Header("References")]
        [SerializeField] private Camera targetCamera;
        [SerializeField] private TMP_FontAsset countdownFont;
        [Tooltip("Serialized ZTest-Always UI overlay material (SettingsMenu_VrOverlayDefault) so Unity builds never strip VRGame/UI/WorldSpaceOverlayDefault.")]
        [SerializeField] private Material vrOverlayGraphicMaterial;
        [Tooltip("Serialized ZTest-Always TMP overlay material (NotoSansJP-Bold_SDF_VrOverlay) so Unity builds never strip TextMeshPro/Distance Field Overlay.")]
        [SerializeField] private Material vrOverlayTmpMaterial;

        [Header("Layout & Visuals")]
        [SerializeField] private float vrDistanceMeters = 0.92f;
        [SerializeField] private float vrVerticalOffsetMeters = 0.20f;
        [SerializeField] private float vrCanvasScale = 0.00095f;
        [SerializeField] private float pcTopMarginPx = 48f;
        [SerializeField] private float ringDiameterPx = 196f;
        [SerializeField] private float innerDiscDiameterPx = 148f;
        [SerializeField] private Color ringColor = new Color(0.93f, 0.29f, 0.33f, 0.98f);
        [SerializeField] private Color discColor = new Color(0.10f, 0.105f, 0.12f, 0.64f);
        [SerializeField] private Color numberColor = Color.white;
        [SerializeField] private int sortingOrder = 9500;

        private GameObject _pcCanvasGo;
        private Image _pcRingImage;
        private TMP_Text _pcNumberText;

        private GameObject _vrCanvasGo;
        private Image _vrDiscImage;
        private Image _vrRingImage;
        private TMP_Text _vrNumberText;
        private Material _runtimeVrGraphicOverlayMat;
        private Material _runtimeVrTmpOverlayMat;

        private static Sprite _cachedRingSprite;
        private static Sprite _cachedDiscSprite;

        public bool IsVisible { get; private set; }
        public float CurrentFillAmount { get; private set; }
        public int CurrentDisplayedNumber { get; private set; }
        public bool IsTopCenterAnchored =>
            _pcCanvasGo != null &&
            _pcCanvasGo.transform.Find("CountdownRoot") is RectTransform rt &&
            Mathf.Approximately(rt.anchorMin.x, 0.5f) &&
            Mathf.Approximately(rt.anchorMin.y, 1.0f) &&
            Mathf.Approximately(rt.anchorMax.x, 0.5f) &&
            Mathf.Approximately(rt.anchorMax.y, 1.0f);

        public bool HasVrOverlayAlwaysOnTop
        {
            get
            {
                if (_vrCanvasGo == null || _vrDiscImage == null || _vrRingImage == null || _vrNumberText == null)
                    return false;

                Material dMat = _vrDiscImage.material;
                Material rMat = _vrRingImage.material;
                Material tMat = _vrNumberText.fontSharedMaterial;
                Texture tAtlas = tMat != null && tMat.HasProperty("_MainTex") ? tMat.GetTexture("_MainTex") : null;
                bool discOk = dMat != null && dMat.shader != null &&
                    string.Equals(dMat.shader.name, OverlayUiShaderName, System.StringComparison.Ordinal) &&
                    dMat.renderQueue >= 4000;
                bool ringOk = rMat != null && rMat.shader != null &&
                    string.Equals(rMat.shader.name, OverlayUiShaderName, System.StringComparison.Ordinal) &&
                    rMat.renderQueue >= 4000;
                bool textOk = tMat != null && tMat.shader != null &&
                    tAtlas != null &&
                    (_vrNumberText.font == null || tAtlas == _vrNumberText.font.atlasTexture) &&
                    string.Equals(tMat.shader.name, OverlayTmpShaderName, System.StringComparison.Ordinal) &&
                    tMat.renderQueue >= 4000;
                return discOk && ringOk && textOk;
            }
        }

        private void Awake()
        {
            if (targetCamera == null)
                targetCamera = Camera.main;
            EnsureCanvases();
            Hide();
        }

        private void OnDisable()
        {
            Hide();
        }

        private void OnDestroy()
        {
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
        }

        public void EditorBindReferences(
            Camera cam,
            TMP_FontAsset fontAsset,
            Material overlayGraphicMat = null,
            Material overlayTmpMat = null)
        {
            targetCamera = cam;
            countdownFont = fontAsset;
            if (overlayGraphicMat != null)
                vrOverlayGraphicMaterial = overlayGraphicMat;
            if (overlayTmpMat != null)
                vrOverlayTmpMaterial = overlayTmpMat;
        }

        public void Show(float remainingSec, float totalSec)
        {
            UpdateCountdown(remainingSec, totalSec);
        }

        public void UpdateCountdown(float remainingSec, float totalSec)
        {
            if (remainingSec <= 0.0001f || totalSec <= 0.0001f)
            {
                Hide();
                return;
            }

            EnsureCanvases();

            float fill = Mathf.Clamp01(remainingSec / totalSec);
            int displayNum = Mathf.Max(1, Mathf.CeilToInt(remainingSec));

            IsVisible = true;
            CurrentFillAmount = fill;
            CurrentDisplayedNumber = displayNum;

            bool vr = XRSettings.isDeviceActive;
            if (_pcCanvasGo != null)
            {
                bool showPc = !vr;
                if (_pcCanvasGo.activeSelf != showPc)
                    _pcCanvasGo.SetActive(showPc);
                if (_pcRingImage != null) _pcRingImage.fillAmount = fill;
                if (_pcNumberText != null) _pcNumberText.text = displayNum.ToString();
            }

            if (_vrCanvasGo != null)
            {
                bool showVr = vr;
                if (_vrCanvasGo.activeSelf != showVr)
                    _vrCanvasGo.SetActive(showVr);
                if (_vrRingImage != null) _vrRingImage.fillAmount = fill;
                if (_vrNumberText != null) _vrNumberText.text = displayNum.ToString();
            }
        }

        public void Hide()
        {
            IsVisible = false;
            CurrentFillAmount = 0f;
            CurrentDisplayedNumber = 0;

            if (_pcRingImage != null) _pcRingImage.fillAmount = 0f;
            if (_vrRingImage != null) _vrRingImage.fillAmount = 0f;
            if (_pcCanvasGo != null && _pcCanvasGo.activeSelf) _pcCanvasGo.SetActive(false);
            if (_vrCanvasGo != null && _vrCanvasGo.activeSelf) _vrCanvasGo.SetActive(false);
        }

        private void EnsureCanvases()
        {
            EnsureProceduralSprites();

            if (_pcCanvasGo == null)
            {
                _pcCanvasGo = new GameObject("ClimaxCountdownHud_PC");
                _pcCanvasGo.transform.SetParent(transform, false);

                Canvas c = _pcCanvasGo.AddComponent<Canvas>();
                c.renderMode = RenderMode.ScreenSpaceOverlay;
                c.sortingOrder = sortingOrder;

                CanvasScaler scaler = _pcCanvasGo.AddComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1920f, 1080f);
                scaler.matchWidthOrHeight = 0.5f;

                BuildCountdownVisuals(_pcCanvasGo.transform, isTopAnchored: true, applyVrOverlay: false, out _, out _pcRingImage, out _pcNumberText);
                _pcCanvasGo.SetActive(false);
            }

            if (_vrCanvasGo == null)
            {
                if (targetCamera == null)
                    targetCamera = Camera.main;

                if (targetCamera != null)
                {
                    _vrCanvasGo = new GameObject("ClimaxCountdownHud_VR");
                    _vrCanvasGo.transform.SetParent(targetCamera.transform, false);
                    _vrCanvasGo.transform.localPosition = new Vector3(0f, vrVerticalOffsetMeters, vrDistanceMeters);
                    _vrCanvasGo.transform.localRotation = Quaternion.identity;
                    _vrCanvasGo.transform.localScale = Vector3.one * vrCanvasScale;

                    Canvas c = _vrCanvasGo.AddComponent<Canvas>();
                    c.renderMode = RenderMode.WorldSpace;
                    c.worldCamera = targetCamera;
                    c.sortingOrder = sortingOrder;
                    c.additionalShaderChannels |= AdditionalCanvasShaderChannels.TexCoord1 | AdditionalCanvasShaderChannels.Normal | AdditionalCanvasShaderChannels.Tangent;

                    RectTransform crt = _vrCanvasGo.GetComponent<RectTransform>();
                    crt.sizeDelta = new Vector2(ringDiameterPx + 32f, ringDiameterPx + 32f);

                    BuildCountdownVisuals(_vrCanvasGo.transform, isTopAnchored: false, applyVrOverlay: true, out _vrDiscImage, out _vrRingImage, out _vrNumberText);
                    _vrCanvasGo.SetActive(false);
                }
            }
        }

        private void BuildCountdownVisuals(Transform parent, bool isTopAnchored, bool applyVrOverlay, out Image discImg, out Image ringImg, out TMP_Text numText)
        {
            // Root container placed at top-center on PC overlay (and centered inside elevated VR canvas)
            var rootGo = new GameObject("CountdownRoot", typeof(RectTransform));
            rootGo.transform.SetParent(parent, false);
            RectTransform rootRt = rootGo.GetComponent<RectTransform>();
            if (isTopAnchored)
            {
                rootRt.anchorMin = new Vector2(0.5f, 1.0f);
                rootRt.anchorMax = new Vector2(0.5f, 1.0f);
                rootRt.pivot = new Vector2(0.5f, 1.0f);
                rootRt.anchoredPosition = new Vector2(0f, -pcTopMarginPx);
            }
            else
            {
                rootRt.anchorMin = new Vector2(0.5f, 0.5f);
                rootRt.anchorMax = new Vector2(0.5f, 0.5f);
                rootRt.pivot = new Vector2(0.5f, 0.5f);
                rootRt.anchoredPosition = Vector2.zero;
            }
            rootRt.sizeDelta = new Vector2(ringDiameterPx, ringDiameterPx);

            // 1. Dark translucent inner circle backdrop
            var discGo = new GameObject("InnerDisc", typeof(RectTransform), typeof(Image));
            discGo.transform.SetParent(rootGo.transform, false);
            RectTransform discRt = discGo.GetComponent<RectTransform>();
            discRt.anchorMin = new Vector2(0.5f, 0.5f);
            discRt.anchorMax = new Vector2(0.5f, 0.5f);
            discRt.pivot = new Vector2(0.5f, 0.5f);
            discRt.anchoredPosition = Vector2.zero;
            discRt.sizeDelta = new Vector2(innerDiscDiameterPx, innerDiscDiameterPx);

            discImg = discGo.GetComponent<Image>();
            discImg.sprite = _cachedDiscSprite;
            discImg.color = discColor;
            discImg.raycastTarget = false;

            // 2. Coral-red radial progress ring (Top origin, Clockwise -> arc shrinks cleanly to 12 o'clock and vanishes at 0)
            var ringGo = new GameObject("RedProgressRing", typeof(RectTransform), typeof(Image));
            ringGo.transform.SetParent(rootGo.transform, false);
            RectTransform ringRt = ringGo.GetComponent<RectTransform>();
            ringRt.anchorMin = new Vector2(0.5f, 0.5f);
            ringRt.anchorMax = new Vector2(0.5f, 0.5f);
            ringRt.pivot = new Vector2(0.5f, 0.5f);
            ringRt.anchoredPosition = Vector2.zero;
            ringRt.sizeDelta = new Vector2(ringDiameterPx, ringDiameterPx);

            ringImg = ringGo.GetComponent<Image>();
            ringImg.sprite = _cachedRingSprite;
            ringImg.color = ringColor;
            ringImg.type = Image.Type.Filled;
            ringImg.fillMethod = Image.FillMethod.Radial360;
            ringImg.fillOrigin = (int)Image.Origin360.Top;
            ringImg.fillClockwise = true;
            ringImg.fillAmount = 1f;
            ringImg.raycastTarget = false;

            // 3. Crisp bold centered white countdown integer (10..1)
            var numGo = new GameObject("CountdownNumber", typeof(RectTransform), typeof(TextMeshProUGUI));
            numGo.transform.SetParent(rootGo.transform, false);
            RectTransform numRt = numGo.GetComponent<RectTransform>();
            numRt.anchorMin = Vector2.zero;
            numRt.anchorMax = Vector2.one;
            numRt.offsetMin = Vector2.zero;
            numRt.offsetMax = Vector2.zero;

            numText = numGo.GetComponent<TextMeshProUGUI>();
            if (countdownFont != null)
                numText.font = countdownFont;
            numText.text = "10";
            numText.fontSize = 76f;
            numText.fontStyle = FontStyles.Bold;
            numText.color = numberColor;
            numText.alignment = TextAlignmentOptions.Center;
            numText.textWrappingMode = TextWrappingModes.NoWrap;
            numText.raycastTarget = false;

            if (applyVrOverlay)
            {
                Material graphicMat = ResolveVrGraphicOverlayMaterial();
                if (graphicMat != null)
                {
                    discImg.material = graphicMat;
                    ringImg.material = graphicMat;
                }

                Material tmpMat = ResolveVrTmpOverlayMaterial(numText);
                if (tmpMat != null)
                {
                    numText.fontSharedMaterial = tmpMat;
                }
            }
        }

        private Material ResolveVrGraphicOverlayMaterial()
        {
            if (_runtimeVrGraphicOverlayMat != null)
                return _runtimeVrGraphicOverlayMat;

            if (vrOverlayGraphicMaterial != null && vrOverlayGraphicMaterial.shader != null &&
                string.Equals(vrOverlayGraphicMaterial.shader.name, OverlayUiShaderName, System.StringComparison.Ordinal))
            {
                _runtimeVrGraphicOverlayMat = new Material(vrOverlayGraphicMaterial)
                {
                    name = "ClimaxCountdownHud_VrOverlayGraphic_Runtime",
                    hideFlags = HideFlags.DontSave,
                    renderQueue = VrOverlayGraphicRenderQueue
                };
                return _runtimeVrGraphicOverlayMat;
            }

            Shader shader = Shader.Find(OverlayUiShaderName);
            if (shader == null)
                return null;

            _runtimeVrGraphicOverlayMat = new Material(shader)
            {
                name = "ClimaxCountdownHud_VrOverlayGraphic_Runtime",
                hideFlags = HideFlags.DontSave,
                renderQueue = VrOverlayGraphicRenderQueue
            };
            return _runtimeVrGraphicOverlayMat;
        }

        private Material ResolveVrTmpOverlayMaterial(TMP_Text tmp)
        {
            Texture liveAtlas = tmp != null && tmp.font != null ? tmp.font.atlasTexture : null;
            if (_runtimeVrTmpOverlayMat != null)
            {
                if (liveAtlas != null && _runtimeVrTmpOverlayMat.HasProperty("_MainTex") && _runtimeVrTmpOverlayMat.GetTexture("_MainTex") != liveAtlas)
                    _runtimeVrTmpOverlayMat.SetTexture("_MainTex", liveAtlas);
                return _runtimeVrTmpOverlayMat;
            }

            // Always clone from the live TMP_FontAsset material so _MainTex and SDF atlas metrics
            // match the active dynamic atlas, while taking the shader from the serialized
            // vrOverlayTmpMaterial reference so Unity builds never strip it.
            Shader overlayShader = (vrOverlayTmpMaterial != null && vrOverlayTmpMaterial.shader != null &&
                                    string.Equals(vrOverlayTmpMaterial.shader.name, OverlayTmpShaderName, System.StringComparison.Ordinal))
                ? vrOverlayTmpMaterial.shader
                : Shader.Find(OverlayTmpShaderName);
            Material baseMat = tmp != null && tmp.font != null && tmp.font.material != null
                ? tmp.font.material
                : vrOverlayTmpMaterial;
            if (overlayShader == null || baseMat == null)
                return null;

            _runtimeVrTmpOverlayMat = new Material(baseMat)
            {
                name = "ClimaxCountdownHud_VrOverlayTmp_Runtime",
                hideFlags = HideFlags.DontSave,
                shader = overlayShader,
                renderQueue = VrOverlayTmpRenderQueue
            };
            if (liveAtlas != null && _runtimeVrTmpOverlayMat.HasProperty("_MainTex"))
                _runtimeVrTmpOverlayMat.SetTexture("_MainTex", liveAtlas);
            return _runtimeVrTmpOverlayMat;
        }

        private static void EnsureProceduralSprites()
        {
            if (_cachedDiscSprite == null)
                _cachedDiscSprite = CreateDiscSprite(256);
            if (_cachedRingSprite == null)
                _cachedRingSprite = CreateRingSprite(256, innerRadiusNorm: 0.835f, outerRadiusNorm: 0.985f);
        }

        private static Sprite CreateDiscSprite(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            tex.name = "ClimaxCountdown_Disc_Procedural";

            var pixels = new Color32[size * size];
            float half = (size - 1) * 0.5f;
            float maxR = half - 1.5f;
            const float aaWidth = 1.6f;

            for (int y = 0; y < size; y++)
            {
                float dy = y - half;
                for (int x = 0; x < size; x++)
                {
                    float dx = x - half;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.Clamp01((maxR - r) / aaWidth);
                    byte ab = (byte)Mathf.RoundToInt(a * 255f);
                    pixels[y * size + x] = new Color32(255, 255, 255, ab);
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(updateMipmaps: false, makeNoLongerReadable: true);
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
        }

        private static Sprite CreateRingSprite(int size, float innerRadiusNorm, float outerRadiusNorm)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            tex.name = "ClimaxCountdown_Ring_Procedural";

            var pixels = new Color32[size * size];
            float half = (size - 1) * 0.5f;
            float rIn = half * innerRadiusNorm;
            float rOut = half * outerRadiusNorm;
            const float aaWidth = 1.6f;

            for (int y = 0; y < size; y++)
            {
                float dy = y - half;
                for (int x = 0; x < size; x++)
                {
                    float dx = x - half;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float aIn = Mathf.Clamp01((r - rIn) / aaWidth);
                    float aOut = Mathf.Clamp01((rOut - r) / aaWidth);
                    byte ab = (byte)Mathf.RoundToInt(aIn * aOut * 255f);
                    pixels[y * size + x] = new Color32(255, 255, 255, ab);
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(updateMipmaps: false, makeNoLongerReadable: true);
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
        }
    }
}
