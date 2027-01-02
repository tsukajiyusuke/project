using System;
using System.Collections.Generic;
using TMPro;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using UnityEngine.XR;

namespace VRGame.UI
{
    /// <summary>
    /// Handles VR (OpenXR Left Thumbstick Click) and Desktop PC (Tab / Escape) menu toggle,
    /// front-centered layout on BOTH VR (World Space on a camera-centered sphere, always-on-top over 3D geometry,
    /// continuously following camera Grab-Move / XR Origin motion) and PC (Front-Centered Screen-Space Overlay
    /// automatically following WASD movement and mouse look, plus World Space camera-front follow if overlay is disabled),
    /// and automatic VR/PC footer hint switching.
    /// Order 12920: runs strictly after PartnerEyeViewpointController [12800], VrLocomotionRigController [12850],
    /// and DesktopOrbitCameraRig [12900] so spherical camera-follow has zero 1-frame lag.
    /// </summary>
    [DefaultExecutionOrder(12920)]
    public class SettingsMenuInputAndPlacement : MonoBehaviour
    {
        public const string OverlayUiShaderName = "VRGame/UI/WorldSpaceOverlayDefault";
        public const string OverlayTmpShaderName = "TextMeshPro/Distance Field Overlay";
        public const int VrOverlayRenderQueue = 4000;

        [Header("Menu Root & Canvas")]
        [SerializeField] private GameObject menuVisualRoot;
        [SerializeField] private Canvas targetCanvas;
        [SerializeField] private CanvasScaler targetCanvasScaler;
        [SerializeField] private RectTransform mainPanelRect;
        [SerializeField] private GameObject topGripBarObject;
        [SerializeField] private RectTransform topTabBarRect;
        [SerializeField] private RectTransform headerDividerRect;
        [SerializeField] private RectTransform contentAreaRect;
        [SerializeField] private bool startOpen = false;

        [Header("VR Spherical Front Placement & Always-On-Top Overlay")]
        [SerializeField] private float vrDistanceMeters = 1.05f;
        [SerializeField] private float vrVerticalOffsetMeters = 0.0f;
        [SerializeField] private float vrCanvasScale = 0.0008f;
        [SerializeField] private bool repositionOnOpenInVr = true;
        [SerializeField] private bool renderAlwaysOnTopInVr = true;
        [SerializeField] private float maxSphereElevationDeg = 75f;
        [SerializeField] private Material vrOverlayGraphicMaterial;
        [SerializeField] private Material[] vrOverlayTmpMaterials = Array.Empty<Material>();

        [Header("PC Front-Centered Screen-Space Overlay Layout (No Grip Bar, Follows WASD & Camera Look)")]
        [SerializeField] private bool useFixedOverlayInPcMode = true;
        [SerializeField] private Vector2 pcReferenceResolution = new Vector2(1920f, 1080f);
        [SerializeField] private float pcPanelScale = 0.92f;
        [SerializeField] private Vector2 pcFrontCenterOffset = Vector2.zero;

        [Header("Footer Hint UI")]
        [SerializeField] private TMP_Text footerBadgeText;
        [SerializeField] private TMP_Text footerHintText;
        [SerializeField] private string vrFooterBadge = "L";
        [SerializeField] private string vrFooterHint = "左スティック押し込みで閉じる";
        [SerializeField] private string pcFooterBadge = "Tab";
        [SerializeField] private string pcFooterHint = "Tab / Esc で閉じる";

        private InputAction _toggleAction;
        private bool _isOpen;
        private bool _lastKnownVrState;
        private bool _layoutApplied;

        // Camera-centered sphere anchor state (VR World Space & non-overlay fallback)
        private bool _hasSphereAnchor;
        private Vector3 _sphereDirWorld = Vector3.forward;
        private Transform _trackedRigTransform;
        private Quaternion _lastTrackedRigRot = Quaternion.identity;
        private bool _hasTrackedRigRot;

        // Runtime always-on-top material caches (never mutates shared FontAsset .asset materials on disk)
        private Material _runtimeGraphicOverlayMat;
        private readonly Dictionary<Material, Material> _runtimeTmpOverlayMats = new Dictionary<Material, Material>();
        private bool _overlayMaterialsApplied;

