using System;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Readers;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.Locomotion;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Movement;
using VRGame.UI;
using VRProject.Playable;

namespace VRGame.Editor.PipelineTools
{
    public static partial class SettingsUiSetupTool
    {
        public const string DefaultXriInputActionsPath =
            "Assets/Samples/XR Interaction Toolkit/3.5.1/Starter Assets/XRI Default Input Actions.inputactions";

        /// <summary>
        /// Configures official Unity XRI 3.5.1 3D space-grab locomotion (Left/Right Grip GrabMoveProvider +
        /// TwoHandedGrabMoveProvider with rotation/scaling disabled and vertical Y enabled), disables unused
        /// VR Template controller tooltip/callout UI, disables gravity / floor bounce / teleport / legacy turn providers,
        /// enforces explicit Floor TrackingOriginMode to prevent OpenXR trackingOriginUpdated startup spam,
        /// wires SettingsMenuGripHandle VR Grip-only controllers, and wires VrLocomotionRigController.
        /// </summary>
        private static VrLocomotionRigController ConfigureAndWireVrLocomotion(
            GameObject xrRootGo,
            Camera mainCam,
            PartnerEyeViewpointController eyeView,
            SettingsMenuController menuCtrl)
        {
            if (xrRootGo == null)
                return null;

            // 1. Ensure XROrigin has an explicit TrackingOriginMode (Floor) so OpenXR Quest Home recenter
            //    fires XRInputSubsystem.trackingOriginUpdated reliably without startup spam.
            XROrigin xrOrigin = xrRootGo.GetComponent<XROrigin>();
            if (xrOrigin != null && xrOrigin.RequestedTrackingOriginMode == XROrigin.TrackingOriginMode.NotSpecified)
            {
                xrOrigin.RequestedTrackingOriginMode = XROrigin.TrackingOriginMode.Floor;
                EditorUtility.SetDirty(xrOrigin);
            }

            // 2. Ensure Locomotion root + official LocomotionMediator + XRBodyTransformer are active.
            Transform locoRoot = xrRootGo.transform.Find("Locomotion");
            if (locoRoot == null)
            {
                var locoGo = new GameObject("Locomotion");
                locoGo.transform.SetParent(xrRootGo.transform, false);
                locoRoot = locoGo.transform;
            }
            locoRoot.gameObject.SetActive(true);

            LocomotionMediator mediator = locoRoot.GetComponentInChildren<LocomotionMediator>(true);
            if (mediator == null)
                mediator = locoRoot.gameObject.AddComponent<LocomotionMediator>();
            mediator.enabled = true;

            XRBodyTransformer bodyTransformer = locoRoot.GetComponentInChildren<XRBodyTransformer>(true);
            if (bodyTransformer == null)
                bodyTransformer = locoRoot.gameObject.AddComponent<XRBodyTransformer>();
            bodyTransformer.enabled = true;
            if (xrOrigin != null && bodyTransformer.xrOrigin == null)
                bodyTransformer.xrOrigin = xrOrigin;

            // 3. Locate Left & Right Controller transforms inside XR_Origin_HybridRig.
            Transform leftCtrl = FindControllerTransform(xrRootGo.transform, isLeft: true);
            Transform rightCtrl = FindControllerTransform(xrRootGo.transform, isLeft: false);

            // 4. Load official XRI Default Input Actions Grab Move references (Left & Right Grip).
            InputActionReference leftGrabRef = FindInputActionReference(DefaultXriInputActionsPath, "XRI Left Locomotion", "Grab Move");
            InputActionReference rightGrabRef = FindInputActionReference(DefaultXriInputActionsPath, "XRI Right Locomotion", "Grab Move");

            // 5. Wire official XRI GrabMoveProvider (Left & Right) + TwoHandedGrabMoveProvider (translation-only, 3D XYZ).
            GrabMoveProvider leftGrab = EnsureGrabMoveProvider(
                locoRoot, "GrabMoveLeft", mediator, leftCtrl, leftGrabRef);
            GrabMoveProvider rightGrab = EnsureGrabMoveProvider(
                locoRoot, "GrabMoveRight", mediator, rightCtrl, rightGrabRef);

            Transform twoHandNode = locoRoot.Find("TwoHandedGrabMove");
            if (twoHandNode == null)
            {
                var go = new GameObject("TwoHandedGrabMove");
                go.transform.SetParent(locoRoot, false);
                twoHandNode = go.transform;
            }
            twoHandNode.gameObject.SetActive(true);
            TwoHandedGrabMoveProvider twoHanded = twoHandNode.GetComponent<TwoHandedGrabMoveProvider>();
            if (twoHanded == null)
                twoHanded = twoHandNode.gameObject.AddComponent<TwoHandedGrabMoveProvider>();
            twoHanded.enabled = true;
            twoHanded.mediator = mediator;
            twoHanded.leftGrabMoveProvider = leftGrab;
            twoHanded.rightGrabMoveProvider = rightGrab;
            twoHanded.enableFreeXMovement = true;
            twoHanded.enableFreeYMovement = true;
            twoHanded.enableFreeZMovement = true;
            twoHanded.useGravity = false;
            twoHanded.enableRotation = false;
            twoHanded.enableScaling = false;
            twoHanded.overrideSharedSettingsOnInit = true;
            EditorUtility.SetDirty(twoHanded);

            // 6. Find left/right UI interactors, configure TrackedDeviceGraphicRaycaster (zero 3D occlusion so
            //    always-on-top VR menu stays 100% clickable through 3D scene geometry), and wire overlay materials.
            MonoBehaviour leftUiInteractor = null;
            if (leftCtrl != null)
            {
                leftUiInteractor = leftCtrl.GetComponentInChildren<NearFarInteractor>(true);
                if (leftUiInteractor == null)
                    leftUiInteractor = leftCtrl.GetComponentInChildren<XRRayInteractor>(true);
            }
            MonoBehaviour rightUiInteractor = null;
            if (rightCtrl != null)
            {
                rightUiInteractor = rightCtrl.GetComponentInChildren<NearFarInteractor>(true);
                if (rightUiInteractor == null)
                    rightUiInteractor = rightCtrl.GetComponentInChildren<XRRayInteractor>(true);
            }

            SettingsMenuInputAndPlacement menuInput = menuCtrl != null
                ? menuCtrl.GetComponent<SettingsMenuInputAndPlacement>()
                : null;
            if (menuCtrl != null)
            {
                var trackedRaycaster = menuCtrl.GetComponentInChildren<UnityEngine.XR.Interaction.Toolkit.UI.TrackedDeviceGraphicRaycaster>(true);
                if (trackedRaycaster != null)
                {
                    trackedRaycaster.checkFor3DOcclusion = false;
                    trackedRaycaster.checkFor2DOcclusion = false;
                    EditorUtility.SetDirty(trackedRaycaster);
                }
            }
            if (menuInput != null)
            {
                Material overlayMat = EnsureVrMenuOverlayMaterialAsset();
                Material[] tmpOverlayMats = EnsureVrTmpOverlayMaterialAssets(menuCtrl);
                menuInput.EditorBindOverlayMaterial(overlayMat, tmpOverlayMats);
                // Ensure vertical offset is 0 so menu sits dead-front on the camera-centered sphere
                var menuInputSo = new SerializedObject(menuInput);
                var vertProp = menuInputSo.FindProperty("vrVerticalOffsetMeters");
                if (vertProp != null) vertProp.floatValue = 0f;
                var pcOffProp = menuInputSo.FindProperty("pcFrontCenterOffset");
                if (pcOffProp != null) pcOffProp.vector2Value = Vector2.zero;
                menuInputSo.ApplyModifiedPropertiesWithoutUndo();
                menuInput.ApplyAlwaysOnTopMaterials();
                EditorUtility.SetDirty(menuInput);
            }
            if (menuCtrl != null)
            {
                SettingsMenuGripHandle gripHandle = menuCtrl.GetComponentInChildren<SettingsMenuGripHandle>(true);
                if (gripHandle != null)
                {
                    gripHandle.EditorBindVrControllers(leftCtrl, rightCtrl, null, null);
                    EditorUtility.SetDirty(gripHandle);
                }
            }

            // 7. Wire VrLocomotionRigController onto XR_Origin_HybridRig, suppress default truncated XRI visuals,
            //    bind always-on-top pointer overlay material, and disable unused VR Template controller UI.
            Material pointerOverlayMat = EnsureVrPointerOverlayMaterialAsset();
            VrLocomotionRigController vrLoco = xrRootGo.GetComponent<VrLocomotionRigController>();
            if (vrLoco == null)
                vrLoco = xrRootGo.AddComponent<VrLocomotionRigController>();
            vrLoco.EditorBindReferences(
                xrOrigin,
                xrRootGo.transform,
                mainCam,
                eyeView,
                menuCtrl,
                menuInput,
                leftGrab,
                rightGrab,
                twoHanded,
                leftCtrl,
                rightCtrl,
                leftUiInteractor,
                rightUiInteractor,
                pointerOverlayMat);
            vrLoco.DisableUnusedControllerUi();
            vrLoco.SuppressDefaultXriPointerVisuals();
            EditorUtility.SetDirty(vrLoco);

            return vrLoco;
        }

