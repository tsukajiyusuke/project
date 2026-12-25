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

namespace VRGame.Editor.PipelineTools
{
    public static partial class SettingsUiSetupTool
    {
        public const string DefaultXriInputActionsPath =
            "Assets/Samples/XR Interaction Toolkit/3.5.1/Starter Assets/XRI Default Input Actions.inputactions";

        /// <summary>
        /// Configures official Unity XRI 3.5.1 3D space-grab locomotion (Left/Right Grip GrabMoveProvider +
        /// TwoHandedGrabMoveProvider with rotation/scaling disabled and vertical Y enabled), disables gravity /
        /// floor bounce / teleport / legacy turn providers, enforces explicit Floor TrackingOriginMode to prevent
        /// OpenXR trackingOriginUpdated startup spam, and wires VrLocomotionRigController (smooth 2-axis right-stick
        /// Yaw+Pitch camera rotation + Quest Home-button long-press recenter reset).
        /// </summary>
        private static VrLocomotionRigController ConfigureAndWireVrLocomotion(
            GameObject xrRootGo,
            Camera mainCam,
            PartnerEyeViewpointController eyeView)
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

            // 6. Find right-hand UI interactor (NearFarInteractor / XRRayInteractor) so right-stick rotation yields over UI.
            MonoBehaviour rightUiInteractor = null;
            if (rightCtrl != null)
            {
                rightUiInteractor = rightCtrl.GetComponentInChildren<NearFarInteractor>(true);
                if (rightUiInteractor == null)
                    rightUiInteractor = rightCtrl.GetComponentInChildren<XRRayInteractor>(true);
            }

            // 7. Wire VrLocomotionRigController onto XR_Origin_HybridRig.
            VrLocomotionRigController vrLoco = xrRootGo.GetComponent<VrLocomotionRigController>();
            if (vrLoco == null)
                vrLoco = xrRootGo.AddComponent<VrLocomotionRigController>();
            vrLoco.EditorBindReferences(
                xrOrigin,
                xrRootGo.transform,
                mainCam,
                eyeView,
                leftGrab,
                rightGrab,
                twoHanded,
                leftCtrl,
                rightCtrl,
                rightUiInteractor);
            EditorUtility.SetDirty(vrLoco);

