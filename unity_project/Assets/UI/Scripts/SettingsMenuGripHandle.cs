using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.UI;

namespace VRGame.UI
{
    /// <summary>
    /// Top grip/drag handle for moving the World Space Settings Menu in both
    /// VR (OpenXR XRI Ray/Poke pointer drag) and PC Desktop (Mouse left-button drag).
    /// Also provides hover/active champagne-gold highlight feedback on the pill handle bar.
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
        [SerializeField] private Image handlePillImage;
        [SerializeField] private Image gripStripBackground;

        [Header("Behavior")]
        [SerializeField] private bool faceCameraWhileDragging = true;
        [SerializeField] private bool keepUprightInVr = true;
        [SerializeField] private float followLerpSpeed = 24f;

        [Header("Visual Feedback Colors")]
        [SerializeField] private Color pillIdleColor = new Color(0.84f, 0.78f, 0.62f, 0.55f);
        [SerializeField] private Color pillHoverColor = new Color(0.95f, 0.87f, 0.61f, 0.92f);
        [SerializeField] private Color pillDragColor = new Color(0.98f, 0.90f, 0.66f, 1.00f);
        [SerializeField] private Color stripIdleColor = new Color(1f, 1f, 1f, 0.03f);
        [SerializeField] private Color stripHoverColor = new Color(0.95f, 0.87f, 0.61f, 0.09f);
        [SerializeField] private Color stripDragColor = new Color(0.95f, 0.87f, 0.61f, 0.14f);

        private bool _isHovered;
        private bool _isDragging;
        private Plane _dragPlane;
        private Vector3 _grabOffsetWorld;
        private Vector3 _targetWorldPos;
        private Camera _dragCamera;

        private void Awake()
        {
            if (panelRoot == null)
            {
                Canvas c = GetComponentInParent<Canvas>();
                panelRoot = c != null && c.transform.parent != null ? c.transform.parent : transform.root;
            }
            ApplyVisualState();
        }

        private void OnDisable()
        {
            _isDragging = false;
            _isHovered = false;
            ApplyVisualState();
        }

        private void Update()
        {
            if (!_isDragging || panelRoot == null)
                return;

            float t = 1f - Mathf.Exp(-followLerpSpeed * Time.unscaledDeltaTime);
            panelRoot.position = Vector3.Lerp(panelRoot.position, _targetWorldPos, t);

            if (faceCameraWhileDragging && _dragCamera != null)
            {
                Vector3 toPanel = panelRoot.position - _dragCamera.transform.position;
                if (keepUprightInVr && UnityEngine.XR.XRSettings.isDeviceActive)
                    toPanel.y = 0f;
                if (toPanel.sqrMagnitude > 1e-4f)
                {
                    Quaternion targetRot = Quaternion.LookRotation(toPanel.normalized, Vector3.up);
                    panelRoot.rotation = Quaternion.Slerp(panelRoot.rotation, targetRot, t);
                }
            }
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

        public void OnPointerUp(PointerEventData eventData)
        {
            _isDragging = false;
            ApplyVisualState();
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
            ApplyVisualState();
        }
#endif
    }
}
