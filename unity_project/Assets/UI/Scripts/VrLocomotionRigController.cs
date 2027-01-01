using System;
using System.Collections.Generic;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Movement;
using UnityEngine.XR.Interaction.Toolkit.UI;

namespace VRGame.UI
{
    /// <summary>
    /// Platform-agnostic OpenXR VR locomotion, viewpoint, speed, motion/scene cycling, and menu-pointer controller
    /// (strictly dormant on Desktop PC when XR is inactive).
    /// - Hides unused VR Template controller tooltip/callout/hand-menu UI cleanly.
    /// - Manages VR Menu Pointer Beams & Aiming Reticles (ZTest Always Overlay, Queue=4002/4003):
    ///     * Menu CLOSED: Pointers completely hidden.
    ///     * Menu OPEN: Full-length always-on-top beams reaching the exact menu surface hit point + glowing reticle dot.
    /// - Coordinates official Unity XRI 3.5.1 GrabMoveProvider (Left/Right Grip) + TwoHandedGrabMoveProvider
    ///   with full 3D XYZ space-grabbing (including vertical Y) and zero gravity/floor bounce.
    /// - Strictly locks VR space grab-move, right-stick camera rotation, and left-stick speed adjustment
    ///   whenever SettingsMenuUI is open (while menu is open, Grip moves the menu along the camera sphere).
    /// - When SettingsMenuUI is closed:
    ///     * Right Thumbstick: Smooth 2-axis Yaw + Pitch camera rotation (0.00 deg horizon Roll, 0.00 mm pivot drift).
    ///     * Left Thumbstick Up/Down: Smooth BPM speed increase/decrease.
    /// - Whenever AutoTransition is OFF (and not climax-locked):
    ///     * Left X button ({PrimaryButton}): Next motion (wraps last -> first).
    ///     * Left Y button ({SecondaryButton}): Previous motion (wraps first -> last).
    ///     * Right A button ({PrimaryButton}): Next scene (wraps last -> first).
    ///     * Right B button ({SecondaryButton}): Previous scene (wraps first -> last).
    /// - OpenXR Recenter reset (Quest Home button long-press -> XRInputSubsystem.trackingOriginUpdated) snaps
    ///   XR Origin cleanly back to the active partner's anatomical eye pose.
    /// Order 12850: runs strictly after PartnerEyeViewpointController [12800] and before DesktopOrbitCameraRig [12900].
    /// </summary>
    [DefaultExecutionOrder(12850)]
    public class VrLocomotionRigController : MonoBehaviour
    {
        public const string PointerOverlayShaderName = "VRGame/UI/VrPointerOverlay";
        public const string PointerBeamOpaqueShaderName = "VRGame/UI/VrPointerBeamOpaque";
        public const string ControllerTopmostShaderName = "VRGame/UI/VrControllerTopmost";
        public const int PointerBeamRenderQueue = 4005;
        public const int PointerReticleRenderQueue = 4006;
        public const int ControllerTopmostRenderQueue = 4010;
        public const int PointerBeamSortingOrder = 5500;
        public const int PointerReticleSortingOrder = 5600;
        public const int ControllerTopmostSortingOrder = 5800;

        [Header("Scene & XR Rig References")]
        [SerializeField] private XROrigin xrOrigin;
        [SerializeField] private Transform xrOriginRoot;
        [SerializeField] private Camera mainCamera;
        [SerializeField] private PartnerEyeViewpointController partnerEyeViewpoint;
        [SerializeField] private SettingsMenuController settingsMenu;
        [SerializeField] private SettingsMenuInputAndPlacement settingsMenuInput;

        [Header("Official XRI Grab-Move Providers (3D XYZ Space Grab)")]
        [SerializeField] private GrabMoveProvider leftGrabMoveProvider;
        [SerializeField] private GrabMoveProvider rightGrabMoveProvider;
        [SerializeField] private TwoHandedGrabMoveProvider twoHandedGrabMoveProvider;
        [SerializeField] private Transform leftControllerTransform;
        [SerializeField] private Transform rightControllerTransform;
        [SerializeField] private MonoBehaviour leftUiInteractorBehaviour;
        [SerializeField] private MonoBehaviour rightUiInteractorBehaviour;

        [Header("VR Always-On-Top Menu Pointers (Visible Only While Menu Is Open)")]
        [SerializeField] private Material pointerBeamOpaqueMaterial;
        [SerializeField] private Material pointerOverlayMaterial;
        [SerializeField] private float defaultOffMenuRayLengthMeters = 1.45f;
        [SerializeField] private float beamWidthStartMeters = 0.0038f;
        [SerializeField] private float beamWidthEndMeters = 0.0026f;
        [SerializeField] private float reticleDiameterMeters = 0.018f;
        [SerializeField] private Color beamHitColor = new Color(0.98f, 0.90f, 0.65f, 1.00f);
        [SerializeField] private Color beamIdleColor = new Color(0.95f, 0.97f, 1.00f, 1.00f);
        [SerializeField] private Color reticleHitColor = new Color(1.00f, 0.95f, 0.78f, 1.00f);

        [Header("Right-Stick Smooth 2-Axis Camera Rotation (Menu Closed Only)")]
        [Tooltip("Horizontal yaw turn speed in degrees/sec when pushing the right thumbstick left/right.")]
        [SerializeField] private float yawSpeedDegPerSec = 90f;
        [Tooltip("Vertical pitch turn speed in degrees/sec when pushing the right thumbstick up/down.")]
        [SerializeField] private float pitchSpeedDegPerSec = 65f;
        [Tooltip("Maximum vertical pitch tilt in degrees (prevents upside-down flip while keeping 0 deg roll).")]
        [Range(15f, 85f)] [SerializeField] private float maxPitchDeg = 80f;
        [Tooltip("Thumbstick deadzone to prevent controller drift.")]
        [Range(0.05f, 0.40f)] [SerializeField] private float stickDeadzone = 0.15f;
        [Tooltip("False (default): Right Stick UP looks UP, DOWN looks DOWN. True: inverted pitch.")]
        [SerializeField] private bool invertPitch = false;
        [Tooltip("Pause right-stick camera rotation while the right hand ray is hovering UI.")]
        [SerializeField] private bool pauseRightStickRotationOverUi = true;

        [Header("Left-Stick Up/Down BPM Speed Control (Menu Closed Only)")]
        [Tooltip("BPM change rate per second at full left-stick vertical deflection (UP = faster, DOWN = slower).")]
        [Range(10f, 140f)] [SerializeField] private float leftStickBpmSpeedPerSec = 55f;

        [Header("3D Grab-Move Safety Bounds")]
        [SerializeField] private bool clampPlayAreaBounds = true;
        [SerializeField] private Vector3 playAreaAnchorCenter = new Vector3(0f, 0.85f, 0f);
        [SerializeField] private float maxCameraRadiusMeters = 5.5f;

        public const float DefaultVrWorldScaleMultiplier = 1.3f;

        [Header("VR World Scale (Perceived 3D Scale via XR Origin IPD Scale)")]
        [Tooltip("Perceived VR world scale multiplier (>1.0 makes 3D models & room feel larger without altering physics/GPZ/IK). 1.3 = 1.3x perceived scale (XR Origin scale = 1/1.3).")]
        [Range(0.5f, 2.5f)]
        [SerializeField] private float vrWorldScaleMultiplier = DefaultVrWorldScaleMultiplier;
        [Tooltip("Maximum MainCamera nearClipPlane in VR so close-up viewing at enlarged scale never clips character skin.")]
        [SerializeField] private float vrNearClipPlaneMeters = 0.01f;

        [Header("OpenXR Home-Button Long-Press Recenter Reset")]
        [Tooltip("Listen to XRInputSubsystem.trackingOriginUpdated (Meta Quest Home button long-press / OpenXR recenter).")]
        [SerializeField] private bool resetViewpointOnTrackingOriginUpdated = true;
        [Tooltip("Ignore spurious runtime trackingOriginUpdated events right after startup (seconds).")]
        [SerializeField] private float recenterStartupGraceSec = 0.75f;
        [Tooltip("Minimum interval between consecutive recenter resets (seconds).")]
        [SerializeField] private float recenterDebounceSec = 0.25f;

