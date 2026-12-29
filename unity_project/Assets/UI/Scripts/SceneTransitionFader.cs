using System;
using System.Collections;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR;

namespace VRGame.UI
{
    /// <summary>
    /// Full-view black fade curtain for smooth scene transitions in BOTH
    /// Desktop PC (ScreenSpaceOverlay Canvas) and OpenXR VR (Camera-attached near-plane WorldSpace Canvas).
    /// Deactivates fade canvases completely when alpha == 0 (zero idle GPU overdraw).
    /// </summary>
    public class SceneTransitionFader : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private Camera targetCamera;
        [SerializeField] private Material vrBlackoutOverlayMaterial;

        [Header("Fade Timing")]
        [Range(0.05f, 1.0f)] [SerializeField] private float fadeOutSec = 0.22f;
        [Range(0.02f, 0.5f)] [SerializeField] private float holdBlackSec = 0.12f;
        [Range(0.05f, 1.0f)] [SerializeField] private float fadeInSec = 0.28f;
        [SerializeField] private float vrCurtainDistanceMeters = 0.14f;

        private GameObject _pcCanvasGo;
        private Canvas _pcCanvas;
        private Image _pcFadeImage;
        private GameObject _vrCanvasGo;
        private Canvas _vrCanvas;
        private Image _vrFadeImage;
        private Material _vrOverlayMat;

        private Coroutine _activeRoutine;
        private float _currentAlpha;
#if UNITY_EDITOR
        public bool EditorStepMode { get; set; }
        public float EditorStepDt { get; set; } = 1f / 60f;
        public IEnumerator EditorActiveSequence { get; private set; }
#endif

        public bool IsFading => _activeRoutine != null
#if UNITY_EDITOR
            || EditorActiveSequence != null
#endif
            ;
        public float CurrentAlpha => _currentAlpha;
        public bool IsVrCurtainCanvasEnabled => _vrCanvas != null && _vrCanvas.enabled;
        public int VrCurtainRenderQueue => _vrFadeImage != null && _vrFadeImage.material != null ? _vrFadeImage.material.renderQueue : -1;

        private void Awake()
        {
            if (targetCamera == null)
                targetCamera = Camera.main;
            EnsureCurtains();
            SetAlpha(0f);
        }

        /// <summary>
        /// Runs a smooth fade-to-black -> invoke switch callback -> wait settle frames -> fade-in sequence.
        /// If another fade is already running, snaps cleanly into the latest switch request.
        /// </summary>
        private void Start()
        {
            // Ensure curtains start strictly transparent & inactive after all Awake() calls finish.
            if (_activeRoutine == null)
                SetAlpha(0f);
        }

        private void OnDestroy()
        {
            if (_vrOverlayMat != null)
            {
                Destroy(_vrOverlayMat);
                _vrOverlayMat = null;
            }
        }

        public void RunBlackoutTransition(Action onMidBlackSwitch, int settleFramesAtBlack = 3, Action onPostSettleAtBlack = null)
        {
#if UNITY_EDITOR
            if (!Application.isPlaying && EditorStepMode)
            {
                EditorActiveSequence = TransitionCoroutineCore(
                    onMidBlackSwitch,
                    Mathf.Max(0, settleFramesAtBlack),
                    onPostSettleAtBlack,
                    useUnscaledDeltaTime: false);
                return;
            }
#endif
            if (!Application.isPlaying || !isActiveAndEnabled)
            {
                onMidBlackSwitch?.Invoke();
                onPostSettleAtBlack?.Invoke();
                return;
            }

            if (_activeRoutine != null)
                StopCoroutine(_activeRoutine);

            _activeRoutine = StartCoroutine(TransitionCoroutineCore(
                onMidBlackSwitch,
                Mathf.Max(0, settleFramesAtBlack),
                onPostSettleAtBlack,
                useUnscaledDeltaTime: true));
        }