        public bool StartOpen => startOpen;
        public bool IsOpen => _isOpen;
        public bool IsVrModeActive => XRSettings.isDeviceActive;
        public float VrSphereRadiusMeters => Mathf.Max(0.35f, vrDistanceMeters) * GetTrackedRigScale();
        public float VrCanvasWorldScale => vrCanvasScale * GetTrackedRigScale();
        public Vector3 CurrentSphereDirectionWorld => _sphereDirWorld;
        public bool HasAppliedAlwaysOnTopMaterials => _overlayMaterialsApplied;

        public event Action<bool> OnMenuOpenChanged;

        private void Awake()
        {
            if (targetCanvas == null)
                targetCanvas = GetComponentInChildren<Canvas>(true);
            if (menuVisualRoot == null || menuVisualRoot == gameObject)
                menuVisualRoot = targetCanvas != null ? targetCanvas.gameObject : gameObject;
            if (targetCanvasScaler == null && targetCanvas != null)
                targetCanvasScaler = targetCanvas.GetComponent<CanvasScaler>();

            _toggleAction = new InputAction("ToggleSettingsMenu", InputActionType.Button);
            // OpenXR standard usage tag {Primary2DAxisClick} + Quest Touch control name thumbstickClicked
            _toggleAction.AddBinding("<XRController>{LeftHand}/{Primary2DAxisClick}");
            _toggleAction.AddBinding("<XRController>{LeftHand}/thumbstickClicked");
            _toggleAction.AddBinding("<XRController>{LeftHand}/primary2DAxisClick");
            _toggleAction.AddBinding("<Keyboard>/tab");
            _toggleAction.AddBinding("<Keyboard>/escape");
            _toggleAction.performed += OnTogglePerformed;
        }

        private void OnEnable()
        {
            _toggleAction?.Enable();
            UiLocalizationManager.OnLocalizationReloaded += HandleLocalizationReloaded;
        }

        private void OnDisable()
        {
            _toggleAction?.Disable();
            UiLocalizationManager.OnLocalizationReloaded -= HandleLocalizationReloaded;
        }

        private void HandleLocalizationReloaded()
        {
            UpdateFooterHint(_lastKnownVrState);
        }

        private void OnDestroy()
        {
            if (_toggleAction != null)
            {
                _toggleAction.performed -= OnTogglePerformed;
                _toggleAction.Dispose();
                _toggleAction = null;
            }
            if (_runtimeGraphicOverlayMat != null)
            {
                Destroy(_runtimeGraphicOverlayMat);
                _runtimeGraphicOverlayMat = null;
            }
            foreach (var kv in _runtimeTmpOverlayMats)
            {
                if (kv.Value != null)
                    Destroy(kv.Value);
            }
            _runtimeTmpOverlayMats.Clear();
        }

        private void Start()
        {
            _lastKnownVrState = IsVrModeActive;
            ApplyModeLayout(_lastKnownVrState);
            UpdateFooterHint(_lastKnownVrState);
            if (renderAlwaysOnTopInVr)
                ApplyAlwaysOnTopMaterials();
            SetMenuOpen(startOpen, reposition: startOpen && (_lastKnownVrState || !useFixedOverlayInPcMode) && repositionOnOpenInVr);
        }

        private void Update()
        {
            bool vrActive = IsVrModeActive;
            if (!_layoutApplied || vrActive != _lastKnownVrState)
            {
                _lastKnownVrState = vrActive;
                ApplyModeLayout(vrActive);
                UpdateFooterHint(vrActive);
                BindCanvasEventCamera();
                if (vrActive && _isOpen)
                    RepositionInFrontOfCamera();
            }
        }

        private void LateUpdate()
        {
            if (!_isOpen)
                return;

            bool vrActive = IsVrModeActive;
            // In PC fixed ScreenSpaceOverlay mode, the front-centered overlay already follows WASD & camera rotation natively.
            if (!vrActive && useFixedOverlayInPcMode)
                return;

            Camera cam = Camera.main;
            if (cam == null)
                return;

            if (!vrActive)
            {
                // PC World-Space fallback: stay dead-front in front of camera on WASD + mouse look.
                Vector3 fwd = ClampElevation(cam.transform.forward, maxSphereElevationDeg);
                _sphereDirWorld = fwd;
                _hasSphereAnchor = true;
                ApplySphericalTransformFromCamera(cam);
                return;
            }

            // VR World-Space: stay on the sphere centered at Main Camera and follow Grab-Move / XR Origin translation & rotation.
            ResolveTrackedRig();
            SyncSphericalPoseToCamera(cam, _trackedRigTransform);
        }

