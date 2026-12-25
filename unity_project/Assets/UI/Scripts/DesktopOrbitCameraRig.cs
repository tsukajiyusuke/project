using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.XR;

namespace VRGame.UI
{
    /// <summary>
    /// Non-VR Desktop PC hybrid camera controller (dormant whenever OpenXR HMD rendering is active).
    /// Supports initial First-Person Partner Eye POV (locked static; press 1 or R to return)
    /// and Third-Person Orbit / Pan / Zoom inspection mode (press 2 / 3), managing TrackedPoseDriver cleanly.
    /// Order 12900: runs strictly after PartnerEyeViewpointController [12800] and all XR/locomotion scripts.
    /// </summary>
    [DefaultExecutionOrder(12900)]
    public class DesktopOrbitCameraRig : MonoBehaviour
    {
        public enum DesktopCameraMode
        {
            FirstPersonPartnerEye = 0,
            ThirdPersonOrbit = 1
        }

        [Header("Target Camera & Focus")]
        [SerializeField] private Camera targetCamera;
        [SerializeField] private Transform focusTarget;
        [SerializeField] private Vector3 focusOffset = new Vector3(0f, 0.85f, 0f);
        [SerializeField] private DesktopCameraMode initialMode = DesktopCameraMode.FirstPersonPartnerEye;

        [Header("First-Person Partner Eye Settings")]
        [SerializeField] private float defaultFirstPersonFov = 58f;
        [SerializeField] private float minFirstPersonFov = 15f;
        [SerializeField] private float maxFirstPersonFov = 105f;
        [SerializeField] private float firstPersonMaxYawOffsetDeg = 180f;
        [SerializeField] private float firstPersonMaxPitchDeg = 89f;
        [SerializeField] private float firstPersonMaxPanRadius = 3.0f;
        [SerializeField] private float firstPersonLookSensitivity = 0.22f;
        [SerializeField] private float firstPersonFovZoomSensitivity = 0.015f;

        [Header("Third-Person Orbit Framing")]
        [SerializeField] private float defaultThirdPersonFov = 45f;
        [SerializeField] private float defaultYawDeg = 180f;
        [SerializeField] private float defaultPitchDeg = 10f;
        [SerializeField] private float defaultDistance = 1.65f;

        [Header("Limits & Sensitivity")]
        [SerializeField] private float minDistance = 0.12f;
        [SerializeField] private float maxDistance = 10.0f;
        [SerializeField] private float minPitchDeg = -88f;
        [SerializeField] private float maxPitchDeg = 89f;
        [SerializeField] private float orbitSensitivity = 0.25f;
        [SerializeField] private float panSensitivity = 0.0018f;
        [SerializeField] private float keyMoveSpeed = 1.4f;
        [SerializeField] private float zoomSensitivity = 0.0012f;
        [Tooltip("Hold Spacebar for this duration (seconds) on PC to reset camera back to default viewpoint.")]
        [Range(0.20f, 1.50f)] [SerializeField] private float spaceLongPressResetSec = 0.45f;

        private DesktopCameraMode _mode;
        private bool _hasFirstPersonPose;
        private Vector3 _fpBasePos;
        private Quaternion _fpBaseRot = Quaternion.identity;
        private float _fpYawOffsetDeg;
        private float _fpPitchOffsetDeg;
        private Vector3 _fpPosOffset;
        private float _fpFov;

        private float _yawDeg;
        private float _pitchDeg;
        private float _distance;
        private Vector3 _panOffset;
        private bool _initialized;
        private Behaviour[] _trackedPoseDrivers;
        private float _spaceHoldElapsedSec;
        private bool _spaceHoldResetFired;

        public DesktopCameraMode ActiveMode => _mode;
        public float SpaceLongPressResetSec => spaceLongPressResetSec;
        public int SpaceResetCount { get; private set; }
        public Vector3 CurrentFirstPersonPosOffset => _fpPosOffset;
        public float CurrentFirstPersonYawOffsetDeg => _fpYawOffsetDeg;

        private void Awake()
        {
            if (targetCamera == null)
                targetCamera = GetComponent<Camera>();
            if (targetCamera == null)
                targetCamera = Camera.main;

            CacheTrackedPoseDrivers();
            SyncTrackedPoseDrivers();
            ResetView();
        }