        private InputAction _rightStickAction;
        private InputAction _leftStickAction;
        private InputAction _nextMotionXAction;
        private InputAction _prevMotionYAction;
        private InputAction _nextSceneAAction;
        private InputAction _prevSceneBAction;

        private readonly List<XRInputSubsystem> _subscribedSubsystems = new List<XRInputSubsystem>();
        private readonly List<XRInputSubsystem> _tempSubsystems = new List<XRInputSubsystem>();

        private sealed class PointerVisualRig
        {
            public GameObject root;
            public LineRenderer line;
            public GameObject reticleGo;
            public MeshRenderer reticleRenderer;
            public bool isHittingMenu;
            public float currentLengthMeters;
        }

        private PointerVisualRig _leftPointer;
        private PointerVisualRig _rightPointer;
        private Material _runtimeBeamMat;
        private Material _runtimeReticleMat;
        private static Texture2D _cachedReticleTexture;

        private float _worldYawDeg;
        private float _worldPitchDeg;
        private float _pitchRefHmdLocalYawDeg;
        private bool _poseStateInitialized;

        private float _enableTimeUnscaled;
        private float _lastRecenterResetTime = -10f;
        private bool _pendingRecenterReset;
        private int _pendingRecenterSettleFrames;
        private float _nextSubsystemScanTime;
        private int _rightUiHoverDepth;
        private bool _uiHoverBound;
        private bool _menuEventBound;

        public GrabMoveProvider LeftGrabMoveProvider => leftGrabMoveProvider;
        public GrabMoveProvider RightGrabMoveProvider => rightGrabMoveProvider;
        public TwoHandedGrabMoveProvider TwoHandedGrabMoveProvider => twoHandedGrabMoveProvider;
        public Transform LeftControllerTransform => leftControllerTransform;
        public Transform RightControllerTransform => rightControllerTransform;
        public float CurrentWorldYawDeg => _worldYawDeg;
        public float CurrentPitchDeg => _worldPitchDeg;
        public float MaxPitchDeg => maxPitchDeg;
        public int RecenterResetCount { get; private set; }
        public bool HasPendingRecenterReset => _pendingRecenterReset;

        public bool IsAnyMenuPointerVisible =>
            (_leftPointer != null && _leftPointer.root != null && _leftPointer.root.activeSelf) ||
            (_rightPointer != null && _rightPointer.root != null && _rightPointer.root.activeSelf);
        public bool IsRightReticleVisible =>
            _rightPointer != null && _rightPointer.reticleGo != null && _rightPointer.reticleGo.activeInHierarchy;
        public float RightPointerLengthMeters => _rightPointer != null ? _rightPointer.currentLengthMeters : 0f;
        public string ActivePointerShaderName =>
            _rightPointer != null && _rightPointer.line != null && _rightPointer.line.sharedMaterial != null && _rightPointer.line.sharedMaterial.shader != null
                ? _rightPointer.line.sharedMaterial.shader.name
                : "none";
        public int ActivePointerRenderQueue =>
            _rightPointer != null && _rightPointer.line != null && _rightPointer.line.sharedMaterial != null
                ? _rightPointer.line.sharedMaterial.renderQueue
                : -1;
        public int ActivePointerSortingOrder =>
            _rightPointer != null && _rightPointer.line != null
                ? _rightPointer.line.sortingOrder
                : -1;
        public float VrWorldScaleMultiplier => Mathf.Clamp(vrWorldScaleMultiplier, 0.5f, 2.5f);
        public float TargetVrRigLocalScale => 1f / VrWorldScaleMultiplier;

        private void Awake()
        {
            ResolveMissingReferences();
            ApplyVrWorldScale();
            DisableUnusedControllerUi();
            SuppressDefaultXriPointerVisuals();
            EnforceGrabMoveProviderSettings();
            SetupVrInputActions();
            SyncFromCurrentRigPose(resetPitch: true);
        }

        private void OnEnable()
        {
            _enableTimeUnscaled = Time.unscaledTime;
            ApplyVrWorldScale();
            _rightStickAction?.Enable();
            _leftStickAction?.Enable();
            _nextMotionXAction?.Enable();
            _prevMotionYAction?.Enable();
            _nextSceneAAction?.Enable();
            _prevSceneBAction?.Enable();
            DisableUnusedControllerUi();
            SuppressDefaultXriPointerVisuals();
            EnforceGrabMoveProviderSettings();
            BindUiHoverListeners();
            BindMenuOpenListener();
            SyncLocomotionLockForMenuState();
            RefreshTrackingOriginSubscriptions();
        }

        private void OnDisable()
        {
            _rightStickAction?.Disable();
            _leftStickAction?.Disable();
            _nextMotionXAction?.Disable();
            _prevMotionYAction?.Disable();
            _nextSceneAAction?.Disable();
            _prevSceneBAction?.Disable();
            SetMenuPointersVisible(false);
            UnbindUiHoverListeners();
            UnbindMenuOpenListener();
            UnsubscribeAllTrackingOrigins();
        }

        private void OnDestroy()
        {
            UnbindUiHoverListeners();
            UnbindMenuOpenListener();
            UnsubscribeAllTrackingOrigins();
            DisposeAction(ref _rightStickAction, null);
            DisposeAction(ref _leftStickAction, null);
            DisposeAction(ref _nextMotionXAction, OnNextMotionXPerformed);
            DisposeAction(ref _prevMotionYAction, OnPrevMotionYPerformed);
            DisposeAction(ref _nextSceneAAction, OnNextSceneAPerformed);
            DisposeAction(ref _prevSceneBAction, OnPrevSceneBPerformed);
            if (_runtimeBeamMat != null) { Destroy(_runtimeBeamMat); _runtimeBeamMat = null; }
            if (_runtimeReticleMat != null) { Destroy(_runtimeReticleMat); _runtimeReticleMat = null; }
        }

        /// <summary>
        /// Applies perceived VR world scale via XR Origin uniform localScale (1 / vrWorldScaleMultiplier)
        /// while keeping MainCamera's world eye position anchored and ensuring a safe VR nearClipPlane.
        /// Keeps XR Origin strictly at 1.0 on Desktop PC (!XRSettings.isDeviceActive).
        /// </summary>
        public void ApplyVrWorldScale(bool? vrActiveOverride = null)
        {
            if (xrOriginRoot == null || mainCamera == null)
                ResolveMissingReferences();
            if (xrOriginRoot == null)
                return;

            bool vrActive = vrActiveOverride.HasValue ? vrActiveOverride.Value : XRSettings.isDeviceActive;
            float desiredRigScale = vrActive ? TargetVrRigLocalScale : 1f;
            if (Mathf.Abs(xrOriginRoot.localScale.x - desiredRigScale) > 1e-4f ||
                Mathf.Abs(xrOriginRoot.localScale.y - desiredRigScale) > 1e-4f ||
                Mathf.Abs(xrOriginRoot.localScale.z - desiredRigScale) > 1e-4f)
            {
                Vector3 camWorldBefore = mainCamera != null ? mainCamera.transform.position : xrOriginRoot.position;
                xrOriginRoot.localScale = Vector3.one * desiredRigScale;
                if (mainCamera != null)
                {
                    Vector3 camWorldAfter = mainCamera.transform.position;
                    xrOriginRoot.position += (camWorldBefore - camWorldAfter);
                }
            }

            if (vrActive && mainCamera != null && vrNearClipPlaneMeters > 0.001f && mainCamera.nearClipPlane > vrNearClipPlaneMeters + 1e-4f)
                mainCamera.nearClipPlane = vrNearClipPlaneMeters;
        }