        public void ToggleMenu()
        {
            SetMenuOpen(!_isOpen, reposition: !_isOpen && (IsVrModeActive || !useFixedOverlayInPcMode) && repositionOnOpenInVr);
        }

        public void SetMenuOpen(bool open, bool reposition = true)
        {
            bool changed = _isOpen != open;
            _isOpen = open;
            if (menuVisualRoot != null && menuVisualRoot != gameObject)
                menuVisualRoot.SetActive(_isOpen);

            if (_isOpen)
            {
                bool vr = IsVrModeActive;
                ApplyModeLayout(vr);
                BindCanvasEventCamera();
                UpdateFooterHint(vr);
                if (vr && renderAlwaysOnTopInVr && !_overlayMaterialsApplied)
                    ApplyAlwaysOnTopMaterials();
                if ((vr || !useFixedOverlayInPcMode) && reposition)
                    RepositionInFrontOfCamera();
            }

            if (changed)
                OnMenuOpenChanged?.Invoke(_isOpen);
        }

        /// <summary>
        /// Switches cleanly between VR World Space (with draggable TopGripBar, spherical placement & always-on-top overlay)
        /// and PC Front-Centered Screen-Space Overlay (without TopGripBar, centered in front of camera, following WASD & look).
        /// </summary>
        public void ApplyModeLayout(bool vrActive)
        {
            _layoutApplied = true;
            bool pcFixed = !vrActive && useFixedOverlayInPcMode;

            if (topGripBarObject != null)
                topGripBarObject.SetActive(!pcFixed);

            if (topTabBarRect != null)
                topTabBarRect.anchoredPosition = new Vector2(0f, pcFixed ? -26f : -58f);
            if (headerDividerRect != null)
                headerDividerRect.anchoredPosition = new Vector2(0f, pcFixed ? -110f : -142f);
            if (contentAreaRect != null)
                contentAreaRect.offsetMax = new Vector2(-55f, pcFixed ? -126f : -158f);

            if (targetCanvas == null) return;
            RectTransform canvasRt = targetCanvas.GetComponent<RectTransform>();

            if (pcFixed)
            {
                targetCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
                targetCanvas.worldCamera = null;
                targetCanvas.pixelPerfect = false;
                targetCanvas.sortingOrder = 5000;
                if (targetCanvasScaler != null)
                {
                    targetCanvasScaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                    targetCanvasScaler.referenceResolution = pcReferenceResolution;
                    targetCanvasScaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
                    targetCanvasScaler.matchWidthOrHeight = 0.5f;
                }

                if (mainPanelRect != null)
                {
                    // Front-centered directly in front of the PC camera (follows WASD & mouse look automatically)
                    mainPanelRect.anchorMin = new Vector2(0.5f, 0.5f);
                    mainPanelRect.anchorMax = new Vector2(0.5f, 0.5f);
                    mainPanelRect.pivot = new Vector2(0.5f, 0.5f);
                    mainPanelRect.sizeDelta = new Vector2(1120f, 704f);
                    mainPanelRect.anchoredPosition = pcFrontCenterOffset;
                    mainPanelRect.localScale = Vector3.one * pcPanelScale;
                    mainPanelRect.localRotation = Quaternion.identity;
                }
            }
            else
            {
                targetCanvas.renderMode = RenderMode.WorldSpace;
                targetCanvas.sortingOrder = 5000;
                targetCanvas.additionalShaderChannels |= AdditionalCanvasShaderChannels.TexCoord1 | AdditionalCanvasShaderChannels.Normal | AdditionalCanvasShaderChannels.Tangent;
                if (targetCanvasScaler != null)
                {
                    targetCanvasScaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
                    targetCanvasScaler.dynamicPixelsPerUnit = 4f;
                }

                if (canvasRt != null)
                {
                    canvasRt.sizeDelta = new Vector2(1120f, 748f);
                    canvasRt.localScale = Vector3.one * VrCanvasWorldScale;
                    canvasRt.localPosition = Vector3.zero;
                    canvasRt.localRotation = Quaternion.identity;
                }

                if (mainPanelRect != null)
                {
                    mainPanelRect.anchorMin = Vector2.zero;
                    mainPanelRect.anchorMax = Vector2.one;
                    mainPanelRect.pivot = new Vector2(0.5f, 0.5f);
                    mainPanelRect.offsetMin = Vector2.zero;
                    mainPanelRect.offsetMax = Vector2.zero;
                    mainPanelRect.localScale = Vector3.one;
                    mainPanelRect.localRotation = Quaternion.identity;
                }

                if (renderAlwaysOnTopInVr)
                    ApplyAlwaysOnTopMaterials();
            }
        }

