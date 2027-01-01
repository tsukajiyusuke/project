using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR;

namespace VRGame.UI
{
    /// <summary>
    /// Attaches sleek, context-aware Japanese button-guide cards directly to the Left & Right VR controllers.
    /// - Strictly hidden on Desktop PC (!XRSettings.isDeviceActive).
    /// - Non-raycasted (never blocks UI pointer rays or clicks).
    /// - Uses ZTest-Always Overlay materials at Queue=4012 (strictly in front of SettingsMenuUI=4000,
    ///   VrMenuPointer=4002/4003, and 3D Controllers=4010 so menu NEVER bleeds through, while staying behind
    ///   SceneTransitionFader=4500 during blackout transitions).
    /// - Row order strictly matches user spec on BOTH hands:
    ///     1) グリップ, 2) トリガー, 3) Left=X/Y / Right=A/B, 4-5) Stick / Home.
    /// </summary>
    public class VrControllerGuideUi : MonoBehaviour
    {
        public const string LeftGuideCanvasName = "VrControllerGuideCanvas_Left";
        public const string RightGuideCanvasName = "VrControllerGuideCanvas_Right";
        public const int GuideOverlayRenderQueue = 4012;

        [Header("References")]
        [SerializeField] private Transform leftControllerTransform;
        [SerializeField] private Transform rightControllerTransform;
        [SerializeField] private SettingsMenuController settingsMenu;
        [SerializeField] private SettingsMenuInputAndPlacement settingsMenuInput;
        [SerializeField] private TMP_FontAsset boldFont;
        [SerializeField] private TMP_FontAsset regularFont;
        [SerializeField] private Sprite cardBackgroundSprite;
        [SerializeField] private Sprite cardBorderSprite;
        [SerializeField] private Material guideGraphicOverlayMaterial;
        [SerializeField] private Material[] guideTmpOverlayMaterials = Array.Empty<Material>();

        [Header("Controller Attachment Pose")]
        [SerializeField] private Vector3 leftLocalPos = new Vector3(-0.015f, 0.072f, -0.025f);
        [SerializeField] private Vector3 leftLocalEuler = new Vector3(42f, 8f, 0f);
        [SerializeField] private Vector3 rightLocalPos = new Vector3(0.015f, 0.072f, -0.025f);
        [SerializeField] private Vector3 rightLocalEuler = new Vector3(42f, -8f, 0f);
        [SerializeField] private float canvasScale = 0.00032f;
        [SerializeField] private Vector2 cardSizePx = new Vector2(360f, 252f);

        [Header("Visual Theme (Solid Opaque Dark Card + Champagne Gold)")]
        [SerializeField] private Color panelBgColor = new Color(0.08f, 0.085f, 0.105f, 0.98f);
        [SerializeField] private Color panelBorderColor = new Color(0.89f, 0.78f, 0.49f, 0.95f);
        [SerializeField] private Color headerTextColor = new Color(0.95f, 0.87f, 0.61f, 1.00f);
        [SerializeField] private Color keyBadgeBgColor = new Color(0.18f, 0.165f, 0.135f, 1.00f);
        [SerializeField] private Color keyTextColor = new Color(0.95f, 0.88f, 0.66f, 1.00f);
        [SerializeField] private Color descTextColor = new Color(0.94f, 0.94f, 0.96f, 1.00f);
        [SerializeField] private Color mutedTextColor = new Color(0.56f, 0.56f, 0.60f, 0.90f);

        private sealed class GuideCard
        {
            public GameObject canvasGo;
            public TMP_Text headerText;
            public GameObject[] rowObjects;
            public TMP_Text[] keyTexts;
            public TMP_Text[] descTexts;
        }

        private GuideCard _leftCard;
        private GuideCard _rightCard;
        private Material _runtimeGraphicMat;
        private readonly Dictionary<Material, Material> _runtimeTmpMats = new Dictionary<Material, Material>();
        private bool _lastMenuOpen;
        private bool _lastAutoOn;
        private bool _lastVrActive;
        private bool _lastDemoMode;
        private bool _stateInitialized;
        private bool _menuBound;