        private const string VrMenuOverlayMaterialPath = "Assets/UI/Materials/SettingsMenu_VrOverlayDefault.mat";
        private const string VrPointerOverlayMaterialPath = "Assets/UI/Materials/VrMenuPointer_Overlay.mat";

        private static Material EnsureVrPointerOverlayMaterialAsset()
        {
            Shader pointerShader = Shader.Find(VrLocomotionRigController.PointerOverlayShaderName);
            if (pointerShader == null)
                return null;

            EnsureAssetFolder("Assets/UI/Materials");
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(VrPointerOverlayMaterialPath);
            if (mat == null)
            {
                mat = new Material(pointerShader)
                {
                    name = "VrMenuPointer_Overlay",
                    renderQueue = VrLocomotionRigController.PointerBeamRenderQueue
                };
                mat.SetColor("_Color", Color.white);
                AssetDatabase.CreateAsset(mat, VrPointerOverlayMaterialPath);
            }
            else
            {
                if (mat.shader != pointerShader)
                    mat.shader = pointerShader;
                mat.renderQueue = VrLocomotionRigController.PointerBeamRenderQueue;
                EditorUtility.SetDirty(mat);
            }
            return mat;
        }

        private static Material EnsureVrMenuOverlayMaterialAsset()
        {
            Shader overlayShader = Shader.Find(SettingsMenuInputAndPlacement.OverlayUiShaderName);
            if (overlayShader == null)
                return null;

            EnsureAssetFolder("Assets/UI/Materials");
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(VrMenuOverlayMaterialPath);
            if (mat == null)
            {
                mat = new Material(overlayShader)
                {
                    name = "SettingsMenu_VrOverlayDefault",
                    renderQueue = SettingsMenuInputAndPlacement.VrOverlayRenderQueue
                };
                AssetDatabase.CreateAsset(mat, VrMenuOverlayMaterialPath);
            }
            else
            {
                if (mat.shader != overlayShader)
                    mat.shader = overlayShader;
                mat.renderQueue = SettingsMenuInputAndPlacement.VrOverlayRenderQueue;
                EditorUtility.SetDirty(mat);
            }
            return mat;
        }

        private static Material[] EnsureVrTmpOverlayMaterialAssets(SettingsMenuController menuCtrl)
        {
            var result = new System.Collections.Generic.List<Material>();
            if (menuCtrl == null)
                return result.ToArray();

            Shader tmpOverlayShader = Shader.Find(SettingsMenuInputAndPlacement.OverlayTmpShaderName);
            if (tmpOverlayShader == null)
                return result.ToArray();

            EnsureAssetFolder("Assets/UI/Materials");
            var seenAtlases = new System.Collections.Generic.HashSet<Texture>();
            var tmps = menuCtrl.GetComponentsInChildren<TMPro.TMP_Text>(true);
            for (int i = 0; i < tmps.Length; i++)
            {
                var t = tmps[i];
                if (t == null || t.font == null || t.font.material == null) continue;
                Material srcMat = t.font.material;
                Texture atlas = srcMat.HasProperty("_MainTex") ? srcMat.GetTexture("_MainTex") : null;
                if (atlas == null || !seenAtlases.Add(atlas)) continue;

                string safeName = t.font.name.Replace(" ", "_") + "_VrOverlay";
                string assetPath = $"Assets/UI/Materials/{safeName}.mat";
                Material mat = AssetDatabase.LoadAssetAtPath<Material>(assetPath);
                if (mat == null)
                {
                    mat = new Material(srcMat)
                    {
                        name = safeName,
                        shader = tmpOverlayShader,
                        renderQueue = SettingsMenuInputAndPlacement.VrOverlayRenderQueue
                    };
                    AssetDatabase.CreateAsset(mat, assetPath);
                }
                else
                {
                    mat.CopyPropertiesFromMaterial(srcMat);
                    mat.shader = tmpOverlayShader;
                    mat.renderQueue = SettingsMenuInputAndPlacement.VrOverlayRenderQueue;
                    EditorUtility.SetDirty(mat);
                }
                result.Add(mat);
            }
            return result.ToArray();
        }