            return vrLoco;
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
        /// Quantitatively verifies VR official XRI 3D Grab-Move wiring, disabled gravity/teleport/legacy-turn safety,
        /// smooth 2-axis Right-Stick Yaw+Pitch camera rotation (0.00 deg roll & 0.00 mm pivot drift even at +90 deg HMD yaw),
        /// and OpenXR Quest Home-button long-press recenter reset back to partner eye pose.
        /// </summary>
        private static bool VerifyVrLocomotionAndRecenterInScene(
            PartnerEyeViewpointController eyeView,
            Camera mainCam)
        {
            VrLocomotionRigController vrLoco =
                UnityEngine.Object.FindFirstObjectByType<VrLocomotionRigController>(FindObjectsInactive.Include);
            XROrigin xrOrigin =
                UnityEngine.Object.FindFirstObjectByType<XROrigin>(FindObjectsInactive.Include);

            if (vrLoco == null || xrOrigin == null || mainCam == null || eyeView == null)
            {
                Debug.Log($"VR_LOCOMOTION_DIAG: ok=False missingRefs(vrLoco={vrLoco != null},xrOrigin={xrOrigin != null},cam={mainCam != null},eyeView={eyeView != null})");
                return false;
            }

            Transform xrRoot = xrOrigin.transform;
            bool originModeExplicit = xrOrigin.RequestedTrackingOriginMode != XROrigin.TrackingOriginMode.NotSpecified;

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
            Behaviour[] allBehaviours = xrRoot.GetComponentsInChildren<Behaviour>(true);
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

            // Save original transforms so verification leaves scene pristine.
            Vector3 origRigPos = xrRoot.position;
            Quaternion origRigRot = xrRoot.rotation;
            Vector3 origCamLocalPos = mainCam.transform.localPosition;
            Quaternion origCamLocalRot = mainCam.transform.localRotation;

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

            try
            {
                // 3. Simulate non-zero physical HMD offset & +90 deg local yaw (hardest case for pitch roll stability!).
                mainCam.transform.localPosition = new Vector3(0.22f, 1.35f, -0.18f);
                mainCam.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);
                bool initialSnapOk = eyeView.SnapVrOriginImmediatelyNow();
                vrLoco.SyncFromCurrentRigPose(resetPitch: true);

                Vector3 eyeAnchorPos = mainCam.transform.position;
                Vector3 fwdInitial = mainCam.transform.forward;

                // 3a. Pure Right-Stick UP (stick = (0, +1)) -> Camera looks UP (forward.y increases), 0 deg roll, 0 mm pivot drift.
                for (int f = 0; f < 30; f++)
                {
                    vrLoco.ApplyRightStickRotationStep(new Vector2(0f, 1f), 1f / 60f);
                    maxPivotDriftMm = Mathf.Max(maxPivotDriftMm, Vector3.Distance(mainCam.transform.position, eyeAnchorPos) * 1000f);
                    maxRollDeg = Mathf.Max(maxRollDeg, ComputeHorizonRollDeg(mainCam.transform));
                }
                Vector3 fwdAfterUp = mainCam.transform.forward;
                pitchUpOk = (fwdAfterUp.y - fwdInitial.y) > 0.35f && vrLoco.CurrentPitchDeg < -20f;

                // 3b. Pure Right-Stick DOWN (stick = (0, -1)) -> Camera looks DOWN (forward.y decreases below initial) & clamps at +maxPitchDeg.
                for (int f = 0; f < 180; f++)
                {
                    vrLoco.ApplyRightStickRotationStep(new Vector2(0f, -1f), 1f / 60f);
                    maxPivotDriftMm = Mathf.Max(maxPivotDriftMm, Vector3.Distance(mainCam.transform.position, eyeAnchorPos) * 1000f);
                    maxRollDeg = Mathf.Max(maxRollDeg, ComputeHorizonRollDeg(mainCam.transform));
                }
                Vector3 fwdAfterDown = mainCam.transform.forward;
                pitchDownOk = (fwdAfterDown.y < -0.80f) && vrLoco.CurrentPitchDeg > 60f;
                pitchClampOk = Mathf.Abs(vrLoco.CurrentPitchDeg - vrLoco.MaxPitchDeg) < 0.05f;

                // 3c. Pure Right-Stick RIGHT (stick = (+1, 0)) while pitched -> Smooth World-Up Yaw, 0 deg roll, 0 mm pivot drift.
                float yawBefore = vrLoco.CurrentWorldYawDeg;
                for (int f = 0; f < 30; f++)
                {
                    vrLoco.ApplyRightStickRotationStep(new Vector2(1f, 0f), 1f / 60f);
                    maxPivotDriftMm = Mathf.Max(maxPivotDriftMm, Vector3.Distance(mainCam.transform.position, eyeAnchorPos) * 1000f);
                    maxRollDeg = Mathf.Max(maxRollDeg, ComputeHorizonRollDeg(mainCam.transform));
                }
                float yawDelta = Mathf.DeltaAngle(yawBefore, vrLoco.CurrentWorldYawDeg);
                yawTurnOk = yawDelta > 30f && yawDelta < 60f;

                // 4. Simulate 3D Grab-Move displacement (including vertical Y!) + Quest Home Button Long-Press OpenXR Recenter.
                xrRoot.position += new Vector3(0.45f, 0.35f, -0.50f);
                // Simulate Quest OS recentering HMD local yaw to 0 deg and shifting HMD local position.
                mainCam.transform.localPosition = new Vector3(0.05f, 1.28f, 0.04f);
                mainCam.transform.localRotation = Quaternion.Euler(0f, 12f, 0f);

                int countBefore = vrLoco.RecenterResetCount;
                vrLoco.NotifyTrackingOriginUpdatedForTesting(bypassGrace: true);
                bool deferredFirstFrame = vrLoco.HasPendingRecenterReset && !vrLoco.StepPendingRecenterReset(); // 1-frame settle!
                bool executedSecondFrame = vrLoco.StepPendingRecenterReset();

                recenterPosErrMm = Vector3.Distance(mainCam.transform.position, eyeView.LastEyeWorldPos) * 1000f;
                recenterPitchErrDeg = Mathf.Abs(vrLoco.CurrentPitchDeg);
                recenterRollErrDeg = ComputeHorizonRollDeg(mainCam.transform);
                recenterOk =
                    initialSnapOk &&
                    deferredFirstFrame &&
                    executedSecondFrame &&
                    vrLoco.RecenterResetCount == countBefore + 1 &&
                    recenterPosErrMm <= 0.50f &&
                    recenterPitchErrDeg <= 0.05f &&
                    recenterRollErrDeg <= 0.05f;
            }
            finally
            {
                mainCam.transform.localPosition = origCamLocalPos;
                mainCam.transform.localRotation = origCamLocalRot;
                xrRoot.SetPositionAndRotation(origRigPos, origRigRot);
                vrLoco.SyncFromCurrentRigPose(resetPitch: true);
            }

            bool stickTurnOk =
                pitchUpOk && pitchDownOk && pitchClampOk && yawTurnOk &&
                maxPivotDriftMm <= 0.10f && maxRollDeg <= 0.05f;

            bool ok = originModeExplicit && coreLocoOk && stationarySafeOk && stickTurnOk && recenterOk;

            Debug.Log(
                $"VR_LOCOMOTION_DIAG: ok={ok} originMode={xrOrigin.RequestedTrackingOriginMode} " +
                $"grab=(L:{grabLeftOk},R:{grabRightOk},2H:{twoHandedOk},core:{coreLocoOk}) " +
                $"safe=(charOff:{charCtrlOff},banned:{bannedName},tpOff:{teleportInteractorOff}) " +
                $"stick=(up:{pitchUpOk},down:{pitchDownOk},clamp:{pitchClampOk},yaw:{yawTurnOk},pivotDrift={maxPivotDriftMm:F3}mm,roll={maxRollDeg:F3}deg) " +
                $"recenter=(ok:{recenterOk},posErr={recenterPosErrMm:F3}mm,pitch={recenterPitchErrDeg:F3}deg,roll={recenterRollErrDeg:F3}deg)");

            return ok;
        }

        private static float ComputeHorizonRollDeg(Transform camTransform)
        {
            Vector3 right = camTransform.right;
            return Mathf.Abs(Mathf.Asin(Mathf.Clamp(right.y, -1f, 1f)) * Mathf.Rad2Deg);
        }
    }
}
