using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using UnityEngine.XR;

namespace VRGame.UI
{
    /// <summary>
    /// Handles VR (OpenXR Left Thumbstick Click) and Desktop PC (Tab / Escape) menu toggle,
    /// automatic VR World Space (with draggable TopGripBar) vs PC Fixed Screen-Space Overlay (no grip bar),
    /// and automatic VR/PC footer hint switching.
    /// Strictly platform-agnostic OpenXR + Unity Input System (zero proprietary vendor SDKs).
    /// </summary>
    public class SettingsMenuInputAndPlacement : MonoBehaviour
    {
        [Header("Menu Root & Canvas")]
        [SerializeField] private GameObject menuVisualRoot;
        [SerializeField] private Canvas targetCanvas;
        [SerializeField] private CanvasScaler targetCanvasScaler;
        [SerializeField] private RectTransform mainPanelRect;
        [SerializeField] private GameObject topGripBarObject;
        [SerializeField] private RectTransform topTabBarRect;
        [SerializeField] private RectTransform headerDividerRect;
        [SerializeField] private RectTransform contentAreaRect;
        [SerializeField] private bool startOpen = true;

        [Header("VR World Space Placement")]
        [SerializeField] private float vrDistanceMeters = 1.05f;
        [SerializeField] private float vrVerticalOffsetMeters = -0.04f;
        [SerializeField] private float vrCanvasScale = 0.0008f;
        [SerializeField] private bool repositionOnOpenInVr = true;

        [Header("PC Fixed Screen-Space Layout (No Grip Bar, Large Left-Docked, URP Supersampled Overlay Cam)")]
        [SerializeField] private bool useFixedOverlayInPcMode = true;
        [SerializeField] private Camera pcUiOverlayCamera;
        [SerializeField] private Vector2 pcReferenceResolution = new Vector2(1920f, 1080f);
        [SerializeField] private float pcPanelScale = 1.0f;
        [SerializeField] private Vector2 pcLeftCenterMargin = new Vector2(24f, 0f);

        [Header("Footer Hint UI")]
        [SerializeField] private TMP_Text footerBadgeText;
        [SerializeField] private TMP_Text footerHintText;
        [SerializeField] private string vrFooterBadge = "L";
        [SerializeField] private string vrFooterHint = "左スティック押し込みで閉じる";
        [SerializeField] private string pcFooterBadge = "Tab";
        [SerializeField] private string pcFooterHint = "Tab / Esc で閉じる";

        private InputAction _toggleAction;
        private bool _isOpen;
        private bool _lastKnownVrState;
        private bool _layoutApplied;

        public bool IsOpen => _isOpen;
        public bool IsVrModeActive => XRSettings.isDeviceActive;

        private void Awake()
        {
            if (menuVisualRoot == null)
                menuVisualRoot = gameObject;
            if (targetCanvas == null)
                targetCanvas = GetComponentInChildren<Canvas>(true);
            if (targetCanvasScaler == null && targetCanvas != null)
                targetCanvasScaler = targetCanvas.GetComponent<CanvasScaler>();

            _toggleAction = new InputAction("ToggleSettingsMenu", InputActionType.Button);
            _toggleAction.AddBinding("<XRController>{LeftHand}/primary2DAxisClick");
            _toggleAction.AddBinding("<Keyboard>/tab");
            _toggleAction.AddBinding("<Keyboard>/escape");
            _toggleAction.performed += OnTogglePerformed;
        }

        private void OnEnable()
        {
            _toggleAction?.Enable();
        }

        private void OnDisable()
        {
            _toggleAction?.Disable();
        }

        private void OnDestroy()
        {
            if (_toggleAction != null)
            {
                _toggleAction.performed -= OnTogglePerformed;
                _toggleAction.Dispose();
                _toggleAction = null;
            }
        }