        private static GrabMoveProvider EnsureGrabMoveProvider(
            Transform locoRoot,
            string childName,
            LocomotionMediator mediator,
            Transform controllerTransform,
            InputActionReference grabActionRef)
        {
            Transform child = locoRoot.Find(childName);
            if (child == null)
            {
                var go = new GameObject(childName);
                go.transform.SetParent(locoRoot, false);
                child = go.transform;
            }
            child.gameObject.SetActive(true);

            GrabMoveProvider provider = child.GetComponent<GrabMoveProvider>();
            if (provider == null)
                provider = child.gameObject.AddComponent<GrabMoveProvider>();

            provider.enabled = true;
            provider.mediator = mediator;
            provider.controllerTransform = controllerTransform;
            provider.canMove = true;
            provider.moveFactor = 1.0f;
            provider.enableFreeXMovement = true;
            provider.enableFreeYMovement = true;
            provider.enableFreeZMovement = true;
            provider.useGravity = false;

            if (provider.grabMoveInput == null)
                provider.grabMoveInput = new XRInputButtonReader("Grab Move");
            if (grabActionRef != null)
            {
                provider.grabMoveInput.inputSourceMode = XRInputButtonReader.InputSourceMode.InputActionReference;
                provider.grabMoveInput.inputActionReferencePerformed = grabActionRef;
                provider.grabMoveInput.inputActionReferenceValue = grabActionRef;
            }

            EditorUtility.SetDirty(provider);
            return provider;
        }

        private static Transform FindControllerTransform(Transform xrRoot, bool isLeft)
        {
            string exactName = isLeft ? "Left Controller" : "Right Controller";
            string altToken = isLeft ? "LeftHand" : "RightHand";
            string shortToken = isLeft ? "Left" : "Right";

            Transform[] all = xrRoot.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < all.Length; i++)
            {
                if (string.Equals(all[i].name, exactName, StringComparison.OrdinalIgnoreCase))
                    return all[i];
            }
            for (int i = 0; i < all.Length; i++)
            {
                string n = all[i].name;
                if (n.IndexOf(altToken, StringComparison.OrdinalIgnoreCase) >= 0 &&
                    n.IndexOf("Controller", StringComparison.OrdinalIgnoreCase) >= 0)
                    return all[i];
            }
            for (int i = 0; i < all.Length; i++)
            {
                string n = all[i].name;
                if (n.IndexOf(shortToken, StringComparison.OrdinalIgnoreCase) >= 0 &&
                    n.IndexOf("Controller", StringComparison.OrdinalIgnoreCase) >= 0)
                    return all[i];
            }
            return null;
        }

        private static InputActionReference FindInputActionReference(
            string assetPath, string actionMapName, string actionName)
        {
            UnityEngine.Object[] subAssets = AssetDatabase.LoadAllAssetsAtPath(assetPath);
            if (subAssets == null)
                return null;

            for (int i = 0; i < subAssets.Length; i++)
            {
                if (subAssets[i] is InputActionReference iar && iar.action != null)
                {
                    if (string.Equals(iar.action.actionMap?.name, actionMapName, StringComparison.Ordinal) &&
                        string.Equals(iar.action.name, actionName, StringComparison.Ordinal))
                    {
                        return iar;
                    }
                }
            }
            return null;
        }