        /// <summary>
        /// Places the menu dead-front on the camera-centered sphere of radius vrDistanceMeters.
        /// </summary>
        public void RepositionInFrontOfCamera(Camera camOverride = null, Transform rigOverride = null)
        {
            if (camOverride == null && !IsVrModeActive && useFixedOverlayInPcMode)
                return;

            Camera cam = camOverride != null ? camOverride : Camera.main;
            if (cam == null) return;

            _sphereDirWorld = ClampElevation(cam.transform.forward, maxSphereElevationDeg);
            _hasSphereAnchor = true;

            Transform rig = rigOverride != null ? rigOverride : ResolveTrackedRig();
            if (rig != null)
            {
                _lastTrackedRigRot = rig.rotation;
                _hasTrackedRigRot = true;
            }

            ApplySphericalTransformFromCamera(cam);
        }

        /// <summary>
        /// Updates the menu's direction on the camera-centered sphere (called by SettingsMenuGripHandle during VR Grip drag).
        /// </summary>
        public void SetSphericalDirection(Vector3 dirWorld, Camera camOverride = null)
        {
            _sphereDirWorld = ClampElevation(dirWorld, maxSphereElevationDeg);
            _hasSphereAnchor = true;

            Camera cam = camOverride != null ? camOverride : Camera.main;
            if (cam != null)
                ApplySphericalTransformFromCamera(cam);
        }

        /// <summary>
        /// Keeps the menu locked on the sphere centered at cam.transform.position, following any camera translation
        /// (Grab-Move / HMD motion / recenter) and rotating along with XR Origin rig rotation.
        /// Public for deterministic batch verification.
        /// </summary>
        public void SyncSphericalPoseToCamera(Camera cam, Transform rigRoot)
        {
            if (cam == null) return;

            if (!_hasSphereAnchor)
            {
                RepositionInFrontOfCamera(cam, rigRoot);
                return;
            }

            if (rigRoot != null)
            {
                if (_hasTrackedRigRot)
                {
                    Quaternion curRigRot = rigRoot.rotation;
                    if (Quaternion.Angle(_lastTrackedRigRot, curRigRot) > 1e-4f)
                    {
                        Quaternion deltaRig = curRigRot * Quaternion.Inverse(_lastTrackedRigRot);
                        _sphereDirWorld = ClampElevation(deltaRig * _sphereDirWorld, maxSphereElevationDeg);
                    }
                    _lastTrackedRigRot = curRigRot;
                }
                else
                {
                    _lastTrackedRigRot = rigRoot.rotation;
                    _hasTrackedRigRot = true;
                }
            }

            ApplySphericalTransformFromCamera(cam);
        }

        /// <summary>
        /// Applies ZTest-Always Overlay materials (renderQueue=4000) to every Graphic (Image/RawImage) and TMP_Text
        /// inside SettingsMenuUI so the VR World Space menu strictly renders in front of all 3D scene geometry
        /// while preserving exact Canvas hierarchy draw order across tabs, scroll masks, and confirmation popups.
        /// </summary>
        public int ApplyAlwaysOnTopMaterials()
        {
            Material graphicOverlayMat = ResolveGraphicOverlayMaterial();
            Shader tmpOverlayShader = Shader.Find(OverlayTmpShaderName);

            int updated = 0;
            Graphic[] graphics = GetComponentsInChildren<Graphic>(true);
            for (int i = 0; i < graphics.Length; i++)
            {
                Graphic g = graphics[i];
                if (g == null) continue;

                if (g is TMP_Text tmp)
                {
                    if (tmp.color.a > 0.01f && tmp.color.a < 0.999f)
                    {
                        Color tc = tmp.color;
                        tc.a = 1f;
                        tmp.color = tc;
                    }
                    Material baseMat = tmp.fontSharedMaterial != null
                        ? tmp.fontSharedMaterial
                        : (tmp.font != null ? tmp.font.material : null);
                    if (tmpOverlayShader != null && baseMat != null)
                    {
                        Material overlayTmpMat = GetOrCreateTmpOverlayMaterial(baseMat, tmpOverlayShader);
                        if (overlayTmpMat != null && tmp.fontSharedMaterial != overlayTmpMat)
                        {
                            tmp.fontSharedMaterial = overlayTmpMat;
                            updated++;
                        }
                    }
                    continue;
                }

                if (g is TMP_SubMeshUI subMesh)
                {
                    Material baseSubMat = subMesh.sharedMaterial != null
                        ? subMesh.sharedMaterial
                        : (subMesh.fontAsset != null ? subMesh.fontAsset.material : null);
                    if (tmpOverlayShader != null && baseSubMat != null)
                    {
                        Material overlaySubMat = GetOrCreateTmpOverlayMaterial(baseSubMat, tmpOverlayShader);
                        if (overlaySubMat != null && subMesh.sharedMaterial != overlaySubMat)
                        {
                            subMesh.sharedMaterial = overlaySubMat;
                            updated++;
                        }
                    }
                    continue;
                }

                if (graphicOverlayMat != null && g.material != graphicOverlayMat)
                {
                    g.material = graphicOverlayMat;
                    updated++;
                }
            }

            CanvasGroup[] cgs = GetComponentsInChildren<CanvasGroup>(true);
            for (int i = 0; i < cgs.Length; i++)
            {
                if (cgs[i] != null && cgs[i].alpha < 0.999f)
                    cgs[i].alpha = 1f;
            }

            _overlayMaterialsApplied = graphicOverlayMat != null;
            return updated;
        }