        private void Start()
        {
            _lastKnownVrState = IsVrModeActive;
            ApplyModeLayout(_lastKnownVrState);
            UpdateFooterHint(_lastKnownVrState);
            SetMenuOpen(startOpen, reposition: startOpen && _lastKnownVrState && repositionOnOpenInVr);
        }

        private void Update()
        {
            bool vrActive = IsVrModeActive;
            if (!_layoutApplied || vrActive != _lastKnownVrState)
            {
                _lastKnownVrState = vrActive;
                ApplyModeLayout(vrActive);
                UpdateFooterHint(vrActive);
                BindCanvasEventCamera();
            }
        }

        public void ToggleMenu()
        {
            SetMenuOpen(!_isOpen, reposition: !_isOpen && IsVrModeActive && repositionOnOpenInVr);
        }

        public void SetMenuOpen(bool open, bool reposition = true)
        {
            _isOpen = open;
            if (menuVisualRoot != null)
                menuVisualRoot.SetActive(_isOpen);

            if (_isOpen)
            {
                bool vr = IsVrModeActive;
                ApplyModeLayout(vr);
                BindCanvasEventCamera();
                UpdateFooterHint(vr);
                if (vr && reposition)
                    RepositionInFrontOfCamera();
            }
        }

        public void SetUiOverlayCamera(Camera overlayCam)
        {
            pcUiOverlayCamera = overlayCam;
        }

        private Camera ResolvePcUiOverlayCamera()
        {
            if (pcUiOverlayCamera != null) return pcUiOverlayCamera;
            Camera main = Camera.main;
            if (main != null)
            {
                Transform t = main.transform.Find("UIOverlayCamera");
                if (t != null) pcUiOverlayCamera = t.GetComponent<Camera>();
            }
            return pcUiOverlayCamera;
        }

        private static void SetLayerRecursively(Transform root, int layer)
        {
            if (root == null) return;
            root.gameObject.layer = layer;
            for (int i = 0; i < root.childCount; i++)
                SetLayerRecursively(root.GetChild(i), layer);
        }

        /// <summary>
        /// Switches cleanly between VR World Space (with draggable TopGripBar)
        /// and PC Fixed Screen-Space (without TopGripBar, routed through URP 1.5x Supersampled + 8x MSAA Overlay Camera when available).
        /// </summary>
        public void ApplyModeLayout(bool vrActive)
        {
            _layoutApplied = true;
            bool pcFixed = !vrActive && useFixedOverlayInPcMode;

            if (topGripBarObject != null)
                topGripBarObject.SetActive(!pcFixed);

            if (topTabBarRect != null)
                topTabBarRect.anchoredPosition = new Vector2(0f, pcFixed ? -26f : -58f);
            if (headerDividerRect != null)
                headerDividerRect.anchoredPosition = new Vector2(0f, pcFixed ? -110f : -142f);
            if (contentAreaRect != null)
                contentAreaRect.offsetMax = new Vector2(-55f, pcFixed ? -126f : -158f);

            if (targetCanvas == null) return;
            RectTransform canvasRt = targetCanvas.GetComponent<RectTransform>();
            Camera overlayCam = ResolvePcUiOverlayCamera();
            Camera mainCam = Camera.main;

            if (pcFixed)
            {
                if (overlayCam != null)
                {
                    SetLayerRecursively(targetCanvas.transform, 5); // UI layer
                    overlayCam.enabled = true;
                    if (mainCam != null) mainCam.cullingMask &= ~(1 << 5);
                    targetCanvas.renderMode = RenderMode.ScreenSpaceCamera;
                    targetCanvas.worldCamera = overlayCam;
                    targetCanvas.planeDistance = 10f;
                }
                else
                {
                    targetCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
                    targetCanvas.worldCamera = null;
                }
                targetCanvas.pixelPerfect = false;
                if (targetCanvasScaler != null)
                {
                    targetCanvasScaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                    targetCanvasScaler.referenceResolution = pcReferenceResolution;
                    targetCanvasScaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
                    targetCanvasScaler.matchWidthOrHeight = 0.5f;
                }

                if (mainPanelRect != null)
                {
                    mainPanelRect.anchorMin = new Vector2(0f, 0.5f);
                    mainPanelRect.anchorMax = new Vector2(0f, 0.5f);
                    mainPanelRect.pivot = new Vector2(0f, 0.5f);
                    mainPanelRect.sizeDelta = new Vector2(1120f, 704f);
                    mainPanelRect.anchoredPosition = pcLeftCenterMargin;
                    mainPanelRect.localScale = Vector3.one * pcPanelScale;
                    mainPanelRect.localRotation = Quaternion.identity;
                }
            }
            else
            {
                if (overlayCam != null) overlayCam.enabled = false;
                if (mainCam != null) mainCam.cullingMask |= (1 << 5);
                targetCanvas.renderMode = RenderMode.WorldSpace;
                if (targetCanvasScaler != null)
                {
                    targetCanvasScaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
                    targetCanvasScaler.dynamicPixelsPerUnit = 4f;
                }

                if (canvasRt != null)
                {
                    canvasRt.sizeDelta = new Vector2(1120f, 748f);
                    canvasRt.localScale = Vector3.one * vrCanvasScale;
                    canvasRt.localPosition = Vector3.zero;
                    canvasRt.localRotation = Quaternion.identity;
                }

                if (mainPanelRect != null)
                {
                    mainPanelRect.anchorMin = Vector2.zero;
                    mainPanelRect.anchorMax = Vector2.one;
                    mainPanelRect.pivot = new Vector2(0.5f, 0.5f);
                    mainPanelRect.offsetMin = Vector2.zero;
                    mainPanelRect.offsetMax = Vector2.zero;
                    mainPanelRect.localScale = Vector3.one;
                    mainPanelRect.localRotation = Quaternion.identity;
                }
            }
        }