        private IEnumerator TransitionCoroutineCore(
            Action onMidBlackSwitch,
            int settleFramesAtBlack,
            Action onPostSettleAtBlack,
            bool useUnscaledDeltaTime)
        {
            EnsureCurtains();

            try
            {
                // 1. Fade out to pure black (from current alpha so rapid re-clicks never pop)
                float startA = _currentAlpha;
                float durOut = Mathf.Max(0.02f, fadeOutSec * (1f - startA));
                float elapsed = 0f;
                while (elapsed < durOut)
                {
                    elapsed += StepDeltaTime(useUnscaledDeltaTime);
                    float u = Mathf.Clamp01(elapsed / durOut);
                    SetAlpha(Mathf.Lerp(startA, 1f, u * u * (3f - 2f * u)));
                    yield return null;
                }
                SetAlpha(1f);

                // 2. Switch scene / posture / expression behind pure black curtain
                try { onMidBlackSwitch?.Invoke(); }
                catch (Exception ex) { Debug.LogException(ex); }

                // 3. Wait a few frames for Animator + Partner rig to spawn & settle cleanly while black
                for (int f = 0; f < settleFramesAtBlack; f++)
                    yield return null;

                // Snap camera / XR Origin to the new scene's partner eye pose while still pitch black
                try { onPostSettleAtBlack?.Invoke(); }
                catch (Exception ex) { Debug.LogException(ex); }

                // 4. Brief calm hold at black
                float holdElapsed = 0f;
                while (holdElapsed < holdBlackSec)
                {
                    holdElapsed += StepDeltaTime(useUnscaledDeltaTime);
                    yield return null;
                }

                // 5. Smooth fade in
                float durIn = Mathf.Max(0.02f, fadeInSec);
                elapsed = 0f;
                while (elapsed < durIn)
                {
                    elapsed += StepDeltaTime(useUnscaledDeltaTime);
                    float u = Mathf.Clamp01(elapsed / durIn);
                    SetAlpha(1f - u * u * (3f - 2f * u));
                    yield return null;
                }
            }
            finally
            {
                SetAlpha(0f);
                _activeRoutine = null;
#if UNITY_EDITOR
                EditorActiveSequence = null;
#endif
            }
        }

        private float StepDeltaTime(bool useUnscaledDeltaTime)
        {
            if (useUnscaledDeltaTime)
                return Time.unscaledDeltaTime;
#if UNITY_EDITOR
            return Mathf.Max(0.001f, EditorStepDt);
#else
            return 1f / 60f;
#endif
        }

        public void SetAlpha(float alpha)
        {
            _currentAlpha = Mathf.Clamp01(alpha);
            bool visible = _currentAlpha > 0.001f;
            bool vr = XRSettings.isDeviceActive;

            if (_pcCanvasGo != null)
            {
                bool showPc = visible && !vr;
                if (showPc && _pcCanvas != null && !_pcCanvas.enabled)
                    _pcCanvas.enabled = true;
                if (_pcCanvasGo.activeSelf != showPc)
                    _pcCanvasGo.SetActive(showPc);
                if (showPc && _pcFadeImage != null)
                    _pcFadeImage.color = new Color(0f, 0f, 0f, _currentAlpha);
            }

            if (_vrCanvasGo != null)
            {
                bool showVr = visible && vr;
                if (showVr && targetCamera != null && _vrCanvasGo.transform.parent != targetCamera.transform)
                    AttachVrCurtainToCamera(targetCamera);
                if (showVr && _vrCanvas != null && !_vrCanvas.enabled)
                    _vrCanvas.enabled = true;
                if (_vrCanvasGo.activeSelf != showVr)
                    _vrCanvasGo.SetActive(showVr);
                if (showVr && _vrFadeImage != null)
                    _vrFadeImage.color = new Color(0f, 0f, 0f, _currentAlpha);
            }
        }

        public void EnsureCurtainsForTesting() => EnsureCurtains();

