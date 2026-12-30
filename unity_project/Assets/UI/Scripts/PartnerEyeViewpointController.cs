using UnityEngine;
using UnityEngine.XR;
using VRGame.SoftBody;

namespace VRGame.UI
{
    /// <summary>
    /// Positions the initial VR (XR Origin) and PC (DesktopOrbitCameraRig) camera viewpoint
    /// at the active partner model's anatomical eye position looking naturally toward Milltina.
    /// Automatically re-anchors on startup and whenever the active scene changes.
    /// Order 12800: runs after all partner controllers [11400..12450], GPZ [12600], and Face [12700].
    /// </summary>
    [DefaultExecutionOrder(12800)]
    public class PartnerEyeViewpointController : MonoBehaviour
    {
        [Header("Scene References")]
        [SerializeField] private GameObject targetCharacter;
        [SerializeField] private SettingsMenuController settingsMenu;
        [SerializeField] private Transform xrOriginRoot;
        [SerializeField] private Camera mainCamera;
        [SerializeField] private DesktopOrbitCameraRig desktopCameraRig;
        [SerializeField] private VrLocomotionRigController vrLocomotionRig;

        [Header("VR Locomotion Compatibility")]
        [Tooltip("Keep true so official XRI GrabMoveProvider (Left/Right Grip 3D space grab) stays active while disabling gravity/teleport/turn bounce.")]
        [SerializeField] private bool preserveVrGrabMoveLocomotion = true;

        [Header("Partner Eye Offset (Superhero_Male_HeadlessNoShorts_v02 Head Local)")]
        [Tooltip("Eye vertical offset along partner Head.up (meters).")]
        [SerializeField] private float headEyeUpMeters = 0.085f;
        [Tooltip("Eye forward offset along partner Head.forward (meters).")]
        [SerializeField] private float headEyeForwardMeters = 0.095f;
        [Tooltip("Fallback vertical offset along Neck.up if Head bone is absent (meters).")]
        [SerializeField] private float neckEyeUpMeters = 0.145f;
        [Tooltip("Fallback forward offset along Neck.forward if Head bone is absent (meters).")]
        [SerializeField] private float neckEyeForwardMeters = 0.085f;

        [Header("Gaze Framing & Static Lock")]
        [Range(0f, 1f)]
        [SerializeField] private float gazeHeadBlend = 0.35f;
        [Tooltip("Keep FALSE so the camera stays 100% rock-solid static after snapping on scene entry (zero bobbing or wobble across all motions).")]
        [SerializeField] private bool trackLiveEyePositionInPcFirstPerson = false;
        [SerializeField] private bool snapOnSceneChange = true;

        [Header("Supine Partner-Head Initial Viewpoint (PC + VR)")]
        [Tooltip("Upward offset (world +Y) inside the partner's head volume from partner Head bone (meters; +0.08m clears neck top cleanly).")]
        [SerializeField] private float supineHeadUpOffsetMeters = 0.080f;
        [Tooltip("Forward offset along +partnerForwardXZ (-Z) toward partner forehead/eyes (meters; keeps >=10cm skin clearance from partner neck/back!).")]
        [SerializeField] private float supineHeadForwardOffsetMeters = 0.040f;
        [Tooltip("Blend between Milltina Chest (0) and Head (1) for Supine look target so her upper body & face stay framed with clear forward pitch.")]
        [Range(0f, 1f)] [SerializeField] private float supineLookChestToHeadBlend = 0.78f;
        [Tooltip("Maximum initial downward pitch applied to XR Origin in Supine VR so full upper body is framed immediately without neck strain.")]
        [Range(0f, 78f)] [SerializeField] private float supineVrMaxInitialPitchDeg = 72f;

        private SeizaSupinePartnerController _seizaCtrl;
        private ForearmLegGrabPartnerController _forearmCtrl;
        private KneelUprightPartnerController _kneelCtrl;
        private Kneel02PartnerController _kneel02Ctrl;
        private AllFoursUpperBodyPostureController _allFoursCtrl;
        private SupineStraddlePartnerController _supineCtrl;

        private Transform _charHips;
        private Transform _charChest;
        private Transform _charHead;

        private GameObject _lastPartnerInstance;
        private Transform _cachedPartnerHead;
        private Transform _cachedPartnerNeck;
        private bool _pendingSnap = true;
        private int _pendingSettleFrames = 2;

