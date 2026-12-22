using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace VRGame.UI
{
    /// <summary>
    /// Interactive 2-zone HSV Color Picker (Outer 360-deg Rainbow Hue Ring + Inner Saturation x Value Square)
    /// supporting both OpenXR VR Ray/Poke pointers and Desktop PC Mouse click & drag.
    /// </summary>
    public class HairColorWheelControl : MonoBehaviour,
        IPointerDownHandler,
        IDragHandler,
        IPointerUpHandler
    {
        private enum DragZone
        {
            None = 0,
            HueRing = 1,
            SvSquare = 2
        }

        [Header("Default Hair HSV (Default Uncolored White = S:0, V:1)")]
        [SerializeField] private float defaultHue = 0.58f;
        [SerializeField] private float defaultSaturation = 0.0f;
        [SerializeField] private float defaultValue = 1.0f;
        [Tooltip("Automatic initial saturation applied when tapping the Hue ring directly from the default uncolored state.")]
        [SerializeField] private float autoHueTapSaturation = 0.58f;
        [SerializeField] private float autoHueTapValue = 0.96f;

        [Header("Geometry (Local Pixels in wheelRootRect)")]
        [SerializeField] private float ringInnerRadius = 88f;
        [SerializeField] private float ringOuterRadius = 120f;

        [Header("UI References")]
        [SerializeField] private RectTransform wheelRootRect;
        [SerializeField] private RectTransform svSquareRect;
        [SerializeField] private RawImage svSquareRawImage;
        [SerializeField] private RectTransform hueCursorRect;
        [SerializeField] private RectTransform svCursorRect;
        [SerializeField] private Button resetButton;

        [Header("Live State")]
        [SerializeField] private float currentHue = 0.58f;
        [SerializeField] private float currentSaturation = 0.0f;
        [SerializeField] private float currentValue = 1.0f;
        [SerializeField] private bool isAtDefault = true;

        private const int SvTexSize = 32;
        private Texture2D _svTexture;
        private Color32[] _svPixels;
        private float _lastBakedHue = -999f;
        private DragZone _activeDragZone = DragZone.None;

        /// <summary>
        /// Fired whenever hair HSV changes: (hue 0..1, sat 0..1, val 0..1, isDefault).
        /// </summary>
        public event Action<float, float, float, bool> OnHairHsvChanged;

        public float CurrentHue => currentHue;
        public float CurrentSaturation => currentSaturation;
        public float CurrentValue => currentValue;
        public bool IsAtDefault => isAtDefault;
        public Color CurrentRgbColor => isAtDefault ? Color.white : Color.HSVToRGB(currentHue, currentSaturation, currentValue);

        private void Awake()
        {
            BindResetButton();
            EnsureSvTextureAndVisuals();
        }

        private void OnEnable()
        {
            BindResetButton();
            EnsureSvTextureAndVisuals();
        }

        private void OnDestroy()
        {
            if (resetButton != null)
                resetButton.onClick.RemoveListener(ResetToDefault);

            if (_svTexture != null)
            {
                if (Application.isPlaying)
                    Destroy(_svTexture);
                else
                    DestroyImmediate(_svTexture);
                _svTexture = null;
            }
        }

        private void BindResetButton()
        {
            if (resetButton == null) return;
            resetButton.onClick.RemoveListener(ResetToDefault);
            resetButton.onClick.AddListener(ResetToDefault);
        }

        public void SetDefaultHsv(float h, float s, float v)
        {
            defaultHue = Mathf.Repeat(h, 1f);
            defaultSaturation = Mathf.Clamp01(s);
            defaultValue = Mathf.Clamp01(v);
        }

        public void ResetToDefault()
        {
            SetHsv(defaultHue, defaultSaturation, defaultValue, isDefault: true, notify: true);
        }

        public void SetRgbColor(Color rgb, bool notify = true)
        {
            Color.RGBToHSV(rgb, out float h, out float s, out float v);
            bool isDef = s < 0.005f && v > 0.995f;
            SetHsv(isDef ? defaultHue : h, s, v, isDefault: isDef, notify: notify);
        }

        public void SetHsv(float h, float s, float v, bool isDefault = false, bool notify = true)
        {
            float nh = Mathf.Repeat(h, 1f);
            float ns = Mathf.Clamp01(s);
            float nv = Mathf.Clamp01(v);

            bool changed =
                isAtDefault != isDefault ||
                Mathf.Abs(currentHue - nh) > 1e-4f ||
                Mathf.Abs(currentSaturation - ns) > 1e-4f ||
                Mathf.Abs(currentValue - nv) > 1e-4f;

            currentHue = nh;
            currentSaturation = ns;
            currentValue = nv;
            isAtDefault = isDefault;

            EnsureSvTextureAndVisuals();

            if (notify && changed)
                OnHairHsvChanged?.Invoke(currentHue, currentSaturation, currentValue, isAtDefault);
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (!TryGetWheelLocalPoint(eventData, out Vector2 localPt))
                return;

            float r = localPt.magnitude;
            Vector2 halfSv = GetSvHalfExtents();

            if (r >= ringInnerRadius - 7f && r <= ringOuterRadius + 14f)
            {
                _activeDragZone = DragZone.HueRing;
                ApplyPointerToZone(localPt, _activeDragZone, isInitialTap: true);
            }
            else if (Mathf.Abs(localPt.x) <= halfSv.x + 8f && Mathf.Abs(localPt.y) <= halfSv.y + 8f)
            {
                _activeDragZone = DragZone.SvSquare;
                ApplyPointerToZone(localPt, _activeDragZone, isInitialTap: true);
            }
            else
            {
                _activeDragZone = DragZone.None;
            }
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (_activeDragZone == DragZone.None) return;
            if (!TryGetWheelLocalPoint(eventData, out Vector2 localPt))
                return;

            ApplyPointerToZone(localPt, _activeDragZone, isInitialTap: false);
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            _activeDragZone = DragZone.None;
        }

        private void ApplyPointerToZone(Vector2 localPt, DragZone zone, bool isInitialTap)
        {
            if (zone == DragZone.HueRing)
            {
                if (localPt.sqrMagnitude < 16f) return;
                float angleRad = Mathf.Atan2(localPt.y, localPt.x);
                float hue = Mathf.Repeat(angleRad / (2f * Mathf.PI), 1f);

                // When tapping the outer rainbow wheel directly from the default white state,
                // automatically engage natural anime-hair saturation so a single tap visibly changes hair color!
                float sat = currentSaturation;
                float val = currentValue;
                if (isAtDefault || (isInitialTap && sat < 0.06f && val > 0.92f))
                {
                    sat = autoHueTapSaturation;
                    val = autoHueTapValue;
                }

                SetHsv(hue, sat, val, isDefault: false, notify: true);
            }
            else if (zone == DragZone.SvSquare)
            {
                Vector2 halfSv = GetSvHalfExtents();
                float sat = Mathf.Clamp01((localPt.x + halfSv.x) / Mathf.Max(1f, 2f * halfSv.x));
                float val = Mathf.Clamp01((localPt.y + halfSv.y) / Mathf.Max(1f, 2f * halfSv.y));
                SetHsv(currentHue, sat, val, isDefault: false, notify: true);
            }
        }

        private bool TryGetWheelLocalPoint(PointerEventData eventData, out Vector2 localPt)
        {
            localPt = Vector2.zero;
            RectTransform refRect = wheelRootRect != null ? wheelRootRect : transform as RectTransform;
            if (refRect == null) return false;

            Canvas rootCanvas = GetComponentInParent<Canvas>();
            Camera eventCam = null;
            if (rootCanvas == null || rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay)
            {
                eventCam = eventData.pressEventCamera != null
                    ? eventData.pressEventCamera
                    : (eventData.enterEventCamera != null ? eventData.enterEventCamera : (rootCanvas != null ? rootCanvas.worldCamera : null));
            }

            return RectTransformUtility.ScreenPointToLocalPointInRectangle(refRect, eventData.position, eventCam, out localPt);
        }

        private Vector2 GetSvHalfExtents()
        {
            if (svSquareRect != null && svSquareRect.rect.width > 4f)
                return new Vector2(svSquareRect.rect.width * 0.5f, svSquareRect.rect.height * 0.5f);
            return new Vector2(58f, 58f);
        }

        public void EnsureSvTextureAndVisuals()
        {
            if (_svTexture == null)
            {
                _svTexture = new Texture2D(SvTexSize, SvTexSize, TextureFormat.RGBA32, false)
                {
                    name = "HairColorSVSquare_Runtime",
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear,
                    hideFlags = HideFlags.DontSave
                };
                _svPixels = new Color32[SvTexSize * SvTexSize];
                _lastBakedHue = -999f;
            }

            if (svSquareRawImage != null && svSquareRawImage.texture != _svTexture)
                svSquareRawImage.texture = _svTexture;

            if (Mathf.Abs(_lastBakedHue - currentHue) > 1e-4f)
            {
                _lastBakedHue = currentHue;
                Color pureHue = Color.HSVToRGB(currentHue, 1f, 1f);
                for (int y = 0; y < SvTexSize; y++)
                {
                    float v = y / (float)(SvTexSize - 1);
                    for (int x = 0; x < SvTexSize; x++)
                    {
                        float s = x / (float)(SvTexSize - 1);
                        float r = v * (1f + s * (pureHue.r - 1f));
                        float g = v * (1f + s * (pureHue.g - 1f));
                        float b = v * (1f + s * (pureHue.b - 1f));
                        _svPixels[y * SvTexSize + x] = new Color32(
                            (byte)Mathf.RoundToInt(Mathf.Clamp01(r) * 255f),
                            (byte)Mathf.RoundToInt(Mathf.Clamp01(g) * 255f),
                            (byte)Mathf.RoundToInt(Mathf.Clamp01(b) * 255f),
                            255);
                    }
                }
                _svTexture.SetPixels32(_svPixels);
                _svTexture.Apply(updateMipmaps: false, makeNoLongerReadable: false);
            }

            if (hueCursorRect != null)
            {
                float midR = 0.5f * (ringInnerRadius + ringOuterRadius);
                float rad = currentHue * 2f * Mathf.PI;
                hueCursorRect.anchoredPosition = new Vector2(Mathf.Cos(rad) * midR, Mathf.Sin(rad) * midR);
            }

            if (svCursorRect != null)
            {
                Vector2 halfSv = GetSvHalfExtents();
                svCursorRect.anchoredPosition = new Vector2(
                    Mathf.Lerp(-halfSv.x, halfSv.x, currentSaturation),
                    Mathf.Lerp(-halfSv.y, halfSv.y, currentValue));
            }
        }

#if UNITY_EDITOR
        public void EditorBindReferences(
            RectTransform wheelRoot,
            RectTransform svRect,
            RawImage svImg,
            RectTransform hueCursor,
            RectTransform svCursor,
            Button resetBtn,
            float innerRad,
            float outerRad)
        {
            wheelRootRect = wheelRoot;
            svSquareRect = svRect;
            svSquareRawImage = svImg;
            hueCursorRect = hueCursor;
            svCursorRect = svCursor;
            resetButton = resetBtn;
            ringInnerRadius = innerRad;
            ringOuterRadius = outerRad;
            EnsureSvTextureAndVisuals();
        }
#endif
    }
}