        /// <summary>
        /// Quantitatively verifies:
        /// 1) Unused VR Template controller UI canvases/callouts disabled
        /// 2) Official XRI 3D Grab-Move wiring & disabled gravity/teleport/legacy-turn safety
        /// 3) Menu-open locks (no VR Grab-Move, no right-stick turn, no left-stick speed, no VR trigger climax)
        /// 4) Menu VR Grip-drag motion
        /// 5) Menu-closed smooth 2-axis Right-Stick Yaw+Pitch (0.00 deg roll & 0.00 mm pivot drift even at +90 deg HMD yaw)
        /// 6) Menu-closed Left-Stick Up/Down BPM speed increase/decrease
        /// 7) AutoTransition-OFF X/Y circular wrap-around motion cycling (and AutoTransition-ON block)
        /// 8) OpenXR Quest Home-button long-press recenter reset back to partner eye pose
        /// </summary>
        private static bool VerifyVrLocomotionAndRecenterInScene(
            PartnerEyeViewpointController eyeView,
            Camera mainCam,
            SettingsMenuController menuCtrl,
            SettingsMenuInputAndPlacement inputPlace,
            SettingsMenuGripHandle gripHandle)
        {
            VrLocomotionRigController vrLoco =
                UnityEngine.Object.FindFirstObjectByType<VrLocomotionRigController>(FindObjectsInactive.Include);
            XROrigin xrOrigin =
                UnityEngine.Object.FindFirstObjectByType<XROrigin>(FindObjectsInactive.Include);
            PlayableVoiceAndCountdownController voiceCtrl =
                UnityEngine.Object.FindFirstObjectByType<PlayableVoiceAndCountdownController>(FindObjectsInactive.Include);

            if (vrLoco == null || xrOrigin == null || mainCam == null || eyeView == null || menuCtrl == null || inputPlace == null)
            {
                Debug.Log($"VR_LOCOMOTION_DIAG: ok=False missingRefs(vrLoco={vrLoco != null},xrOrigin={xrOrigin != null},cam={mainCam != null},eyeView={eyeView != null},menu={menuCtrl != null},input={inputPlace != null})");
                return false;
            }

            Transform xrRoot = xrOrigin.transform;
            bool originModeExplicit = xrOrigin.RequestedTrackingOriginMode != XROrigin.TrackingOriginMode.NotSpecified;

            // 0. Verify unused controller UI canvases and Callout/HandMenu components under XR Origin are all disabled.
            int activeCtrlCanvases = 0;
            Canvas[] rigCanvases = xrRoot.GetComponentsInChildren<Canvas>(true);
            for (int i = 0; i < rigCanvases.Length; i++)
            {
                if (rigCanvases[i] != null && rigCanvases[i].gameObject.activeInHierarchy && rigCanvases[i].enabled)
                    activeCtrlCanvases++;
            }
            int activeCtrlCallouts = 0;
            Behaviour[] allBehaviours = xrRoot.GetComponentsInChildren<Behaviour>(true);
            for (int i = 0; i < allBehaviours.Length; i++)
            {
                Behaviour b = allBehaviours[i];
                if (b == null || !b.enabled || !b.gameObject.activeInHierarchy) continue;
                string tn = b.GetType().Name;
                if (tn == "Callout" || tn == "CalloutGazeController" || tn == "HandMenu")
                    activeCtrlCallouts++;
            }
            bool controllerUiHiddenOk = activeCtrlCanvases == 0 && activeCtrlCallouts == 0;
            var ctrlChildSummary = new System.Text.StringBuilder();
            for (int c = 0; c < 2; c++)
            {
                Transform ctrl = c == 0 ? vrLoco.LeftControllerTransform : vrLoco.RightControllerTransform;
                if (ctrl == null) continue;
                ctrlChildSummary.Append(c == 0 ? "L=[" : " R=[");
                for (int k = 0; k < ctrl.childCount; k++)
                {
                    Transform ch = ctrl.GetChild(k);
                    if (k > 0) ctrlChildSummary.Append(',');
                    ctrlChildSummary.Append(ch.name).Append(':').Append(ch.gameObject.activeSelf ? "on" : "off");
                }
                ctrlChildSummary.Append(']');
            }
            Debug.Log($"VR_CTRL_UI_AUDIT: canvases={rigCanvases.Length}(active={activeCtrlCanvases}) activeCallouts={activeCtrlCallouts} {ctrlChildSummary}");

            // Save original menu & rig state so verification leaves scene pristine.
            bool origMenuOpen = inputPlace.IsOpen;
            int origSceneIdx = menuCtrl.ActiveSceneIndex;
            int origMotionIdx = menuCtrl.ActiveMotionSlotIndex;
            float origBpm = menuCtrl.CurrentBpm;
            Vector3 origRigPos = xrRoot.position;
            Quaternion origRigRot = xrRoot.rotation;
            Vector3 origCamLocalPos = mainCam.transform.localPosition;
            Quaternion origCamLocalRot = mainCam.transform.localRotation;
            Vector3 origMenuPos = menuCtrl.transform.position;
            Quaternion origMenuRot = menuCtrl.transform.rotation;

            // Ensure menu is CLOSED when inspecting active GrabMoveProviders!
            inputPlace.SetMenuOpen(false, reposition: false);
            vrLoco.SyncLocomotionLockForMenuState();

            // 1. Verify official XRI GrabMoveProvider (Left & Right) + TwoHandedGrabMoveProvider + Mediator + BodyTransformer.
            LocomotionMediator mediator = xrRoot.GetComponentInChildren<LocomotionMediator>(true);
            XRBodyTransformer transformer = xrRoot.GetComponentInChildren<XRBodyTransformer>(true);
            GrabMoveProvider leftGrab = vrLoco.LeftGrabMoveProvider;
            GrabMoveProvider rightGrab = vrLoco.RightGrabMoveProvider;
            TwoHandedGrabMoveProvider twoHanded = vrLoco.TwoHandedGrabMoveProvider;

            bool grabLeftOk =
                leftGrab != null && leftGrab.isActiveAndEnabled &&
                leftGrab.controllerTransform != null &&
                leftGrab.mediator == mediator &&
                leftGrab.canMove &&
                leftGrab.enableFreeXMovement && leftGrab.enableFreeYMovement && leftGrab.enableFreeZMovement &&
                !leftGrab.useGravity &&
                leftGrab.grabMoveInput != null &&
                leftGrab.grabMoveInput.inputActionReferencePerformed != null &&
                leftGrab.grabMoveInput.inputActionReferencePerformed.action != null &&
                string.Equals(leftGrab.grabMoveInput.inputActionReferencePerformed.action.name, "Grab Move", StringComparison.Ordinal);

            bool grabRightOk =
                rightGrab != null && rightGrab.isActiveAndEnabled &&
                rightGrab.controllerTransform != null &&
                rightGrab.mediator == mediator &&
                rightGrab.canMove &&
                rightGrab.enableFreeXMovement && rightGrab.enableFreeYMovement && rightGrab.enableFreeZMovement &&
                !rightGrab.useGravity &&
                rightGrab.grabMoveInput != null &&
                rightGrab.grabMoveInput.inputActionReferencePerformed != null &&
                rightGrab.grabMoveInput.inputActionReferencePerformed.action != null &&
                string.Equals(rightGrab.grabMoveInput.inputActionReferencePerformed.action.name, "Grab Move", StringComparison.Ordinal);

            bool twoHandedOk =
                twoHanded != null && twoHanded.isActiveAndEnabled &&
                twoHanded.mediator == mediator &&
                twoHanded.leftGrabMoveProvider == leftGrab &&
                twoHanded.rightGrabMoveProvider == rightGrab &&
                twoHanded.enableFreeXMovement && twoHanded.enableFreeYMovement && twoHanded.enableFreeZMovement &&
                !twoHanded.useGravity &&
                !twoHanded.enableRotation &&
                !twoHanded.enableScaling;

            bool coreLocoOk =
                mediator != null && mediator.isActiveAndEnabled &&
                transformer != null && transformer.isActiveAndEnabled &&
                grabLeftOk && grabRightOk && twoHandedOk;

            // 2. Verify gravity / character-controller / teleport / legacy-turn providers are strictly disabled.
            var charCtrl = xrRoot.GetComponent<CharacterController>();
            bool charCtrlOff = charCtrl == null || !charCtrl.enabled;
            bool bannedEnabled = false;
            string bannedName = "none";
            for (int i = 0; i < allBehaviours.Length; i++)
            {
                Behaviour b = allBehaviours[i];
                if (b == null || !b.enabled) continue;
                string tn = b.GetType().Name;
                if (tn == "GravityProvider" ||
                    tn == "DynamicMoveProvider" ||
                    tn == "ContinuousMoveProvider" ||
                    tn == "SnapTurnProvider" ||
                    tn == "ContinuousTurnProvider" ||
                    tn == "JumpProvider" ||
                    tn == "ClimbProvider" ||
                    tn == "TeleportationProvider" ||
                    tn == "CharacterControllerDriver")
                {
                    bannedEnabled = true;
                    bannedName = tn;
                    break;
                }
            }
            bool teleportInteractorOff = true;
            Transform[] allXforms = xrRoot.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < allXforms.Length; i++)
            {
                if (allXforms[i].name.IndexOf("Teleport Interactor", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    allXforms[i].gameObject.activeSelf)
                {
                    teleportInteractorOff = false;
                    break;
                }
            }
            bool stationarySafeOk = charCtrlOff && !bannedEnabled && teleportInteractorOff;

            float maxPivotDriftMm = 0f;
            float maxRollDeg = 0f;
            bool pitchUpOk = false;
            bool pitchDownOk = false;
            bool pitchClampOk = false;
            bool yawTurnOk = false;
            bool recenterOk = false;
            float recenterPosErrMm = 999f;
            float recenterPitchErrDeg = 999f;
            float recenterRollErrDeg = 999f;

            bool menuOpenLockOk = false;
            bool menuGripDragOk = false;
            bool menuSphereAndOverlayOk = false;
            bool vrPointerOk = false;
            bool supineFramingOk = false;
            bool leftStickSpeedOk = false;
            bool xyCycleWrapOk = false;
            bool abSceneWrapOk = false;
            float sphereRadErrMm = 999f;
            float sphereFollowErrMm = 999f;
            string overlayDetail = "-";
            string pointerDetail = "-";
            float supinePcMaxAbsNdc = 999f;
            float supineVrMaxAbsNdc = 999f;
            float supineHeadDistCm = 999f;

            try
            {
                // 3. Test Menu-Open strict lock (no GrabMove, no Right-Stick turn, no Left-Stick speed, no VR trigger climax)
                //    AND Menu VR Grip-drag movement.
                inputPlace.SetMenuOpen(true, reposition: false);
                vrLoco.SyncLocomotionLockForMenuState();

                bool grabDisabledWhenOpen =
                    !leftGrab.enabled && !leftGrab.canMove &&
                    !rightGrab.enabled && !rightGrab.canMove &&
                    !twoHanded.enabled;
                bool rightStickBlockedWhenOpen = !vrLoco.ApplyRightStickRotationStep(new Vector2(1f, 1f), 0.1f);
                bool leftStickBlockedWhenOpen = !vrLoco.ApplyLeftStickSpeedStep(new Vector2(0f, 1f), 0.5f);
                bool vrTriggerBlockedWhenOpen = voiceCtrl == null || !voiceCtrl.HandleVrTriggerInput(virtualPlayback: true);
                menuOpenLockOk = grabDisabledWhenOpen && rightStickBlockedWhenOpen && leftStickBlockedWhenOpen && vrTriggerBlockedWhenOpen;

                // Test VR Grip-drag moving the SettingsMenuUI along the camera-centered sphere + Always-On-Top overlay + Grab-Move follow!
                if (gripHandle != null)
                {
                    inputPlace.ApplyModeLayout(vrActive: true);
                    inputPlace.RepositionInFrontOfCamera(mainCam, xrRoot);
                    float expectedR = inputPlace.VrSphereRadiusMeters;

                    // Verify Always-On-Top overlay materials (ZTest Always / Queue=4000) on all Images, TMP_Texts & TMP_SubMeshUIs
                    int imgTotal = 0, imgOverlay = 0, tmpTotal = 0, tmpOverlay = 0, subTotal = 0, subOverlay = 0;
                    var allGraphics = menuCtrl.GetComponentsInChildren<UnityEngine.UI.Graphic>(true);
                    for (int gi = 0; gi < allGraphics.Length; gi++)
                    {
                        var g = allGraphics[gi];
                        if (g == null) continue;
                        if (g is TMPro.TMP_Text t)
                        {
                            tmpTotal++;
                            if (t.fontSharedMaterial != null && t.fontSharedMaterial.shader != null &&
                                string.Equals(t.fontSharedMaterial.shader.name, SettingsMenuInputAndPlacement.OverlayTmpShaderName, StringComparison.Ordinal) &&
                                t.fontSharedMaterial.renderQueue == SettingsMenuInputAndPlacement.VrOverlayRenderQueue)
                                tmpOverlay++;
                        }
                        else if (g is TMPro.TMP_SubMeshUI sub)
                        {
                            subTotal++;
                            if (sub.sharedMaterial != null && sub.sharedMaterial.shader != null &&
                                string.Equals(sub.sharedMaterial.shader.name, SettingsMenuInputAndPlacement.OverlayTmpShaderName, StringComparison.Ordinal) &&
                                sub.sharedMaterial.renderQueue == SettingsMenuInputAndPlacement.VrOverlayRenderQueue)
                                subOverlay++;
                        }
                        else
                        {
                            imgTotal++;
                            if (g.material != null && g.material.shader != null &&
                                string.Equals(g.material.shader.name, SettingsMenuInputAndPlacement.OverlayUiShaderName, StringComparison.Ordinal) &&
                                g.material.renderQueue == SettingsMenuInputAndPlacement.VrOverlayRenderQueue)
                                imgOverlay++;
                        }
                    }
                    bool overlayMatsOk = imgTotal > 0 && imgOverlay == imgTotal && tmpTotal > 0 && tmpOverlay == tmpTotal && subOverlay == subTotal;

                    // Verify initial front-on-sphere radius & orientation
                    Vector3 camP = mainCam.transform.position;
                    float initRadErrMm = Mathf.Abs(Vector3.Distance(menuCtrl.transform.position, camP) - expectedR) * 1000f;
                    float frontDot = Vector3.Dot((menuCtrl.transform.position - camP).normalized, mainCam.transform.forward);

                    // Verify VR Grip drag glides smoothly along the sphere around the camera
                    Vector3 menuStart = menuCtrl.transform.position;
                    Ray hitRay = new Ray(camP + Vector3.down * 0.15f, (menuStart - (camP + Vector3.down * 0.15f)).normalized);
                    bool began = gripHandle.TryBeginVrGripDragFromRay(hitRay, mainCam, isLeftHand: false);
                    Vector3 shiftedDir = Quaternion.AngleAxis(28f, Vector3.up) * hitRay.direction;
                    Ray movedRay = new Ray(hitRay.origin, shiftedDir.normalized);
                    for (int f = 0; f < 30; f++)
                        gripHandle.StepVrGripDragFromRay(movedRay, 1f / 60f);
                    float movedDist = Vector3.Distance(menuCtrl.transform.position, menuStart);
                    float dragRadErrMm = Mathf.Abs(Vector3.Distance(menuCtrl.transform.position, camP) - expectedR) * 1000f;
                    gripHandle.EndVrGripDrag();
                    menuGripDragOk = began && movedDist > 0.25f && dragRadErrMm <= 1.0f && !gripHandle.IsVrGripDragging;

                    // Verify camera Grab-Move translation follow (menu moves identically with XR Origin / Camera on the sphere!)
                    Vector3 menuBeforeGrab = menuCtrl.transform.position;
                    Vector3 grabDelta = new Vector3(0.55f, 0.32f, -0.40f);
                    xrRoot.position += grabDelta;
                    inputPlace.SyncSphericalPoseToCamera(mainCam, xrRoot);
                    sphereFollowErrMm = Vector3.Distance(menuCtrl.transform.position, menuBeforeGrab + grabDelta) * 1000f;
                    sphereRadErrMm = Mathf.Max(initRadErrMm, dragRadErrMm, Mathf.Abs(Vector3.Distance(menuCtrl.transform.position, mainCam.transform.position) - expectedR) * 1000f);
                    xrRoot.position -= grabDelta;
                    inputPlace.SyncSphericalPoseToCamera(mainCam, xrRoot);

                    menuSphereAndOverlayOk = overlayMatsOk && frontDot > 0.95f && sphereRadErrMm <= 1.5f && sphereFollowErrMm <= 0.5f;
                    overlayDetail = $"img:{imgOverlay}/{imgTotal},tmp:{tmpOverlay}/{tmpTotal},sub:{subOverlay}/{subTotal},dot:{frontDot:F2}";

                    // Verify VR Pointer visibility & always-on-top beam/reticle:
                    // - Menu OPEN: beam reaches exact menu hit point (not truncated), reticle visible, shader=VrPointerOverlay (Queue=4002)
                    // - Menu CLOSED: pointers completely hidden!
                    Transform rCtrl = vrLoco.RightControllerTransform;
                    Vector3 origRCtrlPos = rCtrl != null ? rCtrl.position : Vector3.zero;
                    Quaternion origRCtrlRot = rCtrl != null ? rCtrl.rotation : Quaternion.identity;
                    try
                    {
                        inputPlace.RepositionInFrontOfCamera(mainCam, xrRoot);
                        if (rCtrl != null)
                        {
                            rCtrl.position = mainCam.transform.position + Vector3.down * 0.15f;
                            rCtrl.rotation = Quaternion.LookRotation((menuCtrl.transform.position - rCtrl.position).normalized, Vector3.up);
                        }
                        vrLoco.UpdateMenuPointers(vrActive: true);
                        bool openVisible = vrLoco.IsAnyMenuPointerVisible;
                        bool reticleHit = vrLoco.IsRightReticleVisible;
                        float beamLen = vrLoco.RightPointerLengthMeters;
                        float expectedHitDist = rCtrl != null ? Vector3.Distance(rCtrl.position, menuCtrl.transform.position) : 1.0f;
                        bool shaderOverlayOk =
                            string.Equals(vrLoco.ActivePointerShaderName, VrLocomotionRigController.PointerOverlayShaderName, StringComparison.Ordinal) &&
                            vrLoco.ActivePointerRenderQueue >= VrLocomotionRigController.PointerBeamRenderQueue;

                        // Close menu -> pointers MUST be completely hidden
                        inputPlace.SetMenuOpen(false, reposition: false);
                        vrLoco.UpdateMenuPointers(vrActive: true);
                        bool closedHidden = !vrLoco.IsAnyMenuPointerVisible;

                        vrPointerOk =
                            openVisible &&
                            reticleHit &&
                            shaderOverlayOk &&
                            Mathf.Abs(beamLen - expectedHitDist) <= 0.08f &&
                            closedHidden;
                        pointerDetail = $"open:{openVisible},ret:{reticleHit},len:{beamLen:F2}/{expectedHitDist:F2}m,q:{vrLoco.ActivePointerRenderQueue},closedOff:{closedHidden}";
                    }
                    finally
                    {
                        if (rCtrl != null)
                            rCtrl.SetPositionAndRotation(origRCtrlPos, origRCtrlRot);
                        inputPlace.SetMenuOpen(true, reposition: false);
                        vrLoco.UpdateMenuPointers(vrActive: false);
                    }

                    menuCtrl.transform.SetPositionAndRotation(origMenuPos, origMenuRot);
                }

                // Close menu and verify GrabMove immediately re-enables!
                inputPlace.SetMenuOpen(false, reposition: false);
                vrLoco.SyncLocomotionLockForMenuState();
                menuOpenLockOk = menuOpenLockOk && leftGrab.enabled && rightGrab.enabled && twoHanded.enabled;

                // 4. Test Menu-Closed Left-Stick Up/Down BPM Speed Control
                menuCtrl.SetBpm(70f);
                float bpmStart = menuCtrl.CurrentBpm;
                bool spedUp = vrLoco.ApplyLeftStickSpeedStep(new Vector2(0f, 1f), 0.5f);
                float bpmAfterUp = menuCtrl.CurrentBpm;
                bool slowedDown = vrLoco.ApplyLeftStickSpeedStep(new Vector2(0f, -1f), 0.8f);
                float bpmAfterDown = menuCtrl.CurrentBpm;
                leftStickSpeedOk = spedUp && slowedDown && (bpmAfterUp > bpmStart + 15f) && (bpmAfterDown < bpmAfterUp - 20f);

                // 5. Test SWAPPED X / Y circular wrap-around motion cycling (X = next, Y = prev, AutoTransition ON -> blocked).
                var autoCtrl = menuCtrl.AutoTransition;
                bool origAutoOn = autoCtrl != null && autoCtrl.IsAutoTransitionEnabled;
                if (autoCtrl != null && origAutoOn)
                    autoCtrl.SetAutoTransitionEnabled(false);

                SettingsUiSceneCatalog.SceneEntry activeScene = menuCtrl.Catalog.scenes[menuCtrl.ActiveSceneIndex];
                int motionCount = activeScene.motions.Length;
                menuCtrl.SelectMotionSlot(0);
                // Y button (-1) wraps first -> last
                bool yWrappedToLast = vrLoco.HandleMotionCycleButton(-1) && menuCtrl.ActiveMotionSlotIndex == motionCount - 1;
                // X button (+1) wraps last -> first
                bool xWrappedToFirst = vrLoco.HandleMotionCycleButton(+1) && menuCtrl.ActiveMotionSlotIndex == 0;
                // X button (+1) steps next
                bool xStepNext = vrLoco.HandleMotionCycleButton(+1) && menuCtrl.ActiveMotionSlotIndex == 1;
                // Y button (-1) steps prev
                bool yStepPrev = vrLoco.HandleMotionCycleButton(-1) && menuCtrl.ActiveMotionSlotIndex == 0;

                bool blockedWhenAutoOn = true;
                if (autoCtrl != null)
                {
                    menuCtrl.SetManualControlLocked(true);
                    int beforeAutoSlot = menuCtrl.ActiveMotionSlotIndex;
                    blockedWhenAutoOn = !vrLoco.HandleMotionCycleButton(+1) &&
                                        !vrLoco.HandleMotionCycleButton(-1) &&
                                        menuCtrl.ActiveMotionSlotIndex == beforeAutoSlot;
                    menuCtrl.SetManualControlLocked(origAutoOn);
                }
                xyCycleWrapOk = yWrappedToLast && xWrappedToFirst && xStepNext && yStepPrev && blockedWhenAutoOn;
                menuCtrl.SelectMotionSlot(origMotionIdx);

                // 6. Simulate non-zero physical HMD offset & +90 deg local yaw (hardest case for pitch roll stability!).
                mainCam.transform.localPosition = new Vector3(0.22f, 1.35f, -0.18f);
                mainCam.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);
                bool initialSnapOk = eyeView.SnapVrOriginImmediatelyNow();
                float expectedRecenterPitchDeg = vrLoco.CurrentPitchDeg;
                vrLoco.SyncFromCurrentRigPose(resetPitch: true);

                Vector3 eyeAnchorPos = mainCam.transform.position;
                Vector3 fwdInitial = mainCam.transform.forward;

                // 6a. Pure Right-Stick UP (stick = (0, +1)) -> Camera looks UP, 0 deg roll, 0 mm pivot drift.
                for (int f = 0; f < 30; f++)
                {
                    vrLoco.ApplyRightStickRotationStep(new Vector2(0f, 1f), 1f / 60f);
                    maxPivotDriftMm = Mathf.Max(maxPivotDriftMm, Vector3.Distance(mainCam.transform.position, eyeAnchorPos) * 1000f);
                    maxRollDeg = Mathf.Max(maxRollDeg, ComputeHorizonRollDeg(mainCam.transform));
                }
                Vector3 fwdAfterUp = mainCam.transform.forward;
                pitchUpOk = (fwdAfterUp.y - fwdInitial.y) > 0.35f && vrLoco.CurrentPitchDeg < -20f;

                // 6b. Pure Right-Stick DOWN (stick = (0, -1)) -> Camera looks DOWN & clamps at +maxPitchDeg.
                for (int f = 0; f < 180; f++)
                {
                    vrLoco.ApplyRightStickRotationStep(new Vector2(0f, -1f), 1f / 60f);
                    maxPivotDriftMm = Mathf.Max(maxPivotDriftMm, Vector3.Distance(mainCam.transform.position, eyeAnchorPos) * 1000f);
                    maxRollDeg = Mathf.Max(maxRollDeg, ComputeHorizonRollDeg(mainCam.transform));
                }
                Vector3 fwdAfterDown = mainCam.transform.forward;
                pitchDownOk = (fwdAfterDown.y < -0.80f) && vrLoco.CurrentPitchDeg > 60f;
                pitchClampOk = Mathf.Abs(vrLoco.CurrentPitchDeg - vrLoco.MaxPitchDeg) < 0.05f;

                // 6c. Pure Right-Stick RIGHT (stick = (+1, 0)) while pitched -> Smooth World-Up Yaw, 0 deg roll, 0 mm pivot drift.
                float yawBefore = vrLoco.CurrentWorldYawDeg;
                for (int f = 0; f < 30; f++)
                {
                    vrLoco.ApplyRightStickRotationStep(new Vector2(1f, 0f), 1f / 60f);
                    maxPivotDriftMm = Mathf.Max(maxPivotDriftMm, Vector3.Distance(mainCam.transform.position, eyeAnchorPos) * 1000f);
                    maxRollDeg = Mathf.Max(maxRollDeg, ComputeHorizonRollDeg(mainCam.transform));
                }
                float yawDelta = Mathf.DeltaAngle(yawBefore, vrLoco.CurrentWorldYawDeg);
                yawTurnOk = yawDelta > 30f && yawDelta < 60f;

                // 7. Simulate 3D Grab-Move displacement (including vertical Y!) + Quest Home Button Long-Press OpenXR Recenter.
                xrRoot.position += new Vector3(0.45f, 0.35f, -0.50f);
                mainCam.transform.localPosition = new Vector3(0.05f, 1.28f, 0.04f);
                mainCam.transform.localRotation = Quaternion.Euler(0f, 12f, 0f);

                int countBefore = vrLoco.RecenterResetCount;
                vrLoco.NotifyTrackingOriginUpdatedForTesting(bypassGrace: true);
                bool deferredFirstFrame = vrLoco.HasPendingRecenterReset && !vrLoco.StepPendingRecenterReset(); // 1-frame settle!
                bool executedSecondFrame = vrLoco.StepPendingRecenterReset();

                recenterPosErrMm = Vector3.Distance(mainCam.transform.position, eyeView.LastEyeWorldPos) * 1000f;
                recenterPitchErrDeg = Mathf.Abs(vrLoco.CurrentPitchDeg - expectedRecenterPitchDeg);
                recenterRollErrDeg = ComputeHorizonRollDeg(mainCam.transform);
                recenterOk =
                    initialSnapOk &&
                    deferredFirstFrame &&
                    executedSecondFrame &&
                    vrLoco.RecenterResetCount == countBefore + 1 &&
                    recenterPosErrMm <= 0.50f &&
                    recenterPitchErrDeg <= 0.05f &&
                    recenterRollErrDeg <= 0.05f;

                // 7b. Test A (+1) / B (-1) circular wrap-around scene cycling (AutoTransition OFF -> wraps, ON -> blocked).
                {
                    int sceneCount = menuCtrl.Catalog.scenes.Length;
                    menuCtrl.SelectScene(0);
                    bool bWrappedToLastScene = vrLoco.HandleSceneCycleButton(-1) && menuCtrl.ActiveSceneIndex == sceneCount - 1;
                    bool aWrappedToFirstScene = vrLoco.HandleSceneCycleButton(+1) && menuCtrl.ActiveSceneIndex == 0;
                    bool aStepNextScene = vrLoco.HandleSceneCycleButton(+1) && menuCtrl.ActiveSceneIndex == 1;
                    bool bStepPrevScene = vrLoco.HandleSceneCycleButton(-1) && menuCtrl.ActiveSceneIndex == 0;
                    bool abBlockedWhenAutoOn = true;
                    if (autoCtrl != null)
                    {
                        menuCtrl.SetManualControlLocked(true);
                        int beforeAutoScene = menuCtrl.ActiveSceneIndex;
                        abBlockedWhenAutoOn = !vrLoco.HandleSceneCycleButton(+1) &&
                                              !vrLoco.HandleSceneCycleButton(-1) &&
                                              menuCtrl.ActiveSceneIndex == beforeAutoScene;
                        menuCtrl.SetManualControlLocked(origAutoOn);
                    }
                    abSceneWrapOk = bWrappedToLastScene && aWrappedToFirstScene && aStepNextScene && bStepPrevScene && abBlockedWhenAutoOn;
                }

                // 8. Verify Supine (仰向け) initial viewpoint frames Milltina's upper body from INSIDE partner's head!
                {
                    int supineSceneIdx = -1;
                    for (int si = 0; si < menuCtrl.Catalog.scenes.Length; si++)
                    {
                        if (string.Equals(menuCtrl.Catalog.scenes[si].sceneId, "Scene_Supine", StringComparison.Ordinal))
                        {
                            supineSceneIdx = si;
                            break;
                        }
                    }

                    Animator charAnim = menuCtrl.TargetAnimator;
                    var supineCtrl = charAnim != null ? charAnim.GetComponent<VRGame.SoftBody.SupineStraddlePartnerController>() : null;
                    if (supineSceneIdx >= 0 && charAnim != null && supineCtrl != null)
                    {
                        menuCtrl.SelectScene(supineSceneIdx);
                        for (int sf = 0; sf < 12; sf++)
                        {
                            charAnim.Update(1f / 30f);
                            if (supineCtrl.enabled && supineCtrl.SupineStraddleActive)
                                supineCtrl.StepPreSoftBody();
                        }

                        if (eyeView.TryComputePartnerEyePose(out Vector3 supEyePos, out Quaternion supLookRot, out _))
                        {
                            Transform cChest = charAnim.GetBoneTransform(HumanBodyBones.Chest);
                            Transform cLSh = charAnim.GetBoneTransform(HumanBodyBones.LeftShoulder);
                            Transform cRSh = charAnim.GetBoneTransform(HumanBodyBones.RightShoulder);
                            Transform cHead = charAnim.GetBoneTransform(HumanBodyBones.Head);
                            Vector3[] pts = { cChest.position, cLSh.position, cRSh.position, cHead.position };

                            // Verify camera sits strictly INSIDE partner's head volume (<= 10cm from partner Head bone, NOT floating high!)
                            Vector3 partnerHeadW = eyeView.LastPartnerHeadBoneWorldPos;
                            supineHeadDistCm = Vector3.Distance(supEyePos, partnerHeadW) * 100f;

                            // PC (58 deg VFOV, 16:9)
                            supinePcMaxAbsNdc = EvalMaxAbsNdc(supEyePos, supLookRot, 58f, 16f / 9f, pts);

                            // VR (90 deg VFOV, 1:1) via ApplyVrOriginSnapToPartnerEye with non-zero HMD local yaw (+35 deg)
                            mainCam.transform.localPosition = new Vector3(0.08f, 1.25f, -0.05f);
                            mainCam.transform.localRotation = Quaternion.Euler(0f, 35f, 0f);
                            bool supVrSnapped = eyeView.SnapVrOriginImmediatelyNow();
                            float supVrRoll = ComputeHorizonRollDeg(mainCam.transform);
                            supineVrMaxAbsNdc = EvalMaxAbsNdc(mainCam.transform.position, mainCam.transform.rotation, 90f, 1f, pts);

                            supineFramingOk =
                                supVrSnapped &&
                                supineHeadDistCm <= 10.0f &&
                                supinePcMaxAbsNdc <= 0.85f &&
                                supineVrMaxAbsNdc <= 0.85f &&
                                supVrRoll <= 0.05f;
                        }
                    }
                }
            }
            finally
            {
                mainCam.transform.localPosition = origCamLocalPos;
                mainCam.transform.localRotation = origCamLocalRot;
                xrRoot.SetPositionAndRotation(origRigPos, origRigRot);
                menuCtrl.transform.SetPositionAndRotation(origMenuPos, origMenuRot);
                if (menuCtrl.ActiveSceneIndex != origSceneIdx)
                    menuCtrl.SelectScene(origSceneIdx);
                menuCtrl.SelectMotionSlot(origMotionIdx);
                if (menuCtrl.TargetAnimator != null)
                {
                    for (int rf = 0; rf < 4; rf++)
                        menuCtrl.TargetAnimator.Update(1f / 30f);
                }
                menuCtrl.SetBpm(origBpm);
                inputPlace.SetMenuOpen(origMenuOpen, reposition: false);
                vrLoco.SyncLocomotionLockForMenuState();
                vrLoco.SyncFromCurrentRigPose(resetPitch: true);
            }