        private void LateUpdate()
        {
            SyncTrackedPoseDrivers();

            // Strictly non-invasive in VR: do not override HMD camera pose when XR is active.
            if (XRSettings.isDeviceActive)
                return;

            if (targetCamera == null)
                return;

            if (!_initialized)
                ResetView();

            HandleKeyboardPresets();
            HandleMouseInput();
            ApplyCameraTransform();
        }

        public void ResetView()
        {
            _mode = initialMode;
            _fpYawOffsetDeg = 0f;
            _fpPitchOffsetDeg = 0f;
            _fpPosOffset = Vector3.zero;
            _fpFov = defaultFirstPersonFov;
            _yawDeg = defaultYawDeg;
            _pitchDeg = defaultPitchDeg;
            _distance = defaultDistance;
            _panOffset = Vector3.zero;
            _initialized = true;
            if (!XRSettings.isDeviceActive && targetCamera != null)
                ApplyCameraTransform();
        }

        public void SetFirstPersonEyePose(Vector3 eyePosW, Quaternion baseLookRotW, bool resetLookOffset = true)
        {
            _fpBasePos = eyePosW;
            _fpBaseRot = baseLookRotW;
            _hasFirstPersonPose = true;
            _mode = DesktopCameraMode.FirstPersonPartnerEye;
            if (resetLookOffset)
            {
                _fpYawOffsetDeg = 0f;
                _fpPitchOffsetDeg = 0f;
                _fpPosOffset = Vector3.zero;
                _fpFov = defaultFirstPersonFov;
            }
            if (!XRSettings.isDeviceActive && targetCamera != null)
                ApplyCameraTransform();
        }

        public void UpdateFirstPersonAnchor(Vector3 eyePosW, Quaternion baseLookRotW)
        {
            _fpBasePos = eyePosW;
            _fpBaseRot = baseLookRotW;
            _hasFirstPersonPose = true;
            if (_mode == DesktopCameraMode.FirstPersonPartnerEye && !XRSettings.isDeviceActive && targetCamera != null)
                ApplyCameraTransform();
        }

        public void ResetCameraToInitialPose()
        {
            if (_hasFirstPersonPose)
            {
                _mode = DesktopCameraMode.FirstPersonPartnerEye;
                _fpYawOffsetDeg = 0f;
                _fpPitchOffsetDeg = 0f;
                _fpPosOffset = Vector3.zero;
                _fpFov = defaultFirstPersonFov;
                if (!XRSettings.isDeviceActive && targetCamera != null)
                    ApplyCameraTransform();
            }
            else
            {
                ResetView();
            }
        }

        public bool StepSpaceLongPress(bool isSpacePressed, float dt)
        {
            if (isSpacePressed)
            {
                _spaceHoldElapsedSec += Mathf.Max(0f, dt);
                if (!_spaceHoldResetFired && _spaceHoldElapsedSec >= spaceLongPressResetSec)
                {
                    _spaceHoldResetFired = true;
                    if (EventSystem.current != null && EventSystem.current.currentSelectedGameObject != null)
                        EventSystem.current.SetSelectedGameObject(null);
                    ResetCameraToInitialPose();
                    SpaceResetCount++;
                    return true;
                }
            }
            else
            {
                _spaceHoldElapsedSec = 0f;
                _spaceHoldResetFired = false;
            }
            return false;
        }

        public void SetFirstPersonOffsetsForTesting(float yawDeg, float pitchDeg, Vector3 posOffset)
        {
            _fpYawOffsetDeg = yawDeg;
            _fpPitchOffsetDeg = pitchDeg;
            _fpPosOffset = posOffset;
        }

        private void HandleKeyboardPresets()
        {
            Keyboard kb = Keyboard.current;
            if (kb == null) return;

            StepSpaceLongPress(kb.spaceKey.isPressed, Time.unscaledDeltaTime);

            if (kb.rKey.wasPressedThisFrame || kb.digit1Key.wasPressedThisFrame)
            {
                ResetCameraToInitialPose();
            }
            else if (kb.digit2Key.wasPressedThisFrame)
            {
                _mode = DesktopCameraMode.ThirdPersonOrbit;
                _yawDeg = 140f;
                _pitchDeg = 14f;
                _distance = 1.75f;
                _panOffset = Vector3.zero;
            }
            else if (kb.digit3Key.wasPressedThisFrame)
            {
                _mode = DesktopCameraMode.ThirdPersonOrbit;
                _yawDeg = 180f;
                _pitchDeg = 8f;
                _distance = 0.92f;
                _panOffset = new Vector3(0f, 0.08f, 0f);
            }
        }

