using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;
using VRM;
using VRGame.SoftBody;

namespace VRGame.Editor.PipelineTools
{
    public static partial class SupinePartnerPlacementTool
    {
        private static readonly (int motionIndex, string idLabel, string clipPath)[] ApprovedSeizaClips =
        {
            (0, "03-0", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Seiza_001.anim"),
            (1, "03-1", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Seiza_002.anim"),
            (2, "03-2", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Seiza_003.anim"),
            (3, "03-3", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Seiza_004.anim"),
            (4, "03-4", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Seiza_005_Alt01.anim"),
            (5, "03-5", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Seiza_006_Girl05_ArmHug.anim"),
            (6, "03-6", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Seiza_007_Hasami_ArmSqueeze.anim"),
            (7, "03-7", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Seiza_008_ForearmLegGrab.anim"),
        };

        /// <summary>
        /// Reusable parameterized diagnostic & initial-pose preview capture tool for Seiza (03-series) motions
        /// with the supine partner frozen at 03-7 (PZ1_Seiza_008_ForearmLegGrab) initial placement.
        /// Supports -diagnoseOnly true for Verify-First numeric validation before GPU image capture.
        /// </summary>
        public static void CaptureSeizaPartnerInitialPreviewsBatch()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                bool diagnoseOnly = string.Equals(GetArg(args, "-diagnoseOnly", "false"), "true", StringComparison.OrdinalIgnoreCase);
                if (!diagnoseOnly && SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                    throw new InvalidOperationException("GPU rendering required when -diagnoseOnly is false. Run with -Graphics.");

                string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
                string scenePath = GetArg(args, "-scenePath", DefaultScenePath);
                string partnerPrefabPath = GetArg(args, "-partnerPrefab", DefaultPartnerPrefabPath);
                string refClipPath = GetArg(args, "-refClipPath", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Seiza_008_ForearmLegGrab.anim");
                string hasamiClipPath = GetArg(args, "-hasamiClipPath", DefaultSeizaHasamiClipPath);
                int variantIndex = int.Parse(GetArg(args, "-variantIndex", "0"), CultureInfo.InvariantCulture);
                float partnerScale = float.Parse(GetArg(args, "-partnerScale", "1.0"), CultureInfo.InvariantCulture);
                float plugBaseEmbed = float.Parse(GetArg(args, "-supinePlugBaseEmbed", "0.014"), CultureInfo.InvariantCulture);
                bool showPlug = !string.Equals(GetArg(args, "-showPlug", "true"), "false", StringComparison.OrdinalIgnoreCase);
                string motionIndicesArg = GetArg(args, "-motionIndices", "0,1,2,3,4,5,6,7");
                int panelW = int.Parse(GetArg(args, "-panelW", "512"), CultureInfo.InvariantCulture);
                int panelH = int.Parse(GetArg(args, "-panelH", "512"), CultureInfo.InvariantCulture);
                int headerH = 36;
                string avoidMode = GetArg(args, "-avoidMode", "none");
                bool isPlanAOverThigh  = string.Equals(avoidMode, "extendedOverThigh", StringComparison.OrdinalIgnoreCase);
                bool isPlanBSoftKnee   = string.Equals(avoidMode, "softKneeBend", StringComparison.OrdinalIgnoreCase);
                bool isFlatBackPlanB   = string.Equals(avoidMode, "flatBackSoftKnee", StringComparison.OrdinalIgnoreCase);
                bool useExtendedAvoid  = string.Equals(avoidMode, "extendedLegs", StringComparison.OrdinalIgnoreCase)
                                      || isPlanAOverThigh || isPlanBSoftKnee || isFlatBackPlanB;
                string layoutArg = GetArg(args, "-layout", useExtendedAvoid ? "2x2" : "3x1");
                bool use2x2Layout = string.Equals(layoutArg, "2x2", StringComparison.OrdinalIgnoreCase);
                string cameraPreset = GetArg(args, "-cameraPreset", "default");
                float targetWaistClearM = float.Parse(GetArg(args, "-targetWaistClearMm", "3.0"), CultureInfo.InvariantCulture) * 0.001f;
                bool useNarrowSpread = isPlanAOverThigh || isPlanBSoftKnee || isFlatBackPlanB;
                float minLegSpreadDeg = float.Parse(GetArg(args, "-minLegSpreadDeg", useNarrowSpread ? "20.0" : "20.0"), CultureInfo.InvariantCulture);
                float maxLegSpreadDeg = float.Parse(GetArg(args, "-maxLegSpreadDeg", useNarrowSpread ? "34.0" : "56.0"), CultureInfo.InvariantCulture);
                float maxKneeFlexDeg = float.Parse(GetArg(args, "-maxKneeFlexDeg", "72.0"), CultureInfo.InvariantCulture);
                float partnerKneeRollDeg = float.Parse(GetArg(args, "-partnerKneeRollDeg", "12.0"), CultureInfo.InvariantCulture);
                float extendedKneeFlexDeg = float.Parse(GetArg(args, "-extendedKneeFlexDeg", "6.0"), CultureInfo.InvariantCulture);
                float targetArmClearMm = float.Parse(GetArg(args, "-targetArmClearMm", "6.0"), CultureInfo.InvariantCulture);
                float targetLowerClearMm = float.Parse(GetArg(args, "-targetLowerClearMm", isFlatBackPlanB ? "1.5" : (useNarrowSpread ? "4.0" : "6.0")), CultureInfo.InvariantCulture);
                bool prioritizeArmClear = string.Equals(GetArg(args, "-prioritizeArmClear", "false"), "true", StringComparison.OrdinalIgnoreCase);
                float maxArmpitOpenDeg = float.Parse(GetArg(args, "-maxArmpitOpenDeg", "55.0"), CultureInfo.InvariantCulture);
                float deepSeizaThighAngleDeg = float.Parse(GetArg(args, "-deepSeizaThighAngleDeg", "-1.0"), CultureInfo.InvariantCulture);
                float deepSeizaKneeIntDeg = float.Parse(GetArg(args, "-deepSeizaKneeIntDeg", "-1.0"), CultureInfo.InvariantCulture);
                float deepSeizaDropDeg = float.Parse(GetArg(args, "-deepSeizaDropDeg", "0.0"), CultureInfo.InvariantCulture);
                float deepSeizaTorsoReclineDeg = float.Parse(GetArg(args, "-deepSeizaTorsoReclineDeg", "0.0"), CultureInfo.InvariantCulture);
                float torsoForwardLeanDeg = float.Parse(GetArg(args, "-torsoForwardLeanDeg", "0.0"), CultureInfo.InvariantCulture);
                float targetTorsoLeanDeg = float.Parse(GetArg(args, "-targetTorsoLeanDeg", "999.0"), CultureInfo.InvariantCulture);
                float lumbarFlexDeg = float.Parse(GetArg(args, "-lumbarFlexDeg", "0.0"), CultureInfo.InvariantCulture);
                float thoracicFlexDeg = float.Parse(GetArg(args, "-thoracicFlexDeg", "0.0"), CultureInfo.InvariantCulture);
                string milltinaSitStyle = GetArg(args, "-milltinaSitStyle", "seiza");
                bool useWSit = string.Equals(milltinaSitStyle, "wsit", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(milltinaSitStyle, "girlSit", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(milltinaSitStyle, "petan", StringComparison.OrdinalIgnoreCase);
                float wsitThighSpreadDeg = float.Parse(GetArg(args, "-wsitThighSpreadDeg", "10.0"), CultureInfo.InvariantCulture);
                float wsitThighInternalRollDeg = float.Parse(GetArg(args, "-wsitThighInternalRollDeg", "52.0"), CultureInfo.InvariantCulture);
                float wsitShinOutDeg = float.Parse(GetArg(args, "-wsitShinOutDeg", "32.0"), CultureInfo.InvariantCulture);
                float wsitShinRollDeg = float.Parse(GetArg(args, "-wsitShinRollDeg", "84.0"), CultureInfo.InvariantCulture);
                float wsitFootPlantarDeg = float.Parse(GetArg(args, "-wsitFootPlantarDeg", "10.0"), CultureInfo.InvariantCulture);
                float wsitFootOutDeg = float.Parse(GetArg(args, "-wsitFootOutDeg", "0.0"), CultureInfo.InvariantCulture);
                float wsitButtSinkM = float.Parse(GetArg(args, "-wsitButtSinkMm", "2.0"), CultureInfo.InvariantCulture) * 0.001f;
                float breastForwardStretch = float.Parse(GetArg(args, "-breastForwardStretch", "0.0"), CultureInfo.InvariantCulture);
                float breastForwardSlideM = float.Parse(GetArg(args, "-breastForwardSlideCm", "0.0"), CultureInfo.InvariantCulture) * 0.01f;
                float breastDroopPitchDeg = float.Parse(GetArg(args, "-breastDroopPitchDeg", "0.0"), CultureInfo.InvariantCulture);
                float breastInwardYawDeg = float.Parse(GetArg(args, "-breastInwardYawDeg", "0.0"), CultureInfo.InvariantCulture);
                float breastInwardGatherM = float.Parse(GetArg(args, "-breastInwardGatherMm", "0.0"), CultureInfo.InvariantCulture) * 0.001f;
                float breastMinSepScale = float.Parse(GetArg(args, "-breastMinSepScale", "1.0"), CultureInfo.InvariantCulture);
                float breastLateralSqueeze = float.Parse(GetArg(args, "-breastLateralSqueeze", "0.0"), CultureInfo.InvariantCulture);
                bool conformFingersToBreast = string.Equals(GetArg(args, "-conformFingersToBreast", "false"), "true", StringComparison.OrdinalIgnoreCase);
                float fingerWristFlexDeg = float.Parse(GetArg(args, "-fingerWristFlexDeg", "-8.0"), CultureInfo.InvariantCulture);
                float fingerClearM = float.Parse(GetArg(args, "-fingerClearMm", "1.5"), CultureInfo.InvariantCulture) * 0.001f;
                float handSocketAzimuthDeg = float.Parse(GetArg(args, "-handSocketAzimuthDeg", "-1.0"), CultureInfo.InvariantCulture);
                float handSocketElevationDeg = float.Parse(GetArg(args, "-handSocketElevationDeg", "-999.0"), CultureInfo.InvariantCulture);
                float forearmCradleLiftM = float.Parse(GetArg(args, "-forearmCradleLiftCm", "0.0"), CultureInfo.InvariantCulture) * 0.01f;
                float forearmCradleMinYWorld = float.Parse(GetArg(args, "-forearmCradleMinYCm", "-1.0"), CultureInfo.InvariantCulture) * 0.01f;
                float wsitVerticalLiftM = float.Parse(GetArg(args, "-wsitVerticalLiftCm", "0.0"), CultureInfo.InvariantCulture) * 0.01f;
                float forearmVerticalPumpM = float.Parse(GetArg(args, "-forearmVerticalPumpCm", "0.0"), CultureInfo.InvariantCulture) * 0.01f;
                float forearmBreastPressM = float.Parse(GetArg(args, "-forearmBreastPressMm", "0.0"), CultureInfo.InvariantCulture) * 0.001f;
                bool recordVideo = string.Equals(GetArg(args, "-recordVideo", "false"), "true", StringComparison.OrdinalIgnoreCase);
                int videoFrames = int.Parse(GetArg(args, "-videoFrames", "120"), CultureInfo.InvariantCulture);
                int videoFps = int.Parse(GetArg(args, "-videoFps", "30"), CultureInfo.InvariantCulture);
                int diagVideoFrames = int.Parse(GetArg(args, "-diagVideoFrames", "0"), CultureInfo.InvariantCulture);
                float motionTorsoAmpScale = float.Parse(GetArg(args, "-motionTorsoAmpScale", "1.0"), CultureInfo.InvariantCulture);
                float motionArmAmpScale = float.Parse(GetArg(args, "-motionArmAmpScale", "1.0"), CultureInfo.InvariantCulture);
                float motionHeadAmpScale = float.Parse(GetArg(args, "-motionHeadAmpScale", "1.0"), CultureInfo.InvariantCulture);
                float motionForeAftPitchDeg = float.Parse(GetArg(args, "-motionForeAftPitchDeg", "0.0"), CultureInfo.InvariantCulture);
                float motionForeAftBreastSlideM = float.Parse(GetArg(args, "-motionForeAftBreastSlideCm", "0.0"), CultureInfo.InvariantCulture) * 0.01f;
                bool solveArmAngleFullCycle = string.Equals(GetArg(args, "-solveArmAngleFullCycle", "false"), "true", StringComparison.OrdinalIgnoreCase);
                float explicitArmElbowPoleDeg = float.Parse(GetArg(args, "-armElbowPoleDeg", "999.0"), CultureInfo.InvariantCulture);
                bool enableBreastPartnerSquish = string.Equals(GetArg(args, "-enableBreastPartnerSquish", "false"), "true", StringComparison.OrdinalIgnoreCase);
                float breastPartnerPadM = float.Parse(GetArg(args, "-breastPartnerPadMm", "2.0"), CultureInfo.InvariantCulture) * 0.001f;
                float dentRadiusMm = float.Parse(GetArg(args, "-dentRadiusMm", "0.0"), CultureInfo.InvariantCulture);
                float dentDepthMm = float.Parse(GetArg(args, "-dentDepthMm", "0.0"), CultureInfo.InvariantCulture);
                float partnerMaxPelvisTiltDeg = float.Parse(GetArg(args, "-partnerMaxPelvisTiltDeg", "999.0"), CultureInfo.InvariantCulture);
                bool partnerFlatSupine = string.Equals(GetArg(args, "-partnerFlatSupine", "false"), "true", StringComparison.OrdinalIgnoreCase);
                float partnerThighSinkM = float.Parse(GetArg(args, "-partnerThighSinkCm", "0.0"), CultureInfo.InvariantCulture) * 0.01f;
                float partnerMaxSpinePitchDeg = float.Parse(GetArg(args, "-partnerMaxSpinePitchDeg", "999.0"), CultureInfo.InvariantCulture);
                string partnerPlugAnchorMode = GetArg(args, "-partnerPlugAnchorMode", "crotchHeadward3cm");
                bool isCrotchUpAnchor = string.Equals(partnerPlugAnchorMode, "crotchUp3cm", StringComparison.OrdinalIgnoreCase);
                bool isHipsLocalAnchor = string.Equals(partnerPlugAnchorMode, "hipsLocal", StringComparison.OrdinalIgnoreCase)
                                      || string.Equals(partnerPlugAnchorMode, "legacy", StringComparison.OrdinalIgnoreCase);
                float partnerPlugUpOffsetM = float.Parse(GetArg(args, "-partnerPlugUpOffsetCm", "3.0"), CultureInfo.InvariantCulture) * 0.01f;
                float partnerPlugHeadwardShiftM = float.Parse(GetArg(args, "-partnerPlugHeadwardShiftCm", "0.0"), CultureInfo.InvariantCulture) * 0.01f;
                string fileSuffix = GetArg(args, "-fileSuffix", "");
                string variantTag = variantIndex == 0 ? "cow100" : (variantIndex == 1 ? "cow0" : (variantIndex == 2 ? "plusxl" : $"v{variantIndex}"));
                string outDirArg = GetArg(args, "-outputDir", $"work_unity/previews/seiza_partner_init_{variantTag}");
                string outDirPath = Path.IsPathRooted(outDirArg) ? outDirArg : Path.GetFullPath(Path.Combine(projectRoot, outDirArg));

                var requestedIndices = new List<int>();
                foreach (string tok in motionIndicesArg.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    if (int.TryParse(tok.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int idx) &&
                        idx >= 0 && idx < ApprovedSeizaClips.Length && !requestedIndices.Contains(idx))
                    {
                        requestedIndices.Add(idx);
                    }
                }
                if (requestedIndices.Count == 0)
                    throw new ArgumentException($"No valid Seiza motion indices parsed from -motionIndices '{motionIndicesArg}'.");

                var refClip03_7 = AssetDatabase.LoadAssetAtPath<AnimationClip>(refClipPath);
                if (refClip03_7 == null) throw new FileNotFoundException($"Reference 03-7 clip not found: {refClipPath}");

                var motionClips = new Dictionary<int, AnimationClip>();
                foreach (int idx in requestedIndices)
                {
                    var entry = ApprovedSeizaClips[idx];
                    var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(entry.clipPath);
                    if (clip == null) throw new FileNotFoundException($"Seiza clip not found: {entry.clipPath}");
                    motionClips[idx] = clip;
                }

                Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                if (!scene.IsValid()) throw new InvalidOperationException($"Failed to open scene: {scenePath}");

                var harness = UnityEngine.Object.FindFirstObjectByType<SoftBodyTestHarness>();
                GameObject charGo = null;
                if (harness != null)
                {
                    harness.PrepareDeterministicDemo();
                    int safeIdx = Mathf.Clamp(variantIndex, 0, Mathf.Max(0, harness.variantInstances.Length - 1));
                    harness.SelectVariant(safeIdx);
                    if (harness.handTargetTransform != null) harness.handTargetTransform.gameObject.SetActive(false);
                    if (harness.physicsHand != null) harness.physicsHand.gameObject.SetActive(false);
                    if (harness.variantInstances != null && harness.variantInstances.Length > safeIdx)
                        charGo = harness.variantInstances[safeIdx];
                }
                var animator = charGo != null
                    ? charGo.GetComponentInChildren<Animator>(true)
                    : UnityEngine.Object.FindFirstObjectByType<Animator>();
                if (animator == null) throw new InvalidOperationException("No Animator found on character.");
                if (charGo == null) charGo = animator.gameObject;

                var ctrl = charGo.GetComponentInChildren<SoftBodyBreastController>(true);
                var rig = charGo.GetComponentInChildren<SelfHandBreastRigController>(true);
                var gpz = charGo.GetComponentInChildren<GPZOpenXRContactBridge>(true);
                if (ctrl == null || rig == null || gpz == null)
                    throw new InvalidOperationException("Character missing SoftBodyBreastController / SelfHandBreastRigController / GPZOpenXRContactBridge.");

                // Pre-execution Material/Texture/Shader gate on Milltina
                var smrs = charGo.GetComponentsInChildren<SkinnedMeshRenderer>(false);
                int millTotalMats = 0, millMatsWithTex = 0, millErrShaders = 0;
                var seenMillMats = new HashSet<Material>();
                var savedRecalc = new bool[smrs.Length];
                var savedOff = new bool[smrs.Length];
                var savedQuality = new SkinQuality[smrs.Length];
                for (int i = 0; i < smrs.Length; i++)
                {
                    savedRecalc[i] = smrs[i].forceMatrixRecalculationPerRender;
                    savedOff[i] = smrs[i].updateWhenOffscreen;
                    savedQuality[i] = smrs[i].quality;
                    smrs[i].forceMatrixRecalculationPerRender = true;
                    smrs[i].updateWhenOffscreen = true;
                    smrs[i].quality = SkinQuality.Bone4;
                    foreach (var m in smrs[i].sharedMaterials)
                    {
                        if (m == null || !seenMillMats.Add(m)) continue;
                        millTotalMats++;
                        if (m.shader == null || m.shader.name == "Hidden/InternalErrorShader") millErrShaders++;
                        if ((m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap") != null) ||
                            (m.HasProperty("_MainTex") && m.GetTexture("_MainTex") != null))
                            millMatsWithTex++;
                    }
                }
                if (millErrShaders > 0 || millMatsWithTex < millTotalMats)
                    throw new InvalidOperationException($"Milltina Material/Texture gate failed: {millMatsWithTex}/{millTotalMats}, ErrShaders={millErrShaders}");

                var springBones = charGo.GetComponentsInChildren<VRMSpringBone>(true);
                var savedSbTypes = new VRMSpringBone.SpringBoneUpdateType[springBones.Length];
                for (int i = 0; i < springBones.Length; i++)
                {
                    savedSbTypes[i] = springBones[i].m_updateType;
                    springBones[i].m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual;
                    springBones[i].Setup(force: true);
                }

                bool prevAnimEnabled = animator.enabled;
                bool prevRootMotion = animator.applyRootMotion;
                AnimatorCullingMode prevCulling = animator.cullingMode;

                SupineBridgeSpawnResult spawnRes = default;
                GameObject plugRoot = null;
                Material plugMat = null;
                GameObject camGo = null;
                RenderTexture rt = null;
                Texture2D panelTex = null;
                Texture2D combined = null;
                Mesh tmpBake = new Mesh();
                var swappedMats = new List<(Material mat, Shader origSh, int origQ)>();

                try
                {
                    // 1) Calibrate Milltina sockets once in upright rest pose, then solve exact 03-7 partner initial pose
                    ctrl.EnsurePreset();
                    ctrl.ApplyBodyShape();
                    ctrl.SyncSpringBoneFromPreset();
                    ctrl.ClearExternalBreastHolds();
                    ctrl.ClearExternalPlugCapsule();
                    ctrl.ClearExternalSupportSurface();
                    ctrl.SetExtraUnderSupportCradle(0f, 0f, 0f, 0f, 1.0f, 0f);
                    ctrl.StepSoftBody(1f / 30f);
                    rig.CacheReferences();
                    if (handSocketAzimuthDeg > 0f) rig.socketAzimuthOutDeg = Mathf.Clamp(handSocketAzimuthDeg, 15f, 85f);
                    if (handSocketElevationDeg > -100f) rig.socketElevationDeg = Mathf.Clamp(handSocketElevationDeg, -70f, 20f);
                    rig.CalibrateSurfaceSockets(true);
                    gpz.CacheReferences();
                    gpz.CalibrateCleavageSockets(true);

                    // Cache Milltina upright rest-pose leg limb lengths & zero-twist local frames (for W-sitting / girl-sit pose)
                    Transform mHipsT = animator.GetBoneTransform(HumanBodyBones.Hips);
                    Transform mSpineT = animator.GetBoneTransform(HumanBodyBones.Spine);
                    Transform mChestT = animator.GetBoneTransform(HumanBodyBones.Chest);
                    Transform mUChestT = animator.GetBoneTransform(HumanBodyBones.UpperChest);
                    Transform mNeckT = animator.GetBoneTransform(HumanBodyBones.Neck);
                    Transform mHeadT = animator.GetBoneTransform(HumanBodyBones.Head);
                    Transform mLShoulderT = animator.GetBoneTransform(HumanBodyBones.LeftShoulder);
                    Transform mRShoulderT = animator.GetBoneTransform(HumanBodyBones.RightShoulder);
                    Transform mLUpperArmT = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
                    Transform mRUpperArmT = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
                    Transform mLLowerArmT = animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
                    Transform mRLowerArmT = animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
                    Transform mLUpperLegT = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
                    Transform mRUpperLegT = animator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
                    Transform mLKneeT = animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
                    Transform mRKneeT = animator.GetBoneTransform(HumanBodyBones.RightLowerLeg);
                    Vector3 CacheDistAxis(HumanBodyBones interB, HumanBodyBones distB)
                    {
                        Transform tI = animator.GetBoneTransform(interB);
                        Transform tD = animator.GetBoneTransform(distB);
                        if (tI != null && tD != null && (tD.position - tI.position).sqrMagnitude > 1e-8f)
                            return tD.InverseTransformDirection((tD.position - tI.position).normalized).normalized;
                        return Vector3.forward;
                    }
                    Vector3 lIdxDistAxisL = CacheDistAxis(HumanBodyBones.LeftIndexIntermediate, HumanBodyBones.LeftIndexDistal);
                    Vector3 lMidDistAxisL = CacheDistAxis(HumanBodyBones.LeftMiddleIntermediate, HumanBodyBones.LeftMiddleDistal);
                    Vector3 lRngDistAxisL = CacheDistAxis(HumanBodyBones.LeftRingIntermediate, HumanBodyBones.LeftRingDistal);
                    Vector3 lLitDistAxisL = CacheDistAxis(HumanBodyBones.LeftLittleIntermediate, HumanBodyBones.LeftLittleDistal);
                    Vector3 lThDistAxisL  = CacheDistAxis(HumanBodyBones.LeftThumbIntermediate, HumanBodyBones.LeftThumbDistal);
                    Transform mLFootT = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
                    Transform mRFootT = animator.GetBoneTransform(HumanBodyBones.RightFoot);
                    Transform mLToesT = animator.GetBoneTransform(HumanBodyBones.LeftToes);
                    Transform mRToesT = animator.GetBoneTransform(HumanBodyBones.RightToes);

                    float mThighLenL = (mLUpperLegT != null && mLKneeT != null) ? Vector3.Distance(mLUpperLegT.position, mLKneeT.position) : 0.30f;
                    float mThighLenR = (mRUpperLegT != null && mRKneeT != null) ? Vector3.Distance(mRUpperLegT.position, mRKneeT.position) : 0.30f;
                    float mShinLenL  = (mLKneeT != null && mLFootT != null) ? Vector3.Distance(mLKneeT.position, mLFootT.position) : 0.30f;
                    float mShinLenR  = (mRKneeT != null && mRFootT != null) ? Vector3.Distance(mRKneeT.position, mRFootT.position) : 0.30f;
                    float mLeftSideSign = (mLUpperLegT != null && mRUpperLegT != null && mLUpperLegT.position.x > mRUpperLegT.position.x) ? +1f : -1f;

                    Quaternion ComputeInvRestLimb(Transform a, Transform b)
                    {
                        if (a == null || b == null) return Quaternion.identity;
                        Vector3 d = (b.position - a.position).normalized;
                        Vector3 f = Vector3.Cross(d, Vector3.right).normalized;
                        if (f.sqrMagnitude < 1e-5f) f = Vector3.forward;
                        return Quaternion.Inverse(Quaternion.LookRotation(f, -d)) * a.rotation;
                    }
                    Quaternion ComputeInvRestFoot(Transform ft, Transform toes)
                    {
                        if (ft == null) return Quaternion.identity;
                        // Align frame +Z to true Foot->Toes bone axis so plantarDeg=0 yields an exact 90-deg neutral ankle!
                        Vector3 fwd0 = toes != null ? (toes.position - ft.position) : Vector3.forward;
                        if (fwd0.sqrMagnitude < 1e-5f) fwd0 = Vector3.forward;
                        else fwd0.Normalize();
                        Vector3 up0 = Vector3.ProjectOnPlane(Vector3.up, fwd0);
                        if (up0.sqrMagnitude < 1e-5f) up0 = Vector3.up;
                        else up0.Normalize();
                        return Quaternion.Inverse(Quaternion.LookRotation(fwd0, up0)) * ft.rotation;
                    }
                    Quaternion invRestUL_L = ComputeInvRestLimb(mLUpperLegT, mLKneeT);
                    Quaternion invRestUL_R = ComputeInvRestLimb(mRUpperLegT, mRKneeT);
                    Quaternion invRestLL_L = ComputeInvRestLimb(mLKneeT, mLFootT);
                    Quaternion invRestLL_R = ComputeInvRestLimb(mRKneeT, mRFootT);
                    Quaternion invRestFoot_L = ComputeInvRestFoot(mLFootT, mLToesT);
                    Quaternion invRestFoot_R = ComputeInvRestFoot(mRFootT, mRToesT);
                    Quaternion restLocalToes_L = (mLFootT != null && mLToesT != null) ? Quaternion.Inverse(mLFootT.rotation) * mLToesT.rotation : Quaternion.identity;
                    Quaternion restLocalToes_R = (mRFootT != null && mRToesT != null) ? Quaternion.Inverse(mRFootT.rotation) * mRToesT.rotation : Quaternion.identity;

                    ComputeSeizaHasamiReferencePlug(
                        charGo, animator,
                        out Vector3 refPlugBase, out Vector3 refPlugTip, out Vector3 refPlugAxis,
                        out float refPlugRad, out float refPlugLen, hasamiClipPath);
                    Vector3[] mThighVerts03_7 = SampleMilltinaThighSurfaceVerts(charGo, animator, refClip03_7, out float mThighTopY03_7);

                    var cfg = SupinePartnerForearmBridgeSolver.Config.Default;
                    cfg.UseTargetPlugAnchor = true;
                    cfg.TargetPlugBaseWorld = refPlugBase;
                    cfg.TargetPlugAxisWorld = refPlugAxis;
                    cfg.PlugBaseEmbedMeters = plugBaseEmbed;
                    cfg.TargetLowestButtY = mThighTopY03_7 + 0.002f;
                    cfg.MilltinaThighSurfaceVerts = mThighVerts03_7;
                    cfg.ButtOnThighClearanceMeters = 0.002f;

                    spawnRes = SpawnSupineForearmBridgePartner(charGo, animator, refClip03_7, partnerPrefabPath, partnerScale, cfg);
                    var solver = spawnRes.Solver;
                    solver.ApplyLowestPose();

                    var plugInfo = new SupineVerticalPlugResult
                    {
                        PlugBaseWorld = refPlugBase,
                        PlugTipWorld = refPlugTip,
                        PlugAxisWorld = refPlugAxis,
                        PlugRotationWorld = Quaternion.LookRotation(refPlugAxis, Vector3.forward),
                        PlugLengthM = refPlugLen,
                        PlugRadiusM = refPlugRad
                    };
                    plugRoot = CreateSupineVerticalPlugVisual(plugInfo, out plugMat);
                    if (!showPlug)
                    {
                        var mr = plugRoot.GetComponentInChildren<MeshRenderer>(true);
                        if (mr != null) mr.enabled = false;
                    }

                    Vector3 partnerPlugErr = solver.CalibratedCrotchPlus3cmWorld - refPlugBase;
                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "SEIZA_PARTNER_INIT_BASE: Variant={0}({1}) MillMats={2}/{3} Err={4} | Partner={5} PartnerMats={6}/{7} Err={8} | RefPlugBase=({9:F4},{10:F4},{11:F4}) Axis=({12:F3},{13:F3},{14:F3}) | PartnerArch={15:F2}deg PelvisTilt={16:+0.0;-0.0}deg CrotchErr=({17:+0.0;-0.0},{18:+0.0;-0.0},{19:+0.0;-0.0})mm RefButtGap={20:+0.0;-0.0}mm",
                        charGo.name, variantTag, millMatsWithTex, millTotalMats, millErrShaders,
                        Path.GetFileName(partnerPrefabPath), spawnRes.MatsWithTex, spawnRes.MatsTotal, spawnRes.ErrShaders,
                        refPlugBase.x, refPlugBase.y, refPlugBase.z,
                        refPlugAxis.x, refPlugAxis.y, refPlugAxis.z,
                        solver.SolvedMinArchDeg, solver.SolvedPelvisTiltDeg,
                        partnerPlugErr.x * 1000f, partnerPlugErr.y * 1000f, partnerPlugErr.z * 1000f,
                        solver.CalibratedButtToThighGapMm));

                    // Partner bone sets for exact waist/pelvis vs torso and leg vs arm/lower-body clearance checks
                    Transform pHipsT = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.Hips);
                    Transform pSpineT = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.Spine);
                    Vector3 refPlugLocalInHips = pHipsT != null
                        ? Quaternion.Inverse(pHipsT.rotation) * (refPlugBase - pHipsT.position)
                        : Vector3.zero;
                    Vector3 refPlugAxisLocalInHips = pHipsT != null
                        ? Quaternion.Inverse(pHipsT.rotation) * refPlugAxis
                        : Vector3.up;
                    Transform pChestT = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.Chest);
                    Transform pLUL = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
                    Transform pLLL = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
                    Transform pLFt = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftFoot);
                    Transform pLTo = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftToes);
                    Transform pRUL = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
                    Transform pRLL = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.RightLowerLeg);
                    Transform pRFt = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.RightFoot);
                    Transform pRTo = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.RightToes);
                    float pThighRad = Mathf.Max(0.055f, solver.MeasuredThighRadiusM > 0.02f ? solver.MeasuredThighRadiusM : 0.072f);

                    var partnerWaistVertIdxs = new List<int>[spawnRes.Renderers.Length];
                    var partnerLegVertIdxs = new List<int>[spawnRes.Renderers.Length];
                    var partnerLowerAndWaistVertIdxs = new List<int>[spawnRes.Renderers.Length];
                    for (int ri = 0; ri < spawnRes.Renderers.Length; ri++)
                    {
                        partnerWaistVertIdxs[ri] = new List<int>();
                        partnerLegVertIdxs[ri] = new List<int>();
                        partnerLowerAndWaistVertIdxs[ri] = new List<int>();
                        var ps = spawnRes.Renderers[ri];
                        if (ps == null || !ps.enabled || ps.sharedMesh == null) continue;
                        var pbones = ps.bones;
                        var pbws = ps.sharedMesh.boneWeights;
                        var waistSet = new HashSet<int>();
                        var legSet = new HashSet<int>();
                        for (int bi = 0; bi < pbones.Length; bi++)
                        {
                            Transform b = pbones[bi];
                            if (b == null) continue;
                            if (b == pHipsT || b == pSpineT) waistSet.Add(bi);
                            if (b == pLUL || b == pLLL || b == pLFt || b == pLTo ||
                                b == pRUL || b == pRLL || b == pRFt || b == pRTo) legSet.Add(bi);
                        }
                        for (int vi = 0; vi < pbws.Length; vi++)
                        {
                            var bw = pbws[vi];
                            float wW = (waistSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) +
                                       (waistSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                                       (waistSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) +
                                       (waistSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                            float wL = (legSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) +
                                       (legSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                                       (legSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) +
                                       (legSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                            if (wW >= 0.20f) partnerWaistVertIdxs[ri].Add(vi);
                            if (wL >= 0.35f) partnerLegVertIdxs[ri].Add(vi);
                            if (wW >= 0.15f || wL >= 0.25f) partnerLowerAndWaistVertIdxs[ri].Add(vi);
                        }
                    }

                    // Helper to bake Partner world vertices + outward normals for a given subset
                    void BakePartnerSubset(
                        List<int>[] subsetIdxs,
                        int stride,
                        List<Vector3> outPos,
                        List<Vector3> outNrm)
                    {
                        outPos.Clear();
                        outNrm.Clear();
                        for (int ri = 0; ri < spawnRes.Renderers.Length; ri++)
                        {
                            var ps = spawnRes.Renderers[ri];
                            var idxs = subsetIdxs[ri];
                            if (ps == null || !ps.enabled || ps.sharedMesh == null || idxs == null || idxs.Count == 0) continue;
                            ps.BakeMesh(tmpBake, true);
                            tmpBake.RecalculateNormals();
                            var vv = tmpBake.vertices;
                            var nn = tmpBake.normals;
                            var l2w = ps.transform.localToWorldMatrix;
                            for (int k = 0; k < idxs.Count; k += stride)
                            {
                                int vi = idxs[k];
                                if (vi < 0 || vi >= vv.Length) continue;
                                outPos.Add(l2w.MultiplyPoint3x4(vv[vi]));
                                Vector3 wn = vi < nn.Length ? l2w.MultiplyVector(nn[vi]) : Vector3.up;
                                outNrm.Add(wn.sqrMagnitude > 1e-8f ? wn.normalized : Vector3.up);
                            }
                        }
                    }

                    // Helper to bake ALL closed partner surface vertices + outward normals (eliminates open-cut boundary artifacts!)
                    void BakePartnerFullClosed(
                        int stride,
                        List<Vector3> outPos,
                        List<Vector3> outNrm)
                    {
                        outPos.Clear();
                        outNrm.Clear();
                        for (int ri = 0; ri < spawnRes.Renderers.Length; ri++)
                        {
                            var ps = spawnRes.Renderers[ri];
                            if (ps == null || !ps.enabled || ps.sharedMesh == null) continue;
                            ps.BakeMesh(tmpBake, true);
                            tmpBake.RecalculateNormals();
                            var vv = tmpBake.vertices;
                            var nn = tmpBake.normals;
                            var l2w = ps.transform.localToWorldMatrix;
                            for (int vi = 0; vi < vv.Length; vi += stride)
                            {
                                outPos.Add(l2w.MultiplyPoint3x4(vv[vi]));
                                Vector3 wn = vi < nn.Length ? l2w.MultiplyVector(nn[vi]) : Vector3.up;
                                outNrm.Add(wn.sqrMagnitude > 1e-8f ? wn.normalized : Vector3.up);
                            }
                        }
                    }

                    // Helper: 3.5cm spatial hash signed surface clearance against closed partner surface
                    void EvaluateSignedClearanceAgainstPartner(
                        Vector3[] millVerts,
                        List<int> millSubset,
                        int millStride,
                        List<Vector3> partnerPos,
                        List<Vector3> partnerNrm,
                        out float minSignedMm,
                        out int penVerts,
                        out int worstMillVertIdx,
                        out Vector3 worstPartnerPos)
                    {
                        minSignedMm = 999f;
                        penVerts = 0;
                        worstMillVertIdx = -1;
                        worstPartnerPos = Vector3.zero;
                        if (millVerts == null || millSubset == null || millSubset.Count == 0 || partnerPos.Count == 0) return;

                        const float cellSize = 0.035f;
                        const float invCell = 1f / cellSize;
                        var grid = new Dictionary<long, List<int>>(2048);
                        long PackCell(int cx, int cy, int cz)
                        {
                            return ((long)(cx + 2048) << 24) | ((long)(cy + 2048) << 12) | (long)(cz + 2048);
                        }
                        for (int pi = 0; pi < partnerPos.Count; pi++)
                        {
                            Vector3 pv = partnerPos[pi];
                            long key = PackCell(Mathf.FloorToInt(pv.x * invCell), Mathf.FloorToInt(pv.y * invCell), Mathf.FloorToInt(pv.z * invCell));
                            if (!grid.TryGetValue(key, out var list))
                            {
                                list = new List<int>(8);
                                grid[key] = list;
                            }
                            list.Add(pi);
                        }

                        for (int k = 0; k < millSubset.Count; k += millStride)
                        {
                            int mvi = millSubset[k];
                            Vector3 av = millVerts[mvi];
                            int cx0 = Mathf.FloorToInt(av.x * invCell);
                            int cy0 = Mathf.FloorToInt(av.y * invCell);
                            int cz0 = Mathf.FloorToInt(av.z * invCell);
                            float bestDistSq = float.MaxValue;
                            int bestPi = -1;

                            for (int dx = -2; dx <= 2; dx++)
                            for (int dy = -2; dy <= 2; dy++)
                            for (int dz = -2; dz <= 2; dz++)
                            {
                                if (!grid.TryGetValue(PackCell(cx0 + dx, cy0 + dy, cz0 + dz), out var bucket)) continue;
                                for (int bi = 0; bi < bucket.Count; bi++)
                                {
                                    int pi = bucket[bi];
                                    float dSq = (av - partnerPos[pi]).sqrMagnitude;
                                    if (dSq < bestDistSq)
                                    {
                                        bestDistSq = dSq;
                                        bestPi = pi;
                                    }
                                }
                            }
                            if (bestPi < 0) continue;
                            float d = Mathf.Sqrt(bestDistSq);
                            Vector3 diff = av - partnerPos[bestPi];
                            float sDot = Vector3.Dot(diff, partnerNrm[bestPi]);
                            float cosAng = d > 1e-5f ? (sDot / d) : 0f;
                            float signedMm;
                            // Strictly inside closed partner surface (not grazing a crease or open-air point)
                            if (cosAng < -0.22f && sDot < -0.0015f && d < 0.065f)
                            {
                                penVerts++;
                                signedMm = sDot * 1000f; // true signed normal penetration depth (negative mm)
                            }
                            else
                            {
                                signedMm = d * 1000f;
                            }
                            if (signedMm < minSignedMm)
                            {
                                minSignedMm = signedMm;
                                worstMillVertIdx = mvi;
                                worstPartnerPos = partnerPos[bestPi];
                            }
                        }
                    }

                    // Helper: exact longitudinal Z-gap between Partner waist/pelvis (back surface facing -Z) and Milltina torso (front surface facing +Z)
                    float ComputeWaistToTorsoMinGapZ(
                        Vector3[] millVerts,
                        List<int> millTorsoIdxs,
                        List<Vector3> partnerWaistPos,
                        out Vector3 worstMillV,
                        out Vector3 worstPartV)
                    {
                        worstMillV = Vector3.zero;
                        worstPartV = Vector3.zero;
                        const float xyCell = 0.009f;
                        var torsoFrontV = new Dictionary<long, Vector3>(512);
                        long PackXY(int gx, int gy) => ((long)(gx + 4096) << 16) | (uint)(gy + 4096);
                        for (int k = 0; k < millTorsoIdxs.Count; k++)
                        {
                            Vector3 mv = millVerts[millTorsoIdxs[k]];
                            int gx = Mathf.RoundToInt(mv.x / xyCell);
                            int gy = Mathf.RoundToInt(mv.y / xyCell);
                            long key = PackXY(gx, gy);
                            if (!torsoFrontV.TryGetValue(key, out Vector3 prevV) || mv.z > prevV.z)
                                torsoFrontV[key] = mv;
                        }
                        float minGapZ = 999f;
                        for (int pi = 0; pi < partnerWaistPos.Count; pi++)
                        {
                            Vector3 pv = partnerWaistPos[pi];
                            int gx = Mathf.RoundToInt(pv.x / xyCell);
                            int gy = Mathf.RoundToInt(pv.y / xyCell);
                            for (int dx = -1; dx <= 1; dx++)
                            for (int dy = -1; dy <= 1; dy++)
                            {
                                if (torsoFrontV.TryGetValue(PackXY(gx + dx, gy + dy), out Vector3 mFrontV))
                                {
                                    float g = pv.z - mFrontV.z;
                                    if (g < minGapZ)
                                    {
                                        minGapZ = g;
                                        worstMillV = mFrontV;
                                        worstPartV = pv;
                                    }
                                }
                            }
                        }
                        return minGapZ;
                    }

                    // Cache partner's fixed 03-7 initial-pose world vertices (for avoidMode=none compatibility)
                    var partnerButtVerts = new List<Vector3>(1024);
                    var partnerAllLowerVerts = new List<Vector3>(2048);
                    foreach (var ps in spawnRes.Renderers)
                    {
                        if (ps == null || !ps.enabled || ps.sharedMesh == null) continue;
                        var pVerts = BakeWorldVerts(ps, tmpBake);
                        for (int vi = 0; vi < pVerts.Length; vi++)
                        {
                            Vector3 pv = pVerts[vi];
                            if (pv.y >= 0.04f && pv.y <= 0.28f && pv.z >= -0.14f && pv.z <= 0.12f && Mathf.Abs(pv.x) <= 0.22f)
                                partnerButtVerts.Add(pv);
                            if (vi % 3 == 0 && pv.y <= 0.65f && pv.z >= -0.55f && pv.z <= 0.45f && Mathf.Abs(pv.x) <= 0.45f)
                                partnerAllLowerVerts.Add(pv);
                        }
                    }

                    // Pre-collect Milltina body bone vertex index sets (full arms, torso excluding breasts, thighs, lower legs)
                    SkinnedMeshRenderer bodySmr = gpz.bodySkinnedMesh;
                    var millArmVertIdxs = new List<int>();
                    var millForearmVertIdxs = new List<int>();
                    var millTorsoVertIdxs = new List<int>();
                    var millButtVertIdxs = new List<int>();
                    var millThighVertIdxs = new List<int>();
                    var millLThighVertIdxs = new List<int>();
                    var millRThighVertIdxs = new List<int>();
                    var millLCalfVertIdxs = new List<int>();
                    var millRCalfVertIdxs = new List<int>();
                    var millLFootVertIdxs = new List<int>();
                    var millRFootVertIdxs = new List<int>();
                    var millLowerLegVertIdxs = new List<int>();
                    var millLBreastVertIdxs = new List<int>();
                    var millRBreastVertIdxs = new List<int>();
                    var millBreastAllVertIdxs = new List<int>();
                    var millLHandPalmVertIdxs = new List<int>();
                    var millLLitVertIdxs = new List<int>();
                    var millLThmVertIdxs = new List<int>();
                    var millLHandAllVertIdxs = new List<int>();
                    var millRHandAllVertIdxs = new List<int>();
                    var millLArmNoHandVertIdxs = new List<int>();
                    var millRArmNoHandVertIdxs = new List<int>();
                    if (bodySmr != null && bodySmr.sharedMesh != null)
                    {
                        var bones = bodySmr.bones;
                        var bws = bodySmr.sharedMesh.boneWeights;

                        Transform mLUA = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
                        Transform mRUA = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
                        Transform mLElb = animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
                        Transform mRElb = animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
                        var fullArmTransforms = new HashSet<Transform>();
                        var forearmTransforms = new HashSet<Transform>();
                        void AddTreeTo(Transform r, HashSet<Transform> dst)
                        {
                            if (r == null) return;
                            dst.Add(r);
                            for (int c = 0; c < r.childCount; c++) AddTreeTo(r.GetChild(c), dst);
                        }
                        AddTreeTo(mLUA, fullArmTransforms);
                        AddTreeTo(mRUA, fullArmTransforms);
                        AddTreeTo(mLElb, forearmTransforms);
                        AddTreeTo(mRElb, forearmTransforms);

                        var breastTransforms = new HashSet<Transform>();
                        var lBreastTransforms = new HashSet<Transform>();
                        var rBreastTransforms = new HashSet<Transform>();
                        AddTreeTo(ctrl.breastLeft, breastTransforms);
                        AddTreeTo(ctrl.breastRight, breastTransforms);
                        AddTreeTo(ctrl.breastLeft, lBreastTransforms);
                        AddTreeTo(ctrl.breastRight, rBreastTransforms);

                        Transform mHipsB = animator.GetBoneTransform(HumanBodyBones.Hips);
                        Transform mSpineB = animator.GetBoneTransform(HumanBodyBones.Spine);
                        Transform mChestB = animator.GetBoneTransform(HumanBodyBones.Chest);
                        Transform mUChestB = animator.GetBoneTransform(HumanBodyBones.UpperChest);
                        var torsoTransforms = new HashSet<Transform>();
                        if (mHipsB != null) torsoTransforms.Add(mHipsB);
                        if (mSpineB != null) torsoTransforms.Add(mSpineB);
                        if (mChestB != null) torsoTransforms.Add(mChestB);
                        if (mUChestB != null) torsoTransforms.Add(mUChestB);

                        Transform mLUL = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
                        Transform mRUL = animator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
                        Transform mLLL = animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
                        Transform mRLL = animator.GetBoneTransform(HumanBodyBones.RightLowerLeg);
                        Transform mLFtB = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
                        Transform mRFtB = animator.GetBoneTransform(HumanBodyBones.RightFoot);
                        var thighTransforms = new HashSet<Transform>();
                        var lThighTransforms = new HashSet<Transform>();
                        var rThighTransforms = new HashSet<Transform>();
                        var lCalfTransforms = new HashSet<Transform>();
                        var rCalfTransforms = new HashSet<Transform>();
                        var lFootTransforms = new HashSet<Transform>();
                        var rFootTransforms = new HashSet<Transform>();
                        var lowerLegTransforms = new HashSet<Transform>();
                        void AddThighTree(Transform r, Transform stopAt, HashSet<Transform> dst)
                        {
                            if (r == null || r == stopAt) return;
                            dst.Add(r);
                            for (int c = 0; c < r.childCount; c++) AddThighTree(r.GetChild(c), stopAt, dst);
                        }
                        AddThighTree(mLUL, mLLL, thighTransforms);
                        AddThighTree(mRUL, mRLL, thighTransforms);
                        AddThighTree(mLUL, mLLL, lThighTransforms);
                        AddThighTree(mRUL, mRLL, rThighTransforms);
                        AddThighTree(mLLL, mLFtB, lCalfTransforms);
                        AddThighTree(mRLL, mRFtB, rCalfTransforms);
                        AddTreeTo(mLFtB, lFootTransforms);
                        AddTreeTo(mRFtB, rFootTransforms);
                        AddTreeTo(mLLL, lowerLegTransforms);
                        AddTreeTo(mRLL, lowerLegTransforms);

                        var fullArmBoneSet = new HashSet<int>();
                        var forearmBoneSet = new HashSet<int>();
                        var breastBoneSet = new HashSet<int>();
                        var lBreastBoneSet = new HashSet<int>();
                        var rBreastBoneSet = new HashSet<int>();
                        var torsoBoneSet = new HashSet<int>();
                        var hipsBoneSet = new HashSet<int>();
                        var thighBoneSet = new HashSet<int>();
                        var lThighBoneSet = new HashSet<int>();
                        var rThighBoneSet = new HashSet<int>();
                        var lCalfBoneSet = new HashSet<int>();
                        var rCalfBoneSet = new HashSet<int>();
                        var lFootBoneSet = new HashSet<int>();
                        var rFootBoneSet = new HashSet<int>();
                        var lowerLegBoneSet = new HashSet<int>();
                        var lHandPalmBoneSet = new HashSet<int>();
                        var lLitFingerBoneSet = new HashSet<int>();
                        var lThmFingerBoneSet = new HashSet<int>();
                        var lHandAllBoneSet = new HashSet<int>();
                        var rHandAllBoneSet = new HashSet<int>();
                        var lArmNoHandBoneSet = new HashSet<int>();
                        var rArmNoHandBoneSet = new HashSet<int>();
                        Transform mLHandB = animator.GetBoneTransform(HumanBodyBones.LeftHand);
                        Transform mRHandB = animator.GetBoneTransform(HumanBodyBones.RightHand);
                        var lHandAllTrans = new HashSet<Transform>();
                        AddTreeTo(mLHandB, lHandAllTrans);
                        var rHandAllTrans = new HashSet<Transform>();
                        AddTreeTo(mRHandB, rHandAllTrans);
                        var lLitFingerTrans = new HashSet<Transform>();
                        AddTreeTo(animator.GetBoneTransform(HumanBodyBones.LeftLittleProximal), lLitFingerTrans);
                        var lThmFingerTrans = new HashSet<Transform>();
                        AddTreeTo(animator.GetBoneTransform(HumanBodyBones.LeftThumbProximal), lThmFingerTrans);
                        for (int bi = 0; bi < bones.Length; bi++)
                        {
                            Transform b = bones[bi];
                            if (b == null) continue;
                            if (fullArmTransforms.Contains(b)) fullArmBoneSet.Add(bi);
                            if (forearmTransforms.Contains(b)) forearmBoneSet.Add(bi);
                            if (breastTransforms.Contains(b)) breastBoneSet.Add(bi);
                            if (lBreastTransforms.Contains(b)) lBreastBoneSet.Add(bi);
                            if (rBreastTransforms.Contains(b)) rBreastBoneSet.Add(bi);
                            if (torsoTransforms.Contains(b)) torsoBoneSet.Add(bi);
                            if (b == mHipsB) hipsBoneSet.Add(bi);
                            if (thighTransforms.Contains(b)) thighBoneSet.Add(bi);
                            if (lThighTransforms.Contains(b)) lThighBoneSet.Add(bi);
                            if (rThighTransforms.Contains(b)) rThighBoneSet.Add(bi);
                            if (lCalfTransforms.Contains(b)) lCalfBoneSet.Add(bi);
                            if (rCalfTransforms.Contains(b)) rCalfBoneSet.Add(bi);
                            if (lFootTransforms.Contains(b)) lFootBoneSet.Add(bi);
                            if (rFootTransforms.Contains(b)) rFootBoneSet.Add(bi);
                            if (lowerLegTransforms.Contains(b)) lowerLegBoneSet.Add(bi);
                            if (b == mLHandB) lHandPalmBoneSet.Add(bi);
                            if (lLitFingerTrans.Contains(b)) lLitFingerBoneSet.Add(bi);
                            if (lThmFingerTrans.Contains(b)) lThmFingerBoneSet.Add(bi);
                            if (lHandAllTrans.Contains(b)) lHandAllBoneSet.Add(bi);
                            if (rHandAllTrans.Contains(b)) rHandAllBoneSet.Add(bi);
                            if ((b == mLUA || b == mLElb || (b.parent == mLUA || b.parent == mLElb)) && !lHandAllTrans.Contains(b)) lArmNoHandBoneSet.Add(bi);
                            if ((b == mRUA || b == mRElb || (b.parent == mRUA || b.parent == mRElb)) && !rHandAllTrans.Contains(b)) rArmNoHandBoneSet.Add(bi);
                        }

                        for (int vi = 0; vi < bws.Length; vi++)
                        {
                            var bw = bws[vi];
                            float SumSet(HashSet<int> set) =>
                                (set.Contains(bw.boneIndex0) ? bw.weight0 : 0f) +
                                (set.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                                (set.Contains(bw.boneIndex2) ? bw.weight2 : 0f) +
                                (set.Contains(bw.boneIndex3) ? bw.weight3 : 0f);

                            float wFullArm = SumSet(fullArmBoneSet);
                            float wForearm = SumSet(forearmBoneSet);
                            float wBreast  = SumSet(breastBoneSet);
                            float wLBreast = SumSet(lBreastBoneSet);
                            float wRBreast = SumSet(rBreastBoneSet);
                            float wTorso   = SumSet(torsoBoneSet);
                            float wHips    = SumSet(hipsBoneSet);
                            float wThigh   = SumSet(thighBoneSet);
                            float wLThigh  = SumSet(lThighBoneSet);
                            float wRThigh  = SumSet(rThighBoneSet);
                            float wLCalf   = SumSet(lCalfBoneSet);
                            float wRCalf   = SumSet(rCalfBoneSet);
                            float wLFoot   = SumSet(lFootBoneSet);
                            float wRFoot   = SumSet(rFootBoneSet);
                            float wLowLeg  = SumSet(lowerLegBoneSet);

                            if (wFullArm >= 0.40f) millArmVertIdxs.Add(vi);
                            if (wForearm >= 0.45f) millForearmVertIdxs.Add(vi);
                            if (SumSet(lHandPalmBoneSet) >= 0.50f) millLHandPalmVertIdxs.Add(vi);
                            if (SumSet(lLitFingerBoneSet) >= 0.45f) millLLitVertIdxs.Add(vi);
                            if (SumSet(lThmFingerBoneSet) >= 0.45f) millLThmVertIdxs.Add(vi);
                            if (SumSet(lHandAllBoneSet) >= 0.50f) millLHandAllVertIdxs.Add(vi);
                            if (SumSet(rHandAllBoneSet) >= 0.50f) millRHandAllVertIdxs.Add(vi);
                            if (SumSet(lArmNoHandBoneSet) >= 0.50f) millLArmNoHandVertIdxs.Add(vi);
                            if (SumSet(rArmNoHandBoneSet) >= 0.50f) millRArmNoHandVertIdxs.Add(vi);
                            if (wTorso >= 0.45f && wBreast < 0.15f && wFullArm < 0.25f && wLowLeg < 0.25f)
                                millTorsoVertIdxs.Add(vi);
                            if (wHips >= 0.35f && wLowLeg < 0.20f && wBreast < 0.10f)
                                millButtVertIdxs.Add(vi);
                            if (wThigh >= 0.55f) millThighVertIdxs.Add(vi);
                            if (wLThigh >= 0.55f) millLThighVertIdxs.Add(vi);
                            if (wRThigh >= 0.55f) millRThighVertIdxs.Add(vi);
                            if (wLCalf >= 0.55f) millLCalfVertIdxs.Add(vi);
                            if (wRCalf >= 0.55f) millRCalfVertIdxs.Add(vi);
                            if (wLFoot >= 0.50f) millLFootVertIdxs.Add(vi);
                            if (wRFoot >= 0.50f) millRFootVertIdxs.Add(vi);
                            if (wLowLeg >= 0.45f || wThigh >= 0.55f) millLowerLegVertIdxs.Add(vi);
                            if (wLBreast >= 0.35f && wLBreast > wRBreast + 0.05f) millLBreastVertIdxs.Add(vi);
                            if (wRBreast >= 0.35f && wRBreast > wLBreast + 0.05f) millRBreastVertIdxs.Add(vi);
                            if (wBreast >= 0.35f) millBreastAllVertIdxs.Add(vi);
                        }
                    }

                    Camera cam = null;
                    if (!diagnoseOnly)
                    {
                        var mSwapped = UnityPreviewRecorderTool.SwapTransparentLilToonForBatchmode(smrs);
                        if (mSwapped != null) swappedMats.AddRange(mSwapped);
                        var pSwapped = UnityPreviewRecorderTool.SwapTransparentLilToonForBatchmode(spawnRes.Renderers);
                        if (pSwapped != null) swappedMats.AddRange(pSwapped);

                        camGo = new GameObject("__SeizaPartnerInitPreviewCam");
                        cam = camGo.AddComponent<Camera>();
                        cam.clearFlags = CameraClearFlags.SolidColor;
                        cam.backgroundColor = new Color(0.18f, 0.21f, 0.26f, 1f);
                        cam.fieldOfView = 32f;
                        cam.nearClipPlane = 0.04f;
                        cam.farClipPlane = 30f;

                        rt = new RenderTexture(panelW, panelH, 24, RenderTextureFormat.ARGB32);
                        panelTex = new Texture2D(panelW, panelH, TextureFormat.RGB24, false);
                        combined = use2x2Layout
                            ? new Texture2D(panelW * 2, panelH * 2 + headerH, TextureFormat.RGB24, false)
                            : new Texture2D(panelW * 3, panelH + headerH, TextureFormat.RGB24, false);
                        cam.targetTexture = rt;

                        // Progressive GPU warm-up (RTX 50-series TDR guard)
                        foreach (var s in smrs) s.enabled = false;
                        foreach (var ps in spawnRes.Renderers) ps.enabled = false;
                        cam.Render(); RenderTexture.active = rt; panelTex.ReadPixels(new Rect(0, 0, panelW, panelH), 0, 0, false); RenderTexture.active = null; GL.Flush();
                        foreach (var s in smrs)
                        {
                            s.enabled = true;
                            cam.Render(); RenderTexture.active = rt; panelTex.ReadPixels(new Rect(0, 0, panelW, panelH), 0, 0, false); RenderTexture.active = null; GL.Flush();
                        }
                        foreach (var ps in spawnRes.Renderers)
                        {
                            ps.enabled = true;
                            cam.Render(); RenderTexture.active = rt; panelTex.ReadPixels(new Rect(0, 0, panelW, panelH), 0, 0, false); RenderTexture.active = null; GL.Flush();
                        }
                        Directory.CreateDirectory(outDirPath);
                    }

                    // Ensure Milltina SMRs stay forced-recalc across all renders
                    for (int i = 0; i < smrs.Length; i++)
                    {
                        smrs[i].forceMatrixRecalculationPerRender = true;
                        smrs[i].updateWhenOffscreen = true;
                    }

                    animator.enabled = true;
                    animator.applyRootMotion = false;
                    animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

                    float dt = 1f / 30f;

                    Vector3 fullCenter = new Vector3(-0.01f, 0.31f, -0.02f);
                    Vector3 closeCenter = new Vector3(
                        refPlugBase.x,
                        0.5f * (refPlugBase.y + solver.CalibratedLowestButtMinY) + 0.03f,
                        refPlugBase.z - 0.02f);

                    var jsonItems = new System.Text.StringBuilder();
                    jsonItems.Append("[");
                    bool firstItem = true;

                    foreach (int mIdx in requestedIndices)
                    {
                        var entry = ApprovedSeizaClips[mIdx];
                        AnimationClip clip = motionClips[mIdx];
                        bool isLegGrab = MotionAnimatorIntegrationTool.IsSeizaForearmLegGrabState(1, mIdx, clip.name);
                        HandContactMode recMode = MotionAnimatorIntegrationTool.GetRecommendedContactMode(1, mIdx, clip.name);
                        bool hasModeOverride = !isLegGrab && recMode != HandContactMode.BreastSurfaceSocketIK;
                        float liftGain = isLegGrab ? 0f : MotionAnimatorIntegrationTool.GetRecommendedLiftFollowGain(1, mIdx);
                        float underLift = isLegGrab ? 0f : MotionAnimatorIntegrationTool.GetRecommendedUnderLiftHeightMeters(1, mIdx);
                        float squeeze = isLegGrab ? 0f : MotionAnimatorIntegrationTool.GetRecommendedSqueezeStrength(1, mIdx, clip.name);
                        float fitW = isLegGrab ? 0f : 1f;

                        PlayableGraph graph = PlayableGraph.Create($"SeizaPartnerInit_{mIdx}");
                        try
                        {
                            graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                            var aOut = AnimationPlayableOutput.Create(graph, "Anim", animator);
                            var aPlay = AnimationClipPlayable.Create(graph, clip);
                            aPlay.SetApplyFootIK(true);
                            aPlay.SetApplyPlayableIK(false);
                            aOut.SetSourcePlayable(aPlay);
                            graph.Play();

                            ctrl.ClearExternalBreastHolds();
                            ctrl.ClearExternalPlugCapsule();
                            ctrl.ClearExternalSupportSurface();
                            ctrl.ClearPreseededSelfGrabPalmAnchors();
                            if (!isLegGrab && (breastForwardStretch > 1e-4f || breastForwardSlideM > 1e-5f || Mathf.Abs(breastDroopPitchDeg) > 1e-3f))
                                ctrl.SetExternalForwardStretch(breastForwardStretch, breastForwardSlideM, breastDroopPitchDeg);
                            else
                                ctrl.ClearExternalForwardStretch();
                            if (!isLegGrab && (breastInwardYawDeg > 1e-3f || Mathf.Abs(breastInwardGatherM) > 1e-5f || breastMinSepScale < 0.999f || breastLateralSqueeze > 1e-4f))
                                ctrl.SetExtraUnderSupportCradle(0f, 0f, breastInwardGatherM, breastInwardYawDeg, breastMinSepScale, breastLateralSqueeze);
                            else
                                ctrl.SetExtraUnderSupportCradle(0f, 0f, 0f, 0f, 1.0f, 0f);
                            SoftBodyContactSource.ClearAllRegistered();
                            ctrl.ResetSimulationState();

                            if (hasModeOverride) rig.SetContactModeOverride(true, recMode);
                            else rig.ClearContactModeOverride();
                            if (recMode == HandContactMode.ForearmCradleHug)
                                rig.SetForearmCradleSupinePartnerMode(true, forearmCradleMinYWorld > 0f ? forearmCradleMinYWorld : -1f, forearmCradleLiftM, forearmVerticalPumpM, forearmBreastPressM);
                            else
                                rig.ClearForearmCradleSupinePartnerMode();
                            rig.SetLateralArmSqueezePress(recMode == HandContactMode.LateralArmSqueeze ? forearmBreastPressM : 0f);
                            rig.ClearJointAngleOverrides();
                            if (!isLegGrab && conformFingersToBreast)
                                rig.SetLiveFingerBreastConform(true, fingerClearM, fingerWristFlexDeg);
                            else
                                rig.ClearLiveFingerBreastConform();
                            if (!isLegGrab && (breastInwardYawDeg > 1e-3f || Mathf.Abs(breastInwardGatherM) > 1e-5f || breastMinSepScale < 0.999f || breastLateralSqueeze > 1e-4f))
                                rig.SetExternalBreastGatherOverride(true, breastInwardGatherM, breastInwardYawDeg, breastMinSepScale, breastLateralSqueeze);
                            else
                                rig.ClearExternalBreastGatherOverride();
                            rig.ResetWeightsImmediate(fitW, fitW, squeeze, liftGain, fitW, underLift);
                            rig.SetInteractionTargets(fitW, fitW, squeeze, liftGain, 10f, fitW, underLift, CleavageSocketMode.Normal);

                            gpz.SetExternalTwoHandBreastGrab(false);
                            gpz.SetExternalUndersideSquishPlane(false);
                            rig.ClearExternalUndersideSquishMirror();
                            if (dentRadiusMm > 1.0f && dentDepthMm > 1.0f)
                                gpz.SetExternalDentOverride(true, dentRadiusMm * 0.001f, dentDepthMm * 0.001f);
                            else
                                gpz.ClearExternalDentOverride();
                            gpz.activeSocketMode = CleavageSocketMode.Normal;
                            gpz.worldPlugTransform = plugRoot.transform;
                            gpz.enableSoftPlugTilt = false;
                            gpz.enableCleavageDent = true;
                            gpz.enableRodShadow = true;

                            // Deep Seiza or W-sitting (girl-sit / petan-zuwari) pose metrics & cache per motion (applied to 03-0..03-6)
                            float origThighAngleDeg = 0f, deepThighAngleDeg = 0f, appliedSeizaDropDeg = 0f;
                            float origKneeIntDeg = 0f, deepKneeIntDeg = 0f;
                            Vector3 seizaHipDelta = Vector3.zero;
                            float seizaKneeDriftMm = 0f, seizaFootDriftMm = 0f;
                            bool wsitCalibrated = false;
                            bool wsitAnchorLocked = false;
                            Vector3 wsitAnchorHipsPos = Vector3.zero;
                            float wsitCachedSignedPitchDeg = 0f;
                            bool hasFrame0UpperPose = false;
                            Quaternion f0HipsRot = Quaternion.identity;
                            Quaternion f0SpineLocal = Quaternion.identity;
                            Quaternion f0ChestLocal = Quaternion.identity;
                            Quaternion f0UChestLocal = Quaternion.identity;
                            Quaternion f0NeckLocal = Quaternion.identity;
                            Quaternion f0HeadWorldRot = Quaternion.identity;
                            bool hasFrame0HeadWorld = false;
                            Quaternion f0LShLocal = Quaternion.identity, f0RShLocal = Quaternion.identity;
                            Quaternion f0LUaLocal = Quaternion.identity, f0RUaLocal = Quaternion.identity;
                            Quaternion f0LLaLocal = Quaternion.identity, f0RLaLocal = Quaternion.identity;
                            float rawClipChestYMin = 0f, rawClipChestYMax = 0f;
                            float rawClipPumpSigMin = 0f, rawClipPumpSigMax = 0f, rawClipPumpSig0 = 0f;
                            float lastStrokeWave = 0f;
                            float lastUpwardPhase01 = 0f;
                            bool isAlternatingLRClip = false;
                            Vector3 cycleMeanPalmChestL = Vector3.zero, cycleMeanPalmChestR = Vector3.zero;

                            float EvalRawClipPumpSignal()
                            {
                                if (mChestT != null && mLLowerArmT != null && mRLowerArmT != null)
                                    return 0.5f * (mChestT.InverseTransformPoint(mLLowerArmT.position).y + mChestT.InverseTransformPoint(mRLowerArmT.position).y);
                                return mChestT != null ? mChestT.position.y : 0f;
                            }

                            Quaternion AverageQuats(List<Quaternion> qs, Quaternion fallback)
                            {
                                if (qs == null || qs.Count == 0) return fallback;
                                Quaternion refQ = qs[0];
                                Vector4 sum = Vector4.zero;
                                for (int i = 0; i < qs.Count; i++)
                                {
                                    Quaternion q = qs[i];
                                    float s = Quaternion.Dot(refQ, q) < 0f ? -1f : 1f;
                                    sum += new Vector4(q.x * s, q.y * s, q.z * s, q.w * s);
                                }
                                float mag = sum.magnitude;
                                return mag > 1e-6f ? new Quaternion(sum.x / mag, sum.y / mag, sum.z / mag, sum.w / mag) : fallback;
                            }

                            void CaptureFrame0UpperPose()
                            {
                                rawClipChestYMin = float.MaxValue;
                                rawClipChestYMax = float.MinValue;
                                rawClipPumpSigMin = float.MaxValue;
                                rawClipPumpSigMax = float.MinValue;
                                isAlternatingLRClip = false;
                                var qHipsList = new List<Quaternion>(24);
                                var qSpineList = new List<Quaternion>(24);
                                var qChestList = new List<Quaternion>(24);
                                var qUChestList = new List<Quaternion>(24);
                                var qNeckList = new List<Quaternion>(24);
                                var qLShList = new List<Quaternion>(24);
                                var qRShList = new List<Quaternion>(24);
                                var qLUaList = new List<Quaternion>(24);
                                var qRUaList = new List<Quaternion>(24);
                                var qLLaList = new List<Quaternion>(24);
                                var qRLaList = new List<Quaternion>(24);
                                float lrSignedMin = float.MaxValue, lrSignedMax = float.MinValue;
                                Transform lHandRef = animator.GetBoneTransform(HumanBodyBones.LeftHand);
                                Transform rHandRef = animator.GetBoneTransform(HumanBodyBones.RightHand);
                                if (clip.length > 1e-4f && mChestT != null)
                                {
                                    for (int si = 0; si < 24; si++)
                                    {
                                        aPlay.SetTime((clip.length * si) / 24.0);
                                        graph.Evaluate(0f);
                                        float cy = mChestT.position.y;
                                        if (cy < rawClipChestYMin) rawClipChestYMin = cy;
                                        if (cy > rawClipChestYMax) rawClipChestYMax = cy;
                                        float pSig = EvalRawClipPumpSignal();
                                        if (pSig < rawClipPumpSigMin) rawClipPumpSigMin = pSig;
                                        if (pSig > rawClipPumpSigMax) rawClipPumpSigMax = pSig;
                                        if (lHandRef != null && rHandRef != null)
                                        {
                                            float sdy = lHandRef.position.y - rHandRef.position.y;
                                            if (sdy < lrSignedMin) lrSignedMin = sdy;
                                            if (sdy > lrSignedMax) lrSignedMax = sdy;
                                        }
                                        if (mHipsT != null) qHipsList.Add(mHipsT.rotation);
                                        if (mSpineT != null) qSpineList.Add(mSpineT.localRotation);
                                        qChestList.Add(mChestT.localRotation);
                                        if (mUChestT != null) qUChestList.Add(mUChestT.localRotation);
                                        if (mNeckT != null) qNeckList.Add(mNeckT.localRotation);
                                        if (mLShoulderT != null) qLShList.Add(mLShoulderT.localRotation);
                                        if (mRShoulderT != null) qRShList.Add(mRShoulderT.localRotation);
                                        if (mLUpperArmT != null) qLUaList.Add(mLUpperArmT.localRotation);
                                        if (mRUpperArmT != null) qRUaList.Add(mRUpperArmT.localRotation);
                                        if (mLLowerArmT != null) qLLaList.Add(mLLowerArmT.localRotation);
                                        if (mRLowerArmT != null) qRLaList.Add(mRLowerArmT.localRotation);
                                    }
                                }
                                aPlay.SetTime(0.0);
                                graph.Evaluate(0f);
                                rawClipPumpSig0 = EvalRawClipPumpSignal();
                                if (mHipsT != null) f0HipsRot = mHipsT.rotation;
                                if (mSpineT != null) f0SpineLocal = mSpineT.localRotation;
                                if (mChestT != null) f0ChestLocal = mChestT.localRotation;
                                if (mUChestT != null) f0UChestLocal = mUChestT.localRotation;
                                if (mNeckT != null) f0NeckLocal = mNeckT.localRotation;
                                if (mLShoulderT != null) f0LShLocal = mLShoulderT.localRotation;
                                if (mRShoulderT != null) f0RShLocal = mRShoulderT.localRotation;
                                if (mLUpperArmT != null) f0LUaLocal = mLUpperArmT.localRotation;
                                if (mRUpperArmT != null) f0RUaLocal = mRUpperArmT.localRotation;
                                if (mLLowerArmT != null) f0LLaLocal = mLLowerArmT.localRotation;
                                if (mRLowerArmT != null) f0RLaLocal = mRLowerArmT.localRotation;

                                // Alternating L/R clips (e.g. 03-4 Alt01) reverse sign of (LeftHand.y - RightHand.y) across the cycle
                                // (whereas crossed-arm ForearmCradleHug keeps RightForearm permanently stacked above LeftForearm in-phase!):
                                if (recMode != HandContactMode.ForearmCradleHug && lrSignedMin < -0.012f && lrSignedMax > 0.012f)
                                {
                                    isAlternatingLRClip = true;
                                    f0HipsRot = AverageQuats(qHipsList, f0HipsRot);
                                    f0SpineLocal = AverageQuats(qSpineList, f0SpineLocal);
                                    f0ChestLocal = AverageQuats(qChestList, f0ChestLocal);
                                    f0UChestLocal = AverageQuats(qUChestList, f0UChestLocal);
                                    f0NeckLocal = AverageQuats(qNeckList, f0NeckLocal);
                                    f0LShLocal = AverageQuats(qLShList, f0LShLocal);
                                    f0RShLocal = AverageQuats(qRShList, f0RShLocal);
                                    f0LUaLocal = AverageQuats(qLUaList, f0LUaLocal);
                                    f0RUaLocal = AverageQuats(qRUaList, f0RUaLocal);
                                    f0LLaLocal = AverageQuats(qLLaList, f0LLaLocal);
                                    f0RLaLocal = AverageQuats(qRLaList, f0RLaLocal);
                                }
                                hasFrame0UpperPose = true;
                            }

                            void ApplyMotionAmpDampingIfEnabled()
                            {
                                if (!hasFrame0UpperPose || isLegGrab) return;
                                // Compute phase-locked fore-aft wave aligned with clip rhythm (forward peak +0.25 near t=0, backward draw -1.75)
                                // For alternating L/R clips (e.g. 03-4 Alt01), hold neutral wave = 0 so Left-UP and Right-UP stay 100% symmetric!
                                if (!isAlternatingLRClip && mChestT != null && rawClipChestYMax > rawClipChestYMin + 1e-4f)
                                {
                                    float s01 = Mathf.Clamp01((mChestT.position.y - rawClipChestYMin) / (rawClipChestYMax - rawClipChestYMin));
                                    lastStrokeWave = Mathf.Lerp(+0.25f, -1.75f, s01);
                                }
                                else
                                {
                                    lastStrokeWave = 0f;
                                }
                                if (!isAlternatingLRClip && rawClipPumpSigMax > rawClipPumpSigMin + 1e-4f)
                                {
                                    float baseLowSig = Mathf.Max(rawClipPumpSigMin, rawClipPumpSig0);
                                    float upDenom = Mathf.Max(0.001f, rawClipPumpSigMax - baseLowSig);
                                    lastUpwardPhase01 = Mathf.Clamp01((EvalRawClipPumpSignal() - baseLowSig) / upDenom);
                                }
                                else
                                {
                                    lastUpwardPhase01 = 0f;
                                }
                                if (recMode == HandContactMode.ForearmCradleHug)
                                    rig.SetForearmCradlePumpPhase(lastUpwardPhase01);
                                float tScale = Mathf.Clamp01(motionTorsoAmpScale);
                                float aScale = Mathf.Clamp01(motionArmAmpScale);
                                float hScale = Mathf.Clamp01(motionHeadAmpScale);
                                if (tScale < 0.999f)
                                {
                                    if (mHipsT != null) mHipsT.rotation = Quaternion.Slerp(f0HipsRot, mHipsT.rotation, tScale);
                                    if (mSpineT != null) mSpineT.localRotation = Quaternion.Slerp(f0SpineLocal, mSpineT.localRotation, tScale);
                                    if (mChestT != null) mChestT.localRotation = Quaternion.Slerp(f0ChestLocal, mChestT.localRotation, tScale);
                                    if (mUChestT != null) mUChestT.localRotation = Quaternion.Slerp(f0UChestLocal, mUChestT.localRotation, tScale);
                                }
                                if (hScale < 0.999f && mNeckT != null)
                                {
                                    mNeckT.localRotation = Quaternion.Slerp(f0NeckLocal, mNeckT.localRotation, hScale);
                                }
                                if (aScale < 0.999f)
                                {
                                    if (mLShoulderT != null) mLShoulderT.localRotation = Quaternion.Slerp(f0LShLocal, mLShoulderT.localRotation, aScale);
                                    if (mRShoulderT != null) mRShoulderT.localRotation = Quaternion.Slerp(f0RShLocal, mRShoulderT.localRotation, aScale);
                                    if (mLUpperArmT != null) mLUpperArmT.localRotation = Quaternion.Slerp(f0LUaLocal, mLUpperArmT.localRotation, aScale);
                                    if (mRUpperArmT != null) mRUpperArmT.localRotation = Quaternion.Slerp(f0RUaLocal, mRUpperArmT.localRotation, aScale);
                                    if (mLLowerArmT != null) mLLowerArmT.localRotation = Quaternion.Slerp(f0LLaLocal, mLLowerArmT.localRotation, aScale);
                                    if (mRLowerArmT != null) mRLowerArmT.localRotation = Quaternion.Slerp(f0RLaLocal, mRLowerArmT.localRotation, aScale);
                                }
                            }

                            void ApplyPostPoseForeAftAndHeadStabilize(bool captureHeadAnchor = false)
                            {
                                if (isLegGrab) return;
                                if (captureHeadAnchor)
                                {
                                    if (mHeadT != null) { f0HeadWorldRot = mHeadT.rotation; hasFrame0HeadWorld = true; }
                                    return;
                                }
                                if (Mathf.Abs(motionForeAftPitchDeg) > 1e-3f)
                                {
                                    float pitchDelta = lastStrokeWave * motionForeAftPitchDeg;
                                    if (mSpineT != null)
                                        mSpineT.rotation = Quaternion.AngleAxis(pitchDelta * 0.35f, Vector3.right) * mSpineT.rotation;
                                    if (mChestT != null)
                                        mChestT.rotation = Quaternion.AngleAxis(pitchDelta * 0.65f, Vector3.right) * mChestT.rotation;
                                }
                                if (Mathf.Abs(motionForeAftBreastSlideM) > 1e-5f)
                                {
                                    float dynSlideM = breastForwardSlideM + lastStrokeWave * motionForeAftBreastSlideM;
                                    ctrl.SetExternalForwardStretch(breastForwardStretch, dynSlideM, breastDroopPitchDeg);
                                }
                                if (hasFrame0HeadWorld && mHeadT != null && motionHeadAmpScale < 0.999f)
                                {
                                    mHeadT.rotation = Quaternion.Slerp(f0HeadWorldRot, mHeadT.rotation, Mathf.Clamp01(motionHeadAmpScale));
                                }
                            }
                            CaptureFrame0UpperPose();
                            float wsitSolvedHipsY = 0.095f;
                            float wsitSolvedKneeY = 0.052f;
                            float wsitSolvedAnkleY = 0.040f;
                            float wsitSolvedPlantarDeg = wsitFootPlantarDeg;

                            void ApplyWSitLegPair(float hipsTargetY, float kneeTargetY, float ankleTargetY, float plantarDeg, float signedTorsoPitchDeg)
                            {
                                Vector3 origHipsPos = mHipsT.position;
                                Vector3 origHipMid = 0.5f * (mLUpperLegT.position + mRUpperLegT.position);
                                mHipsT.position = new Vector3(origHipsPos.x, hipsTargetY, origHipsPos.z);
                                if (Mathf.Abs(signedTorsoPitchDeg) > 0.01f)
                                {
                                    Quaternion qPitch = Quaternion.AngleAxis(signedTorsoPitchDeg, Vector3.right);
                                    mHipsT.rotation = qPitch * mHipsT.rotation;
                                    if (mHeadT != null)
                                        mHeadT.rotation = Quaternion.AngleAxis(-signedTorsoPitchDeg * 0.50f, Vector3.right) * mHeadT.rotation;
                                    Vector3 curHipMid = 0.5f * (mLUpperLegT.position + mRUpperLegT.position);
                                    mHipsT.position += new Vector3(0f, 0f, origHipMid.z - curHipMid.z);
                                }

                                float thighSpreadRad = Mathf.Clamp(wsitThighSpreadDeg, -4f, 45f) * Mathf.Deg2Rad;
                                float thighRollRad = Mathf.Clamp(wsitThighInternalRollDeg, 0f, 85f) * Mathf.Deg2Rad;
                                float shinOutRad = Mathf.Clamp(wsitShinOutDeg, 5f, 75f) * Mathf.Deg2Rad;
                                float shinRollRad = Mathf.Clamp(wsitShinRollDeg, 0f, 92f) * Mathf.Deg2Rad;
                                float plantarRad = Mathf.Clamp(plantarDeg, -15f, 82f) * Mathf.Deg2Rad;

                                void PoseSingleWSitLeg(
                                    Transform uLeg, Transform knee, Transform foot, Transform toes,
                                    Quaternion invUL, Quaternion invLL, Quaternion invFoot, Quaternion restLocalToes,
                                    float thighLen, float shinLen, float side)
                                {
                                    Vector3 H = uLeg.position;
                                    float dyThigh = Mathf.Clamp(kneeTargetY - H.y, -thighLen * 0.80f, thighLen * 0.35f);
                                    float horizThigh = Mathf.Sqrt(Mathf.Max(1e-5f, thighLen * thighLen - dyThigh * dyThigh));
                                    Vector3 thighHoriz = new Vector3(side * Mathf.Sin(thighSpreadRad), 0f, Mathf.Cos(thighSpreadRad));
                                    Vector3 K = H + thighHoriz * horizThigh + new Vector3(0f, dyThigh, 0f);

                                    Vector3 uDown = (K - H).normalized;
                                    Vector3 upPerp = Vector3.ProjectOnPlane(Vector3.up, uDown);
                                    if (upPerp.sqrMagnitude < 1e-5f) upPerp = Vector3.up;
                                    upPerp.Normalize();
                                    Vector3 inPerp = Vector3.ProjectOnPlane(new Vector3(-side, 0f, 0f), uDown);
                                    if (inPerp.sqrMagnitude < 1e-5f) inPerp = new Vector3(-side, 0f, 0f);
                                    inPerp.Normalize();
                                    Vector3 uFwd = (Mathf.Cos(thighRollRad) * upPerp + Mathf.Sin(thighRollRad) * inPerp);
                                    uFwd = Vector3.ProjectOnPlane(uFwd, uDown).normalized;
                                    uLeg.rotation = Quaternion.LookRotation(uFwd, -uDown) * invUL;

                                    Vector3 Kact = knee.position;
                                    float dyShin = Mathf.Clamp(ankleTargetY - Kact.y, -shinLen * 0.65f, shinLen * 0.65f);
                                    float horizShin = Mathf.Sqrt(Mathf.Max(1e-5f, shinLen * shinLen - dyShin * dyShin));
                                    Vector3 shinHoriz = new Vector3(side * Mathf.Sin(shinOutRad), 0f, -Mathf.Cos(shinOutRad));
                                    Vector3 F = Kact + shinHoriz * horizShin + new Vector3(0f, dyShin, 0f);

                                    Vector3 sDown = (F - Kact).normalized;
                                    Vector3 downPerp = Vector3.ProjectOnPlane(Vector3.down, sDown);
                                    if (downPerp.sqrMagnitude < 1e-5f) downPerp = Vector3.down;
                                    downPerp.Normalize();
                                    Vector3 outPerp = Vector3.ProjectOnPlane(new Vector3(side, 0f, 0f), sDown);
                                    if (outPerp.sqrMagnitude < 1e-5f) outPerp = new Vector3(side, 0f, 0f);
                                    outPerp.Normalize();
                                    Vector3 sFwd = (Mathf.Cos(shinRollRad) * downPerp + Mathf.Sin(shinRollRad) * outPerp);
                                    sFwd = Vector3.ProjectOnPlane(sFwd, sDown).normalized;
                                    knee.rotation = Quaternion.LookRotation(sFwd, -sDown) * invLL;

                                    // Natural dorsiflexed/relaxed ankle in shin plane + optional outward yaw, keeping toes flush with floor (no floor poke)
                                    Vector3 footFwdRaw = Mathf.Cos(plantarRad) * sFwd + Mathf.Sin(plantarRad) * sDown;
                                    Vector3 footUpRaw  = Mathf.Cos(plantarRad) * (-sDown) + Mathf.Sin(plantarRad) * sFwd;
                                    if (Mathf.Abs(wsitFootOutDeg) > 1e-3f)
                                    {
                                        // Rotating a backward (-Z) vector outward toward side*X around +Y requires -side*deg
                                        Quaternion qOut = Quaternion.AngleAxis(-side * wsitFootOutDeg, Vector3.up);
                                        footFwdRaw = qOut * footFwdRaw;
                                        footUpRaw  = qOut * footUpRaw;
                                    }
                                    if (footFwdRaw.y < -0.04f)
                                        footFwdRaw.y = -0.04f;
                                    Vector3 footFwd = footFwdRaw.normalized;
                                    Vector3 footUp = Vector3.ProjectOnPlane(footUpRaw, footFwd);
                                    if (footUp.sqrMagnitude < 1e-5f) footUp = sFwd;
                                    footUp.Normalize();
                                    foot.rotation = Quaternion.LookRotation(footFwd, footUp) * invFoot;
                                    if (toes != null)
                                        toes.rotation = foot.rotation * restLocalToes;
                                }

                                PoseSingleWSitLeg(mLUpperLegT, mLKneeT, mLFootT, mLToesT, invRestUL_L, invRestLL_L, invRestFoot_L, restLocalToes_L, mThighLenL, mShinLenL, mLeftSideSign);
                                PoseSingleWSitLeg(mRUpperLegT, mRKneeT, mRFootT, mRToesT, invRestUL_R, invRestLL_R, invRestFoot_R, restLocalToes_R, mThighLenR, mShinLenR, -mLeftSideSign);
                            }

                            void ApplyDeepSeizaIfEnabled(bool recordDiag, bool useLockedWSitAnchor = false)
                            {
                                if (mHipsT == null || mLUpperLegT == null || mRUpperLegT == null || mLKneeT == null || mRKneeT == null || mLFootT == null || mRFootT == null)
                                    return;
                                Vector3 origHipsPos = mHipsT.position;
                                Quaternion origHipsRot = mHipsT.rotation;
                                Quaternion origHeadRot = mHeadT != null ? mHeadT.rotation : Quaternion.identity;
                                Vector3 origUL = mLUpperLegT.position, origUR = mRUpperLegT.position;
                                Vector3 origKL = mLKneeT.position, origKR = mRKneeT.position;
                                Vector3 origFL = mLFootT.position, origFR = mRFootT.position;
                                Quaternion origULRot = mLUpperLegT.rotation, origURRot = mRUpperLegT.rotation;
                                Quaternion origKLRot = mLKneeT.rotation, origKRRot = mRKneeT.rotation;
                                Quaternion origFLRot = mLFootT.rotation, origFRRot = mRFootT.rotation;

                                Vector3 uMid = 0.5f * (origUL + origUR);
                                Vector3 kMid = 0.5f * (origKL + origKR);
                                Vector3 fMid = 0.5f * (origFL + origFR);
                                float curThighDeg = Mathf.Atan2(uMid.y - kMid.y, Mathf.Max(1e-4f, kMid.z - uMid.z)) * Mathf.Rad2Deg;
                                float curKneeInt = Vector3.Angle(uMid - kMid, fMid - kMid);

                                float dropDeg = 0f;
                                float signedTorsoPitchDeg = 0f; // +deg = forward lean (+Z), -deg = backward recline (-Z)
                                if (!isLegGrab)
                                {
                                    if (!useWSit)
                                    {
                                        if (deepSeizaKneeIntDeg >= 0f)
                                            dropDeg = Mathf.Max(0f, curKneeInt - deepSeizaKneeIntDeg);
                                        else if (deepSeizaThighAngleDeg >= 0f)
                                            dropDeg = Mathf.Max(0f, curThighDeg - deepSeizaThighAngleDeg);
                                        else if (deepSeizaDropDeg > 0f)
                                            dropDeg = deepSeizaDropDeg;
                                        dropDeg = Mathf.Clamp(dropDeg, 0f, 45f);
                                    }
                                    if (useLockedWSitAnchor && wsitAnchorLocked)
                                    {
                                        signedTorsoPitchDeg = wsitCachedSignedPitchDeg;
                                    }
                                    else
                                    {
                                        float rawSigned;
                                        if (targetTorsoLeanDeg < 100f && mChestT != null)
                                        {
                                            Vector3 origSpineV = mChestT.position - origHipsPos;
                                            float origLeanDeg = Mathf.Atan2(origSpineV.z, Mathf.Max(1e-4f, origSpineV.y)) * Mathf.Rad2Deg;
                                            rawSigned = targetTorsoLeanDeg - origLeanDeg;
                                        }
                                        else
                                        {
                                            rawSigned = Mathf.Abs(torsoForwardLeanDeg) > 1e-4f ? torsoForwardLeanDeg : -deepSeizaTorsoReclineDeg;
                                        }
                                        signedTorsoPitchDeg = Mathf.Clamp(rawSigned, -25f, 25f);
                                    }
                                }

                                Vector3 hipDelta = Vector3.zero;
                                if (useWSit && !isLegGrab)
                                {
                                    if (!wsitCalibrated && bodySmr != null)
                                    {
                                        float curHipsY = Mathf.Clamp(origHipsPos.y - 0.125f, 0.060f, 0.160f);
                                        float curKneeY = 0.052f;
                                        float curAnkleY = 0.042f;
                                        float curPlantar = wsitFootPlantarDeg;
                                        float targetButtY = -Mathf.Clamp(wsitButtSinkM, 0f, 0.008f);

                                        for (int iter = 0; iter < 7; iter++)
                                        {
                                            mHipsT.position = origHipsPos;
                                            mHipsT.rotation = origHipsRot;
                                            if (mHeadT != null) mHeadT.rotation = origHeadRot;
                                            ApplyWSitLegPair(curHipsY, curKneeY, curAnkleY, curPlantar, signedTorsoPitchDeg);

                                            Vector3[] mv = BakeMilltinaWorldVerts(bodySmr, tmpBake);
                                            float buttMinY = float.MaxValue;
                                            float kneeMinY = float.MaxValue;
                                            float calfMinY = float.MaxValue;
                                            float footMinY = float.MaxValue;
                                            Vector3 kLNow = mLKneeT.position, kRNow = mRKneeT.position;
                                            Vector3 uLNow = mLUpperLegT.position, uRNow = mRUpperLegT.position;
                                            float hipMidZNow = 0.5f * (uLNow.z + uRNow.z);
                                            float kneeMidZNow = 0.5f * (kLNow.z + kRNow.z);
                                            float thighSplitZ = Mathf.Lerp(hipMidZNow, kneeMidZNow, 0.50f);

                                            for (int k = 0; k < millButtVertIdxs.Count; k++)
                                            {
                                                Vector3 p = mv[millButtVertIdxs[k]];
                                                if (p.z <= hipMidZNow + 0.05f && p.y < buttMinY) buttMinY = p.y;
                                            }
                                            for (int k = 0; k < millThighVertIdxs.Count; k++)
                                            {
                                                Vector3 p = mv[millThighVertIdxs[k]];
                                                // Include proximal thigh underside in buttMinY and distal thigh/knee underside in kneeMinY so mid-thigh never sinks below floor
                                                if (p.z <= thighSplitZ)
                                                {
                                                    if (p.y < buttMinY) buttMinY = p.y;
                                                }
                                                else
                                                {
                                                    if (p.y < kneeMinY) kneeMinY = p.y;
                                                }
                                            }
                                            for (int k = 0; k < millLCalfVertIdxs.Count; k++)
                                            {
                                                Vector3 p = mv[millLCalfVertIdxs[k]];
                                                if ((p - kLNow).sqrMagnitude <= 0.075f * 0.075f) { if (p.y < kneeMinY) kneeMinY = p.y; }
                                                else if (p.y < calfMinY) calfMinY = p.y;
                                            }
                                            for (int k = 0; k < millRCalfVertIdxs.Count; k++)
                                            {
                                                Vector3 p = mv[millRCalfVertIdxs[k]];
                                                if ((p - kRNow).sqrMagnitude <= 0.075f * 0.075f) { if (p.y < kneeMinY) kneeMinY = p.y; }
                                                else if (p.y < calfMinY) calfMinY = p.y;
                                            }
                                            for (int k = 0; k < millLFootVertIdxs.Count; k++)
                                                if (mv[millLFootVertIdxs[k]].y < footMinY) footMinY = mv[millLFootVertIdxs[k]].y;
                                            for (int k = 0; k < millRFootVertIdxs.Count; k++)
                                                if (mv[millRFootVertIdxs[k]].y < footMinY) footMinY = mv[millRFootVertIdxs[k]].y;

                                            float errButt = buttMinY < 100f ? (targetButtY - buttMinY) : 0f;
                                            float errKnee = kneeMinY < 100f ? (0.000f - kneeMinY) : 0f;
                                            float shinBot = Mathf.Min(calfMinY, footMinY);
                                            float errAnkle = shinBot < 100f ? (0.000f - shinBot) : 0f;

                                            curHipsY  = Mathf.Clamp(curHipsY  + errButt  * 0.85f, 0.055f, 0.165f);
                                            curKneeY  = Mathf.Clamp(curKneeY  + errKnee  * 0.85f, 0.028f, 0.095f);
                                            curAnkleY = Mathf.Clamp(curAnkleY + errAnkle * 0.85f, 0.022f, 0.090f);

                                            if (Mathf.Abs(errButt) < 0.0012f && Mathf.Abs(errKnee) < 0.0012f && Mathf.Abs(errAnkle) < 0.0015f)
                                                break;
                                        }

                                        wsitSolvedHipsY = curHipsY;
                                        wsitSolvedKneeY = curKneeY;
                                        wsitSolvedAnkleY = curAnkleY;
                                        wsitSolvedPlantarDeg = curPlantar;
                                        wsitAnchorHipsPos = origHipsPos;
                                        wsitCachedSignedPitchDeg = signedTorsoPitchDeg;
                                        wsitAnchorLocked = true;
                                        wsitCalibrated = true;
                                    }

                                    mHipsT.position = (useLockedWSitAnchor && wsitAnchorLocked) ? wsitAnchorHipsPos : origHipsPos;
                                    mHipsT.rotation = origHipsRot;
                                    if (mHeadT != null) mHeadT.rotation = origHeadRot;
                                    float effWSitHipsY = wsitSolvedHipsY + (useLockedWSitAnchor ? (wsitVerticalLiftM * lastUpwardPhase01) : 0f);
                                    ApplyWSitLegPair(effWSitHipsY, wsitSolvedKneeY, wsitSolvedAnkleY, wsitSolvedPlantarDeg, signedTorsoPitchDeg);
                                    if (Mathf.Abs(lumbarFlexDeg) > 1e-3f && mSpineT != null)
                                    {
                                        mSpineT.rotation = Quaternion.AngleAxis(lumbarFlexDeg, Vector3.right) * mSpineT.rotation;
                                        if (mHeadT != null)
                                            mHeadT.rotation = Quaternion.AngleAxis(-lumbarFlexDeg * 0.72f, Vector3.right) * mHeadT.rotation;
                                    }
                                    if (Mathf.Abs(thoracicFlexDeg) > 1e-3f && mChestT != null)
                                    {
                                        if (mUChestT != null)
                                        {
                                            mChestT.rotation = Quaternion.AngleAxis(thoracicFlexDeg * 0.65f, Vector3.right) * mChestT.rotation;
                                            mUChestT.rotation = Quaternion.AngleAxis(thoracicFlexDeg * 0.35f, Vector3.right) * mUChestT.rotation;
                                        }
                                        else
                                        {
                                            mChestT.rotation = Quaternion.AngleAxis(thoracicFlexDeg, Vector3.right) * mChestT.rotation;
                                        }
                                        if (mHeadT != null)
                                            mHeadT.rotation = Quaternion.AngleAxis(-thoracicFlexDeg * 0.72f, Vector3.right) * mHeadT.rotation;
                                    }
                                    hipDelta = mHipsT.position - origHipsPos;
                                }
                                else if (dropDeg > 0.01f || Mathf.Abs(signedTorsoPitchDeg) > 0.01f)
                                {
                                    // Rotate femurs downward around fixed floor knees (-dropDeg around +X lowers Y and shifts Hips/UpperBody backward -Z)
                                    Quaternion qDrop = Quaternion.AngleAxis(-dropDeg, Vector3.right);
                                    Vector3 newUL = origKL + qDrop * (origUL - origKL);
                                    Vector3 newUR = origKR + qDrop * (origUR - origKR);
                                    hipDelta = 0.5f * ((newUL - origUL) + (newUR - origUR));

                                    mHipsT.position += hipDelta;
                                    // Torso forward lean (+deg around +X) or backward recline (-deg around +X) around hip sockets
                                    // while preserving lower-body floor lock (thighs/knees/shins/feet) and counter-balancing head gaze.
                                    if (Mathf.Abs(signedTorsoPitchDeg) > 0.01f)
                                    {
                                        Quaternion qPitch = Quaternion.AngleAxis(signedTorsoPitchDeg, Vector3.right);
                                        mHipsT.rotation = qPitch * mHipsT.rotation;
                                        if (mHeadT != null)
                                            mHeadT.rotation = Quaternion.AngleAxis(-signedTorsoPitchDeg * 0.50f, Vector3.right) * mHeadT.rotation;
                                        // Re-align hip sockets to exact target femur-arc position after Hips rotation
                                        Vector3 postUShift = 0.5f * ((newUL - mLUpperLegT.position) + (newUR - mRUpperLegT.position));
                                        mHipsT.position += postUShift;
                                        hipDelta += postUShift;
                                    }

                                    mLUpperLegT.rotation = qDrop * origULRot;
                                    mRUpperLegT.rotation = qDrop * origURRot;
                                    mLKneeT.rotation = origKLRot;
                                    mRKneeT.rotation = origKRRot;
                                    mLFootT.rotation = origFLRot;
                                    mRFootT.rotation = origFRRot;
                                }

                                if (recordDiag)
                                {
                                    origThighAngleDeg = curThighDeg;
                                    origKneeIntDeg = curKneeInt;
                                    appliedSeizaDropDeg = dropDeg;
                                    seizaHipDelta = hipDelta;
                                    Vector3 uMidAfter = 0.5f * (mLUpperLegT.position + mRUpperLegT.position);
                                    Vector3 kMidAfter = 0.5f * (mLKneeT.position + mRKneeT.position);
                                    Vector3 fMidAfter = 0.5f * (mLFootT.position + mRFootT.position);
                                    deepThighAngleDeg = Mathf.Atan2(uMidAfter.y - kMidAfter.y, Mathf.Max(1e-4f, kMidAfter.z - uMidAfter.z)) * Mathf.Rad2Deg;
                                    float kIntL = Vector3.Angle(mLUpperLegT.position - mLKneeT.position, mLFootT.position - mLKneeT.position);
                                    float kIntR = Vector3.Angle(mRUpperLegT.position - mRKneeT.position, mRFootT.position - mRKneeT.position);
                                    deepKneeIntDeg = useWSit ? 0.5f * (kIntL + kIntR) : Vector3.Angle(uMidAfter - kMidAfter, fMidAfter - kMidAfter);
                                    seizaKneeDriftMm = 0.5f * (Vector3.Distance(mLKneeT.position, origKL) + Vector3.Distance(mRKneeT.position, origKR)) * 1000f;
                                    seizaFootDriftMm = 0.5f * (Vector3.Distance(mLFootT.position, origFL) + Vector3.Distance(mRFootT.position, origFR)) * 1000f;
                                }
                            }

                            // Pre-seed per-side self-grab palm anchors from the exact damped+W-sit 24-sample cycle mean
                            // for alternating L/R clips (e.g. 03-4 Alt01) so each side has exact zero DC stroke bias!
                            if (isAlternatingLRClip && !isLegGrab && clip.length > 1e-4f && mChestT != null)
                            {
                                aPlay.SetTime(0.0);
                                graph.Evaluate(0f);
                                ApplyMotionAmpDampingIfEnabled();
                                ApplyDeepSeizaIfEnabled(false, false);
                                Vector3 palmSumL = Vector3.zero, palmSumR = Vector3.zero;
                                for (int si = 0; si < 24; si++)
                                {
                                    aPlay.SetTime((clip.length * si) / 24.0);
                                    graph.Evaluate(0f);
                                    ApplyMotionAmpDampingIfEnabled();
                                    ApplyDeepSeizaIfEnabled(false, true);
                                    palmSumL += mChestT.InverseTransformPoint(rig.GetLeftPalmWorldPosition());
                                    palmSumR += mChestT.InverseTransformPoint(rig.GetRightPalmWorldPosition());
                                }
                                cycleMeanPalmChestL = palmSumL / 24f;
                                cycleMeanPalmChestR = palmSumR / 24f;
                                ctrl.PreseedSelfGrabPalmAnchors(cycleMeanPalmChestL, cycleMeanPalmChestR);
                            }
                            else if (!isLegGrab && (wsitVerticalLiftM > 1e-5f || forearmVerticalPumpM > 1e-5f) && mChestT != null)
                            {
                                aPlay.SetTime(0.0);
                                graph.Evaluate(0f);
                                lastUpwardPhase01 = 0f;
                                if (recMode == HandContactMode.ForearmCradleHug) rig.SetForearmCradlePumpPhase(0f);
                                ApplyDeepSeizaIfEnabled(false, false);
                                Vector3 anchorL = (recMode == HandContactMode.ForearmCradleHug && mLLowerArmT != null && animator.GetBoneTransform(HumanBodyBones.LeftHand) != null)
                                    ? mChestT.InverseTransformPoint(Vector3.Lerp(mLLowerArmT.position, animator.GetBoneTransform(HumanBodyBones.LeftHand).position, 0.55f))
                                    : mChestT.InverseTransformPoint(rig.GetLeftPalmWorldPosition());
                                Vector3 anchorR = (recMode == HandContactMode.ForearmCradleHug && mRLowerArmT != null && animator.GetBoneTransform(HumanBodyBones.RightHand) != null)
                                    ? mChestT.InverseTransformPoint(Vector3.Lerp(mRLowerArmT.position, animator.GetBoneTransform(HumanBodyBones.RightHand).position, 0.55f))
                                    : mChestT.InverseTransformPoint(rig.GetRightPalmWorldPosition());
                                ctrl.PreseedSelfGrabPalmAnchors(anchorL, anchorR);
                            }

                            // Settle cleanly at t = 0.0 (initial pose)
                            void SettleAtT0(int steps)
                            {
                                for (int w = 0; w < steps; w++)
                                {
                                    aPlay.SetTime(0.0);
                                    graph.Evaluate(0f);
                                    lastUpwardPhase01 = 0f;
                                    if (recMode == HandContactMode.ForearmCradleHug) rig.SetForearmCradlePumpPhase(0f);
                                    if (isAlternatingLRClip) ApplyMotionAmpDampingIfEnabled();
                                    ApplyDeepSeizaIfEnabled(w == steps - 1);
                                    if (!isLegGrab) rig.StepHandFit(dt);
                                    foreach (var sp in springBones)
                                        if (sp != null && sp.isActiveAndEnabled) sp.ManualUpdate(dt);
                                    ctrl.StepSoftBody(dt);
                                    gpz.ApplyGPZContactsToRenderer();
                                }
                            }

                            SettleAtT0(24);

                            float appliedShiftZ = 0f;
                            float appliedArchDeltaDeg = 0f;
                            float solvedTorsoPitchDeg = 0f;
                            var solvedSpineAngles = new SupinePartnerForearmBridgeSolver.GravitySpineAngles();
                            float upperBackFloorMinY = 0f;
                            float flatBackThighGapMm = 999f;
                            int flatBackThighPenVerts = 0;
                            float backAirGapMeanMm = 0f;
                            float backAirGapMaxMm = 0f;
                            float rawWaistGapZMm = 999f;
                            float finalWaistGapZMm = 999f;
                            int waistPenVerts = 0;
                            float solvedLegSpreadDeg = 0f;
                            float solvedKneeFlexDeg = extendedKneeFlexDeg;
                            float solvedHeelTargetY = 0.002f;
                            float partnerLegMinY = 0f;
                            float solvedArmpitOpenDeg = 0f;
                            float armSignedClearMm = 999f;
                            int armSignedPenVerts = 0;
                            float lowerLegSignedClearMm = 999f;
                            int lowerLegSignedPenVerts = 0;

                            Vector3 activePlugBase = refPlugBase;
                            Vector3 activePlugTip = refPlugTip;
                            Vector3 activePlugAxis = refPlugAxis;

                            var pWaistPos = new List<Vector3>(1024);
                            var pWaistNrm = new List<Vector3>(1024);
                            var pClosedPos = new List<Vector3>(8192);
                            var pClosedNrm = new List<Vector3>(8192);

                            if (useExtendedAvoid && bodySmr != null)
                            {
                                Vector3[] mVertsBase = BakeMilltinaWorldVerts(bodySmr, tmpBake);
                                List<int> activeWaistBlockVertIdxs = millTorsoVertIdxs;

                                // Build Milltina's seated thigh+knee+shin vertices & outward normals for exact 3D gravity-drape clearance
                                // (Skipped when -partnerFlatSupine true so partner lies completely flat on floor with zero lumbar arch, allowing buttock overlap into thighs)
                                Vector3[] motionThighSurfaceVerts = Array.Empty<Vector3>();
                                Vector3[] motionThighSurfaceNormals = Array.Empty<Vector3>();
                                if (isFlatBackPlanB && !partnerFlatSupine)
                                {
                                    Vector3[] mNormsRaw = tmpBake.normals;
                                    Matrix4x4 mMat = bodySmr.transform.localToWorldMatrix;
                                    float mHipsZNow = mHipsT != null ? mHipsT.position.z : -0.10f;
                                    var tVertsList = new List<Vector3>(1024);
                                    var tNormsList = new List<Vector3>(1024);
                                    for (int k = 0; k < millLowerLegVertIdxs.Count; k++)
                                    {
                                        int vi = millLowerLegVertIdxs[k];
                                        Vector3 mv = mVertsBase[vi];
                                        if (mv.z < mHipsZNow - 0.08f || mv.z > mHipsZNow + 0.48f) continue;
                                        if (Mathf.Abs(mv.x) > 0.28f || mv.y < 0.005f || mv.y > 0.29f) continue;
                                        if (partnerThighSinkM > 1e-4f)
                                        {
                                            mv.y -= partnerThighSinkM;
                                            if (mv.y < 0.005f) continue;
                                        }
                                        Vector3 mn = (mNormsRaw != null && vi < mNormsRaw.Length)
                                            ? mMat.MultiplyVector(mNormsRaw[vi]).normalized
                                            : Vector3.up;
                                        if (mn.sqrMagnitude < 1e-4f) mn = Vector3.up;
                                        tVertsList.Add(mv);
                                        tNormsList.Add(mn);
                                    }
                                    motionThighSurfaceVerts = tVertsList.ToArray();
                                    motionThighSurfaceNormals = tNormsList.ToArray();
                                }

                                // Stage 1: Compute exact +Z shift (+ gravity-draped relaxed spine if flatBackSoftKnee) so waist clears torso with targetWaistClearM (+3mm)
                                Vector3 wMillRaw = Vector3.zero, wPartRaw = Vector3.zero;
                                if (isFlatBackPlanB)
                                {
                                    solvedSpineAngles = solver.SolveGravityDrapedSpineToThighsAndFloor(
                                        motionThighSurfaceVerts, motionThighSurfaceNormals,
                                        minLegSpreadDeg, 0f, 24f, 0.002f,
                                        out upperBackFloorMinY, out float rawBackGapM, out flatBackThighPenVerts,
                                        out float rawAirMeanM, out float rawAirMaxM, out partnerLegMinY, tmpBake, null, false, partnerMaxPelvisTiltDeg, partnerKneeRollDeg, partnerMaxSpinePitchDeg);
                                    solvedTorsoPitchDeg = solvedSpineAngles.SpineDeg;
                                    BakePartnerSubset(partnerWaistVertIdxs, 1, pWaistPos, pWaistNrm);
                                    float rawGapM = ComputeWaistToTorsoMinGapZ(mVertsBase, activeWaistBlockVertIdxs, pWaistPos, out wMillRaw, out wPartRaw);
                                    rawWaistGapZMm = rawGapM * 1000f;
                                    appliedShiftZ = rawGapM < 100f ? Mathf.Clamp(targetWaistClearM - rawGapM, -0.40f, 0.40f) : 0f;
                                    // Coupled 3-iteration fixed-point solve for (worldShiftZ, gravity-draped 4-joint spine)
                                    for (int fp = 0; fp < 3; fp++)
                                    {
                                        solvedSpineAngles = solver.SolveGravityDrapedSpineToThighsAndFloor(
                                            motionThighSurfaceVerts, motionThighSurfaceNormals,
                                            minLegSpreadDeg, appliedShiftZ, 24f, 0.002f,
                                            out upperBackFloorMinY, out rawBackGapM, out flatBackThighPenVerts,
                                            out rawAirMeanM, out rawAirMaxM, out partnerLegMinY, tmpBake,
                                            fp == 0 ? (SupinePartnerForearmBridgeSolver.GravitySpineAngles?)null : solvedSpineAngles,
                                            fp > 0, partnerMaxPelvisTiltDeg, partnerKneeRollDeg, partnerMaxSpinePitchDeg);
                                        solvedTorsoPitchDeg = solvedSpineAngles.SpineDeg;
                                        BakePartnerSubset(partnerWaistVertIdxs, 1, pWaistPos, pWaistNrm);
                                        float gM = ComputeWaistToTorsoMinGapZ(mVertsBase, activeWaistBlockVertIdxs, pWaistPos, out _, out _);
                                        if (gM < 100f)
                                            appliedShiftZ = Mathf.Clamp(appliedShiftZ + (targetWaistClearM - gM), -0.40f, 0.40f);
                                    }
                                    flatBackThighGapMm = rawBackGapM * 1000f;
                                    backAirGapMeanMm = rawAirMeanM * 1000f;
                                    backAirGapMaxMm = rawAirMaxM * 1000f;
                                }
                                else
                                {
                                    solver.ApplyExtendedLegsPose(minLegSpreadDeg, 0f, extendedKneeFlexDeg, 0.002f, out partnerLegMinY, tmpBake);
                                    BakePartnerSubset(partnerWaistVertIdxs, 1, pWaistPos, pWaistNrm);
                                    float rawGapM = ComputeWaistToTorsoMinGapZ(mVertsBase, activeWaistBlockVertIdxs, pWaistPos, out wMillRaw, out wPartRaw);
                                    rawWaistGapZMm = rawGapM * 1000f;
                                    appliedShiftZ = rawGapM < 100f ? Mathf.Clamp(targetWaistClearM - rawGapM, -0.40f, 0.40f) : 0f;
                                }

                                // Helper: compute exact razor-close shiftZ (and warm-started gravity spine if flatBackSoftKnee) at a given leg pose
                                float SolveExactShiftZAtPose(float spDeg, float kFlex, float hTargetY, Vector3[] millVertsEval, out SupinePartnerForearmBridgeSolver.GravitySpineAngles outAngles)
                                {
                                    float sz = appliedShiftZ;
                                    outAngles = solvedSpineAngles;
                                    for (int iter = 0; iter < 2; iter++)
                                    {
                                        if (isFlatBackPlanB)
                                        {
                                            if (iter == 0)
                                            {
                                                solver.ApplyGravityDrapedExtendedLegsPose(outAngles, spDeg, sz, kFlex, hTargetY, out _, out _, tmpBake, true, partnerKneeRollDeg);
                                            }
                                            else
                                            {
                                                outAngles = solver.SolveGravityDrapedSpineToThighsAndFloor(
                                                    motionThighSurfaceVerts, motionThighSurfaceNormals,
                                                    spDeg, sz, kFlex, hTargetY,
                                                    out _, out _, out _, out _, out _, out _, tmpBake, outAngles, true, partnerMaxPelvisTiltDeg, partnerKneeRollDeg, partnerMaxSpinePitchDeg);
                                            }
                                        }
                                        else
                                        {
                                            solver.ApplyExtendedLegsPose(spDeg, sz, kFlex, hTargetY, out _, tmpBake);
                                        }
                                        BakePartnerSubset(partnerWaistVertIdxs, 1, pWaistPos, pWaistNrm);
                                        float gM = ComputeWaistToTorsoMinGapZ(millVertsEval, activeWaistBlockVertIdxs, pWaistPos, out _, out _);
                                        if (gM < 100f)
                                            sz = Mathf.Clamp(sz + (targetWaistClearM - gM), -0.40f, 0.40f);
                                    }
                                    if (isFlatBackPlanB)
                                    {
                                        outAngles = solver.SolveGravityDrapedSpineToThighsAndFloor(
                                            motionThighSurfaceVerts, motionThighSurfaceNormals,
                                            spDeg, sz, kFlex, hTargetY,
                                            out _, out _, out _, out _, out _, out _, tmpBake, outAngles, true, partnerMaxPelvisTiltDeg, partnerKneeRollDeg, partnerMaxSpinePitchDeg);
                                    }
                                    return sz;
                                }

                                void EvaluateLegPose(
                                    float spDeg,
                                    float shiftZ,
                                    float kFlex,
                                    float hTargetY,
                                    SupinePartnerForearmBridgeSolver.GravitySpineAngles spineAngles,
                                    Vector3[] millVertsEval,
                                    out float aClear, out int aPen,
                                    out float lClear, out int lPen,
                                    out float tmpMinY,
                                    out int wArmIdx, out Vector3 wArmP,
                                    out int wLowIdx, out Vector3 wLowP)
                                {
                                    if (isFlatBackPlanB)
                                        solver.ApplyGravityDrapedExtendedLegsPose(spineAngles, spDeg, shiftZ, kFlex, hTargetY, out _, out tmpMinY, tmpBake, true, partnerKneeRollDeg);
                                    else
                                        solver.ApplyExtendedLegsPose(spDeg, shiftZ, kFlex, hTargetY, out tmpMinY, tmpBake);
                                    BakePartnerFullClosed(2, pClosedPos, pClosedNrm);
                                    EvaluateSignedClearanceAgainstPartner(millVertsEval, millArmVertIdxs, 2, pClosedPos, pClosedNrm, out aClear, out aPen, out wArmIdx, out wArmP);
                                    EvaluateSignedClearanceAgainstPartner(millVertsEval, millLowerLegVertIdxs, 2, pClosedPos, pClosedNrm, out lClear, out lPen, out wLowIdx, out wLowP);
                                }

                                // Build ordered candidate leg poses according to avoidMode:
                                //   - extendedLegs      : ground heels (0.002m), straight knee (6deg), sweep spread
                                //   - extendedOverThigh : Plan A - straight knee (6deg), narrow spread, sweep minimum heel elevation over Milltina's thighs
                                //   - softKneeBend      : Plan B - heels on floor (0.002m, soles NOT flat), narrow spread, sweep minimum gentle knee flex
                                //   - flatBackSoftKnee  : Plan B + straight un-arched back touching BOTH Milltina's thighs & floor (0 deg spine arch!)
                                var legCandidates = new List<(float sp, float flex, float heelY)>();
                                if (isPlanAOverThigh)
                                {
                                    for (float hY = 0.04f; hY <= 0.44f + 0.001f; hY += 0.03f)
                                        for (float spDeg = minLegSpreadDeg; spDeg <= maxLegSpreadDeg + 0.01f; spDeg += 2.0f)
                                            legCandidates.Add((spDeg, extendedKneeFlexDeg, hY));
                                }
                                else if (isPlanBSoftKnee || isFlatBackPlanB)
                                {
                                    float kStart = Mathf.Clamp(extendedKneeFlexDeg, 4f, 12f);
                                    float flexCap = Mathf.Clamp(maxKneeFlexDeg, 16f, 128f);
                                    float spStep = (maxLegSpreadDeg - minLegSpreadDeg) > 22f ? 4.0f : 2.0f;
                                    float kStep = flexCap > 80f ? 6.0f : 4.0f;
                                    for (float kFlex = kStart; kFlex <= flexCap + 0.01f; kFlex += kStep)
                                        for (float spDeg = minLegSpreadDeg; spDeg <= maxLegSpreadDeg + 0.01f; spDeg += spStep)
                                            legCandidates.Add((spDeg, kFlex, 0.002f));
                                }
                                else
                                {
                                    for (float spDeg = minLegSpreadDeg; spDeg <= maxLegSpreadDeg + 0.01f; spDeg += 2.0f)
                                        legCandidates.Add((spDeg, extendedKneeFlexDeg, 0.002f));
                                }

                                // Stage 2: Sweep candidate leg poses ONLY (armpitOpen = 0)
                                float bestSpreadNoArmpit = legCandidates[0].sp;
                                float bestFlexNoArmpit = legCandidates[0].flex;
                                float bestHeelYNoArmpit = legCandidates[0].heelY;
                                float bestShiftZNoArmpit = appliedShiftZ;
                                var bestAnglesNoArmpit = solvedSpineAngles;
                                float bestArmClearNoArmpit = -999f;
                                int bestArmPenNoArmpit = int.MaxValue;
                                float bestLowerClearNoArmpit = -999f;
                                int bestLowerPenNoArmpit = int.MaxValue;
                                bool clearedAllByLegsAlone = false;

                                var validLowerCandidates = new List<(float sp, float flex, float heelY, float sz, SupinePartnerForearmBridgeSolver.GravitySpineAngles angles)>();
                                var sweepLog = new System.Text.StringBuilder();

                                for (int ci = 0; ci < legCandidates.Count; ci++)
                                {
                                    var cand = legCandidates[ci];
                                    float sz = SolveExactShiftZAtPose(cand.sp, cand.flex, cand.heelY, mVertsBase, out var cAngles);
                                    EvaluateLegPose(cand.sp, sz, cand.flex, cand.heelY, cAngles, mVertsBase, out float aClear, out int aPen, out float lClear, out int lPen, out float tmpMinY, out _, out _, out _, out _);
                                    if (diagnoseOnly && (ci % 8 == 0 || ci == legCandidates.Count - 1))
                                    {
                                        sweepLog.AppendFormat(CultureInfo.InvariantCulture, " ({0:F0}d/f{1:F0}/p{2:F1}:A={3:+0;-0}/{4},L={5:+0;-0}/{6})", cand.sp, cand.flex, cAngles.SpineDeg, aClear, aPen, lClear, lPen);
                                    }

                                    bool lowerOk = (lPen == 0 && lClear >= targetLowerClearMm);
                                    bool armOk = (aPen == 0 && aClear >= targetArmClearMm);
                                    if (lowerOk) validLowerCandidates.Add((cand.sp, cand.flex, cand.heelY, sz, cAngles));

                                    bool better = false;
                                    if (prioritizeArmClear)
                                    {
                                        if (aPen < bestArmPenNoArmpit) better = true;
                                        else if (aPen == bestArmPenNoArmpit)
                                        {
                                            bool prevArmOk = (bestArmPenNoArmpit == 0 && bestArmClearNoArmpit >= targetArmClearMm);
                                            if (armOk && !prevArmOk) better = true;
                                            else if (armOk == prevArmOk)
                                            {
                                                if (lPen < bestLowerPenNoArmpit || (lPen == bestLowerPenNoArmpit && lClear > bestLowerClearNoArmpit))
                                                    better = true;
                                            }
                                        }
                                    }
                                    else if (lPen < bestLowerPenNoArmpit) better = true;
                                    else if (lPen == bestLowerPenNoArmpit)
                                    {
                                        bool prevLowerOk = (bestLowerPenNoArmpit == 0 && bestLowerClearNoArmpit >= targetLowerClearMm);
                                        if (lowerOk && !prevLowerOk) better = true;
                                        else if (lowerOk == prevLowerOk)
                                        {
                                            if (aPen < bestArmPenNoArmpit || (aPen == bestArmPenNoArmpit && aClear > bestArmClearNoArmpit))
                                                better = true;
                                        }
                                    }

                                    if (better)
                                    {
                                        bestSpreadNoArmpit = cand.sp;
                                        bestFlexNoArmpit = cand.flex;
                                        bestHeelYNoArmpit = cand.heelY;
                                        bestShiftZNoArmpit = sz;
                                        bestAnglesNoArmpit = cAngles;
                                        bestArmClearNoArmpit = aClear;
                                        bestArmPenNoArmpit = aPen;
                                        bestLowerClearNoArmpit = lClear;
                                        bestLowerPenNoArmpit = lPen;
                                        partnerLegMinY = tmpMinY;
                                    }

                                    if (lowerOk && armOk)
                                    {
                                        bestSpreadNoArmpit = cand.sp;
                                        bestFlexNoArmpit = cand.flex;
                                        bestHeelYNoArmpit = cand.heelY;
                                        bestShiftZNoArmpit = sz;
                                        bestAnglesNoArmpit = cAngles;
                                        bestArmClearNoArmpit = aClear;
                                        bestArmPenNoArmpit = aPen;
                                        bestLowerClearNoArmpit = lClear;
                                        bestLowerPenNoArmpit = lPen;
                                        partnerLegMinY = tmpMinY;
                                        clearedAllByLegsAlone = true;
                                        break;
                                    }
                                }

                                solvedLegSpreadDeg = bestSpreadNoArmpit;
                                solvedKneeFlexDeg = bestFlexNoArmpit;
                                solvedHeelTargetY = bestHeelYNoArmpit;
                                appliedShiftZ = bestShiftZNoArmpit;
                                solvedSpineAngles = bestAnglesNoArmpit;
                                solvedTorsoPitchDeg = solvedSpineAngles.SpineDeg;
                                bool armAlreadyCleared = (bestArmPenNoArmpit == 0 && bestArmClearNoArmpit >= targetArmClearMm);

                                // Stage 3 (Fallback ONLY if legs alone couldn't clear arms!):
                                // Open Milltina's armpits (shoulderElbowPoleOffsetDeg) while keeping partner's legs clear of her lower body.
                                // Never inject elbow-pole twist into ForearmCradleHug (would break elbow-gripping arm fold!).
                                if (!clearedAllByLegsAlone && !armAlreadyCleared && !isLegGrab && recMode != HandContactMode.ForearmCradleHug && maxArmpitOpenDeg > 1f)
                                {
                                    var candidatePoses = new List<(float sp, float flex, float heelY, float sz, SupinePartnerForearmBridgeSolver.GravitySpineAngles angles)>();
                                    candidatePoses.Add((bestSpreadNoArmpit, bestFlexNoArmpit, bestHeelYNoArmpit, bestShiftZNoArmpit, bestAnglesNoArmpit));
                                    if (validLowerCandidates.Count > 0)
                                    {
                                        var firstV = validLowerCandidates[0];
                                        if (Mathf.Abs(firstV.sp - bestSpreadNoArmpit) > 0.5f || Mathf.Abs(firstV.flex - bestFlexNoArmpit) > 0.5f)
                                            candidatePoses.Add(firstV);
                                        var midV = validLowerCandidates[validLowerCandidates.Count / 2];
                                        if (Mathf.Abs(midV.sp - bestSpreadNoArmpit) > 0.5f || Mathf.Abs(midV.flex - bestFlexNoArmpit) > 0.5f)
                                            candidatePoses.Add(midV);
                                        var lastV = validLowerCandidates[validLowerCandidates.Count - 1];
                                        if (Mathf.Abs(lastV.sp - bestSpreadNoArmpit) > 0.5f || Mathf.Abs(lastV.flex - bestFlexNoArmpit) > 0.5f)
                                            candidatePoses.Add(lastV);
                                    }

                                    // Auto-detect which sign of shoulderElbowPoleOffsetDeg widens & raises elbows (opens armpits)
                                    Transform mLElbT = animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
                                    Transform mRElbT = animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
                                    rig.SetJointAngleOverrides(true, rig.wristDorsiflexOffsetDeg, rig.wristYawOffsetDeg, rig.wristRollOffsetDeg, +25f);
                                    SettleAtT0(6);
                                    float posScore = (mLElbT != null && mRElbT != null)
                                        ? Mathf.Abs(mRElbT.position.x - mLElbT.position.x) + 1.5f * (0.5f * (mLElbT.position.y + mRElbT.position.y))
                                        : 0f;
                                    rig.SetJointAngleOverrides(true, rig.wristDorsiflexOffsetDeg, rig.wristYawOffsetDeg, rig.wristRollOffsetDeg, -25f);
                                    SettleAtT0(6);
                                    float negScore = (mLElbT != null && mRElbT != null)
                                        ? Mathf.Abs(mRElbT.position.x - mLElbT.position.x) + 1.5f * (0.5f * (mLElbT.position.y + mRElbT.position.y))
                                        : 0f;
                                    float openSign = (posScore >= negScore) ? +1f : -1f;

                                    float bestComboSpread = solvedLegSpreadDeg;
                                    float bestComboFlex = solvedKneeFlexDeg;
                                    float bestComboHeelY = solvedHeelTargetY;
                                    float bestComboShiftZ = appliedShiftZ;
                                    var bestComboAngles = solvedSpineAngles;
                                    float bestComboOpenDeg = 0f;
                                    float bestComboArmClear = bestArmClearNoArmpit;
                                    int bestComboArmPen = bestArmPenNoArmpit;
                                    bool foundZeroPenCombo = false;

                                    for (float openDeg = 5f; openDeg <= maxArmpitOpenDeg + 0.01f && !foundZeroPenCombo; openDeg += 5f)
                                    {
                                        rig.SetJointAngleOverrides(true, rig.wristDorsiflexOffsetDeg, rig.wristYawOffsetDeg, rig.wristRollOffsetDeg, openSign * openDeg);
                                        SettleAtT0(10);
                                        Vector3[] mVertsArm = BakeMilltinaWorldVerts(bodySmr, tmpBake);

                                        for (int ci = 0; ci < candidatePoses.Count; ci++)
                                        {
                                            var cp = candidatePoses[ci];
                                            float tmpMinY;
                                            if (isFlatBackPlanB)
                                                solver.ApplyGravityDrapedExtendedLegsPose(cp.angles, cp.sp, cp.sz, cp.flex, cp.heelY, out _, out tmpMinY, tmpBake, true, partnerKneeRollDeg);
                                            else
                                                solver.ApplyExtendedLegsPose(cp.sp, cp.sz, cp.flex, cp.heelY, out tmpMinY, tmpBake);
                                            BakePartnerFullClosed(2, pClosedPos, pClosedNrm);
                                            EvaluateSignedClearanceAgainstPartner(mVertsArm, millArmVertIdxs, 2, pClosedPos, pClosedNrm, out float aClear, out int aPen, out _, out _);

                                            if (aPen < bestComboArmPen || (aPen == bestComboArmPen && aClear > bestComboArmClear))
                                            {
                                                bestComboSpread = cp.sp;
                                                bestComboFlex = cp.flex;
                                                bestComboHeelY = cp.heelY;
                                                bestComboShiftZ = cp.sz;
                                                bestComboAngles = cp.angles;
                                                bestComboOpenDeg = openDeg;
                                                bestComboArmClear = aClear;
                                                bestComboArmPen = aPen;
                                                partnerLegMinY = tmpMinY;
                                            }
                                            if (aPen == 0 && aClear >= targetArmClearMm)
                                            {
                                                bestComboSpread = cp.sp;
                                                bestComboFlex = cp.flex;
                                                bestComboHeelY = cp.heelY;
                                                bestComboShiftZ = cp.sz;
                                                bestComboAngles = cp.angles;
                                                bestComboOpenDeg = openDeg;
                                                bestComboArmClear = aClear;
                                                bestComboArmPen = aPen;
                                                partnerLegMinY = tmpMinY;
                                                foundZeroPenCombo = true;
                                                break;
                                            }
                                        }
                                    }

                                    solvedLegSpreadDeg = bestComboSpread;
                                    solvedKneeFlexDeg = bestComboFlex;
                                    solvedHeelTargetY = bestComboHeelY;
                                    appliedShiftZ = bestComboShiftZ;
                                    solvedSpineAngles = bestComboAngles;
                                    solvedTorsoPitchDeg = solvedSpineAngles.SpineDeg;
                                    solvedArmpitOpenDeg = openSign * bestComboOpenDeg;
                                    if (Mathf.Abs(solvedArmpitOpenDeg) > 0.1f)
                                        rig.SetJointAngleOverrides(true, rig.wristDorsiflexOffsetDeg, rig.wristYawOffsetDeg, rig.wristRollOffsetDeg, solvedArmpitOpenDeg);
                                    else
                                        rig.ClearJointAngleOverrides();

                                    // For arched modes only: if cupped Hand_L/R STILL grazes partner's hip/thigh top, gently lower bridge arch (-0.5..-5.0 deg)
                                    if (!isFlatBackPlanB && !foundZeroPenCombo && bestComboArmPen > 0)
                                    {
                                        float savedArmpitOpen = solvedArmpitOpenDeg;
                                        if (Mathf.Abs(savedArmpitOpen) > 0.1f)
                                            rig.SetJointAngleOverrides(true, rig.wristDorsiflexOffsetDeg, rig.wristYawOffsetDeg, rig.wristRollOffsetDeg, savedArmpitOpen);
                                        else
                                            rig.ClearJointAngleOverrides();
                                        SettleAtT0(8);
                                        Vector3[] mVertsHandCheck = BakeMilltinaWorldVerts(bodySmr, tmpBake);
                                        for (float aDelta = -0.5f; aDelta >= -5.01f; aDelta -= 0.5f)
                                        {
                                            float tryZ = bestComboShiftZ;
                                            for (int it = 0; it < 2; it++)
                                            {
                                                solver.ApplyExtendedLegsPose(bestComboSpread, tryZ, bestComboFlex, bestComboHeelY, out _, tmpBake, aDelta);
                                                BakePartnerSubset(partnerWaistVertIdxs, 1, pWaistPos, pWaistNrm);
                                                float gM = ComputeWaistToTorsoMinGapZ(mVertsHandCheck, millTorsoVertIdxs, pWaistPos, out _, out _);
                                                if (gM < 100f) tryZ = Mathf.Max(0f, tryZ + (targetWaistClearM - gM));
                                            }
                                            solver.ApplyExtendedLegsPose(bestComboSpread, tryZ, bestComboFlex, bestComboHeelY, out float tmpMinY, tmpBake, aDelta);
                                            BakePartnerFullClosed(1, pClosedPos, pClosedNrm);
                                            EvaluateSignedClearanceAgainstPartner(mVertsHandCheck, millArmVertIdxs, 1, pClosedPos, pClosedNrm, out float aC, out int aP, out _, out _);
                                            EvaluateSignedClearanceAgainstPartner(mVertsHandCheck, millLowerLegVertIdxs, 2, pClosedPos, pClosedNrm, out float lC, out int lP, out _, out _);
                                            if (aP == 0 && lP == 0 && aC >= 2.5f)
                                            {
                                                appliedShiftZ = tryZ;
                                                appliedArchDeltaDeg = aDelta;
                                                solvedArmpitOpenDeg = savedArmpitOpen;
                                                partnerLegMinY = tmpMinY;
                                                break;
                                            }
                                            if (aP < bestComboArmPen && lP == 0)
                                            {
                                                appliedShiftZ = tryZ;
                                                appliedArchDeltaDeg = aDelta;
                                                solvedArmpitOpenDeg = savedArmpitOpen;
                                                bestComboArmPen = aP;
                                                partnerLegMinY = tmpMinY;
                                            }
                                        }
                                        if (Mathf.Abs(solvedArmpitOpenDeg) > 0.1f)
                                            rig.SetJointAngleOverrides(true, rig.wristDorsiflexOffsetDeg, rig.wristYawOffsetDeg, rig.wristRollOffsetDeg, solvedArmpitOpenDeg);
                                    }
                                }

                                // Apply final solved partner pose & sync plug to partner's live Hips/crotch+3cm + GPZ dent/shadow
                                if (isFlatBackPlanB)
                                {
                                    solvedSpineAngles = solver.SolveGravityDrapedSpineToThighsAndFloor(
                                        motionThighSurfaceVerts, motionThighSurfaceNormals,
                                        solvedLegSpreadDeg, appliedShiftZ, solvedKneeFlexDeg, solvedHeelTargetY,
                                        out upperBackFloorMinY, out float finalBackGapM, out flatBackThighPenVerts,
                                        out float finalAirMeanM, out float finalAirMaxM, out partnerLegMinY,
                                        tmpBake, solvedSpineAngles, false, partnerMaxPelvisTiltDeg, partnerKneeRollDeg, partnerMaxSpinePitchDeg);
                                    solvedTorsoPitchDeg = solvedSpineAngles.SpineDeg;
                                    flatBackThighGapMm = finalBackGapM * 1000f;
                                    backAirGapMeanMm = finalAirMeanM * 1000f;
                                    backAirGapMaxMm = finalAirMaxM * 1000f;
                                    if (pHipsT != null)
                                    {
                                        gpz.GetLiveCleavageSocketWorld(CleavageSocketMode.Normal, out Vector3 cleavPosW, out _);
                                        if (isHipsLocalAnchor)
                                        {
                                            // Legacy pre-0f355f5 plug placement: rigid refPlugLocalInHips anchor + optional headward (+Z) shift + cleavage aim (<= 10 deg when shifted with stretched breasts)
                                            activePlugBase = pHipsT.position + pHipsT.rotation * refPlugLocalInHips;
                                            if (Mathf.Abs(partnerPlugHeadwardShiftM) > 1e-5f)
                                                activePlugBase += Vector3.forward * partnerPlugHeadwardShiftM;
                                            bool hasSpineFlex = Mathf.Abs(thoracicFlexDeg) > 1e-3f || Mathf.Abs(lumbarFlexDeg) > 1e-3f;
                                            Vector3 aimTarget = cleavPosW + Vector3.up * 0.055f
                                                + (hasSpineFlex ? Vector3.zero : (Vector3.forward * partnerPlugHeadwardShiftM));
                                            Vector3 toCleav = aimTarget - activePlugBase;
                                            toCleav.x = 0f;
                                            Vector3 liveAxis = refPlugAxis;
                                            float tiltDeg = 0f;
                                            if (toCleav.sqrMagnitude > 1e-5f)
                                            {
                                                Vector3 dirN = toCleav.normalized;
                                                float angFromUp = Vector3.SignedAngle(Vector3.up, dirN, Vector3.right);
                                                angFromUp = hasSpineFlex
                                                    ? Mathf.Clamp(angFromUp, -10f, 10f)
                                                    : Mathf.Clamp(angFromUp, -28f, 12f);
                                                tiltDeg = angFromUp;
                                                liveAxis = (Quaternion.AngleAxis(angFromUp, Vector3.right) * Vector3.up).normalized;
                                            }
                                            activePlugAxis = liveAxis;
                                            activePlugTip = activePlugBase + liveAxis * refPlugLen;
                                            plugRoot.transform.position = activePlugBase;
                                            plugRoot.transform.rotation = Quaternion.LookRotation(liveAxis, Vector3.forward);
                                            if (diagnoseOnly)
                                            {
                                                float midSkinTopY = -1f;
                                                for (int pi = 0; pi < pClosedPos.Count; pi++)
                                                {
                                                    Vector3 pv = pClosedPos[pi];
                                                    if (Mathf.Abs(pv.x - activePlugBase.x) <= 0.025f && Mathf.Abs(pv.z - activePlugBase.z) <= 0.015f && pv.y > midSkinTopY)
                                                        midSkinTopY = pv.y;
                                                }
                                                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                                    "SEIZA_PARTNER_PLUG[{0}]: Mode={1} HeadShift={15:+0.0;-0.0}cm PlugBase=({2:F4},{3:F4},{4:F4}) MidSkinY={16:F4}m PlugTip=({5:F4},{6:F4},{7:F4}) Axis=({8:F3},{9:F3},{10:F3}) Tilt={11:+0.0;-0.0}deg Cleav=({12:F4},{13:F4},{14:F4})",
                                                    entry.idLabel, partnerPlugAnchorMode,
                                                    activePlugBase.x, activePlugBase.y, activePlugBase.z,
                                                    activePlugTip.x, activePlugTip.y, activePlugTip.z,
                                                    liveAxis.x, liveAxis.y, liveAxis.z, tiltDeg,
                                                    cleavPosW.x, cleavPosW.y, cleavPosW.z,
                                                    partnerPlugHeadwardShiftM * 100f, midSkinTopY));
                                            }
                                        }
                                        else
                                        {
                                            // Measure live midline crotch skin anchor (either crotchUp3cm = CrotchApex.y + offset on front crotch slope, or crotchHeadward3cm = +3cm along pelvisUp)
                                            Vector3 liveCrotchApex, liveSkinAnchor;
                                            if (isCrotchUpAnchor)
                                                solver.MeasureLiveCrotchUpOffset(tmpBake, partnerPlugUpOffsetM, out liveCrotchApex, out liveSkinAnchor);
                                            else
                                                solver.MeasureLiveCrotchPlus3cm(tmpBake, out liveCrotchApex, out liveSkinAnchor);

                                            // Aim plug naturally from live groin anchor toward Milltina's breast cleavage (strictly centered X=0, tilted <= 28 deg from +Y)
                                            Vector3 toCleav = (cleavPosW + Vector3.up * 0.055f) - liveSkinAnchor;
                                            toCleav.x = 0f;
                                            Vector3 liveAxis = refPlugAxis;
                                            float tiltDeg = 0f;
                                            if (toCleav.sqrMagnitude > 1e-5f)
                                            {
                                                Vector3 dirN = toCleav.normalized;
                                                float angFromUp = Vector3.SignedAngle(Vector3.up, dirN, Vector3.right);
                                                angFromUp = Mathf.Clamp(angFromUp, -28f, 12f);
                                                tiltDeg = angFromUp;
                                                liveAxis = (Quaternion.AngleAxis(angFromUp, Vector3.right) * Vector3.up).normalized;
                                            }
                                            // Embed plug root cleanly by plugBaseEmbed along -liveAxis so the cylinder emerges right at liveSkinAnchor (0.0mm gap)
                                            activePlugAxis = liveAxis;
                                            activePlugBase = liveSkinAnchor - liveAxis * Mathf.Max(0f, plugBaseEmbed);
                                            activePlugTip = activePlugBase + liveAxis * refPlugLen;
                                            plugRoot.transform.position = activePlugBase;
                                            plugRoot.transform.rotation = Quaternion.LookRotation(liveAxis, Vector3.forward);
                                            if (diagnoseOnly)
                                            {
                                                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                                    "SEIZA_PARTNER_PLUG[{0}]: Mode={1} CrotchApex=({2:F4},{3:F4},{4:F4}) SkinAnchor=({5:F4},{6:F4},{7:F4}) PlugBase=({8:F4},{9:F4},{10:F4}) PlugTip=({11:F4},{12:F4},{13:F4}) Axis=({14:F3},{15:F3},{16:F3}) Tilt={17:+0.0;-0.0}deg Embed={18:F1}mm Cleav=({19:F4},{20:F4},{21:F4})",
                                                    entry.idLabel, partnerPlugAnchorMode,
                                                    liveCrotchApex.x, liveCrotchApex.y, liveCrotchApex.z,
                                                    liveSkinAnchor.x, liveSkinAnchor.y, liveSkinAnchor.z,
                                                    activePlugBase.x, activePlugBase.y, activePlugBase.z,
                                                    activePlugTip.x, activePlugTip.y, activePlugTip.z,
                                                    liveAxis.x, liveAxis.y, liveAxis.z, tiltDeg, plugBaseEmbed * 1000f,
                                                    cleavPosW.x, cleavPosW.y, cleavPosW.z));
                                            }
                                        }
                                    }
                                }
                                else
                                {
                                    solver.ApplyExtendedLegsPose(solvedLegSpreadDeg, appliedShiftZ, solvedKneeFlexDeg, solvedHeelTargetY, out partnerLegMinY, tmpBake, appliedArchDeltaDeg);
                                    if (Mathf.Abs(appliedArchDeltaDeg) > 1e-3f && pHipsT != null)
                                    {
                                        activePlugBase = pHipsT.position + pHipsT.rotation * refPlugLocalInHips;
                                        Vector3 liveAxis = (pHipsT.rotation * refPlugAxisLocalInHips).normalized;
                                        activePlugAxis = liveAxis;
                                        activePlugTip = activePlugBase + liveAxis * refPlugLen;
                                        plugRoot.transform.position = activePlugBase;
                                        plugRoot.transform.rotation = Quaternion.LookRotation(liveAxis, Vector3.forward);
                                    }
                                    else
                                    {
                                        activePlugAxis = refPlugAxis;
                                        activePlugBase = refPlugBase + new Vector3(0f, 0f, appliedShiftZ);
                                        activePlugTip = refPlugTip + new Vector3(0f, 0f, appliedShiftZ);
                                        plugRoot.transform.position = activePlugBase;
                                        plugRoot.transform.rotation = Quaternion.LookRotation(refPlugAxis, Vector3.forward);
                                    }
                                }
                                SettleAtT0(10);

                                // Final verification measurements against FULL closed partner mesh (stride=1)
                                Vector3[] mVertsFinal = BakeMilltinaWorldVerts(bodySmr, tmpBake);
                                BakePartnerSubset(partnerWaistVertIdxs, 1, pWaistPos, pWaistNrm);
                                finalWaistGapZMm = ComputeWaistToTorsoMinGapZ(mVertsFinal, activeWaistBlockVertIdxs, pWaistPos, out Vector3 wMillFin, out Vector3 wPartFin) * 1000f;
                                waistPenVerts = 0;
                                {
                                    const float xyCell = 0.009f;
                                    var tFrontZ = new Dictionary<long, float>(512);
                                    long PackXY(int gx, int gy) => ((long)(gx + 4096) << 16) | (uint)(gy + 4096);
                                    for (int k = 0; k < activeWaistBlockVertIdxs.Count; k++)
                                    {
                                        Vector3 mv = mVertsFinal[activeWaistBlockVertIdxs[k]];
                                        long key = PackXY(Mathf.RoundToInt(mv.x / xyCell), Mathf.RoundToInt(mv.y / xyCell));
                                        if (!tFrontZ.TryGetValue(key, out float prevZ) || mv.z > prevZ) tFrontZ[key] = mv.z;
                                    }
                                    for (int pi = 0; pi < pWaistPos.Count; pi++)
                                    {
                                        Vector3 pv = pWaistPos[pi];
                                        long key = PackXY(Mathf.RoundToInt(pv.x / xyCell), Mathf.RoundToInt(pv.y / xyCell));
                                        if (tFrontZ.TryGetValue(key, out float mfz) && pv.z < mfz) waistPenVerts++;
                                    }
                                }

                                BakePartnerFullClosed(1, pClosedPos, pClosedNrm);
                                EvaluateSignedClearanceAgainstPartner(mVertsFinal, millArmVertIdxs, 1, pClosedPos, pClosedNrm, out armSignedClearMm, out armSignedPenVerts, out int worstArmIdx, out Vector3 worstArmPartPos);
                                EvaluateSignedClearanceAgainstPartner(mVertsFinal, millLowerLegVertIdxs, 2, pClosedPos, pClosedNrm, out lowerLegSignedClearMm, out lowerLegSignedPenVerts, out int worstLowIdx, out Vector3 worstLowPartPos);

                                if (diagnoseOnly)
                                {
                                    string DominantBoneName(int vi)
                                    {
                                        if (vi < 0 || bodySmr.sharedMesh == null) return "none";
                                        var bw = bodySmr.sharedMesh.boneWeights[vi];
                                        int bIdx = bw.boneIndex0;
                                        return (bIdx >= 0 && bIdx < bodySmr.bones.Length && bodySmr.bones[bIdx] != null) ? bodySmr.bones[bIdx].name : "?";
                                    }
                                    Vector3 wArmM = worstArmIdx >= 0 ? mVertsFinal[worstArmIdx] : Vector3.zero;
                                    Vector3 wLowM = worstLowIdx >= 0 ? mVertsFinal[worstLowIdx] : Vector3.zero;
                                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                        "SEIZA_PARTNER_INIT_DETAIL[{0}]: WaistFin(M=({1:F3},{2:F3},{3:F3}) P=({4:F3},{5:F3},{6:F3})) | WorstArm({7} M=({8:F3},{9:F3},{10:F3}) P=({11:F3},{12:F3},{13:F3})) | WorstLow({14} M=({15:F3},{16:F3},{17:F3}) P=({18:F3},{19:F3},{20:F3})) | Sweep:{21}",
                                        entry.idLabel,
                                        wMillFin.x, wMillFin.y, wMillFin.z, wPartFin.x, wPartFin.y, wPartFin.z,
                                        DominantBoneName(worstArmIdx), wArmM.x, wArmM.y, wArmM.z, worstArmPartPos.x, worstArmPartPos.y, worstArmPartPos.z,
                                        DominantBoneName(worstLowIdx), wLowM.x, wLowM.y, wLowM.z, worstLowPartPos.x, worstLowPartPos.y, worstLowPartPos.z,
                                        sweepLog.ToString()));

                                    // Print Milltina Seiza pose geometry (thigh angle, knee interior, torso lean, hip drop/back-shift, thigh top & lowest Y)
                                    float millMinY = float.MaxValue;
                                    int millMinYIdx = -1;
                                    float millThighTopY = 0f;
                                    for (int mi = 0; mi < mVertsFinal.Length; mi++)
                                    {
                                        if (mVertsFinal[mi].y < millMinY) { millMinY = mVertsFinal[mi].y; millMinYIdx = mi; }
                                    }
                                    for (int k = 0; k < millThighVertIdxs.Count; k++)
                                    {
                                        Vector3 tv = mVertsFinal[millThighVertIdxs[k]];
                                        if (tv.y > millThighTopY && tv.y < 0.30f) millThighTopY = tv.y;
                                    }
                                    Vector3 mSpineVec = (mChestT != null && mHipsT != null) ? (mChestT.position - mHipsT.position) : Vector3.up;
                                    float mTorsoLeanDeg = Mathf.Atan2(mSpineVec.z, Mathf.Max(1e-4f, mSpineVec.y)) * Mathf.Rad2Deg;
                                    Transform mLHandT = animator.GetBoneTransform(HumanBodyBones.LeftHand);
                                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                        "SEIZA_MILLTINA_POSE[{0}]: Style={20} ThighAng({1:F1}->{2:F1}deg Drop={3:F1}deg) KneeInt({4:F1}->{5:F1}deg) TorsoLean={14:F1}deg Hips=({6:F3},{7:F3}) Chest=({15:F3},{16:F3}) HandL=({17:F3},{18:F3}) dHips=({8:+0.0;-0.0},{9:+0.0;-0.0})mm KneeDrift={10:F2}mm FootDrift={11:F2}mm MillMinY={12:F4}m({19}) ThighTopY={13:F1}cm",
                                        entry.idLabel, origThighAngleDeg, deepThighAngleDeg, appliedSeizaDropDeg,
                                        origKneeIntDeg, deepKneeIntDeg,
                                        mHipsT != null ? mHipsT.position.y : 0f, mHipsT != null ? mHipsT.position.z : 0f,
                                        seizaHipDelta.y * 1000f, seizaHipDelta.z * 1000f,
                                        seizaKneeDriftMm, seizaFootDriftMm, millMinY, millThighTopY * 100f,
                                        mTorsoLeanDeg,
                                        mChestT != null ? mChestT.position.y : 0f, mChestT != null ? mChestT.position.z : 0f,
                                        mLHandT != null ? mLHandT.position.y : 0f, mLHandT != null ? mLHandT.position.z : 0f,
                                        DominantBoneName(millMinYIdx),
                                        useWSit ? "wsit" : "seiza"));

                                    if (useWSit)
                                    {
                                        float wButtMinY = float.MaxValue, wThighMinY = float.MaxValue, wCalfMinY = float.MaxValue, wFootMinY = float.MaxValue;
                                        float wFootMaxY = float.MinValue;
                                        foreach (int vi in millButtVertIdxs) if (mVertsFinal[vi].y < wButtMinY) wButtMinY = mVertsFinal[vi].y;
                                        foreach (int vi in millThighVertIdxs) if (mVertsFinal[vi].y < wThighMinY) wThighMinY = mVertsFinal[vi].y;
                                        foreach (int vi in millLCalfVertIdxs) if (mVertsFinal[vi].y < wCalfMinY) wCalfMinY = mVertsFinal[vi].y;
                                        foreach (int vi in millRCalfVertIdxs) if (mVertsFinal[vi].y < wCalfMinY) wCalfMinY = mVertsFinal[vi].y;
                                        foreach (int vi in millLFootVertIdxs) { float yy = mVertsFinal[vi].y; if (yy < wFootMinY) wFootMinY = yy; if (yy > wFootMaxY) wFootMaxY = yy; }
                                        foreach (int vi in millRFootVertIdxs) { float yy = mVertsFinal[vi].y; if (yy < wFootMinY) wFootMinY = yy; if (yy > wFootMaxY) wFootMaxY = yy; }

                                        // Self-penetration diagnostics: L vs R thigh (away from crotch crease) and same-side thigh vs calf (away from knee hinge)
                                        int thighLRPen = 0;
                                        float thighLRMinXGap = 999f;
                                        Vector3 uMidW = 0.5f * (mLUpperLegT.position + mRUpperLegT.position);
                                        for (int a = 0; a < millLThighVertIdxs.Count; a += 2)
                                        {
                                            Vector3 pl = mVertsFinal[millLThighVertIdxs[a]];
                                            if (pl.z < uMidW.z + 0.06f) continue;
                                            float inward = (mLeftSideSign < 0f) ? pl.x : -pl.x;
                                            if (inward > 0.002f) thighLRPen++;
                                            float gap = -inward * 2000f;
                                            if (gap < thighLRMinXGap) thighLRMinXGap = gap;
                                        }

                                        // Same-side thigh vs calf clearance (exclude vertices within 7.5cm of knee joint where skin naturally folds)
                                        int thighCalfPen = 0;
                                        float thighCalfMinDistMm = 999f;
                                        bodySmr.BakeMesh(tmpBake, true);
                                        tmpBake.RecalculateNormals();
                                        Vector3[] mNormFinal = tmpBake.normals;
                                        Matrix4x4 mL2WFinal = bodySmr.transform.localToWorldMatrix;
                                        void CheckThighCalfSide(List<int> thighIdxs, List<int> calfIdxs, Vector3 kneePosW)
                                        {
                                            for (int ci = 0; ci < calfIdxs.Count; ci += 2)
                                            {
                                                Vector3 cv = mVertsFinal[calfIdxs[ci]];
                                                if ((cv - kneePosW).sqrMagnitude < 0.075f * 0.075f) continue;
                                                float bestSq = 0.06f * 0.06f;
                                                int bestTi = -1;
                                                for (int ti = 0; ti < thighIdxs.Count; ti += 2)
                                                {
                                                    int tvi = thighIdxs[ti];
                                                    Vector3 tv = mVertsFinal[tvi];
                                                    if ((tv - kneePosW).sqrMagnitude < 0.075f * 0.075f) continue;
                                                    float sq = (cv - tv).sqrMagnitude;
                                                    if (sq < bestSq) { bestSq = sq; bestTi = tvi; }
                                                }
                                                if (bestTi >= 0)
                                                {
                                                    float d = Mathf.Sqrt(bestSq);
                                                    Vector3 tn = mL2WFinal.MultiplyVector(mNormFinal[bestTi]).normalized;
                                                    float sDot = Vector3.Dot(cv - mVertsFinal[bestTi], tn);
                                                    float smm = (sDot < -0.0015f) ? (sDot * 1000f) : (d * 1000f);
                                                    if (sDot < -0.0020f) thighCalfPen++;
                                                    if (smm < thighCalfMinDistMm) thighCalfMinDistMm = smm;
                                                }
                                            }
                                        }
                                        CheckThighCalfSide(millLThighVertIdxs, millLCalfVertIdxs, mLKneeT.position);
                                        CheckThighCalfSide(millRThighVertIdxs, millRCalfVertIdxs, mRKneeT.position);

                                        Vector3 kLp = mLKneeT.position, fLp = mLFootT.position;
                                        Vector3 tLp = mLToesT != null ? mLToesT.position : fLp;
                                        float ankleAngDeg = mLToesT != null ? Vector3.Angle(kLp - fLp, tLp - fLp) : 0f;
                                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                            "SEIZA_MILLTINA_WSIT[{0}]: MinY(Butt={1:F4} Thigh={2:F4} Calf={3:F4} Foot={4:F4}..{5:F4})m | Solved(HipsY={6:F4} KneeY={7:F4} AnkleY={8:F4} Plantar={9:F1}deg AnkleAng={23:F1}deg) | LJoints(Knee=({10:F3},{11:F3},{12:F3}) Foot=({13:F3},{14:F3},{15:F3}) Toes=({16:F3},{17:F3},{18:F3})) | SelfCheck(ThighLRGap={19:+0.0;-0.0}mm Pen={20} | ThighCalfClear={21:+0.0;-0.0}mm Pen={22})",
                                            entry.idLabel,
                                            wButtMinY, wThighMinY, wCalfMinY, wFootMinY, wFootMaxY,
                                            wsitSolvedHipsY, wsitSolvedKneeY, wsitSolvedAnkleY, wsitSolvedPlantarDeg,
                                            kLp.x, kLp.y, kLp.z, fLp.x, fLp.y, fLp.z, tLp.x, tLp.y, tLp.z,
                                            thighLRMinXGap, thighLRPen, thighCalfMinDistMm, thighCalfPen, ankleAngDeg));
                                    }

                                    // Exact baked-mesh hand/finger-to-breast contact audit (palm, thumb, all 4 fingers)
                                    if (!isLegGrab && bodySmr != null && ctrl.breastLeft != null)
                                    {
                                        bodySmr.BakeMesh(tmpBake, true);
                                        tmpBake.RecalculateNormals();
                                        var bVerts = tmpBake.vertices;
                                        var bNorms = tmpBake.normals;
                                        var bL2W = bodySmr.transform.localToWorldMatrix;
                                        var bBones = bodySmr.bones;
                                        var bBws = bodySmr.sharedMesh.boneWeights;
                                        var bLSet = new HashSet<int>();
                                        var bLTree = new HashSet<Transform>(ctrl.breastLeft.GetComponentsInChildren<Transform>(true));
                                        for (int bi = 0; bi < bBones.Length; bi++)
                                            if (bBones[bi] != null && bLTree.Contains(bBones[bi])) bLSet.Add(bi);
                                        var lBreastPos = new List<Vector3>(512);
                                        var lBreastNrm = new List<Vector3>(512);
                                        float breastMaxZ = -999f;
                                        for (int vi = 0; vi < bBws.Length; vi++)
                                        {
                                            var bw = bBws[vi];
                                            float wb = (bLSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) +
                                                       (bLSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                                                       (bLSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) +
                                                       (bLSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                                            if (wb >= 0.35f)
                                            {
                                                Vector3 pw = bL2W.MultiplyPoint3x4(bVerts[vi]);
                                                Vector3 nw = bL2W.MultiplyVector(bNorms[vi]).normalized;
                                                lBreastPos.Add(pw);
                                                lBreastNrm.Add(nw);
                                                if (pw.z > breastMaxZ) breastMaxZ = pw.z;
                                            }
                                        }
                                        float MeasurePointGapMm(Vector3 ptW, float skinRadM)
                                        {
                                            float bestSq = float.MaxValue;
                                            int bestI = -1;
                                            for (int i = 0; i < lBreastPos.Count; i++)
                                            {
                                                float sq = (ptW - lBreastPos[i]).sqrMagnitude;
                                                if (sq < bestSq) { bestSq = sq; bestI = i; }
                                            }
                                            if (bestI < 0) return 999f;
                                            Vector3 diff = ptW - lBreastPos[bestI];
                                            float sDot = Vector3.Dot(diff, lBreastNrm[bestI]);
                                            float signedM = sDot < 0f ? sDot : Mathf.Sqrt(bestSq);
                                            return (signedM - skinRadM) * 1000f;
                                        }
                                        Transform lh = animator.GetBoneTransform(HumanBodyBones.LeftHand);
                                        Transform lIdxP = animator.GetBoneTransform(HumanBodyBones.LeftIndexProximal);
                                        Transform lIdxI = animator.GetBoneTransform(HumanBodyBones.LeftIndexIntermediate);
                                        Transform lIdxD = animator.GetBoneTransform(HumanBodyBones.LeftIndexDistal);
                                        Transform lMidP = animator.GetBoneTransform(HumanBodyBones.LeftMiddleProximal);
                                        Transform lMidI = animator.GetBoneTransform(HumanBodyBones.LeftMiddleIntermediate);
                                        Transform lMidD = animator.GetBoneTransform(HumanBodyBones.LeftMiddleDistal);
                                        Transform lRngI = animator.GetBoneTransform(HumanBodyBones.LeftRingIntermediate);
                                        Transform lRngD = animator.GetBoneTransform(HumanBodyBones.LeftRingDistal);
                                        Transform lLitI = animator.GetBoneTransform(HumanBodyBones.LeftLittleIntermediate);
                                        Transform lLitD = animator.GetBoneTransform(HumanBodyBones.LeftLittleDistal);
                                        Transform lThD  = animator.GetBoneTransform(HumanBodyBones.LeftThumbDistal);
                                        Vector3 palmMid = (lh != null && lMidP != null) ? Vector3.Lerp(lh.position, lMidP.position, 0.5f) : (lh != null ? lh.position : Vector3.zero);
                                        float TipGap(Transform iT, Transform dT, Vector3 distAxisL)
                                        {
                                            if (iT == null || dT == null) return 999f;
                                            float lenID = Mathf.Max(0.012f, Vector3.Distance(iT.position, dT.position));
                                            Vector3 tip = dT.position + dT.TransformDirection(distAxisL).normalized * (lenID * 0.82f);
                                            return MeasurePointGapMm(tip, 0.0055f);
                                        }
                                        float palmGap = MeasurePointGapMm(palmMid, 0.011f);
                                        float knkGap  = lMidP != null ? MeasurePointGapMm(lMidP.position, 0.009f) : 999f;
                                        float idxTip  = TipGap(lIdxI, lIdxD, lIdxDistAxisL);
                                        float midTip  = TipGap(lMidI, lMidD, lMidDistAxisL);
                                        float rngTip  = TipGap(lRngI, lRngD, lRngDistAxisL);
                                        float litTip  = TipGap(lLitI, lLitD, lLitDistAxisL);
                                        float minJntGap = Mathf.Min(
                                            Mathf.Min(lIdxI != null ? MeasurePointGapMm(lIdxI.position, 0.0075f) : 999f, lIdxD != null ? MeasurePointGapMm(lIdxD.position, 0.0065f) : 999f),
                                            Mathf.Min(
                                                Mathf.Min(lMidI != null ? MeasurePointGapMm(lMidI.position, 0.0075f) : 999f, lMidD != null ? MeasurePointGapMm(lMidD.position, 0.0065f) : 999f),
                                                Mathf.Min(
                                                    Mathf.Min(lRngI != null ? MeasurePointGapMm(lRngI.position, 0.0075f) : 999f, lRngD != null ? MeasurePointGapMm(lRngD.position, 0.0065f) : 999f),
                                                    Mathf.Min(lLitI != null ? MeasurePointGapMm(lLitI.position, 0.0075f) : 999f, lLitD != null ? MeasurePointGapMm(lLitD.position, 0.0065f) : 999f))));
                                        float thmGap  = lThD != null ? MeasurePointGapMm(lThD.position, 0.0065f) : 999f;
                                        Vector3 bs = ctrl.breastLeft.localScale;
                                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                            "SEIZA_HAND_BREAST_FIT[{0}]: BreastScale=({1:F3},{2:F3},{3:F3}) Vol={4:F3} BreastMaxZ={5:F4}m | GapsMm(Palm={6:+0.0;-0.0} Knuckle={7:+0.0;-0.0} MinJnt={8:+0.0;-0.0} IdxTip={9:+0.0;-0.0} MidTip={10:+0.0;-0.0} RngTip={11:+0.0;-0.0} LitTip={12:+0.0;-0.0} Thumb={13:+0.0;-0.0})",
                                            entry.idLabel, bs.x, bs.y, bs.z, bs.x * bs.y * bs.z, breastMaxZ,
                                            palmGap, knkGap, minJntGap, idxTip, midTip, rngTip, litTip, thmGap));
                                        if (lIdxP != null && lIdxI != null && lIdxD != null && lMidP != null && lMidI != null && lMidD != null && lLitI != null && lLitD != null)
                                        {
                                            Transform lLitP = animator.GetBoneTransform(HumanBodyBones.LeftLittleProximal);
                                            Vector3 hFwd = (lMidP.position - lh.position).normalized;
                                            Vector3 hRad = (lIdxP.position - (lLitP != null ? lLitP.position : lMidP.position)).normalized;
                                            float FAng(Vector3 a, Vector3 b)
                                            {
                                                Vector3 pa = Vector3.ProjectOnPlane(a, hRad).normalized;
                                                Vector3 pb = Vector3.ProjectOnPlane(b, hRad).normalized;
                                                return Vector3.SignedAngle(pa, pb, hRad);
                                            }
                                            float iP = FAng(hFwd, lIdxI.position - lIdxP.position);
                                            float iI = FAng(lIdxI.position - lIdxP.position, lIdxD.position - lIdxI.position);
                                            float iD = FAng(lIdxD.position - lIdxI.position, lIdxD.TransformDirection(lIdxDistAxisL));
                                            float mP = FAng(hFwd, lMidI.position - lMidP.position);
                                            float mI = FAng(lMidI.position - lMidP.position, lMidD.position - lMidI.position);
                                            float mD = FAng(lMidD.position - lMidI.position, lMidD.TransformDirection(lMidDistAxisL));
                                            float idxIGap = MeasurePointGapMm(lIdxI.position, 0.0075f);
                                            float idxDGap = MeasurePointGapMm(lIdxD.position, 0.0065f);
                                            float midIGap = MeasurePointGapMm(lMidI.position, 0.0075f);
                                            float midDGap = MeasurePointGapMm(lMidD.position, 0.0065f);
                                            float litIGap = MeasurePointGapMm(lLitI.position, 0.0075f);
                                            float litDGap = MeasurePointGapMm(lLitD.position, 0.0065f);
                                            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                                "SEIZA_HAND_BREAST_FIT[{0}_ANG]: IdxFlex=({1:+0.0;-0.0},{2:+0.0;-0.0},{3:+0.0;-0.0})deg Gaps(I={4:+0.0;-0.0},D={5:+0.0;-0.0},T={6:+0.0;-0.0}) | MidFlex=({7:+0.0;-0.0},{8:+0.0;-0.0},{9:+0.0;-0.0})deg Gaps(I={10:+0.0;-0.0},D={11:+0.0;-0.0},T={12:+0.0;-0.0}) | LitGaps(I={13:+0.0;-0.0},D={14:+0.0;-0.0},T={15:+0.0;-0.0})",
                                                entry.idLabel, iP, iI, iD, idxIGap, idxDGap, idxTip, mP, mI, mD, midIGap, midDGap, midTip, litIGap, litDGap, litTip));
                                        }
                                    }

                                    // Print sagittal side-profile (Z -> Partner underside Y vs Milltina thigh/knee top Y) and partner spine bone positions
                                    Transform pUCh = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.UpperChest);
                                    Transform pNck = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.Neck);
                                    float pHipsZProf = pHipsT != null ? pHipsT.position.z : 0f;
                                    float zProfStart = Mathf.Floor((pHipsZProf - 0.12f) / 0.04f) * 0.04f;
                                    float zProfEnd = zProfStart + 0.60f;
                                    var profSb = new System.Text.StringBuilder();
                                    for (float zc = zProfStart; zc <= zProfEnd + 0.001f; zc += 0.04f)
                                    {
                                        float pMinY = 999f;
                                        for (int pi = 0; pi < pClosedPos.Count; pi++)
                                        {
                                            Vector3 pv = pClosedPos[pi];
                                            if (Mathf.Abs(pv.z - zc) <= 0.02f && Mathf.Abs(pv.x) <= 0.16f && pv.y < pMinY)
                                                pMinY = pv.y;
                                        }
                                        float mMaxY = -1f;
                                        for (int ti = 0; ti < motionThighSurfaceVerts.Length; ti++)
                                        {
                                            Vector3 tv = motionThighSurfaceVerts[ti];
                                            if (Mathf.Abs(tv.z - zc) <= 0.02f && Mathf.Abs(tv.x) <= 0.18f && tv.y > mMaxY)
                                                mMaxY = tv.y;
                                        }
                                        if (pMinY < 900f || mMaxY > 0f)
                                            profSb.AppendFormat(CultureInfo.InvariantCulture, " z={0:+0.00;-0.00}(P={1}/M={2})",
                                                zc,
                                                pMinY < 900f ? (pMinY * 100f).ToString("F1", CultureInfo.InvariantCulture) : "-",
                                                mMaxY > 0f ? (mMaxY * 100f).ToString("F1", CultureInfo.InvariantCulture) : "-");
                                    }
                                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                        "SEIZA_PARTNER_PROFILE[{0}]: Angles(H={13:F1} S={14:F1} C={15:F1} U={16:F1} PelvisTilt={20:F1}) AirGap(avg={17:F1}mm max={18:F1}mm Pen={19}) Bones(Hips=({1:F3},{2:F3}) Spine=({3:F3},{4:F3}) Chest=({5:F3},{6:F3}) UCh=({7:F3},{8:F3}) Neck=({9:F3},{10:F3}) M_KneeZ={11:F3}) | SideProfile_cm:{12}",
                                        entry.idLabel,
                                        pHipsT != null ? pHipsT.position.z : 0f, pHipsT != null ? pHipsT.position.y : 0f,
                                        pSpineT != null ? pSpineT.position.z : 0f, pSpineT != null ? pSpineT.position.y : 0f,
                                        pChestT != null ? pChestT.position.z : 0f, pChestT != null ? pChestT.position.y : 0f,
                                        pUCh != null ? pUCh.position.z : 0f, pUCh != null ? pUCh.position.y : 0f,
                                        pNck != null ? pNck.position.z : 0f, pNck != null ? pNck.position.y : 0f,
                                        mLKneeT != null ? mLKneeT.position.z : 0f,
                                        profSb.ToString(),
                                        solvedSpineAngles.HipsDeg, solvedSpineAngles.SpineDeg, solvedSpineAngles.ChestDeg, solvedSpineAngles.UpperChestDeg,
                                        backAirGapMeanMm, backAirGapMaxMm, flatBackThighPenVerts,
                                        solvedSpineAngles.HipsDeg - solver.NativeHipsPitchDeg));
                                }
                            }
                            else
                            {
                                solver.ApplyLowestPose();
                                plugRoot.transform.position = refPlugBase;
                                gpz.ApplyGPZContactsToRenderer();
                            }

                            // Compute live alignment & clearance diagnostics at t = 0.0
                            gpz.GetLiveCleavageSocketWorld(CleavageSocketMode.Normal, out Vector3 sPos, out Vector3 sDir);
                            Vector3 sockDeltaMm = (sPos - activePlugBase) * 1000f;
                            float projAlongPlug = Vector3.Dot(sPos - activePlugBase, activePlugAxis);
                            Vector3 closestOnRay = activePlugBase + activePlugAxis * projAlongPlug;
                            float plugLatDistMm = Vector3.Distance(sPos, closestOnRay) * 1000f;
                            float plugDepthMm = Vector3.Dot(activePlugTip - sPos, activePlugAxis) * 1000f;
                            bool dentActive = gpz.LastDentActive;

                            float buttToThighGapMm = 999f;
                            float midThighTopY = 0f;
                            float armToPartnerMinMm = useExtendedAvoid ? armSignedClearMm : 999f;
                            int armInPartnerThighVerts = useExtendedAvoid ? armSignedPenVerts : 0;

                            if (bodySmr != null)
                            {
                                var mVerts = BakeMilltinaWorldVerts(bodySmr, tmpBake);

                                // Build Milltina seated thigh top height grid for this motion at t = 0.0 (relative to live Hips Z)
                                float mHipsZGrid = mHipsT != null ? mHipsT.position.z : -0.10f;
                                var thighGrid = new Dictionary<long, float>(256);
                                for (int k = 0; k < millThighVertIdxs.Count; k++)
                                {
                                    Vector3 v = mVerts[millThighVertIdxs[k]];
                                    if (v.z < mHipsZGrid - 0.18f || v.z > mHipsZGrid + 0.45f || Mathf.Abs(v.x) > 0.24f || v.y < 0.015f || v.y > 0.28f) continue;
                                    if (v.z >= activePlugBase.z - 0.02f && v.z <= activePlugBase.z + 0.05f && v.y > midThighTopY) midThighTopY = v.y;
                                    int gx = Mathf.RoundToInt(v.x / 0.014f);
                                    int gz = Mathf.RoundToInt(v.z / 0.014f);
                                    long key = ((long)gx << 32) ^ (uint)gz;
                                    if (!thighGrid.TryGetValue(key, out float prevY) || v.y > prevY)
                                        thighGrid[key] = v.y;
                                }

                                // Live partner butt vertices (shifted if avoidMode == extendedLegs)
                                var liveButtVerts = new List<Vector3>(1024);
                                if (useExtendedAvoid)
                                {
                                    var dummyNrm = new List<Vector3>(1024);
                                    BakePartnerSubset(partnerWaistVertIdxs, 1, liveButtVerts, dummyNrm);
                                }
                                else
                                {
                                    liveButtVerts.AddRange(partnerButtVerts);
                                }

                                for (int bi = 0; bi < liveButtVerts.Count; bi++)
                                {
                                    Vector3 pb = liveButtVerts[bi];
                                    if (pb.y > 0.26f) continue;
                                    int gx = Mathf.RoundToInt(pb.x / 0.014f);
                                    int gz = Mathf.RoundToInt(pb.z / 0.014f);
                                    long key = ((long)gx << 32) ^ (uint)gz;
                                    if (thighGrid.TryGetValue(key, out float ty))
                                    {
                                        float gapMm = (pb.y - ty) * 1000f;
                                        if (gapMm < buttToThighGapMm) buttToThighGapMm = gapMm;
                                    }
                                }

                                if (!useExtendedAvoid)
                                {
                                    for (int ai = 0; ai < millForearmVertIdxs.Count; ai += 2)
                                    {
                                        Vector3 av = mVerts[millForearmVertIdxs[ai]];
                                        if (pLUL != null && pLLL != null && DistPointToSegment(av, pLUL.position, pLLL.position) < pThighRad - 0.004f)
                                            armInPartnerThighVerts++;
                                        else if (pRUL != null && pRLL != null && DistPointToSegment(av, pRUL.position, pRLL.position) < pThighRad - 0.004f)
                                            armInPartnerThighVerts++;

                                        for (int pi = 0; pi < partnerAllLowerVerts.Count; pi += 2)
                                        {
                                            float dMm = Vector3.Distance(av, partnerAllLowerVerts[pi]) * 1000f;
                                            if (dMm < armToPartnerMinMm) armToPartnerMinMm = dMm;
                                        }
                                    }
                                }
                            }

                            Vector3 hipsP = mHipsT != null ? mHipsT.position : Vector3.zero;
                            Vector3 chestP = mChestT != null ? mChestT.position : Vector3.zero;
                            string outPngNorm = "";
                            long pngBytes = 0;
                            string outMp4Norm = "";
                            long mp4Bytes = 0;

                            // Exact baked-mesh L<->R breast cleavage contact & inter-penetration audit (Chest-local 2D YZ grid)
                            void MeasureBreastCleavage(
                                Vector3[] mVertsW,
                                out float worstMinMm,
                                out float rootMinMm,
                                out float midMinMm,
                                out float frontMinMm,
                                out int crossVerts,
                                out int adhereBins,
                                out int overlapBins)
                            {
                                worstMinMm = 999f; rootMinMm = 999f; midMinMm = 999f; frontMinMm = 999f;
                                crossVerts = 0; adhereBins = 0; overlapBins = 0;
                                if (mVertsW == null || mChestT == null || ctrl.breastLeft == null || ctrl.breastRight == null ||
                                    millLBreastVertIdxs.Count == 0 || millRBreastVertIdxs.Count == 0)
                                    return;

                                Vector3 cpLRoot = mChestT.InverseTransformPoint(ctrl.breastLeft.position);
                                Vector3 cpRRoot = mChestT.InverseTransformPoint(ctrl.breastRight.position);
                                float bRootZ = 0.5f * (cpLRoot.z + cpRRoot.z);
                                float bRootY = 0.5f * (cpLRoot.y + cpRRoot.y);
                                // Normalize X so Left breast is always < 0 and Right breast is always > 0
                                float xNormSign = (cpLRoot.x < cpRRoot.x) ? 1f : -1f;

                                float bMinZ = float.MaxValue, bMaxZ = float.MinValue;
                                for (int i = 0; i < millLBreastVertIdxs.Count; i++)
                                {
                                    float cz = mChestT.InverseTransformPoint(mVertsW[millLBreastVertIdxs[i]]).z;
                                    if (cz < bMinZ) bMinZ = cz;
                                    if (cz > bMaxZ) bMaxZ = cz;
                                }
                                float bSpanZ = Mathf.Max(0.06f, bMaxZ - bMinZ);
                                const int NY = 24;
                                const int NZ = 24;
                                const float dy = 0.012f;
                                const float dz = 0.012f;
                                float y0 = bRootY - 0.14f;
                                float z0 = bMinZ - 0.01f;
                                float[,] maxLX = new float[NY, NZ];
                                float[,] minRX = new float[NY, NZ];
                                for (int iy = 0; iy < NY; iy++)
                                    for (int iz = 0; iz < NZ; iz++)
                                    {
                                        maxLX[iy, iz] = -999f;
                                        minRX[iy, iz] = 999f;
                                    }

                                float crossZLo = bMinZ + bSpanZ * 0.22f;
                                float midZLo = bMinZ + bSpanZ * 0.30f;
                                float midZHi = bMinZ + bSpanZ * 0.65f;
                                float frontZLo = bMinZ + bSpanZ * 0.65f;

                                for (int i = 0; i < millLBreastVertIdxs.Count; i++)
                                {
                                    Vector3 cp = mChestT.InverseTransformPoint(mVertsW[millLBreastVertIdxs[i]]);
                                    float sx = cp.x * xNormSign;
                                    if (cp.z >= crossZLo && sx > 0.0005f) crossVerts++;
                                    int iy = Mathf.FloorToInt((cp.y - y0) / dy);
                                    int iz = Mathf.FloorToInt((cp.z - z0) / dz);
                                    if (iy >= 0 && iy < NY && iz >= 0 && iz < NZ && sx > maxLX[iy, iz])
                                        maxLX[iy, iz] = sx;
                                }
                                for (int i = 0; i < millRBreastVertIdxs.Count; i++)
                                {
                                    Vector3 cp = mChestT.InverseTransformPoint(mVertsW[millRBreastVertIdxs[i]]);
                                    float sx = cp.x * xNormSign;
                                    if (cp.z >= crossZLo && sx < -0.0005f) crossVerts++;
                                    int iy = Mathf.FloorToInt((cp.y - y0) / dy);
                                    int iz = Mathf.FloorToInt((cp.z - z0) / dz);
                                    if (iy >= 0 && iy < NY && iz >= 0 && iz < NZ && sx < minRX[iy, iz])
                                        minRX[iy, iz] = sx;
                                }

                                for (int iy = 0; iy < NY; iy++)
                                {
                                    for (int iz = 0; iz < NZ; iz++)
                                    {
                                        if (maxLX[iy, iz] <= -900f || minRX[iy, iz] >= 900f) continue;
                                        float binZ = z0 + (iz + 0.5f) * dz;
                                        float gMm = (minRX[iy, iz] - maxLX[iy, iz]) * 1000f;
                                        if (binZ >= crossZLo && gMm < worstMinMm) worstMinMm = gMm;
                                        if (binZ >= bMinZ && binZ < midZLo && gMm < rootMinMm) rootMinMm = gMm;
                                        if (binZ >= midZLo && binZ < midZHi && gMm < midMinMm) midMinMm = gMm;
                                        if (binZ >= frontZLo && gMm < frontMinMm) frontMinMm = gMm;
                                        if (binZ >= crossZLo)
                                        {
                                            if (gMm >= -0.3f && gMm <= 4.5f) adhereBins++;
                                            if (gMm < -0.5f) overlapBins++;
                                        }
                                    }
                                }
                            }

                            float cleavWorstMm = 999f, cleavRootMm = 999f, cleavMidMm = 999f, cleavFrontMm = 999f;
                            int cleavCrossVerts = 0, cleavAdhereBins = 0, cleavOverlapBins = 0;
                            if (bodySmr != null)
                            {
                                var mVertsCleav = BakeMilltinaWorldVerts(bodySmr, tmpBake);
                                MeasureBreastCleavage(mVertsCleav, out cleavWorstMm, out cleavRootMm, out cleavMidMm, out cleavFrontMm,
                                    out cleavCrossVerts, out cleavAdhereBins, out cleavOverlapBins);
                                if (diagnoseOnly && recMode == HandContactMode.ForearmCradleHug)
                                {
                                    Transform lhT = animator.GetBoneTransform(HumanBodyBones.LeftHand);
                                    Transform rhT = animator.GetBoneTransform(HumanBodyBones.RightHand);
                                    float rGripCm = (rhT != null && mLLowerArmT != null) ? Vector3.Distance(rhT.position, mLLowerArmT.position) * 100f : 99f;
                                    float lGripCm = (lhT != null && mRLowerArmT != null) ? Vector3.Distance(lhT.position, mRLowerArmT.position) * 100f : 99f;
                                    string worstArmStr = "none";
                                    if (pClosedPos.Count > 0)
                                    {
                                        EvaluateSignedClearanceAgainstPartner(mVertsCleav, millArmVertIdxs, 1, pClosedPos, pClosedNrm, out _, out _, out _, out Vector3 wAPos);
                                        Transform[] aBs = new[] { mLUpperArmT, mLLowerArmT, lhT, mRUpperArmT, mRLowerArmT, rhT };
                                        float bd = float.MaxValue; string bn = "?";
                                        for (int ai = 0; ai < aBs.Length; ai++) { if (aBs[ai] == null) continue; float d = Vector3.Distance(wAPos, aBs[ai].position); if (d < bd) { bd = d; bn = aBs[ai].name; } }
                                        worstArmStr = $"{bn}@{wAPos.x:F3},{wAPos.y:F3},{wAPos.z:F3}";
                                    }
                                    float bBotMinY = 999f, bTopMaxY = -999f, bFrontMaxZ = -999f;
                                    for (int bi = 0; bi < millBreastAllVertIdxs.Count; bi++)
                                    {
                                        Vector3 bv = mVertsCleav[millBreastAllVertIdxs[bi]];
                                        if (bv.y < bBotMinY) bBotMinY = bv.y;
                                        if (bv.y > bTopMaxY) bTopMaxY = bv.y;
                                        if (bv.z > bFrontMaxZ) bFrontMaxZ = bv.z;
                                    }
                                    // Exact skinned-mesh self-penetration check: Left Hand vs Right Arm, Right Hand vs Left Arm, & Forearms vs Breasts
                                    float lhToRArmMm = 999f, rhToLArmMm = 999f, foreToBreastMm = 999f;
                                    int lhToRArmPen = 0, rhToLArmPen = 0, foreToBreastPen = 0;
                                    {
                                        bodySmr.BakeMesh(tmpBake, true);
                                        tmpBake.RecalculateNormals();
                                        var bvv = tmpBake.vertices;
                                        var bnn = tmpBake.normals;
                                        var bl2w = bodySmr.transform.localToWorldMatrix;
                                        var rArmPos = new List<Vector3>(millRArmNoHandVertIdxs.Count);
                                        var rArmNrm = new List<Vector3>(millRArmNoHandVertIdxs.Count);
                                        for (int k = 0; k < millRArmNoHandVertIdxs.Count; k++)
                                        {
                                            int vi = millRArmNoHandVertIdxs[k];
                                            rArmPos.Add(bl2w.MultiplyPoint3x4(bvv[vi]));
                                            Vector3 wn = bl2w.MultiplyVector(bnn[vi]);
                                            rArmNrm.Add(wn.sqrMagnitude > 1e-8f ? wn.normalized : Vector3.up);
                                        }
                                        var lArmPos = new List<Vector3>(millLArmNoHandVertIdxs.Count);
                                        var lArmNrm = new List<Vector3>(millLArmNoHandVertIdxs.Count);
                                        for (int k = 0; k < millLArmNoHandVertIdxs.Count; k++)
                                        {
                                            int vi = millLArmNoHandVertIdxs[k];
                                            lArmPos.Add(bl2w.MultiplyPoint3x4(bvv[vi]));
                                            Vector3 wn = bl2w.MultiplyVector(bnn[vi]);
                                            lArmNrm.Add(wn.sqrMagnitude > 1e-8f ? wn.normalized : Vector3.up);
                                        }
                                        var brPos = new List<Vector3>(millBreastAllVertIdxs.Count);
                                        var brNrm = new List<Vector3>(millBreastAllVertIdxs.Count);
                                        for (int k = 0; k < millBreastAllVertIdxs.Count; k++)
                                        {
                                            int vi = millBreastAllVertIdxs[k];
                                            brPos.Add(bl2w.MultiplyPoint3x4(bvv[vi]));
                                            Vector3 wn = bl2w.MultiplyVector(bnn[vi]);
                                            brNrm.Add(wn.sqrMagnitude > 1e-8f ? wn.normalized : Vector3.up);
                                        }
                                        EvaluateSignedClearanceAgainstPartner(mVertsCleav, millLHandAllVertIdxs, 1, rArmPos, rArmNrm, out lhToRArmMm, out lhToRArmPen, out int worstLHIdx, out Vector3 worstLHPos);
                                        EvaluateSignedClearanceAgainstPartner(mVertsCleav, millRHandAllVertIdxs, 1, lArmPos, lArmNrm, out rhToLArmMm, out rhToLArmPen, out int worstRHIdx, out Vector3 worstRHPos);
                                        EvaluateSignedClearanceAgainstPartner(mVertsCleav, millForearmVertIdxs,  1, brPos,   brNrm,   out foreToBreastMm, out foreToBreastPen, out _, out _);

                                        // Per-bone breakdown (Palm, ThumbDist, 4 Finger Distals) against opposite arm exact baked skin!
                                        float EvalPtGapMm(Vector3 p, float radM, List<Vector3> oppPos, List<Vector3> oppNrm)
                                        {
                                            if (oppPos.Count == 0) return 99f;
                                            float bestSq = float.MaxValue; int bestI = 0;
                                            for (int oi = 0; oi < oppPos.Count; oi++)
                                            {
                                                float d2 = (p - oppPos[oi]).sqrMagnitude;
                                                if (d2 < bestSq) { bestSq = d2; bestI = oi; }
                                            }
                                            float sDot = Vector3.Dot(p - oppPos[bestI], oppNrm[bestI]);
                                            float signedM = sDot < 0f ? sDot : Mathf.Sqrt(bestSq);
                                            return (signedM - radM) * 1000f;
                                        }
                                        string EvalHandBreakdown(bool leftHand, List<Vector3> oppPos, List<Vector3> oppNrm)
                                        {
                                            Transform pT = animator.GetBoneTransform(leftHand ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
                                            Transform thT = animator.GetBoneTransform(leftHand ? HumanBodyBones.LeftThumbDistal : HumanBodyBones.RightThumbDistal);
                                            HumanBodyBones[] dBs = leftHand
                                                ? new[] { HumanBodyBones.LeftIndexDistal, HumanBodyBones.LeftMiddleDistal, HumanBodyBones.LeftRingDistal, HumanBodyBones.LeftLittleDistal }
                                                : new[] { HumanBodyBones.RightIndexDistal, HumanBodyBones.RightMiddleDistal, HumanBodyBones.RightRingDistal, HumanBodyBones.RightLittleDistal };
                                            Vector3 palmP = leftHand ? rig.GetLeftPalmWorldPosition() : rig.GetRightPalmWorldPosition();
                                            float gPalm = EvalPtGapMm(palmP, 0.008f, oppPos, oppNrm);
                                            float gTh = thT != null ? EvalPtGapMm(thT.position, 0.007f, oppPos, oppNrm) : 99f;
                                            float[] gF = new float[4];
                                            for (int fi = 0; fi < 4; fi++)
                                            {
                                                Transform bt = animator.GetBoneTransform(dBs[fi]);
                                                gF[fi] = bt != null ? EvalPtGapMm(bt.position, 0.007f, oppPos, oppNrm) : 99f;
                                            }
                                            return string.Format(CultureInfo.InvariantCulture, "Palm={0:+0.0;-0.0} Th={1:+0.0;-0.0} F=({2:+0.0;-0.0},{3:+0.0;-0.0},{4:+0.0;-0.0},{5:+0.0;-0.0})mm",
                                                gPalm, gTh, gF[0], gF[1], gF[2], gF[3]);
                                        }
                                        string lBreak = EvalHandBreakdown(true,  rArmPos, rArmNrm);
                                        string rBreak = EvalHandBreakdown(false, lArmPos, lArmNrm);
                                        var dbBones = bodySmr.bones;
                                        var dbBws = bodySmr.sharedMesh.boneWeights;
                                        string HandBoneOf(int vi) => (vi >= 0 && vi < dbBws.Length && dbBws[vi].boneIndex0 < dbBones.Length && dbBones[dbBws[vi].boneIndex0] != null) ? dbBones[dbBws[vi].boneIndex0].name : "none";
                                        string EvalMeshRegionBreakdown(List<int> handAllIdxs, bool leftH, List<Vector3> oppPos, List<Vector3> oppNrm)
                                        {
                                            Transform bHand = animator.GetBoneTransform(leftH ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
                                            Transform[] bTh = new[] {
                                                animator.GetBoneTransform(leftH ? HumanBodyBones.LeftThumbIntermediate : HumanBodyBones.RightThumbIntermediate),
                                                animator.GetBoneTransform(leftH ? HumanBodyBones.LeftThumbDistal : HumanBodyBones.RightThumbDistal)
                                            };
                                            HumanBodyBones[,] fGrid = leftH
                                                ? new[,] {
                                                    { HumanBodyBones.LeftIndexProximal, HumanBodyBones.LeftIndexIntermediate, HumanBodyBones.LeftIndexDistal },
                                                    { HumanBodyBones.LeftMiddleProximal, HumanBodyBones.LeftMiddleIntermediate, HumanBodyBones.LeftMiddleDistal },
                                                    { HumanBodyBones.LeftRingProximal, HumanBodyBones.LeftRingIntermediate, HumanBodyBones.LeftRingDistal },
                                                    { HumanBodyBones.LeftLittleProximal, HumanBodyBones.LeftLittleIntermediate, HumanBodyBones.LeftLittleDistal }
                                                }
                                                : new[,] {
                                                    { HumanBodyBones.RightIndexProximal, HumanBodyBones.RightIndexIntermediate, HumanBodyBones.RightIndexDistal },
                                                    { HumanBodyBones.RightMiddleProximal, HumanBodyBones.RightMiddleIntermediate, HumanBodyBones.RightMiddleDistal },
                                                    { HumanBodyBones.RightRingProximal, HumanBodyBones.RightRingIntermediate, HumanBodyBones.RightRingDistal },
                                                    { HumanBodyBones.RightLittleProximal, HumanBodyBones.RightLittleIntermediate, HumanBodyBones.RightLittleDistal }
                                                };
                                            var palmV = new List<int>();
                                            var thV = new List<int>();
                                            var thDV = new List<int>();
                                            var fV = new[] { new List<int>(), new List<int>(), new List<int>(), new List<int>() };
                                            var fDV = new[] { new List<int>(), new List<int>(), new List<int>(), new List<int>() };
                                            var fSets = new[] { new HashSet<Transform>(), new HashSet<Transform>(), new HashSet<Transform>(), new HashSet<Transform>() };
                                            var fDistT = new Transform[4];
                                            for (int fi = 0; fi < 4; fi++)
                                            {
                                                fDistT[fi] = animator.GetBoneTransform(fGrid[fi, 2]);
                                                for (int j = 0; j < 3; j++)
                                                {
                                                    Transform t = animator.GetBoneTransform(fGrid[fi, j]);
                                                    if (t != null) fSets[fi].Add(t);
                                                }
                                            }
                                            Transform thDistOnly = bTh[1];
                                            var thSet = new HashSet<Transform>();
                                            foreach (var t in bTh) if (t != null) thSet.Add(t);
                                            for (int k = 0; k < handAllIdxs.Count; k++)
                                            {
                                                int vi = handAllIdxs[k];
                                                if (vi < 0 || vi >= dbBws.Length) continue;
                                                int bi0 = dbBws[vi].boneIndex0;
                                                Transform bt = (bi0 >= 0 && bi0 < dbBones.Length) ? dbBones[bi0] : null;
                                                if (bt == null) continue;
                                                if (bt == bHand) palmV.Add(vi);
                                                else if (thSet.Contains(bt))
                                                {
                                                    thV.Add(vi);
                                                    if (bt == thDistOnly) thDV.Add(vi);
                                                }
                                                else
                                                {
                                                    for (int fi = 0; fi < 4; fi++)
                                                        if (fSets[fi].Contains(bt))
                                                        {
                                                            fV[fi].Add(vi);
                                                            if (bt == fDistT[fi]) fDV[fi].Add(vi);
                                                            break;
                                                        }
                                                }
                                            }
                                            float M(List<int> idxs)
                                            {
                                                if (idxs.Count == 0) return 99f;
                                                EvaluateSignedClearanceAgainstPartner(mVertsCleav, idxs, 1, oppPos, oppNrm, out float mm, out _, out _, out _);
                                                return mm;
                                            }
                                            return string.Format(CultureInfo.InvariantCulture,
                                                "Mesh(Palm={0:+0.0;-0.0} ThD={1:+0.0;-0.0} FD=({2:+0.0;-0.0},{3:+0.0;-0.0},{4:+0.0;-0.0},{5:+0.0;-0.0}) AllF=({6:+0.0;-0.0},{7:+0.0;-0.0},{8:+0.0;-0.0},{9:+0.0;-0.0})mm)",
                                                M(palmV), M(thDV), M(fDV[0]), M(fDV[1]), M(fDV[2]), M(fDV[3]), M(fV[0]), M(fV[1]), M(fV[2]), M(fV[3]));
                                        }
                                        lBreak += " " + EvalMeshRegionBreakdown(millLHandAllVertIdxs, true,  rArmPos, rArmNrm);
                                        rBreak += " " + EvalMeshRegionBreakdown(millRHandAllVertIdxs, false, lArmPos, lArmNrm);
                                        string worstLHName = HandBoneOf(worstLHIdx);
                                        string worstRHName = HandBoneOf(worstRHIdx);
                                        Vector3 pLW = rig.GetLeftPalmWorldPosition();
                                        float lenL2Diag = (mLLowerArmT != null && lhT != null) ? Vector3.Distance(mLLowerArmT.position, lhT.position) : 0f;
                                        string lPinchStr = "";
                                        {
                                            Transform lThP = animator.GetBoneTransform(HumanBodyBones.LeftThumbProximal);
                                            Transform lThD = animator.GetBoneTransform(HumanBodyBones.LeftThumbDistal);
                                            Transform lIdxP = animator.GetBoneTransform(HumanBodyBones.LeftIndexProximal);
                                            Transform lIdxD = animator.GetBoneTransform(HumanBodyBones.LeftIndexDistal);
                                            Vector3 rArmC = (mRLowerArmT != null && rhT != null) ? Vector3.Lerp(mRLowerArmT.position, rhT.position, 0.22f) : Vector3.zero;
                                            if (lThP != null && lIdxP != null && lThD != null && lIdxD != null)
                                            {
                                                Vector3 webP = 0.5f * (lThP.position + lIdxP.position);
                                                float webGap = EvalPtGapMm(webP, 0.008f, rArmPos, rArmNrm);
                                                Vector3 thRel = (lThD.position - rArmC) * 1000f;
                                                Vector3 ixRel = (lIdxD.position - rArmC) * 1000f;
                                                lPinchStr = string.Format(CultureInfo.InvariantCulture,
                                                    " LPinch(Web={0:+0.0;-0.0}mm ThRel=({1:+0.0;-0.0},{2:+0.0;-0.0},{3:+0.0;-0.0}) IdxRel=({4:+0.0;-0.0},{5:+0.0;-0.0},{6:+0.0;-0.0})mm)",
                                                    webGap, thRel.x, thRel.y, thRel.z, ixRel.x, ixRel.y, ixRel.z);
                                            }
                                        }
                                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                            "SEIZA_ARM_HUG_DIAG[{0}]: PalmToElb(R->L={1:F1} L->R={2:F1})cm Sep={17:F1}cm SelfHand(L->RArm={18:+0.0;-0.0}mm Pen={19} [{26}] {28}{38} | R->LArm={20:+0.0;-0.0}mm Pen={21} [{27}] {29}) ForeToBr={22:+0.0;-0.0}mm(Pen={23}) | ElL=({30:F3},{3:F3},{4:F3}) ElR=({31:F3},{5:F3},{6:F3}) WrL=({32:F3},{7:F3},{8:F3}) WrR=({33:F3},{9:F3},{10:F3}) PalmL=({34:F3},{35:F3},{36:F3}) lenL2={37:F3} | Breast(Y={16:F3}..{24:F3} MaxZ={25:F3}) PlugBase=({11:F3},{12:F3}) ArmClear={13:+0.0;-0.0}mm(Pen={14} Worst={15})",
                                            entry.idLabel, rig.LastRightHandToLeftElbowCm, rig.LastLeftHandToRightElbowCm,
                                            mLLowerArmT != null ? mLLowerArmT.position.y : 0f, mLLowerArmT != null ? mLLowerArmT.position.z : 0f,
                                            mRLowerArmT != null ? mRLowerArmT.position.y : 0f, mRLowerArmT != null ? mRLowerArmT.position.z : 0f,
                                            lhT != null ? lhT.position.y : 0f, lhT != null ? lhT.position.z : 0f,
                                            rhT != null ? rhT.position.y : 0f, rhT != null ? rhT.position.z : 0f,
                                            activePlugBase.y, activePlugBase.z, armToPartnerMinMm, armInPartnerThighVerts, worstArmStr, bBotMinY, rig.LastForearmSeparationCm,
                                            lhToRArmMm, lhToRArmPen, rhToLArmMm, rhToLArmPen, foreToBreastMm, foreToBreastPen, bTopMaxY, bFrontMaxZ, worstLHName, worstRHName, lBreak, rBreak,
                                            mLLowerArmT != null ? mLLowerArmT.position.x : 0f, mRLowerArmT != null ? mRLowerArmT.position.x : 0f,
                                            lhT != null ? lhT.position.x : 0f, rhT != null ? rhT.position.x : 0f,
                                            pLW.x, pLW.y, pLW.z, lenL2Diag, lPinchStr));
                                        // Detailed per-joint & per-phalanx 3D profile of Left Hand vs Right Arm (diagnoseOnly)
                                        {
                                            float RawSkinMm(Vector3 pt) => EvalPtGapMm(pt, 0f, rArmPos, rArmNrm);
                                            var bHandL = animator.GetBoneTransform(HumanBodyBones.LeftHand);
                                            var palmOnlyIdxs = new List<int>();
                                            for (int kk = 0; kk < millLHandAllVertIdxs.Count; kk++)
                                            {
                                                int vi = millLHandAllVertIdxs[kk];
                                                if (vi >= 0 && vi < dbBws.Length && dbBws[vi].boneIndex0 < dbBones.Length && dbBones[dbBws[vi].boneIndex0] == bHandL)
                                                    palmOnlyIdxs.Add(vi);
                                            }
                                            EvaluateSignedClearanceAgainstPartner(mVertsCleav, palmOnlyIdxs, 1, rArmPos, rArmNrm, out float pMinMm, out _, out _, out Vector3 pMinPos);
                                            HumanBodyBones[,] lGrid = new[,] {
                                                { HumanBodyBones.LeftIndexProximal, HumanBodyBones.LeftIndexIntermediate, HumanBodyBones.LeftIndexDistal },
                                                { HumanBodyBones.LeftMiddleProximal, HumanBodyBones.LeftMiddleIntermediate, HumanBodyBones.LeftMiddleDistal },
                                                { HumanBodyBones.LeftRingProximal, HumanBodyBones.LeftRingIntermediate, HumanBodyBones.LeftRingDistal },
                                                { HumanBodyBones.LeftLittleProximal, HumanBodyBones.LeftLittleIntermediate, HumanBodyBones.LeftLittleDistal }
                                            };
                                            string[] fProf = new string[4];
                                            for (int fi = 0; fi < 4; fi++)
                                            {
                                                Transform tP = animator.GetBoneTransform(lGrid[fi, 0]);
                                                Transform tI = animator.GetBoneTransform(lGrid[fi, 1]);
                                                Transform tD = animator.GetBoneTransform(lGrid[fi, 2]);
                                                if (tP != null && tI != null && tD != null)
                                                {
                                                    Vector3 tipW = tD.position;
                                                    float bestTipSq = -1f;
                                                    for (int kk = 0; kk < millLHandAllVertIdxs.Count; kk++)
                                                    {
                                                        int vi = millLHandAllVertIdxs[kk];
                                                        if (vi >= 0 && vi < dbBws.Length && dbBws[vi].boneIndex0 < dbBones.Length && dbBones[dbBws[vi].boneIndex0] == tD)
                                                        {
                                                            float d2 = (mVertsCleav[vi] - tD.position).sqrMagnitude;
                                                            if (d2 > bestTipSq) { bestTipSq = d2; tipW = mVertsCleav[vi]; }
                                                        }
                                                    }
                                                    fProf[fi] = string.Format(CultureInfo.InvariantCulture,
                                                        "F{0}[P={1:+0.0;-0.0} I={2:+0.0;-0.0} D={3:+0.0;-0.0} TipSkin={4:+0.0;-0.0}mm @({5:F3},{6:F3},{7:F3})]",
                                                        fi, RawSkinMm(tP.position), RawSkinMm(tI.position), RawSkinMm(tD.position), RawSkinMm(tipW),
                                                        tipW.x, tipW.y, tipW.z);
                                                }
                                            }
                                            Transform thP = animator.GetBoneTransform(HumanBodyBones.LeftThumbProximal);
                                            Transform thI = animator.GetBoneTransform(HumanBodyBones.LeftThumbIntermediate);
                                            Transform thD = animator.GetBoneTransform(HumanBodyBones.LeftThumbDistal);
                                            string thProf = (thP != null && thI != null && thD != null)
                                                ? string.Format(CultureInfo.InvariantCulture, "Th[P={0:+0.0;-0.0} I={1:+0.0;-0.0} D={2:+0.0;-0.0}mm @({3:F3},{4:F3},{5:F3})]",
                                                    RawSkinMm(thP.position), RawSkinMm(thI.position), RawSkinMm(thD.position), thD.position.x, thD.position.y, thD.position.z)
                                                : "";
                                            Vector3 pMinLoc = bHandL != null ? bHandL.InverseTransformPoint(pMinPos) : Vector3.zero;
                                            Vector3 fMidL_D = animator.GetBoneTransform(HumanBodyBones.LeftMiddleProximal) != null
                                                ? (animator.GetBoneTransform(HumanBodyBones.LeftMiddleProximal).position - bHandL.position).normalized : Vector3.right;
                                            Transform idxLD = animator.GetBoneTransform(HumanBodyBones.LeftIndexProximal);
                                            Transform litLD = animator.GetBoneTransform(HumanBodyBones.LeftLittleProximal);
                                            Vector3 rRadL_D = (idxLD != null && litLD != null) ? (idxLD.position - litLD.position).normalized : Vector3.up;
                                            Vector3 pInW_D = Vector3.Cross(rRadL_D, fMidL_D).normalized;
                                            rRadL_D = Vector3.Cross(fMidL_D, pInW_D).normalized;
                                            float minF = 99f, maxF = -99f, minR = 99f, maxR = -99f, minP = 99f, maxP = -99f;
                                            for (int pk = 0; pk < palmOnlyIdxs.Count; pk++)
                                            {
                                                Vector3 dv = mVertsCleav[palmOnlyIdxs[pk]] - bHandL.position;
                                                float df = Vector3.Dot(dv, fMidL_D), dr = Vector3.Dot(dv, rRadL_D), dp = Vector3.Dot(dv, pInW_D);
                                                if (df < minF) minF = df; if (df > maxF) maxF = df;
                                                if (dr < minR) minR = dr; if (dr > maxR) maxR = dr;
                                                if (dp < minP) minP = dp; if (dp > maxP) maxP = dp;
                                            }
                                            Vector3 dvMin = pMinPos - bHandL.position;
                                            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                                "SEIZA_LEFT_HAND_PROFILE[03-5]: {26} | PalmSkinRaw={0:+0.0;-0.0}mm WrRaw={1:+0.0;-0.0}mm PalmMin={2:+0.0;-0.0}mm@(F={14:+0.0},R={15:+0.0},P={16:+0.0}mm) HandBox(F={17:F0}..{18:F0} R={19:F0}..{20:F0} P={21:F0}..{22:F0}mm) pInW=({23:F2},{24:F2},{25:F2}) | {9} | {10} {11} {12} {13}",
                                                RawSkinMm(pLW), bHandL != null ? RawSkinMm(bHandL.position) : 99f, pMinMm,
                                                pMinPos.x, pMinPos.y, pMinPos.z, pMinLoc.x, pMinLoc.y, pMinLoc.z,
                                                thProf, fProf[0], fProf[1], fProf[2], fProf[3],
                                                Vector3.Dot(dvMin, fMidL_D) * 1000f, Vector3.Dot(dvMin, rRadL_D) * 1000f, Vector3.Dot(dvMin, pInW_D) * 1000f,
                                                minF * 1000f, maxF * 1000f, minR * 1000f, maxR * 1000f, minP * 1000f, maxP * 1000f,
                                                pInW_D.x, pInW_D.y, pInW_D.z, rig.LastLeftHandSolvedAnglesDiag));

                                            // FORENSIC GUARD AUDIT: compare BakeMesh(false) vs BakeMesh(true), check lossyScale, twist bones, and true inner-skin gap distributions!
                                            {
                                                float maxScaleDiffMm = 0f;
                                                for (int kk = 0; kk < millRArmNoHandVertIdxs.Count; kk++)
                                                {
                                                    int vi = millRArmNoHandVertIdxs[kk];
                                                    float dm = Vector3.Distance(mVertsCleav[vi], rArmPos[kk]) * 1000f;
                                                    if (dm > maxScaleDiffMm) maxScaleDiffMm = dm;
                                                }
                                                // Rebuild rArmTrue using mVertsCleav (BakeMesh(false)) directly so there is ZERO scale mismatch!
                                                var rArmTruePos = new List<Vector3>(millRArmNoHandVertIdxs.Count);
                                                var rArmTrueNrm = new List<Vector3>(millRArmNoHandVertIdxs.Count);
                                                bodySmr.BakeMesh(tmpBake, false);
                                                tmpBake.RecalculateNormals();
                                                var bnFalse = tmpBake.normals;
                                                for (int kk = 0; kk < millRArmNoHandVertIdxs.Count; kk++)
                                                {
                                                    int vi = millRArmNoHandVertIdxs[kk];
                                                    rArmTruePos.Add(mVertsCleav[vi]);
                                                    Vector3 wn = bl2w.MultiplyVector(bnFalse[vi]);
                                                    rArmTrueNrm.Add(wn.sqrMagnitude > 1e-8f ? wn.normalized : Vector3.up);
                                                }
                                                // Compute true inner-palm gap in 3 longitudinal zones (Heel 0..25, Mid 25..45, MCP 45..62mm) + bone radii
                                                float StatsOf(List<float> vals, out float med, out float p90)
                                                {
                                                    med = 99f; p90 = 99f;
                                                    if (vals.Count == 0) return 99f;
                                                    vals.Sort();
                                                    med = vals[vals.Count / 2];
                                                    p90 = vals[Mathf.Min(vals.Count - 1, (int)(vals.Count * 0.9f))];
                                                    return vals[0];
                                                }
                                                var gHeel = new List<float>(); var gMid = new List<float>(); var gMcp = new List<float>();
                                                for (int pk = 0; pk < palmOnlyIdxs.Count; pk++)
                                                {
                                                    Vector3 vp = mVertsCleav[palmOnlyIdxs[pk]];
                                                    Vector3 dv = vp - bHandL.position;
                                                    float df = Vector3.Dot(dv, fMidL_D) * 1000f;
                                                    float dp = Vector3.Dot(dv, pInW_D) * 1000f;
                                                    if (dp < 2f) continue; // inner palm side only
                                                    float gm = EvalPtGapMm(vp, 0f, rArmTruePos, rArmTrueNrm);
                                                    if (df < 25f) gHeel.Add(gm);
                                                    else if (df < 45f) gMid.Add(gm);
                                                    else gMcp.Add(gm);
                                                }
                                                float hMin = StatsOf(gHeel, out float hMed, out _);
                                                float mMin = StatsOf(gMid,  out float mMed, out _);
                                                float kMin = StatsOf(gMcp,  out float kMed, out _);
                                                // Check twist children under RightUpperArm / RightLowerArm
                                                var rArmChildNames = new List<string>();
                                                if (mRUpperArmT != null) for (int ci = 0; ci < mRUpperArmT.childCount; ci++) rArmChildNames.Add("U:" + mRUpperArmT.GetChild(ci).name);
                                                if (mRLowerArmT != null) for (int ci = 0; ci < mRLowerArmT.childCount; ci++) rArmChildNames.Add("L:" + mRLowerArmT.GetChild(ci).name);
                                                // Check actual rendered meshes on Milltina
                                                var smrNames = new List<string>();
                                                foreach (var s in smrs) if (s != null && s.enabled) smrNames.Add($"{s.name}({s.sharedMesh?.vertexCount})");
                                                Vector3 ClosestPtOnSeg(Vector3 a, Vector3 b, Vector3 p)
                                                {
                                                    Vector3 ab = b - a;
                                                    float d2 = ab.sqrMagnitude;
                                                    return d2 > 1e-8f ? a + ab * Mathf.Clamp01(Vector3.Dot(p - a, ab) / d2) : a;
                                                }
                                                // Check exact per-finger bone-to-skin radius and inner-skin median gap
                                                var fSkinSb = new System.Text.StringBuilder();
                                                for (int fi = 0; fi < 4; fi++)
                                                {
                                                    Transform tP = animator.GetBoneTransform(lGrid[fi, 0]);
                                                    Transform tI = animator.GetBoneTransform(lGrid[fi, 1]);
                                                    Transform tD = animator.GetBoneTransform(lGrid[fi, 2]);
                                                    var vPs = new List<float>(); var vIs = new List<float>(); var vDs = new List<float>();
                                                    float maxRadP = 0f, maxRadD = 0f;
                                                    for (int kk = 0; kk < millLHandAllVertIdxs.Count; kk++)
                                                    {
                                                        int vi = millLHandAllVertIdxs[kk];
                                                        int bi0 = dbBws[vi].boneIndex0;
                                                        Transform bt = (bi0 >= 0 && bi0 < dbBones.Length) ? dbBones[bi0] : null;
                                                        Vector3 vp = mVertsCleav[vi];
                                                        if (bt == tP) { vPs.Add(EvalPtGapMm(vp, 0f, rArmTruePos, rArmTrueNrm)); float r = Vector3.Distance(vp, ClosestPtOnSeg(tP.position, tI.position, vp)) * 1000f; if (r > maxRadP) maxRadP = r; }
                                                        else if (bt == tI) { vIs.Add(EvalPtGapMm(vp, 0f, rArmTruePos, rArmTrueNrm)); }
                                                        else if (bt == tD) { vDs.Add(EvalPtGapMm(vp, 0f, rArmTruePos, rArmTrueNrm)); float r = Vector3.Distance(vp, tD.position) * 1000f; if (r > maxRadD) maxRadD = r; }
                                                    }
                                                    float pMn = StatsOf(vPs, out float pMd, out _);
                                                    float iMn = StatsOf(vIs, out float iMd, out _);
                                                    float dMn = StatsOf(vDs, out float dMd, out _);
                                                    fSkinSb.AppendFormat(CultureInfo.InvariantCulture, " F{0}(P={1:F1}/{2:F1} I={3:F1}/{4:F1} D={5:F1}/{6:F1} radP={7:F1})", fi, pMn, pMd, iMn, iMd, dMn, dMd, maxRadP);
                                                }
                                                // Also check RightArm skin radius around Right Elbow & Forearm
                                                float rArmRadMin = 99f, rArmRadMax = 0f, rArmRadSum = 0f; int rArmRadCnt = 0;
                                                for (int kk = 0; kk < rArmTruePos.Count; kk++)
                                                {
                                                    Vector3 rp = rArmTruePos[kk];
                                                    if ((rp - mRLowerArmT.position).magnitude > 0.08f) continue;
                                                    Vector3 q1 = ClosestPtOnSeg(mRUpperArmT.position, mRLowerArmT.position, rp);
                                                    Vector3 q2 = ClosestPtOnSeg(mRLowerArmT.position, rhT.position, rp);
                                                    float rr = Mathf.Min(Vector3.Distance(rp, q1), Vector3.Distance(rp, q2)) * 1000f;
                                                    if (rr < rArmRadMin) rArmRadMin = rr;
                                                    if (rr > rArmRadMax) rArmRadMax = rr;
                                                    rArmRadSum += rr; rArmRadCnt++;
                                                }
                                                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                                    "SEIZA_GUARD_AUDIT[03-5]: bodySmr={0} lossyScale=({1:F3},{2:F3},{3:F3}) BakeTrueVsFalseMaxDiff={4:F2}mm | PalmZones(Heel={5:F1}/{6:F1} Mid={7:F1}/{8:F1} MCP={9:F1}/{10:F1}mm) | RArmRad(min={11:F1} avg={12:F1} max={13:F1}mm) | RArmKids=[{14}] | ActiveSMRs=[{15}] | FMinMed:{16} | {17}",
                                                    bodySmr.name, bodySmr.transform.lossyScale.x, bodySmr.transform.lossyScale.y, bodySmr.transform.lossyScale.z, maxScaleDiffMm,
                                                    hMin, hMed, mMin, mMed, kMin, kMed,
                                                    rArmRadMin, rArmRadCnt > 0 ? rArmRadSum / rArmRadCnt : 0f, rArmRadMax,
                                                    string.Join(",", rArmChildNames), string.Join(",", smrNames), fSkinSb.ToString(),
                                                    rig.LastLeftHandGuardAuditDiag));

                                                // RIGHT HAND & RIGHT THUMB FULL AUDIT (vs Left Arm, Breasts, and Torso!)
                                                {
                                                    HumanBodyBones[,] rGrid = new[,] {
                                                        { HumanBodyBones.RightIndexProximal, HumanBodyBones.RightIndexIntermediate, HumanBodyBones.RightIndexDistal },
                                                        { HumanBodyBones.RightMiddleProximal, HumanBodyBones.RightMiddleIntermediate, HumanBodyBones.RightMiddleDistal },
                                                        { HumanBodyBones.RightRingProximal, HumanBodyBones.RightRingIntermediate, HumanBodyBones.RightRingDistal },
                                                        { HumanBodyBones.RightLittleProximal, HumanBodyBones.RightLittleIntermediate, HumanBodyBones.RightLittleDistal }
                                                    };
                                                    var rThumbAllIdxs = new List<int>();
                                                    Transform rThP = animator.GetBoneTransform(HumanBodyBones.RightThumbProximal);
                                                    Transform rThI = animator.GetBoneTransform(HumanBodyBones.RightThumbIntermediate);
                                                    Transform rThD = animator.GetBoneTransform(HumanBodyBones.RightThumbDistal);
                                                    var rThSet = new HashSet<Transform>();
                                                    if (rThP != null) rThSet.Add(rThP);
                                                    if (rThI != null) rThSet.Add(rThI);
                                                    if (rThD != null) rThSet.Add(rThD);
                                                    for (int kk = 0; kk < millRHandAllVertIdxs.Count; kk++)
                                                    {
                                                        int vi = millRHandAllVertIdxs[kk];
                                                        int bi0 = dbBws[vi].boneIndex0;
                                                        Transform bt = (bi0 >= 0 && bi0 < dbBones.Length) ? dbBones[bi0] : null;
                                                        if (bt != null && rThSet.Contains(bt)) rThumbAllIdxs.Add(vi);
                                                    }
                                                    EvaluateSignedClearanceAgainstPartner(mVertsCleav, rThumbAllIdxs, 1, lArmPos, lArmNrm, out float rThToLArmMm, out int rThToLArmPen, out _, out _);
                                                    EvaluateSignedClearanceAgainstPartner(mVertsCleav, rThumbAllIdxs, 1, brPos, brNrm, out float rThToBrMm, out int rThToBrPen, out _, out _);
                                                    var torsoPos = new List<Vector3>(millTorsoVertIdxs.Count);
                                                    var torsoNrm = new List<Vector3>(millTorsoVertIdxs.Count);
                                                    for (int kk = 0; kk < millTorsoVertIdxs.Count; kk++)
                                                    {
                                                        int vi = millTorsoVertIdxs[kk];
                                                        torsoPos.Add(mVertsCleav[vi]);
                                                        Vector3 wn = bl2w.MultiplyVector(bnFalse[vi]);
                                                        torsoNrm.Add(wn.sqrMagnitude > 1e-8f ? wn.normalized : Vector3.up);
                                                    }
                                                    EvaluateSignedClearanceAgainstPartner(mVertsCleav, rThumbAllIdxs, 1, torsoPos, torsoNrm, out float rThToTorsoMm, out int rThToTorsoPen, out _, out _);
                                                    EvaluateSignedClearanceAgainstPartner(mVertsCleav, millRHandAllVertIdxs, 1, brPos, brNrm, out float rHandToBrMm, out int rHandToBrPen, out int rHBrVi, out _);

                                                    var rFSb = new System.Text.StringBuilder();
                                                    for (int fi = 0; fi < 4; fi++)
                                                    {
                                                        Transform tP = animator.GetBoneTransform(rGrid[fi, 0]);
                                                        Transform tI = animator.GetBoneTransform(rGrid[fi, 1]);
                                                        Transform tD = animator.GetBoneTransform(rGrid[fi, 2]);
                                                        var vPs = new List<float>(); var vIs = new List<float>(); var vDs = new List<float>();
                                                        Vector3 tipW = tD != null ? tD.position : Vector3.zero; float bestTipSq = -1f;
                                                        for (int kk = 0; kk < millRHandAllVertIdxs.Count; kk++)
                                                        {
                                                            int vi = millRHandAllVertIdxs[kk];
                                                            int bi0 = dbBws[vi].boneIndex0;
                                                            Transform bt = (bi0 >= 0 && bi0 < dbBones.Length) ? dbBones[bi0] : null;
                                                            Vector3 vp = mVertsCleav[vi];
                                                            if (bt == tP) vPs.Add(EvalPtGapMm(vp, 0f, lArmPos, lArmNrm));
                                                            else if (bt == tI) vIs.Add(EvalPtGapMm(vp, 0f, lArmPos, lArmNrm));
                                                            else if (bt == tD)
                                                            {
                                                                vDs.Add(EvalPtGapMm(vp, 0f, lArmPos, lArmNrm));
                                                                float d2 = (vp - tD.position).sqrMagnitude;
                                                                if (d2 > bestTipSq) { bestTipSq = d2; tipW = vp; }
                                                            }
                                                        }
                                                        float pMn = StatsOf(vPs, out _, out _), iMn = StatsOf(vIs, out _, out _), dMn = StatsOf(vDs, out _, out _);
                                                        float tipMm = EvalPtGapMm(tipW, 0f, lArmPos, lArmNrm);
                                                        rFSb.AppendFormat(CultureInfo.InvariantCulture, " RF{0}(P={1:F1} I={2:F1} D={3:F1} Tip={4:F1}mm)", fi, pMn, iMn, dMn, tipMm);
                                                    }
                                                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                                        "SEIZA_RIGHT_HAND_AUDIT[03-5]: RThumb(vsLArm={0:+0.0;-0.0}mm Pen={1} | vsBreast={2:+0.0;-0.0}mm Pen={3} | vsTorso={4:+0.0;-0.0}mm Pen={5} | ThP=({6:F3},{7:F3},{8:F3}) ThD=({9:F3},{10:F3},{11:F3})) | RHandVsBreast={12:+0.0;-0.0}mm(Pen={13} [{14}]) |{15} | {16}",
                                                        rThToLArmMm, rThToLArmPen, rThToBrMm, rThToBrPen, rThToTorsoMm, rThToTorsoPen,
                                                        rThP != null ? rThP.position.x : 0f, rThP != null ? rThP.position.y : 0f, rThP != null ? rThP.position.z : 0f,
                                                        rThD != null ? rThD.position.x : 0f, rThD != null ? rThD.position.y : 0f, rThD != null ? rThD.position.z : 0f,
                                                        rHandToBrMm, rHandToBrPen, HandBoneOf(rHBrVi), rFSb.ToString(), rig.LastRightHandFingerDiag));
                                                }
                                            }
                                        }
                                    }
                                }
                                if (diagnoseOnly)
                                {
                                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                        "SEIZA_BREAST_CLEAV[{0}]: WorstMin={1:+0.0;-0.0}mm RootMin={2:+0.0;-0.0}mm MidMin={3:+0.0;-0.0}mm FrontMin={4:+0.0;-0.0}mm CrossVerts={5} AdhereBins={6} OverlapBins={7} | Gather(Yaw={8:F1}deg In={9:+0.0;-0.0}mm MinSep={10:F2} LatSq={11:F2})",
                                        entry.idLabel, cleavWorstMm, cleavRootMm, cleavMidMm, cleavFrontMm,
                                        cleavCrossVerts, cleavAdhereBins, cleavOverlapBins,
                                        breastInwardYawDeg, breastInwardGatherM * 1000f, breastMinSepScale, breastLateralSqueeze));
                                }
                            }

                            void RenderPanelAt(int gridCol, int gridRowFromTop, Vector3 target, float azDeg, float elDeg, float dist, string badge)
                            {
                                if (cam == null) return;
                                float azR = azDeg * Mathf.Deg2Rad;
                                float elR = elDeg * Mathf.Deg2Rad;
                                Vector3 dir = new Vector3(Mathf.Sin(azR) * Mathf.Cos(elR), Mathf.Sin(elR), Mathf.Cos(azR) * Mathf.Cos(elR));
                                cam.transform.position = target + dir * dist;
                                cam.transform.LookAt(target, Vector3.up);
                                cam.Render();
                                RenderTexture.active = rt;
                                panelTex.ReadPixels(new Rect(0, 0, panelW, panelH), 0, 0, false);
                                panelTex.Apply(false);
                                RenderTexture.active = null;
                                GL.Flush();
                                int px = gridCol * panelW;
                                int pyTop = headerH + gridRowFromTop * panelH;
                                int pyUnity = combined.height - (pyTop + panelH);
                                combined.SetPixels(px, pyUnity, panelW, panelH, panelTex.GetPixels());

                                int bx = px + 8;
                                int byFromTop = pyTop + 8;
                                int bw = badge.Length * 12 + 14;
                                int bh = 22;
                                int byUnity = combined.height - (byFromTop + bh);
                                LipsyncPipelineTool.FillRect(combined, bx, byUnity, bw, bh, new Color32(16, 20, 28, 220));
                                LipsyncPipelineTool.DrawPixelTextTopDown(combined, bx + 7, byFromTop + 4, 2, badge, new Color32(170, 235, 255, 255));
                            }

                            // Compute reusable frame-0 dynamic union AABB framing (shared by PNG & MP4)
                            Vector3 cachedDynCenter = fullCenter;
                            float cachedSideDist = 2.60f;
                            float cachedTopDist = 2.50f;
                            Vector3 cachedWaistClose = closeCenter;
                            Vector3 cachedArmClose = closeCenter;
                            Vector3 cachedCleavClose = sPos + new Vector3(0f, 0.01f, 0.03f);
                            if (!diagnoseOnly && cam != null && use2x2Layout)
                            {
                                Vector3 uMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                                Vector3 uMax = new Vector3(float.MinValue, float.MinValue, float.MinValue);
                                foreach (var s in smrs)
                                {
                                    if (s == null || !s.enabled || s.sharedMesh == null) continue;
                                    var vv = BakeMilltinaWorldVerts(s, tmpBake);
                                    for (int vi = 0; vi < vv.Length; vi += 8) { uMin = Vector3.Min(uMin, vv[vi]); uMax = Vector3.Max(uMax, vv[vi]); }
                                }
                                foreach (var ps in spawnRes.Renderers)
                                {
                                    if (ps == null || !ps.enabled || ps.sharedMesh == null) continue;
                                    var vv = BakeWorldVerts(ps, tmpBake);
                                    for (int vi = 0; vi < vv.Length; vi += 4) { uMin = Vector3.Min(uMin, vv[vi]); uMax = Vector3.Max(uMax, vv[vi]); }
                                }
                                cachedDynCenter = 0.5f * (uMin + uMax);
                                Vector3 dynSize = uMax - uMin;
                                float tanHalf = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
                                float sideSpanH = Mathf.Max(dynSize.z, dynSize.y) * 0.55f;
                                cachedSideDist = Mathf.Clamp(sideSpanH / tanHalf + dynSize.x * 0.45f, 2.30f, 4.10f);
                                float topSpan = Mathf.Sqrt(dynSize.x * dynSize.x + dynSize.z * dynSize.z) * 0.48f;
                                cachedTopDist = Mathf.Clamp(Mathf.Max(topSpan, dynSize.y * 0.58f) / tanHalf + 0.35f, 2.25f, 3.90f);

                                Vector3 pHipsPos = pHipsT != null ? pHipsT.position : activePlugBase;
                                float closeY = Mathf.Clamp(0.5f * (hipsP.y + pHipsPos.y) - 0.02f, 0.12f, 0.27f);
                                cachedWaistClose = new Vector3(0f, closeY, 0.5f * (hipsP.z + pHipsPos.z) + 0.03f);
                                cachedArmClose = new Vector3(0f, Mathf.Max(0.10f, closeY - 0.02f), 0.5f * (hipsP.z + pHipsPos.z));
                            }

                            if (!diagnoseOnly && !recordVideo && cam != null)
                            {
                                LipsyncPipelineTool.FillRect(combined, 0, 0, combined.width, combined.height, new Color32(22, 25, 32, 255));

                                if (use2x2Layout)
                                {
                                    if (string.Equals(cameraPreset, "rightHand", StringComparison.OrdinalIgnoreCase))
                                    {
                                        Transform rhCamT = animator.GetBoneTransform(HumanBodyBones.RightHand);
                                        Transform rThDCamT = animator.GetBoneTransform(HumanBodyBones.RightThumbDistal);
                                        Vector3 rFocus = (rhCamT != null && rThDCamT != null)
                                            ? Vector3.Lerp(rhCamT.position, rThDCamT.position, 0.5f)
                                            : (rhCamT != null ? rhCamT.position : cachedArmClose);
                                        RenderPanelAt(0, 0, rFocus, -35f, 25f, 0.45f, "R-HAND L-FRONT 3/4");
                                        RenderPanelAt(1, 0, rFocus, -68f, 18f, 0.45f, "R-THUMB L-SIDE");
                                        RenderPanelAt(0, 1, rFocus, -20f, 55f, 0.45f, "R-THUMB TOP-FRONT");
                                        RenderPanelAt(1, 1, rFocus + new Vector3(0.04f, -0.01f, 0f), 10f, 28f, 0.55f, "BOTH HANDS FRONT");
                                    }
                                    else
                                    {
                                        RenderPanelAt(0, 0, cachedDynCenter, 88f, 7f, cachedSideDist, "SIDE FULL");
                                        RenderPanelAt(1, 0, cachedDynCenter, 36f, 32f, cachedTopDist, "TOP-3/4 FULL");
                                        RenderPanelAt(0, 1, cachedWaistClose, 86f, 6f, 0.92f, "CLOSE-UP SIDE");
                                        RenderPanelAt(1, 1, cachedArmClose, 40f, 20f, 1.05f, "CLOSE-UP ARM/LEG");
                                    }

                                    string armTag = Mathf.Abs(solvedArmpitOpenDeg) > 0.1f
                                        ? $"ARMPIT={Mathf.Abs(solvedArmpitOpenDeg):F0}D"
                                        : "ARMPIT=0";
                                    string seizaTag = (useWSit ? " WSIT" : (appliedSeizaDropDeg > 0.1f ? $" SEIZA={deepKneeIntDeg:F0}D" : ""))
                                        + (Mathf.Abs(torsoForwardLeanDeg) > 0.1f ? $" LEAN={torsoForwardLeanDeg:+0;-0}D" : "");
                                    string planTag = isFlatBackPlanB
                                        ? $"PLAN-B GRAV{seizaTag} | SP={solvedLegSpreadDeg:F0}D KNEE={solvedKneeFlexDeg:F0}D {armTag}"
                                        : (isPlanAOverThigh
                                            ? $"PLAN-A OVER-THIGH | SP={solvedLegSpreadDeg:F0}D HY={partnerLegMinY * 100f:F0}CM {armTag}"
                                            : (isPlanBSoftKnee
                                                ? $"PLAN-B SOFT-KNEE | SP={solvedLegSpreadDeg:F0}D KNEE={solvedKneeFlexDeg:F0}D {armTag}"
                                                : $"DZ={appliedShiftZ * 1000f:+0;-0}MM SP={solvedLegSpreadDeg:F0}D {armTag}"));
                                    string headerText = $"[{entry.idLabel}] {clip.name} | {variantTag.ToUpperInvariant()} | {planTag}";
                                    LipsyncPipelineTool.DrawPixelTextTopDown(combined, 10, 11, 2, headerText, new Color32(255, 240, 160, 255));
                                }
                                else
                                {
                                    RenderPanelAt(0, 0, fullCenter, 88f, 8f, 2.15f, "SIDE FULL");
                                    RenderPanelAt(1, 0, fullCenter, 38f, 16f, 2.20f, "FRONT 3/4");
                                    RenderPanelAt(2, 0, closeCenter, 68f, 10f, 0.95f, "CLOSE-UP");

                                    string refTag = isLegGrab ? " REF" : "";
                                    string modeTag = isLegGrab ? "LEGGRAB" : recMode.ToString().ToUpperInvariant();
                                    string headerText = $"[{entry.idLabel}{refTag}] {clip.name} | {variantTag.ToUpperInvariant()} | {modeTag} | PARTNER=03-7 INIT";
                                    LipsyncPipelineTool.DrawPixelTextTopDown(combined, 14, 11, 2, headerText, new Color32(255, 240, 160, 255));
                                }

                                combined.Apply(false);
                                string suf = string.IsNullOrWhiteSpace(fileSuffix) ? "" : ("_" + fileSuffix.Trim().TrimStart('_'));
                                string fileName = $"{entry.idLabel.Replace('-', '_')}_{clip.name}_{variantTag}{suf}.png";
                                string pngPath = Path.Combine(outDirPath, fileName);
                                File.WriteAllBytes(pngPath, combined.EncodeToPNG());
                                outPngNorm = pngPath.Replace("\\", "/");
                                pngBytes = new FileInfo(pngPath).Length;
                            }

                            // Measure exact partner top surface Y directly underneath Milltina's lower breast skin footprint
                            float activeBreastSupportPlaneY = -1f;
                            if (!isLegGrab && enableBreastPartnerSquish && pClosedPos.Count > 0 && bodySmr != null && millBreastAllVertIdxs.Count > 0)
                            {
                                var bVertsNow = BakeMilltinaWorldVerts(bodySmr, tmpBake);
                                float bMinY = float.MaxValue, bMaxY = float.MinValue;
                                for (int bi = 0; bi < millBreastAllVertIdxs.Count; bi++)
                                {
                                    float vy = bVertsNow[millBreastAllVertIdxs[bi]].y;
                                    if (vy < bMinY) bMinY = vy;
                                    if (vy > bMaxY) bMaxY = vy;
                                }
                                float bLowCutY = Mathf.Lerp(bMinY, bMaxY, 0.45f);
                                var lowBreastXZ = new List<Vector2>(256);
                                float bMinX = float.MaxValue, bMaxX = float.MinValue, bMinZ = float.MaxValue, bMaxZ = float.MinValue;
                                for (int bi = 0; bi < millBreastAllVertIdxs.Count; bi += 2)
                                {
                                    Vector3 bv = bVertsNow[millBreastAllVertIdxs[bi]];
                                    if (bv.y > bLowCutY) continue;
                                    lowBreastXZ.Add(new Vector2(bv.x, bv.z));
                                    if (bv.x < bMinX) bMinX = bv.x;
                                    if (bv.x > bMaxX) bMaxX = bv.x;
                                    if (bv.z < bMinZ) bMinZ = bv.z;
                                    if (bv.z > bMaxZ) bMaxZ = bv.z;
                                }
                                float maxPartnerUnderY = -1f;
                                for (int pi = 0; pi < pClosedPos.Count; pi++)
                                {
                                    Vector3 pv = pClosedPos[pi];
                                    if (pv.x < bMinX - 0.015f || pv.x > bMaxX + 0.015f) continue;
                                    if (pv.z < bMinZ - 0.015f || pv.z > bMaxZ + 0.015f) continue;
                                    if (pv.y > 0.28f) continue;
                                    bool underBreast = false;
                                    for (int li = 0; li < lowBreastXZ.Count; li++)
                                    {
                                        float dx = pv.x - lowBreastXZ[li].x;
                                        float dz = pv.z - lowBreastXZ[li].y;
                                        if (dx * dx + dz * dz <= 0.018f * 0.018f) { underBreast = true; break; }
                                    }
                                    if (underBreast && pv.y > maxPartnerUnderY) maxPartnerUnderY = pv.y;
                                }
                                if (maxPartnerUnderY > 0.05f)
                                {
                                    activeBreastSupportPlaneY = maxPartnerUnderY + breastPartnerPadM;
                                    ctrl.SetExternalSupportSurface(activeBreastSupportPlaneY, 0.20f, 0.25f);
                                    const float kUnderSpreadBulge = 0.36f;
                                    bool overrideHandSquishWithPartner = recMode != HandContactMode.ForearmCradleHug
                                        && !(recMode == HandContactMode.LateralArmSqueeze && bMinY >= activeBreastSupportPlaneY);
                                    gpz.SetExternalUndersideSquishPlane(overrideHandSquishWithPartner, activeBreastSupportPlaneY, 1.0f, 0.068f, 0.012f, kUnderSpreadBulge, 0.24f, overrideHandSquishWithPartner);
                                    rig.SetExternalUndersideSquishMirror(overrideHandSquishWithPartner, activeBreastSupportPlaneY, 1.0f, 0.068f, 0.012f, kUnderSpreadBulge, 0.24f, overrideHandSquishWithPartner);
                                    SettleAtT0(10);
                                    // Capture frame-0 world head orientation after W-sit & partner settle (anchor for head-sway suppression)
                                    ApplyPostPoseForeAftAndHeadStabilize(true);
                                }
                            }

                            if (!isLegGrab && recMode != HandContactMode.ForearmCradleHug && pClosedPos.Count > 0 && bodySmr != null && (solveArmAngleFullCycle || explicitArmElbowPoleDeg < 100f))
                            {
                                if (!hasFrame0HeadWorld) ApplyPostPoseForeAftAndHeadStabilize(true);
                                Transform mLElbT = animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
                                Transform mRElbT = animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
                                rig.SetJointAngleOverrides(true, rig.wristDorsiflexOffsetDeg, rig.wristYawOffsetDeg, rig.wristRollOffsetDeg, +25f);
                                SettleAtT0(6);
                                float posScore = (mLElbT != null && mRElbT != null)
                                    ? 2.0f * (0.5f * (mLElbT.position.y + mRElbT.position.y)) + 0.6f * Mathf.Abs(mRElbT.position.x - mLElbT.position.x)
                                    : 0f;
                                rig.SetJointAngleOverrides(true, rig.wristDorsiflexOffsetDeg, rig.wristYawOffsetDeg, rig.wristRollOffsetDeg, -25f);
                                SettleAtT0(6);
                                float negScore = (mLElbT != null && mRElbT != null)
                                    ? 2.0f * (0.5f * (mLElbT.position.y + mRElbT.position.y)) + 0.6f * Mathf.Abs(mRElbT.position.x - mLElbT.position.x)
                                    : 0f;
                                float upSign = (posScore >= negScore) ? +1f : -1f;

                                if (explicitArmElbowPoleDeg < 100f)
                                {
                                    solvedArmpitOpenDeg = upSign * explicitArmElbowPoleDeg;
                                    if (Mathf.Abs(solvedArmpitOpenDeg) > 0.1f)
                                        rig.SetJointAngleOverrides(true, rig.wristDorsiflexOffsetDeg, rig.wristYawOffsetDeg, rig.wristRollOffsetDeg, solvedArmpitOpenDeg);
                                    else
                                        rig.ClearJointAngleOverrides();
                                    SettleAtT0(8);
                                }
                                else
                                {
                                    float bestSignedPole = 0f;
                                    int bestCyclePen = int.MaxValue;
                                    float bestCycleClear = -999f;
                                    float capPole = Mathf.Clamp(maxArmpitOpenDeg, 10f, 60f);
                                    bool foundCleanPole = false;
                                    for (float magDeg = 0f; magDeg <= capPole + 0.01f && !foundCleanPole; magDeg += 5f)
                                    {
                                        float[] signs = magDeg < 0.1f ? new[] { 1f } : new[] { upSign, -upSign };
                                        for (int si = 0; si < signs.Length; si++)
                                        {
                                            float candSigned = signs[si] * magDeg;
                                            if (Mathf.Abs(candSigned) > 0.1f)
                                                rig.SetJointAngleOverrides(true, rig.wristDorsiflexOffsetDeg, rig.wristYawOffsetDeg, rig.wristRollOffsetDeg, candSigned);
                                            else
                                                rig.ClearJointAngleOverrides();
                                            SettleAtT0(6);

                                            int worstPen = 0;
                                            float worstClr = 999f;
                                            const int kCheckF = 24;
                                            int startCf = isAlternatingLRClip ? -8 : 0;
                                            for (int cf = startCf; cf < kCheckF; cf++)
                                            {
                                                int idxC = ((cf % kCheckF) + kCheckF) % kCheckF;
                                                double tC = clip.length > 1e-4f ? (clip.length * idxC) / kCheckF : 0.0;
                                                aPlay.SetTime(tC);
                                                graph.Evaluate(0f);
                                                ApplyMotionAmpDampingIfEnabled();
                                                ApplyDeepSeizaIfEnabled(false, true);
                                                ApplyPostPoseForeAftAndHeadStabilize(false);
                                                rig.StepHandFit(dt);
                                                ctrl.StepSoftBody(dt);
                                                if (cf < 0) continue;
                                                var cVerts = BakeMilltinaWorldVerts(bodySmr, tmpBake);
                                                EvaluateSignedClearanceAgainstPartner(cVerts, millArmVertIdxs, 2, pClosedPos, pClosedNrm, out float fc, out int fp, out _, out _);
                                                if (fc < worstClr) worstClr = fc;
                                                if (fp > worstPen) worstPen = fp;
                                            }
                                            bool isBetterPole = false;
                                            if (worstPen == 0 && bestCyclePen > 0)
                                            {
                                                isBetterPole = true;
                                            }
                                            else if (worstPen == 0 && bestCyclePen == 0)
                                            {
                                                isBetterPole = worstClr > bestCycleClear + 0.5f;
                                            }
                                            else if (bestCyclePen > 0)
                                            {
                                                // Avoid extreme chicken-wing pole jumps (+60 deg) for negligible 1-2 vertex differences
                                                float candCost = worstPen * 2.0f + Mathf.Abs(candSigned) * 0.35f;
                                                float bestCost = bestCyclePen * 2.0f + Mathf.Abs(bestSignedPole) * 0.35f;
                                                isBetterPole = candCost < bestCost - 0.01f;
                                            }
                                            if (isBetterPole)
                                            {
                                                bestCyclePen = worstPen;
                                                bestCycleClear = worstClr;
                                                bestSignedPole = candSigned;
                                            }
                                            if (worstPen == 0 && worstClr >= targetArmClearMm)
                                            {
                                                bestCyclePen = worstPen;
                                                bestCycleClear = worstClr;
                                                bestSignedPole = candSigned;
                                                foundCleanPole = true;
                                                break;
                                            }
                                        }
                                    }
                                    solvedArmpitOpenDeg = bestSignedPole;
                                    if (Mathf.Abs(solvedArmpitOpenDeg) > 0.1f)
                                        rig.SetJointAngleOverrides(true, rig.wristDorsiflexOffsetDeg, rig.wristYawOffsetDeg, rig.wristRollOffsetDeg, solvedArmpitOpenDeg);
                                    else
                                        rig.ClearJointAngleOverrides();
                                    SettleAtT0(10);
                                }
                            }

                            if ((diagnoseOnly && diagVideoFrames > 0) || (!diagnoseOnly && recordVideo && cam != null))
                            {
                                bool doRenderMp4 = !diagnoseOnly && recordVideo;
                                int totalF = doRenderMp4 ? Mathf.Max(1, videoFrames) : Mathf.Max(1, diagVideoFrames);
                                int vFps = Mathf.Max(1, videoFps);
                                float vDt = 1f / vFps;
                                string tempFramesDir = doRenderMp4
                                    ? Path.Combine(outDirPath, $"_tmp_seiza_frames_{entry.idLabel}_{Guid.NewGuid():N}")
                                    : null;
                                if (doRenderMp4) Directory.CreateDirectory(tempFramesDir);

                                Vector3 refKneeL0 = mLKneeT != null ? mLKneeT.position : Vector3.zero;
                                Vector3 refFootL0 = mLFootT != null ? mLFootT.position : Vector3.zero;
                                float vCleavWorstMinMm = 999f, vCleavMidSumMm = 0f, vCleavFrontSumMm = 0f;
                                int vCleavSamples = 0, vCleavMaxCross = 0, vCleavMaxOvlBins = 0;
                                float vArmMinMm = 999f, vWaistMinMm = 999f;
                                int vArmMaxPen = 0, vWaistMaxPen = 0;
                                float vBreastCpuMinMm = 999f, vBreastGpuMinMm = 999f;
                                int vBreastCpuMaxPen = 0, vBreastGpuMaxPen = 0;
                                int vDentFrames = 0;
                                float vLatMaxMm = 0f, vDepthMinMm = 999f, vDepthMaxMm = -999f;
                                float vKneeSlideMaxMm = 0f, vFootSlideMaxMm = 0f, vMillMinY = 999f;
                                float vTipYMin = 999f, vTipYMax = -999f;
                                float vTipZMin = 999f, vTipZMax = -999f;
                                float vBreastZMin = 999f, vBreastZMax = -999f;
                                float vHeadRotMaxDeg = 0f;
                                float vPlugMinCenterCoverMm = 999f, vPlugMinFrontMarginMm = 999f, vPlugMinSternumClearMm = 999f;
                                float vFrontOfPlugGapSumMm = 0f, vFrontOfPlugGapMinMm = 999f, vFrontOfPlugGapMaxMm = -999f;
                                int vFrontOfPlugSamples = 0, vFrontOfPlugOvlBins = 0;
                                float vGpuPalmMinMm = 999f, vGpuIdxPMinMm = 999f, vGpuLitPMinMm = 999f, vGpuUlnarHeelMinMm = 999f;
                                float vGpuPalmMaxMm = -999f, vGpuIdxPMaxMm = -999f, vGpuLitPMaxMm = -999f, vGpuIdxTMaxMm = -999f, vGpuLitTMaxMm = -999f, vGpuThDMaxMm = -999f, vGpuThTMaxMm = -999f;
                                float vGpuLitIMinMm = 999f, vGpuLitDMinMm = 999f, vGpuLitTMinMm = 999f, vGpuThDMinMm = 999f, vGpuThTMinMm = 999f;
                                float vLitTwistPMax = 0f, vLitTwistIMax = 0f, vLitTwistDMax = 0f;
                                float vThTwistPMax = 0f, vThTwistIMax = 0f, vThTwistDMax = 0f;
                                float vThSwingPMax = 0f, vThSwingIMax = 0f, vThSwingDMax = 0f;
                                float vThSideIMax = 0f, vThSideDMax = 0f, vThFlexIMin = 999f, vThFlexIMax = -999f, vThFlexDMin = 999f, vThFlexDMax = -999f;
                                float vThProxFlexMin = 999f, vThProxFlexMax = -999f, vThProxSpreadMin = 999f, vThProxSpreadMax = -999f;
                                float vThProxGapMin = 999f, vThInterGapMin = 999f, vThInterGapMax = -999f;
                                float vMeshUlnarMinMm = 999f, vMeshLitMinMm = 999f, vMeshThmMinMm = 999f;
                                int vMeshUlnarMaxPen = 0, vMeshLitMaxPen = 0, vMeshThmMaxPen = 0;
                                bool hasPrevHandSample = false, hasPrev2HandSample = false;
                                Vector3 prevHandPosC = Vector3.zero, prev2HandPosC = Vector3.zero;
                                Quaternion prevHandRotC = Quaternion.identity, prev2HandRotC = Quaternion.identity;
                                float vHandPosJitterMaxMm = 0f, vHandRotStepMaxDeg = 0f;
                                var pLegOnlyPos = new List<Vector3>(4096);
                                var pLegOnlyNrm = new List<Vector3>(4096);
                                float vArmLegMinMm = 999f;
                                int vArmLegMaxPen = 0, vArmLegPenFrames = 0, vArmLegWorstFrame = -1;
                                string vArmLegWorstInfo = "none";
                                if (!doRenderMp4 && solver != null && solver.PartnerAnimator != null)
                                {
                                    var pLegTrans = new HashSet<Transform>();
                                    void AddPLegTree(Transform r) { if (r == null) return; pLegTrans.Add(r); for (int ci = 0; ci < r.childCount; ci++) AddPLegTree(r.GetChild(ci)); }
                                    AddPLegTree(solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftUpperLeg));
                                    AddPLegTree(solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.RightUpperLeg));
                                    for (int ri = 0; ri < spawnRes.Renderers.Length; ri++)
                                    {
                                        var ps = spawnRes.Renderers[ri];
                                        if (ps == null || !ps.enabled || ps.sharedMesh == null) continue;
                                        var pb = ps.bones;
                                        var pbw = ps.sharedMesh.boneWeights;
                                        var pLegIdxSet = new HashSet<int>();
                                        for (int bi = 0; bi < pb.Length; bi++) if (pb[bi] != null && pLegTrans.Contains(pb[bi])) pLegIdxSet.Add(bi);
                                        ps.BakeMesh(tmpBake, true);
                                        tmpBake.RecalculateNormals();
                                        var vv = tmpBake.vertices;
                                        var nn = tmpBake.normals;
                                        var l2w = ps.transform.localToWorldMatrix;
                                        for (int vi = 0; vi < vv.Length && vi < pbw.Length; vi++)
                                        {
                                            var bw = pbw[vi];
                                            float wLeg = (pLegIdxSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f)
                                                       + (pLegIdxSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f)
                                                       + (pLegIdxSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f)
                                                       + (pLegIdxSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                                            if (wLeg < 0.35f) continue;
                                            pLegOnlyPos.Add(l2w.MultiplyPoint3x4(vv[vi]));
                                            Vector3 wn = vi < nn.Length ? l2w.MultiplyVector(nn[vi]) : Vector3.up;
                                            pLegOnlyNrm.Add(wn.sqrMagnitude > 1e-8f ? wn.normalized : Vector3.up);
                                        }
                                    }
                                }
                                var vPhaseTrace = new System.Text.StringBuilder();
                                if (!hasFrame0HeadWorld) ApplyPostPoseForeAftAndHeadStabilize(true);
                                string sufVid = string.IsNullOrWhiteSpace(fileSuffix) ? "" : ("_" + fileSuffix.Trim().TrimStart('_'));
                                string mp4FileName = $"{entry.idLabel.Replace('-', '_')}_{clip.name}_{variantTag}{sufVid}.mp4";
                                string mp4Path = Path.Combine(outDirPath, mp4FileName);

                                try
                                {
                                    float vF0TipY = 999f;
                                    float vHugL2RMinMm = 999f, vHugL2RMaxMm = -999f; int vHugL2RMaxPen = 0;
                                    float vHugR2LMinMm = 999f, vHugR2LMaxMm = -999f; int vHugR2LMaxPen = 0;
                                    float vHugRVsBrMinMm = 999f; int vHugRVsBrMaxPen = 0;
                                    float vHugForeBrMinMm = 999f, vHugForeBrMaxMm = -999f;
                                    float vHugGpuPushMaxMm = 0f, vHugGpuBulgeMaxMm = 0f; int vHugGpuCraterMax = 0;
                                    float vHugElRYMin = 999f, vHugElRYMax = -999f;

                                    // Warm-up with locked W-sit anchor for seamless start:
                                    // For alternating L/R clips (03-4) or vertical-pump clips (03-5), run 1 full periodic cycle ending at t=0!
                                    bool usePeriodicPumpWarmup = isAlternatingLRClip || wsitVerticalLiftM > 1e-5f || forearmVerticalPumpM > 1e-5f;
                                    int warmSteps = usePeriodicPumpWarmup
                                        ? ((doRenderMp4 || totalF >= 60) ? Mathf.Max(24, Mathf.RoundToInt(clip.length * vFps)) : Mathf.Max(24, totalF))
                                        : 12;
                                    for (int w = 0; w < warmSteps; w++)
                                    {
                                        double tWarm = (usePeriodicPumpWarmup && clip.length > 1e-4f)
                                            ? ((doRenderMp4 || totalF >= 60) ? ((w * (double)vDt) % clip.length) : ((clip.length * w) / warmSteps))
                                            : 0.0;
                                        aPlay.SetTime(tWarm);
                                        graph.Evaluate(0f);
                                        ApplyMotionAmpDampingIfEnabled();
                                        ApplyDeepSeizaIfEnabled(false, true);
                                        ApplyPostPoseForeAftAndHeadStabilize(false);
                                        if (!isLegGrab) rig.StepHandFit(vDt);
                                        foreach (var sp in springBones)
                                            if (sp != null && sp.isActiveAndEnabled) sp.ManualUpdate(vDt);
                                        ctrl.StepSoftBody(vDt);
                                        gpz.ApplyGPZContactsToRenderer();
                                    }

                                    for (int f = 0; f < totalF; f++)
                                    {
                                        double tSec = (clip.length > 1e-4f)
                                            ? ((doRenderMp4 || totalF >= 60) ? ((f * (double)vDt) % clip.length) : ((clip.length * f) / totalF))
                                            : 0.0;
                                        aPlay.SetTime(tSec);
                                        graph.Evaluate(0f);
                                        ApplyMotionAmpDampingIfEnabled();
                                        ApplyDeepSeizaIfEnabled(false, true);
                                        ApplyPostPoseForeAftAndHeadStabilize(false);
                                        if (!isLegGrab) rig.StepHandFit(vDt);
                                        foreach (var sp in springBones)
                                            if (sp != null && sp.isActiveAndEnabled) sp.ManualUpdate(vDt);
                                        ctrl.StepSoftBody(vDt);
                                        gpz.ApplyGPZContactsToRenderer();

                                        if (hasFrame0HeadWorld && mHeadT != null)
                                        {
                                            float hAng = Quaternion.Angle(f0HeadWorldRot, mHeadT.rotation);
                                            if (hAng > vHeadRotMaxDeg) vHeadRotMaxDeg = hAng;
                                        }
                                        if (gpz.LastDentActive) vDentFrames++;
                                        gpz.GetLiveCleavageSocketWorld(CleavageSocketMode.Normal, out Vector3 fSPos, out _);
                                        if (f == 0) vF0TipY = fSPos.y;
                                        if (mRLowerArmT != null)
                                        {
                                            if (mRLowerArmT.position.y < vHugElRYMin) vHugElRYMin = mRLowerArmT.position.y;
                                            if (mRLowerArmT.position.y > vHugElRYMax) vHugElRYMax = mRLowerArmT.position.y;
                                        }
                                        if (fSPos.y < vTipYMin) vTipYMin = fSPos.y;
                                        if (fSPos.y > vTipYMax) vTipYMax = fSPos.y;
                                        if (fSPos.z < vTipZMin) vTipZMin = fSPos.z;
                                        if (fSPos.z > vTipZMax) vTipZMax = fSPos.z;
                                        if (ctrl.breastLeft != null && ctrl.breastRight != null)
                                        {
                                            float bz = 0.5f * (ctrl.breastLeft.position.z + ctrl.breastRight.position.z);
                                            if (bz < vBreastZMin) vBreastZMin = bz;
                                            if (bz > vBreastZMax) vBreastZMax = bz;
                                        }
                                        float fProj = Vector3.Dot(fSPos - activePlugBase, activePlugAxis);
                                        float fLatMm = Vector3.Distance(fSPos, activePlugBase + activePlugAxis * fProj) * 1000f;
                                        float fDepthMm = Vector3.Dot(activePlugTip - fSPos, activePlugAxis) * 1000f;
                                        if (fLatMm > vLatMaxMm) vLatMaxMm = fLatMm;
                                        if (fDepthMm < vDepthMinMm) vDepthMinMm = fDepthMm;
                                        if (fDepthMm > vDepthMaxMm) vDepthMaxMm = fDepthMm;

                                        if (mLKneeT != null) vKneeSlideMaxMm = Mathf.Max(vKneeSlideMaxMm, Vector3.Distance(mLKneeT.position, refKneeL0) * 1000f);
                                        if (mLFootT != null) vFootSlideMaxMm = Mathf.Max(vFootSlideMaxMm, Vector3.Distance(mLFootT.position, refFootL0) * 1000f);

                                        bool sampleDiag = !doRenderMp4 || (f % 4 == 0);
                                        if (sampleDiag && bodySmr != null)
                                        {
                                            var fVerts = BakeMilltinaWorldVerts(bodySmr, tmpBake);
                                            for (int vi = 0; vi < fVerts.Length; vi += 4)
                                                if (fVerts[vi].y < vMillMinY) vMillMinY = fVerts[vi].y;

                                            MeasureBreastCleavage(fVerts, out float cW, out _, out float cM, out float cF, out int cCross, out _, out int cOvl);
                                            if (cW < vCleavWorstMinMm) vCleavWorstMinMm = cW;
                                            if (cM < 900f) { vCleavMidSumMm += cM; vCleavFrontSumMm += (cF < 900f ? cF : cM); vCleavSamples++; }
                                            if (cCross > vCleavMaxCross) vCleavMaxCross = cCross;
                                            if (cOvl > vCleavMaxOvlBins) vCleavMaxOvlBins = cOvl;

                                            // Measure live plug containment inside Milltina's breast cleavage at the plug's mid height
                                            if (millBreastAllVertIdxs.Count > 0 && Mathf.Abs(activePlugAxis.y) > 0.2f)
                                            {
                                                float yMidP = Mathf.Clamp(0.5f * (activePlugBase.y + activePlugTip.y), activePlugBase.y + 0.03f, activePlugTip.y - 0.02f);
                                                float tPlug = (yMidP - activePlugBase.y) / activePlugAxis.y;
                                                Vector3 plugAtY = activePlugBase + activePlugAxis * tPlug;
                                                float innerFrontZ = -999f, innerBackZ = 999f;
                                                for (int bi = 0; bi < millBreastAllVertIdxs.Count; bi++)
                                                {
                                                    Vector3 bv = fVerts[millBreastAllVertIdxs[bi]];
                                                    if (Mathf.Abs(bv.y - yMidP) > 0.038f) continue;
                                                    if (Mathf.Abs(bv.x - plugAtY.x) > 0.048f) continue;
                                                    if (bv.z > innerFrontZ) innerFrontZ = bv.z;
                                                    if (bv.z < innerBackZ) innerBackZ = bv.z;
                                                }
                                                if (innerFrontZ > -900f)
                                                {
                                                    float ctrCov = (innerFrontZ - plugAtY.z) * 1000f;
                                                    float frtMgn = (innerFrontZ - (plugAtY.z + 0.017f)) * 1000f;
                                                    if (ctrCov < vPlugMinCenterCoverMm) vPlugMinCenterCoverMm = ctrCov;
                                                    if (frtMgn < vPlugMinFrontMarginMm) vPlugMinFrontMarginMm = frtMgn;
                                                }
                                                if (innerBackZ < 900f)
                                                {
                                                    float stClr = ((plugAtY.z - 0.017f) - innerBackZ) * 1000f;
                                                    if (stClr < vPlugMinSternumClearMm) vPlugMinSternumClearMm = stClr;
                                                }
                                                // Measure L<->R breast gap STRICTLY IN FRONT OF THE PLUG (v.z >= plugAtY.z + 0.014m)
                                                float fopCutZ = plugAtY.z + 0.014f;
                                                const int FNY = 12, FNZ = 12;
                                                float[,] fopLX = new float[FNY, FNZ];
                                                float[,] fopRX = new float[FNY, FNZ];
                                                for (int a = 0; a < FNY; a++) for (int b = 0; b < FNZ; b++) { fopLX[a, b] = -999f; fopRX[a, b] = 999f; }
                                                float fopY0 = yMidP - 0.06f;
                                                float xSignW = (ctrl.breastLeft.position.x < ctrl.breastRight.position.x) ? 1f : -1f;
                                                for (int bi = 0; bi < millLBreastVertIdxs.Count; bi++)
                                                {
                                                    Vector3 bv = fVerts[millLBreastVertIdxs[bi]];
                                                    if (bv.z < fopCutZ) continue;
                                                    int iy = Mathf.FloorToInt((bv.y - fopY0) / 0.012f);
                                                    int iz = Mathf.FloorToInt((bv.z - fopCutZ) / 0.012f);
                                                    float sx = bv.x * xSignW;
                                                    if (iy >= 0 && iy < FNY && iz >= 0 && iz < FNZ && sx > fopLX[iy, iz]) fopLX[iy, iz] = sx;
                                                }
                                                for (int bi = 0; bi < millRBreastVertIdxs.Count; bi++)
                                                {
                                                    Vector3 bv = fVerts[millRBreastVertIdxs[bi]];
                                                    if (bv.z < fopCutZ) continue;
                                                    int iy = Mathf.FloorToInt((bv.y - fopY0) / 0.012f);
                                                    int iz = Mathf.FloorToInt((bv.z - fopCutZ) / 0.012f);
                                                    float sx = bv.x * xSignW;
                                                    if (iy >= 0 && iy < FNY && iz >= 0 && iz < FNZ && sx < fopRX[iy, iz]) fopRX[iy, iz] = sx;
                                                }
                                                float fopBestMm = 999f;
                                                int fopOvl = 0;
                                                for (int a = 0; a < FNY; a++)
                                                    for (int b = 0; b < FNZ; b++)
                                                    {
                                                        if (fopLX[a, b] <= -900f || fopRX[a, b] >= 900f) continue;
                                                        float gMm = (fopRX[a, b] - fopLX[a, b]) * 1000f;
                                                        if (gMm < fopBestMm) fopBestMm = gMm;
                                                        if (gMm < -0.5f) fopOvl++;
                                                    }
                                                if (fopBestMm < 900f)
                                                {
                                                    vFrontOfPlugGapSumMm += fopBestMm;
                                                    if (fopBestMm < vFrontOfPlugGapMinMm) vFrontOfPlugGapMinMm = fopBestMm;
                                                    if (fopBestMm > vFrontOfPlugGapMaxMm) vFrontOfPlugGapMaxMm = fopBestMm;
                                                    if (fopOvl > vFrontOfPlugOvlBins) vFrontOfPlugOvlBins = fopOvl;
                                                    vFrontOfPlugSamples++;
                                                }
                                                int phaseStep = Mathf.Max(1, totalF / 8);
                                                if (!doRenderMp4 && (f % phaseStep == 0))
                                                {
                                                    if (vPhaseTrace.Length > 0) vPhaseTrace.Append(" ");
                                                    float dyLR = (ctrl.breastLeft != null && ctrl.breastRight != null)
                                                        ? (ctrl.breastLeft.position.y - ctrl.breastRight.position.y) * 1000f
                                                        : 0f;
                                                    string thStr = "";
                                                    Transform ltP = animator.GetBoneTransform(HumanBodyBones.LeftThumbProximal);
                                                    Transform ltI = animator.GetBoneTransform(HumanBodyBones.LeftThumbIntermediate);
                                                    Transform ltD = animator.GetBoneTransform(HumanBodyBones.LeftThumbDistal);
                                                    Transform lhT = animator.GetBoneTransform(HumanBodyBones.LeftHand);
                                                    Transform lmPT = animator.GetBoneTransform(HumanBodyBones.LeftMiddleProximal);
                                                    Transform rtP = animator.GetBoneTransform(HumanBodyBones.RightThumbProximal);
                                                    Transform rtI = animator.GetBoneTransform(HumanBodyBones.RightThumbIntermediate);
                                                    Transform rtD = animator.GetBoneTransform(HumanBodyBones.RightThumbDistal);
                                                    Transform rhT = animator.GetBoneTransform(HumanBodyBones.RightHand);
                                                    Transform rmPT = animator.GetBoneTransform(HumanBodyBones.RightMiddleProximal);
                                                    if (ltP != null && ltI != null && ltD != null && lhT != null && lmPT != null &&
                                                        rtP != null && rtI != null && rtD != null && rhT != null && rmPT != null)
                                                    {
                                                        float lPI = Vector3.Angle((lmPT.position - lhT.position).normalized, (ltI.position - ltP.position).normalized);
                                                        float lID = Vector3.Angle((ltI.position - ltP.position).normalized, (ltD.position - ltI.position).normalized);
                                                        float rPI = Vector3.Angle((rmPT.position - rhT.position).normalized, (rtI.position - rtP.position).normalized);
                                                        float rID = Vector3.Angle((rtI.position - rtP.position).normalized, (rtD.position - rtI.position).normalized);
                                                        thStr = string.Format(CultureInfo.InvariantCulture, ",LTh={0:F0}/{1:F0},RTh={2:F0}/{3:F0}", lPI, lID, rPI, rID);
                                                    }
                                                    vPhaseTrace.AppendFormat(CultureInfo.InvariantCulture,
                                                        "f{0}(w={1:+0.0;-0.0},fop={2:+0.0;-0.0},mid={3:+0.0;-0.0},frt={4:+0.0;-0.0},dyLR={5:+0.0;-0.0}{6})",
                                                        f, lastStrokeWave, fopBestMm < 900f ? fopBestMm : 99f, cM < 900f ? cM : 99f, cF < 900f ? cF : 99f, dyLR, thStr);
                                                }
                                                if (!doRenderMp4 && !isLegGrab && millLBreastVertIdxs.Count > 0 && ctrl.breastLeft != null && ctrl.breastRight != null)
                                                {
                                                    // Evaluate exact GPU-squished breast gaps on Left hand (Palm, IdxP, LitP, UlnarHeel, LitI/D/T, ThumbD)
                                                    // AND swing-twist axial twist angles relative to T-pose bind rotations for Little & Thumb!
                                                    Vector3 sqOrigW = 0.5f * (ctrl.breastLeft.position + ctrl.breastRight.position);
                                                    Vector3[] fNrms = tmpBake.normals;
                                                    Matrix4x4 smrL2W = bodySmr.transform.localToWorldMatrix;
                                                    var lbPts = new Vector3[millLBreastVertIdxs.Count];
                                                    var lbNrms = new Vector3[millLBreastVertIdxs.Count];
                                                    for (int bi = 0; bi < millLBreastVertIdxs.Count; bi++)
                                                    {
                                                        int vi = millLBreastVertIdxs[bi];
                                                        Vector3 pW = fVerts[vi];
                                                        Vector3 nW = (fNrms != null && vi < fNrms.Length)
                                                            ? smrL2W.MultiplyVector(fNrms[vi]).normalized
                                                            : (pW - ctrl.breastLeft.position).normalized;
                                                        rig.ApplyExternalUndersideSquishToPoint(sqOrigW, ref pW, ref nW);
                                                        lbPts[bi] = pW;
                                                        lbNrms[bi] = nW;
                                                    }
                                                    float EvalGpuGapMm(Vector3 ptW, float radM)
                                                    {
                                                        float bestSq = float.MaxValue;
                                                        int bestI = 0;
                                                        for (int bi = 0; bi < lbPts.Length; bi++)
                                                        {
                                                            float sq = (ptW - lbPts[bi]).sqrMagnitude;
                                                            if (sq < bestSq) { bestSq = sq; bestI = bi; }
                                                        }
                                                        Vector3 diff = ptW - lbPts[bestI];
                                                        float sDot = Vector3.Dot(diff, lbNrms[bestI]);
                                                        float signedM = sDot < 0f ? sDot : Mathf.Sqrt(bestSq);
                                                        return (signedM - radM) * 1000f;
                                                    }
                                                    float MeasureAxialTwistDeg(Transform boneT, Quaternion bindLocalRot, Vector3 boneAxisL)
                                                    {
                                                        if (boneT == null || boneAxisL.sqrMagnitude < 1e-6f) return 0f;
                                                        Quaternion delta = Quaternion.Inverse(bindLocalRot) * boneT.localRotation;
                                                        Vector3 a = boneAxisL.normalized;
                                                        Vector3 qv = new Vector3(delta.x, delta.y, delta.z);
                                                        Vector3 proj = Vector3.Dot(qv, a) * a;
                                                        Quaternion twist = new Quaternion(proj.x, proj.y, proj.z, delta.w);
                                                        float mag = Mathf.Sqrt(twist.x * twist.x + twist.y * twist.y + twist.z * twist.z + twist.w * twist.w);
                                                        if (mag < 1e-6f) return 0f;
                                                        twist.x /= mag; twist.y /= mag; twist.z /= mag; twist.w /= mag;
                                                        float ang = 2f * Mathf.Acos(Mathf.Clamp(Mathf.Abs(twist.w), 0f, 1f)) * Mathf.Rad2Deg;
                                                        return ang;
                                                    }
                                                    Transform gLh = animator.GetBoneTransform(HumanBodyBones.LeftHand);
                                                    Transform gIdxP = animator.GetBoneTransform(HumanBodyBones.LeftIndexProximal);
                                                    Transform gIdxI = animator.GetBoneTransform(HumanBodyBones.LeftIndexIntermediate);
                                                    Transform gIdxD = animator.GetBoneTransform(HumanBodyBones.LeftIndexDistal);
                                                    Transform gMidP = animator.GetBoneTransform(HumanBodyBones.LeftMiddleProximal);
                                                    Transform gLitP = animator.GetBoneTransform(HumanBodyBones.LeftLittleProximal);
                                                    Transform gLitI = animator.GetBoneTransform(HumanBodyBones.LeftLittleIntermediate);
                                                    Transform gLitD = animator.GetBoneTransform(HumanBodyBones.LeftLittleDistal);
                                                    Transform gThP = animator.GetBoneTransform(HumanBodyBones.LeftThumbProximal);
                                                    Transform gThI = animator.GetBoneTransform(HumanBodyBones.LeftThumbIntermediate);
                                                    Transform gThD = animator.GetBoneTransform(HumanBodyBones.LeftThumbDistal);
                                                    if (gLh != null && mChestT != null)
                                                    {
                                                        Vector3 curHP = mChestT.InverseTransformPoint(gLh.position);
                                                        Quaternion curHR = Quaternion.Inverse(mChestT.rotation) * gLh.rotation;
                                                        if (hasPrevHandSample)
                                                        {
                                                            float rotStep = Quaternion.Angle(prevHandRotC, curHR);
                                                            if (rotStep > vHandRotStepMaxDeg) vHandRotStepMaxDeg = rotStep;
                                                            if (hasPrev2HandSample)
                                                            {
                                                                float posAccelMm = ((curHP - prevHandPosC) - (prevHandPosC - prev2HandPosC)).magnitude * 1000f;
                                                                if (posAccelMm > vHandPosJitterMaxMm) vHandPosJitterMaxMm = posAccelMm;
                                                            }
                                                            prev2HandPosC = prevHandPosC;
                                                            prev2HandRotC = prevHandRotC;
                                                            hasPrev2HandSample = true;
                                                        }
                                                        prevHandPosC = curHP;
                                                        prevHandRotC = curHR;
                                                        hasPrevHandSample = true;
                                                    }
                                                    if (gLh != null && gIdxP != null && gMidP != null && gLitP != null)
                                                    {
                                                        Vector3 palmW = Vector3.Lerp(gLh.position, gMidP.position, 0.5f);
                                                        Vector3 radDirW = (gIdxP.position - gLitP.position).normalized;
                                                        Vector3 ulnarHeelW = Vector3.Lerp(gLh.position, gLitP.position, 0.45f) - radDirW * 0.006f;
                                                        float gPm = EvalGpuGapMm(palmW, 0.009f);
                                                        float gIp = EvalGpuGapMm(gIdxP.position, 0.0085f);
                                                        float gLp = EvalGpuGapMm(gLitP.position, 0.0085f);
                                                        vGpuPalmMinMm = Mathf.Min(vGpuPalmMinMm, gPm); vGpuPalmMaxMm = Mathf.Max(vGpuPalmMaxMm, gPm);
                                                        vGpuIdxPMinMm = Mathf.Min(vGpuIdxPMinMm, gIp); vGpuIdxPMaxMm = Mathf.Max(vGpuIdxPMaxMm, gIp);
                                                        vGpuLitPMinMm = Mathf.Min(vGpuLitPMinMm, gLp); vGpuLitPMaxMm = Mathf.Max(vGpuLitPMaxMm, gLp);
                                                        vGpuUlnarHeelMinMm = Mathf.Min(vGpuUlnarHeelMinMm, EvalGpuGapMm(ulnarHeelW, 0.0095f));
                                                    }
                                                    if (gIdxI != null && gIdxD != null)
                                                    {
                                                        float lenID = Mathf.Max(0.012f, Vector3.Distance(gIdxI.position, gIdxD.position));
                                                        Vector3 iTipW = gIdxD.position + gIdxD.TransformDirection(lIdxDistAxisL).normalized * (lenID * 0.82f);
                                                        vGpuIdxTMaxMm = Mathf.Max(vGpuIdxTMaxMm, EvalGpuGapMm(iTipW, 0.0055f));
                                                    }
                                                    if (gLitP != null && gLitI != null && gLitD != null)
                                                    {
                                                        vGpuLitIMinMm = Mathf.Min(vGpuLitIMinMm, EvalGpuGapMm(gLitI.position, 0.0075f));
                                                        vGpuLitDMinMm = Mathf.Min(vGpuLitDMinMm, EvalGpuGapMm(gLitD.position, 0.0065f));
                                                        float lenID = Mathf.Max(0.012f, Vector3.Distance(gLitI.position, gLitD.position));
                                                        Vector3 tipW = gLitD.position + gLitD.TransformDirection(lLitDistAxisL).normalized * (lenID * 0.82f);
                                                        float gLt = EvalGpuGapMm(tipW, 0.0055f);
                                                        vGpuLitTMinMm = Mathf.Min(vGpuLitTMinMm, gLt); vGpuLitTMaxMm = Mathf.Max(vGpuLitTMaxMm, gLt);
                                                        vLitTwistPMax = Mathf.Max(vLitTwistPMax, MeasureAxialTwistDeg(gLitP, rig.GetFingerBindLocalRotation(true, 9), gLitP.InverseTransformDirection((gLitI.position - gLitP.position).normalized)));
                                                        vLitTwistIMax = Mathf.Max(vLitTwistIMax, MeasureAxialTwistDeg(gLitI, rig.GetFingerBindLocalRotation(true, 10), gLitI.InverseTransformDirection((gLitD.position - gLitI.position).normalized)));
                                                        vLitTwistDMax = Mathf.Max(vLitTwistDMax, MeasureAxialTwistDeg(gLitD, rig.GetFingerBindLocalRotation(true, 11), lLitDistAxisL));
                                                    }
                                                    if (gThP != null && gThI != null && gThD != null)
                                                    {
                                                        float gTd = EvalGpuGapMm(gThD.position, 0.0060f);
                                                        vGpuThDMinMm = Mathf.Min(vGpuThDMinMm, gTd); vGpuThDMaxMm = Mathf.Max(vGpuThDMaxMm, gTd);
                                                        float lenThID = Mathf.Max(0.013f, Vector3.Distance(gThI.position, gThD.position));
                                                        Vector3 thTipW = gThD.position + gThD.TransformDirection(lThDistAxisL).normalized * (lenThID * 0.85f);
                                                        float gTt = EvalGpuGapMm(thTipW, 0.0048f);
                                                        vGpuThTMinMm = Mathf.Min(vGpuThTMinMm, gTt); vGpuThTMaxMm = Mathf.Max(vGpuThTMaxMm, gTt);
                                                        vThTwistPMax = Mathf.Max(vThTwistPMax, MeasureAxialTwistDeg(gThP, rig.GetThumbBindLocalRotation(true, 0), gThP.InverseTransformDirection((gThI.position - gThP.position).normalized)));
                                                        vThTwistIMax = Mathf.Max(vThTwistIMax, MeasureAxialTwistDeg(gThI, rig.GetThumbBindLocalRotation(true, 1), gThI.InverseTransformDirection((gThD.position - gThI.position).normalized)));
                                                        vThTwistDMax = Mathf.Max(vThTwistDMax, MeasureAxialTwistDeg(gThD, rig.GetThumbBindLocalRotation(true, 2), lThDistAxisL));
                                                        vThSwingPMax = Mathf.Max(vThSwingPMax, Quaternion.Angle(rig.GetThumbBindLocalRotation(true, 0), gThP.localRotation));
                                                        vThSwingIMax = Mathf.Max(vThSwingIMax, Quaternion.Angle(rig.GetThumbBindLocalRotation(true, 1), gThI.localRotation));
                                                        vThSwingDMax = Mathf.Max(vThSwingDMax, Quaternion.Angle(rig.GetThumbBindLocalRotation(true, 2), gThD.localRotation));
                                                        if (gLh != null && gIdxP != null && gMidP != null && gLitP != null)
                                                        {
                                                            // Decompose Inter & Dist bend into in-plane flexion (toward inner palm) vs lateral sideways kink!
                                                            Vector3 fW = (gMidP.position - gLh.position).normalized;
                                                            Vector3 rW = (gIdxP.position - gLitP.position).normalized;
                                                            Vector3 palmInW = Vector3.Cross(rW, fW).normalized; // Left hand inner palm
                                                            Vector3 vPI = (gThI.position - gThP.position).normalized;
                                                            Vector3 vID = (gThD.position - gThI.position).normalized;
                                                            Vector3 vDT = gThD.TransformDirection(lThDistAxisL).normalized;
                                                            Vector3 padI = Vector3.ProjectOnPlane(palmInW, vPI).normalized;
                                                            Vector3 sideI = Vector3.Cross(vPI, padI).normalized;
                                                            float flexI = Mathf.Atan2(Vector3.Dot(vID, padI), Vector3.Dot(vID, vPI)) * Mathf.Rad2Deg;
                                                            float sideIAng = Mathf.Atan2(Vector3.Dot(vID, sideI), Vector3.Dot(vID, vPI)) * Mathf.Rad2Deg;
                                                            vThFlexIMin = Mathf.Min(vThFlexIMin, flexI); vThFlexIMax = Mathf.Max(vThFlexIMax, flexI);
                                                            vThSideIMax = Mathf.Max(vThSideIMax, Mathf.Abs(sideIAng));
                                                            Vector3 padD = Vector3.ProjectOnPlane(palmInW, vID).normalized;
                                                            Vector3 sideD = Vector3.Cross(vID, padD).normalized;
                                                            float flexD = Mathf.Atan2(Vector3.Dot(vDT, padD), Vector3.Dot(vDT, vID)) * Mathf.Rad2Deg;
                                                            float sideDAng = Mathf.Atan2(Vector3.Dot(vDT, sideD), Vector3.Dot(vDT, vID)) * Mathf.Rad2Deg;
                                                            vThFlexDMin = Mathf.Min(vThFlexDMin, flexD); vThFlexDMax = Mathf.Max(vThFlexDMax, flexD);
                                                            vThSideDMax = Mathf.Max(vThSideDMax, Mathf.Abs(sideDAng));
                                                            // Proximal orientation in Hand frame: +Flex = toward inner palm, -Flex = bent backward! +Spread = toward radial!
                                                            float pFlex = Mathf.Asin(Mathf.Clamp(Vector3.Dot(vPI, palmInW), -1f, 1f)) * Mathf.Rad2Deg;
                                                            float pSpread = Mathf.Atan2(Vector3.Dot(vPI, rW), Vector3.Dot(vPI, fW)) * Mathf.Rad2Deg;
                                                            vThProxFlexMin = Mathf.Min(vThProxFlexMin, pFlex); vThProxFlexMax = Mathf.Max(vThProxFlexMax, pFlex);
                                                            vThProxSpreadMin = Mathf.Min(vThProxSpreadMin, pSpread); vThProxSpreadMax = Mathf.Max(vThProxSpreadMax, pSpread);
                                                            vThProxGapMin = Mathf.Min(vThProxGapMin, EvalGpuGapMm(gThP.position, 0.0080f));
                                                            float gTi = EvalGpuGapMm(gThI.position, 0.0070f);
                                                            vThInterGapMin = Mathf.Min(vThInterGapMin, gTi); vThInterGapMax = Mathf.Max(vThInterGapMax, gTi);
                                                        }
                                                    }
                                                    // Real skinned hand-mesh-vertex penetration vs actual GPU-squished Left breast mesh!
                                                    if (gLh != null && gIdxP != null && gLitP != null)
                                                    {
                                                        Vector3 palmMidRef = Vector3.Lerp(gLh.position, gMidP != null ? gMidP.position : gIdxP.position, 0.5f);
                                                        Vector3 ulnarDirW = (gLitP.position - gIdxP.position).normalized;
                                                        int fUlnarPen = 0, fLitPen = 0, fThmPen = 0;
                                                        for (int hi = 0; hi < millLHandPalmVertIdxs.Count; hi++)
                                                        {
                                                            Vector3 hv = fVerts[millLHandPalmVertIdxs[hi]];
                                                            // Ulnar (little-finger) half of the palm mesh
                                                            if (Vector3.Dot(hv - palmMidRef, ulnarDirW) < 0f) continue;
                                                            float gm = EvalGpuGapMm(hv, 0f);
                                                            if (gm < vMeshUlnarMinMm) vMeshUlnarMinMm = gm;
                                                            if (gm < -1.5f) fUlnarPen++;
                                                        }
                                                        for (int hi = 0; hi < millLLitVertIdxs.Count; hi++)
                                                        {
                                                            float gm = EvalGpuGapMm(fVerts[millLLitVertIdxs[hi]], 0f);
                                                            if (gm < vMeshLitMinMm) vMeshLitMinMm = gm;
                                                            if (gm < -1.5f) fLitPen++;
                                                        }
                                                        for (int hi = 0; hi < millLThmVertIdxs.Count; hi++)
                                                        {
                                                            float gm = EvalGpuGapMm(fVerts[millLThmVertIdxs[hi]], 0f);
                                                            if (gm < vMeshThmMinMm) vMeshThmMinMm = gm;
                                                            if (gm < -1.5f) fThmPen++;
                                                        }
                                                        if (fUlnarPen > vMeshUlnarMaxPen) vMeshUlnarMaxPen = fUlnarPen;
                                                        if (fLitPen > vMeshLitMaxPen) vMeshLitMaxPen = fLitPen;
                                                        if (fThmPen > vMeshThmMaxPen) vMeshThmMaxPen = fThmPen;
                                                    }
                                                }
                                            }

                                            if (!doRenderMp4 && (recMode == HandContactMode.ForearmCradleHug || recMode == HandContactMode.LateralArmSqueeze) &&
                                                millRArmNoHandVertIdxs.Count > 0 && millLArmNoHandVertIdxs.Count > 0 && millBreastAllVertIdxs.Count > 0)
                                            {
                                                bodySmr.BakeMesh(tmpBake, false);
                                                tmpBake.RecalculateNormals();
                                                var hnFalse = tmpBake.normals;
                                                Matrix4x4 hl2w = bodySmr.transform.localToWorldMatrix;
                                                var rArmCycP = new List<Vector3>(millRArmNoHandVertIdxs.Count);
                                                var rArmCycN = new List<Vector3>(millRArmNoHandVertIdxs.Count);
                                                for (int kk = 0; kk < millRArmNoHandVertIdxs.Count; kk++)
                                                {
                                                    int vi = millRArmNoHandVertIdxs[kk];
                                                    rArmCycP.Add(fVerts[vi]);
                                                    Vector3 wn = hl2w.MultiplyVector(hnFalse[vi]);
                                                    rArmCycN.Add(wn.sqrMagnitude > 1e-8f ? wn.normalized : Vector3.up);
                                                }
                                                var lArmCycP = new List<Vector3>(millLArmNoHandVertIdxs.Count);
                                                var lArmCycN = new List<Vector3>(millLArmNoHandVertIdxs.Count);
                                                for (int kk = 0; kk < millLArmNoHandVertIdxs.Count; kk++)
                                                {
                                                    int vi = millLArmNoHandVertIdxs[kk];
                                                    lArmCycP.Add(fVerts[vi]);
                                                    Vector3 wn = hl2w.MultiplyVector(hnFalse[vi]);
                                                    lArmCycN.Add(wn.sqrMagnitude > 1e-8f ? wn.normalized : Vector3.up);
                                                }
                                                var brCycP = new List<Vector3>(millBreastAllVertIdxs.Count);
                                                var brCycN = new List<Vector3>(millBreastAllVertIdxs.Count);
                                                for (int kk = 0; kk < millBreastAllVertIdxs.Count; kk++)
                                                {
                                                    int vi = millBreastAllVertIdxs[kk];
                                                    brCycP.Add(fVerts[vi]);
                                                    Vector3 wn = hl2w.MultiplyVector(hnFalse[vi]);
                                                    brCycN.Add(wn.sqrMagnitude > 1e-8f ? wn.normalized : Vector3.up);
                                                }
                                                EvaluateSignedClearanceAgainstPartner(fVerts, millLHandAllVertIdxs, 1, rArmCycP, rArmCycN, out float cL2R, out int pL2R, out _, out _);
                                                EvaluateSignedClearanceAgainstPartner(fVerts, millRHandAllVertIdxs, 1, lArmCycP, lArmCycN, out float cR2L, out int pR2L, out _, out _);
                                                EvaluateSignedClearanceAgainstPartner(fVerts, millRHandAllVertIdxs, 1, brCycP,   brCycN,   out float cRVsBr, out int pRVsBr, out _, out _);
                                                EvaluateSignedClearanceAgainstPartner(fVerts, millForearmVertIdxs,  1, brCycP,   brCycN,   out float cFBr, out _, out _, out _);
                                                if (cL2R < vHugL2RMinMm) vHugL2RMinMm = cL2R;
                                                if (cL2R > vHugL2RMaxMm) vHugL2RMaxMm = cL2R;
                                                if (pL2R > vHugL2RMaxPen) vHugL2RMaxPen = pL2R;
                                                if (cR2L < vHugR2LMinMm) vHugR2LMinMm = cR2L;
                                                if (cR2L > vHugR2LMaxMm) vHugR2LMaxMm = cR2L;
                                                if (pR2L > vHugR2LMaxPen) vHugR2LMaxPen = pR2L;
                                                if (cRVsBr < vHugRVsBrMinMm) vHugRVsBrMinMm = cRVsBr;
                                                if (pRVsBr > vHugRVsBrMaxPen) vHugRVsBrMaxPen = pRVsBr;
                                                if (cFBr < vHugForeBrMinMm) vHugForeBrMinMm = cFBr;
                                                if (cFBr > vHugForeBrMaxMm) vHugForeBrMaxMm = cFBr;

                                                // Simulate exact GPZ_Squish (SqC Left + SqH Right) on live breast vertices to verify GPU squish push, bulge & zero crater!
                                                float sizeScaleSq = Mathf.Clamp(ctrl.rigTuning.collisionRadius / 0.068f, 0.85f, 1.35f);
                                                float plateSq = gpz.armPlateRadiusMeters * sizeScaleSq;
                                                float fallSq  = gpz.armSquishFalloffMeters * sizeScaleSq;
                                                float limSq   = gpz.EffectiveArmSquishMaxMeters * sizeScaleSq;
                                                float strSq   = Mathf.Clamp01(gpz.squishStrength);
                                                float sprSq   = gpz.armSquishSpreadBulge;
                                                float farSq   = 0.14f * sizeScaleSq;
                                                void EvalSingleSqRay(Vector3 pW, Vector3 o, Vector3 D, float stopP, out float pushOut, out float bulgeOut, out bool craterHit)
                                                {
                                                    pushOut = 0f; bulgeOut = 0f; craterHit = false;
                                                    Vector3 v = pW - o;
                                                    float d = Vector3.Dot(v, D);
                                                    float over = d - stopP;
                                                    if (over <= -fallSq) return;
                                                    Vector3 lat = v - D * d;
                                                    float r = lat.magnitude;
                                                    float wR = 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((r - plateSq * 0.7f) / Mathf.Max(1e-4f, plateSq * 0.3f)));
                                                    if (wR <= 0f) return;
                                                    float kD = 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((d - farSq) / Mathf.Max(1e-4f, farSq * 0.25f)));
                                                    float kO = 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((over - limSq) / Mathf.Max(1e-4f, limSq * 0.5f)));
                                                    if (over > limSq && wR * kD > 0.1f) craterHit = true;
                                                    float k = strSq * wR * kD * kO;
                                                    if (k <= 0f) return;
                                                    float h = fallSq > 1e-5f ? Mathf.Clamp01(0.5f + 0.5f * over / fallSq) : (over > 0f ? 1f : 0f);
                                                    float s = fallSq > 1e-5f ? (over * h + fallSq * h * (1f - h)) : Mathf.Max(over, 0f);
                                                    pushOut = Mathf.Min(s * k, limSq);
                                                    bulgeOut = pushOut * sprSq * Mathf.Clamp01(r / Mathf.Max(1e-4f, plateSq * 0.3f));
                                                }
                                                Vector3 oL = rig.LastBreastMoundCenterWorldL, dL = -rig.LastForearmPressNormalWorldL.normalized;
                                                float stL = Mathf.Clamp(Vector3.Dot(rig.LastForearmContactWorldL - oL, dL), 0.012f, 0.26f);
                                                Vector3 oR = rig.LastBreastMoundCenterWorldR, dR = -rig.LastForearmPressNormalWorldR.normalized;
                                                float stR = Mathf.Clamp(Vector3.Dot(rig.LastForearmContactWorldR - oR, dR), 0.012f, 0.26f);
                                                int fCrater = 0;
                                                for (int kk = 0; kk < millLBreastVertIdxs.Count; kk++)
                                                {
                                                    EvalSingleSqRay(fVerts[millLBreastVertIdxs[kk]], oL, dL, stL, out float pu, out float bu, out bool cr);
                                                    if (pu * 1000f > vHugGpuPushMaxMm) vHugGpuPushMaxMm = pu * 1000f;
                                                    if (bu * 1000f > vHugGpuBulgeMaxMm) vHugGpuBulgeMaxMm = bu * 1000f;
                                                    if (cr) fCrater++;
                                                }
                                                for (int kk = 0; kk < millRBreastVertIdxs.Count; kk++)
                                                {
                                                    EvalSingleSqRay(fVerts[millRBreastVertIdxs[kk]], oR, dR, stR, out float pu, out float bu, out bool cr);
                                                    if (pu * 1000f > vHugGpuPushMaxMm) vHugGpuPushMaxMm = pu * 1000f;
                                                    if (bu * 1000f > vHugGpuBulgeMaxMm) vHugGpuBulgeMaxMm = bu * 1000f;
                                                    if (cr) fCrater++;
                                                }
                                                if (fCrater > vHugGpuCraterMax) vHugGpuCraterMax = fCrater;
                                            }

                                            if (pClosedPos.Count > 0)
                                            {
                                                EvaluateSignedClearanceAgainstPartner(fVerts, millArmVertIdxs, 2, pClosedPos, pClosedNrm, out float faC, out int faP, out _, out _);
                                                if (faC < vArmMinMm) vArmMinMm = faC;
                                                if (faP > vArmMaxPen) vArmMaxPen = faP;
                                                if (!doRenderMp4 && pLegOnlyPos.Count > 0)
                                                {
                                                    EvaluateSignedClearanceAgainstPartner(fVerts, millArmVertIdxs, 1, pLegOnlyPos, pLegOnlyNrm, out float flC, out int flP, out int wLIdx, out Vector3 wLPos);
                                                    if (flP > 0) vArmLegPenFrames++;
                                                    if (flP > vArmLegMaxPen) vArmLegMaxPen = flP;
                                                    if (flC < vArmLegMinMm)
                                                    {
                                                        vArmLegMinMm = flC;
                                                        vArmLegWorstFrame = f;
                                                        Transform[] armChk = new[] {
                                                            animator.GetBoneTransform(HumanBodyBones.LeftUpperArm), animator.GetBoneTransform(HumanBodyBones.LeftLowerArm), animator.GetBoneTransform(HumanBodyBones.LeftHand),
                                                            animator.GetBoneTransform(HumanBodyBones.RightUpperArm), animator.GetBoneTransform(HumanBodyBones.RightLowerArm), animator.GetBoneTransform(HumanBodyBones.RightHand)
                                                        };
                                                        string bestArmName = "?"; float bestArmD = float.MaxValue;
                                                        for (int ai = 0; ai < armChk.Length; ai++)
                                                        {
                                                            if (armChk[ai] == null) continue;
                                                            float dd = Vector3.Distance(wLPos, armChk[ai].position);
                                                            if (dd < bestArmD) { bestArmD = dd; bestArmName = armChk[ai].name; }
                                                        }
                                                        vArmLegWorstInfo = $"{bestArmName}@{wLPos.x:F3},{wLPos.y:F3},{wLPos.z:F3}";
                                                    }
                                                }

                                                if (millBreastAllVertIdxs.Count > 0)
                                                {
                                                    EvaluateSignedClearanceAgainstPartner(fVerts, millBreastAllVertIdxs, 2, pClosedPos, pClosedNrm, out float fbC, out int fbP, out _, out _);
                                                    if (fbC < vBreastCpuMinMm) vBreastCpuMinMm = fbC;
                                                    if (fbP > vBreastCpuMaxPen) vBreastCpuMaxPen = fbP;

                                                    if (activeBreastSupportPlaneY > 0f)
                                                    {
                                                        for (int bi = 0; bi < millBreastAllVertIdxs.Count; bi++)
                                                        {
                                                            int bvi = millBreastAllVertIdxs[bi];
                                                            if (fVerts[bvi].y < activeBreastSupportPlaneY)
                                                            {
                                                                float over = Mathf.Min(activeBreastSupportPlaneY - fVerts[bvi].y, 0.068f);
                                                                fVerts[bvi].y += over;
                                                            }
                                                        }
                                                        EvaluateSignedClearanceAgainstPartner(fVerts, millBreastAllVertIdxs, 2, pClosedPos, pClosedNrm, out float fbgC, out int fbgP, out _, out _);
                                                        if (fbgC < vBreastGpuMinMm) vBreastGpuMinMm = fbgC;
                                                        if (fbgP > vBreastGpuMaxPen) vBreastGpuMaxPen = fbgP;
                                                    }
                                                    else
                                                    {
                                                        if (fbC < vBreastGpuMinMm) vBreastGpuMinMm = fbC;
                                                        if (fbP > vBreastGpuMaxPen) vBreastGpuMaxPen = fbP;
                                                    }
                                                }
                                            }
                                            if (pWaistPos.Count > 0)
                                            {
                                                float fwG = ComputeWaistToTorsoMinGapZ(fVerts, millTorsoVertIdxs, pWaistPos, out _, out _) * 1000f;
                                                if (fwG < vWaistMinMm) vWaistMinMm = fwG;
                                                if (fwG < 0f) vWaistMaxPen++;
                                            }
                                        }

                                        if (doRenderMp4)
                                        {
                                            LipsyncPipelineTool.FillRect(combined, 0, 0, combined.width, combined.height, new Color32(22, 25, 32, 255));
                                            RenderPanelAt(0, 0, cachedDynCenter, 88f, 7f, cachedSideDist, "SIDE FULL");
                                            RenderPanelAt(1, 0, cachedDynCenter, 36f, 32f, cachedTopDist, "TOP-3/4 FULL");
                                            RenderPanelAt(0, 1, cachedCleavClose, 0f, 16f, 0.66f, "FRONT CLEAVAGE");
                                            RenderPanelAt(1, 1, cachedArmClose, 40f, 20f, 0.98f, "CLOSE-UP 3/4");
                                            string vHeader = $"[{entry.idLabel}] {clip.name} | {variantTag.ToUpperInvariant()} | POLE={solvedArmpitOpenDeg:+0;-0}D SQ={(activeBreastSupportPlaneY > 0f ? "ON" : "OFF")} | F={f + 1:D3}/{totalF:D3}";
                                            LipsyncPipelineTool.DrawPixelTextTopDown(combined, 10, 11, 2, vHeader, new Color32(255, 240, 160, 255));
                                            combined.Apply(false);
                                            File.WriteAllBytes(Path.Combine(tempFramesDir, $"frame_{f:D4}.png"), combined.EncodeToPNG());
                                        }
                                    }

                                    if (doRenderMp4)
                                    {
                                        string ffmpegExe = GetArg(args, "-ffmpegPath", @"D:\vr-workspace\tools\ffmpeg\bin\ffmpeg.exe");
                                        if (!File.Exists(ffmpegExe)) throw new FileNotFoundException($"Missing ffmpeg: {ffmpegExe}");
                                        string inPattern = Path.Combine(tempFramesDir, "frame_%04d.png");
                                        var psi = new System.Diagnostics.ProcessStartInfo
                                        {
                                            FileName = ffmpegExe,
                                            Arguments = $"-y -framerate {vFps} -i \"{inPattern}\" -c:v libx264 -pix_fmt yuv420p -crf 22 -movflags +faststart \"{mp4Path}\"",
                                            UseShellExecute = false,
                                            RedirectStandardError = true,
                                            RedirectStandardOutput = true,
                                            CreateNoWindow = true
                                        };
                                        using (var proc = System.Diagnostics.Process.Start(psi))
                                        {
                                            string stderr = proc.StandardError.ReadToEnd();
                                            proc.WaitForExit();
                                            if (proc.ExitCode != 0)
                                                throw new InvalidOperationException($"ffmpeg failed (exit={proc.ExitCode}): {stderr}");
                                        }
                                        outMp4Norm = mp4Path.Replace("\\", "/");
                                        mp4Bytes = new FileInfo(mp4Path).Length;
                                    }

                                    float cMidAvg = vCleavSamples > 0 ? vCleavMidSumMm / vCleavSamples : 999f;
                                    float cFrtAvg = vCleavSamples > 0 ? vCleavFrontSumMm / vCleavSamples : 999f;
                                    float tipSpanMm = vTipYMax > vTipYMin ? (vTipYMax - vTipYMin) * 1000f : 0f;
                                    float foreAftSpanMm = vTipZMax > vTipZMin ? (vTipZMax - vTipZMin) * 1000f : 0f;
                                    float breastZSpanMm = vBreastZMax > vBreastZMin ? (vBreastZMax - vBreastZMin) * 1000f : 0f;
                                    float fopAvgMm = vFrontOfPlugSamples > 0 ? vFrontOfPlugGapSumMm / vFrontOfPlugSamples : 999f;
                                    float fopMaxMm = vFrontOfPlugSamples > 0 ? vFrontOfPlugGapMaxMm : 999f;
                                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                        "SEIZA_VIDEO_DIAG[{0} {1}]: Frames={2} FPS={3} ThFlex={35:F1}deg Pole={22:+0.0;-0.0}deg VertSpan={23:F1}mm ForeAftSpan(Chest={29:F1}/Breast={31:F1})mm HeadMax={30:F1}deg | PlugContain(MinCtrCov={32:+0.0;-0.0}mm MinFrtMgn={33:+0.0;-0.0}mm MinStClr={34:+0.0;-0.0}mm) FrontOfPlug(Min={36:+0.0;-0.0}mm Avg={37:+0.0;-0.0}mm Max={39:+0.0;-0.0}mm Ovl={38}) | Cleav(WorstMin={4:+0.0;-0.0}mm MidAvg={5:+0.0;-0.0}mm FrontAvg={6:+0.0;-0.0}mm MaxCross={7} MaxOvlBins={8}) | ArmMin={9:+0.0;-0.0}mm(MaxPen={10}) WaistMin={11:+0.0;-0.0}mm(PenF={12}) | BreastPartner(CPU={24:+0.0;-0.0}mm/Pen={25} GPU={26:+0.0;-0.0}mm/Pen={27} PlaneY={28:F3}m) | Dent={13}/{2} LatMax={14:F1}mm Depth=[{15:+0.0;-0.0}..{16:+0.0;-0.0}]mm | Slide(Knee={17:F1}mm Foot={18:F1}mm) MillMinY={19:F4}m | Mp4={20} ({21}B)",
                                        entry.idLabel, clip.name, totalF, vFps,
                                        vCleavWorstMinMm, cMidAvg, cFrtAvg, vCleavMaxCross, vCleavMaxOvlBins,
                                        vArmMinMm, vArmMaxPen, vWaistMinMm, vWaistMaxPen,
                                        vDentFrames, vLatMaxMm, vDepthMinMm, vDepthMaxMm,
                                        vKneeSlideMaxMm, vFootSlideMaxMm, vMillMinY,
                                        string.IsNullOrEmpty(outMp4Norm) ? "DIAG_ONLY" : Path.GetFileName(outMp4Norm), mp4Bytes,
                                        solvedArmpitOpenDeg, tipSpanMm,
                                        vBreastCpuMinMm, vBreastCpuMaxPen, vBreastGpuMinMm, vBreastGpuMaxPen, activeBreastSupportPlaneY,
                                        foreAftSpanMm, vHeadRotMaxDeg, breastZSpanMm,
                                        vPlugMinCenterCoverMm, vPlugMinFrontMarginMm, vPlugMinSternumClearMm, thoracicFlexDeg,
                                        vFrontOfPlugGapMinMm, fopAvgMm, vFrontOfPlugOvlBins, fopMaxMm));
                                    if (!doRenderMp4 && vPhaseTrace.Length > 0)
                                        Debug.Log($"SEIZA_VIDEO_PHASE[{entry.idLabel}]: {vPhaseTrace}");
                                    if (!doRenderMp4 && (recMode == HandContactMode.ForearmCradleHug || recMode == HandContactMode.LateralArmSqueeze) && (vHugL2RMinMm < 900f || vHugForeBrMinMm < 900f))
                                    {
                                        float f0AboveMinMm = (vF0TipY < 900f && vTipYMin < 900f) ? (vF0TipY - vTipYMin) * 1000f : 0f;
                                        float elRSpanMm = vHugElRYMax > vHugElRYMin ? (vHugElRYMax - vHugElRYMin) * 1000f : 0f;
                                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                            "SEIZA_ARM_HUG_CYCLE[{0}]: f0AboveMin={1:+0.0;-0.0}mm ArmVertSpan={2:F1}mm | L->RArm=[{3:+0.0;-0.0}..{4:+0.0;-0.0}]mm(MaxPen={5}) R->LArm=[{6:+0.0;-0.0}..{7:+0.0;-0.0}]mm(MaxPen={8}) RHandVsBr={9:+0.0;-0.0}mm(MaxPen={10}) | ForeToBrCpu=[{11:+0.0;-0.0}..{12:+0.0;-0.0}]mm GpuForeSquish(MaxPush={13:F1}mm MaxBulge={14:F1}mm Crater={15})",
                                            entry.idLabel, f0AboveMinMm, elRSpanMm,
                                            vHugL2RMinMm, vHugL2RMaxMm, vHugL2RMaxPen,
                                            vHugR2LMinMm, vHugR2LMaxMm, vHugR2LMaxPen,
                                            vHugRVsBrMinMm, vHugRVsBrMaxPen,
                                            vHugForeBrMinMm, vHugForeBrMaxMm,
                                            vHugGpuPushMaxMm, vHugGpuBulgeMaxMm, vHugGpuCraterMax));
                                    }
                                    if (!doRenderMp4 && pLegOnlyPos.Count > 0)
                                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                            "SEIZA_ARM_LEG_CHECK[{0}]: FullBodyArmMin={1:+0.0;-0.0}mm(MaxPen={2}) | PartnerLegsOnlyMin={3:+0.0;-0.0}mm(MaxPen={4} PenFrames={5}/{6} WorstF={7} Nearest={8})",
                                            entry.idLabel, vArmMinMm, vArmMaxPen, vArmLegMinMm, vArmLegMaxPen, vArmLegPenFrames, totalF, vArmLegWorstFrame, vArmLegWorstInfo));
                                    if (!doRenderMp4 && vGpuPalmMinMm < 900f)
                                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                            "SEIZA_HAND_GPU_DIAG[{0}]: GpuMinMm(Palm={1:+0.0;-0.0} IdxP={2:+0.0;-0.0} LitP={3:+0.0;-0.0} UlnarHeel={4:+0.0;-0.0} LitI={5:+0.0;-0.0} LitD={6:+0.0;-0.0} LitT={7:+0.0;-0.0} ThD={8:+0.0;-0.0} ThT={29:+0.0;-0.0}) | FloatMaxMm(Palm={21:+0.0;-0.0} IdxP={22:+0.0;-0.0} LitP={23:+0.0;-0.0} IdxT={24:+0.0;-0.0} LitT={25:+0.0;-0.0} ThD={26:+0.0;-0.0} ThT={30:+0.0;-0.0}) | Jitter(PosAccel={27:F1}mm RotStep={28:F1}deg) | MeshGpuMm(Ulnar={15:+0.0;-0.0}/P={16} Lit={17:+0.0;-0.0}/P={18} Thm={19:+0.0;-0.0}/P={20}) | MaxTwistDeg(Lit={9:F1}/{10:F1}/{11:F1} Thumb={12:F1}/{13:F1}/{14:F1})",
                                            entry.idLabel,
                                            vGpuPalmMinMm, vGpuIdxPMinMm, vGpuLitPMinMm, vGpuUlnarHeelMinMm,
                                            vGpuLitIMinMm, vGpuLitDMinMm, vGpuLitTMinMm, vGpuThDMinMm,
                                            vLitTwistPMax, vLitTwistIMax, vLitTwistDMax,
                                            vThTwistPMax, vThTwistIMax, vThTwistDMax,
                                            vMeshUlnarMinMm < 900f ? vMeshUlnarMinMm : 99f, vMeshUlnarMaxPen,
                                            vMeshLitMinMm < 900f ? vMeshLitMinMm : 99f, vMeshLitMaxPen,
                                            vMeshThmMinMm < 900f ? vMeshThmMinMm : 99f, vMeshThmMaxPen,
                                            vGpuPalmMaxMm, vGpuIdxPMaxMm, vGpuLitPMaxMm, vGpuIdxTMaxMm, vGpuLitTMaxMm, vGpuThDMaxMm,
                                            vHandPosJitterMaxMm, vHandRotStepMaxDeg,
                                            vGpuThTMinMm, vGpuThTMaxMm));
                                    if (!doRenderMp4 && vThSwingPMax > 0f)
                                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                            "SEIZA_THUMB_ANAT_DIAG[{0}]: TotalRotFromBind(P={1:F1} I={2:F1} D={3:F1})deg | Prox(Flex=[{13:+0.0;-0.0}..{14:+0.0;-0.0}] Spread=[{15:+0.0;-0.0}..{16:+0.0;-0.0}] Twist={12:F1} GapMin={17:+0.0;-0.0}mm) | Inter(Flex=[{4:+0.0;-0.0}..{5:+0.0;-0.0}] SideMax={6:F1} Twist={7:F1} Gap=[{18:+0.0;-0.0}..{19:+0.0;-0.0}]mm) | Dist(Flex=[{8:+0.0;-0.0}..{9:+0.0;-0.0}] SideMax={10:F1} Twist={11:F1})deg",
                                            entry.idLabel, vThSwingPMax, vThSwingIMax, vThSwingDMax,
                                            vThFlexIMin, vThFlexIMax, vThSideIMax, vThTwistIMax,
                                            vThFlexDMin, vThFlexDMax, vThSideDMax, vThTwistDMax, vThTwistPMax,
                                            vThProxFlexMin, vThProxFlexMax, vThProxSpreadMin, vThProxSpreadMax,
                                            vThProxGapMin, vThInterGapMin, vThInterGapMax));
                                }
                                finally
                                {
                                    if (!string.IsNullOrEmpty(tempFramesDir) && Directory.Exists(tempFramesDir))
                                    {
                                        try { Directory.Delete(tempFramesDir, true); } catch { }
                                    }
                                }
                            }

                            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                "SEIZA_PARTNER_INIT_DIAG[{0} {1}]: Mode={2} Avoid={3} | ShiftZ={4:+0.0;-0.0}mm Spine(H={29:F1}/S={30:F1}/C={31:F1}/U={32:F1})deg BackMinY={27:F4}m BackThighGap={28:+0.0;-0.0}mm(Pen={33}) AirGap(avg={34:F1}/max={35:F1})mm WaistGapZ(raw={5:+0.0;-0.0}->final={6:+0.0;-0.0})mm WaistPen={7} | Spread={8:F0}deg KneeFlex={25:F0}deg LegMinY={9:F4}m ArmpitOpen={10:+0.0;-0.0}deg | ArmClear={11:+0.0;-0.0}mm(Pen={12}) LowerClear={13:+0.0;-0.0}mm(Pen={14}) | SockVsPlug=({15:+0.0;-0.0},{16:+0.0;-0.0},{17:+0.0;-0.0})mm Lat={18:F1}mm Depth={19:+0.0;-0.0}mm Dent={20} | ButtToThigh={21:+0.0;-0.0}mm | Png={22} ({23}B)",
                                entry.idLabel, clip.name, isLegGrab ? "ForearmLegGrab" : recMode.ToString(), avoidMode,
                                appliedShiftZ * 1000f, rawWaistGapZMm, finalWaistGapZMm, waistPenVerts,
                                solvedLegSpreadDeg, partnerLegMinY, solvedArmpitOpenDeg,
                                armToPartnerMinMm, armInPartnerThighVerts, lowerLegSignedClearMm, lowerLegSignedPenVerts,
                                sockDeltaMm.x, sockDeltaMm.y, sockDeltaMm.z, plugLatDistMm, plugDepthMm, dentActive,
                                buttToThighGapMm,
                                string.IsNullOrEmpty(outPngNorm) ? "DIAG_ONLY" : Path.GetFileName(outPngNorm), pngBytes, appliedArchDeltaDeg, solvedKneeFlexDeg,
                                solvedTorsoPitchDeg, upperBackFloorMinY, flatBackThighGapMm,
                                solvedSpineAngles.HipsDeg, solvedSpineAngles.SpineDeg, solvedSpineAngles.ChestDeg, solvedSpineAngles.UpperChestDeg,
                                flatBackThighPenVerts, backAirGapMeanMm, backAirGapMaxMm));

                            if (!firstItem) jsonItems.Append(",");
                            firstItem = false;
                            jsonItems.Append("{");
                            jsonItems.Append("\"id\":\"" + entry.idLabel + "\"");
                            jsonItems.Append(",\"clip\":\"" + clip.name + "\"");
                            jsonItems.Append(",\"shift_z_mm\":" + (appliedShiftZ * 1000f).ToString("F1", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"flat_torso_pitch_deg\":" + solvedTorsoPitchDeg.ToString("F1", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"spine_hips_deg\":" + solvedSpineAngles.HipsDeg.ToString("F1", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"spine_lumbar_deg\":" + solvedSpineAngles.SpineDeg.ToString("F1", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"spine_chest_deg\":" + solvedSpineAngles.ChestDeg.ToString("F1", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"spine_upper_chest_deg\":" + solvedSpineAngles.UpperChestDeg.ToString("F1", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"upper_back_min_y_m\":" + upperBackFloorMinY.ToString("F4", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"back_to_thigh_gap_mm\":" + flatBackThighGapMm.ToString("F1", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"back_thigh_pen_verts\":" + flatBackThighPenVerts.ToString(CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"back_air_gap_mean_mm\":" + backAirGapMeanMm.ToString("F1", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"back_air_gap_max_mm\":" + backAirGapMaxMm.ToString("F1", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"arch_delta_deg\":" + appliedArchDeltaDeg.ToString("F1", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"knee_flex_deg\":" + solvedKneeFlexDeg.ToString("F1", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"raw_waist_gap_z_mm\":" + rawWaistGapZMm.ToString("F1", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"final_waist_gap_z_mm\":" + finalWaistGapZMm.ToString("F1", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"waist_pen_verts\":" + waistPenVerts.ToString(CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"leg_spread_deg\":" + solvedLegSpreadDeg.ToString("F1", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"partner_leg_min_y_m\":" + partnerLegMinY.ToString("F4", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"armpit_open_deg\":" + solvedArmpitOpenDeg.ToString("F1", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"arm_clear_mm\":" + armToPartnerMinMm.ToString("F1", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"arm_pen_verts\":" + armInPartnerThighVerts.ToString(CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"lower_leg_clear_mm\":" + lowerLegSignedClearMm.ToString("F1", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"lower_leg_pen_verts\":" + lowerLegSignedPenVerts.ToString(CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"sock_dx_mm\":" + sockDeltaMm.x.ToString("F1", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"sock_dy_mm\":" + sockDeltaMm.y.ToString("F1", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"sock_dz_mm\":" + sockDeltaMm.z.ToString("F1", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"plug_lat_mm\":" + plugLatDistMm.ToString("F1", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"plug_depth_mm\":" + plugDepthMm.ToString("F1", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"dent_active\":" + (dentActive ? "true" : "false"));
                            jsonItems.Append(",\"butt_to_thigh_gap_mm\":" + buttToThighGapMm.ToString("F1", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"cleav_worst_min_mm\":" + cleavWorstMm.ToString("F1", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"cleav_mid_min_mm\":" + cleavMidMm.ToString("F1", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"cleav_front_min_mm\":" + cleavFrontMm.ToString("F1", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"cleav_cross_verts\":" + cleavCrossVerts.ToString(CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"png_path\":\"" + outPngNorm + "\"");
                            jsonItems.Append(",\"png_bytes\":" + pngBytes.ToString(CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"mp4_path\":\"" + outMp4Norm + "\"");
                            jsonItems.Append(",\"mp4_bytes\":" + mp4Bytes.ToString(CultureInfo.InvariantCulture));
                            jsonItems.Append("}");
                        }
                        finally
                        {
                            if (graph.IsValid()) graph.Destroy();
                        }
                    }
                    jsonItems.Append("]");

                    string normDir = outDirPath.Replace("\\", "/");
                    string json = "{"
                        + "\"status\":\"ok\""
                        + ",\"diagnose_only\":" + (diagnoseOnly ? "true" : "false")
                        + ",\"variant\":\"" + variantTag + "\""
                        + ",\"milltina_mats_ok\":" + ((millMatsWithTex == millTotalMats && millErrShaders == 0) ? "true" : "false")
                        + ",\"partner_mats_ok\":" + ((spawnRes.MatsWithTex == spawnRes.MatsTotal && spawnRes.ErrShaders == 0) ? "true" : "false")
                        + ",\"motion_count\":" + requestedIndices.Count.ToString(CultureInfo.InvariantCulture)
                        + ",\"output_dir\":\"" + normDir + "\""
                        + ",\"motions\":" + jsonItems.ToString()
                        + "}";
                    Debug.Log("RESULT_JSON:" + json);
                }
                finally
                {
                    RenderTexture.active = null;
                    UnityPreviewRecorderTool.RestoreSwappedMaterials(swappedMats);
                    if (rt != null) UnityEngine.Object.DestroyImmediate(rt);
                    if (panelTex != null) UnityEngine.Object.DestroyImmediate(panelTex);
                    if (combined != null) UnityEngine.Object.DestroyImmediate(combined);
                    if (camGo != null) UnityEngine.Object.DestroyImmediate(camGo);
                    if (plugRoot != null) UnityEngine.Object.DestroyImmediate(plugRoot);
                    if (plugMat != null) UnityEngine.Object.DestroyImmediate(plugMat);
                    if (tmpBake != null) UnityEngine.Object.DestroyImmediate(tmpBake);
                    spawnRes.Solver?.Dispose();
                    if (spawnRes.Instance != null) UnityEngine.Object.DestroyImmediate(spawnRes.Instance);

                    rig.ClearContactModeOverride();
                    rig.ClearJointAngleOverrides();
                    rig.ClearLiveFingerBreastConform();
                    rig.ClearExternalBreastGatherOverride();
                    rig.ResetWeightsImmediate(0f, 0f, 0f, 0f, 0f, 0f);
                    ctrl.ClearExternalBreastHolds();
                    ctrl.ClearExternalPlugCapsule();
                    ctrl.ClearExternalSupportSurface();
                    ctrl.ClearExternalForwardStretch();
                    ctrl.SetExtraUnderSupportCradle(0f, 0f, 0f, 0f, 1.0f, 0f);
                    SoftBodyContactSource.ClearAllRegistered();
                    gpz.worldPlugTransform = null;
                    gpz.activeSocketMode = CleavageSocketMode.None;
                    gpz.ClearExternalDentOverride();

                    for (int i = 0; i < smrs.Length; i++)
                    {
                        if (smrs[i] != null)
                        {
                            smrs[i].forceMatrixRecalculationPerRender = savedRecalc[i];
                            smrs[i].updateWhenOffscreen = savedOff[i];
                            smrs[i].quality = savedQuality[i];
                        }
                    }
                    for (int i = 0; i < springBones.Length; i++)
                        if (springBones[i] != null) springBones[i].m_updateType = savedSbTypes[i];
                    animator.enabled = prevAnimEnabled;
                    animator.applyRootMotion = prevRootMotion;
                    animator.cullingMode = prevCulling;
                }

                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("SEIZA_PARTNER_INIT_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }
    }
}
