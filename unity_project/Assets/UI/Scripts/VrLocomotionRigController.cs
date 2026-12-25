using System;
using System.Collections.Generic;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Movement;
using UnityEngine.XR.Interaction.Toolkit.UI;

namespace VRGame.UI
{
    /// <summary>
    /// Platform-agnostic OpenXR VR locomotion, viewpoint, speed & motion-cycling controller
    /// (strictly dormant on Desktop PC when XR is inactive).
    /// - Hides unused VR Template controller tooltip/callout/hand-menu UI cleanly.
    /// - Coordinates official Unity XRI 3.5.1 GrabMoveProvider (Left/Right Grip) + TwoHandedGrabMoveProvider
    ///   with full 3D XYZ space-grabbing (including vertical Y) and zero gravity/floor bounce.
    /// - Strictly locks VR space grab-move, right-stick camera rotation, and left-stick speed adjustment
    ///   whenever SettingsMenuUI is open (while menu is open, Grip moves the menu via SettingsMenuGripHandle).
    /// - When SettingsMenuUI is closed:
    ///     * Right Thumbstick: Smooth 2-axis Yaw + Pitch camera rotation (0.00 deg horizon Roll, 0.00 mm pivot drift).
    ///     * Left Thumbstick Up/Down: Smooth BPM speed increase/decrease.
    /// - Whenever AutoTransition is OFF (and not climax-locked):
    ///     * Left X button ({PrimaryButton}): Previous motion (wraps first -> last).
    ///     * Left Y button ({SecondaryButton}): Next motion (wraps last -> first).
    /// - OpenXR Recenter reset (Quest Home button long-press -> XRInputSubsystem.trackingOriginUpdated) resets
    ///   pitch to 0 deg and snaps XR Origin cleanly back to the active partner's anatomical eye pose.
    /// Order 12850: runs strictly after PartnerEyeViewpointController [12800] and before DesktopOrbitCameraRig [12900].
    /// </summary>
    [DefaultExecutionOrder(12850)]
    public class VrLocomotionRigController : MonoBehaviour
    {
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
        [SerializeField] private MonoBehaviour rightUiInteractorBehaviour;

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

        [Header("OpenXR Home-Button Long-Press Recenter Reset")]
        [Tooltip("Listen to XRInputSubsystem.trackingOriginUpdated (Meta Quest Home button long-press / OpenXR recenter).")]
        [SerializeField] private bool resetViewpointOnTrackingOriginUpdated = true;
        [Tooltip("Ignore spurious runtime trackingOriginUpdated events right after startup (seconds).")]
        [SerializeField] private float recenterStartupGraceSec = 0.75f;
        [Tooltip("Minimum interval between consecutive recenter resets (seconds).")]
        [SerializeField] private float recenterDebounceSec = 0.25f;

        private InputAction _rightStickAction;
        private InputAction _leftStickAction;
        private InputAction _prevMotionXAction;
        private InputAction _nextMotionYAction;

        private readonly List<XRInputSubsystem> _subscribedSubsystems = new List<XRInputSubsystem>();
        private readonly List<XRInputSubsystem> _tempSubsystems = new List<XRInputSubsystem>();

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

        private void Awake()
        {
            ResolveMissingReferences();
            DisableUnusedControllerUi();
            EnforceGrabMoveProviderSettings();
            SetupVrInputActions();
            SyncFromCurrentRigPose(resetPitch: true);
        }

        private void OnEnable()
        {
            _enableTimeUnscaled = Time.unscaledTime;
            _rightStickAction?.Enable();
            _leftStickAction?.Enable();
            _prevMotionXAction?.Enable();
            _nextMotionYAction?.Enable();
            DisableUnusedControllerUi();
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
            _prevMotionXAction?.Disable();
            _nextMotionYAction?.Disable();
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
            DisposeAction(ref _prevMotionXAction, OnPrevMotionXPerformed);
            DisposeAction(ref _nextMotionYAction, OnNextMotionYPerformed);
        }

