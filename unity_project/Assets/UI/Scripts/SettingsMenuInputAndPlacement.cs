using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;

namespace VRGame.UI
{
    /// <summary>
    /// Handles VR (OpenXR Left Thumbstick Click) and Desktop PC (Tab / Escape) menu toggle,
    /// camera-relative World Space placement, and automatic VR/PC footer hint switching.
    /// Strictly platform-agnostic OpenXR + Unity Input System (zero proprietary vendor SDKs).
    /// </summary>
    public class SettingsMenuInputAndPlacement : MonoBehaviour
    {
        [Header("Menu Root & Canvas")]
        [SerializeField] private GameObject menuVisualRoot;
        [SerializeField] private Canvas targetCanvas;
        [SerializeField] private bool startOpen = true;

        [Header("Placement")]
        [SerializeField] private float vrDistanceMeters = 1.05f;
        [SerializeField] private float pcDistanceMeters = 0.92f;
        [SerializeField] private float verticalOffsetMeters = -0.04f;
        [SerializeField] private bool repositionOnOpen = true;
        [SerializeField] private bool alignPitchInDesktopMode = true;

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

        public bool IsOpen => _isOpen;
        public bool IsVrModeActive => XRSettings.isDeviceActive;

        private void Awake()
        {
            if (menuVisualRoot == null)
                menuVisualRoot = gameObject;
            if (targetCanvas == null)
                targetCanvas = GetComponentInChildren<Canvas>(true);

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
            UpdateFooterHint(_lastKnownVrState);
            SetMenuOpen(startOpen, reposition: startOpen && repositionOnOpen);
        }

        private void Update()
        {
            bool vrActive = IsVrModeActive;
            if (vrActive != _lastKnownVrState)
            {
                _lastKnownVrState = vrActive;
                UpdateFooterHint(vrActive);
                BindCanvasEventCamera();
            }
        }

        public void ToggleMenu()
        {
            SetMenuOpen(!_isOpen, reposition: !_isOpen && repositionOnOpen);
        }

        public void SetMenuOpen(bool open, bool reposition = true)
        {
            _isOpen = open;
            if (menuVisualRoot != null)
                menuVisualRoot.SetActive(_isOpen);

            if (_isOpen)
            {
                BindCanvasEventCamera();
                UpdateFooterHint(IsVrModeActive);
                if (reposition)
                    RepositionInFrontOfCamera();
            }
        }

        public void RepositionInFrontOfCamera()
        {
            Camera cam = Camera.main;
            if (cam == null) return;

            bool vr = IsVrModeActive;
            float dist = vr ? vrDistanceMeters : pcDistanceMeters;

            if (!vr && alignPitchInDesktopMode)
            {
                Vector3 pos = cam.transform.position
                    + cam.transform.forward * dist
                    + cam.transform.up * verticalOffsetMeters;
                transform.position = pos;
                transform.rotation = Quaternion.LookRotation(cam.transform.forward, cam.transform.up);
            }
            else
            {
                Vector3 flatFwd = cam.transform.forward;
                flatFwd.y = 0f;
                if (flatFwd.sqrMagnitude < 1e-4f)
                    flatFwd = Vector3.forward;
                flatFwd.Normalize();

                Vector3 pos = cam.transform.position
                    + flatFwd * dist
                    + Vector3.up * verticalOffsetMeters;
                transform.position = pos;
                transform.rotation = Quaternion.LookRotation(flatFwd, Vector3.up);
            }
        }

        private void OnTogglePerformed(InputAction.CallbackContext ctx)
        {
            ToggleMenu();
        }

        private void BindCanvasEventCamera()
        {
            if (targetCanvas != null && targetCanvas.worldCamera == null)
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
            TMP_Text badgeText,
            TMP_Text hintText)
        {
            menuVisualRoot = visualRoot;
            targetCanvas = canvas;
            footerBadgeText = badgeText;
            footerHintText = hintText;
        }
#endif
    }
}