        private void ApplySphericalTransformFromCamera(Camera cam)
        {
            float rigScale = GetTrackedRigScale();
            if (targetCanvas != null && targetCanvas.renderMode == RenderMode.WorldSpace)
            {
                RectTransform canvasRt = targetCanvas.GetComponent<RectTransform>();
                if (canvasRt != null)
                    canvasRt.localScale = Vector3.one * (vrCanvasScale * rigScale);
            }
            Vector3 dir = _sphereDirWorld.sqrMagnitude > 1e-5f ? _sphereDirWorld.normalized : Vector3.forward;
            Vector3 pos = cam.transform.position + dir * VrSphereRadiusMeters + Vector3.up * (vrVerticalOffsetMeters * rigScale);
            Quaternion rot = Quaternion.LookRotation(dir, Vector3.up);
            transform.SetPositionAndRotation(pos, rot);
        }

        private float GetTrackedRigScale()
        {
            Transform rig = ResolveTrackedRig();
            if (rig == null) return 1f;
            float s = rig.lossyScale.x;
            return s > 0.05f ? s : 1f;
        }

        private Material ResolveGraphicOverlayMaterial()
        {
            if (vrOverlayGraphicMaterial != null && vrOverlayGraphicMaterial.shader != null &&
                string.Equals(vrOverlayGraphicMaterial.shader.name, OverlayUiShaderName, StringComparison.Ordinal))
            {
                if (vrOverlayGraphicMaterial.renderQueue == VrOverlayRenderQueue)
                    return vrOverlayGraphicMaterial;

                if (_runtimeGraphicOverlayMat != null)
                    return _runtimeGraphicOverlayMat;

                _runtimeGraphicOverlayMat = new Material(vrOverlayGraphicMaterial)
                {
                    name = vrOverlayGraphicMaterial.name + "_Runtime",
                    hideFlags = HideFlags.DontSave,
                    renderQueue = VrOverlayRenderQueue
                };
                return _runtimeGraphicOverlayMat;
            }

            if (_runtimeGraphicOverlayMat != null)
                return _runtimeGraphicOverlayMat;

            Shader shader = Shader.Find(OverlayUiShaderName);
            if (shader == null)
                return null;

            _runtimeGraphicOverlayMat = new Material(shader)
            {
                name = "SettingsMenu_VrOverlayDefault_Runtime",
                hideFlags = HideFlags.DontSave,
                renderQueue = VrOverlayRenderQueue
            };
            return _runtimeGraphicOverlayMat;
        }