        private void LateUpdate()
        {
            // Strictly non-invasive on Desktop PC when no OpenXR HMD device is active.
            if (!XRSettings.isDeviceActive)
                return;

            if (xrOriginRoot == null || mainCamera == null || settingsMenu == null || settingsMenuInput == null)
                ResolveMissingReferences();
            if (xrOriginRoot == null || mainCamera == null)
                return;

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

            // 2. Enforce Menu-Open lock: while SettingsMenuUI is open, NO space grab-move, NO camera rotation, NO left-stick speed.
            SyncLocomotionLockForMenuState();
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
        /// Disables unused VR Template controller UI canvases, tooltips, callouts, and hand menus under XR Origin
        /// while leaving SettingsMenuUI, ClimaxCountdownHud, and SceneTransitionFader completely untouched.
        /// </summary>
        public void DisableUnusedControllerUi()
        {
            Transform root = xrOriginRoot != null ? xrOriginRoot : transform;
            if (root == null) return;

            Behaviour[] behaviours = root.GetComponentsInChildren<Behaviour>(true);
            for (int i = 0; i < behaviours.Length; i++)
            {
                Behaviour b = behaviours[i];
                if (b == null) continue;
                string tn = b.GetType().Name;
                if (tn == "Callout" || tn == "CalloutGazeController" || tn == "HandMenu")
                {
                    b.enabled = false;
                    if (!IsProtectedRigTransform(b.transform, root) && b.gameObject.activeSelf)
                        b.gameObject.SetActive(false);
                }
            }

            Canvas[] canvases = root.GetComponentsInChildren<Canvas>(true);
            for (int i = 0; i < canvases.Length; i++)
            {
                Canvas c = canvases[i];
                if (c == null) continue;
                if (c.GetComponentInParent<SettingsMenuController>(true) != null ||
                    c.GetComponentInParent<ClimaxCountdownHud>(true) != null ||
                    c.GetComponentInParent<SceneTransitionFader>(true) != null)
                    continue;

                c.enabled = false;
                if (!IsProtectedRigTransform(c.transform, root) && c.gameObject.activeSelf)
                    c.gameObject.SetActive(false);
            }

            Transform[] transforms = root.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < transforms.Length; i++)
            {
                Transform t = transforms[i];
                if (t == null || IsProtectedRigTransform(t, root)) continue;
                string n = t.name;
                if (n.IndexOf("Tooltip", StringComparison.OrdinalIgnoreCase) >= 0 ||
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

            // Whenever pitch starts from level (0 deg), realign the pitch reference yaw to the HMD's live local yaw
            // so pitching up/down ALWAYS tilts along the exact direction the user is physically facing with 0 deg roll!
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
        /// Cycles active motion slot by delta (-1 for X button / previous, +1 for Y button / next)
        /// with circular wrap-around (first <-> last). Disabled whenever AutoTransition is enabled or locked.
        /// </summary>
        public bool HandleMotionCycleButton(int delta)
        {
            if (settingsMenu == null)
                ResolveMissingReferences();
            if (settingsMenu == null)
                return false;

            return settingsMenu.StepActiveMotionSlotWrapped(delta);
        }

        /// <summary>
        /// Simulates or triggers the OpenXR Quest Home-button long-press recenter event (for batch/automated testing).
        /// </summary>
        public void NotifyTrackingOriginUpdatedForTesting(bool bypassGrace = true)
        {
            if (bypassGrace)
            {
                _enableTimeUnscaled = Time.unscaledTime - Mathf.Max(2f, recenterStartupGraceSec + 1f);
                _lastRecenterResetTime = -10f;
            }
            HandleTrackingOriginUpdatedInternal();
        }

        /// <summary>
        /// Executes the deferred recenter reset once the settle frame count reaches zero.
        /// Returns true on the frame the viewpoint snap actually ran.
        /// </summary>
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
                    partnerEyeViewpoint.RequestSnapToPartnerEye(settleFrames: 0);
            }
            else if (xrOriginRoot != null)
            {
                SyncFromCurrentRigPose(resetPitch: true);
                snapped = true;
            }

            SyncFromCurrentRigPose(resetPitch: true);
            RecenterResetCount++;
            return snapped;
        }

        private void OnPrevMotionXPerformed(InputAction.CallbackContext ctx)
        {
            if (!ctx.performed || !isActiveAndEnabled || !XRSettings.isDeviceActive)
                return;
            HandleMotionCycleButton(-1);
        }

        private void OnNextMotionYPerformed(InputAction.CallbackContext ctx)
        {
            if (!ctx.performed || !isActiveAndEnabled || !XRSettings.isDeviceActive)
                return;
            HandleMotionCycleButton(+1);
        }

        private void OnMenuOpenChanged(bool isOpen)
        {
            SyncLocomotionLockForMenuState();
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
            // Defer by 1 frame so TrackedPoseDriver applies the newly recentered HMD pose before we align XR Origin.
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

        private void OnRightUiHoverEntered(UIHoverEventArgs args)
        {
            _rightUiHoverDepth++;
        }

        private void OnRightUiHoverExited(UIHoverEventArgs args)
        {
            _rightUiHoverDepth = Mathf.Max(0, _rightUiHoverDepth - 1);
        }

        private void SetupVrInputActions()
        {
            if (_rightStickAction == null)
            {
                _rightStickAction = new InputAction("VrCameraTurn2D", InputActionType.Value, expectedControlType: "Vector2");
                // OpenXR standard usage tag {Primary2DAxis} + Quest Touch control name thumbstick
                _rightStickAction.AddBinding("<XRController>{RightHand}/{Primary2DAxis}");
                _rightStickAction.AddBinding("<XRController>{RightHand}/thumbstick");
            }

            if (_leftStickAction == null)
            {
                _leftStickAction = new InputAction("VrBpmSpeed2D", InputActionType.Value, expectedControlType: "Vector2");
                _leftStickAction.AddBinding("<XRController>{LeftHand}/{Primary2DAxis}");
                _leftStickAction.AddBinding("<XRController>{LeftHand}/thumbstick");
            }

            if (_prevMotionXAction == null)
            {
                _prevMotionXAction = new InputAction("VrMotionPrevX", InputActionType.Button);
                // Left Hand PrimaryButton = X on Meta Quest Touch / OpenXR
                _prevMotionXAction.AddBinding("<XRController>{LeftHand}/{PrimaryButton}");
                _prevMotionXAction.AddBinding("<XRController>{LeftHand}/primaryButton");
                _prevMotionXAction.performed += OnPrevMotionXPerformed;
            }

            if (_nextMotionYAction == null)
            {
                _nextMotionYAction = new InputAction("VrMotionNextY", InputActionType.Button);
                // Left Hand SecondaryButton = Y on Meta Quest Touch / OpenXR
                _nextMotionYAction.AddBinding("<XRController>{LeftHand}/{SecondaryButton}");
                _nextMotionYAction.AddBinding("<XRController>{LeftHand}/secondaryButton");
                _nextMotionYAction.performed += OnNextMotionYPerformed;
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
            MonoBehaviour rightUiInteractor)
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
            rightUiInteractorBehaviour = rightUiInteractor;
            DisableUnusedControllerUi();
            EnforceGrabMoveProviderSettings();
            SyncFromCurrentRigPose(resetPitch: true);
        }
#endif
    }
}
