using System;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

namespace VRGame.UI
{
    /// <summary>
    /// Dual-thumb horizontal range slider supporting both OpenXR VR ray/poke pointers
    /// and PC desktop mouse click/drag/scroll wheel.
    /// </summary>
    public class DualRangeSliderControl : MonoBehaviour,
        IPointerDownHandler,
        IDragHandler,
        IPointerUpHandler,
        IScrollHandler
    {
        private enum ActiveThumb
        {
            None = 0,
            Min = 1,
            Max = 2
        }

        [Header("Range Bounds")]
        [SerializeField] private float minLimit = 0f;
        [SerializeField] private float maxLimit = 140f;
        [SerializeField] private float snapStep = 1f;
        [SerializeField] private float scrollStep = 5f;
        [SerializeField] private bool allowMouseWheelScroll = true;
        [SerializeField] private float minGap = 0f;
        [SerializeField] private float currentMin = 70f;
        [SerializeField] private float currentMax = 140f;
        [SerializeField] private string valueFormat = "{0} 〜 {1} BPM";

        [Header("UI References")]
        [SerializeField] private RectTransform trackRect;
        [SerializeField] private RectTransform fillBarRect;
        [SerializeField] private RectTransform minThumbRect;
        [SerializeField] private RectTransform maxThumbRect;
        [SerializeField] private TMP_Text valueLabel;

        private ActiveThumb _activeThumb = ActiveThumb.None;
        private bool _isInteractable = true;

        public event Action<float, float> OnRangeChanged;

        public float MinLimit => minLimit;
        public float MaxLimit => maxLimit;
        public float CurrentMin => currentMin;
        public float CurrentMax => currentMax;
        public bool IsInteractable => _isInteractable;
        public bool AllowMouseWheelScroll => allowMouseWheelScroll && scrollStep > 0f;

        public void SetMouseWheelScrollEnabled(bool enabled)
        {
            allowMouseWheelScroll = enabled;
        }

        public void SetValueFormat(string format)
        {
            if (!string.IsNullOrEmpty(format))
                valueFormat = format;
            ApplyVisuals();
        }

        public void SetInteractable(bool interactable)
        {
            _isInteractable = interactable;
            if (!_isInteractable)
                _activeThumb = ActiveThumb.None;
        }

        private void Awake()
        {
            ApplyVisuals();
        }

        public void ConfigureBounds(
            float minLim,
            float maxLim,
            float step,
            float scrollDelta,
            string format,
            float minimumGap = 0f,
            bool enableMouseWheelScroll = true)
        {
            minLimit = minLim;
            maxLimit = Mathf.Max(minLim + 1f, maxLim);
            snapStep = Mathf.Max(0.1f, step);
            scrollStep = scrollDelta <= 0f ? 0f : Mathf.Max(snapStep, scrollDelta);
            allowMouseWheelScroll = enableMouseWheelScroll && scrollStep > 0f;
            minGap = Mathf.Clamp(minimumGap, 0f, maxLimit - minLimit);
            if (!string.IsNullOrEmpty(format))
                valueFormat = format;

            SetRange(currentMin, currentMax, notify: false);
        }

        public void SetRange(float minVal, float maxVal, bool notify = true)
        {
            float lo = SnapValue(Mathf.Clamp(minVal, minLimit, maxLimit));
            float hi = SnapValue(Mathf.Clamp(maxVal, minLimit, maxLimit));
            if (hi < lo)
            {
                float tmp = lo;
                lo = hi;
                hi = tmp;
            }

            if (hi - lo < minGap)
            {
                if (lo + minGap <= maxLimit)
                    hi = SnapValue(Mathf.Min(maxLimit, lo + minGap));
                else
                    lo = SnapValue(Mathf.Max(minLimit, hi - minGap));
            }

            bool changed = !Mathf.Approximately(currentMin, lo) || !Mathf.Approximately(currentMax, hi);
            currentMin = lo;
            currentMax = hi;
            ApplyVisuals();

            if (notify && changed)
                OnRangeChanged?.Invoke(currentMin, currentMax);
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (!_isInteractable)
                return;
            if (!TryGetPointerValue(eventData, out float val))
                return;

            float dMin = Mathf.Abs(val - currentMin);
            float dMax = Mathf.Abs(val - currentMax);

            if (Mathf.Approximately(dMin, dMax))
            {
                if (val < currentMin)
                    _activeThumb = ActiveThumb.Min;
                else if (val > currentMax)
                    _activeThumb = ActiveThumb.Max;
                else
                    _activeThumb = currentMax < maxLimit ? ActiveThumb.Max : ActiveThumb.Min;
            }
            else
            {
                _activeThumb = dMin < dMax ? ActiveThumb.Min : ActiveThumb.Max;
            }

            if (_activeThumb == ActiveThumb.Min && minThumbRect != null)
                minThumbRect.SetAsLastSibling();
            else if (_activeThumb == ActiveThumb.Max && maxThumbRect != null)
                maxThumbRect.SetAsLastSibling();

            ApplyThumbDragValue(val);
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (!_isInteractable || _activeThumb == ActiveThumb.None)
                return;

            if (TryGetPointerValue(eventData, out float val))
                ApplyThumbDragValue(val);
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            _activeThumb = ActiveThumb.None;
            ApplyVisuals();
        }

        public void OnScroll(PointerEventData eventData)
        {
            if (!allowMouseWheelScroll || scrollStep <= 0f)
            {
                // Forward mouse wheel scroll to ancestor ScrollRect (e.g., Advanced Settings page) without altering slider range
                if (eventData != null && transform.parent != null)
                    ExecuteEvents.ExecuteHierarchy(transform.parent.gameObject, eventData, ExecuteEvents.scrollHandler);
                return;
            }

            if (!_isInteractable || eventData == null || Mathf.Approximately(eventData.scrollDelta.y, 0f))
                return;

            float delta = Mathf.Sign(eventData.scrollDelta.y) * scrollStep;
            bool moveMin = false;
            if (TryGetPointerValue(eventData, out float val))
                moveMin = Mathf.Abs(val - currentMin) < Mathf.Abs(val - currentMax);

            if (moveMin)
            {
                float nextMin = Mathf.Clamp(currentMin + delta, minLimit, currentMax - minGap);
                SetRange(nextMin, currentMax, notify: true);
            }
            else
            {
                float nextMax = Mathf.Clamp(currentMax + delta, currentMin + minGap, maxLimit);
                SetRange(currentMin, nextMax, notify: true);
            }
        }

        private void ApplyThumbDragValue(float rawValue)
        {
            float snapped = SnapValue(Mathf.Clamp(rawValue, minLimit, maxLimit));
            if (_activeThumb == ActiveThumb.Min)
            {
                float clampedMin = Mathf.Clamp(snapped, minLimit, currentMax - minGap);
                SetRange(clampedMin, currentMax, notify: true);
            }
            else if (_activeThumb == ActiveThumb.Max)
            {
                float clampedMax = Mathf.Clamp(snapped, currentMin + minGap, maxLimit);
                SetRange(currentMin, clampedMax, notify: true);
            }
        }

        private bool TryGetPointerValue(PointerEventData eventData, out float value)
        {
            value = currentMin;
            RectTransform refRect = trackRect != null ? trackRect : transform as RectTransform;
            if (refRect == null)
                return false;

            Camera eventCam = eventData.pressEventCamera != null
                ? eventData.pressEventCamera
                : eventData.enterEventCamera;

            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    refRect, eventData.position, eventCam, out Vector2 localPt))
                return false;