        private void HandleMouseInput()
        {
            Mouse mouse = Mouse.current;
            if (mouse == null) return;

            Vector2 delta = mouse.delta.ReadValue();
            bool shiftHeld = Keyboard.current != null &&
                             (Keyboard.current.leftShiftKey.isPressed || Keyboard.current.rightShiftKey.isPressed);
            float scrollY = mouse.scroll.ReadValue().y;
            bool overUi = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();

            if (_mode == DesktopCameraMode.FirstPersonPartnerEye && _hasFirstPersonPose)
            {
                if (mouse.rightButton.isPressed && !shiftHeld)
                {
                    _fpYawOffsetDeg = Mathf.Clamp(_fpYawOffsetDeg + delta.x * firstPersonLookSensitivity, -firstPersonMaxYawOffsetDeg, firstPersonMaxYawOffsetDeg);
                    _fpPitchOffsetDeg = Mathf.Clamp(_fpPitchOffsetDeg - delta.y * firstPersonLookSensitivity, -firstPersonMaxPitchDeg, firstPersonMaxPitchDeg);
                }
                else if (mouse.middleButton.isPressed || (mouse.rightButton.isPressed && shiftHeld))
                {
                    Quaternion rot = ComputeFirstPersonRotation();
                    Vector3 right = rot * Vector3.right;
                    Vector3 up = rot * Vector3.up;
                    float scale = panSensitivity * 1.15f;
                    _fpPosOffset -= right * (delta.x * scale);
                    _fpPosOffset -= up * (delta.y * scale);
                    if (_fpPosOffset.sqrMagnitude > firstPersonMaxPanRadius * firstPersonMaxPanRadius)
                        _fpPosOffset = _fpPosOffset.normalized * firstPersonMaxPanRadius;
                }

                ApplyKeyboardPan(isFirstPerson: true);

                if (!Mathf.Approximately(scrollY, 0f) && !overUi)
                    _fpFov = Mathf.Clamp(_fpFov - scrollY * firstPersonFovZoomSensitivity, minFirstPersonFov, maxFirstPersonFov);
            }
            else
            {
                if (mouse.rightButton.isPressed && !shiftHeld)
                {
                    _yawDeg += delta.x * orbitSensitivity;
                    _pitchDeg = Mathf.Clamp(_pitchDeg - delta.y * orbitSensitivity, minPitchDeg, maxPitchDeg);
                }
                else if (mouse.middleButton.isPressed || (mouse.rightButton.isPressed && shiftHeld))
                {
                    Quaternion rot = Quaternion.Euler(_pitchDeg, _yawDeg, 0f);
                    Vector3 right = rot * Vector3.right;
                    Vector3 up = rot * Vector3.up;
                    float scale = panSensitivity * Mathf.Max(_distance, 0.35f);
                    _panOffset -= right * (delta.x * scale);
                    _panOffset -= up * (delta.y * scale);
                }

                ApplyKeyboardPan(isFirstPerson: false);

                if (!Mathf.Approximately(scrollY, 0f) && !overUi)
                    _distance = Mathf.Clamp(_distance - scrollY * zoomSensitivity, minDistance, maxDistance);
            }
        }

        private void ApplyKeyboardPan(bool isFirstPerson)
        {
            Keyboard kb = Keyboard.current;
            if (kb == null) return;
            Vector3 moveLocal = Vector3.zero;
            if (kb.wKey.isPressed) moveLocal.z += 1f;
            if (kb.sKey.isPressed) moveLocal.z -= 1f;
            if (kb.dKey.isPressed) moveLocal.x += 1f;
            if (kb.aKey.isPressed) moveLocal.x -= 1f;
            if (kb.eKey.isPressed) moveLocal.y += 1f;
            if (kb.qKey.isPressed) moveLocal.y -= 1f;
            if (moveLocal.sqrMagnitude < 1e-4f) return;

            float dt = Mathf.Clamp(Time.unscaledDeltaTime, 0f, 0.05f);
            Quaternion rot = isFirstPerson ? ComputeFirstPersonRotation() : Quaternion.Euler(_pitchDeg, _yawDeg, 0f);
            Vector3 deltaW = (rot * moveLocal.normalized) * (keyMoveSpeed * dt);
            if (isFirstPerson)
            {
                _fpPosOffset += deltaW;
                if (_fpPosOffset.sqrMagnitude > firstPersonMaxPanRadius * firstPersonMaxPanRadius)
                    _fpPosOffset = _fpPosOffset.normalized * firstPersonMaxPanRadius;
            }
            else
            {
                _panOffset += deltaW;
            }
        }

