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
    /// Platform-agnostic OpenXR VR locomotion & viewpoint controller (strictly dormant on PC when XR is inactive).
    /// - Coordinates official Unity XRI 3.5.1 GrabMoveProvider (Left/Right Grip) + TwoHandedGrabMoveProvider
    ///   with full 3D XYZ space-grabbing (including vertical Y) and zero gravity/floor bounce.
    /// - Smooth 2-axis Right Thumbstick camera rotation (Yaw around World Up + Pitch around the viewer's
    ///   horizontal Right axis, clamped to +-maxPitchDeg with mathematically guaranteed 0.00 deg horizon Roll
    ///   and 0.00 mm eye-pivot translation drift even when HMD local yaw is non-zero).
    /// - OpenXR Recenter reset (Quest Home button long-press -> XRInputSubsystem.trackingOriginUpdated) that
    ///   resets pitch to 0 deg and snaps XR Origin cleanly back to the active partner's anatomical eye pose.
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

        [Header("Official XRI Grab-Move Providers (3D XYZ Space Grab)")]
        [SerializeField] private GrabMoveProvider leftGrabMoveProvider;
        [SerializeField] private GrabMoveProvider rightGrabMoveProvider;
        [SerializeField] private TwoHandedGrabMoveProvider twoHandedGrabMoveProvider;
        [SerializeField] private Transform leftControllerTransform;
        [SerializeField] private Transform rightControllerTransform;
        [SerializeField] private MonoBehaviour rightUiInteractorBehaviour;

        [Header("Right-Stick Smooth 2-Axis Camera Rotation")]
        [Tooltip("Horizontal yaw turn speed in degrees/sec when pushing the right thumbstick left/right.")]
        [SerializeField] private float yawSpeedDegPerSec = 90f;
        [Tooltip("Vertical pitch turn speed in degrees/sec when pushing the right thumbstick up/down.")]
        [SerializeField] private float pitchSpeedDegPerSec = 65f;
        [Tooltip("Maximum vertical pitch tilt in degrees (prevents upside-down flip while keeping 0 deg roll).")]
        [Range(15f, 85f)] [SerializeField] private float maxPitchDeg = 80f;
        [Tooltip("Right thumbstick radial deadzone to prevent controller drift.")]
        [Range(0.05f, 0.40f)] [SerializeField] private float stickDeadzone = 0.15f;
        [Tooltip("False (default): Right Stick UP looks UP, DOWN looks DOWN. True: inverted pitch.")]
        [SerializeField] private bool invertPitch = false;
        [Tooltip("Pause right-stick camera rotation while the right hand ray is hovering UI so Tab scrolling never turns the camera.")]
        [SerializeField] private bool pauseRightStickRotationOverUi = true;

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

        public GrabMoveProvider LeftGrabMoveProvider => leftGrabMoveProvider;
        public GrabMoveProvider RightGrabMoveProvider => rightGrabMoveProvider;
        public TwoHandedGrabMoveProvider TwoHandedGrabMoveProvider => twoHandedGrabMoveProvider;
        public float CurrentWorldYawDeg => _worldYawDeg;
        public float CurrentPitchDeg => _worldPitchDeg;
        public float MaxPitchDeg => maxPitchDeg;
        public int RecenterResetCount { get; private set; }
        public bool HasPendingRecenterReset => _pendingRecenterReset;

        private void Awake()
        {
            ResolveMissingReferences();
            EnforceGrabMoveProviderSettings();
            SetupRightStickAction();
            SyncFromCurrentRigPose(resetPitch: true);
        }

        private void OnEnable()
        {
            _enableTimeUnscaled = Time.unscaledTime;
            _rightStickAction?.Enable();
            EnforceGrabMoveProviderSettings();
            BindUiHoverListeners();
            RefreshTrackingOriginSubscriptions();
        }

        private void OnDisable()
        {
            _rightStickAction?.Disable();
            UnbindUiHoverListeners();
            UnsubscribeAllTrackingOrigins();
        }

        private void OnDestroy()
        {
            UnbindUiHoverListeners();
            UnsubscribeAllTrackingOrigins();
            if (_rightStickAction != null)
            {
                _rightStickAction.Disable();
                _rightStickAction.Dispose();
                _rightStickAction = null;
            }
        }

        private void LateUpdate()
        {
            // Strictly non-invasive on Desktop PC when no OpenXR HMD device is active.
            if (!XRSettings.isDeviceActive)
                return;

            if (xrOriginRoot == null || mainCamera == null)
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

            // 2. Smooth 2-axis Right Thumbstick Yaw + Pitch rotation (pivoted around camera eyes, 0 deg roll).
            if (_rightStickAction != null && (!pauseRightStickRotationOverUi || !IsRightHandOverUi()))
            {
                Vector2 rawStick = _rightStickAction.ReadValue<Vector2>();
                float dt = Mathf.Clamp(Time.unscaledDeltaTime, 0f, 0.05f);
                ApplyRightStickRotationStep(rawStick, dt);
            }

            // 3. Gentle spherical play-area clamp so 3D Grab-Move never flings camera out of the room bounds.
            if (clampPlayAreaBounds)
                ClampCameraWithinPlayArea();
        }

        /// <summary>
        /// Ensures official XRI GrabMoveProviders allow full 3D XYZ movement (including vertical Y) with zero gravity,
        /// and TwoHandedGrabMoveProvider translates seamlessly without unintended rotation or scaling.
        /// </summary>
        public void EnforceGrabMoveProviderSettings()
        {
            ConfigureSingleGrabProvider(leftGrabMoveProvider, leftControllerTransform);
            ConfigureSingleGrabProvider(rightGrabMoveProvider, rightControllerTransform);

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
            }
        }

        private static void ConfigureSingleGrabProvider(GrabMoveProvider provider, Transform ctrlTransform)
        {
            if (provider == null) return;
            provider.canMove = true;
            provider.enableFreeXMovement = true;
            provider.enableFreeYMovement = true;
            provider.enableFreeZMovement = true;
            provider.useGravity = false;
            if (ctrlTransform != null && provider.controllerTransform == null)
                provider.controllerTransform = ctrlTransform;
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
        /// Applies one frame of smooth 2-axis right-stick rotation (Yaw + Pitch) pivoted around Main Camera's world position.
        /// Guarantees 0.00 deg horizon Roll and 0.00 mm eye pivot drift even when HMD local yaw is non-zero.
        /// </summary>
        public bool ApplyRightStickRotationStep(Vector2 stickInput, float dt)
        {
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

        private void OnRightUiHoverEntered(UIHoverEventArgs args)
        {
            _rightUiHoverDepth++;
        }

        private void OnRightUiHoverExited(UIHoverEventArgs args)
        {
            _rightUiHoverDepth = Mathf.Max(0, _rightUiHoverDepth - 1);
        }

        private void SetupRightStickAction()
        {
            if (_rightStickAction != null)
                return;

            _rightStickAction = new InputAction("VrCameraTurn2D", InputActionType.Value, expectedControlType: "Vector2");
            _rightStickAction.AddBinding("<XRController>{RightHand}/primary2DAxis");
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
            leftGrabMoveProvider = leftGrab;
            rightGrabMoveProvider = rightGrab;
            twoHandedGrabMoveProvider = twoHandedGrab;
            leftControllerTransform = leftCtrl;
            rightControllerTransform = rightCtrl;
            rightUiInteractorBehaviour = rightUiInteractor;
            EnforceGrabMoveProviderSettings();
            SyncFromCurrentRigPose(resetPitch: true);
        }
#endif
    }
}