            Rect r = refRect.rect;
            if (r.width <= 1e-3f)
                return false;

            float t = Mathf.Clamp01(Mathf.InverseLerp(r.xMin, r.xMax, localPt.x));
            value = Mathf.Lerp(minLimit, maxLimit, t);
            return true;
        }

        private float SnapValue(float val)
        {
            if (snapStep > 0.01f)
                val = Mathf.Round(val / snapStep) * snapStep;
            return Mathf.Clamp(val, minLimit, maxLimit);
        }

        public void ApplyVisuals()
        {
            float span = Mathf.Max(1e-4f, maxLimit - minLimit);
            float tMin = Mathf.Clamp01((currentMin - minLimit) / span);
            float tMax = Mathf.Clamp01((currentMax - minLimit) / span);

            if (fillBarRect != null)
            {
                float halfH = fillBarRect.sizeDelta.y > 0.5f ? fillBarRect.sizeDelta.y * 0.5f : 4f;
                fillBarRect.anchorMin = new Vector2(tMin, 0.5f);
                fillBarRect.anchorMax = new Vector2(tMax, 0.5f);
                fillBarRect.pivot = new Vector2(0.5f, 0.5f);
                fillBarRect.offsetMin = new Vector2(0f, -halfH);
                fillBarRect.offsetMax = new Vector2(0f, halfH);
            }

            if (minThumbRect != null)
            {
                minThumbRect.anchorMin = new Vector2(tMin, 0.5f);
                minThumbRect.anchorMax = new Vector2(tMin, 0.5f);
                minThumbRect.anchoredPosition = Vector2.zero;
            }

            if (maxThumbRect != null)
            {
                maxThumbRect.anchorMin = new Vector2(tMax, 0.5f);
                maxThumbRect.anchorMax = new Vector2(tMax, 0.5f);
                maxThumbRect.anchoredPosition = Vector2.zero;
            }

            if (valueLabel != null && !string.IsNullOrEmpty(valueFormat))
            {
                string sMin = Mathf.RoundToInt(currentMin).ToString(CultureInfo.InvariantCulture);
                string sMax = Mathf.RoundToInt(currentMax).ToString(CultureInfo.InvariantCulture);
                string formatted;
                try
                {
                    formatted = string.Format(CultureInfo.InvariantCulture, valueFormat, sMin, sMax);
                }
                catch (FormatException)
                {
                    formatted = $"{sMin} 〜 {sMax}";
                }
                UiLocalizationManager.ApplyText(valueLabel, formatted);
            }
        }

#if UNITY_EDITOR
        public void EditorBindReferences(
            RectTransform track,
            RectTransform fillBar,
            RectTransform minThumb,
            RectTransform maxThumb,
            TMP_Text label)
        {
            trackRect = track;
            fillBarRect = fillBar;
            minThumbRect = minThumb;
            maxThumbRect = maxThumb;
            valueLabel = label;
            ApplyVisuals();
        }
#endif
    }
}
