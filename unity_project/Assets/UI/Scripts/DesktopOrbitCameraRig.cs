using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.XR;

namespace VRGame.UI
{
    /// <summary>
    /// Non-VR Desktop PC camera controller supporting:
    ///   - First-Person Partner Eye POV (default initial view anchored at the partner's eyes!)
    ///   - Third-Person Orbit / Pan / Zoom inspection mode (press 2 / 3; press 1 or R to return to Partner Eye POV)
    /// Automatically stays dormant whenever OpenXR HMD rendering is active and manages TrackedPoseDriver cleanly.
    /// </summary>
    /// <summary>
    /// Desktop PC hybrid camera controller (non-VR mode).
    /// Supports initial first-person partner-eye viewpoint (locked static) and optional 3rd-person orbit presets.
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
        [SerializeField] private float minFirstPersonFov = 32f;
        [SerializeField] private float maxFirstPersonFov = 78f;
        [SerializeField] private float firstPersonLookSensitivity = 0.22f;
        [SerializeField] private float firstPersonFovZoomSensitivity = 0.015f;

        [Header("Third-Person Orbit Framing")]
        [SerializeField] private float defaultThirdPersonFov = 45f;
        [SerializeField] private float defaultYawDeg = 180f;
        [SerializeField] private float defaultPitchDeg = 10f;
        [SerializeField] private float defaultDistance = 1.65f;

        [Header("Limits & Sensitivity")]
        [SerializeField] private float minDistance = 0.45f;
        [SerializeField] private float maxDistance = 4.5f;
        [SerializeField] private float minPitchDeg = -35f;
        [SerializeField] private float maxPitchDeg = 75f;
        [SerializeField] private float orbitSensitivity = 0.25f;
        [SerializeField] private float panSensitivity = 0.0018f;
        [SerializeField] private float zoomSensitivity = 0.0012f;

        private DesktopCameraMode _mode;
        private bool _hasFirstPersonPose;
        private Vector3 _fpBasePos;
        private Quaternion _fpBaseRot = Quaternion.identity;
        private float _fpYawOffsetDeg;
        private float _fpPitchOffsetDeg;
        private float _fpFov;

        private float _yawDeg;
        private float _pitchDeg;
        private float _distance;
        private Vector3 _panOffset;
        private bool _initialized;
        private Behaviour[] _trackedPoseDrivers;

        public DesktopCameraMode ActiveMode => _mode;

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

        private void HandleKeyboardPresets()
        {
            Keyboard kb = Keyboard.current;
            if (kb == null) return;

            if (kb.rKey.wasPressedThisFrame || kb.digit1Key.wasPressedThisFrame)
            {
                if (_hasFirstPersonPose)
                {
                    _mode = DesktopCameraMode.FirstPersonPartnerEye;
                    _fpYawOffsetDeg = 0f;
                    _fpPitchOffsetDeg = 0f;
                    _fpFov = defaultFirstPersonFov;
                }
                else
                {
                    ResetView();
                }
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
                if (mouse.rightButton.isPressed)
                {
                    _fpYawOffsetDeg = Mathf.Clamp(_fpYawOffsetDeg + delta.x * firstPersonLookSensitivity, -85f, 85f);
                    _fpPitchOffsetDeg = Mathf.Clamp(_fpPitchOffsetDeg - delta.y * firstPersonLookSensitivity, -60f, 60f);
                }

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
                    float scale = panSensitivity * _distance;
                    _panOffset -= right * (delta.x * scale);
                    _panOffset -= up * (delta.y * scale);
                }

                if (!Mathf.Approximately(scrollY, 0f) && !overUi)
                    _distance = Mathf.Clamp(_distance - scrollY * zoomSensitivity, minDistance, maxDistance);
            }
        }

        private void ApplyCameraTransform()
        {
            if (_mode == DesktopCameraMode.FirstPersonPartnerEye && _hasFirstPersonPose)
            {
                Vector3 baseEuler = _fpBaseRot.eulerAngles;
                float basePitch = NormalizeSignedAngle(baseEuler.x);
                float baseYaw = baseEuler.y;
                float pitch = Mathf.Clamp(basePitch + _fpPitchOffsetDeg, -82f, 82f);
                Quaternion rot = Quaternion.Euler(pitch, baseYaw + _fpYawOffsetDeg, 0f);

                targetCamera.fieldOfView = _fpFov;
                targetCamera.transform.SetPositionAndRotation(_fpBasePos, rot);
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
            if (_trackedPoseDrivers == null || _trackedPoseDrivers.Length == 0) return;
            bool vrActive = XRSettings.isDeviceActive;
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
            initialMode = DesktopCameraMode.FirstPersonPartnerEye;
        }
#endif
    }
}