        private Quaternion ComputeFirstPersonRotation()
        {
            Vector3 baseEuler = _fpBaseRot.eulerAngles;
            float basePitch = NormalizeSignedAngle(baseEuler.x);
            float baseYaw = baseEuler.y;
            float pitch = Mathf.Clamp(basePitch + _fpPitchOffsetDeg, -firstPersonMaxPitchDeg, firstPersonMaxPitchDeg);
            return Quaternion.Euler(pitch, baseYaw + _fpYawOffsetDeg, 0f);
        }

        private void ApplyCameraTransform()
        {
            if (_mode == DesktopCameraMode.FirstPersonPartnerEye && _hasFirstPersonPose)
            {
                Quaternion rot = ComputeFirstPersonRotation();
                targetCamera.fieldOfView = _fpFov;
                targetCamera.transform.SetPositionAndRotation(_fpBasePos + _fpPosOffset, rot);
                return;
            }

            Vector3 pivot = (focusTarget != null ? focusTarget.position : Vector3.zero) + focusOffset + _panOffset;
            Quaternion orbitRot = Quaternion.Euler(_pitchDeg, _yawDeg, 0f);
            Vector3 camPos = pivot - (orbitRot * Vector3.forward) * _distance;

            targetCamera.fieldOfView = defaultThirdPersonFov;
            targetCamera.transform.SetPositionAndRotation(camPos, orbitRot);
        }

        private static float NormalizeSignedAngle(float deg)
        {
            deg %= 360f;
            if (deg > 180f) deg -= 360f;
            if (deg < -180f) deg += 360f;
            return deg;
        }

        private void CacheTrackedPoseDrivers()
        {
            if (targetCamera == null) return;
            Behaviour[] behaviours = targetCamera.GetComponents<Behaviour>();
            var list = new System.Collections.Generic.List<Behaviour>();
            for (int i = 0; i < behaviours.Length; i++)
            {
                if (behaviours[i] == null) continue;
                string typeName = behaviours[i].GetType().Name;
                if (typeName == "TrackedPoseDriver")
                    list.Add(behaviours[i]);
            }
            _trackedPoseDrivers = list.ToArray();
        }

        private void SyncTrackedPoseDrivers()
        {
            bool vrActive = XRSettings.isDeviceActive;
            if (targetCamera != null)
            {
                StereoTargetEyeMask desiredEye = vrActive ? StereoTargetEyeMask.Both : StereoTargetEyeMask.None;
                if (targetCamera.stereoTargetEye != desiredEye)
                    targetCamera.stereoTargetEye = desiredEye;

                Transform vignette = targetCamera.transform.Find("TunnelingVignette");
                if (vignette != null && vignette.gameObject.activeSelf)
                    vignette.gameObject.SetActive(false);
            }

            if (_trackedPoseDrivers == null || _trackedPoseDrivers.Length == 0) return;
            for (int i = 0; i < _trackedPoseDrivers.Length; i++)
            {
                if (_trackedPoseDrivers[i] != null && _trackedPoseDrivers[i].enabled != vrActive)
                    _trackedPoseDrivers[i].enabled = vrActive;
            }
        }

#if UNITY_EDITOR
        public void EditorConfigure(Camera cam, Transform focus, Vector3 offset, float distance = 1.65f, float yawDeg = 180f, float pitchDeg = 10f)
        {
            targetCamera = cam;
            focusTarget = focus;
            focusOffset = offset;
            defaultDistance = distance;
            defaultYawDeg = yawDeg;
            defaultPitchDeg = pitchDeg;
            minFirstPersonFov = 15f;
            maxFirstPersonFov = 105f;
            firstPersonMaxYawOffsetDeg = 180f;
            firstPersonMaxPitchDeg = 89f;
            firstPersonMaxPanRadius = 3.0f;
            minDistance = 0.12f;
            maxDistance = 10.0f;
            minPitchDeg = -88f;
            maxPitchDeg = 89f;
            initialMode = DesktopCameraMode.FirstPersonPartnerEye;
        }
#endif
    }
}