        private void LateUpdate()
        {
            // Strictly non-invasive on Desktop PC when no OpenXR HMD device is active.
            if (!XRSettings.isDeviceActive)
            {
                ApplyVrWorldScale(vrActiveOverride: false);
                if (IsAnyMenuPointerVisible)
                    SetMenuPointersVisible(false);
                return;
            }

            if (xrOriginRoot == null || mainCamera == null || settingsMenu == null || settingsMenuInput == null)
                ResolveMissingReferences();
            if (xrOriginRoot == null || mainCamera == null)
                return;

            ApplyVrWorldScale(vrActiveOverride: true);

            if (Time.unscaledTime >= _nextSubsystemScanTime)
            {
                RefreshTrackingOriginSubscriptions();
                _nextSubsystemScanTime = Time.unscaledTime + 1.0f;
            }

            // 1. Handle deferred OpenXR recenter (Quest Home button long-press) after TrackedPoseDriver settles.
            if (_pendingRecenterReset)
            {
                StepPendingRecenterReset();
                return;
            }

            if (!_poseStateInitialized)
                SyncFromCurrentRigPose(resetPitch: true);

            // 2. Enforce Menu-Open lock + update always-on-top VR menu pointers (visible ONLY when menu is open!).
            SyncLocomotionLockForMenuState();
            UpdateMenuPointers(vrActive: true);

            if (IsSettingsMenuOpen())
                return;

            float dt = Mathf.Clamp(Time.unscaledDeltaTime, 0f, 0.05f);

            // 3. Menu Closed: Smooth 2-axis Right Thumbstick Yaw + Pitch rotation (pivoted around camera eyes, 0 deg roll).
            if (_rightStickAction != null && (!pauseRightStickRotationOverUi || !IsRightHandOverUi()))
            {
                Vector2 rawRightStick = _rightStickAction.ReadValue<Vector2>();
                ApplyRightStickRotationStep(rawRightStick, dt);
            }

            // 4. Menu Closed: Left Thumbstick Up/Down BPM speed adjustment (UP = faster, DOWN = slower).
            if (_leftStickAction != null)
            {
                Vector2 rawLeftStick = _leftStickAction.ReadValue<Vector2>();
                ApplyLeftStickSpeedStep(rawLeftStick, dt);
            }

            // 5. Gentle spherical play-area clamp so 3D Grab-Move never flings camera out of the room bounds.
            if (clampPlayAreaBounds)
                ClampCameraWithinPlayArea();
        }

        /// <summary>
        /// Disables built-in VR Template truncated/depth-occluded pointer visuals (CurveVisualController,
        /// XRInteractorLineVisual, LineRenderer, Reticle) under Left/Right Controllers while keeping
        /// NearFarInteractor itself ENABLED so XRI UI clicks, hover, and scrolling work 100% natively.
        /// </summary>
        public void SuppressDefaultXriPointerVisuals()
        {
            SuppressDefaultPointersUnder(leftControllerTransform);
            SuppressDefaultPointersUnder(rightControllerTransform);
        }