            bool stickTurnOk =
                pitchUpOk && pitchDownOk && pitchClampOk && yawTurnOk &&
                maxPivotDriftMm <= 0.10f && maxRollDeg <= 0.05f;

            bool ok =
                originModeExplicit &&
                controllerUiHiddenOk &&
                coreLocoOk &&
                stationarySafeOk &&
                menuOpenLockOk &&
                menuGripDragOk &&
                menuSphereAndOverlayOk &&
                vrPointerOk &&
                supineFramingOk &&
                leftStickSpeedOk &&
                xyCycleWrapOk &&
                abSceneWrapOk &&
                stickTurnOk &&
                recenterOk;

            Debug.Log(
                $"VR_LOCOMOTION_DIAG: ok={ok} originMode={xrOrigin.RequestedTrackingOriginMode} " +
                $"ctrlUiHidden={controllerUiHiddenOk}(canv={activeCtrlCanvases},callouts={activeCtrlCallouts}) " +
                $"grab=(L:{grabLeftOk},R:{grabRightOk},2H:{twoHandedOk},core:{coreLocoOk}) " +
                $"safe=(charOff:{charCtrlOff},banned:{bannedName},tpOff:{teleportInteractorOff}) " +
                $"menuLock={menuOpenLockOk} menuGripDrag={menuGripDragOk} sphereOverlay={menuSphereAndOverlayOk}({overlayDetail},radErr={sphereRadErrMm:F2}mm,followErr={sphereFollowErrMm:F2}mm) " +
                $"vrPointer={vrPointerOk}({pointerDetail}) " +
                $"supineFrame={supineFramingOk}(headDist={supineHeadDistCm:F1}cm,pcNdc={supinePcMaxAbsNdc:F2},vrNdc={supineVrMaxAbsNdc:F2}) " +
                $"leftStickBpm={leftStickSpeedOk} xyWrap={xyCycleWrapOk} abSceneWrap={abSceneWrapOk} " +
                $"stick=(up:{pitchUpOk},down:{pitchDownOk},clamp:{pitchClampOk},yaw:{yawTurnOk},pivotDrift={maxPivotDriftMm:F3}mm,roll={maxRollDeg:F3}deg) " +
                $"recenter=(ok:{recenterOk},posErr={recenterPosErrMm:F3}mm,pitch={recenterPitchErrDeg:F3}deg,roll={recenterRollErrDeg:F3}deg)");

            return ok;
        }

        private static float EvalMaxAbsNdc(Vector3 camPos, Quaternion camRot, float vfovDeg, float aspect, Vector3[] worldPts)
        {
            float tanHalfV = Mathf.Tan(vfovDeg * 0.5f * Mathf.Deg2Rad);
            float tanHalfH = tanHalfV * aspect;
            Quaternion invRot = Quaternion.Inverse(camRot);
            float maxAbs = 0f;
            for (int i = 0; i < worldPts.Length; i++)
            {
                Vector3 local = invRot * (worldPts[i] - camPos);
                if (local.z <= 0.05f)
                    return 999f;
                float ndcX = Mathf.Abs(local.x / (local.z * tanHalfH));
                float ndcY = Mathf.Abs(local.y / (local.z * tanHalfV));
                maxAbs = Mathf.Max(maxAbs, Mathf.Max(ndcX, ndcY));
            }
            return maxAbs;
        }

        private static float ComputeHorizonRollDeg(Transform camTransform)
        {
            Vector3 right = camTransform.right;
            return Mathf.Abs(Mathf.Asin(Mathf.Clamp(right.y, -1f, 1f)) * Mathf.Rad2Deg);
        }
    }
}
