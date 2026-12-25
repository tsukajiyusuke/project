using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.UI;

namespace VRGame.UI
{
    /// <summary>
    /// Handles moving the World Space Settings Menu:
    /// - VR (OpenXR): Strictly moved by Left or Right GRIP button ({GripButton}) along the camera-centered sphere
    ///   (Trigger NEVER drags the menu in VR so Trigger stays 100% dedicated to UI clicks/sliders).
    ///   Updates SettingsMenuInputAndPlacement's spherical anchor direction so the menu stays on the sphere
    ///   and continues following camera movement after release.
    /// - PC Desktop: TopGripBar is hidden in front-centered overlay mode; mouse drag remains available if used in World Space.
    /// Provides hover/active champagne-gold highlight feedback on the pill handle bar.
    /// </summary>
    public class SettingsMenuGripHandle : MonoBehaviour,
        IPointerEnterHandler,
        IPointerExitHandler,
        IPointerDownHandler,
        IDragHandler,
        IPointerUpHandler
    {
        [Header("References")]
        [SerializeField] private Transform panelRoot;
        [SerializeField] private RectTransform panelRectTransform;
        [SerializeField] private SettingsMenuInputAndPlacement menuPlacement;
        [SerializeField] private Image handlePillImage;
        [SerializeField] private Image gripStripBackground;
        [SerializeField] private Transform leftControllerTransform;
        [SerializeField] private Transform rightControllerTransform;
        [SerializeField] private Transform leftRayOrigin;
        [SerializeField] private Transform rightRayOrigin;

        [Header("Behavior")]
        [SerializeField] private bool faceCameraWhileDragging = true;
        [SerializeField] private bool keepUprightInVr = true;
        [SerializeField] private float followLerpSpeed = 24f;
        [Tooltip("Extra canvas-pixel margin around the menu rect so VR grip grabbing feels effortless.")]
        [SerializeField] private float vrGrabRectMarginPx = 120f;
        [Tooltip("Maximum physical hand distance (meters) for direct near-hand grip grab on the menu.")]
        [SerializeField] private float vrDirectGrabDistanceMeters = 0.35f;
        [SerializeField] private float maxSphereElevationDeg = 75f;

        [Header("Visual Feedback Colors")]
        [SerializeField] private Color pillIdleColor = new Color(0.84f, 0.78f, 0.62f, 0.55f);
        [SerializeField] private Color pillHoverColor = new Color(0.95f, 0.87f, 0.61f, 0.92f);
        [SerializeField] private Color pillDragColor = new Color(0.98f, 0.90f, 0.66f, 1.00f);
        [SerializeField] private Color stripIdleColor = new Color(1f, 1f, 1f, 0.03f);
        [SerializeField] private Color stripHoverColor = new Color(0.95f, 0.87f, 0.61f, 0.09f);
        [SerializeField] private Color stripDragColor = new Color(0.95f, 0.87f, 0.61f, 0.14f);

        private InputAction _leftGripAction;
        private InputAction _rightGripAction;
        private bool _leftGripWasPressed;
        private bool _rightGripWasPressed;

        private bool _isHovered;
        private bool _isDragging;
        private bool _vrGripDragging;
        private bool _vrGripIsLeft;
        private Quaternion _vrSphereGrabRotOffset = Quaternion.identity;
        private Vector3 _vrTargetSphereDir = Vector3.forward;

        private Plane _dragPlane;
        private Vector3 _grabOffsetWorld;
        private Vector3 _targetWorldPos;
        private Camera _dragCamera;

        public bool IsDragging => _isDragging;
        public bool IsVrGripDragging => _vrGripDragging;

        private void Awake()
        {
            ResolvePanelReferences();
            SetupVrGripActions();
            ApplyVisualState();
        }

        private void OnEnable()
        {
            _leftGripAction?.Enable();
            _rightGripAction?.Enable();
            _leftGripWasPressed = false;
            _rightGripWasPressed = false;
        }

        private void OnDisable()
        {
            _leftGripAction?.Disable();
            _rightGripAction?.Disable();
            _leftGripWasPressed = false;
            _rightGripWasPressed = false;
            _isDragging = false;
            _vrGripDragging = false;
            _isHovered = false;
            ApplyVisualState();
        }

        private void OnDestroy()
        {
            if (_leftGripAction != null)
            {
                _leftGripAction.Disable();
                _leftGripAction.Dispose();
                _leftGripAction = null;
            }
            if (_rightGripAction != null)
            {
                _rightGripAction.Disable();
                _rightGripAction.Dispose();
                _rightGripAction = null;
            }
        }

        private void Update()
        {
            if (XRSettings.isDeviceActive)
                UpdateVrGripDrag();

            if (!_isDragging || panelRoot == null)
                return;

            if (_vrGripDragging)
                StepSmoothSphericalFollow(Time.unscaledDeltaTime);
            else
                StepSmoothPlanarFollow(Time.unscaledDeltaTime);
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            _isHovered = true;
            ApplyVisualState();
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            _isHovered = false;
            ApplyVisualState();
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            // In VR, menu movement is strictly Grip-only (Trigger must NEVER drag the menu).
            if (XRSettings.isDeviceActive)
                return;
            if (panelRoot == null) return;

            _dragCamera = eventData.pressEventCamera != null
                ? eventData.pressEventCamera
                : (eventData.enterEventCamera != null ? eventData.enterEventCamera : Camera.main);

            if (_dragCamera == null) return;

            Vector3 hitWorld = eventData.pointerCurrentRaycast.isValid
                ? eventData.pointerCurrentRaycast.worldPosition
                : transform.position;

            Vector3 planeNormal = -_dragCamera.transform.forward;
            if (TryBuildPointerRay(eventData, _dragCamera, out Ray downRay))
                planeNormal = -downRay.direction;

            _dragPlane = new Plane(planeNormal, hitWorld);
            _grabOffsetWorld = panelRoot.position - hitWorld;
            _targetWorldPos = panelRoot.position;
            _isDragging = true;
            ApplyVisualState();
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (XRSettings.isDeviceActive)
                return;
            if (!_isDragging || panelRoot == null) return;

            Camera cam = _dragCamera != null ? _dragCamera : Camera.main;
            if (cam == null) return;

            if (TryBuildPointerRay(eventData, cam, out Ray ray) &&
                _dragPlane.Raycast(ray, out float enter) &&
                enter > 0.05f && enter < 20f)
            {
                Vector3 hitPoint = ray.GetPoint(enter);
                _targetWorldPos = hitPoint + _grabOffsetWorld;
            }
            else if (eventData.pointerCurrentRaycast.isValid)
            {
                _targetWorldPos = eventData.pointerCurrentRaycast.worldPosition + _grabOffsetWorld;
            }
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (XRSettings.isDeviceActive)
                return;
            _isDragging = false;
            ApplyVisualState();
        }

        /// <summary>
        /// Attempts to start a VR Grip spherical drag from a given controller ray (also used by batch verification).
        /// Preserves angular grab offset so grabbing anywhere on the menu has 0.000mm initial jump.
        /// </summary>
        public bool TryBeginVrGripDragFromRay(Ray controllerRay, Camera cam, bool isLeftHand)
        {
            ResolvePanelReferences();
            if (panelRoot == null || panelRectTransform == null)
                return false;

            _dragCamera = cam != null ? cam : Camera.main;
            if (_dragCamera == null)
                return false;

            bool grabbed = false;

            // 1. Ray-hit test against the menu panel plane (with generous margin around panel & TopGripBar)
            Plane panelPlane = new Plane(-panelRoot.forward, panelRoot.position);
            if (panelPlane.Raycast(controllerRay, out float enter) && enter > 0.05f && enter < 8.0f)
            {
                Vector3 hitWorld = controllerRay.GetPoint(enter);
                if (IsWorldPointWithinExpandedPanelRect(hitWorld))
                    grabbed = true;
            }

            // 2. Direct near-hand proximity grab test
            if (!grabbed)
            {
                Vector3 closestWorld = ClosestPointOnPanelRectWorld(controllerRay.origin);
                if (Vector3.Distance(controllerRay.origin, closestWorld) <= vrDirectGrabDistanceMeters)
                    grabbed = true;
            }

            if (!grabbed)
                return false;

            Vector3 camPos = _dragCamera.transform.position;
            float radius = GetSphereRadius();
            Vector3 curMenuDir = (panelRoot.position - camPos);
            curMenuDir = curMenuDir.sqrMagnitude > 1e-5f ? curMenuDir.normalized : _dragCamera.transform.forward;

            Vector3 raySphereDir = ComputeRayDirectionOnCameraSphere(controllerRay, camPos, radius);
            _vrSphereGrabRotOffset = Quaternion.FromToRotation(raySphereDir, curMenuDir);
            _vrTargetSphereDir = SettingsMenuInputAndPlacement.ClampElevation(curMenuDir, maxSphereElevationDeg);

            _vrGripDragging = true;
            _vrGripIsLeft = isLeftHand;
            _isDragging = true;
            ApplyVisualState();
            return true;
        }

        /// <summary>
        /// Updates an active VR Grip spherical drag from a controller ray and steps smooth spherical follow.
        /// </summary>
        public void StepVrGripDragFromRay(Ray controllerRay, float dt)
        {
            if (!_vrGripDragging || panelRoot == null)
                return;

            Camera cam = _dragCamera != null ? _dragCamera : Camera.main;
            if (cam == null) return;

            Vector3 raySphereDir = ComputeRayDirectionOnCameraSphere(controllerRay, cam.transform.position, GetSphereRadius());
            _vrTargetSphereDir = SettingsMenuInputAndPlacement.ClampElevation(_vrSphereGrabRotOffset * raySphereDir, maxSphereElevationDeg);
            StepSmoothSphericalFollow(dt);
        }

        public void EndVrGripDrag()
        {
            _vrGripDragging = false;
            _isDragging = false;
            ApplyVisualState();
        }

        private void UpdateVrGripDrag()
        {
            if (panelRoot == null)
                ResolvePanelReferences();
            if (panelRoot == null)
                return;

            bool leftNow = _leftGripAction != null && _leftGripAction.IsPressed();
            bool rightNow = _rightGripAction != null && _rightGripAction.IsPressed();
            bool leftJustPressed = leftNow && !_leftGripWasPressed;
            bool rightJustPressed = rightNow && !_rightGripWasPressed;
            _leftGripWasPressed = leftNow;
            _rightGripWasPressed = rightNow;

            if (_vrGripDragging)
            {
                bool activeHeld = _vrGripIsLeft ? leftNow : rightNow;
                if (!activeHeld)
                {
                    EndVrGripDrag();
                    return;
                }

                Camera cam = _dragCamera != null ? _dragCamera : Camera.main;
                if (cam != null && TryGetControllerRay(_vrGripIsLeft, out Ray activeRay))
                {
                    Vector3 raySphereDir = ComputeRayDirectionOnCameraSphere(activeRay, cam.transform.position, GetSphereRadius());
                    _vrTargetSphereDir = SettingsMenuInputAndPlacement.ClampElevation(_vrSphereGrabRotOffset * raySphereDir, maxSphereElevationDeg);
                }
                return;
            }

            if (rightJustPressed && TryGetControllerRay(isLeft: false, out Ray rightRay))
            {
                if (TryBeginVrGripDragFromRay(rightRay, Camera.main, isLeftHand: false))
                    return;
            }

            if (leftJustPressed && TryGetControllerRay(isLeft: true, out Ray leftRay))
            {
                TryBeginVrGripDragFromRay(leftRay, Camera.main, isLeftHand: true);
            }
        }

        private void StepSmoothSphericalFollow(float dt)
        {
            if (panelRoot == null || dt <= 0f)
                return;
            Camera cam = _dragCamera != null ? _dragCamera : Camera.main;
            if (cam == null) return;

            Vector3 camPos = cam.transform.position;
            float radius = GetSphereRadius();
            Vector3 curDir = panelRoot.position - camPos;
            curDir = curDir.sqrMagnitude > 1e-5f ? curDir.normalized : _vrTargetSphereDir;

            float t = 1f - Mathf.Exp(-followLerpSpeed * Mathf.Clamp(dt, 0f, 0.1f));
            Vector3 nextDir = Vector3.Slerp(curDir, _vrTargetSphereDir, t).normalized;
            nextDir = SettingsMenuInputAndPlacement.ClampElevation(nextDir, maxSphereElevationDeg);

            if (menuPlacement != null)
            {
                menuPlacement.SetSphericalDirection(nextDir, cam);
            }
            else
            {
                panelRoot.SetPositionAndRotation(
                    camPos + nextDir * radius,
                    Quaternion.LookRotation(nextDir, Vector3.up));
            }
        }

        private void StepSmoothPlanarFollow(float dt)
        {
            if (panelRoot == null || dt <= 0f)
                return;

            float t = 1f - Mathf.Exp(-followLerpSpeed * Mathf.Clamp(dt, 0f, 0.1f));
            panelRoot.position = Vector3.Lerp(panelRoot.position, _targetWorldPos, t);

            if (faceCameraWhileDragging && _dragCamera != null)
            {
                Vector3 toPanel = panelRoot.position - _dragCamera.transform.position;
                if (keepUprightInVr && XRSettings.isDeviceActive)
                    toPanel.y = 0f;
                if (toPanel.sqrMagnitude > 1e-4f)
                {
                    Quaternion targetRot = Quaternion.LookRotation(toPanel.normalized, Vector3.up);
                    panelRoot.rotation = Quaternion.Slerp(panelRoot.rotation, targetRot, t);
                }
            }
        }

        private static Vector3 ComputeRayDirectionOnCameraSphere(Ray ray, Vector3 camPos, float radius)
        {
            Vector3 d = ray.direction.sqrMagnitude > 1e-5f ? ray.direction.normalized : Vector3.forward;
            Vector3 oc = ray.origin - camPos;
            float b = Vector3.Dot(oc, d);
            float c = Vector3.Dot(oc, oc) - radius * radius;
            float disc = b * b - c;

            if (disc >= 0f)
            {
                float t = -b + Mathf.Sqrt(disc);
                if (t > 0.01f)
                {
                    Vector3 hitOnSphere = ray.origin + d * t;
                    Vector3 dir = hitOnSphere - camPos;
                    if (dir.sqrMagnitude > 1e-5f)
                        return dir.normalized;
                }
            }

            Vector3 fallback = (ray.origin + d * radius) - camPos;
            return fallback.sqrMagnitude > 1e-5f ? fallback.normalized : d;
        }

        private float GetSphereRadius()
        {
            return menuPlacement != null ? menuPlacement.VrSphereRadiusMeters : 1.05f;
        }

        private bool TryGetControllerRay(bool isLeft, out Ray ray)
        {
            EnsureControllerReferences();
            Transform origin = isLeft ? (leftRayOrigin != null ? leftRayOrigin : leftControllerTransform)
                                      : (rightRayOrigin != null ? rightRayOrigin : rightControllerTransform);
            if (origin == null)
            {
                ray = default;
                return false;
            }

            ray = new Ray(origin.position, origin.forward.normalized);
            return true;
        }

        private bool IsWorldPointWithinExpandedPanelRect(Vector3 worldPos)
        {
            if (panelRectTransform == null)
                return false;
            Vector3 local = panelRectTransform.InverseTransformPoint(worldPos);
            Rect r = panelRectTransform.rect;
            return local.x >= (r.xMin - vrGrabRectMarginPx) &&
                   local.x <= (r.xMax + vrGrabRectMarginPx) &&
                   local.y >= (r.yMin - vrGrabRectMarginPx) &&
                   local.y <= (r.yMax + vrGrabRectMarginPx);
        }

        private Vector3 ClosestPointOnPanelRectWorld(Vector3 worldPos)
        {
            if (panelRectTransform == null)
                return panelRoot != null ? panelRoot.position : worldPos;
            Vector3 local = panelRectTransform.InverseTransformPoint(worldPos);
            Rect r = panelRectTransform.rect;
            local.x = Mathf.Clamp(local.x, r.xMin, r.xMax);
            local.y = Mathf.Clamp(local.y, r.yMin, r.yMax);
            local.z = 0f;
            return panelRectTransform.TransformPoint(local);
        }

        private void SetupVrGripActions()
        {
            if (_leftGripAction == null)
            {
                _leftGripAction = new InputAction("MenuGripDragLeft", InputActionType.Button);
                _leftGripAction.AddBinding("<XRController>{LeftHand}/{GripButton}");
                _leftGripAction.AddBinding("<XRController>{LeftHand}/gripPressed");
            }
            if (_rightGripAction == null)
            {
                _rightGripAction = new InputAction("MenuGripDragRight", InputActionType.Button);
                _rightGripAction.AddBinding("<XRController>{RightHand}/{GripButton}");
                _rightGripAction.AddBinding("<XRController>{RightHand}/gripPressed");
            }
        }

        private void ResolvePanelReferences()
        {
            Canvas c = GetComponentInParent<Canvas>();
            if (panelRoot == null)
                panelRoot = c != null && c.transform.parent != null ? c.transform.parent : transform.root;
            if (menuPlacement == null && panelRoot != null)
                menuPlacement = panelRoot.GetComponent<SettingsMenuInputAndPlacement>();
            if (panelRectTransform == null && c != null)
            {
                Transform mp = c.transform.Find("MainPanel");
                panelRectTransform = mp != null ? mp as RectTransform : c.GetComponent<RectTransform>();
            }
        }

        private void EnsureControllerReferences()
        {
            if (leftControllerTransform != null && rightControllerTransform != null)
                return;

            var vrLoco = FindFirstObjectByType<VrLocomotionRigController>(FindObjectsInactive.Include);
            if (vrLoco != null)
            {
                if (leftControllerTransform == null)
                    leftControllerTransform = vrLoco.LeftControllerTransform;
                if (rightControllerTransform == null)
                    rightControllerTransform = vrLoco.RightControllerTransform;
                if (leftRayOrigin == null && leftControllerTransform != null)
                    leftRayOrigin = ResolveRayOrigin(leftControllerTransform);
                if (rightRayOrigin == null && rightControllerTransform != null)
                    rightRayOrigin = ResolveRayOrigin(rightControllerTransform);
            }
        }

        private static Transform ResolveRayOrigin(Transform ctrl)
        {
            if (ctrl == null) return null;
            var nearFar = ctrl.GetComponentInChildren<NearFarInteractor>(true);
            if (nearFar != null && nearFar.attachTransform != null)
                return nearFar.attachTransform;
            var rayInteractor = ctrl.GetComponentInChildren<XRRayInteractor>(true);
            if (rayInteractor != null && rayInteractor.rayOriginTransform != null)
                return rayInteractor.rayOriginTransform;
            return ctrl;
        }

        private static bool TryBuildPointerRay(PointerEventData eventData, Camera cam, out Ray ray)
        {
            if (eventData is TrackedDeviceEventData tracked && tracked.rayPoints != null && tracked.rayPoints.Count >= 2)
            {
                Vector3 p0 = tracked.rayPoints[0];
                Vector3 dir = tracked.rayPoints[1] - p0;
                if (dir.sqrMagnitude > 1e-6f)
                {
                    ray = new Ray(p0, dir.normalized);
                    return true;
                }
            }

            if (cam != null)
            {
                ray = cam.ScreenPointToRay(eventData.position);
                return true;
            }

            ray = default;
            return false;
        }

        private void ApplyVisualState()
        {
            if (handlePillImage != null)
            {
                handlePillImage.color = _isDragging
                    ? pillDragColor
                    : (_isHovered ? pillHoverColor : pillIdleColor);
            }

            if (gripStripBackground != null)
            {
                gripStripBackground.color = _isDragging
                    ? stripDragColor
                    : (_isHovered ? stripHoverColor : stripIdleColor);
            }
        }

#if UNITY_EDITOR
        public void EditorBindReferences(Transform root, Image pillImage, Image stripBg)
        {
            panelRoot = root;
            handlePillImage = pillImage;
            gripStripBackground = stripBg;
            ResolvePanelReferences();
            ApplyVisualState();
        }

        public void EditorBindVrControllers(Transform leftCtrl, Transform rightCtrl, Transform leftRay, Transform rightRay)
        {
            leftControllerTransform = leftCtrl;
            rightControllerTransform = rightCtrl;
            leftRayOrigin = leftRay != null ? leftRay : ResolveRayOrigin(leftCtrl);
            rightRayOrigin = rightRay != null ? rightRay : ResolveRayOrigin(rightCtrl);
            ResolvePanelReferences();
        }
#endif
    }
}