        public Vector3 LastEyeWorldPos { get; private set; }
        public Quaternion LastEyeLookRot { get; private set; } = Quaternion.identity;
        public Vector3 LastPartnerHeadBoneWorldPos => _cachedPartnerHead != null ? _cachedPartnerHead.position : Vector3.zero;
        public bool HasValidPartnerEye { get; private set; }

        private void Awake()
        {
            CacheReferences();
            DisableStationaryXrLocomotionIfPresent();
        }

        /// <summary>
        /// Disables XRI gravity / character-controller / stick-move / teleport / legacy-turn providers on XR Origin
        /// so stationary partner-eye viewing has zero frame-to-frame camera bounce or drift at any speed (including 0 BPM),
        /// while optionally preserving official XRI GrabMoveProvider + LocomotionMediator + XRBodyTransformer for VR space-grabbing.
        /// </summary>
        public void DisableStationaryXrLocomotionIfPresent()
        {
            if (xrOriginRoot == null) return;

            Transform loco = xrOriginRoot.Find("Locomotion");
            if (loco != null)
            {
                if (preserveVrGrabMoveLocomotion)
                {
                    if (!loco.gameObject.activeSelf)
                        loco.gameObject.SetActive(true);
                }
                else if (loco.gameObject.activeSelf)
                {
                    loco.gameObject.SetActive(false);
                }
            }

            var charCtrl = xrOriginRoot.GetComponent<CharacterController>();
            if (charCtrl != null && charCtrl.enabled)
                charCtrl.enabled = false;

            // Disable Teleport Interactor, TunnelingVignette, and unused Locomotion child GameObjects
            // (so Right Stick UP never spawns a teleport ray and TunnelingVignette NEVER blacks out PC/VR Main Camera!)
            Transform[] allTransforms = xrOriginRoot.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < allTransforms.Length; i++)
            {
                Transform t = allTransforms[i];
                if (t == null) continue;
                string n = t.name;
                if (n.IndexOf("Teleport Interactor", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                    string.Equals(n, "TunnelingVignette", System.StringComparison.OrdinalIgnoreCase))
                {
                    if (t.gameObject.activeSelf)
                        t.gameObject.SetActive(false);
                }
            }

            if (preserveVrGrabMoveLocomotion && loco != null)
            {
                for (int i = 0; i < loco.childCount; i++)
                {
                    Transform ch = loco.GetChild(i);
                    if (ch == null) continue;
                    string cn = ch.name;
                    if (string.Equals(cn, "Turn", System.StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(cn, "Move", System.StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(cn, "Grab Move", System.StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(cn, "Teleportation", System.StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(cn, "Climb", System.StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(cn, "Gravity", System.StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(cn, "Jump", System.StringComparison.OrdinalIgnoreCase))
                    {
                        if (ch.gameObject.activeSelf)
                            ch.gameObject.SetActive(false);
                    }
                }
            }

            Behaviour[] behaviours = xrOriginRoot.GetComponentsInChildren<Behaviour>(true);
            for (int i = 0; i < behaviours.Length; i++)
            {
                Behaviour b = behaviours[i];
                if (b == null || !b.enabled) continue;
                string tn = b.GetType().Name;
                bool isGrabCore =
                    tn == "XRBodyTransformer" ||
                    tn == "LocomotionMediator" ||
                    tn == "GrabMoveProvider" ||
                    tn == "TwoHandedGrabMoveProvider";
                if (preserveVrGrabMoveLocomotion && isGrabCore)
                    continue;

                if (tn == "GravityProvider" ||
                    tn == "XRBodyTransformer" ||
                    tn == "LocomotionMediator" ||
                    tn == "DynamicMoveProvider" ||
                    tn == "ContinuousMoveProvider" ||
                    tn == "SnapTurnProvider" ||
                    tn == "ContinuousTurnProvider" ||
                    tn == "JumpProvider" ||
                    tn == "ClimbProvider" ||
                    tn == "TeleportationProvider" ||
                    tn == "CharacterControllerDriver")
                {
                    b.enabled = false;
                }
            }
        }

        private void OnEnable()
        {
            if (settingsMenu != null)
                settingsMenu.OnSceneChanged += HandleSceneChanged;
        }

        private void OnDisable()
        {
            if (settingsMenu != null)
                settingsMenu.OnSceneChanged -= HandleSceneChanged;
        }

        private void LateUpdate()
        {
            if (targetCharacter == null) return;
            if (_seizaCtrl == null && _kneelCtrl == null && _supineCtrl == null)
                CacheReferences();

            if (!TryComputePartnerEyePose(out Vector3 eyePosW, out Quaternion lookRotW, out Vector3 lookTargetW))
                return;

            LastEyeWorldPos = eyePosW;
            LastEyeLookRot = lookRotW;
            HasValidPartnerEye = true;

            if (_pendingSnap)
            {
                if (_pendingSettleFrames > 0)
                {
                    _pendingSettleFrames--;
                    return;
                }

                ApplySnapToPartnerEye(eyePosW, lookRotW, lookTargetW);
                _pendingSnap = false;
            }
            else if (!XRSettings.isDeviceActive && trackLiveEyePositionInPcFirstPerson && desktopCameraRig != null)
            {
                desktopCameraRig.UpdateFirstPersonAnchor(eyePosW, lookRotW);
            }
        }

        public void RequestSnapToPartnerEye(int settleFrames = 2)
        {
            _pendingSnap = true;
            _pendingSettleFrames = Mathf.Max(0, settleFrames);
        }

        /// <summary>
        /// Immediately snaps camera / XR Origin to the active partner's anatomical eye pose if ready
        /// (ideal for calling behind the pure-black scene transition curtain), then locks static.
        /// </summary>
        public bool SnapImmediatelyNow()
        {
            if (targetCharacter == null) return false;
            if (_seizaCtrl == null && _kneelCtrl == null && _supineCtrl == null)
                CacheReferences();

            if (!TryComputePartnerEyePose(out Vector3 eyePosW, out Quaternion lookRotW, out Vector3 lookTargetW))
            {
                RequestSnapToPartnerEye(settleFrames: 1);
                return false;
            }

            LastEyeWorldPos = eyePosW;
            LastEyeLookRot = lookRotW;
            HasValidPartnerEye = true;
            ApplySnapToPartnerEye(eyePosW, lookRotW, lookTargetW);
            _pendingSnap = false;
            return true;
        }

        public bool TryComputePartnerEyePose(out Vector3 eyePosW, out Quaternion lookRotW, out Vector3 lookTargetW)
        {
            eyePosW = Vector3.zero;
            lookRotW = Quaternion.identity;
            lookTargetW = Vector3.zero;

            if (_seizaCtrl == null && _kneelCtrl == null && _supineCtrl == null && targetCharacter != null)
                CacheReferences();

            GameObject partnerGo = ResolveActivePartnerInstance();
            if (partnerGo == null || !partnerGo.activeInHierarchy)
                return false;

            if (partnerGo != _lastPartnerInstance)
            {
                _lastPartnerInstance = partnerGo;
                _cachedPartnerHead = null;
                _cachedPartnerNeck = null;
                Animator pAnim = partnerGo.GetComponentInChildren<Animator>(true);
                if (pAnim != null && pAnim.isHuman)
                {
                    _cachedPartnerHead = pAnim.GetBoneTransform(HumanBodyBones.Head);
                    _cachedPartnerNeck = pAnim.GetBoneTransform(HumanBodyBones.Neck);
                }
            }

            if (_cachedPartnerHead != null)
            {
                eyePosW = _cachedPartnerHead.position
                    + _cachedPartnerHead.up * headEyeUpMeters
                    + _cachedPartnerHead.forward * headEyeForwardMeters;
            }
            else if (_cachedPartnerNeck != null)
            {
                eyePosW = _cachedPartnerNeck.position
                    + _cachedPartnerNeck.up * neckEyeUpMeters
                    + _cachedPartnerNeck.forward * neckEyeForwardMeters;
            }
            else
            {
                return false;
            }

            Vector3 hipsW = _charHips != null ? _charHips.position : (targetCharacter.transform.position + Vector3.up * 0.55f);
            Vector3 chestW = _charChest != null ? _charChest.position : (targetCharacter.transform.position + Vector3.up * 0.75f);
            Vector3 headW = _charHead != null ? _charHead.position : (chestW + Vector3.up * 0.25f);

            // Partner always faces opposite Milltina's root forward (-Z in world space) across all 5 scenes.
            Vector3 partnerForwardXZ = targetCharacter != null ? -targetCharacter.transform.forward : Vector3.back;
            partnerForwardXZ.y = 0f;
            if (partnerForwardXZ.sqrMagnitude < 1e-4f)
                partnerForwardXZ = Vector3.back;
            else
                partnerForwardXZ.Normalize();

            bool isSupineStraddle = _supineCtrl != null && _supineCtrl.SupineStraddleActive;
            if (isSupineStraddle)
            {
                // Position at the partner model's anatomical upper-forehead/eyes (+8.0cm Y, +4.0cm forward -Z from Head bone):
                // strictly inside the partner's head volume (~8.9cm from Head bone) while keeping >= 10cm skin clearance
                // from the partner's headless neck/shoulders (ZERO mesh clipping/embedding!).
                Vector3 partnerHeadAnchor = _cachedPartnerHead != null
                    ? _cachedPartnerHead.position
                    : (_cachedPartnerNeck != null ? _cachedPartnerNeck.position + Vector3.up * 0.07f : eyePosW);
                eyePosW = partnerHeadAnchor
                    + Vector3.up * supineHeadUpOffsetMeters
                    + partnerForwardXZ * supineHeadForwardOffsetMeters;

                Vector3 chestLookW = chestW + Vector3.up * 0.04f;
                Vector3 headLookW = headW + Vector3.up * 0.04f;
                lookTargetW = Vector3.Lerp(chestLookW, headLookW, supineLookChestToHeadBlend);

                // Match initial Supine camera orientation (pitch/yaw) across ALL 3 body variants strictly to Variant 1 (v0):
                // Variant 3 (PlusXL) seats the partner slightly farther back (+4.7cm Z) to clear larger breasts, which
                // would otherwise flatten the initial look-down angle by ~4.4 deg vs Variant 1. Use Variant 1's canonical
                // head anchor offset for computing the gaze direction while keeping eyePosW safely inside the active partner head!
                Vector3 dirEyeAnchorW = eyePosW;
                if (targetCharacter != null && _supineCtrl != null && _supineCtrl.TryGetVariant0HeadWorldPos(out Vector3 v0HeadW))
                {
                    dirEyeAnchorW = v0HeadW
                        + Vector3.up * supineHeadUpOffsetMeters
                        + partnerForwardXZ * supineHeadForwardOffsetMeters;
                }
                Vector3 v0Dir = lookTargetW - dirEyeAnchorW;
                float v0Fwd = Vector3.Dot(v0Dir, partnerForwardXZ);
                if (v0Fwd < 0.04f)
                    v0Dir += partnerForwardXZ * (0.04f - v0Fwd);
                if (v0Dir.sqrMagnitude > 1e-5f)
                {
                    float dist = Mathf.Max(0.25f, (lookTargetW - eyePosW).magnitude);
                    lookTargetW = eyePosW + v0Dir.normalized * dist;
                }
            }
            else
            {
                lookTargetW = Vector3.Lerp(chestW, headW, gazeHeadBlend);
            }

            Vector3 dir = lookTargetW - eyePosW;
            // Ensure a positive forward component along partnerForwardXZ so Yaw NEVER flips 180 deg backwards!
            float fwdComp = Vector3.Dot(dir, partnerForwardXZ);
            float minFwdMeters = isSupineStraddle ? 0.04f : 0.08f;
            if (fwdComp < minFwdMeters)
            {
                dir += partnerForwardXZ * (minFwdMeters - fwdComp);
                lookTargetW = eyePosW + dir;
            }

            if (dir.sqrMagnitude < 1e-5f)
                dir = partnerForwardXZ;
            dir.Normalize();

            // When looking nearly straight down, use partnerForwardXZ (NOT world +Z) as upHint so camera Roll stays ~0 deg!
            Vector3 upHint = Mathf.Abs(Vector3.Dot(dir, Vector3.up)) > 0.96f
                ? (dir.y <= 0f ? partnerForwardXZ : -partnerForwardXZ)
                : Vector3.up;
            lookRotW = Quaternion.LookRotation(dir, upHint);
            return true;
        }

        private void ApplySnapToPartnerEye(Vector3 eyePosW, Quaternion lookRotW, Vector3 lookTargetW)
        {
            if (XRSettings.isDeviceActive)
            {
                ApplyVrOriginSnapToPartnerEye(eyePosW, lookTargetW);
            }
            else if (desktopCameraRig != null)
            {
                desktopCameraRig.SetFirstPersonEyePose(eyePosW, lookRotW, resetLookOffset: true);
            }
            else if (mainCamera != null)
            {
                mainCamera.transform.SetPositionAndRotation(eyePosW, lookRotW);
            }
        }

        /// <summary>
        /// Aligns XR Origin to the active partner's anatomical eye position & level forward yaw (0 deg pitch/roll),
        /// and resets VrLocomotionRigController's internal pitch/yaw state.
        /// Public so VrLocomotionRigController & automated batch tests can invoke the exact same VR snap path.
        /// </summary>
        public bool SnapVrOriginImmediatelyNow()
        {
            if (targetCharacter == null) return false;
            if (_seizaCtrl == null && _kneelCtrl == null && _supineCtrl == null)
                CacheReferences();

            if (!TryComputePartnerEyePose(out Vector3 eyePosW, out Quaternion lookRotW, out Vector3 lookTargetW))
                return false;

            LastEyeWorldPos = eyePosW;
            LastEyeLookRot = lookRotW;
            HasValidPartnerEye = true;
            ApplyVrOriginSnapToPartnerEye(eyePosW, lookTargetW);
            _pendingSnap = false;
            return true;
        }

        private void ApplyVrOriginSnapToPartnerEye(Vector3 eyePosW, Vector3 lookTargetW)
        {
            if (xrOriginRoot == null || mainCamera == null)
                return;

            // Ensure VR perceived world scale (XR Origin IPD scale) is applied BEFORE computing eye offset!
            if (vrLocomotionRig == null)
                vrLocomotionRig = xrOriginRoot.GetComponent<VrLocomotionRigController>();
            if (vrLocomotionRig != null)
                vrLocomotionRig.ApplyVrWorldScale(vrActiveOverride: true);

            // Align XR Origin yaw strictly to the partner's anatomical forward (-Milltina.forward = -Z),
            // preventing 180-deg flips in Supine!
            Vector3 flatDir = targetCharacter != null ? -targetCharacter.transform.forward : (lookTargetW - eyePosW);
            flatDir.y = 0f;
            float targetYaw = xrOriginRoot.eulerAngles.y;
            float camLocalYaw = 0f;
            if (flatDir.sqrMagnitude > 1e-4f)
            {
                targetYaw = Quaternion.LookRotation(flatDir.normalized, Vector3.up).eulerAngles.y;
                // Compute HMD yaw strictly in XR Origin local space so it stays exact even when XR Origin was previously pitched!
                Quaternion relRot = Quaternion.Inverse(xrOriginRoot.rotation) * mainCamera.transform.rotation;
                Vector3 relFwd = relRot * Vector3.forward;
                relFwd.y = 0f;
                camLocalYaw = relFwd.sqrMagnitude > 1e-5f
                    ? Mathf.Atan2(relFwd.x, relFwd.z) * Mathf.Rad2Deg
                    : mainCamera.transform.localEulerAngles.y;
            }

            bool isSupineStraddle = _supineCtrl != null && _supineCtrl.SupineStraddleActive;
            float initialVrPitchDeg = 0f;
            if (isSupineStraddle)
            {
                Vector3 toTarget = lookTargetW - eyePosW;
                float horizDist = Mathf.Sqrt(toTarget.x * toTarget.x + toTarget.z * toTarget.z);
                float lookDownDeg = Mathf.Atan2(-toTarget.y, Mathf.Max(0.01f, horizDist)) * Mathf.Rad2Deg;
                initialVrPitchDeg = Mathf.Clamp(lookDownDeg, 0f, supineVrMaxInitialPitchDeg);
            }

            // Compose zero-roll orientation around the user's live HMD yaw so even at non-zero HMD local yaw,
            // pitching down for Supine keeps Horizon Roll strictly 0.000 deg!
            Quaternion targetRigRot =
                Quaternion.Euler(0f, targetYaw, 0f) *
                Quaternion.Euler(initialVrPitchDeg, 0f, 0f) *
                Quaternion.Euler(0f, -camLocalYaw, 0f);

            xrOriginRoot.rotation = targetRigRot;
            Vector3 camWorldNow = mainCamera.transform.position;
            xrOriginRoot.position += (eyePosW - camWorldNow);

            if (vrLocomotionRig == null)
                vrLocomotionRig = xrOriginRoot.GetComponent<VrLocomotionRigController>();
            if (vrLocomotionRig != null)
                vrLocomotionRig.SetPoseStateExplicit(targetYaw, initialVrPitchDeg, camLocalYaw);

            if (settingsMenu != null)
            {
                var inputPlace = settingsMenu.GetComponent<SettingsMenuInputAndPlacement>();
                if (inputPlace != null && inputPlace.IsOpen && XRSettings.isDeviceActive)
                    inputPlace.RepositionInFrontOfCamera(mainCamera, xrOriginRoot);
            }
        }

        private GameObject ResolveActivePartnerInstance()
        {
            if (_seizaCtrl != null && _seizaCtrl.SeizaPartnerActive && _seizaCtrl.ActivePartnerInstance != null)
                return _seizaCtrl.ActivePartnerInstance;
            if (_forearmCtrl != null && _forearmCtrl.ForearmLegGrabActive && _forearmCtrl.ActivePartnerInstance != null)
                return _forearmCtrl.ActivePartnerInstance;
            if (_kneelCtrl != null && _kneelCtrl.KneelPartnerActive && _kneelCtrl.ActivePartnerInstance != null)
                return _kneelCtrl.ActivePartnerInstance;
            if (_kneel02Ctrl != null && _kneel02Ctrl.Kneel02PartnerActive && _kneel02Ctrl.ActivePartnerInstance != null)
                return _kneel02Ctrl.ActivePartnerInstance;
            if (_allFoursCtrl != null && (_allFoursCtrl.allFoursActive || _allFoursCtrl.HasActiveAllFoursStates) && _allFoursCtrl.ActivePartnerInstance != null)
                return _allFoursCtrl.ActivePartnerInstance;
            if (_supineCtrl != null && _supineCtrl.SupineStraddleActive && _supineCtrl.ActivePartnerInstance != null)
                return _supineCtrl.ActivePartnerInstance;
            return null;
        }

        private void HandleSceneChanged(int sceneIdx, SettingsUiSceneCatalog.SceneEntry entry)
        {
            if (snapOnSceneChange)
                RequestSnapToPartnerEye(settleFrames: 3);
        }

        private void CacheReferences()
        {
            if (targetCharacter == null && settingsMenu != null && settingsMenu.TargetAnimator != null)
                targetCharacter = settingsMenu.TargetAnimator.gameObject;

            if (targetCharacter != null)
            {
                _seizaCtrl = targetCharacter.GetComponent<SeizaSupinePartnerController>();
                _forearmCtrl = targetCharacter.GetComponent<ForearmLegGrabPartnerController>();
                _kneelCtrl = targetCharacter.GetComponent<KneelUprightPartnerController>();
                _kneel02Ctrl = targetCharacter.GetComponent<Kneel02PartnerController>();
                _allFoursCtrl = targetCharacter.GetComponent<AllFoursUpperBodyPostureController>();
                _supineCtrl = targetCharacter.GetComponent<SupineStraddlePartnerController>();

                Animator anim = targetCharacter.GetComponent<Animator>();
                if (anim != null && anim.isHuman)
                {
                    _charHips = anim.GetBoneTransform(HumanBodyBones.Hips);
                    _charChest = anim.GetBoneTransform(HumanBodyBones.Chest);
                    _charHead = anim.GetBoneTransform(HumanBodyBones.Head);
                }
            }

            if (mainCamera == null)
                mainCamera = Camera.main;
            if (desktopCameraRig == null && mainCamera != null)
                desktopCameraRig = mainCamera.GetComponent<DesktopOrbitCameraRig>();
            if (vrLocomotionRig == null && xrOriginRoot != null)
                vrLocomotionRig = xrOriginRoot.GetComponent<VrLocomotionRigController>();
        }

#if UNITY_EDITOR
        public void EditorBindReferences(
            GameObject character,
            SettingsMenuController menu,
            Transform xrOrigin,
            Camera cam,
            DesktopOrbitCameraRig orbitRig,
            VrLocomotionRigController vrLocomotion = null)
        {
            targetCharacter = character;
            settingsMenu = menu;
            xrOriginRoot = xrOrigin;
            mainCamera = cam;
            desktopCameraRig = orbitRig;
            vrLocomotionRig = vrLocomotion != null
                ? vrLocomotion
                : (xrOrigin != null ? xrOrigin.GetComponent<VrLocomotionRigController>() : null);
        }
#endif
    }
}
