using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace VRGame.UI
{
    /// <summary>
    /// Interactive semicircular analog BPM gauge (0..140 BPM) supporting both
    /// VR XR Interaction Toolkit ray/poke pointers and PC desktop mouse click/drag/scroll.
    /// </summary>
    public class BpmGaugeControl : MonoBehaviour,
        IPointerDownHandler,
        IDragHandler,
        IPointerUpHandler,
        IScrollHandler
    {
        [Header("Gauge Bounds")]
        [SerializeField] private float minBpm = 0f;
        [SerializeField] private float maxBpm = 140f;
        [SerializeField] private float defaultBpm = 70f;
        [SerializeField] private float snapStepBpm = 1f;
        [SerializeField] private float scrollStepBpm = 5f;
        [SerializeField] private float currentBpm = 70f;

        [Header("UI References")]
        [Tooltip("RectTransform whose pivot is placed at the semicircular dial center (needle hub).")]
        [SerializeField] private RectTransform dialHubRect;
        [SerializeField] private RectTransform needlePivot;
        [SerializeField] private TMP_Text bpmValueText;
        [SerializeField] private TMP_Text bpmUnitText;
        [SerializeField] private Button resetButton;
        [SerializeField] private TMP_Text[] majorTickLabels;

        private bool _isInputLocked;

        public event Action<float> OnBpmChanged;

        public float MinBpm => minBpm;
        public float MaxBpm => maxBpm;
        public float DefaultBpm => defaultBpm;
        public float CurrentBpm => currentBpm;
        public float NormalizedValue => Mathf.InverseLerp(minBpm, maxBpm, currentBpm);
        public bool IsInputLocked => _isInputLocked;

        public void SetInputLocked(bool locked)
        {
            _isInputLocked = locked;
            if (resetButton != null)
                resetButton.interactable = !locked;
        }

        private void Awake()
        {
            if (resetButton != null)
            {
                resetButton.onClick.RemoveListener(ResetToDefault);
                resetButton.onClick.AddListener(ResetToDefault);
            }

            ApplyVisuals();
        }

        private void OnDestroy()
        {
            if (resetButton != null)
                resetButton.onClick.RemoveListener(ResetToDefault);
        }

        public void ConfigureRange(float min, float max, float defaultValue, float snapStep = 1f, float scrollStep = 5f)
        {
            minBpm = Mathf.Max(0f, min);
            maxBpm = Mathf.Max(minBpm + 1f, max);
            defaultBpm = Mathf.Clamp(defaultValue, minBpm, maxBpm);
            snapStepBpm = Mathf.Max(0.5f, snapStep);
            scrollStepBpm = Mathf.Max(1f, scrollStep);
            UpdateTickLabels();
            SetBpm(Mathf.Clamp(currentBpm, minBpm, maxBpm), notify: false);
        }

        public void SetBpm(float bpm, bool notify = true, bool snap = true)
        {
            float clamped = Mathf.Clamp(bpm, minBpm, maxBpm);
            if (snap && snapStepBpm > 0.01f)
                clamped = Mathf.Round(clamped / snapStepBpm) * snapStepBpm;
            clamped = Mathf.Clamp(clamped, minBpm, maxBpm);

            bool changed = Mathf.Abs(currentBpm - clamped) > 1e-4f;
            currentBpm = clamped;
            ApplyVisuals();

            if (notify && changed)
                OnBpmChanged?.Invoke(currentBpm);
        }

        public void ResetToDefault()
        {
            if (_isInputLocked) return;
            SetBpm(defaultBpm, notify: true);
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (_isInputLocked) return;
            UpdateFromPointer(eventData);
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (_isInputLocked) return;
            UpdateFromPointer(eventData);
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (_isInputLocked) return;
            // Keep final snapped value cleanly applied.
            ApplyVisuals();
        }

        public void OnScroll(PointerEventData eventData)
        {
            if (_isInputLocked || Mathf.Approximately(eventData.scrollDelta.y, 0f))
                return;

            float delta = Mathf.Sign(eventData.scrollDelta.y) * scrollStepBpm;
            SetBpm(currentBpm + delta, notify: true);
        }

        private void UpdateFromPointer(PointerEventData eventData)
        {
            RectTransform refRect = dialHubRect != null ? dialHubRect : transform as RectTransform;
            if (refRect == null) return;

            Camera eventCam = eventData.pressEventCamera != null
                ? eventData.pressEventCamera
                : eventData.enterEventCamera;

            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    refRect, eventData.position, eventCam, out Vector2 localPt))
                return;

            // Ignore dead zone right on top of the exact pivot point to avoid jitter.
            if (localPt.sqrMagnitude < 16f)
                return;

            float deg = Mathf.Atan2(localPt.y, localPt.x) * Mathf.Rad2Deg;
            float t;
            if (deg >= 0f)
            {
                // Semicircle top half: 180 deg (left) -> t=0 (minBpm), 90 deg (top) -> t=0.5, 0 deg (right) -> t=1 (maxBpm).
                t = Mathf.Clamp01((180f - deg) / 180f);
            }
            else
            {
                // Slightly below horizontal baseline: clamp to nearest end.
                t = deg < -90f ? 0f : 1f;
            }

            SetBpm(Mathf.Lerp(minBpm, maxBpm, t), notify: true);
        }

        public void RefreshLocalization()
        {
            ApplyVisuals();
        }

        private void ApplyVisuals()
        {
            float t = NormalizedValue;

            // Needle sprite points straight UP (+Y) at Z = 0 deg.
            // +90 deg CCW = left (minBpm = 0), 0 deg = top (mid = 70), -90 deg CW = right (maxBpm = 140).
            if (needlePivot != null)
            {
                float zAngle = Mathf.Lerp(90f, -90f, t);
                needlePivot.localEulerAngles = new Vector3(0f, 0f, zAngle);
            }

            if (bpmValueText != null)
                bpmValueText.text = Mathf.RoundToInt(currentBpm).ToString();

            if (bpmUnitText != null)
                UiLocalizationManager.ApplyKey(bpmUnitText, "scene_motion.bpm_unit", "BPM");
        }

        private void UpdateTickLabels()
        {
            if (majorTickLabels == null || majorTickLabels.Length < 2)
                return;

            int last = majorTickLabels.Length - 1;
            for (int i = 0; i < majorTickLabels.Length; i++)
            {
                if (majorTickLabels[i] == null) continue;
                float val = Mathf.Lerp(minBpm, maxBpm, i / (float)last);
                majorTickLabels[i].text = Mathf.RoundToInt(val).ToString();
            }
        }

#if UNITY_EDITOR
        public void EditorBindReferences(
            RectTransform hub,
            RectTransform needle,
            TMP_Text valueText,
            TMP_Text unitText,
            Button resetBtn,
            TMP_Text[] tickLabels)
        {
            dialHubRect = hub;
            needlePivot = needle;
            bpmValueText = valueText;
            bpmUnitText = unitText;
            resetButton = resetBtn;
            majorTickLabels = tickLabels;
            UpdateTickLabels();
            ApplyVisuals();
        }
#endif
    }
}