        private Material GetOrCreateTmpOverlayMaterial(Material sourceMat, Shader overlayShader)
        {
            if (sourceMat == null || overlayShader == null)
                return null;

            if (sourceMat.shader == overlayShader && sourceMat.renderQueue == VrOverlayRenderQueue)
                return sourceMat;

            Material templateMat = sourceMat;
            Texture srcAtlas = sourceMat.HasProperty("_MainTex") ? sourceMat.GetTexture("_MainTex") : null;
            if (vrOverlayTmpMaterials != null && srcAtlas != null)
            {
                for (int i = 0; i < vrOverlayTmpMaterials.Length; i++)
                {
                    Material preset = vrOverlayTmpMaterials[i];
                    if (preset != null && preset.shader == overlayShader &&
                        preset.HasProperty("_MainTex") && preset.GetTexture("_MainTex") == srcAtlas)
                    {
                        if (preset.renderQueue == VrOverlayRenderQueue)
                            return preset;
                        templateMat = preset;
                        break;
                    }
                }
            }

            if (_runtimeTmpOverlayMats.TryGetValue(sourceMat, out Material cached) && cached != null)
                return cached;

            var clone = new Material(templateMat)
            {
                name = templateMat.name + "_VrOverlay",
                shader = overlayShader,
                hideFlags = HideFlags.DontSave,
                renderQueue = VrOverlayRenderQueue
            };
            _runtimeTmpOverlayMats[sourceMat] = clone;
            return clone;
        }

        private Transform ResolveTrackedRig()
        {
            if (_trackedRigTransform != null)
                return _trackedRigTransform;
            XROrigin origin = FindFirstObjectByType<XROrigin>(FindObjectsInactive.Include);
            if (origin != null)
                _trackedRigTransform = origin.transform;
            return _trackedRigTransform;
        }

        public static Vector3 ClampElevation(Vector3 dir, float maxElevationDeg)
        {
            if (dir.sqrMagnitude < 1e-5f)
                return Vector3.forward;
            dir.Normalize();

            float maxSinY = Mathf.Sin(Mathf.Clamp(maxElevationDeg, 10f, 85f) * Mathf.Deg2Rad);
            if (Mathf.Abs(dir.y) <= maxSinY)
                return dir;

            Vector3 flat = new Vector3(dir.x, 0f, dir.z);
            if (flat.sqrMagnitude < 1e-5f)
                flat = Vector3.forward;
            flat.Normalize();
            float cosY = Mathf.Sqrt(Mathf.Max(0f, 1f - maxSinY * maxSinY));
            return (flat * cosY + Vector3.up * (Mathf.Sign(dir.y) * maxSinY)).normalized;
        }

        private void OnTogglePerformed(InputAction.CallbackContext ctx)
        {
            ToggleMenu();
        }

        private void BindCanvasEventCamera()
        {
            if (targetCanvas != null && targetCanvas.renderMode == RenderMode.WorldSpace && targetCanvas.worldCamera == null)
                targetCanvas.worldCamera = Camera.main;
        }

        private void UpdateFooterHint(bool vrActive)
        {
            string badge = vrActive
                ? UiLocalizationManager.Get("menu.footer.vr_badge", vrFooterBadge)
                : UiLocalizationManager.Get("menu.footer.pc_badge", pcFooterBadge);
            string hint = vrActive
                ? UiLocalizationManager.Get("menu.footer.vr_hint", vrFooterHint)
                : UiLocalizationManager.Get("menu.footer.pc_hint", pcFooterHint);

            if (footerBadgeText != null)
                UiLocalizationManager.ApplyText(footerBadgeText, badge);
            if (footerHintText != null)
                UiLocalizationManager.ApplyText(footerHintText, hint);
        }

#if UNITY_EDITOR
        public void EditorBindReferences(
            GameObject visualRoot,
            Canvas canvas,
            CanvasScaler scaler,
            RectTransform mainPanel,
            GameObject gripBar,
            RectTransform tabBar,
            RectTransform headerDiv,
            RectTransform contentArea,
            TMP_Text badgeText,
            TMP_Text hintText)
        {
            menuVisualRoot = visualRoot;
            targetCanvas = canvas;
            targetCanvasScaler = scaler;
            mainPanelRect = mainPanel;
            topGripBarObject = gripBar;
            topTabBarRect = tabBar;
            headerDividerRect = headerDiv;
            contentAreaRect = contentArea;
            footerBadgeText = badgeText;
            footerHintText = hintText;
        }

        public void EditorBindOverlayMaterial(Material overlayGraphicMat, Material[] overlayTmpMats = null)
        {
            vrOverlayGraphicMaterial = overlayGraphicMat;
            if (overlayTmpMats != null)
                vrOverlayTmpMaterials = overlayTmpMats;
        }

        public void EditorSetStartOpen(bool value)
        {
            startOpen = value;
        }
#endif
    }
}