        private void EnsureCurtains()
        {
            if (targetCamera == null)
                targetCamera = Camera.main;

            if (_pcCanvasGo == null)
            {
                _pcCanvasGo = new GameObject("PcBlackoutCurtainCanvas", typeof(RectTransform), typeof(Canvas));
                _pcCanvasGo.transform.SetParent(transform, false);
                _pcCanvas = _pcCanvasGo.GetComponent<Canvas>();
                _pcCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
                _pcCanvas.sortingOrder = 32000;

                var imgGo = new GameObject("BlackoutImage", typeof(RectTransform), typeof(Image));
                imgGo.transform.SetParent(_pcCanvasGo.transform, false);
                RectTransform rt = imgGo.GetComponent<RectTransform>();
                rt.anchorMin = Vector2.zero;
                rt.anchorMax = Vector2.one;
                rt.offsetMin = Vector2.zero;
                rt.offsetMax = Vector2.zero;

                _pcFadeImage = imgGo.GetComponent<Image>();
                _pcFadeImage.color = Color.clear;
                _pcFadeImage.raycastTarget = false;
                _pcCanvasGo.SetActive(false);
            }

            if (_vrCanvasGo == null)
            {
                _vrCanvasGo = new GameObject("VrBlackoutCurtainCanvas", typeof(RectTransform), typeof(Canvas));
                _vrCanvas = _vrCanvasGo.GetComponent<Canvas>();
                _vrCanvas.renderMode = RenderMode.WorldSpace;
                _vrCanvas.sortingOrder = 32000;

                RectTransform cRt = _vrCanvasGo.GetComponent<RectTransform>();
                cRt.sizeDelta = new Vector2(1000f, 1000f);
                cRt.localScale = Vector3.one * 0.002f; // 2m x 2m curtain 14cm in front of HMD covers 100% FOV

                var imgGo = new GameObject("BlackoutImage", typeof(RectTransform), typeof(Image));
                imgGo.transform.SetParent(_vrCanvasGo.transform, false);
                RectTransform rt = imgGo.GetComponent<RectTransform>();
                rt.anchorMin = Vector2.zero;
                rt.anchorMax = Vector2.one;
                rt.offsetMin = Vector2.zero;
                rt.offsetMax = Vector2.zero;

                _vrFadeImage = imgGo.GetComponent<Image>();
                _vrFadeImage.color = Color.clear;
                _vrFadeImage.raycastTarget = false;
                if (vrBlackoutOverlayMaterial != null)
                {
                    if (vrBlackoutOverlayMaterial.renderQueue == 4500)
                    {
                        _vrFadeImage.material = vrBlackoutOverlayMaterial;
                    }
                    else
                    {
                        if (_vrOverlayMat == null)
                        {
                            _vrOverlayMat = new Material(vrBlackoutOverlayMaterial)
                            {
                                name = vrBlackoutOverlayMaterial.name + "_Runtime",
                                hideFlags = HideFlags.DontSave,
                                renderQueue = 4500
                            };
                        }
                        _vrFadeImage.material = _vrOverlayMat;
                    }
                }
                else
                {
                    Shader overlayShader = Shader.Find("VRGame/UI/WorldSpaceOverlayDefault");
                    if (overlayShader != null)
                    {
                        _vrOverlayMat = new Material(overlayShader)
                        {
                            name = "SceneTransitionFader_VrOverlayMat",
                            hideFlags = HideFlags.DontSave,
                            renderQueue = 4500 // Strictly over SettingsMenuUI (4000) & VrMenuPointer (4002/4003)
                        };
                        _vrFadeImage.material = _vrOverlayMat;
                    }
                }

                if (targetCamera != null)
                    AttachVrCurtainToCamera(targetCamera);
                else
                    _vrCanvasGo.transform.SetParent(transform, false);

                _vrCanvasGo.SetActive(false);
            }
        }

        private void AttachVrCurtainToCamera(Camera cam)
        {
            if (_vrCanvasGo == null || cam == null) return;
            _vrCanvasGo.transform.SetParent(cam.transform, false);
            _vrCanvasGo.transform.localPosition = new Vector3(0f, 0f, vrCurtainDistanceMeters);
            _vrCanvasGo.transform.localRotation = Quaternion.identity;
            _vrCanvasGo.transform.localScale = Vector3.one * 0.002f;
        }

#if UNITY_EDITOR
        public void EditorBindReferences(Camera cam, Material vrOverlayMat = null)
        {
            targetCamera = cam;
            if (vrOverlayMat != null)
                vrBlackoutOverlayMaterial = vrOverlayMat;
        }
#endif
    }
}