        private void SuppressDefaultPointersUnder(Transform ctrlRoot)
        {
            if (ctrlRoot == null) return;

            Behaviour[] behaviours = ctrlRoot.GetComponentsInChildren<Behaviour>(true);
            for (int i = 0; i < behaviours.Length; i++)
            {
                Behaviour b = behaviours[i];
                if (b == null) continue;
                string tn = b.GetType().Name;
                if (tn == "CurveVisualController" ||
                    tn == "XRInteractorLineVisual" ||
                    tn == "XRInteractorReticleVisual")
                {
                    b.enabled = false;
                }
            }

            LineRenderer[] lines = ctrlRoot.GetComponentsInChildren<LineRenderer>(true);
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i] == null) continue;
                if (lines[i].gameObject.name.StartsWith("VrMenuPointer_", StringComparison.Ordinal))
                    continue;
                lines[i].enabled = false;
            }

            Transform[] xforms = ctrlRoot.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < xforms.Length; i++)
            {
                Transform t = xforms[i];
                if (t == null || t == ctrlRoot) continue;
                if (t.name.StartsWith("VrMenuPointer_", StringComparison.Ordinal))
                    continue;
                if (t.name.IndexOf("Reticle", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    t.name.IndexOf("Curve Visual", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    t.name.IndexOf("CurveVisual", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    t.name.IndexOf("Line Visual", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    t.name.IndexOf("LineVisual", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    if (t.gameObject.activeSelf)
                        t.gameObject.SetActive(false);
                }
            }
        }

        /// <summary>
        /// Updates or hides the always-on-top Left/Right VR Menu Pointers (public for deterministic batch verification).
        /// </summary>
        public void UpdateMenuPointers(bool vrActive)
        {
            bool showPointers = vrActive && IsSettingsMenuOpen();
            if (!showPointers)
            {
                SetMenuPointersVisible(false);
                return;
            }

            EnsurePointerRigs();
            UpdateSinglePointer(_leftPointer, leftControllerTransform, leftUiInteractorBehaviour);
            UpdateSinglePointer(_rightPointer, rightControllerTransform, rightUiInteractorBehaviour);
        }

        private void SetMenuPointersVisible(bool visible)
        {
            if (_leftPointer != null && _leftPointer.root != null && _leftPointer.root.activeSelf != visible)
                _leftPointer.root.SetActive(visible);
            if (_rightPointer != null && _rightPointer.root != null && _rightPointer.root.activeSelf != visible)
                _rightPointer.root.SetActive(visible);
        }

        private void UpdateSinglePointer(PointerVisualRig rig, Transform ctrlRoot, MonoBehaviour uiInteractor)
        {
            if (rig == null || rig.root == null || rig.line == null)
                return;

            Transform originTf = ResolvePointerOrigin(ctrlRoot, uiInteractor);
            if (originTf == null || !originTf.gameObject.activeInHierarchy)
            {
                if (rig.root.activeSelf)
                    rig.root.SetActive(false);
                return;
            }

            if (!rig.root.activeSelf)
                rig.root.SetActive(true);

            Vector3 startPos = originTf.position;
            Vector3 rayDir = originTf.forward.sqrMagnitude > 1e-5f ? originTf.forward.normalized : Vector3.forward;

            bool hitMenu = TryComputeMenuHitPoint(startPos, rayDir, uiInteractor, out Vector3 endPos, out Vector3 hitNormal);
            float rigScale = xrOriginRoot != null && xrOriginRoot.lossyScale.x > 0.05f ? xrOriginRoot.lossyScale.x : 1f;
            if (!hitMenu)
            {
                float fallbackLen = Mathf.Max(defaultOffMenuRayLengthMeters * rigScale,
                    settingsMenuInput != null ? settingsMenuInput.VrSphereRadiusMeters + 0.35f * rigScale : 1.45f * rigScale);
                endPos = startPos + rayDir * fallbackLen;
            }

            rig.isHittingMenu = hitMenu;
            rig.currentLengthMeters = Vector3.Distance(startPos, endPos);

            rig.line.startWidth = beamWidthStartMeters * rigScale;
            rig.line.endWidth = beamWidthEndMeters * rigScale;
            rig.line.SetPosition(0, startPos);
            rig.line.SetPosition(1, endPos);
            Color c = hitMenu ? beamHitColor : beamIdleColor;
            c.a = 1f;
            rig.line.startColor = c;
            rig.line.endColor = c;
            rig.line.sortingOrder = PointerBeamSortingOrder;

            if (rig.reticleGo != null)
            {
                if (rig.reticleGo.activeSelf != hitMenu)
                    rig.reticleGo.SetActive(hitMenu);

                if (hitMenu)
                {
                    Vector3 n = hitNormal.sqrMagnitude > 1e-5f ? hitNormal.normalized : -rayDir;
                    rig.reticleGo.transform.SetPositionAndRotation(
                        endPos + n * (0.002f * rigScale),
                        Quaternion.LookRotation(-n, Vector3.up));
                    rig.reticleGo.transform.localScale = Vector3.one * reticleDiameterMeters;
                    if (rig.reticleRenderer != null)
                        rig.reticleRenderer.sortingOrder = PointerReticleSortingOrder;
                }
            }
        }

        private bool TryComputeMenuHitPoint(
            Vector3 rayOrigin,
            Vector3 rayDir,
            MonoBehaviour uiInteractor,
            out Vector3 hitPos,
            out Vector3 hitNormal)
        {
            hitPos = Vector3.zero;
            hitNormal = -rayDir;

            // 1. Prefer live XRI UI raycast hit point (exact match with button/slider hover target!)
            if (uiInteractor is NearFarInteractor nearFar &&
                nearFar.TryGetCurrentUIRaycastResult(out RaycastResult nfHit) &&
                nfHit.isValid)
            {
                hitPos = nfHit.worldPosition;
                hitNormal = nfHit.worldNormal.sqrMagnitude > 1e-5f ? nfHit.worldNormal.normalized : -rayDir;
                return true;
            }

            if (uiInteractor is XRRayInteractor rayInteractor &&
                rayInteractor.TryGetCurrentUIRaycastResult(out RaycastResult rayHit) &&
                rayHit.isValid)
            {
                hitPos = rayHit.worldPosition;
                hitNormal = rayHit.worldNormal.sqrMagnitude > 1e-5f ? rayHit.worldNormal.normalized : -rayDir;
                return true;
            }

            // 2. Analytic ray-plane hit against SettingsMenuUI canvas rect (guarantees uninterrupted aiming
            //    even in batchmode or when 3D geometry lies between the hand and the always-on-top menu!)
            if (settingsMenu != null)
            {
                Canvas c = settingsMenu.GetComponentInChildren<Canvas>(false);
                if (c != null && c.renderMode == RenderMode.WorldSpace)
                {
                    Transform panelTf = c.transform.Find("MainPanel");
                    RectTransform rt = panelTf != null ? panelTf as RectTransform : c.GetComponent<RectTransform>();
                    if (rt != null)
                    {
                        Plane p = new Plane(-rt.forward, rt.position);
                        Ray r = new Ray(rayOrigin, rayDir);
                        if (p.Raycast(r, out float enter) && enter > 0.02f && enter < 8.0f)
                        {
                            Vector3 worldHit = r.GetPoint(enter);
                            Vector3 localHit = rt.InverseTransformPoint(worldHit);
                            Rect rect = rt.rect;
                            if (localHit.x >= rect.xMin - 24f && localHit.x <= rect.xMax + 24f &&
                                localHit.y >= rect.yMin - 24f && localHit.y <= rect.yMax + 24f)
                            {
                                hitPos = worldHit;
                                hitNormal = -rt.forward;
                                return true;
                            }
                        }
                    }
                }
            }

            return false;
        }

        private static Transform ResolvePointerOrigin(Transform ctrlRoot, MonoBehaviour uiInteractor)
        {
            if (uiInteractor is NearFarInteractor nearFar && nearFar.attachTransform != null)
                return nearFar.attachTransform;
            if (uiInteractor is XRRayInteractor rayInteractor && rayInteractor.rayOriginTransform != null)
                return rayInteractor.rayOriginTransform;
            return ctrlRoot;
        }

        private void EnsurePointerRigs()
        {
            Material beamMat = ResolvePointerBeamMaterial();
            Material reticleMat = ResolvePointerReticleMaterial();

            if (_leftPointer == null)
                _leftPointer = CreatePointerRig("VrMenuPointer_Left", beamMat, reticleMat);
            if (_rightPointer == null)
                _rightPointer = CreatePointerRig("VrMenuPointer_Right", beamMat, reticleMat);
        }

        private PointerVisualRig CreatePointerRig(string rigName, Material beamMat, Material reticleMat)
        {
            Transform parent = xrOriginRoot != null ? xrOriginRoot : transform;
            Transform existing = parent.Find(rigName);
            GameObject rootGo = existing != null ? existing.gameObject : new GameObject(rigName);
            if (existing == null)
                rootGo.transform.SetParent(parent, false);

            LineRenderer lr = rootGo.GetComponent<LineRenderer>();
            if (lr == null)
                lr = rootGo.AddComponent<LineRenderer>();
            lr.useWorldSpace = true;
            lr.positionCount = 2;
            lr.startWidth = beamWidthStartMeters;
            lr.endWidth = beamWidthEndMeters;
            lr.numCapVertices = 4;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            lr.alignment = LineAlignment.View;
            lr.sortingOrder = PointerBeamSortingOrder;
            if (beamMat != null)
                lr.sharedMaterial = beamMat;

            Transform existingRet = rootGo.transform.Find("ReticleDot");
            GameObject retGo;
            if (existingRet != null)
            {
                retGo = existingRet.gameObject;
            }
            else
            {
                retGo = GameObject.CreatePrimitive(PrimitiveType.Quad);
                retGo.name = "ReticleDot";
                retGo.transform.SetParent(rootGo.transform, false);
                var col = retGo.GetComponent<Collider>();
                if (col != null)
                {
                    if (Application.isPlaying) Destroy(col);
                    else DestroyImmediate(col);
                }
            }

            MeshRenderer retMr = retGo.GetComponent<MeshRenderer>();
            if (retMr != null)
            {
                retMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                retMr.receiveShadows = false;
                retMr.sortingOrder = PointerReticleSortingOrder;
                if (reticleMat != null)
                    retMr.sharedMaterial = reticleMat;
            }
            retGo.SetActive(false);
            rootGo.SetActive(false);

            return new PointerVisualRig
            {
                root = rootGo,
                line = lr,
                reticleGo = retGo,
                reticleRenderer = retMr
            };
        }

        private Material ResolvePointerBeamMaterial()
        {
            if (pointerBeamOpaqueMaterial != null && pointerBeamOpaqueMaterial.shader != null &&
                string.Equals(pointerBeamOpaqueMaterial.shader.name, PointerBeamOpaqueShaderName, StringComparison.Ordinal))
            {
                if (pointerBeamOpaqueMaterial.renderQueue == PointerBeamRenderQueue)
                    return pointerBeamOpaqueMaterial;

                if (_runtimeBeamMat != null)
                    return _runtimeBeamMat;

                _runtimeBeamMat = new Material(pointerBeamOpaqueMaterial)
                {
                    name = pointerBeamOpaqueMaterial.name + "_Runtime",
                    hideFlags = HideFlags.DontSave,
                    renderQueue = PointerBeamRenderQueue
                };
                return _runtimeBeamMat;
            }

            if (_runtimeBeamMat != null)
                return _runtimeBeamMat;

            Shader shader = Shader.Find(PointerBeamOpaqueShaderName);
            if (shader == null)
                shader = Shader.Find(PointerOverlayShaderName);
            if (shader == null)
                return null;

            _runtimeBeamMat = new Material(shader)
            {
                name = "VrMenuPointer_BeamOpaque_Runtime",
                hideFlags = HideFlags.DontSave,
                renderQueue = PointerBeamRenderQueue
            };
            _runtimeBeamMat.SetColor("_Color", Color.white);
            return _runtimeBeamMat;
        }

        private Material ResolvePointerReticleMaterial()
        {
            if (_runtimeReticleMat != null)
                return _runtimeReticleMat;

            Shader shader = pointerOverlayMaterial != null && pointerOverlayMaterial.shader != null
                ? pointerOverlayMaterial.shader
                : Shader.Find(PointerOverlayShaderName);
            if (shader == null)
                return null;

            if (_cachedReticleTexture == null)
                _cachedReticleTexture = CreateReticleTexture(64);

            _runtimeReticleMat = new Material(shader)
            {
                name = "VrMenuPointer_Reticle_Runtime",
                renderQueue = PointerReticleRenderQueue
            };
            _runtimeReticleMat.SetTexture("_MainTex", _cachedReticleTexture);
            _runtimeReticleMat.SetColor("_Color", reticleHitColor);
            return _runtimeReticleMat;
        }

        private static Texture2D CreateReticleTexture(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: false)
            {
                name = "VrMenuPointer_Reticle_Procedural",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };

            var pixels = new Color32[size * size];
            float half = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                float dy = (y - half) / half;
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - half) / half;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    // Crisp inner dot + champagne-gold outer ring with dark contrast halo for maximum legibility over any UI element
                    float outerRing = Mathf.Clamp01(1f - Mathf.Abs(r - 0.78f) / 0.14f);
                    float innerDot = Mathf.Clamp01((0.36f - r) / 0.12f);
                    float darkHalo = Mathf.Clamp01((0.98f - r) / 0.12f) * 0.55f;

                    float bright = Mathf.Clamp01(Mathf.Max(outerRing, innerDot));
                    float alpha = Mathf.Clamp01(Mathf.Max(bright, darkHalo));
                    byte rgb = (byte)Mathf.RoundToInt(Mathf.Lerp(24f, 255f, bright));
                    byte a = (byte)Mathf.RoundToInt(alpha * 255f);
                    pixels[y * size + x] = new Color32(rgb, rgb, rgb, a);
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply(updateMipmaps: false, makeNoLongerReadable: true);
            return tex;
        }

        /// <summary>
        /// Disables unused VR Template controller UI canvases, tooltips, callouts, and hand menus under XR Origin
        /// while leaving SettingsMenuUI, ClimaxCountdownHud, and SceneTransitionFader completely untouched.
        /// </summary>
        public void DisableUnusedControllerUi()
        {
            Transform root = xrOriginRoot != null ? xrOriginRoot : transform;
            if (root == null) return;

            // Disable TunnelingVignette (black ZTest-Always hemisphere on Main Camera) — never used and can black out PC/VR view!
            Transform[] transforms = root.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < transforms.Length; i++)
            {
                Transform t = transforms[i];
                if (t == null || IsProtectedRigTransform(t, root)) continue;
                string n = t.name;
                if (string.Equals(n, "TunnelingVignette", StringComparison.OrdinalIgnoreCase) ||
                    n.IndexOf("Tooltip", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Callout", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("HandMenu", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Hand Menu", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("ControllerUI", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Controller UI", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    if (t.gameObject.activeSelf)
                        t.gameObject.SetActive(false);
                }
            }

            Behaviour[] behaviours = root.GetComponentsInChildren<Behaviour>(true);
            for (int i = 0; i < behaviours.Length; i++)
            {
                Behaviour b = behaviours[i];
                if (b == null) continue;
                string tn = b.GetType().Name;
                if (tn == "Callout" || tn == "CalloutGazeController" || tn == "HandMenu" || tn == "TunnelingVignetteController")
                {
                    b.enabled = false;
                    if (!IsProtectedRigTransform(b.transform, root) && b.gameObject.activeSelf)
                        b.gameObject.SetActive(false);
                }
            }

            // Disable controller-attached UI canvases ONLY (STRICTLY protect SceneTransitionFader & ClimaxCountdownHud canvases under Main Camera!)
            Canvas[] canvases = root.GetComponentsInChildren<Canvas>(true);
            for (int i = 0; i < canvases.Length; i++)
            {
                Canvas c = canvases[i];
                if (c == null) continue;
                if (IsRuntimeHudOrFaderCanvas(c))
                    continue;

                c.enabled = false;
                if (!IsProtectedRigTransform(c.transform, root) && c.gameObject.activeSelf)
                    c.gameObject.SetActive(false);
            }
        }

        public static bool IsRuntimeHudOrFaderCanvas(Canvas c)
        {
            if (c == null) return false;
            string n = c.gameObject.name;
            if (string.Equals(n, "VrBlackoutCurtainCanvas", StringComparison.Ordinal) ||
                string.Equals(n, "PcBlackoutCurtainCanvas", StringComparison.Ordinal) ||
                string.Equals(n, "ClimaxCountdownHud_VR", StringComparison.Ordinal) ||
                string.Equals(n, "ClimaxCountdownHud_PC", StringComparison.Ordinal) ||
                string.Equals(n, VrControllerGuideUi.LeftGuideCanvasName, StringComparison.Ordinal) ||
                string.Equals(n, VrControllerGuideUi.RightGuideCanvasName, StringComparison.Ordinal))
                return true;

            return c.GetComponentInParent<SettingsMenuController>(true) != null ||
                   c.GetComponentInParent<ClimaxCountdownHud>(true) != null ||
                   c.GetComponentInParent<SceneTransitionFader>(true) != null ||
                   c.GetComponentInParent<VrControllerGuideUi>(true) != null;
        }

        private bool IsProtectedRigTransform(Transform t, Transform root)
        {
            if (t == null || t == root) return true;
            if (t == leftControllerTransform || t == rightControllerTransform) return true;
            if (mainCamera != null && t == mainCamera.transform) return true;
            string n = t.name;
            return string.Equals(n, "Camera Offset", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(n, "Left Controller", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(n, "Right Controller", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Ensures official XRI GrabMoveProviders allow full 3D XYZ movement (including vertical Y) with zero gravity,
        /// and TwoHandedGrabMoveProvider translates seamlessly without unintended rotation or scaling.
        /// </summary>
        public void EnforceGrabMoveProviderSettings()
        {
            bool allowGrab = !IsSettingsMenuOpen();
            ConfigureSingleGrabProvider(leftGrabMoveProvider, leftControllerTransform, allowGrab);
            ConfigureSingleGrabProvider(rightGrabMoveProvider, rightControllerTransform, allowGrab);

            if (twoHandedGrabMoveProvider != null)
            {
                twoHandedGrabMoveProvider.enableFreeXMovement = true;
                twoHandedGrabMoveProvider.enableFreeYMovement = true;
                twoHandedGrabMoveProvider.enableFreeZMovement = true;
                twoHandedGrabMoveProvider.useGravity = false;
                twoHandedGrabMoveProvider.enableRotation = false;
                twoHandedGrabMoveProvider.enableScaling = false;
                twoHandedGrabMoveProvider.overrideSharedSettingsOnInit = true;
                if (leftGrabMoveProvider != null)
                    twoHandedGrabMoveProvider.leftGrabMoveProvider = leftGrabMoveProvider;
                if (rightGrabMoveProvider != null)
                    twoHandedGrabMoveProvider.rightGrabMoveProvider = rightGrabMoveProvider;
                if (twoHandedGrabMoveProvider.enabled != allowGrab)
                    twoHandedGrabMoveProvider.enabled = allowGrab;
            }
        }

        /// <summary>
        /// Enables official XRI GrabMove locomotion ONLY when the Settings Menu is closed;
        /// immediately disables it while the Settings Menu is open so gripping moves only the menu.
        /// </summary>
        public void SyncLocomotionLockForMenuState()
        {
            bool allowLocomotion = !IsSettingsMenuOpen();
            if (leftGrabMoveProvider != null)
            {
                leftGrabMoveProvider.canMove = allowLocomotion;
                if (leftGrabMoveProvider.enabled != allowLocomotion)
                    leftGrabMoveProvider.enabled = allowLocomotion;
            }
            if (rightGrabMoveProvider != null)
            {
                rightGrabMoveProvider.canMove = allowLocomotion;
                if (rightGrabMoveProvider.enabled != allowLocomotion)
                    rightGrabMoveProvider.enabled = allowLocomotion;
            }
            if (twoHandedGrabMoveProvider != null && twoHandedGrabMoveProvider.enabled != allowLocomotion)
            {
                twoHandedGrabMoveProvider.enabled = allowLocomotion;
            }
        }

        public bool IsSettingsMenuOpen()
        {
            if (settingsMenuInput == null && settingsMenu != null)
                settingsMenuInput = settingsMenu.GetComponent<SettingsMenuInputAndPlacement>();
            return settingsMenuInput != null && settingsMenuInput.IsOpen;
        }

        private static void ConfigureSingleGrabProvider(GrabMoveProvider provider, Transform ctrlTransform, bool allowMove)
        {
            if (provider == null) return;
            provider.canMove = allowMove;
            provider.enableFreeXMovement = true;
            provider.enableFreeYMovement = true;
            provider.enableFreeZMovement = true;
            provider.useGravity = false;
            if (ctrlTransform != null && provider.controllerTransform == null)
                provider.controllerTransform = ctrlTransform;
            if (provider.enabled != allowMove)
                provider.enabled = allowMove;
        }

        /// <summary>
        /// Synchronizes internal Yaw/Pitch tracking from XR Origin's current transform (e.g. after startup snap,
        /// scene switch, or Quest Home-button recenter).
        /// </summary>
        public void SyncFromCurrentRigPose(bool resetPitch = true)
        {
            if (xrOriginRoot == null || mainCamera == null)
                ResolveMissingReferences();
            if (xrOriginRoot == null)
                return;

            float hmdLocalYaw = ComputeHmdLocalYawDeg();
            _pitchRefHmdLocalYawDeg = hmdLocalYaw;

            if (resetPitch)
            {
                _worldPitchDeg = 0f;
                float rigYaw = xrOriginRoot.eulerAngles.y;
                _worldYawDeg = NormalizeSignedAngle(rigYaw + _pitchRefHmdLocalYawDeg);
                Quaternion levelRot = Quaternion.Euler(0f, rigYaw, 0f);
                if (Quaternion.Angle(xrOriginRoot.rotation, levelRot) > 1e-4f)
                {
                    Vector3 camPosW = mainCamera != null ? mainCamera.transform.position : xrOriginRoot.position;
                    Vector3 camLocalInRig = Quaternion.Inverse(xrOriginRoot.rotation) * (camPosW - xrOriginRoot.position);
                    xrOriginRoot.SetPositionAndRotation(camPosW - levelRot * camLocalInRig, levelRot);
                }
            }
            else
            {
                Vector3 rigFwd = xrOriginRoot.rotation * (Quaternion.Euler(0f, _pitchRefHmdLocalYawDeg, 0f) * Vector3.forward);
                Vector3 flatFwd = new Vector3(rigFwd.x, 0f, rigFwd.z);
                if (flatFwd.sqrMagnitude > 1e-5f)
                    _worldYawDeg = NormalizeSignedAngle(Mathf.Atan2(flatFwd.x, flatFwd.z) * Mathf.Rad2Deg);
                float pitchRad = Mathf.Asin(Mathf.Clamp(-rigFwd.y, -1f, 1f));
                _worldPitchDeg = Mathf.Clamp(pitchRad * Mathf.Rad2Deg, -maxPitchDeg, maxPitchDeg);
            }

            _poseStateInitialized = true;
        }

        /// <summary>
        /// Sets the internal zero-roll Yaw/Pitch/HMD-ref state explicitly (used by PartnerEyeViewpointController
        /// when snapping into Supine with an initial downward framing pitch or level scenes with pitch=0).
        /// </summary>
        public void SetPoseStateExplicit(float worldYawDeg, float worldPitchDeg, float hmdLocalYawDeg)
        {
            _worldYawDeg = NormalizeSignedAngle(worldYawDeg);
            _worldPitchDeg = Mathf.Clamp(worldPitchDeg, -maxPitchDeg, maxPitchDeg);
            _pitchRefHmdLocalYawDeg = NormalizeSignedAngle(hmdLocalYawDeg);
            _poseStateInitialized = true;
        }

        /// <summary>
        /// Applies one frame of smooth 2-axis right-stick rotation (Yaw + Pitch) pivoted around Main Camera's world position.
        /// Blocked whenever SettingsMenuUI is open. Guarantees 0.00 deg horizon Roll and 0.00 mm eye pivot drift.
        /// </summary>
        public bool ApplyRightStickRotationStep(Vector2 stickInput, float dt)
        {
            if (IsSettingsMenuOpen())
                return false;
            if (xrOriginRoot == null || mainCamera == null || dt <= 0f)
                return false;

            if (!_poseStateInitialized)
                SyncFromCurrentRigPose(resetPitch: false);

            float sx = ApplyDeadzone(stickInput.x, stickDeadzone);
            float sy = ApplyDeadzone(stickInput.y, stickDeadzone);
            if (Mathf.Abs(sx) < 1e-4f && Mathf.Abs(sy) < 1e-4f)
                return false;

            if (Mathf.Abs(sy) > 1e-4f && Mathf.Abs(_worldPitchDeg) < 0.01f)
            {
                float hmdLocalYaw = ComputeHmdLocalYawDeg();
                float rigYaw = NormalizeSignedAngle(_worldYawDeg - _pitchRefHmdLocalYawDeg);
                _pitchRefHmdLocalYawDeg = hmdLocalYaw;
                _worldYawDeg = NormalizeSignedAngle(rigYaw + _pitchRefHmdLocalYawDeg);
            }

            float deltaYaw = sx * yawSpeedDegPerSec * dt;
            float pitchSign = invertPitch ? 1f : -1f; // Unity Euler +X looks down, -X looks up; stick +Y looks up by default
            float deltaPitch = sy * pitchSign * pitchSpeedDegPerSec * dt;

            _worldYawDeg = NormalizeSignedAngle(_worldYawDeg + deltaYaw);
            _worldPitchDeg = Mathf.Clamp(_worldPitchDeg + deltaPitch, -maxPitchDeg, maxPitchDeg);

            Quaternion oldRot = xrOriginRoot.rotation;
            Vector3 camPosW = mainCamera.transform.position;
            Vector3 camLocalInRig = Quaternion.Inverse(oldRot) * (camPosW - xrOriginRoot.position);

            Quaternion newRot =
                Quaternion.Euler(0f, _worldYawDeg, 0f) *
                Quaternion.Euler(_worldPitchDeg, 0f, 0f) *
                Quaternion.Euler(0f, -_pitchRefHmdLocalYawDeg, 0f);

            Vector3 newPos = camPosW - (newRot * camLocalInRig);
            xrOriginRoot.SetPositionAndRotation(newPos, newRot);
            return true;
        }

        /// <summary>
        /// Adjusts BPM smoothly from Left Thumbstick vertical deflection (UP = faster, DOWN = slower).
        /// Strictly active ONLY while SettingsMenuUI is closed and manual speed control is unlocked.
        /// </summary>
        public bool ApplyLeftStickSpeedStep(Vector2 leftStickInput, float dt)
        {
            if (DemoEditionPolicy.IsDemoEdition)
                return false;
            if (IsSettingsMenuOpen())
                return false;
            if (settingsMenu == null || dt <= 0f)
                return false;
            if (settingsMenu.IsManualControlLocked)
                return false;

            float sy = ApplyDeadzone(leftStickInput.y, stickDeadzone);
            if (Mathf.Abs(sy) < 1e-4f)
                return false;

            float minBpm = settingsMenu.Catalog != null ? settingsMenu.Catalog.minBpm : 0f;
            float maxBpm = settingsMenu.Catalog != null ? settingsMenu.Catalog.maxBpm : 140f;
            float nextBpm = Mathf.Clamp(settingsMenu.CurrentBpm + sy * leftStickBpmSpeedPerSec * dt, minBpm, maxBpm);
            if (Mathf.Abs(nextBpm - settingsMenu.CurrentBpm) < 1e-4f)
                return false;

            settingsMenu.SetBpmContinuous(nextBpm, fromAutoTransition: false);
            return true;
        }

        /// <summary>
        /// Cycles active motion slot by delta (+1 for X button / next, -1 for Y button / previous)
        /// with circular wrap-around (first <-> last). Strictly disabled while SettingsMenuUI is open,
        /// AutoTransition is enabled, or a climax voice sequence lock is held.
        /// </summary>
        public bool HandleMotionCycleButton(int delta)
        {
            if (DemoEditionPolicy.IsDemoEdition)
                return false;
            if (IsSettingsMenuOpen())
                return false;
            if (settingsMenu == null)
                ResolveMissingReferences();
            if (settingsMenu == null)
                return false;

            return settingsMenu.StepActiveMotionSlotWrapped(delta);
        }

        /// <summary>
        /// Cycles active scene by delta (+1 for A button / next, -1 for B button / previous)
        /// with circular wrap-around (first <-> last). Strictly disabled while SettingsMenuUI is open,
        /// AutoTransition is enabled, a climax lock is held, or a scene blackout fade is active.
        /// </summary>
        public bool HandleSceneCycleButton(int delta)
        {
            if (DemoEditionPolicy.IsDemoEdition)
                return false;
            if (IsSettingsMenuOpen())
                return false;
            if (settingsMenu == null)
                ResolveMissingReferences();
            if (settingsMenu == null)
                return false;

            return settingsMenu.StepActiveSceneWrapped(delta);
        }

        public void NotifyTrackingOriginUpdatedForTesting(bool bypassGrace = true)
        {
            if (bypassGrace)
            {
                _enableTimeUnscaled = Time.unscaledTime - Mathf.Max(2f, recenterStartupGraceSec + 1f);
                _lastRecenterResetTime = -10f;
            }
            HandleTrackingOriginUpdatedInternal();
        }

        public bool StepPendingRecenterReset()
        {
            if (!_pendingRecenterReset)
                return false;

            if (_pendingRecenterSettleFrames > 0)
            {
                _pendingRecenterSettleFrames--;
                return false;
            }

            _pendingRecenterReset = false;
            _worldPitchDeg = 0f;

            bool snapped = false;
            if (partnerEyeViewpoint != null)
            {
                snapped = partnerEyeViewpoint.SnapVrOriginImmediatelyNow();
                if (!snapped)
                {
                    SyncFromCurrentRigPose(resetPitch: true);
                    partnerEyeViewpoint.RequestSnapToPartnerEye(settleFrames: 0);
                }
            }
            else if (xrOriginRoot != null)
            {
                SyncFromCurrentRigPose(resetPitch: true);
                snapped = true;
            }

            RecenterResetCount++;
            return snapped;
        }

        private void OnNextMotionXPerformed(InputAction.CallbackContext ctx)
        {
            if (!ctx.performed || !isActiveAndEnabled || !XRSettings.isDeviceActive)
                return;
            HandleMotionCycleButton(+1);
        }

        private void OnPrevMotionYPerformed(InputAction.CallbackContext ctx)
        {
            if (!ctx.performed || !isActiveAndEnabled || !XRSettings.isDeviceActive)
                return;
            HandleMotionCycleButton(-1);
        }

        private void OnNextSceneAPerformed(InputAction.CallbackContext ctx)
        {
            if (!ctx.performed || !isActiveAndEnabled || !XRSettings.isDeviceActive)
                return;
            HandleSceneCycleButton(+1);
        }

        private void OnPrevSceneBPerformed(InputAction.CallbackContext ctx)
        {
            if (!ctx.performed || !isActiveAndEnabled || !XRSettings.isDeviceActive)
                return;
            HandleSceneCycleButton(-1);
        }

        private void OnMenuOpenChanged(bool isOpen)
        {
            if (isOpen)
                SuppressDefaultXriPointerVisuals();
            SyncLocomotionLockForMenuState();
            UpdateMenuPointers(vrActive: XRSettings.isDeviceActive);
        }

        private void OnTrackingOriginUpdated(XRInputSubsystem subsystem)
        {
            HandleTrackingOriginUpdatedInternal();
        }

        private void HandleTrackingOriginUpdatedInternal()
        {
            if (!resetViewpointOnTrackingOriginUpdated)
                return;

            float now = Time.unscaledTime;
            if (now - _enableTimeUnscaled < recenterStartupGraceSec)
                return;
            if (now - _lastRecenterResetTime < recenterDebounceSec)
                return;

            _lastRecenterResetTime = now;
            _pendingRecenterReset = true;
            _pendingRecenterSettleFrames = 1;
        }

        private void ClampCameraWithinPlayArea()
        {
            if (xrOriginRoot == null || mainCamera == null || maxCameraRadiusMeters <= 0.1f)
                return;

            Vector3 camPos = mainCamera.transform.position;
            Vector3 offset = camPos - playAreaAnchorCenter;
            float maxSqr = maxCameraRadiusMeters * maxCameraRadiusMeters;
            if (offset.sqrMagnitude > maxSqr)
            {
                Vector3 clampedCam = playAreaAnchorCenter + offset.normalized * maxCameraRadiusMeters;
                xrOriginRoot.position += (clampedCam - camPos);
            }
        }

        private float ComputeHmdLocalYawDeg()
        {
            if (xrOriginRoot == null || mainCamera == null)
                return 0f;

            Quaternion relRot = Quaternion.Inverse(xrOriginRoot.rotation) * mainCamera.transform.rotation;
            Vector3 relFwd = relRot * Vector3.forward;
            relFwd.y = 0f;
            if (relFwd.sqrMagnitude < 1e-5f)
            {
                Vector3 relUp = relRot * Vector3.up;
                relUp.y = 0f;
                if (relUp.sqrMagnitude < 1e-5f)
                    return 0f;
                relFwd = (relRot * Vector3.forward).y < 0f ? relUp : -relUp;
            }
            relFwd.Normalize();
            return NormalizeSignedAngle(Mathf.Atan2(relFwd.x, relFwd.z) * Mathf.Rad2Deg);
        }

        private bool IsRightHandOverUi()
        {
            if (rightUiInteractorBehaviour == null || !rightUiInteractorBehaviour.isActiveAndEnabled)
                return false;

            if (_rightUiHoverDepth > 0)
                return true;

            if (rightUiInteractorBehaviour is XRRayInteractor ray)
                return ray.IsOverUIGameObject();

            return false;
        }

        private void BindUiHoverListeners()
        {
            if (_uiHoverBound || rightUiInteractorBehaviour == null)
                return;

            if (rightUiInteractorBehaviour is NearFarInteractor nearFar)
            {
                nearFar.uiHoverEntered.AddListener(OnRightUiHoverEntered);
                nearFar.uiHoverExited.AddListener(OnRightUiHoverExited);
                _uiHoverBound = true;
            }
            else if (rightUiInteractorBehaviour is XRRayInteractor ray)
            {
                ray.uiHoverEntered.AddListener(OnRightUiHoverEntered);
                ray.uiHoverExited.AddListener(OnRightUiHoverExited);
                _uiHoverBound = true;
            }
        }

        private void UnbindUiHoverListeners()
        {
            _rightUiHoverDepth = 0;
            if (!_uiHoverBound || rightUiInteractorBehaviour == null)
            {
                _uiHoverBound = false;
                return;
            }

            if (rightUiInteractorBehaviour is NearFarInteractor nearFar)
            {
                nearFar.uiHoverEntered.RemoveListener(OnRightUiHoverEntered);
                nearFar.uiHoverExited.RemoveListener(OnRightUiHoverExited);
            }
            else if (rightUiInteractorBehaviour is XRRayInteractor ray)
            {
                ray.uiHoverEntered.RemoveListener(OnRightUiHoverEntered);
                ray.uiHoverExited.RemoveListener(OnRightUiHoverExited);
            }
            _uiHoverBound = false;
        }

        private void BindMenuOpenListener()
        {
            if (_menuEventBound || settingsMenuInput == null)
                return;
            settingsMenuInput.OnMenuOpenChanged += OnMenuOpenChanged;
            _menuEventBound = true;
        }

        private void UnbindMenuOpenListener()
        {
            if (!_menuEventBound || settingsMenuInput == null)
            {
                _menuEventBound = false;
                return;
            }
            settingsMenuInput.OnMenuOpenChanged -= OnMenuOpenChanged;
            _menuEventBound = false;
        }

        private void OnRightUiHoverEntered(UIHoverEventArgs args) => _rightUiHoverDepth++;
        private void OnRightUiHoverExited(UIHoverEventArgs args) => _rightUiHoverDepth = Mathf.Max(0, _rightUiHoverDepth - 1);

        private void SetupVrInputActions()
        {
            if (_rightStickAction == null)
            {
                _rightStickAction = new InputAction("VrCameraTurn2D", InputActionType.Value, expectedControlType: "Vector2");
                _rightStickAction.AddBinding("<XRController>{RightHand}/{Primary2DAxis}");
                _rightStickAction.AddBinding("<XRController>{RightHand}/thumbstick");
            }

            if (_leftStickAction == null)
            {
                _leftStickAction = new InputAction("VrBpmSpeed2D", InputActionType.Value, expectedControlType: "Vector2");
                _leftStickAction.AddBinding("<XRController>{LeftHand}/{Primary2DAxis}");
                _leftStickAction.AddBinding("<XRController>{LeftHand}/thumbstick");
            }

            if (_nextMotionXAction == null)
            {
                _nextMotionXAction = new InputAction("VrMotionNextX", InputActionType.Button);
                // Left Hand PrimaryButton = X -> Next motion (+1, wraps last -> first)
                _nextMotionXAction.AddBinding("<XRController>{LeftHand}/{PrimaryButton}");
                _nextMotionXAction.AddBinding("<XRController>{LeftHand}/primaryButton");
                _nextMotionXAction.performed += OnNextMotionXPerformed;
            }

            if (_prevMotionYAction == null)
            {
                _prevMotionYAction = new InputAction("VrMotionPrevY", InputActionType.Button);
                // Left Hand SecondaryButton = Y -> Previous motion (-1, wraps first -> last)
                _prevMotionYAction.AddBinding("<XRController>{LeftHand}/{SecondaryButton}");
                _prevMotionYAction.AddBinding("<XRController>{LeftHand}/secondaryButton");
                _prevMotionYAction.performed += OnPrevMotionYPerformed;
            }

            if (_nextSceneAAction == null)
            {
                _nextSceneAAction = new InputAction("VrSceneNextA", InputActionType.Button);
                // Right Hand PrimaryButton = A -> Next scene (+1, wraps last -> first)
                _nextSceneAAction.AddBinding("<XRController>{RightHand}/{PrimaryButton}");
                _nextSceneAAction.AddBinding("<XRController>{RightHand}/primaryButton");
                _nextSceneAAction.performed += OnNextSceneAPerformed;
            }

            if (_prevSceneBAction == null)
            {
                _prevSceneBAction = new InputAction("VrScenePrevB", InputActionType.Button);
                // Right Hand SecondaryButton = B -> Previous scene (-1, wraps first -> last)
                _prevSceneBAction.AddBinding("<XRController>{RightHand}/{SecondaryButton}");
                _prevSceneBAction.AddBinding("<XRController>{RightHand}/secondaryButton");
                _prevSceneBAction.performed += OnPrevSceneBPerformed;
            }
        }

        private static void DisposeAction(ref InputAction action, Action<InputAction.CallbackContext> callback)
        {
            if (action == null) return;
            if (callback != null)
                action.performed -= callback;
            action.Disable();
            action.Dispose();
            action = null;
        }

        private void RefreshTrackingOriginSubscriptions()
        {
            _tempSubsystems.Clear();
            SubsystemManager.GetSubsystems(_tempSubsystems);

            for (int i = 0; i < _tempSubsystems.Count; i++)
            {
                XRInputSubsystem sub = _tempSubsystems[i];
                if (sub == null || _subscribedSubsystems.Contains(sub))
                    continue;

                sub.trackingOriginUpdated += OnTrackingOriginUpdated;
                _subscribedSubsystems.Add(sub);
            }
        }

        private void UnsubscribeAllTrackingOrigins()
        {
            for (int i = 0; i < _subscribedSubsystems.Count; i++)
            {
                if (_subscribedSubsystems[i] != null)
                    _subscribedSubsystems[i].trackingOriginUpdated -= OnTrackingOriginUpdated;
            }
            _subscribedSubsystems.Clear();
        }

        private void ResolveMissingReferences()
        {
            if (xrOrigin == null)
                xrOrigin = GetComponent<XROrigin>();
            if (xrOriginRoot == null)
                xrOriginRoot = xrOrigin != null ? xrOrigin.transform : transform;
            if (mainCamera == null && xrOrigin != null)
                mainCamera = xrOrigin.Camera;
            if (mainCamera == null)
                mainCamera = GetComponentInChildren<Camera>(true);
            if (mainCamera == null)
                mainCamera = Camera.main;
            if (partnerEyeViewpoint == null)
                partnerEyeViewpoint = FindFirstObjectByType<PartnerEyeViewpointController>(FindObjectsInactive.Include);
            if (settingsMenu == null)
                settingsMenu = FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
            if (settingsMenuInput == null && settingsMenu != null)
                settingsMenuInput = settingsMenu.GetComponent<SettingsMenuInputAndPlacement>();
            if (settingsMenuInput == null)
                settingsMenuInput = FindFirstObjectByType<SettingsMenuInputAndPlacement>(FindObjectsInactive.Include);
        }

        private static float ApplyDeadzone(float value, float deadzone)
        {
            float abs = Mathf.Abs(value);
            if (abs <= deadzone)
                return 0f;
            float scaled = (abs - deadzone) / Mathf.Max(1e-4f, 1f - deadzone);
            return Mathf.Sign(value) * Mathf.Clamp01(scaled);
        }

        private static float NormalizeSignedAngle(float deg)
        {
            deg %= 360f;
            if (deg > 180f) deg -= 360f;
            if (deg < -180f) deg += 360f;
            return deg;
        }

#if UNITY_EDITOR
        public void EditorBindReferences(
            XROrigin origin,
            Transform originRoot,
            Camera cam,
            PartnerEyeViewpointController eyeView,
            SettingsMenuController menu,
            SettingsMenuInputAndPlacement menuInput,
            GrabMoveProvider leftGrab,
            GrabMoveProvider rightGrab,
            TwoHandedGrabMoveProvider twoHandedGrab,
            Transform leftCtrl,
            Transform rightCtrl,
            MonoBehaviour leftUiInteractor,
            MonoBehaviour rightUiInteractor,
            Material pointerOverlayMat,
            Material pointerBeamOpaqueMat = null)
        {
            xrOrigin = origin;
            xrOriginRoot = originRoot != null ? originRoot : (origin != null ? origin.transform : transform);
            mainCamera = cam;
            partnerEyeViewpoint = eyeView;
            settingsMenu = menu;
            settingsMenuInput = menuInput;
            leftGrabMoveProvider = leftGrab;
            rightGrabMoveProvider = rightGrab;
            twoHandedGrabMoveProvider = twoHandedGrab;
            leftControllerTransform = leftCtrl;
            rightControllerTransform = rightCtrl;
            leftUiInteractorBehaviour = leftUiInteractor;
            rightUiInteractorBehaviour = rightUiInteractor;
            pointerOverlayMaterial = pointerOverlayMat;
            if (pointerBeamOpaqueMat != null)
                pointerBeamOpaqueMaterial = pointerBeamOpaqueMat;
            beamWidthStartMeters = 0.0038f;
            beamWidthEndMeters = 0.0026f;
            beamHitColor = new Color(0.98f, 0.90f, 0.65f, 1.00f);
            beamIdleColor = new Color(0.95f, 0.97f, 1.00f, 1.00f);
            DisableUnusedControllerUi();
            SuppressDefaultXriPointerVisuals();
            EnforceGrabMoveProviderSettings();
            SyncFromCurrentRigPose(resetPitch: true);
        }
#endif
    }
}