        public GameObject LeftGuideCanvasObject => _leftCard != null ? _leftCard.canvasGo : null;
        public GameObject RightGuideCanvasObject => _rightCard != null ? _rightCard.canvasGo : null;
        public string LastLeftHeader => _leftCard != null && _leftCard.headerText != null ? _leftCard.headerText.text : string.Empty;
        public string LastRightHeader => _rightCard != null && _rightCard.headerText != null ? _rightCard.headerText.text : string.Empty;
        public string GetLeftRowKey(int i) => _leftCard != null && i >= 0 && i < _leftCard.keyTexts.Length && _leftCard.rowObjects[i].activeSelf ? _leftCard.keyTexts[i].text : string.Empty;
        public string GetRightRowKey(int i) => _rightCard != null && i >= 0 && i < _rightCard.keyTexts.Length && _rightCard.rowObjects[i].activeSelf ? _rightCard.keyTexts[i].text : string.Empty;
        public bool LeftContainsKey(string key) => CardContainsKey(_leftCard, key);
        public bool RightContainsKey(string key) => CardContainsKey(_rightCard, key);
        public int GuideGraphicRenderQueue => ResolveGuideGraphicMaterial() != null ? ResolveGuideGraphicMaterial().renderQueue : -1;

        private static bool CardContainsKey(GuideCard card, string key)
        {
            if (card == null || card.rowObjects == null || string.IsNullOrEmpty(key))
                return false;
            for (int i = 0; i < card.rowObjects.Length; i++)
            {
                if (card.rowObjects[i] != null && card.rowObjects[i].activeSelf &&
                    card.keyTexts[i] != null && string.Equals(card.keyTexts[i].text, key, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        private void Awake()
        {
            ResolveMissingReferences();
            EnsureCards();
            RefreshVisibilityAndText(force: true, vrActiveOverride: null);
        }

        private void OnEnable()
        {
            UiLocalizationManager.OnLocalizationReloaded += HandleLocalizationReloaded;
            BindMenuEvents();
            RefreshVisibilityAndText(force: true, vrActiveOverride: null);
        }

        private void OnDisable()
        {
            UiLocalizationManager.OnLocalizationReloaded -= HandleLocalizationReloaded;
            UnbindMenuEvents();
        }

        private void HandleLocalizationReloaded()
        {
            RefreshVisibilityAndText(force: true, vrActiveOverride: _stateInitialized ? (bool?)_lastVrActive : null);
        }

        private void OnDestroy()
        {
            if (_runtimeGraphicMat != null)
            {
                Destroy(_runtimeGraphicMat);
                _runtimeGraphicMat = null;
            }
            foreach (var kv in _runtimeTmpMats)
            {
                if (kv.Value != null)
                    Destroy(kv.Value);
            }
            _runtimeTmpMats.Clear();
        }

        private void LateUpdate()
        {
            RefreshVisibilityAndText(force: false, vrActiveOverride: null);
        }

        /// <summary>
        /// Refreshes card visibility (VR-only) and live context-aware Japanese button guide text.
        /// Public so batch verification can test both Menu-Closed and Menu-Open VR guide text cleanly.
        /// </summary>
        public void RefreshVisibilityAndText(bool force = false, bool? vrActiveOverride = null)
        {
            bool vrActive = vrActiveOverride.HasValue ? vrActiveOverride.Value : XRSettings.isDeviceActive;
            bool menuOpen = settingsMenuInput != null && settingsMenuInput.IsOpen;
            bool demoMode = DemoEditionPolicy.IsDemoEdition;
            bool autoOn = !demoMode && settingsMenu != null && settingsMenu.AutoTransition != null &&
                          settingsMenu.AutoTransition.IsAutoTransitionEnabled;

            if (!force && _stateInitialized &&
                vrActive == _lastVrActive &&
                menuOpen == _lastMenuOpen &&
                autoOn == _lastAutoOn &&
                demoMode == _lastDemoMode)
            {
                return;
            }

            _stateInitialized = true;
            _lastVrActive = vrActive;
            _lastMenuOpen = menuOpen;
            _lastAutoOn = autoOn;
            _lastDemoMode = demoMode;

            EnsureCards();

            if (_leftCard != null && _leftCard.canvasGo != null && _leftCard.canvasGo.activeSelf != vrActive)
                _leftCard.canvasGo.SetActive(vrActive);
            if (_rightCard != null && _rightCard.canvasGo != null && _rightCard.canvasGo.activeSelf != vrActive)
                _rightCard.canvasGo.SetActive(vrActive);

            if (!vrActive)
                return;

            ApplyLeftGuideContent(menuOpen, autoOn);
            ApplyRightGuideContent(menuOpen, autoOn);
        }

        private void ApplyLeftGuideContent(bool menuOpen, bool autoOn)
        {
            if (_leftCard == null) return;

            if (menuOpen)
            {
                UiLocalizationManager.ApplyKey(_leftCard.headerText, "controller.left.menu_open.header", "左手操作（メニュー中）");
                // While menu is open: hide X/Y row completely, keep 1) グリップ, 2) トリガー, 3) スティック押込
                SetRow(_leftCard, 0,
                    UiLocalizationManager.Get("controller.left.menu_open.row0_key", "グリップ"),
                    UiLocalizationManager.Get("controller.left.menu_open.row0_desc", "メニューを掴んで移動"), false);
                SetRow(_leftCard, 1,
                    UiLocalizationManager.Get("controller.left.menu_open.row1_key", "トリガー"),
                    UiLocalizationManager.Get("controller.left.menu_open.row1_desc", "UI ボタン決定"), false);
                SetRow(_leftCard, 2,
                    UiLocalizationManager.Get("controller.left.menu_open.row2_key", "スティック押込"),
                    UiLocalizationManager.Get("controller.left.menu_open.row2_desc", "メニューを閉じる"), false);
                SetRow(_leftCard, 3, null, null, false);
                SetRow(_leftCard, 4, null, null, false);
                SetRow(_leftCard, 5, null, null, false);
                ResizeCardHeight(_leftCard, activeRows: 3);
            }
            else if (DemoEditionPolicy.IsDemoEdition)
            {
                UiLocalizationManager.ApplyKey(_leftCard.headerText, "controller.left.menu_closed.header", "左手操作ガイド");
                // Demo Edition omits Cum trigger, X/Y motion cycle, and Left-stick BPM speed: keep ONLY Grip & Stick Click
                SetRow(_leftCard, 0,
                    UiLocalizationManager.Get("controller.left.menu_closed.row0_key", "グリップ"),
                    UiLocalizationManager.Get("controller.left.menu_closed.row0_desc", "空間を掴んで移動"), false);
                SetRow(_leftCard, 1,
                    UiLocalizationManager.Get("controller.left.menu_closed.row3_key", "スティック押込"),
                    UiLocalizationManager.Get("controller.left.menu_closed.row3_desc", "メニューを開く"), false);
                SetRow(_leftCard, 2, null, null, false);
                SetRow(_leftCard, 3, null, null, false);
                SetRow(_leftCard, 4, null, null, false);
                SetRow(_leftCard, 5, null, null, false);
                ResizeCardHeight(_leftCard, activeRows: 2);
            }
            else
            {
                UiLocalizationManager.ApplyKey(_leftCard.headerText, "controller.left.menu_closed.header", "左手操作ガイド");
                // Strict order: 1) グリップ, 2) トリガー, 3) X / Y, 4) スティック押込, 5) スティック上下
                SetRow(_leftCard, 0,
                    UiLocalizationManager.Get("controller.left.menu_closed.row0_key", "グリップ"),
                    UiLocalizationManager.Get("controller.left.menu_closed.row0_desc", "空間を掴んで移動"), false);
                SetRow(_leftCard, 1,
                    UiLocalizationManager.Get("controller.left.menu_closed.row1_key", "トリガー"),
                    UiLocalizationManager.Get("controller.left.menu_closed.row1_desc", "10秒演出 / 2連で即発射"), false);
                SetRow(_leftCard, 2,
                    UiLocalizationManager.Get("controller.left.menu_closed.row2_key", "X / Y"),
                    autoOn
                        ? UiLocalizationManager.Get("controller.left.menu_closed.row2_desc_auto", "自動遷移中は無効")
                        : UiLocalizationManager.Get("controller.left.menu_closed.row2_desc", "次 / 前のモーション"), autoOn);
                SetRow(_leftCard, 3,
                    UiLocalizationManager.Get("controller.left.menu_closed.row3_key", "スティック押込"),
                    UiLocalizationManager.Get("controller.left.menu_closed.row3_desc", "メニューを開く"), false);
                SetRow(_leftCard, 4,
                    UiLocalizationManager.Get("controller.left.menu_closed.row4_key", "スティック上下"),
                    autoOn
                        ? UiLocalizationManager.Get("controller.left.menu_closed.row4_desc_auto", "自動遷移中は無効")
                        : UiLocalizationManager.Get("controller.left.menu_closed.row4_desc", "速度 (BPM) 増減"), autoOn);
                SetRow(_leftCard, 5, null, null, false);
                ResizeCardHeight(_leftCard, activeRows: 5);
            }
        }

        private void ApplyRightGuideContent(bool menuOpen, bool autoOn)
        {
            if (_rightCard == null) return;

            if (menuOpen)
            {
                UiLocalizationManager.ApplyKey(_rightCard.headerText, "controller.right.menu_open.header", "右手操作（メニュー中）");
                // While menu is open: hide A/B & stick click rows, keep 1) グリップ, 2) トリガー, 3) スティック上下, 4) ホーム長押し
                SetRow(_rightCard, 0,
                    UiLocalizationManager.Get("controller.right.menu_open.row0_key", "グリップ"),
                    UiLocalizationManager.Get("controller.right.menu_open.row0_desc", "メニューを掴んで移動"), false);
                SetRow(_rightCard, 1,
                    UiLocalizationManager.Get("controller.right.menu_open.row1_key", "トリガー"),
                    UiLocalizationManager.Get("controller.right.menu_open.row1_desc", "UI ボタン決定"), false);
                SetRow(_rightCard, 2,
                    UiLocalizationManager.Get("controller.right.menu_open.row2_key", "スティック上下"),
                    UiLocalizationManager.Get("controller.right.menu_open.row2_desc", "UI スクロール"), false);
                SetRow(_rightCard, 3,
                    UiLocalizationManager.Get("controller.right.menu_open.row3_key", "ホーム長押し"),
                    UiLocalizationManager.Get("controller.right.menu_open.row3_desc", "初期視点リセット"), false);
                SetRow(_rightCard, 4, null, null, false);
                SetRow(_rightCard, 5, null, null, false);
                ResizeCardHeight(_rightCard, activeRows: 4);
            }
            else if (DemoEditionPolicy.IsDemoEdition)
            {
                UiLocalizationManager.ApplyKey(_rightCard.headerText, "controller.right.menu_closed.header", "右手操作ガイド");
                // Demo Edition omits Cum trigger, A/B scene cycle, and Stick-click Cum clear: keep ONLY Grip, Stick Look, Home Recenter
                SetRow(_rightCard, 0,
                    UiLocalizationManager.Get("controller.right.menu_closed.row0_key", "グリップ"),
                    UiLocalizationManager.Get("controller.right.menu_closed.row0_desc", "空間を掴んで移動"), false);
                SetRow(_rightCard, 1,
                    UiLocalizationManager.Get("controller.right.menu_closed.row3_key", "スティック"),
                    UiLocalizationManager.Get("controller.right.menu_closed.row3_desc", "カメラ上下・左右回転"), false);
                SetRow(_rightCard, 2,
                    UiLocalizationManager.Get("controller.right.menu_closed.row4_key", "ホーム長押し"),
                    UiLocalizationManager.Get("controller.right.menu_closed.row4_desc", "初期視点リセット"), false);
                SetRow(_rightCard, 3, null, null, false);
                SetRow(_rightCard, 4, null, null, false);
                SetRow(_rightCard, 5, null, null, false);
                ResizeCardHeight(_rightCard, activeRows: 3);
            }
            else
            {
                UiLocalizationManager.ApplyKey(_rightCard.headerText, "controller.right.menu_closed.header", "右手操作ガイド");
                // Strict order: 1) グリップ, 2) トリガー, 3) A / B, 4) スティック, 5) スティック押込, 6) ホーム長押し
                SetRow(_rightCard, 0,
                    UiLocalizationManager.Get("controller.right.menu_closed.row0_key", "グリップ"),
                    UiLocalizationManager.Get("controller.right.menu_closed.row0_desc", "空間を掴んで移動"), false);
                SetRow(_rightCard, 1,
                    UiLocalizationManager.Get("controller.right.menu_closed.row1_key", "トリガー"),
                    UiLocalizationManager.Get("controller.right.menu_closed.row1_desc", "10秒演出 / 2連で即発射"), false);
                SetRow(_rightCard, 2,
                    UiLocalizationManager.Get("controller.right.menu_closed.row2_key", "A / B"),
                    autoOn
                        ? UiLocalizationManager.Get("controller.right.menu_closed.row2_desc_auto", "自動遷移中は無効")
                        : UiLocalizationManager.Get("controller.right.menu_closed.row2_desc", "次 / 前のシーン"), autoOn);
                SetRow(_rightCard, 3,
                    UiLocalizationManager.Get("controller.right.menu_closed.row3_key", "スティック"),
                    UiLocalizationManager.Get("controller.right.menu_closed.row3_desc", "カメラ上下・左右回転"), false);
                SetRow(_rightCard, 4,
                    UiLocalizationManager.Get("controller.right.menu_closed.stick_click_key", "スティック押込"),
                    UiLocalizationManager.Get("controller.right.menu_closed.stick_click_desc", "付着を消去"), false);
                SetRow(_rightCard, 5,
                    UiLocalizationManager.Get("controller.right.menu_closed.row4_key", "ホーム長押し"),
                    UiLocalizationManager.Get("controller.right.menu_closed.row4_desc", "初期視点リセット"), false);
                ResizeCardHeight(_rightCard, activeRows: 6);
            }
        }

        private void ResizeCardHeight(GuideCard card, int activeRows)
        {
            if (card == null || card.canvasGo == null) return;
            RectTransform rt = card.canvasGo.GetComponent<RectTransform>();
            if (rt == null) return;
            float maxH = Mathf.Max(cardSizePx.y, 54f + 6 * 38f + 8f);
            float height = Mathf.Clamp(54f + activeRows * 38f + 8f, 120f, maxH);
            rt.sizeDelta = new Vector2(cardSizePx.x, height);
        }

        private void SetRow(GuideCard card, int index, string keyLabel, string descLabel, bool muted)
        {
            if (card == null || card.rowObjects == null || index < 0 || index >= card.rowObjects.Length)
                return;

            bool show = !string.IsNullOrEmpty(keyLabel);
            if (card.rowObjects[index].activeSelf != show)
                card.rowObjects[index].SetActive(show);

            if (!show) return;
            UiLocalizationManager.ApplyText(card.keyTexts[index], keyLabel);
            UiLocalizationManager.ApplyText(card.descTexts[index], descLabel);
            card.descTexts[index].color = muted ? mutedTextColor : descTextColor;
        }

        private void EnsureCards()
        {
            if (leftControllerTransform != null && (_leftCard == null || _leftCard.canvasGo == null))
                _leftCard = CreateOrBindCard(leftControllerTransform, LeftGuideCanvasName, leftLocalPos, leftLocalEuler);

            if (rightControllerTransform != null && (_rightCard == null || _rightCard.canvasGo == null))
                _rightCard = CreateOrBindCard(rightControllerTransform, RightGuideCanvasName, rightLocalPos, rightLocalEuler);
        }

        private GuideCard CreateOrBindCard(Transform controllerParent, string canvasName, Vector3 localPos, Vector3 localEuler)
        {
            Transform existing = controllerParent.Find(canvasName);
            if (existing != null)
            {
                if (Application.isPlaying) Destroy(existing.gameObject);
                else DestroyImmediate(existing.gameObject);
            }

            Material graphicMat = ResolveGuideGraphicMaterial();

            var canvasGo = new GameObject(canvasName, typeof(RectTransform), typeof(Canvas));
            canvasGo.transform.SetParent(controllerParent, false);
            canvasGo.transform.localPosition = localPos;
            canvasGo.transform.localRotation = Quaternion.Euler(localEuler);
            canvasGo.transform.localScale = Vector3.one * canvasScale;

            Canvas canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.sortingOrder = 6000;
            canvas.additionalShaderChannels |= AdditionalCanvasShaderChannels.TexCoord1 | AdditionalCanvasShaderChannels.Normal | AdditionalCanvasShaderChannels.Tangent;

            RectTransform cRt = canvasGo.GetComponent<RectTransform>();
            cRt.sizeDelta = cardSizePx;

            // Card background (non-raycasted, topmost Queue=4012)
            var bgGo = new GameObject("CardBg", typeof(RectTransform), typeof(Image));
            bgGo.transform.SetParent(canvasGo.transform, false);
            RectTransform bgRt = bgGo.GetComponent<RectTransform>();
            bgRt.anchorMin = Vector2.zero;
            bgRt.anchorMax = Vector2.one;
            bgRt.offsetMin = Vector2.zero;
            bgRt.offsetMax = Vector2.zero;
            Image bgImg = bgGo.GetComponent<Image>();
            if (cardBackgroundSprite != null)
            {
                bgImg.sprite = cardBackgroundSprite;
                bgImg.type = Image.Type.Sliced;
            }
            bgImg.color = panelBgColor;
            bgImg.raycastTarget = false;
            if (graphicMat != null) bgImg.material = graphicMat;

            // Champagne gold border
            var borderGo = new GameObject("CardBorder", typeof(RectTransform), typeof(Image));
            borderGo.transform.SetParent(bgGo.transform, false);
            RectTransform bdRt = borderGo.GetComponent<RectTransform>();
            bdRt.anchorMin = Vector2.zero;
            bdRt.anchorMax = Vector2.one;
            bdRt.offsetMin = Vector2.zero;
            bdRt.offsetMax = Vector2.zero;
            Image bdImg = borderGo.GetComponent<Image>();
            if (cardBorderSprite != null)
            {
                bdImg.sprite = cardBorderSprite;
                bdImg.type = Image.Type.Sliced;
                bdImg.color = panelBorderColor;
            }
            else
            {
                bdImg.color = new Color(panelBorderColor.r, panelBorderColor.g, panelBorderColor.b, 0.14f);
            }
            bdImg.raycastTarget = false;
            if (graphicMat != null) bdImg.material = graphicMat;

            // Header title
            var headerGo = new GameObject("Header", typeof(RectTransform), typeof(TextMeshProUGUI));
            headerGo.transform.SetParent(bgGo.transform, false);
            RectTransform hRt = headerGo.GetComponent<RectTransform>();
            hRt.anchorMin = new Vector2(0f, 1f);
            hRt.anchorMax = new Vector2(1f, 1f);
            hRt.pivot = new Vector2(0.5f, 1f);
            hRt.anchoredPosition = new Vector2(0f, -10f);
            hRt.sizeDelta = new Vector2(-24f, 30f);

            TMP_Text headerTxt = headerGo.GetComponent<TextMeshProUGUI>();
            ApplyGuideFontAndOverlay(headerTxt, boldFont);
            headerTxt.fontSize = 20f;
            headerTxt.fontStyle = FontStyles.Bold;
            headerTxt.color = headerTextColor;
            headerTxt.alignment = TextAlignmentOptions.Left;
            headerTxt.textWrappingMode = TextWrappingModes.NoWrap;
            headerTxt.raycastTarget = false;

            // Thin gold divider under header
            var divGo = new GameObject("Divider", typeof(RectTransform), typeof(Image));
            divGo.transform.SetParent(bgGo.transform, false);
            RectTransform dRt = divGo.GetComponent<RectTransform>();
            dRt.anchorMin = new Vector2(0f, 1f);
            dRt.anchorMax = new Vector2(1f, 1f);
            dRt.pivot = new Vector2(0.5f, 1f);
            dRt.anchoredPosition = new Vector2(0f, -43f);
            dRt.sizeDelta = new Vector2(-24f, 2f);
            Image divImg = divGo.GetComponent<Image>();
            divImg.color = new Color(panelBorderColor.r, panelBorderColor.g, panelBorderColor.b, 0.45f);
            divImg.raycastTarget = false;
            if (graphicMat != null) divImg.material = graphicMat;

            // 6 compact button rows (supports Right-hand 6-row closed guide with Stick Click)
            const int rowCount = 6;
            var rowObjs = new GameObject[rowCount];
            var keyTxts = new TMP_Text[rowCount];
            var descTxts = new TMP_Text[rowCount];

            const float startY = -54f;
            const float rowStride = 38f;
            const float rowHeight = 32f;

            for (int i = 0; i < rowCount; i++)
            {
                var rowGo = new GameObject($"Row_{i}", typeof(RectTransform));
                rowGo.transform.SetParent(bgGo.transform, false);
                RectTransform rRt = rowGo.GetComponent<RectTransform>();
                rRt.anchorMin = new Vector2(0f, 1f);
                rRt.anchorMax = new Vector2(1f, 1f);
                rRt.pivot = new Vector2(0.5f, 1f);
                rRt.anchoredPosition = new Vector2(0f, startY - i * rowStride);
                rRt.sizeDelta = new Vector2(-24f, rowHeight);

                var badgeGo = new GameObject("KeyBadge", typeof(RectTransform), typeof(Image));
                badgeGo.transform.SetParent(rowGo.transform, false);
                RectTransform bRt = badgeGo.GetComponent<RectTransform>();
                bRt.anchorMin = new Vector2(0f, 0.5f);
                bRt.anchorMax = new Vector2(0f, 0.5f);
                bRt.pivot = new Vector2(0f, 0.5f);
                bRt.anchoredPosition = Vector2.zero;
                bRt.sizeDelta = new Vector2(138f, 28f);
                Image badgeImg = badgeGo.GetComponent<Image>();
                if (cardBackgroundSprite != null)
                {
                    badgeImg.sprite = cardBackgroundSprite;
                    badgeImg.type = Image.Type.Sliced;
                }
                badgeImg.color = keyBadgeBgColor;
                badgeImg.raycastTarget = false;
                if (graphicMat != null) badgeImg.material = graphicMat;

                var keyGo = new GameObject("KeyLabel", typeof(RectTransform), typeof(TextMeshProUGUI));
                keyGo.transform.SetParent(badgeGo.transform, false);
                RectTransform kRt = keyGo.GetComponent<RectTransform>();
                kRt.anchorMin = Vector2.zero;
                kRt.anchorMax = Vector2.one;
                kRt.offsetMin = new Vector2(4f, 0f);
                kRt.offsetMax = new Vector2(-4f, 0f);
                TMP_Text kTxt = keyGo.GetComponent<TextMeshProUGUI>();
                ApplyGuideFontAndOverlay(kTxt, boldFont);
                kTxt.fontSize = 15.5f;
                kTxt.fontStyle = FontStyles.Bold;
                kTxt.color = keyTextColor;
                kTxt.alignment = TextAlignmentOptions.Center;
                kTxt.textWrappingMode = TextWrappingModes.NoWrap;
                kTxt.raycastTarget = false;

                var descGo = new GameObject("DescLabel", typeof(RectTransform), typeof(TextMeshProUGUI));
                descGo.transform.SetParent(rowGo.transform, false);
                RectTransform dsRt = descGo.GetComponent<RectTransform>();
                dsRt.anchorMin = new Vector2(0f, 0.5f);
                dsRt.anchorMax = new Vector2(1f, 0.5f);
                dsRt.pivot = new Vector2(0f, 0.5f);
                dsRt.anchoredPosition = new Vector2(148f, 0f);
                dsRt.sizeDelta = new Vector2(-150f, 30f);
                TMP_Text dTxt = descGo.GetComponent<TextMeshProUGUI>();
                ApplyGuideFontAndOverlay(dTxt, regularFont != null ? regularFont : boldFont);
                dTxt.fontSize = 16f;
                dTxt.color = descTextColor;
                dTxt.alignment = TextAlignmentOptions.Left;
                dTxt.textWrappingMode = TextWrappingModes.NoWrap;
                dTxt.raycastTarget = false;

                rowObjs[i] = rowGo;
                keyTxts[i] = kTxt;
                descTxts[i] = dTxt;
            }

            canvasGo.SetActive(false);

            return new GuideCard
            {
                canvasGo = canvasGo,
                headerText = headerTxt,
                rowObjects = rowObjs,
                keyTexts = keyTxts,
                descTexts = descTxts
            };
        }

        private Material ResolveGuideGraphicMaterial()
        {
            if (guideGraphicOverlayMaterial != null)
            {
                if (guideGraphicOverlayMaterial.renderQueue == GuideOverlayRenderQueue)
                    return guideGraphicOverlayMaterial;

                if (_runtimeGraphicMat != null)
                    return _runtimeGraphicMat;

                _runtimeGraphicMat = new Material(guideGraphicOverlayMaterial)
                {
                    name = guideGraphicOverlayMaterial.name + "_Runtime",
                    hideFlags = HideFlags.DontSave,
                    renderQueue = GuideOverlayRenderQueue
                };
                return _runtimeGraphicMat;
            }

            if (_runtimeGraphicMat != null)
                return _runtimeGraphicMat;

            Shader shader = Shader.Find(SettingsMenuInputAndPlacement.OverlayUiShaderName);
            if (shader == null)
                return null;

            _runtimeGraphicMat = new Material(shader)
            {
                name = "VrControllerGuide_Overlay_Runtime",
                hideFlags = HideFlags.DontSave,
                renderQueue = GuideOverlayRenderQueue
            };
            return _runtimeGraphicMat;
        }

        private void ApplyGuideFontAndOverlay(TMP_Text txt, TMP_FontAsset fontAsset)
        {
            if (txt == null || fontAsset == null)
                return;

            txt.font = fontAsset;
            Material srcMat = fontAsset.material;
            if (srcMat == null)
                return;

            Material templateMat = null;
            Texture srcAtlas = srcMat.HasProperty("_MainTex") ? srcMat.GetTexture("_MainTex") : null;
            if (guideTmpOverlayMaterials != null && srcAtlas != null)
            {
                for (int i = 0; i < guideTmpOverlayMaterials.Length; i++)
                {
                    Material preset = guideTmpOverlayMaterials[i];
                    if (preset != null && preset.HasProperty("_MainTex") && preset.GetTexture("_MainTex") == srcAtlas)
                    {
                        if (preset.renderQueue == GuideOverlayRenderQueue)
                        {
                            txt.fontSharedMaterial = preset;
                            return;
                        }
                        templateMat = preset;
                        break;
                    }
                }
            }

            if (!_runtimeTmpMats.TryGetValue(srcMat, out Material clone) || clone == null)
            {
                if (templateMat != null)
                {
                    clone = new Material(templateMat)
                    {
                        name = templateMat.name + "_GuideOverlay_Runtime",
                        hideFlags = HideFlags.DontSave,
                        renderQueue = GuideOverlayRenderQueue
                    };
                }
                else
                {
                    Shader tmpShader = Shader.Find(SettingsMenuInputAndPlacement.OverlayTmpShaderName);
                    if (tmpShader == null)
                        return;

                    clone = new Material(srcMat)
                    {
                        name = srcMat.name + "_GuideOverlay",
                        shader = tmpShader,
                        hideFlags = HideFlags.DontSave,
                        renderQueue = GuideOverlayRenderQueue
                    };
                }
                _runtimeTmpMats[srcMat] = clone;
            }
            txt.fontSharedMaterial = clone;
        }

        private void OnMenuOpenChanged(bool isOpen)
        {
            RefreshVisibilityAndText(force: true, vrActiveOverride: null);
        }

        private void BindMenuEvents()
        {
            if (_menuBound || settingsMenuInput == null)
                return;
            settingsMenuInput.OnMenuOpenChanged += OnMenuOpenChanged;
            _menuBound = true;
        }

        private void UnbindMenuEvents()
        {
            if (!_menuBound || settingsMenuInput == null)
            {
                _menuBound = false;
                return;
            }
            settingsMenuInput.OnMenuOpenChanged -= OnMenuOpenChanged;
            _menuBound = false;
        }

        private void ResolveMissingReferences()
        {
            if (settingsMenu == null)
                settingsMenu = FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
            if (settingsMenuInput == null && settingsMenu != null)
                settingsMenuInput = settingsMenu.GetComponent<SettingsMenuInputAndPlacement>();
            if (settingsMenuInput == null)
                settingsMenuInput = FindFirstObjectByType<SettingsMenuInputAndPlacement>(FindObjectsInactive.Include);
        }

#if UNITY_EDITOR
        public void EditorBindReferences(
            Transform leftCtrl,
            Transform rightCtrl,
            SettingsMenuController menu,
            SettingsMenuInputAndPlacement menuInput,
            TMP_FontAsset bold,
            TMP_FontAsset regular,
            Sprite bgSprite,
            Sprite borderSprite,
            Material guideGraphicMat = null,
            Material[] guideTmpMats = null)
        {
            leftControllerTransform = leftCtrl;
            rightControllerTransform = rightCtrl;
            settingsMenu = menu;
            settingsMenuInput = menuInput;
            boldFont = bold;
            regularFont = regular;
            cardBackgroundSprite = bgSprite;
            cardBorderSprite = borderSprite;
            if (guideGraphicMat != null) guideGraphicOverlayMaterial = guideGraphicMat;
            if (guideTmpMats != null) guideTmpOverlayMaterials = guideTmpMats;
        }
#endif
    }
}