        public void RepositionInFrontOfCamera()
        {
            if (!IsVrModeActive && useFixedOverlayInPcMode)
                return;

            Camera cam = Camera.main;
            if (cam == null) return;

            Vector3 flatFwd = cam.transform.forward;
            flatFwd.y = 0f;
            if (flatFwd.sqrMagnitude < 1e-4f)
                flatFwd = Vector3.forward;
            flatFwd.Normalize();

            Vector3 pos = cam.transform.position
                + flatFwd * vrDistanceMeters
                + Vector3.up * vrVerticalOffsetMeters;
            transform.position = pos;
            transform.rotation = Quaternion.LookRotation(flatFwd, Vector3.up);
        }

        private void OnTogglePerformed(InputAction.CallbackContext ctx)
        {
            ToggleMenu();
        }

        private void BindCanvasEventCamera()
        {
            if (targetCanvas != null && targetCanvas.renderMode == RenderMode.WorldSpace && targetCanvas.worldCamera == null)
                targetCanvas.worldCamera = Camera.main;
        }

        private void UpdateFooterHint(bool vrActive)
        {
            if (footerBadgeText != null)
                footerBadgeText.text = vrActive ? vrFooterBadge : pcFooterBadge;
            if (footerHintText != null)
                footerHintText.text = vrActive ? vrFooterHint : pcFooterHint;
        }

#if UNITY_EDITOR
        public void EditorBindReferences(
            GameObject visualRoot,
            Canvas canvas,
            CanvasScaler scaler,
            RectTransform mainPanel,
            GameObject gripBar,
            RectTransform tabBar,
            RectTransform headerDiv,
            RectTransform contentArea,
            TMP_Text badgeText,
            TMP_Text hintText)
        {
            menuVisualRoot = visualRoot;
            targetCanvas = canvas;
            targetCanvasScaler = scaler;
            mainPanelRect = mainPanel;
            topGripBarObject = gripBar;
            topTabBarRect = tabBar;
            headerDividerRect = headerDiv;
            contentAreaRect = contentArea;
            footerBadgeText = badgeText;
            footerHintText = hintText;
        }
#endif
    }
}

