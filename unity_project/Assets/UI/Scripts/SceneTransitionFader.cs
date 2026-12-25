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

        [Header("Fade Timing")]
        [Range(0.05f, 1.0f)] [SerializeField] private float fadeOutSec = 0.22f;
        [Range(0.02f, 0.5f)] [SerializeField] private float holdBlackSec = 0.12f;
        [Range(0.05f, 1.0f)] [SerializeField] private float fadeInSec = 0.28f;
        [SerializeField] private float vrCurtainDistanceMeters = 0.14f;

        private GameObject _pcCanvasGo;
        private Image _pcFadeImage;
        private GameObject _vrCanvasGo;
        private Image _vrFadeImage;
        private Material _vrOverlayMat;

        private Coroutine _activeRoutine;
        private float _currentAlpha;

        public bool IsFading => _activeRoutine != null;
        public float CurrentAlpha => _currentAlpha;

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
            if (!Application.isPlaying || !isActiveAndEnabled)
            {
                onMidBlackSwitch?.Invoke();
                onPostSettleAtBlack?.Invoke();
                return;
            }

            if (_activeRoutine != null)
                StopCoroutine(_activeRoutine);

            _activeRoutine = StartCoroutine(TransitionCoroutine(onMidBlackSwitch, Mathf.Max(0, settleFramesAtBlack), onPostSettleAtBlack));
        }

        private IEnumerator TransitionCoroutine(Action onMidBlackSwitch, int settleFramesAtBlack, Action onPostSettleAtBlack)
        {
            EnsureCurtains();

            // 1. Fade out to pure black (from current alpha so rapid re-clicks never pop)
            float startA = _currentAlpha;
            float durOut = Mathf.Max(0.02f, fadeOutSec * (1f - startA));
            float elapsed = 0f;
            while (elapsed < durOut)
            {
                elapsed += Time.unscaledDeltaTime;
                float u = Mathf.Clamp01(elapsed / durOut);
                SetAlpha(Mathf.Lerp(startA, 1f, u * u * (3f - 2f * u)));
                yield return null;
            }
            SetAlpha(1f);

            // 2. Switch scene / posture / expression behind pure black curtain
            onMidBlackSwitch?.Invoke();

            // 3. Wait a few frames for Animator + Partner rig to spawn & settle cleanly while black
            for (int f = 0; f < settleFramesAtBlack; f++)
                yield return null;

            // Snap camera / XR Origin to the new scene's partner eye pose while still pitch black
            onPostSettleAtBlack?.Invoke();

            // 4. Brief calm hold at black
            float holdElapsed = 0f;
            while (holdElapsed < holdBlackSec)
            {
                holdElapsed += Time.unscaledDeltaTime;
                yield return null;
            }

            // 5. Smooth fade in
            float durIn = Mathf.Max(0.02f, fadeInSec);
            elapsed = 0f;
            while (elapsed < durIn)
            {
                elapsed += Time.unscaledDeltaTime;
                float u = Mathf.Clamp01(elapsed / durIn);
                SetAlpha(1f - u * u * (3f - 2f * u));
                yield return null;
            }

            SetAlpha(0f);
            _activeRoutine = null;
        }

        public void SetAlpha(float alpha)
        {
            _currentAlpha = Mathf.Clamp01(alpha);
            bool visible = _currentAlpha > 0.001f;
            bool vr = XRSettings.isDeviceActive;

            if (_pcCanvasGo != null)
            {
                bool showPc = visible && !vr;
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

                if (_vrCanvasGo.activeSelf != showVr)
                    _vrCanvasGo.SetActive(showVr);
                if (showVr && _vrFadeImage != null)
                    _vrFadeImage.color = new Color(0f, 0f, 0f, _currentAlpha);
            }
        }

        private void EnsureCurtains()
        {
            if (targetCamera == null)
                targetCamera = Camera.main;

            if (_pcCanvasGo == null)
            {
                _pcCanvasGo = new GameObject("PcBlackoutCurtainCanvas", typeof(RectTransform), typeof(Canvas));
                _pcCanvasGo.transform.SetParent(transform, false);
                Canvas c = _pcCanvasGo.GetComponent<Canvas>();
                c.renderMode = RenderMode.ScreenSpaceOverlay;
                c.sortingOrder = 32000;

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
                Canvas c = _vrCanvasGo.GetComponent<Canvas>();
                c.renderMode = RenderMode.WorldSpace;
                c.sortingOrder = 32000;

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
                Shader overlayShader = Shader.Find("VRGame/UI/WorldSpaceOverlayDefault");
                if (overlayShader != null)
                {
                    _vrOverlayMat = new Material(overlayShader)
                    {
                        name = "SceneTransitionFader_VrOverlayMat",
                        renderQueue = 4500 // Strictly over SettingsMenuUI (4000) during blackout transitions
                    };
                    _vrFadeImage.material = _vrOverlayMat;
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
        public void EditorBindReferences(Camera cam)
        {
            targetCamera = cam;
        }
#endif
    }
}
