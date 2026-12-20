using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.XR;

namespace VRGame.UI
{
    /// <summary>
    /// Non-VR Desktop PC camera controller so the game can be played & inspected on a normal monitor
    /// without a VR headset. Automatically stays dormant whenever OpenXR HMD rendering is active.
    /// Controls (PC mode only):
    ///   - Right Mouse Drag: Orbit yaw/pitch
    ///   - Middle Mouse Drag (or Shift + Right Drag): Pan focus
    ///   - Mouse Wheel: Zoom (suppressed when pointer is over UI)
    ///   - R: Reset view / 1: Front / 2: 3-Quarter / 3: Close-Up
    /// </summary>
    public class DesktopOrbitCameraRig : MonoBehaviour
    {
        [Header("Target Camera & Focus")]
        [SerializeField] private Camera targetCamera;
        [SerializeField] private Transform focusTarget;
        [SerializeField] private Vector3 focusOffset = new Vector3(0f, 0.85f, 0f);

        [Header("Default Orbit Framing")]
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

        private float _yawDeg;
        private float _pitchDeg;
        private float _distance;
        private Vector3 _panOffset;
        private bool _initialized;
        private Behaviour[] _trackedPoseDrivers;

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
            _yawDeg = defaultYawDeg;
            _pitchDeg = defaultPitchDeg;
            _distance = defaultDistance;
            _panOffset = Vector3.zero;
            _initialized = true;
            if (!XRSettings.isDeviceActive && targetCamera != null)
                ApplyCameraTransform();
        }

        private void HandleKeyboardPresets()
        {
            Keyboard kb = Keyboard.current;
            if (kb == null) return;

            if (kb.rKey.wasPressedThisFrame)
            {
                ResetView();
            }
            else if (kb.digit1Key.wasPressedThisFrame)
            {
                _yawDeg = 180f;
                _pitchDeg = 8f;
                _distance = 1.65f;
                _panOffset = Vector3.zero;
            }
            else if (kb.digit2Key.wasPressedThisFrame)
            {
                _yawDeg = 135f;
                _pitchDeg = 14f;
                _distance = 1.85f;
                _panOffset = Vector3.zero;
            }
            else if (kb.digit3Key.wasPressedThisFrame)
            {
                _yawDeg = 180f;
                _pitchDeg = 6f;
                _distance = 0.90f;
                _panOffset = new Vector3(0f, 0.12f, 0f);
            }
        }

        private void HandleMouseInput()
        {
            Mouse mouse = Mouse.current;
            if (mouse == null) return;

            Vector2 delta = mouse.delta.ReadValue();
            bool shiftHeld = Keyboard.current != null &&
                             (Keyboard.current.leftShiftKey.isPressed || Keyboard.current.rightShiftKey.isPressed);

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

            float scrollY = mouse.scroll.ReadValue().y;
            if (!Mathf.Approximately(scrollY, 0f))
            {
                bool overUi = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
                if (!overUi)
                    _distance = Mathf.Clamp(_distance - scrollY * zoomSensitivity, minDistance, maxDistance);
            }
        }

        private void ApplyCameraTransform()
        {
            Vector3 pivot = (focusTarget != null ? focusTarget.position : Vector3.zero) + focusOffset + _panOffset;
            Quaternion rot = Quaternion.Euler(_pitchDeg, _yawDeg, 0f);
            Vector3 camPos = pivot - (rot * Vector3.forward) * _distance;

            targetCamera.transform.SetPositionAndRotation(camPos, rot);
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
        }
#endif
    }
}
