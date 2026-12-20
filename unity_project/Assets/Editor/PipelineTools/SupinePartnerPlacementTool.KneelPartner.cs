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
        private static readonly (int motionIndex, string idLabel, string clipPath)[] ApprovedKneelNormalClips =
        {
            (0, "01-0", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Kneel_001.anim"),
            (1, "01-1", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Kneel_002.anim"),
            (2, "01-2", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Kneel_003.anim"),
            (3, "01-3", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Kneel_004.anim"),
            (4, "01-4", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Kneel_005_Alt03.anim"),
            (5, "01-5", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Kneel_006_Hasami_ArmSqueeze.anim"),
        };

        /// <summary>
        /// Reusable parameterized diagnostic &amp; initial-pose 2x2 PNG preview capture tool for normal 01-series
        /// kneeling motions (01-0..01-5, excluding N-series 02-0/02-1), placing the partner character in an
        /// upright standing posture ("直立姿勢") facing -Z with anatomical CrotchApex + 3.0cm aligned onto
        /// each motion's GPZ plug base. Supports -diagnoseOnly true for Verify-First numeric validation.
        /// </summary>
        public static void CaptureKneelPartnerInitialPreviewsBatch()
        {
            int exitCode = 0;
            string[] args = Environment.GetCommandLineArgs();
            bool diagnoseOnly = string.Equals(GetArg(args, "-diagnoseOnly", "false"), "true", StringComparison.OrdinalIgnoreCase);

            GameObject partnerGo = null;
            UprightStandingPartnerSolver solver = null;
            GameObject plugRoot = null;
            Material plugMat = null;
            GameObject camGo = null;
            RenderTexture rt = null;
            Texture2D panelTex = null;
            Texture2D combined = null;
            Mesh tmpBake = null;
            var swappedMats = new List<(Material mat, Shader origSh, int origQ)>();

            GameObject floorGo = null;
            Vector3 savedFloorPos = Vector3.zero;
            Vector3 savedFloorScale = Vector3.one;
            bool hasSavedFloor = false;

            SkinnedMeshRenderer[] millSmrs = null;
            bool[] savedRecalc = null;
            bool[] savedOff = null;
            SkinQuality[] savedQuality = null;
            VRMSpringBone[] springBones = null;
            VRMSpringBone.SpringBoneUpdateType[] savedSbTypes = null;
            Animator animator = null;
            bool prevAnimEnabled = true;
            bool prevRootMotion = false;
            AnimatorCullingMode prevCulling = AnimatorCullingMode.AlwaysAnimate;
            SelfHandBreastRigController rig = null;
            SoftBodyBreastController ctrl = null;
            GPZOpenXRContactBridge gpz = null;

            try
            {
                if (!diagnoseOnly && SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                    throw new InvalidOperationException("GPU rendering required when -diagnoseOnly is false. Run with -Graphics.");

                string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
                string scenePath = GetArg(args, "-scenePath", DefaultScenePath);
                string partnerPrefabPath = GetArg(args, "-partnerPrefab", DefaultPartnerPrefabPath);
                int variantIndex = int.Parse(GetArg(args, "-variantIndex", "0"), CultureInfo.InvariantCulture);
                string motionIndicesArg = GetArg(args, "-motionIndices", "0,1,2,3,4,5");
                int panelW = int.Parse(GetArg(args, "-panelW", "512"), CultureInfo.InvariantCulture);
                int panelH = int.Parse(GetArg(args, "-panelH", "512"), CultureInfo.InvariantCulture);
                int headerH = 36;
                bool showPlug = !string.Equals(GetArg(args, "-showPlug", "true"), "false", StringComparison.OrdinalIgnoreCase);
                bool trimFloor = !string.Equals(GetArg(args, "-trimFloorForPartnerFeet", "true"), "false", StringComparison.OrdinalIgnoreCase);
                string fileSuffix = GetArg(args, "-fileSuffix", "");

                var solverCfg = UprightStandingPartnerSolver.Config.Default;
                solverCfg.PartnerScale = float.Parse(GetArg(args, "-partnerScale", "1.0"), CultureInfo.InvariantCulture);
                solverCfg.LegSpreadDeg = float.Parse(GetArg(args, "-legSpreadDeg", "0.0"), CultureInfo.InvariantCulture);
                solverCfg.KneeFlexDeg = float.Parse(GetArg(args, "-kneeFlexDeg", "0.0"), CultureInfo.InvariantCulture);
                solverCfg.PelvisPitchDeg = float.Parse(GetArg(args, "-pelvisPitchDeg", "0.0"), CultureInfo.InvariantCulture);
                solverCfg.SpinePitchDeg = float.Parse(GetArg(args, "-spinePitchDeg", "0.0"), CultureInfo.InvariantCulture);
                solverCfg.ArmDownDeg = float.Parse(GetArg(args, "-armDownDeg", "76.0"), CultureInfo.InvariantCulture);
                solverCfg.ElbowFlexDeg = float.Parse(GetArg(args, "-elbowFlexDeg", "8.0"), CultureInfo.InvariantCulture);
                solverCfg.BaseEmbedMeters = float.Parse(GetArg(args, "-baseEmbedMeters", "0.0"), CultureInfo.InvariantCulture);
                solverCfg.CrotchUpOffsetM = float.Parse(GetArg(args, "-crotchUpOffsetCm", "3.0"), CultureInfo.InvariantCulture) * 0.01f;
                solverCfg.AutoScaleToGround = string.Equals(GetArg(args, "-autoScaleToGround", "false"), "true", StringComparison.OrdinalIgnoreCase);
                solverCfg.AutoLegSpreadToGround = string.Equals(GetArg(args, "-autoLegSpreadToGround", "false"), "true", StringComparison.OrdinalIgnoreCase);
                solverCfg.MaxAutoLegSpreadDeg = float.Parse(GetArg(args, "-maxAutoLegSpreadDeg", "68.0"), CultureInfo.InvariantCulture);
                solverCfg.TargetGroundY = float.Parse(GetArg(args, "-targetGroundY", "0.0"), CultureInfo.InvariantCulture);
                float plugYOffsetM = float.Parse(GetArg(args, "-plugYOffsetCm", "0.0"), CultureInfo.InvariantCulture) * 0.01f;
                float plugZOffsetM = float.Parse(GetArg(args, "-plugZOffsetCm", "0.0"), CultureInfo.InvariantCulture) * 0.01f;
                float partnerZOffsetM = float.Parse(GetArg(args, "-partnerZOffsetCm", "0.0"), CultureInfo.InvariantCulture) * 0.01f;
                bool uprightKneelMilltina = string.Equals(GetArg(args, "-uprightKneelMilltina", "false"), "true", StringComparison.OrdinalIgnoreCase);
                float milltinaHeadPitchDeg = float.Parse(GetArg(args, "-milltinaHeadPitchDeg", "0.0"), CultureInfo.InvariantCulture);
                bool lockPeakBreastForeAftOnly = string.Equals(GetArg(args, "-lockPeakBreastHeightForeAftOnly", "false"), "true", StringComparison.OrdinalIgnoreCase);
                string lockPeakIndicesArg = GetArg(args, "-lockPeakBreastMotionIndices", "");
                var lockPeakIndices = new HashSet<int>();
                if (!string.IsNullOrWhiteSpace(lockPeakIndicesArg))
                {
                    foreach (string tok in lockPeakIndicesArg.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        if (int.TryParse(tok.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int lpIdx))
                            lockPeakIndices.Add(lpIdx);
                    }
                }
                bool enableFrontWallBreastSquish = string.Equals(GetArg(args, "-enableFrontWallBreastSquish", "false"), "true", StringComparison.OrdinalIgnoreCase);
                bool useBodyContourSquish = string.Equals(GetArg(args, "-useBodyContourSquish", "true"), "true", StringComparison.OrdinalIgnoreCase);
                float frontWallMarginM = float.Parse(GetArg(args, "-frontWallMarginMm", "3.0"), CultureInfo.InvariantCulture) * 0.001f;
                float handStopMarginM = float.Parse(GetArg(args, "-handStopMarginMm", "2.5"), CultureInfo.InvariantCulture) * 0.001f;
                float frontWallSpreadBulge = float.Parse(GetArg(args, "-frontWallSpreadBulge", "0.62"), CultureInfo.InvariantCulture);
                int refPlugPartnerMotionIdx = int.Parse(GetArg(args, "-refPlugPartnerMotionIndex", "-1"), CultureInfo.InvariantCulture);
                float normalPlugTiltFromBellyDeg = float.Parse(GetArg(args, "-normalPlugTiltFromBellyDeg", "-1.0"), CultureInfo.InvariantCulture);
                string hipsZShiftMapArg = GetArg(args, "-milltinaHipsZShiftMap", "");
                var hipsZShiftMapM = new Dictionary<int, float>();
                if (!string.IsNullOrWhiteSpace(hipsZShiftMapArg))
                {
                    foreach (string pair in hipsZShiftMapArg.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        var kv = pair.Split(':');
                        if (kv.Length == 2 &&
                            int.TryParse(kv[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int kIdx) &&
                            float.TryParse(kv[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float shiftCm))
                        {
                            hipsZShiftMapM[kIdx] = shiftCm * 0.01f;
                        }
                    }
                }
                string hipsZAmpScaleMapArg = GetArg(args, "-milltinaHipsZAmpScaleMap", "");
                var hipsZAmpScaleMap = new Dictionary<int, float>();
                if (!string.IsNullOrWhiteSpace(hipsZAmpScaleMapArg))
                {
                    foreach (string pair in hipsZAmpScaleMapArg.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        var kv = pair.Split(':');
                        if (kv.Length == 2 &&
                            int.TryParse(kv[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int kIdx) &&
                            float.TryParse(kv[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float ampS))
                        {
                            hipsZAmpScaleMap[kIdx] = Mathf.Clamp(ampS, 0f, 1.5f);
                        }
                    }
                }
                float lateralShoulderRetractM = float.Parse(GetArg(args, "-lateralShoulderRetractCm", "0.0"), CultureInfo.InvariantCulture) * 0.01f;
                float lateralElbowFlexDeg = float.Parse(GetArg(args, "-lateralElbowFlexDeg", "0.0"), CultureInfo.InvariantCulture);
                float lateralPumpSpanM = float.Parse(GetArg(args, "-lateralPumpSpanCm", "0.0"), CultureInfo.InvariantCulture) * 0.01f;
                bool enableLateralPartnerGuard = Mathf.Abs(lateralShoulderRetractM) > 1e-5f || Mathf.Abs(lateralElbowFlexDeg) > 1e-3f;
                int alignChestZMotionIdx = int.Parse(GetArg(args, "-alignMilltinaChestZToMotionIndex", "-1"), CultureInfo.InvariantCulture);
                bool recordVideo = string.Equals(GetArg(args, "-recordVideo", "false"), "true", StringComparison.OrdinalIgnoreCase);
                int videoFrames = int.Parse(GetArg(args, "-videoFrames", "120"), CultureInfo.InvariantCulture);
                int videoFps = int.Parse(GetArg(args, "-videoFps", "30"), CultureInfo.InvariantCulture);
                int diagVideoFrames = int.Parse(GetArg(args, "-diagVideoFrames", "0"), CultureInfo.InvariantCulture);
                string ffmpegExe = GetArg(args, "-ffmpegPath", @"D:\vr-workspace\tools\ffmpeg\bin\ffmpeg.exe");

                string variantTag = variantIndex == 0 ? "cow100" : (variantIndex == 1 ? "cow0" : (variantIndex == 2 ? "plusxl" : $"v{variantIndex}"));
                string outDirArg = GetArg(args, "-outputDir", $"work_unity/previews/kneel_partner_init_{variantTag}");
                string outDirPath = Path.IsPathRooted(outDirArg) ? outDirArg : Path.GetFullPath(Path.Combine(projectRoot, outDirArg));

                var requestedIndices = new List<int>();
                foreach (string tok in motionIndicesArg.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    if (int.TryParse(tok.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int idx) &&
                        idx >= 0 && idx < ApprovedKneelNormalClips.Length && !requestedIndices.Contains(idx))
                    {
                        requestedIndices.Add(idx);
                    }
                }
                if (requestedIndices.Count == 0)
                    throw new ArgumentException($"No valid 01-series motion indices parsed from -motionIndices '{motionIndicesArg}'.");

                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

                var motionClips = new Dictionary<int, AnimationClip>();
                var execIndices = new List<int>();
                if (refPlugPartnerMotionIdx >= 0 && refPlugPartnerMotionIdx < ApprovedKneelNormalClips.Length)
                    execIndices.Add(refPlugPartnerMotionIdx);
                if (alignChestZMotionIdx >= 0 && alignChestZMotionIdx < ApprovedKneelNormalClips.Length && !execIndices.Contains(alignChestZMotionIdx))
                    execIndices.Add(alignChestZMotionIdx);
                foreach (int idx in requestedIndices)
                {
                    if (!execIndices.Contains(idx)) execIndices.Add(idx);
                }
                foreach (int idx in execIndices)
                {
                    var entry = ApprovedKneelNormalClips[idx];
                    var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(entry.clipPath);
                    if (clip == null) throw new FileNotFoundException($"01-series clip not found: {entry.clipPath}");
                    motionClips[idx] = clip;
                }

                var partnerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(partnerPrefabPath);
                if (partnerPrefab == null)
                    throw new FileNotFoundException($"Partner prefab not found: {partnerPrefabPath}");

                Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                if (!scene.IsValid()) throw new InvalidOperationException($"Failed to open scene: {scenePath}");

                floorGo = GameObject.Find("TestFloor");
                if (floorGo != null)
                {
                    savedFloorPos = floorGo.transform.position;
                    savedFloorScale = floorGo.transform.localScale;
                    hasSavedFloor = true;
                }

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
                SoftBodyContactSource.ClearAllRegistered();

                animator = charGo != null
                    ? charGo.GetComponentInChildren<Animator>(true)
                    : UnityEngine.Object.FindFirstObjectByType<Animator>();
                if (animator == null) throw new InvalidOperationException("No Animator found on character.");
                if (charGo == null) charGo = animator.gameObject;

                ctrl = charGo.GetComponentInChildren<SoftBodyBreastController>(true);
                rig = charGo.GetComponentInChildren<SelfHandBreastRigController>(true);
                gpz = charGo.GetComponentInChildren<GPZOpenXRContactBridge>(true);
                if (ctrl == null || rig == null || gpz == null)
                    throw new InvalidOperationException("Character missing SoftBodyBreastController / SelfHandBreastRigController / GPZOpenXRContactBridge.");

                var seizaPartnerCtrl = charGo.GetComponent<SeizaSupinePartnerController>();
                if (seizaPartnerCtrl != null)
                {
                    seizaPartnerCtrl.ForceClearSeizaStates();
                    seizaPartnerCtrl.ResetBaselineToCurrentTransform();
                }

                // Pre-execution Material/Texture/Shader gate on Milltina
                millSmrs = charGo.GetComponentsInChildren<SkinnedMeshRenderer>(false);
                int millTotalMats = 0, millMatsWithTex = 0, millErrShaders = 0;
                var seenMillMats = new HashSet<Material>();
                savedRecalc = new bool[millSmrs.Length];
                savedOff = new bool[millSmrs.Length];
                savedQuality = new SkinQuality[millSmrs.Length];
                for (int i = 0; i < millSmrs.Length; i++)
                {
                    savedRecalc[i] = millSmrs[i].forceMatrixRecalculationPerRender;
                    savedOff[i] = millSmrs[i].updateWhenOffscreen;
                    savedQuality[i] = millSmrs[i].quality;
                    millSmrs[i].forceMatrixRecalculationPerRender = true;
                    millSmrs[i].updateWhenOffscreen = true;
                    millSmrs[i].quality = SkinQuality.Bone4;
                    foreach (var m in millSmrs[i].sharedMaterials)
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

                // Spawn Partner & run Pre-execution Material/Texture/Shader gate on Partner
                partnerGo = (GameObject)PrefabUtility.InstantiatePrefab(partnerPrefab);
                partnerGo.name = "__PreviewKneelUprightPartner";
                var partnerSmrs = partnerGo.GetComponentsInChildren<SkinnedMeshRenderer>(false);
                int partTotalMats = 0, partMatsWithTex = 0, partErrShaders = 0;
                var seenPartMats = new HashSet<Material>();
                foreach (var ps in partnerSmrs)
                {
                    foreach (var m in ps.sharedMaterials)
                    {
                        if (m == null || !seenPartMats.Add(m)) continue;
                        partTotalMats++;
                        if (m.shader == null || m.shader.name == "Hidden/InternalErrorShader") partErrShaders++;
                        if ((m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap") != null) ||
                            (m.HasProperty("_MainTex") && m.GetTexture("_MainTex") != null))
                            partMatsWithTex++;
                    }
                }
                if (partErrShaders > 0 || partMatsWithTex < partTotalMats)
                    throw new InvalidOperationException($"Partner Material/Texture gate failed: {partMatsWithTex}/{partTotalMats}, ErrShaders={partErrShaders}");

                solver = new UprightStandingPartnerSolver();
                if (!solver.Initialize(partnerGo))
                    throw new InvalidOperationException("Failed to initialize UprightStandingPartnerSolver.");

                springBones = charGo.GetComponentsInChildren<VRMSpringBone>(true);
                savedSbTypes = new VRMSpringBone.SpringBoneUpdateType[springBones.Length];
                for (int i = 0; i < springBones.Length; i++)
                {
                    savedSbTypes[i] = springBones[i].m_updateType;
                    springBones[i].m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual;
                    springBones[i].Setup(force: true);
                }

                prevAnimEnabled = animator.enabled;
                prevRootMotion = animator.applyRootMotion;
                prevCulling = animator.cullingMode;
                animator.enabled = true;
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

                // Calibrate Milltina sockets once in upright rest pose
                ctrl.EnsurePreset();
                ctrl.ApplyBodyShape();
                ctrl.SyncSpringBoneFromPreset();
                ctrl.ClearExternalBreastHolds();
                ctrl.ClearExternalPlugCapsule();
                ctrl.ClearExternalSupportSurface();
                ctrl.ClearExternalForwardStretch();
                ctrl.SetExtraUnderSupportCradle(0f, 0f, 0f, 0f, 1.0f, 0f);
                ctrl.StepSoftBody(1f / 30f);
                rig.CacheReferences();
                rig.CalibrateSurfaceSockets(true);
                gpz.CacheReferences();
                gpz.CalibrateCleavageSockets(true);

                // Cache Milltina upright rest-pose torso/head orientations & zero-twist leg frames for 90-deg upright kneel
                Transform mHipsT = animator.GetBoneTransform(HumanBodyBones.Hips);
                Transform mSpineT = animator.GetBoneTransform(HumanBodyBones.Spine);
                Transform mChestT = animator.GetBoneTransform(HumanBodyBones.Chest);
                Transform mUChestT = animator.GetBoneTransform(HumanBodyBones.UpperChest);
                Transform mNeckT = animator.GetBoneTransform(HumanBodyBones.Neck);
                Transform mHeadT = animator.GetBoneTransform(HumanBodyBones.Head);
                Transform mLULT = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
                Transform mRULT = animator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
                Transform mLLLT = animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
                Transform mRLLT = animator.GetBoneTransform(HumanBodyBones.RightLowerLeg);
                Transform mLFootT = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
                Transform mRFootT = animator.GetBoneTransform(HumanBodyBones.RightFoot);
                Transform mLToesT = animator.GetBoneTransform(HumanBodyBones.LeftToes);
                Transform mRToesT = animator.GetBoneTransform(HumanBodyBones.RightToes);

                Quaternion restHipsRot = mHipsT != null ? mHipsT.rotation : Quaternion.identity;
                Quaternion restSpineRot = mSpineT != null ? mSpineT.rotation : Quaternion.identity;
                Quaternion restChestRot = mChestT != null ? mChestT.rotation : Quaternion.identity;
                Quaternion restUChestRot = mUChestT != null ? mUChestT.rotation : Quaternion.identity;
                Quaternion restNeckRot = mNeckT != null ? mNeckT.rotation : Quaternion.identity;
                Quaternion restHeadRot = mHeadT != null ? mHeadT.rotation : Quaternion.identity;
                float mThighLenL = (mLULT != null && mLLLT != null) ? Vector3.Distance(mLULT.position, mLLLT.position) : 0.30f;
                float mThighLenR = (mRULT != null && mRLLT != null) ? Vector3.Distance(mRULT.position, mRLLT.position) : 0.30f;
                float mThighLenAvg = 0.5f * (mThighLenL + mThighLenR);

                Quaternion ComputeInvRestKneelLimb(Transform a, Transform b)
                {
                    if (a == null || b == null) return Quaternion.identity;
                    Vector3 d = (b.position - a.position).normalized;
                    Vector3 f = Vector3.Cross(d, Vector3.right).normalized;
                    if (f.sqrMagnitude < 1e-5f) f = Vector3.forward;
                    return Quaternion.Inverse(Quaternion.LookRotation(f, -d)) * a.rotation;
                }
                Quaternion ComputeInvRestKneelFoot(Transform ft, Transform toes)
                {
                    if (ft == null) return Quaternion.identity;
                    Vector3 fwd0 = toes != null ? (toes.position - ft.position) : Vector3.forward;
                    if (fwd0.sqrMagnitude < 1e-5f) fwd0 = Vector3.forward;
                    else fwd0.Normalize();
                    Vector3 up0 = Vector3.ProjectOnPlane(Vector3.up, fwd0);
                    if (up0.sqrMagnitude < 1e-5f) up0 = Vector3.up;
                    else up0.Normalize();
                    return Quaternion.Inverse(Quaternion.LookRotation(fwd0, up0)) * ft.rotation;
                }

                Quaternion invRestUL_L = ComputeInvRestKneelLimb(mLULT, mLLLT);
                Quaternion invRestUL_R = ComputeInvRestKneelLimb(mRULT, mRLLT);
                Quaternion invRestLL_L = ComputeInvRestKneelLimb(mLLLT, mLFootT);
                Quaternion invRestLL_R = ComputeInvRestKneelLimb(mRLLT, mRFootT);
                Quaternion invRestFoot_L = ComputeInvRestKneelFoot(mLFootT, mLToesT);
                Quaternion invRestFoot_R = ComputeInvRestKneelFoot(mRFootT, mRToesT);
                Quaternion restLocalToes_L = (mLFootT != null && mLToesT != null) ? Quaternion.Inverse(mLFootT.rotation) * mLToesT.rotation : Quaternion.identity;
                Quaternion restLocalToes_R = (mRFootT != null && mRToesT != null) ? Quaternion.Inverse(mRFootT.rotation) * mRToesT.rotation : Quaternion.identity;

                float plugLen = Mathf.Max(0.10f, gpz.plugLengthMeters);
                float plugRad = Mathf.Max(0.010f, gpz.plugRadiusMeters);
                var initPlugInfo = new SupineVerticalPlugResult
                {
                    PlugBaseWorld = new Vector3(0f, 0.55f, 0.15f),
                    PlugTipWorld = new Vector3(0f, 0.55f, 0.015f),
                    PlugAxisWorld = Vector3.back,
                    PlugRotationWorld = Quaternion.LookRotation(Vector3.back, Vector3.up),
                    PlugLengthM = plugLen,
                    PlugRadiusM = plugRad
                };
                plugRoot = CreateSupineVerticalPlugVisual(initPlugInfo, out plugMat);
                if (!showPlug)
                {
                    var mr = plugRoot.GetComponentInChildren<MeshRenderer>(true);
                    if (mr != null) mr.enabled = false;
                }
                gpz.worldPlugTransform = plugRoot.transform;
                gpz.enableSoftPlugTilt = false;

                tmpBake = new Mesh();

                // Cache Milltina vertex groups on Milltina_body for part-by-part 3D clearance diagnostics
                SkinnedMeshRenderer bodySmr = gpz.bodySkinnedMesh;
                if (bodySmr == null)
                {
                    foreach (var s in millSmrs)
                        if (s != null && s.name.IndexOf("body", StringComparison.OrdinalIgnoreCase) >= 0) { bodySmr = s; break; }
                }
                var millBreastVertIdxs = new List<int>();
                var millArmVertIdxs = new List<int>();
                var millTorsoVertIdxs = new List<int>();
                var millLegVertIdxs = new List<int>();
                var millHeadVertIdxs = new List<int>();
                if (bodySmr != null && bodySmr.sharedMesh != null)
                {
                    var bones = bodySmr.bones;
                    var bws = bodySmr.sharedMesh.boneWeights;
                    var breastSet = new HashSet<int>();
                    var armSet = new HashSet<int>();
                    var torsoSet = new HashSet<int>();
                    var legSet = new HashSet<int>();
                    var headSet = new HashSet<int>();

                    var tBL = ctrl.breastLeft != null ? new HashSet<Transform>(ctrl.breastLeft.GetComponentsInChildren<Transform>(true)) : new HashSet<Transform>();
                    var tBR = ctrl.breastRight != null ? new HashSet<Transform>(ctrl.breastRight.GetComponentsInChildren<Transform>(true)) : new HashSet<Transform>();
                    var tArm = new HashSet<Transform>();
                    Transform mLUA = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
                    Transform mRUA = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
                    if (mLUA != null) foreach (var t in mLUA.GetComponentsInChildren<Transform>(true)) tArm.Add(t);
                    if (mRUA != null) foreach (var t in mRUA.GetComponentsInChildren<Transform>(true)) tArm.Add(t);

                    var tLeg = new HashSet<Transform>();
                    Transform mLUL = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
                    Transform mRUL = animator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
                    if (mLUL != null) foreach (var t in mLUL.GetComponentsInChildren<Transform>(true)) tLeg.Add(t);
                    if (mRUL != null) foreach (var t in mRUL.GetComponentsInChildren<Transform>(true)) tLeg.Add(t);

                    var tHead = new HashSet<Transform>();
                    Transform mNeck = animator.GetBoneTransform(HumanBodyBones.Neck);
                    if (mNeck != null) foreach (var t in mNeck.GetComponentsInChildren<Transform>(true)) tHead.Add(t);

                    Transform mHips = animator.GetBoneTransform(HumanBodyBones.Hips);
                    Transform mSpine = animator.GetBoneTransform(HumanBodyBones.Spine);
                    Transform mChest = animator.GetBoneTransform(HumanBodyBones.Chest);
                    Transform mUChest = animator.GetBoneTransform(HumanBodyBones.UpperChest);

                    for (int bi = 0; bi < bones.Length; bi++)
                    {
                        Transform b = bones[bi];
                        if (b == null) continue;
                        if (tBL.Contains(b) || tBR.Contains(b)) breastSet.Add(bi);
                        else if (tArm.Contains(b)) armSet.Add(bi);
                        else if (tLeg.Contains(b)) legSet.Add(bi);
                        else if (tHead.Contains(b)) headSet.Add(bi);
                        else if (b == mHips || b == mSpine || b == mChest || b == mUChest) torsoSet.Add(bi);
                    }

                    for (int vi = 0; vi < bws.Length; vi++)
                    {
                        var bw = bws[vi];
                        float Sum(HashSet<int> set) =>
                            (set.Contains(bw.boneIndex0) ? bw.weight0 : 0f) +
                            (set.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                            (set.Contains(bw.boneIndex2) ? bw.weight2 : 0f) +
                            (set.Contains(bw.boneIndex3) ? bw.weight3 : 0f);

                        float wB = Sum(breastSet);
                        float wA = Sum(armSet);
                        float wL = Sum(legSet);
                        float wH = Sum(headSet);
                        float wT = Sum(torsoSet);

                        if (wB >= 0.25f) millBreastVertIdxs.Add(vi);
                        if (wA >= 0.40f) millArmVertIdxs.Add(vi);
                        if (wL >= 0.45f) millLegVertIdxs.Add(vi);
                        if (wH >= 0.45f) millHeadVertIdxs.Add(vi);
                        if (wT >= 0.45f && wB < 0.15f && wA < 0.20f && wL < 0.20f) millTorsoVertIdxs.Add(vi);
                    }
                }

                // Also locate Milltina face/hair SMRs for head-to-partner clearance check
                var millHeadSmrs = new List<SkinnedMeshRenderer>();
                foreach (var s in millSmrs)
                {
                    if (s == null || s == bodySmr) continue;
                    string sn = s.name.ToLowerInvariant();
                    if (sn.Contains("face") || sn.Contains("hair"))
                        millHeadSmrs.Add(s);
                }

                Camera cam = null;
                if (!diagnoseOnly)
                {
                    var mSwapped = UnityPreviewRecorderTool.SwapTransparentLilToonForBatchmode(millSmrs);
                    if (mSwapped != null) swappedMats.AddRange(mSwapped);
                    var pSwapped = UnityPreviewRecorderTool.SwapTransparentLilToonForBatchmode(partnerSmrs);
                    if (pSwapped != null) swappedMats.AddRange(pSwapped);

                    camGo = new GameObject("__KneelPartnerInitPreviewCam");
                    cam = camGo.AddComponent<Camera>();
                    cam.clearFlags = CameraClearFlags.SolidColor;
                    cam.backgroundColor = new Color(0.18f, 0.21f, 0.26f, 1f);
                    cam.fieldOfView = 32f;
                    cam.nearClipPlane = 0.04f;
                    cam.farClipPlane = 30f;
                    cam.depthTextureMode |= DepthTextureMode.Depth;
                    var uac = camGo.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
                    if (uac == null) uac = camGo.AddComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
                    uac.requiresDepthOption = UnityEngine.Rendering.Universal.CameraOverrideOption.On;

                    rt = new RenderTexture(panelW, panelH, 24, RenderTextureFormat.ARGB32);
                    panelTex = new Texture2D(panelW, panelH, TextureFormat.RGB24, false);
                    combined = new Texture2D(panelW * 2, panelH * 2 + headerH, TextureFormat.RGB24, false);
                    cam.targetTexture = rt;

                    // Progressive GPU warm-up (RTX 50-series TDR guard)
                    plugRoot.SetActive(false);
                    foreach (var s in millSmrs) s.enabled = false;
                    foreach (var ps in partnerSmrs) ps.enabled = false;
                    cam.Render(); RenderTexture.active = rt; panelTex.ReadPixels(new Rect(0, 0, panelW, panelH), 0, 0, false); RenderTexture.active = null; GL.Flush();
                    foreach (var s in millSmrs)
                    {
                        s.enabled = true;
                        cam.Render(); RenderTexture.active = rt; panelTex.ReadPixels(new Rect(0, 0, panelW, panelH), 0, 0, false); RenderTexture.active = null; GL.Flush();
                    }
                    foreach (var ps in partnerSmrs)
                    {
                        ps.enabled = true;
                        cam.Render(); RenderTexture.active = rt; panelTex.ReadPixels(new Rect(0, 0, panelW, panelH), 0, 0, false); RenderTexture.active = null; GL.Flush();
                    }
                    plugRoot.SetActive(true);
                    Directory.CreateDirectory(outDirPath);
                }

                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "KNEEL_PARTNER_INIT_BASE: Variant={0}({1}) MillMats={2}/{3} Err={4} | Partner={5} NativeH={6:F3}m Scale={7:F2} PartnerMats={8}/{9} Err={10}",
                    charGo.name, variantTag, millMatsWithTex, millTotalMats, millErrShaders,
                    Path.GetFileName(partnerPrefabPath), solver.NativeHeightM, solverCfg.PartnerScale, partMatsWithTex, partTotalMats, partErrShaders));

                void EvalSignedClearance(
                    IList<Vector3> queryPts,
                    int queryStride,
                    List<Vector3> pClosedPos,
                    List<Vector3> pClosedNrm,
                    Dictionary<long, List<int>> pGrid,
                    out float minSignedMm,
                    out int penCount)
                {
                    minSignedMm = 999f;
                    penCount = 0;
                    if (queryPts == null || queryPts.Count == 0 || pClosedPos.Count == 0) return;
                    const float invCell = 1f / 0.035f;
                    long Pack(int cx, int cy, int cz) => ((long)(cx + 2048) << 24) | ((long)(cy + 2048) << 12) | (long)(cz + 2048);

                    for (int k = 0; k < queryPts.Count; k += queryStride)
                    {
                        Vector3 av = queryPts[k];
                        int cx0 = Mathf.FloorToInt(av.x * invCell);
                        int cy0 = Mathf.FloorToInt(av.y * invCell);
                        int cz0 = Mathf.FloorToInt(av.z * invCell);
                        float bestSq = float.MaxValue;
                        int bestPi = -1;
                        for (int dx = -2; dx <= 2; dx++)
                        for (int dy = -2; dy <= 2; dy++)
                        for (int dz = -2; dz <= 2; dz++)
                        {
                            if (!pGrid.TryGetValue(Pack(cx0 + dx, cy0 + dy, cz0 + dz), out var bucket)) continue;
                            for (int bi = 0; bi < bucket.Count; bi++)
                            {
                                int pi = bucket[bi];
                                float dSq = (av - pClosedPos[pi]).sqrMagnitude;
                                if (dSq < bestSq) { bestSq = dSq; bestPi = pi; }
                            }
                        }
                        if (bestPi < 0) continue;
                        float d = Mathf.Sqrt(bestSq);
                        Vector3 diff = av - pClosedPos[bestPi];
                        float sDot = Vector3.Dot(diff, pClosedNrm[bestPi]);
                        float cosAng = d > 1e-5f ? (sDot / d) : 0f;
                        float signedMm;
                        if (cosAng < -0.22f && sDot < -0.0015f && d < 0.065f)
                        {
                            penCount++;
                            signedMm = sDot * 1000f;
                        }
                        else
                        {
                            signedMm = d * 1000f;
                        }
                        if (signedMm < minSignedMm) minSignedMm = signedMm;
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

                float dt = 1f / 30f;
                int cycleFrames = 120;
                var jsonItems = new System.Text.StringBuilder();
                jsonItems.Append("[");
                bool firstItem = true;

                bool hasRefPlugPartner = false;
                Vector3 refPlugBaseW = Vector3.zero, refPlugTipW = Vector3.zero, refPlugAxisW = Vector3.back;
                CleavageSocketMode refSocketMode = CleavageSocketMode.Vertical;
                float refPartnerScale = 1.0f;
                float refPartnerLegSpreadDeg = 0.0f;
                Vector3 refPartnerTargetBaseW = Vector3.zero;
                float refMillHipsZ0 = 0f;
                bool hasSolvedNormalRef = false;
                Vector3 normalRefPlugBaseW = Vector3.zero, normalRefPlugTipW = Vector3.zero, normalRefPlugAxisW = Vector3.up;
                float normalRefPartnerScale = 1.0f;
                float normalRefPartnerLegSpreadDeg = 0.0f;
                bool hasAlignRefChestZ = false;
                float alignRefMeanChestZ = 0f;
                bool alignRefIsNormal = false;

                foreach (int mIdx in execIndices)
                {
                    bool isRefSourcePass = (refPlugPartnerMotionIdx >= 0 && mIdx == refPlugPartnerMotionIdx);
                    bool isAlignSourcePass = (alignChestZMotionIdx >= 0 && mIdx == alignChestZMotionIdx);
                    bool isRefOnlyPass = (isRefSourcePass || isAlignSourcePass) && !requestedIndices.Contains(mIdx);
                    bool useRefPlugPartner = hasRefPlugPartner && !isRefSourcePass;
                    bool motionLockPeak = lockPeakBreastForeAftOnly && (lockPeakIndices.Count > 0 ? lockPeakIndices.Contains(mIdx) : !isRefOnlyPass);

                    var entry = ApprovedKneelNormalClips[mIdx];
                    AnimationClip clip = motionClips[mIdx];
                    float clipLen = Mathf.Max(0.1f, clip.length);

                    bool useNormalBellyTilt = normalPlugTiltFromBellyDeg >= 0f && (!isRefSourcePass || refPlugPartnerMotionIdx >= 2);
                    CleavageSocketMode mode = useNormalBellyTilt
                        ? CleavageSocketMode.Normal
                        : (useRefPlugPartner ? refSocketMode : ((mIdx < 2) ? CleavageSocketMode.Vertical : CleavageSocketMode.Normal));
                    HandContactMode recMode = MotionAnimatorIntegrationTool.GetRecommendedContactMode(0, mIdx, clip.name);
                    bool hasModeOverride = recMode != HandContactMode.BreastSurfaceSocketIK;
                    float liftGain = MotionAnimatorIntegrationTool.GetRecommendedLiftFollowGain(0, mIdx);
                    float underLift = MotionAnimatorIntegrationTool.GetRecommendedUnderLiftHeightMeters(0, mIdx);
                    float squeeze = MotionAnimatorIntegrationTool.GetRecommendedSqueezeStrength(0, mIdx, clip.name);

                    PlayableGraph graph = PlayableGraph.Create($"KneelPartnerInit_{mIdx}");
                    try
                    {
                        graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                        var aOut = AnimationPlayableOutput.Create(graph, "Anim", animator);
                        var aPlay = AnimationClipPlayable.Create(graph, clip);
                        aPlay.SetApplyFootIK(!uprightKneelMilltina);
                        aPlay.SetApplyPlayableIK(false);
                        aOut.SetSourcePlayable(aPlay);
                        graph.Play();

                        float cachedUprightKneelHipsY = float.NaN;
                        bool hasPlantedKneel = false;
                        Vector3 plantedKneeL = Vector3.zero, plantedKneeR = Vector3.zero;
                        Quaternion plantedLLRotL = Quaternion.identity, plantedLLRotR = Quaternion.identity;
                        Quaternion plantedFootRotL = Quaternion.identity, plantedFootRotR = Quaternion.identity;
                        Quaternion plantedToesRotL = Quaternion.identity, plantedToesRotR = Quaternion.identity;
                        float hipsToHipMidOffsetY = 0f;

                        Quaternion ZeroPitchWorld(Quaternion animW, Quaternion restW, float yawScale, float rollScale)
                        {
                            Quaternion d = animW * Quaternion.Inverse(restW);
                            Vector3 e = d.eulerAngles;
                            float yaw = (e.y > 180f ? e.y - 360f : e.y) * yawScale;
                            float roll = (e.z > 180f ? e.z - 360f : e.z) * rollScale;
                            return Quaternion.Euler(0f, yaw, roll) * restW;
                        }

                        void ApplyUprightKneelIfEnabled(bool solveGroundY)
                        {
                            if (!uprightKneelMilltina || mHipsT == null) return;

                            Quaternion animHipsW = mHipsT.rotation;
                            Quaternion animSpineW = mSpineT != null ? mSpineT.rotation : restSpineRot;
                            Quaternion animChestW = mChestT != null ? mChestT.rotation : restChestRot;
                            Quaternion animUChestW = mUChestT != null ? mUChestT.rotation : restUChestRot;

                            // 1) Remove all forward torso/pelvis lean (pitch=0) while preserving natural yaw/roll sway
                            mHipsT.rotation = ZeroPitchWorld(animHipsW, restHipsRot, 0.70f, 0.70f);
                            if (mSpineT != null) mSpineT.rotation = ZeroPitchWorld(animSpineW, restSpineRot, 0.80f, 0.80f);
                            if (mChestT != null) mChestT.rotation = ZeroPitchWorld(animChestW, restChestRot, 0.85f, 0.85f);
                            if (mUChestT != null) mUChestT.rotation = ZeroPitchWorld(animUChestW, restUChestRot, 0.85f, 0.85f);
                            if (mNeckT != null) mNeckT.rotation = restNeckRot;
                            if (mHeadT != null) mHeadT.rotation = Quaternion.AngleAxis(milltinaHeadPitchDeg, Vector3.right) * restHeadRot;

                            // 2) Exact 90-degree kneeling legs at initial grounding, then zero-slide planted knees & shins across full cycle
                            if (solveGroundY || !hasPlantedKneel || float.IsNaN(cachedUprightKneelHipsY))
                            {
                                // Pure neutral vertical pose at frame-0 calibration so knees sit strictly 90-deg & symmetric
                                mHipsT.rotation = restHipsRot;
                                if (mSpineT != null) mSpineT.rotation = restSpineRot;
                                if (mChestT != null) mChestT.rotation = restChestRot;
                                if (mUChestT != null) mUChestT.rotation = restUChestRot;
                                if (mLULT != null) mLULT.rotation = Quaternion.LookRotation(Vector3.forward, Vector3.up) * invRestUL_L;
                                if (mRULT != null) mRULT.rotation = Quaternion.LookRotation(Vector3.forward, Vector3.up) * invRestUL_R;
                                if (mLLLT != null) mLLLT.rotation = Quaternion.LookRotation(Vector3.down, Vector3.forward) * invRestLL_L;
                                if (mRLLT != null) mRLLT.rotation = Quaternion.LookRotation(Vector3.down, Vector3.forward) * invRestLL_R;

                                Vector3 fFwd = new Vector3(0f, -0.08f, -0.9968f).normalized;
                                Vector3 fUp = Vector3.Cross(fFwd, Vector3.right).normalized;
                                if (mLFootT != null) mLFootT.rotation = Quaternion.LookRotation(fFwd, fUp) * invRestFoot_L;
                                if (mRFootT != null) mRFootT.rotation = Quaternion.LookRotation(fFwd, fUp) * invRestFoot_R;
                                if (mLToesT != null && mLFootT != null) mLToesT.rotation = mLFootT.rotation * restLocalToes_L;
                                if (mRToesT != null && mRFootT != null) mRToesT.rotation = mRFootT.rotation * restLocalToes_R;

                                if (bodySmr != null && millLegVertIdxs.Count > 0)
                                {
                                    for (int gi = 0; gi < 2; gi++)
                                    {
                                        var mvG = BakeMilltinaWorldVerts(bodySmr, tmpBake);
                                        float legMinY = float.MaxValue;
                                        for (int k = 0; k < millLegVertIdxs.Count; k++)
                                        {
                                            float vy = mvG[millLegVertIdxs[k]].y;
                                            if (vy < legMinY) legMinY = vy;
                                        }
                                        if (legMinY < 1e5f)
                                            mHipsT.position += Vector3.up * (0.0f - legMinY);
                                    }
                                }
                                cachedUprightKneelHipsY = mHipsT.position.y;
                                if (mLULT != null && mRULT != null && mLLLT != null && mRLLT != null && mLFootT != null && mRFootT != null)
                                {
                                    plantedKneeL = mLLLT.position;
                                    plantedKneeR = mRLLT.position;
                                    plantedLLRotL = mLLLT.rotation;
                                    plantedLLRotR = mRLLT.rotation;
                                    plantedFootRotL = mLFootT.rotation;
                                    plantedFootRotR = mRFootT.rotation;
                                    if (mLToesT != null) plantedToesRotL = mLToesT.rotation;
                                    if (mRToesT != null) plantedToesRotR = mRToesT.rotation;
                                    hipsToHipMidOffsetY = mHipsT.position.y - 0.5f * (mLULT.position.y + mRULT.position.y);
                                    hasPlantedKneel = true;
                                }
                            }
                            else if (hasPlantedKneel && mLULT != null && mRULT != null && mLLLT != null && mRLLT != null)
                            {
                                // Rigid-thigh circular arc around 100% planted floor knees -> 0.00mm knee/foot ice-skating during fore-aft stroke!
                                // When motionLockPeak is active, keep hips Y strictly horizontal so breast vertical span stays ~0mm!
                                Vector3 hp = mHipsT.position;
                                if (motionLockPeak)
                                {
                                    hp.y = cachedUprightKneelHipsY;
                                }
                                else
                                {
                                    float kneeMidY = 0.5f * (plantedKneeL.y + plantedKneeR.y);
                                    float kneeMidZ = 0.5f * (plantedKneeL.z + plantedKneeR.z);
                                    float dz = Mathf.Clamp(hp.z - kneeMidZ, -mThighLenAvg * 0.55f, mThighLenAvg * 0.55f);
                                    float hipJointY = kneeMidY + Mathf.Sqrt(Mathf.Max(0.01f, mThighLenAvg * mThighLenAvg - dz * dz));
                                    hp.y = hipJointY + hipsToHipMidOffsetY;
                                }
                                mHipsT.position = hp;

                                void AimThighToPlantedKnee(Transform ul, Transform ll, Transform ft, Transform ts, Quaternion invRestUL, Vector3 targetKnee, Quaternion pLLRot, Quaternion pFtRot, Quaternion pTsRot)
                                {
                                    Vector3 uDown = (targetKnee - ul.position).normalized;
                                    Vector3 uFwd = Vector3.Cross(uDown, Vector3.right);
                                    if (uFwd.sqrMagnitude < 1e-5f) uFwd = Vector3.forward;
                                    uFwd.Normalize();
                                    ul.rotation = Quaternion.LookRotation(uFwd, -uDown) * invRestUL;
                                    ll.rotation = pLLRot;
                                    if (ft != null) ft.rotation = pFtRot;
                                    if (ts != null) ts.rotation = pTsRot;
                                }
                                AimThighToPlantedKnee(mLULT, mLLLT, mLFootT, mLToesT, invRestUL_L, plantedKneeL, plantedLLRotL, plantedFootRotL, plantedToesRotL);
                                AimThighToPlantedKnee(mRULT, mRLLT, mRFootT, mRToesT, invRestUL_R, plantedKneeR, plantedLLRotR, plantedFootRotR, plantedToesRotR);
                            }
                        }

                        bool hasPeakBreastLock = false;
                        double peakBreastTimeSec = 0.0;
                        float peakHipsX = 0f;
                        float activeUnderLift = underLift;
                        float motionHipsZShiftM = hipsZShiftMapM.TryGetValue(mIdx, out float szm) ? szm : 0f;
                        bool hasMotionHipsZAmpScale = hipsZAmpScaleMap.TryGetValue(mIdx, out float motionHipsZAmpScale);
                        float clipMaxHipsZ = 0f;
                        float clipMinRawHipsY = 0f, clipMaxRawHipsY = 0f;
                        bool enableMotionLateralPump = lateralPumpSpanM > 1e-5f && recMode == HandContactMode.LateralArmSqueeze;
                        if ((hasMotionHipsZAmpScale || enableMotionLateralPump) && mHipsT != null)
                        {
                            float mxZ = float.NegativeInfinity;
                            float mnY = float.PositiveInfinity, mxY = float.NegativeInfinity;
                            for (int si = 0; si < 32; si++)
                            {
                                aPlay.SetTime((clipLen * si) / 32.0);
                                graph.Evaluate(0f);
                                Vector3 hpS = mHipsT.position;
                                if (hpS.z > mxZ) mxZ = hpS.z;
                                if (hpS.y < mnY) mnY = hpS.y;
                                if (hpS.y > mxY) mxY = hpS.y;
                            }
                            clipMaxHipsZ = mxZ > -1e5f ? mxZ : 0f;
                            clipMinRawHipsY = mnY < 1e5f ? mnY : 0f;
                            clipMaxRawHipsY = mxY > -1e5f ? mxY : 0f;
                        }

                        float MapMotionHipsZ(float rawZ)
                        {
                            float z = hasMotionHipsZAmpScale
                                ? (clipMaxHipsZ + (rawZ - clipMaxHipsZ) * motionHipsZAmpScale)
                                : rawZ;
                            return z + motionHipsZShiftM;
                        }

                        void EvaluateMotionPoseAt(double tSec, bool solveGroundY)
                        {
                            if (motionLockPeak && hasPeakBreastLock && mHipsT != null)
                            {
                                aPlay.SetTime(tSec);
                                graph.Evaluate(0f);
                                float liveHipsZ = mHipsT.position.z;

                                aPlay.SetTime(peakBreastTimeSec);
                                graph.Evaluate(0f);
                                Vector3 pH = mHipsT.position;
                                pH.x = peakHipsX;
                                pH.z = MapMotionHipsZ(liveHipsZ);
                                mHipsT.position = pH;
                                ApplyUprightKneelIfEnabled(solveGroundY);
                            }
                            else
                            {
                                aPlay.SetTime(tSec);
                                graph.Evaluate(0f);
                                if (enableMotionLateralPump && mHipsT != null)
                                {
                                    float spanY = clipMaxRawHipsY - clipMinRawHipsY;
                                    float pump01 = spanY > 1e-4f
                                        ? Mathf.InverseLerp(clipMinRawHipsY, clipMaxRawHipsY, mHipsT.position.y)
                                        : (0.5f - 0.5f * Mathf.Cos((float)(tSec / clipLen) * Mathf.PI * 4f));
                                    rig.SetLateralArmSqueezePump(pump01, lateralPumpSpanM);
                                }
                                if ((hasMotionHipsZAmpScale || Mathf.Abs(motionHipsZShiftM) > 1e-6f) && mHipsT != null)
                                {
                                    Vector3 pH = mHipsT.position;
                                    pH.z = MapMotionHipsZ(pH.z);
                                    mHipsT.position = pH;
                                }
                                ApplyUprightKneelIfEnabled(solveGroundY);
                            }
                        }

                        void ResetClipStateAtZero()
                        {
                            ctrl.ClearExternalBreastHolds();
                            ctrl.ClearExternalPlugCapsule();
                            ctrl.ClearExternalSupportSurface();
                            ctrl.ClearExternalForwardStretch();
                            ctrl.ClearPreseededSelfGrabPalmAnchors();
                            rig.ClearJointAngleOverrides();
                            rig.ClearLiveFingerBreastConform();
                            rig.ClearExternalBreastGatherOverride();
                            rig.ClearExternalHandFrontStopZ();
                            rig.ClearLateralArmSqueezePartnerGuard();
                            if (hasModeOverride) rig.SetContactModeOverride(true, recMode);
                            else rig.ClearContactModeOverride();
                            if (enableLateralPartnerGuard && recMode == HandContactMode.LateralArmSqueeze)
                                rig.SetLateralArmSqueezePartnerGuard(true, lateralShoulderRetractM, lateralElbowFlexDeg);
                            rig.ResetWeightsImmediate(1f, 1f, squeeze, liftGain, 1f, activeUnderLift);
                            rig.SetInteractionTargets(1f, 1f, squeeze, liftGain, 10f, 1f, activeUnderLift, mode);
                            gpz.activeSocketMode = mode;
                            gpz.ClearExternalDentOverride();
                            gpz.ClearExternalFrontWallSquishPlane();
                            gpz.ClearExternalBodyContourCapsules();
                            EvaluateMotionPoseAt(0.0, float.IsNaN(cachedUprightKneelHipsY));
                            foreach (var sp in springBones) if (sp != null) sp.Setup(force: true);
                            ctrl.ResetSimulationState();
                        }

                        // Optional Peak Breast Height Detection Pass: locate exact timestamp where breasts reach highest Y,
                        // then solve closed-loop DC underLift so locked fore-aft-only motion holds that exact peak height!
                        if (motionLockPeak)
                        {
                            hasPeakBreastLock = false;
                            activeUnderLift = underLift;
                            ResetClipStateAtZero();
                            int peakWarm = 24;
                            for (int w = 0; w < peakWarm; w++)
                            {
                                EvaluateMotionPoseAt((clipLen * w) / peakWarm, false);
                                rig.StepHandFit(dt);
                                foreach (var sp in springBones) if (sp != null && sp.isActiveAndEnabled) sp.ManualUpdate(dt);
                                ctrl.StepSoftBody(dt);
                            }
                            float bestBreastY = float.NegativeInfinity;
                            float worstBreastY = float.PositiveInfinity;
                            int peakSamples = 60;
                            Transform bLTipT = (ctrl.breastLeft != null && ctrl.breastLeft.childCount > 0) ? ctrl.breastLeft.GetChild(0) : ctrl.breastLeft;
                            Transform bRTipT = (ctrl.breastRight != null && ctrl.breastRight.childCount > 0) ? ctrl.breastRight.GetChild(0) : ctrl.breastRight;
                            for (int k = 0; k < peakSamples; k++)
                            {
                                double tk = (clipLen * k) / peakSamples;
                                EvaluateMotionPoseAt(tk, false);
                                rig.StepHandFit(dt);
                                foreach (var sp in springBones) if (sp != null && sp.isActiveAndEnabled) sp.ManualUpdate(dt);
                                ctrl.StepSoftBody(dt);
                                float bY = (bLTipT != null && bRTipT != null)
                                    ? 0.5f * (bLTipT.position.y + bRTipT.position.y)
                                    : 0f;
                                if (bY < worstBreastY) worstBreastY = bY;
                                if (bY > bestBreastY)
                                {
                                    bestBreastY = bY;
                                    peakBreastTimeSec = tk;
                                    peakHipsX = mHipsT != null ? mHipsT.position.x : 0f;
                                }
                            }
                            hasPeakBreastLock = true;

                            // Closed-loop DC underLift calibration so steady-state locked breast height matches exact bestBreastY
                            float settledLockedY = bestBreastY;
                            for (int li = 0; li < 5; li++)
                            {
                                ResetClipStateAtZero();
                                for (int w = 0; w < 24; w++)
                                {
                                    EvaluateMotionPoseAt(peakBreastTimeSec, false);
                                    rig.StepHandFit(dt);
                                    foreach (var sp in springBones) if (sp != null && sp.isActiveAndEnabled) sp.ManualUpdate(dt);
                                    ctrl.StepSoftBody(dt);
                                }
                                settledLockedY = (bLTipT != null && bRTipT != null)
                                    ? 0.5f * (bLTipT.position.y + bRTipT.position.y)
                                    : bestBreastY;
                                float yErr = bestBreastY - settledLockedY;
                                if (Mathf.Abs(yErr) <= 0.0005f || li == 4) break;
                                activeUnderLift = Mathf.Clamp(activeUnderLift + yErr * 0.90f, 0f, 0.045f);
                            }

                            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                "KNEEL_PEAK_LOCK[{0} {1}]: PeakTime={2:F3}s/{3:F3}s RawBreastTipY=[{4:F4}..{5:F4}]m (RawYSpan={6:F1}mm) | SolvedUnderLift={7:F1}mm (base={8:F1}mm) LockedTipY={9:F4}m (Err={10:+0.0;-0.0}mm)",
                                entry.idLabel, clip.name, peakBreastTimeSec, clipLen, worstBreastY, bestBreastY, (bestBreastY - worstBreastY) * 1000f,
                                activeUnderLift * 1000f, underLift * 1000f, settledLockedY, (settledLockedY - bestBreastY) * 1000f));
                        }

                        if (alignChestZMotionIdx >= 0 && (!isRefSourcePass || isAlignSourcePass) && mHipsT != null && mChestT != null)
                        {
                            hasPlantedKneel = false;
                            cachedUprightKneelHipsY = float.NaN;
                            float sumCz = 0f;
                            for (int si = 0; si < 32; si++)
                            {
                                EvaluateMotionPoseAt((clipLen * si) / 32.0, si == 0);
                                sumCz += mChestT.position.z;
                            }
                            float rawMeanCz = sumCz / 32f;
                            hasPlantedKneel = false;
                            cachedUprightKneelHipsY = float.NaN;
                            if (isAlignSourcePass)
                            {
                                hasAlignRefChestZ = true;
                                alignRefMeanChestZ = rawMeanCz;
                                alignRefIsNormal = useNormalBellyTilt;
                                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                    "KNEEL_ALIGN_Z[{0} {1}]: RefSource MeanChestZ={2:F4}m (HipsZShift={3:+0.0;-0.0}mm)",
                                    entry.idLabel, clip.name, alignRefMeanChestZ, motionHipsZShiftM * 1000f));
                            }
                            else if (hasAlignRefChestZ && useNormalBellyTilt == alignRefIsNormal)
                            {
                                float autoShiftM = alignRefMeanChestZ - rawMeanCz;
                                motionHipsZShiftM += autoShiftM;
                                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                    "KNEEL_ALIGN_Z[{0} {1}]: RefMotion=01-{2} RefMeanChestZ={3:F4}m RawMeanChestZ={4:F4}m AutoShift={5:+0.0;-0.0}mm TotalHipsZShift={6:+0.0;-0.0}mm",
                                    entry.idLabel, clip.name, alignChestZMotionIdx, alignRefMeanChestZ, rawMeanCz, autoShiftM * 1000f, motionHipsZShiftM * 1000f));
                            }
                        }

                        Vector3 plugBaseW, plugTipW, plugAxisW;
                        bool partnerNeedsAutoScale = false;
                        if (useRefPlugPartner && !(useNormalBellyTilt && !hasSolvedNormalRef))
                        {
                            if (useNormalBellyTilt && hasSolvedNormalRef)
                            {
                                plugBaseW = normalRefPlugBaseW;
                                plugTipW = normalRefPlugTipW;
                                plugAxisW = normalRefPlugAxisW;
                            }
                            else
                            {
                                plugBaseW = refPlugBaseW;
                                plugTipW = refPlugTipW;
                                plugAxisW = refPlugAxisW;
                            }
                        }
                        else
                        {
                            // Pass 1: Solve world-fixed 13.5cm GPZ plug base & axis matching approved 01-series calibration
                            ResetClipStateAtZero();
                            for (int w = 0; w < 15; w++)
                            {
                                EvaluateMotionPoseAt(((w + 1) * dt) % clipLen, false);
                                rig.StepHandFit(dt);
                                foreach (var sp in springBones) if (sp != null && sp.isActiveAndEnabled) sp.ManualUpdate(dt);
                                ctrl.StepSoftBody(dt);
                            }

                            Vector3 sumPos = Vector3.zero, sumDir = Vector3.zero;
                            var sampledPos = new Vector3[cycleFrames];
                            for (int f = 0; f < cycleFrames; f++)
                            {
                                EvaluateMotionPoseAt(((15 + f + 1) * dt) % clipLen, false);
                                rig.StepHandFit(dt);
                                foreach (var sp in springBones) if (sp != null && sp.isActiveAndEnabled) sp.ManualUpdate(dt);
                                ctrl.StepSoftBody(dt);
                                gpz.GetLiveCleavageSocketWorld(mode, out Vector3 sP, out Vector3 sD);
                                sampledPos[f] = sP;
                                sumPos += sP;
                                sumDir += sD;
                            }

                            Vector3 meanPos = sumPos / cycleFrames;
                            Vector3 avgInsertDir = sumDir.sqrMagnitude > 1e-6f
                                ? sumDir.normalized
                                : (mode == CleavageSocketMode.Vertical ? Vector3.back : Vector3.up);
                            avgInsertDir.x = 0f;
                            if (avgInsertDir.sqrMagnitude < 1e-6f)
                                avgInsertDir = (mode == CleavageSocketMode.Vertical) ? Vector3.back : Vector3.up;
                            avgInsertDir.Normalize();

                            float minProj = 999f, bestFwdZ = -999f, bestBackZ = 999f;
                            int minProjFrame = 0, maxFwdZFrame = 0, maxBackZFrame = 0;
                            for (int f = 0; f < cycleFrames; f++)
                            {
                                float p = Vector3.Dot(sampledPos[f] - meanPos, avgInsertDir);
                                if (p < minProj) { minProj = p; minProjFrame = f; }
                                if (sampledPos[f].z > bestFwdZ) { bestFwdZ = sampledPos[f].z; maxFwdZFrame = f; }
                                if (sampledPos[f].z < bestBackZ) { bestBackZ = sampledPos[f].z; maxBackZFrame = f; }
                            }

                            plugAxisW = avgInsertDir;
                            if (mode == CleavageSocketMode.Vertical)
                            {
                                ResetClipStateAtZero();
                                for (int w = 0; w < 15 + minProjFrame + 1; w++)
                                {
                                    EvaluateMotionPoseAt(((w + 1) * dt) % clipLen, false);
                                    rig.StepHandFit(dt);
                                    foreach (var sp in springBones) if (sp != null && sp.isActiveAndEnabled) sp.ManualUpdate(dt);
                                    ctrl.StepSoftBody(dt);
                                }

                                float liveSternumZ = 999f;
                                if (bodySmr != null)
                                {
                                    var vv0 = BakeMilltinaWorldVerts(bodySmr, tmpBake);
                                    for (int i = 0; i < vv0.Length; i++)
                                    {
                                        Vector3 wp = vv0[i];
                                        if (Mathf.Abs(wp.x - meanPos.x) < 0.015f && Mathf.Abs(wp.y - meanPos.y) < 0.040f)
                                        {
                                            Vector3 cp = ctrl.chestBone.InverseTransformPoint(wp);
                                            if (cp.z > 0.01f && wp.z < liveSternumZ) liveSternumZ = wp.z;
                                        }
                                    }
                                }
                                float gpuDentComp = gpz.verticalDentDepthMeters + 0.003f;
                                float targetTipZ = (liveSternumZ < 900f)
                                    ? (liveSternumZ - gpuDentComp)
                                    : (meanPos.z + avgInsertDir.z * (minProj + gpz.CalibratedCleavageDepthMeters + gpuDentComp));
                                float distAlongAxis = (targetTipZ - meanPos.z) / Mathf.Min(-0.1f, avgInsertDir.z);
                                plugTipW = meanPos + avgInsertDir * distAlongAxis;
                                plugBaseW = plugTipW - avgInsertDir * plugLen;
                            }
                            else if (recMode == HandContactMode.LateralArmSqueeze)
                            {
                                Vector3 nomBase = meanPos + avgInsertDir * (minProj + 0.008f);
                                float worstBotStZ = -999f, worstMidStZ = -999f, worstTopStZ = -999f, worstBackCleavFrontZ = 999f;
                                ResetClipStateAtZero();
                                for (int w = 0; w < 15; w++)
                                {
                                    EvaluateMotionPoseAt(((w + 1) * dt) % clipLen, false);
                                    rig.StepHandFit(dt);
                                    foreach (var sp in springBones) if (sp != null && sp.isActiveAndEnabled) sp.ManualUpdate(dt);
                                    ctrl.StepSoftBody(dt);
                                }
                                for (int f = 0; f < cycleFrames; f++)
                                {
                                    EvaluateMotionPoseAt(((15 + f + 1) * dt) % clipLen, false);
                                    rig.StepHandFit(dt);
                                    foreach (var sp in springBones) if (sp != null && sp.isActiveAndEnabled) sp.ManualUpdate(dt);
                                    ctrl.StepSoftBody(dt);
                                    if (bodySmr != null && (f % 4 == 0 || f == maxFwdZFrame || f == maxBackZFrame))
                                    {
                                        GPZOpenXRContactBridge.SampleSternumAndLowerCleavageZ(
                                            bodySmr, tmpBake, ctrl.chestBone, millBreastVertIdxs,
                                            nomBase.x, nomBase.y, plugLen,
                                            out float bSt, out float mSt, out float tSt, out float lcFront);
                                        if (bSt < 900f && bSt > worstBotStZ) worstBotStZ = bSt;
                                        if (mSt < 900f && mSt > worstMidStZ) worstMidStZ = mSt;
                                        if (tSt < 900f && tSt > worstTopStZ) worstTopStZ = tSt;
                                        if (lcFront > -900f && lcFront < worstBackCleavFrontZ) worstBackCleavFrontZ = lcFront;
                                    }
                                }
                                bool isShallow = ctrl.rigTuning.breastsCowWeight < 50f;
                                GPZOpenXRContactBridge.ComputeForwardTiltedNormalPlug(
                                    nomBase.x, nomBase.y, nomBase.z,
                                    plugLen, plugRad,
                                    worstBotStZ, worstMidStZ, worstTopStZ, worstBackCleavFrontZ,
                                    out plugBaseW, out plugTipW, out plugAxisW, 0.012f, isShallow);
                            }
                            else if (useNormalBellyTilt)
                            {
                                // Normal upward plug tilted by normalPlugTiltFromBellyDeg from partner's upright belly (+Y) toward Milltina (-Z):
                                // Keep the safe partner Z proximity from refPartnerTargetBaseW (when ref is active), and project backward
                                // along plugAxisW from Milltina's live mid-cleavage center so the 13.5cm shaft passes dead-center
                                // between her breasts while emerging cleanly from partner CrotchPlus3 with ZERO collision!
                                float tiltRad = normalPlugTiltFromBellyDeg * Mathf.Deg2Rad;
                                plugAxisW = new Vector3(0f, Mathf.Cos(tiltRad), -Mathf.Sin(tiltRad)).normalized;
                                if (useRefPlugPartner && Mathf.Abs(plugAxisW.z) > 0.10f)
                                {
                                    // Measure true 3D center of Milltina's breast cleavage volume = midpoint of
                                    // Normal (bottom-back entry) and Vertical (mid-front) sockets across the cycle!
                                    Vector3 sumMid = Vector3.zero;
                                    ResetClipStateAtZero();
                                    for (int f = 0; f < 24; f++)
                                    {
                                        EvaluateMotionPoseAt((clipLen * f) / 24.0, false);
                                        rig.StepHandFit(dt);
                                        foreach (var sp in springBones) if (sp != null && sp.isActiveAndEnabled) sp.ManualUpdate(dt);
                                        ctrl.StepSoftBody(dt);
                                        gpz.GetLiveCleavageSocketWorld(CleavageSocketMode.Normal, out Vector3 nP, out _);
                                        gpz.GetLiveCleavageSocketWorld(CleavageSocketMode.Vertical, out Vector3 vP, out _);
                                        sumMid += 0.5f * (nP + vP);
                                    }
                                    Vector3 midCleav = sumMid / 24f + Vector3.up * 0.012f;
                                    float zBase = refPartnerTargetBaseW.z;
                                    float tToCleav = Mathf.Clamp((midCleav.z - zBase) / plugAxisW.z, 0.045f, plugLen - 0.030f);
                                    float yBase = midCleav.y - tToCleav * plugAxisW.y;
                                    plugBaseW = new Vector3(midCleav.x, yBase, zBase);
                                    plugTipW = plugBaseW + plugAxisW * plugLen;
                                    partnerNeedsAutoScale = true;
                                }
                                else
                                {
                                    float minTiltProj = 999f;
                                    for (int f = 0; f < cycleFrames; f++)
                                    {
                                        float tp = Vector3.Dot(sampledPos[f] - meanPos, plugAxisW);
                                        if (tp < minTiltProj) minTiltProj = tp;
                                    }
                                    plugBaseW = meanPos + plugAxisW * (minTiltProj - 0.015f);
                                    plugTipW = plugBaseW + plugAxisW * plugLen;
                                }
                            }
                            else
                            {
                                plugBaseW = meanPos + avgInsertDir * (minProj + 0.008f);
                                plugTipW = plugBaseW + avgInsertDir * plugLen;
                            }

                            if (Mathf.Abs(plugYOffsetM) > 1e-6f)
                            {
                                plugBaseW.y += plugYOffsetM;
                                plugTipW.y += plugYOffsetM;
                            }
                            if (Mathf.Abs(plugZOffsetM) > 1e-6f)
                            {
                                plugBaseW.z += plugZOffsetM;
                                plugTipW.z += plugZOffsetM;
                            }
                        }

                        Vector3 safeUp = Mathf.Abs(Vector3.Dot(plugAxisW, Vector3.up)) > 0.96f ? Vector3.back : Vector3.up;
                        plugRoot.transform.position = plugBaseW;
                        plugRoot.transform.rotation = Quaternion.LookRotation(plugAxisW, safeUp);

                        // Pass 2: Settle Milltina at exact initial pose (t = 0.0) with active GPZ_Real plug dent
                        ResetClipStateAtZero();
                        for (int w = 0; w < 24; w++)
                        {
                            EvaluateMotionPoseAt(0.0, false);
                            rig.StepHandFit(dt);
                            foreach (var sp in springBones) if (sp != null && sp.isActiveAndEnabled) sp.ManualUpdate(dt);
                            ctrl.StepSoftBody(dt);
                            gpz.ApplyGPZContactsToRenderer();
                        }

                        float millKneeDeg = (mLULT != null && mLLLT != null && mLFootT != null)
                            ? Vector3.Angle(mLULT.position - mLLLT.position, mLFootT.position - mLLLT.position)
                            : 0f;
                        float millTorsoLeanDeg = (mHipsT != null && mChestT != null)
                            ? Mathf.Atan2(mChestT.position.z - mHipsT.position.z, Mathf.Max(1e-4f, mChestT.position.y - mHipsT.position.y)) * Mathf.Rad2Deg
                            : 0f;

                        gpz.GetLiveCleavageSocketWorld(mode, out Vector3 sPos0, out _);
                        float sProj = Vector3.Dot(sPos0 - plugBaseW, plugAxisW);
                        float plugLatMm = Vector3.Distance(sPos0, plugBaseW + plugAxisW * sProj) * 1000f;
                        float plugDepthMm = Vector3.Dot(plugTipW - sPos0, plugAxisW) * 1000f;
                        bool dentActive = gpz.LastDentActive;

                        if (useNormalBellyTilt)
                        {
                            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                "KNEEL_NORMAL_PLUG[{0} {1}]: TiltFromBelly={2:F1}deg Base=({3:F4},{4:F4},{5:F4}) Tip=({6:F4},{7:F4},{8:F4}) | LiveNormalSocket0=({9:F4},{10:F4},{11:F4}) Lat={12:F1}mm Depth={13:+0.0;-0.0}mm Dent={14}",
                                entry.idLabel, clip.name, normalPlugTiltFromBellyDeg,
                                plugBaseW.x, plugBaseW.y, plugBaseW.z,
                                plugTipW.x, plugTipW.y, plugTipW.z,
                                sPos0.x, sPos0.y, sPos0.z, plugLatMm, plugDepthMm, dentActive));
                        }

                        // Solve & place upright partner so CrotchApex + 3.0cm coincides with plugBaseW + horizontal Z shift (e.g. -2cm closer to Milltina)
                        Vector3 partnerTargetBaseW = (useRefPlugPartner && !useNormalBellyTilt)
                            ? refPartnerTargetBaseW
                            : (useNormalBellyTilt ? plugBaseW : (plugBaseW + new Vector3(0f, 0f, partnerZOffsetM)));
                        var activeSolverCfg = solverCfg;
                        if (useRefPlugPartner && !partnerNeedsAutoScale)
                        {
                            activeSolverCfg.AutoScaleToGround = false;
                            activeSolverCfg.AutoLegSpreadToGround = false;
                            activeSolverCfg.PartnerScale = (useNormalBellyTilt && hasSolvedNormalRef) ? normalRefPartnerScale : refPartnerScale;
                            activeSolverCfg.LegSpreadDeg = (useNormalBellyTilt && hasSolvedNormalRef) ? normalRefPartnerLegSpreadDeg : refPartnerLegSpreadDeg;
                        }
                        var pDiag = solver.SolveAndPlace(partnerTargetBaseW, plugAxisW, activeSolverCfg);
                        if (useRefPlugPartner && useNormalBellyTilt && !hasSolvedNormalRef)
                        {
                            hasSolvedNormalRef = true;
                            normalRefPlugBaseW = plugBaseW;
                            normalRefPlugTipW = plugTipW;
                            normalRefPlugAxisW = plugAxisW;
                            normalRefPartnerScale = pDiag.AppliedScale;
                            normalRefPartnerLegSpreadDeg = pDiag.AppliedLegSpreadDeg;
                        }
                        if (isRefSourcePass)
                        {
                            hasRefPlugPartner = true;
                            refPlugBaseW = plugBaseW;
                            refPlugTipW = plugTipW;
                            refPlugAxisW = plugAxisW;
                            refSocketMode = mode;
                            refPartnerScale = pDiag.AppliedScale;
                            refPartnerLegSpreadDeg = pDiag.AppliedLegSpreadDeg;
                            refPartnerTargetBaseW = partnerTargetBaseW;
                            refMillHipsZ0 = mHipsT != null ? mHipsT.position.z : 0f;
                            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                "KNEEL_REF_LOCK[{0} {1}]: Socket={2} Scale={3:F4} Spread={14:F1}deg PlugBase=({4:F4},{5:F4},{6:F4}) Axis=({7:F3},{8:F3},{9:F3}) PartnerTarget=({10:F4},{11:F4},{12:F4}) RefHipsZ0={13:F4}",
                                entry.idLabel, clip.name, refSocketMode, refPartnerScale,
                                refPlugBaseW.x, refPlugBaseW.y, refPlugBaseW.z,
                                refPlugAxisW.x, refPlugAxisW.y, refPlugAxisW.z,
                                refPartnerTargetBaseW.x, refPartnerTargetBaseW.y, refPartnerTargetBaseW.z, refMillHipsZ0, refPartnerLegSpreadDeg));
                            if (isRefOnlyPass) continue;
                        }
                        if (isRefOnlyPass) continue;

                        // Trim TestFloor +Z edge slightly in front of partner's feet when FootMinY < 0 so full upright legs remain visible
                        if (hasSavedFloor && floorGo != null)
                        {
                            if (trimFloor && pDiag.FootMinY < -0.005f)
                            {
                                float zFrontEdge = Mathf.Clamp(pDiag.FootFrontMinZ - 0.025f, -0.15f, 1.50f);
                                float zBackEdge = -2.50f;
                                float depthZ = Mathf.Max(0.50f, zFrontEdge - zBackEdge);
                                floorGo.transform.position = new Vector3(savedFloorPos.x, savedFloorPos.y, 0.5f * (zBackEdge + zFrontEdge));
                                floorGo.transform.localScale = new Vector3(savedFloorScale.x, savedFloorScale.y, depthZ / 10f);
                            }
                            else
                            {
                                floorGo.transform.position = savedFloorPos;
                                floorGo.transform.localScale = savedFloorScale;
                            }
                        }

                        // Build spatial hash of closed partner mesh for part-by-part signed clearance diagnostics
                        var pClosedPos = new List<Vector3>(8192);
                        var pClosedNrm = new List<Vector3>(8192);
                        var pGrid = new Dictionary<long, List<int>>(2048);
                        const float invCell = 1f / 0.035f;
                        long PackCell(int cx, int cy, int cz) => ((long)(cx + 2048) << 24) | ((long)(cy + 2048) << 12) | (long)(cz + 2048);

                        foreach (var ps in partnerSmrs)
                        {
                            if (ps == null || !ps.enabled || ps.sharedMesh == null) continue;
                            ps.BakeMesh(tmpBake, true);
                            tmpBake.RecalculateNormals();
                            var vv = tmpBake.vertices;
                            var nn = tmpBake.normals;
                            var l2w = ps.transform.localToWorldMatrix;
                            for (int vi = 0; vi < vv.Length; vi += 2)
                            {
                                int pi = pClosedPos.Count;
                                Vector3 pw = l2w.MultiplyPoint3x4(vv[vi]);
                                Vector3 nw = vi < nn.Length ? l2w.MultiplyVector(nn[vi]) : Vector3.up;
                                pClosedPos.Add(pw);
                                pClosedNrm.Add(nw.sqrMagnitude > 1e-8f ? nw.normalized : Vector3.up);
                                long key = PackCell(Mathf.FloorToInt(pw.x * invCell), Mathf.FloorToInt(pw.y * invCell), Mathf.FloorToInt(pw.z * invCell));
                                if (!pGrid.TryGetValue(key, out var bkt))
                                {
                                    bkt = new List<int>(8);
                                    pGrid[key] = bkt;
                                }
                                bkt.Add(pi);
                            }
                        }

                        // C-infinity smooth Gaussian-weighted 3D signed clearance against closed partner mesh
                        // (meters: positive outside, negative penetrating) -> zero nearest-vertex jumps or sign discontinuities!
                        float EvalPartnerSignedClearanceM(Vector3 av)
                        {
                            if (pClosedPos.Count == 0) return 0.999f;
                            int cx0 = Mathf.FloorToInt(av.x * invCell);
                            int cy0 = Mathf.FloorToInt(av.y * invCell);
                            int cz0 = Mathf.FloorToInt(av.z * invCell);
                            const float invTwoSigSq = 1f / (2f * 0.012f * 0.012f);
                            const float maxRangeSq = 0.055f * 0.055f;
                            float wSum = 0f;
                            float sdSum = 0f;
                            float bestSq = float.MaxValue;
                            for (int dx = -2; dx <= 2; dx++)
                            for (int dy = -2; dy <= 2; dy++)
                            for (int dz = -2; dz <= 2; dz++)
                            {
                                if (!pGrid.TryGetValue(PackCell(cx0 + dx, cy0 + dy, cz0 + dz), out var bucket)) continue;
                                for (int bi = 0; bi < bucket.Count; bi++)
                                {
                                    int pi = bucket[bi];
                                    Vector3 diff = av - pClosedPos[pi];
                                    float dSq = diff.sqrMagnitude;
                                    if (dSq < bestSq) bestSq = dSq;
                                    if (dSq > maxRangeSq) continue;
                                    float w = Mathf.Exp(-dSq * invTwoSigSq);
                                    if (w < 1e-6f) continue;
                                    float sd = Vector3.Dot(diff, pClosedNrm[pi]);
                                    wSum += w;
                                    sdSum += w * sd;
                                }
                            }
                            if (bestSq > 1e5f) return 0.50f;
                            float dMin = Mathf.Sqrt(bestSq);
                            if (wSum < 1e-5f) return dMin;
                            float smoothSd = sdSum / wSum;
                            // Blend smoothly to Euclidean distance when far (> 30mm) outside partner
                            float farT = Mathf.Clamp01((dMin - 0.025f) / 0.025f);
                            return Mathf.Lerp(smoothSd, dMin, farT);
                        }

                        // Shared CPU mirror of GPU GPZ_Squish vertical front-wall pushback (-Z + radial spread bulge)
                        void ApplyCpuMirrorFrontSquish(Vector3[] bodyVerts, Vector3 breastMidW, float wallPlaneZ, List<Vector3> outPts, ref float maxPushMm)
                        {
                            const float sqFall = 0.008f;
                            const float sqLimit = 0.068f;
                            const float sqSize = 0.24f;
                            outPts.Clear();
                            for (int k = 0; k < millBreastVertIdxs.Count; k += 2)
                            {
                                Vector3 bv = bodyVerts[millBreastVertIdxs[k]];
                                float over = bv.z - wallPlaneZ;
                                float s = 0.5f * (over + Mathf.Sqrt(over * over + sqFall * sqFall));
                                float push = Mathf.Min(s, sqLimit);
                                if (push > 1e-6f)
                                {
                                    if (push * 1000f > maxPushMm) maxPushMm = push * 1000f;
                                    bv.z -= push;
                                    Vector2 lat = new Vector2(bv.x - breastMidW.x, bv.y - breastMidW.y);
                                    float r = lat.magnitude;
                                    if (r > 1e-5f)
                                    {
                                        float bulge = push * frontWallSpreadBulge * Mathf.Clamp01(r / (sqSize * 0.3f));
                                        bv.x += (lat.x / r) * bulge;
                                        bv.y += (lat.y / r) * bulge;
                                    }
                                }
                                outPts.Add(bv);
                            }
                        }

                        // Optional upright-partner front-wall breast squish + exact 3D hand stop (e.g. PlusXL close contact):
                        //   1) Closed-loop calibrate activeFrontWallPlaneZ against the ACTUAL partner skin mesh across the clip's
                        //      closest forward breast pose so breasts press flush (~frontWallMarginMm, ZERO air gap, ZERO penetration)
                        //   2) Activate exact 3D partner-mesh hand stop (SetExternalHandObstacleStop) so hands stop cleanly right
                        //      before touching the partner's curved 3D body while torso advances & squishes breasts!
                        float activeFrontWallPlaneZ = 999f;
                        float measuredPartnerFrontWallZ = 999f;
                        Vector4[] activeBodyCapA = null;
                        Vector4[] activeBodyCapB = null;
                        int activeBodyCapCount = 0;
                        const float bodyCapSoftM = 0.006f;
                        const float bodyCapSmoothK = 0.026f;
                        const float bodyCapMaxSpreadM = 0.012f;
                        const float bodyCapSpreadGain = 0.28f;
                        bool activeLateralObstacleGuard = enableLateralPartnerGuard && recMode == HandContactMode.LateralArmSqueeze && pClosedPos.Count > 0;
                        if (enableFrontWallBreastSquish && pClosedPos.Count > 0 && bodySmr != null && millBreastVertIdxs.Count > 0)
                        {
                            if (useBodyContourSquish)
                            {
                                // Fit 8 anatomical smooth-min 3D capsules (pelvis, left/right abdomen, upper torso, left/right spread thighs)
                                // directly to the partner's LIVE bones & closed front skin mesh so PlusXL breasts conform organically
                                // along the partner's curved 3D body with ZERO invisible flat wall & ZERO mesh folding!
                                var pAnim = partnerGo != null ? partnerGo.GetComponentInChildren<Animator>(true) : null;
                                Transform pHips = pAnim != null ? pAnim.GetBoneTransform(HumanBodyBones.Hips) : null;
                                Transform pChest = pAnim != null ? (pAnim.GetBoneTransform(HumanBodyBones.Chest) ?? pAnim.GetBoneTransform(HumanBodyBones.Spine)) : null;
                                Transform pLUL = pAnim != null ? pAnim.GetBoneTransform(HumanBodyBones.LeftUpperLeg) : null;
                                Transform pLLL = pAnim != null ? pAnim.GetBoneTransform(HumanBodyBones.LeftLowerLeg) : null;
                                Transform pRUL = pAnim != null ? pAnim.GetBoneTransform(HumanBodyBones.RightUpperLeg) : null;
                                Transform pRLL = pAnim != null ? pAnim.GetBoneTransform(HumanBodyBones.RightLowerLeg) : null;
                                if (pHips != null && pChest != null && pLUL != null && pLLL != null && pRUL != null && pRLL != null)
                                {
                                    float cx = pHips.position.x, cz = pHips.position.z, hy = pHips.position.y, cy = pChest.position.y;
                                    float cLowY = pDiag.CrotchApexWorld.y + 0.005f;
                                    float abTopY = Mathf.Min(cy + 0.02f, 0.72f);
                                    float abMidZ = 0.5f * (pHips.position.z + pChest.position.z);
                                    activeBodyCapA = new Vector4[8];
                                    activeBodyCapB = new Vector4[8];
                                    activeBodyCapCount = 8;
                                    // 0: Center Pelvis/LowerBelly, 1-2: L/R Pelvis/Hips, 3: Center MidBelly, 4-5: L/R Waist, 6-7: L/R Spread Thighs (bone-centered)
                                    Vector3[] segA = new Vector3[8] {
                                        new Vector3(cx, cLowY, cz + 0.008f),
                                        new Vector3(cx - 0.062f, cLowY + 0.010f, cz + 0.014f),
                                        new Vector3(cx + 0.062f, cLowY + 0.010f, cz + 0.014f),
                                        new Vector3(cx, hy + 0.06f, abMidZ + 0.008f),
                                        new Vector3(cx - 0.068f, hy + 0.06f, abMidZ + 0.014f),
                                        new Vector3(cx + 0.068f, hy + 0.06f, abMidZ + 0.014f),
                                        pLUL.position + new Vector3(0f, 0f, 0.010f),
                                        pRUL.position + new Vector3(0f, 0f, 0.010f)
                                    };
                                    Vector3[] segB = new Vector3[8] {
                                        new Vector3(cx, hy + 0.06f, cz + 0.008f),
                                        new Vector3(cx - 0.066f, hy + 0.06f, cz + 0.014f),
                                        new Vector3(cx + 0.066f, hy + 0.06f, cz + 0.014f),
                                        new Vector3(cx, abTopY, abMidZ + 0.008f),
                                        new Vector3(cx - 0.072f, abTopY, abMidZ + 0.014f),
                                        new Vector3(cx + 0.072f, abTopY, abMidZ + 0.014f),
                                        Vector3.Lerp(pLUL.position, pLLL.position, 0.68f) + new Vector3(0f, 0f, 0.010f),
                                        Vector3.Lerp(pRUL.position, pRLL.position, 0.68f) + new Vector3(0f, 0f, 0.010f)
                                    };
                                    float[] capR = new float[8] { 0.036f, 0.036f, 0.036f, 0.036f, 0.036f, 0.036f, 0.036f, 0.036f };
                                    for (int i = 0; i < 8; i++)
                                    {
                                        activeBodyCapA[i] = new Vector4(segA[i].x, segA[i].y, segA[i].z, 0f);
                                        activeBodyCapB[i] = new Vector4(segB[i].x, segB[i].y, segB[i].z, capR[i]);
                                    }

                                    // Collect strictly FRONT-hemisphere partner torso/pelvis/thigh vertices in the kneeling breast contact band
                                    var frontVerts = new List<Vector3>(2048);
                                    for (int k = 0; k < pClosedPos.Count; k++)
                                    {
                                        Vector3 q = pClosedPos[k];
                                        if (q.y < 0.28f || q.y > 0.72f) continue;
                                        if (q.z > cz + 0.005f) continue;
                                        if (pClosedNrm[k].z > 0.15f) continue;
                                        float minSegD = float.MaxValue;
                                        for (int ci = 0; ci < 8; ci++)
                                        {
                                            Vector3 pa = q - segA[ci], ba = segB[ci] - segA[ci];
                                            float h = Mathf.Clamp01(Vector3.Dot(pa, ba) / Mathf.Max(Vector3.Dot(ba, ba), 1e-6f));
                                            float sd = (pa - ba * h).magnitude;
                                            if (sd < minSegD) minSegD = sd;
                                        }
                                        if (minSegD <= 0.115f) frontVerts.Add(q);
                                    }

                                    // Grow radii monotonically from inside outward (left-right symmetric) so 0-isosurface hugs real partner skin + frontWallMarginM
                                    float fitMaxExceed = 0f;
                                    for (int it = 0; it < 16; it++)
                                    {
                                        float[] maxEx = new float[8];
                                        fitMaxExceed = 0f;
                                        for (int k = 0; k < frontVerts.Count; k++)
                                        {
                                            Vector3 q = frontVerts[k];
                                            float dSdf = GPZOpenXRContactBridge.EvaluateBodyCapSDF(q, activeBodyCapA, activeBodyCapB, 8, bodyCapSmoothK);
                                            float ex = dSdf + frontWallMarginM;
                                            if (ex <= 0f) continue;
                                            if (ex > fitMaxExceed) fitMaxExceed = ex;
                                            int bestIdx = 0;
                                            float bestDi = float.MaxValue;
                                            for (int ci = 0; ci < 8; ci++)
                                            {
                                                Vector3 pa = q - segA[ci], ba = segB[ci] - segA[ci];
                                                float h = Mathf.Clamp01(Vector3.Dot(pa, ba) / Mathf.Max(Vector3.Dot(ba, ba), 1e-6f));
                                                float di = (pa - ba * h).magnitude - capR[ci];
                                                if (di < bestDi) { bestDi = di; bestIdx = ci; }
                                            }
                                            if (ex > maxEx[bestIdx]) maxEx[bestIdx] = ex;
                                        }
                                        for (int ci = 0; ci < 8; ci++)
                                        {
                                            if (maxEx[ci] > 0f)
                                                capR[ci] = Mathf.Clamp(capR[ci] + maxEx[ci] * 0.65f, 0.036f, 0.128f);
                                        }
                                        // Enforce exact bilateral anatomical symmetry on L/R capsule pairs
                                        float rHip = Mathf.Max(capR[1], capR[2]); capR[1] = capR[2] = rHip;
                                        float rWaist = Mathf.Max(capR[4], capR[5]); capR[4] = capR[5] = rWaist;
                                        float rThigh = Mathf.Max(capR[6], capR[7]); capR[6] = capR[7] = rThigh;
                                        for (int ci = 0; ci < 8; ci++) activeBodyCapB[ci].w = capR[ci];
                                    }

                                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                        "KNEEL_BODY_CAPSULES[{0}]: Count=8 Margin={1:F1}mm FrontVerts={2} FitMaxExceed={3:F2}mm RadiiMm=[{4:F0},{5:F0},{6:F0},{7:F0},{8:F0},{9:F0},{10:F0},{11:F0}]",
                                        entry.idLabel, frontWallMarginM * 1000f, frontVerts.Count, fitMaxExceed * 1000f,
                                        capR[0] * 1000f, capR[1] * 1000f, capR[2] * 1000f, capR[3] * 1000f,
                                        capR[4] * 1000f, capR[5] * 1000f, capR[6] * 1000f, capR[7] * 1000f));
                                }

                                ResetClipStateAtZero();
                                if (activeBodyCapCount > 0)
                                {
                                    gpz.SetExternalBodyContourCapsules(activeBodyCapA, activeBodyCapB, activeBodyCapCount, bodyCapSoftM, bodyCapSmoothK, bodyCapMaxSpreadM, bodyCapSpreadGain, 0.65f, 0.032f);
                                    rig.SetExternalHandObstacleStop(true, EvalPartnerSignedClearanceM, handStopMarginM, 0.16f);
                                }
                                for (int w = 0; w < 12; w++)
                                {
                                    EvaluateMotionPoseAt(0.0, false);
                                    rig.StepHandFit(dt);
                                    foreach (var sp in springBones) if (sp != null && sp.isActiveAndEnabled) sp.ManualUpdate(dt);
                                    ctrl.StepSoftBody(dt);
                                    gpz.ApplyGPZContactsToRenderer();
                                }
                            }
                            else
                            {
                            // Legacy flat-wall calibration path (-useBodyContourSquish false)
                            const int calCount = 24;
                            var calVerts = new List<Vector3[]>(calCount);
                            var calMids = new List<Vector3>(calCount);

                            ResetClipStateAtZero();
                            rig.SetExternalHandObstacleStop(true, EvalPartnerSignedClearanceM, handStopMarginM, 0.16f);
                            for (int w = 0; w < 24; w++)
                            {
                                EvaluateMotionPoseAt((clipLen * w) / 24.0, false);
                                rig.StepHandFit(dt);
                                foreach (var sp in springBones) if (sp != null && sp.isActiveAndEnabled) sp.ManualUpdate(dt);
                                ctrl.StepSoftBody(dt);
                            }
                            for (int si = 0; si < calCount; si++)
                            {
                                EvaluateMotionPoseAt((clipLen * si) / calCount, false);
                                rig.StepHandFit(dt);
                                foreach (var sp in springBones) if (sp != null && sp.isActiveAndEnabled) sp.ManualUpdate(dt);
                                ctrl.StepSoftBody(dt);
                                var sv = BakeMilltinaWorldVerts(bodySmr, tmpBake);
                                calVerts.Add((Vector3[])sv.Clone());
                                calMids.Add((ctrl.breastLeft != null && ctrl.breastRight != null)
                                    ? 0.5f * (ctrl.breastLeft.position + ctrl.breastRight.position)
                                    : sPos0);
                            }

                            if (calVerts.Count > 0)
                            {
                                // Binary search deepest wallPlaneZ where GPU-squished breasts maintain >= frontWallMarginMm & P=0 on ALL frames
                                float loZ = pDiag.CrotchPlus3World.z - 0.030f;
                                float hiZ = pDiag.CrotchPlus3World.z + 0.035f;
                                float targetClearMm = frontWallMarginM * 1000f;
                                var testPts = new List<Vector3>(1024);
                                for (int bi = 0; bi < 12; bi++)
                                {
                                    float midZ = 0.5f * (loZ + hiZ);
                                    float worstMm = 999f;
                                    int worstPen = 0;
                                    for (int ci = 0; ci < calVerts.Count; ci++)
                                    {
                                        float dummyPush = 0f;
                                        ApplyCpuMirrorFrontSquish(calVerts[ci], calMids[ci], midZ, testPts, ref dummyPush);
                                        EvalSignedClearance(testPts, 1, pClosedPos, pClosedNrm, pGrid, out float cMm, out int cPen);
                                        if (cMm < worstMm) worstMm = cMm;
                                        if (cPen > worstPen) worstPen = cPen;
                                        if (worstPen > 0 || worstMm < targetClearMm) break;
                                    }
                                    if (worstPen == 0 && worstMm >= targetClearMm) loZ = midZ;
                                    else hiZ = midZ;
                                }
                                activeFrontWallPlaneZ = loZ;
                                measuredPartnerFrontWallZ = loZ + frontWallMarginM;
                            }

                            // Restore settled frame-0 pose with front-wall squish & exact 3D hand stop active
                            ResetClipStateAtZero();
                            if (activeFrontWallPlaneZ < 900f)
                            {
                                gpz.SetExternalFrontWallSquishPlane(true, activeFrontWallPlaneZ, 1.0f, 0.068f, 0.008f, frontWallSpreadBulge, 0.24f);
                                rig.SetExternalHandObstacleStop(true, EvalPartnerSignedClearanceM, handStopMarginM, 0.16f);
                            }
                            for (int w = 0; w < 12; w++)
                            {
                                EvaluateMotionPoseAt(0.0, false);
                                rig.StepHandFit(dt);
                                foreach (var sp in springBones) if (sp != null && sp.isActiveAndEnabled) sp.ManualUpdate(dt);
                                ctrl.StepSoftBody(dt);
                                gpz.ApplyGPZContactsToRenderer();
                            }
                            }
                        }
                        else if (activeLateralObstacleGuard)
                        {
                            ResetClipStateAtZero();
                            rig.SetExternalHandObstacleStop(true, EvalPartnerSignedClearanceM, handStopMarginM, 0.16f);
                            for (int w = 0; w < 12; w++)
                            {
                                EvaluateMotionPoseAt(0.0, false);
                                rig.StepHandFit(dt);
                                foreach (var sp in springBones) if (sp != null && sp.isActiveAndEnabled) sp.ManualUpdate(dt);
                                ctrl.StepSoftBody(dt);
                                gpz.ApplyGPZContactsToRenderer();
                            }
                        }

                        float breastClearMm = 999f, armClearMm = 999f, torsoClearMm = 999f, legClearMm = 999f, headClearMm = 999f;
                        int breastPen = 0, armPen = 0, torsoPen = 0, legPen = 0, headPen = 0;
                        float millMinY = 999f;

                        if (bodySmr != null)
                        {
                            var mVerts = BakeMilltinaWorldVerts(bodySmr, tmpBake);
                            for (int i = 0; i < mVerts.Length; i += 4)
                                if (mVerts[i].y < millMinY) millMinY = mVerts[i].y;

                            var qPts = new List<Vector3>(2048);
                            void GatherAndEval(List<int> idxs, int stride, out float minMm, out int pen)
                            {
                                qPts.Clear();
                                for (int k = 0; k < idxs.Count; k += stride) qPts.Add(mVerts[idxs[k]]);
                                EvalSignedClearance(qPts, 1, pClosedPos, pClosedNrm, pGrid, out minMm, out pen);
                            }

                            GatherAndEval(millBreastVertIdxs, 2, out breastClearMm, out breastPen);
                            GatherAndEval(millArmVertIdxs, 2, out armClearMm, out armPen);
                            GatherAndEval(millTorsoVertIdxs, 2, out torsoClearMm, out torsoPen);
                            GatherAndEval(millLegVertIdxs, 2, out legClearMm, out legPen);
                            GatherAndEval(millHeadVertIdxs, 2, out headClearMm, out headPen);
                        }

                        if (millHeadSmrs.Count > 0)
                        {
                            var hPts = new List<Vector3>(2048);
                            foreach (var hs in millHeadSmrs)
                            {
                                var hv = BakeMilltinaWorldVerts(hs, tmpBake);
                                for (int k = 0; k < hv.Length; k += 6) hPts.Add(hv[k]);
                            }
                            EvalSignedClearance(hPts, 1, pClosedPos, pClosedNrm, pGrid, out float hSmrMm, out int hSmrPen);
                            if (hSmrMm < headClearMm) headClearMm = hSmrMm;
                            headPen += hSmrPen;
                        }
                        if (millMinY > 900f) millMinY = 0f;

                        // Precompute static frame-0 framing shared by PNG & MP4 so camera never jitters during video playback
                        Vector3 cachedFullCenter = new Vector3(0f, 0.45f, 0.08f);
                        float cachedSideDist = 2.60f;
                        float cachedThreeQDist = 2.70f;
                        Vector3 cachedCloseCenter = plugBaseW;
                        if (!diagnoseOnly && cam != null)
                        {
                            Vector3 uMin = pDiag.BoundsMin;
                            Vector3 uMax = pDiag.BoundsMax;
                            foreach (var ms in millSmrs)
                            {
                                if (ms == null || !ms.enabled || ms.sharedMesh == null) continue;
                                var mv = BakeMilltinaWorldVerts(ms, tmpBake);
                                for (int vi = 0; vi < mv.Length; vi += 8)
                                {
                                    uMin = Vector3.Min(uMin, mv[vi]);
                                    uMax = Vector3.Max(uMax, mv[vi]);
                                }
                            }
                            cachedFullCenter = 0.5f * (uMin + uMax);
                            Vector3 dynSize = uMax - uMin;
                            float tanHalf = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
                            cachedSideDist = Mathf.Clamp((Mathf.Max(dynSize.y, dynSize.z) * 0.56f) / tanHalf + dynSize.x * 0.50f, 2.40f, 4.60f);
                            cachedThreeQDist = Mathf.Clamp((Mathf.Max(dynSize.y * 0.58f, Mathf.Sqrt(dynSize.x * dynSize.x + dynSize.z * dynSize.z) * 0.52f)) / tanHalf + 0.45f, 2.50f, 4.70f);
                            Vector3 breastMidW = (ctrl.breastLeft != null && ctrl.breastRight != null)
                                ? 0.5f * (ctrl.breastLeft.position + ctrl.breastRight.position)
                                : sPos0;
                            cachedCloseCenter = Vector3.Lerp(plugBaseW, breastMidW, 0.45f);
                        }

                        // Pass 3A: Render 2x2 4-angle preview PNG when -diagnoseOnly is false and -recordVideo is false
                        string outPngNorm = "";
                        long pngBytes = 0;
                        float meanLuma = 0f;
                        string outMp4Norm = "";
                        long mp4Bytes = 0;

                        string sockTag = mode == CleavageSocketMode.Vertical ? "VERT" : "NORM";
                        string upTag = uprightKneelMilltina ? " K90" : "";
                        string pyTag = Mathf.Abs(plugYOffsetM) > 1e-5f ? $" PY={plugYOffsetM * 100f:+0.0;-0.0}CM" : "";
                        string pzTag = Mathf.Abs(partnerZOffsetM) > 1e-5f ? $" DZ={partnerZOffsetM * 100f:+0.0;-0.0}CM" : "";
                        string suf = string.IsNullOrWhiteSpace(fileSuffix) ? "" : ("_" + fileSuffix.Trim().TrimStart('_'));

                        if (!diagnoseOnly && !recordVideo && cam != null)
                        {
                            LipsyncPipelineTool.FillRect(combined, 0, 0, combined.width, combined.height, new Color32(22, 25, 32, 255));
                            RenderPanelAt(0, 0, cachedFullCenter, 90f, 6f, cachedSideDist, "SIDE FULL");
                            RenderPanelAt(1, 0, cachedFullCenter, 62f, 15f, cachedThreeQDist, "3/4 FULL");
                            RenderPanelAt(0, 1, cachedCloseCenter, 88f, 5f, 0.78f, "CLOSE-UP SIDE");
                            RenderPanelAt(1, 1, cachedCloseCenter, 54f, 16f, 0.86f, "CLOSE-UP 3/4");

                            string headerText = $"[{entry.idLabel}] {clip.name} | {variantTag.ToUpperInvariant()} | {sockTag}{upTag}{pyTag}{pzTag} | S={pDiag.AppliedScale:F3} FOOTY={pDiag.FootMinY * 100f:+0.0;-0.0}CM";
                            LipsyncPipelineTool.DrawPixelTextTopDown(combined, 10, 11, 2, headerText, new Color32(255, 240, 160, 255));
                            combined.Apply(false);

                            var pixels = combined.GetPixels32();
                            double lumaSum = 0.0;
                            for (int pi = 0; pi < pixels.Length; pi += 16)
                            {
                                var c = pixels[pi];
                                lumaSum += (0.299 * c.r + 0.587 * c.g + 0.114 * c.b);
                            }
                            meanLuma = (float)(lumaSum / Mathf.Max(1, (pixels.Length + 15) / 16));

                            string fileName = $"{entry.idLabel.Replace('-', '_')}_{clip.name}_{variantTag}_upright_init{suf}.png";
                            string pngPath = Path.Combine(outDirPath, fileName);
                            File.WriteAllBytes(pngPath, combined.EncodeToPNG());
                            outPngNorm = pngPath.Replace("\\", "/");
                            pngBytes = new FileInfo(pngPath).Length;
                        }

                        // Pass 3B: Full-cycle diagnostic scan (-diagVideoFrames N) and/or 2x2 H.264 preview MP4 recording (-recordVideo true)
                        if ((diagnoseOnly && diagVideoFrames > 0) || (!diagnoseOnly && recordVideo && cam != null))
                        {
                            bool doRenderMp4 = !diagnoseOnly && recordVideo;
                            int totalF = doRenderMp4 ? Mathf.Max(1, videoFrames) : Mathf.Max(1, diagVideoFrames);
                            int vFps = Mathf.Max(1, videoFps);
                            float vDt = 1f / vFps;
                            string tempFramesDir = doRenderMp4
                                ? Path.Combine(outDirPath, $"_tmp_kneel_frames_{entry.idLabel}_{Guid.NewGuid():N}")
                                : null;
                            if (doRenderMp4) Directory.CreateDirectory(tempFramesDir);

                            float vBreastMinMm = 999f, vBreastGpuMinMm = 999f, vArmMinMm = 999f, vHeadMinMm = 999f, vTorsoMinMm = 999f, vLegMinMm = 999f;
                            int vBreastMaxPen = 0, vBreastGpuMaxPen = 0, vArmMaxPen = 0, vHeadMaxPen = 0, vTorsoMaxPen = 0, vLegMaxPen = 0;
                            float vMaxFrontSquishMm = 0f, vMaxHandStopMm = 0f;
                            int vDentFrames = 0;
                            float vLatMaxMm = 0f, vDepthMinMm = 999f, vDepthMaxMm = -999f;
                            float vBreastZMin = 999f, vBreastZMax = -999f;
                            float vBreastYMin = 999f, vBreastYMax = -999f;
                            float vSocketYMin = 999f, vSocketYMax = -999f;
                            Transform vBLTipT = (ctrl.breastLeft != null && ctrl.breastLeft.childCount > 0) ? ctrl.breastLeft.GetChild(0) : ctrl.breastLeft;
                            Transform vBRTipT = (ctrl.breastRight != null && ctrl.breastRight.childCount > 0) ? ctrl.breastRight.GetChild(0) : ctrl.breastRight;
                            float vKneeSlideMaxMm = 0f, vFootSlideMaxMm = 0f, vMillMinY = 999f;
                            Vector3 refKneeL0 = mLLLT != null ? mLLLT.position : Vector3.zero;
                            Vector3 refFootL0 = mLFootT != null ? mLFootT.position : Vector3.zero;
                            Transform vLHandT = animator.GetBoneTransform(HumanBodyBones.LeftHand);
                            Transform vRHandT = animator.GetBoneTransform(HumanBodyBones.RightHand);
                            Transform vLElbowT = animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
                            Transform vRElbowT = animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
                            Vector3 prevWL1 = Vector3.zero, prevWL2 = Vector3.zero, prevWR1 = Vector3.zero, prevWR2 = Vector3.zero;
                            Vector3 prevEL1 = Vector3.zero, prevEL2 = Vector3.zero, prevER1 = Vector3.zero, prevER2 = Vector3.zero;
                            Quaternion prevRotL = Quaternion.identity, prevRotR = Quaternion.identity;
                            float vWristStepMaxMm = 0f, vWristJerkMaxMm = 0f, vElbowJerkMaxMm = 0f, vWristRotMaxDeg = 0f;

                            string mp4FileName = $"{entry.idLabel.Replace('-', '_')}_{clip.name}_{variantTag}{suf}.mp4";
                            string mp4Path = Path.Combine(outDirPath, mp4FileName);

                            try
                            {
                                // Periodic warm-up ending cleanly right before t = 0
                                int warmSteps = 24;
                                ResetClipStateAtZero();
                                if (activeBodyCapCount > 0)
                                {
                                    gpz.SetExternalBodyContourCapsules(activeBodyCapA, activeBodyCapB, activeBodyCapCount, bodyCapSoftM, bodyCapSmoothK, bodyCapMaxSpreadM, bodyCapSpreadGain, 0.65f, 0.032f);
                                    rig.SetExternalHandObstacleStop(true, EvalPartnerSignedClearanceM, handStopMarginM, 0.16f);
                                }
                                else if (activeFrontWallPlaneZ < 900f)
                                {
                                    gpz.SetExternalFrontWallSquishPlane(true, activeFrontWallPlaneZ, 1.0f, 0.068f, 0.008f, frontWallSpreadBulge, 0.24f);
                                    rig.SetExternalHandObstacleStop(true, EvalPartnerSignedClearanceM, handStopMarginM, 0.16f);
                                }
                                else if (activeLateralObstacleGuard)
                                {
                                    rig.SetExternalHandObstacleStop(true, EvalPartnerSignedClearanceM, handStopMarginM, 0.16f);
                                }
                                for (int w = 0; w < warmSteps; w++)
                                {
                                    double tWarm = (clipLen * w) / warmSteps;
                                    EvaluateMotionPoseAt(tWarm, false);
                                    rig.StepHandFit(vDt);
                                    foreach (var sp in springBones) if (sp != null && sp.isActiveAndEnabled) sp.ManualUpdate(vDt);
                                    ctrl.StepSoftBody(vDt);
                                    gpz.ApplyGPZContactsToRenderer();
                                }

                                double lumaAccum = 0.0;
                                int lumaSamples = 0;
                                var qPtsV = new List<Vector3>(2048);

                                for (int f = 0; f < totalF; f++)
                                {
                                    double tSec = (doRenderMp4 || totalF >= 60)
                                        ? ((f * (double)vDt) % clipLen)
                                        : ((clipLen * f) / totalF);
                                    EvaluateMotionPoseAt(tSec, false);
                                    rig.StepHandFit(vDt);
                                    foreach (var sp in springBones) if (sp != null && sp.isActiveAndEnabled) sp.ManualUpdate(vDt);
                                    ctrl.StepSoftBody(vDt);
                                    gpz.ApplyGPZContactsToRenderer();

                                    if (gpz.LastDentActive) vDentFrames++;
                                    gpz.GetLiveCleavageSocketWorld(mode, out Vector3 fSPos, out _);
                                    if (fSPos.y < vSocketYMin) vSocketYMin = fSPos.y;
                                    if (fSPos.y > vSocketYMax) vSocketYMax = fSPos.y;
                                    float fProj = Vector3.Dot(fSPos - plugBaseW, plugAxisW);
                                    float fLatMm = Vector3.Distance(fSPos, plugBaseW + plugAxisW * fProj) * 1000f;
                                    float fDepthMm = Vector3.Dot(plugTipW - fSPos, plugAxisW) * 1000f;
                                    if (fLatMm > vLatMaxMm) vLatMaxMm = fLatMm;
                                    if (fDepthMm < vDepthMinMm) vDepthMinMm = fDepthMm;
                                    if (fDepthMm > vDepthMaxMm) vDepthMaxMm = fDepthMm;

                                    if (ctrl.breastLeft != null && ctrl.breastRight != null)
                                    {
                                        float bz = 0.5f * (ctrl.breastLeft.position.z + ctrl.breastRight.position.z);
                                        if (bz < vBreastZMin) vBreastZMin = bz;
                                        if (bz > vBreastZMax) vBreastZMax = bz;
                                    }
                                    if (vBLTipT != null && vBRTipT != null)
                                    {
                                        float by = 0.5f * (vBLTipT.position.y + vBRTipT.position.y);
                                        if (by < vBreastYMin) vBreastYMin = by;
                                        if (by > vBreastYMax) vBreastYMax = by;
                                    }
                                    if (mLLLT != null) vKneeSlideMaxMm = Mathf.Max(vKneeSlideMaxMm, Vector3.Distance(mLLLT.position, refKneeL0) * 1000f);
                                    if (mLFootT != null) vFootSlideMaxMm = Mathf.Max(vFootSlideMaxMm, Vector3.Distance(mLFootT.position, refFootL0) * 1000f);
                                    vMaxHandStopMm = Mathf.Max(vMaxHandStopMm, Mathf.Max(rig.LastHandFrontStopClampMetersL, rig.LastHandFrontStopClampMetersR) * 1000f);
                                    if (vLHandT != null && vRHandT != null && vLElbowT != null && vRElbowT != null)
                                    {
                                        Vector3 cWL = vLHandT.position, cWR = vRHandT.position;
                                        Vector3 cEL = vLElbowT.position, cER = vRElbowT.position;
                                        Quaternion cRL = vLHandT.rotation, cRR = vRHandT.rotation;
                                        if (f >= 1)
                                        {
                                            vWristStepMaxMm = Mathf.Max(vWristStepMaxMm, Mathf.Max(Vector3.Distance(cWL, prevWL1), Vector3.Distance(cWR, prevWR1)) * 1000f);
                                            vWristRotMaxDeg = Mathf.Max(vWristRotMaxDeg, Mathf.Max(Quaternion.Angle(cRL, prevRotL), Quaternion.Angle(cRR, prevRotR)));
                                        }
                                        if (f >= 2)
                                        {
                                            float jW = Mathf.Max((cWL - 2f * prevWL1 + prevWL2).magnitude, (cWR - 2f * prevWR1 + prevWR2).magnitude) * 1000f;
                                            float jE = Mathf.Max((cEL - 2f * prevEL1 + prevEL2).magnitude, (cER - 2f * prevER1 + prevER2).magnitude) * 1000f;
                                            if (jW > vWristJerkMaxMm) vWristJerkMaxMm = jW;
                                            if (jE > vElbowJerkMaxMm) vElbowJerkMaxMm = jE;
                                        }
                                        prevWL2 = prevWL1; prevWL1 = cWL; prevWR2 = prevWR1; prevWR1 = cWR;
                                        prevEL2 = prevEL1; prevEL1 = cEL; prevER2 = prevER1; prevER1 = cER;
                                        prevRotL = cRL; prevRotR = cRR;
                                    }

                                    bool sampleDiag = !doRenderMp4 || (f % 6 == 0);
                                    if (sampleDiag && bodySmr != null)
                                    {
                                        var fv = BakeMilltinaWorldVerts(bodySmr, tmpBake);
                                        for (int vi = 0; vi < fv.Length; vi += 4)
                                            if (fv[vi].y < vMillMinY) vMillMinY = fv[vi].y;

                                        void EvalPartV(List<int> idxs, int stride, ref float minMm, ref int maxPen)
                                        {
                                            qPtsV.Clear();
                                            for (int k = 0; k < idxs.Count; k += stride) qPtsV.Add(fv[idxs[k]]);
                                            EvalSignedClearance(qPtsV, 1, pClosedPos, pClosedNrm, pGrid, out float cMm, out int cPen);
                                            if (cMm < minMm) minMm = cMm;
                                            if (cPen > maxPen) maxPen = cPen;
                                        }
                                        EvalPartV(millBreastVertIdxs, 2, ref vBreastMinMm, ref vBreastMaxPen);
                                        if (activeBodyCapCount > 0)
                                        {
                                            Vector3 bmW = (ctrl.breastLeft != null && ctrl.breastRight != null)
                                                ? 0.5f * (ctrl.breastLeft.position + ctrl.breastRight.position)
                                                : fSPos;
                                            qPtsV.Clear();
                                            for (int k = 0; k < millBreastVertIdxs.Count; k += 2)
                                            {
                                                Vector3 pDef = GPZOpenXRContactBridge.EvaluateBodyContourSquishWorld(
                                                    fv[millBreastVertIdxs[k]], activeBodyCapA, activeBodyCapB, activeBodyCapCount,
                                                    bodyCapSoftM, bodyCapSmoothK, bodyCapMaxSpreadM, bodyCapSpreadGain, bmW.x, out float pM);
                                                if (pM * 1000f > vMaxFrontSquishMm) vMaxFrontSquishMm = pM * 1000f;
                                                qPtsV.Add(pDef);
                                            }
                                            EvalSignedClearance(qPtsV, 1, pClosedPos, pClosedNrm, pGrid, out float bgMm, out int bgPen);
                                            if (bgMm < vBreastGpuMinMm) vBreastGpuMinMm = bgMm;
                                            if (bgPen > vBreastGpuMaxPen) vBreastGpuMaxPen = bgPen;
                                        }
                                        else if (activeFrontWallPlaneZ < 900f)
                                        {
                                            Vector3 bmW = (ctrl.breastLeft != null && ctrl.breastRight != null)
                                                ? 0.5f * (ctrl.breastLeft.position + ctrl.breastRight.position)
                                                : fSPos;
                                            ApplyCpuMirrorFrontSquish(fv, bmW, activeFrontWallPlaneZ, qPtsV, ref vMaxFrontSquishMm);
                                            EvalSignedClearance(qPtsV, 1, pClosedPos, pClosedNrm, pGrid, out float bgMm, out int bgPen);
                                            if (bgMm < vBreastGpuMinMm) vBreastGpuMinMm = bgMm;
                                            if (bgPen > vBreastGpuMaxPen) vBreastGpuMaxPen = bgPen;
                                        }
                                        else
                                        {
                                            vBreastGpuMinMm = vBreastMinMm;
                                            vBreastGpuMaxPen = vBreastMaxPen;
                                        }
                                        EvalPartV(millArmVertIdxs, 2, ref vArmMinMm, ref vArmMaxPen);
                                        EvalPartV(millHeadVertIdxs, 2, ref vHeadMinMm, ref vHeadMaxPen);
                                        EvalPartV(millTorsoVertIdxs, 2, ref vTorsoMinMm, ref vTorsoMaxPen);
                                        EvalPartV(millLegVertIdxs, 2, ref vLegMinMm, ref vLegMaxPen);

                                        if (millHeadSmrs.Count > 0)
                                        {
                                            qPtsV.Clear();
                                            foreach (var hs in millHeadSmrs)
                                            {
                                                var hv = BakeMilltinaWorldVerts(hs, tmpBake);
                                                for (int k = 0; k < hv.Length; k += 8) qPtsV.Add(hv[k]);
                                            }
                                            EvalSignedClearance(qPtsV, 1, pClosedPos, pClosedNrm, pGrid, out float hMm, out int hPen);
                                            if (hMm < vHeadMinMm) vHeadMinMm = hMm;
                                            if (hPen > vHeadMaxPen) vHeadMaxPen = hPen;
                                        }
                                    }

                                    if (doRenderMp4)
                                    {
                                        LipsyncPipelineTool.FillRect(combined, 0, 0, combined.width, combined.height, new Color32(22, 25, 32, 255));
                                        RenderPanelAt(0, 0, cachedFullCenter, 90f, 6f, cachedSideDist, "SIDE FULL");
                                        RenderPanelAt(1, 0, cachedFullCenter, 62f, 15f, cachedThreeQDist, "3/4 FULL");
                                        RenderPanelAt(0, 1, cachedCloseCenter, 88f, 5f, 0.78f, "CLOSE-UP SIDE");
                                        RenderPanelAt(1, 1, cachedCloseCenter, 54f, 16f, 0.86f, "CLOSE-UP 3/4");

                                        string vHeader = $"[{entry.idLabel}] {clip.name} | {variantTag.ToUpperInvariant()} | {sockTag}{upTag}{pzTag} S={pDiag.AppliedScale:F3} | F={f + 1:D3}/{totalF:D3}";
                                        LipsyncPipelineTool.DrawPixelTextTopDown(combined, 10, 11, 2, vHeader, new Color32(255, 240, 160, 255));
                                        combined.Apply(false);
                                        if (f % 15 == 0)
                                        {
                                            var pxV = combined.GetPixels32();
                                            double ls = 0.0;
                                            for (int pi = 0; pi < pxV.Length; pi += 32)
                                            {
                                                var c = pxV[pi];
                                                ls += (0.299 * c.r + 0.587 * c.g + 0.114 * c.b);
                                            }
                                            lumaAccum += ls / Mathf.Max(1, (pxV.Length + 31) / 32);
                                            lumaSamples++;
                                        }
                                        File.WriteAllBytes(Path.Combine(tempFramesDir, $"frame_{f:D4}.png"), combined.EncodeToPNG());
                                    }
                                }

                                if (doRenderMp4)
                                {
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
                                    if (lumaSamples > 0) meanLuma = (float)(lumaAccum / lumaSamples);
                                }

                                float foreAftSpanMm = vBreastZMax > vBreastZMin ? (vBreastZMax - vBreastZMin) * 1000f : 0f;
                                float breastYSpanMm = vBreastYMax > vBreastYMin ? (vBreastYMax - vBreastYMin) * 1000f : 0f;
                                float socketYSpanMm = vSocketYMax > vSocketYMin ? (vSocketYMax - vSocketYMin) * 1000f : 0f;
                                if (vMillMinY > 900f) vMillMinY = millMinY;
                                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                    "KNEEL_VIDEO_DIAG[{0} {1}]: Frames={2} FPS={3} DZ={4:+0.0;-0.0}cm Scale={5:F4} Spread={40:F1}deg ForeAftSpan={6:F1}mm BreastYSpan={27:F1}mm(Y=[{28:F4}..{29:F4}]m) SocketYSpan={30:F1}mm | Slide(Knee={7:F2}mm Foot={8:F2}mm) MillMinY={9:F4}m | HandSmooth(WStep={36:F2}mm WJerk={37:F2}mm EJerk={38:F2}mm WRot={39:F1}deg) | FrontSquish(WallZ={31:F4}m MaxPush={32:F1}mm HandStopMax={33:F1}mm) | WorstClearVsPartner(BreastCpu={10:+0.0;-0.0}mm/P={11} BreastGpu={34:+0.0;-0.0}mm/P={35} Arm={12:+0.0;-0.0}mm/P={13} Head={14:+0.0;-0.0}mm/P={15} Torso={16:+0.0;-0.0}mm/P={17} Leg={18:+0.0;-0.0}mm/P={19}) | Dent={20}/{2} LatMax={21:F1}mm Depth=[{22:+0.0;-0.0}..{23:+0.0;-0.0}]mm | Mp4={24} ({25}B Luma={26:F1})",
                                    entry.idLabel, clip.name, totalF, vFps, partnerZOffsetM * 100f, pDiag.AppliedScale, foreAftSpanMm,
                                    vKneeSlideMaxMm, vFootSlideMaxMm, vMillMinY,
                                    vBreastMinMm, vBreastMaxPen, vArmMinMm, vArmMaxPen, vHeadMinMm, vHeadMaxPen, vTorsoMinMm, vTorsoMaxPen, vLegMinMm, vLegMaxPen,
                                    vDentFrames, vLatMaxMm, vDepthMinMm, vDepthMaxMm,
                                    string.IsNullOrEmpty(outMp4Norm) ? "DIAG_ONLY" : Path.GetFileName(outMp4Norm), mp4Bytes, meanLuma,
                                    breastYSpanMm, vBreastYMin, vBreastYMax, socketYSpanMm,
                                    activeFrontWallPlaneZ < 900f ? activeFrontWallPlaneZ : 0f, vMaxFrontSquishMm, vMaxHandStopMm, vBreastGpuMinMm, vBreastGpuMaxPen,
                                    vWristStepMaxMm, vWristJerkMaxMm, vElbowJerkMaxMm, vWristRotMaxDeg, pDiag.AppliedLegSpreadDeg));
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
                            "KNEEL_PARTNER_INIT_DIAG[{0} {1}]: Socket={2} Contact={3} Scale={39:F4} Spread={42:F1}deg MillPose(Knee={40:F1}deg Lean={41:+0.0;-0.0}deg) | PlugBase=({4:F4},{5:F4},{6:F4}) Axis=({7:F3},{8:F3},{9:F3}) | CrotchApex=({10:F4},{11:F4},{12:F4}) CrotchPlus3=({13:F4},{14:F4},{15:F4}) Err=({16:+0.00;-0.00},{17:+0.00;-0.00},{18:+0.00;-0.00})mm | PartnerFootMinY={19:+0.0000;-0.0000}m MillMinY={20:F4}m ArmDown={21:F1}deg ArmBodyClr={22:+0.0;-0.0}mm | ClearVsPartner(Breast={23:+0.0;-0.0}mm/P={24} Arm={25:+0.0;-0.0}mm/P={26} Head={27:+0.0;-0.0}mm/P={28} Torso={29:+0.0;-0.0}mm/P={30} Leg={31:+0.0;-0.0}mm/P={32}) | Dent={33} Lat={34:F1}mm Depth={35:+0.0;-0.0}mm | Png={36} ({37}B Luma={38:F1})",
                            entry.idLabel, clip.name, mode, recMode,
                            plugBaseW.x, plugBaseW.y, plugBaseW.z,
                            plugAxisW.x, plugAxisW.y, plugAxisW.z,
                            pDiag.CrotchApexWorld.x, pDiag.CrotchApexWorld.y, pDiag.CrotchApexWorld.z,
                            pDiag.CrotchPlus3World.x, pDiag.CrotchPlus3World.y, pDiag.CrotchPlus3World.z,
                            pDiag.ErrorVsPlugBaseMm.x, pDiag.ErrorVsPlugBaseMm.y, pDiag.ErrorVsPlugBaseMm.z,
                            pDiag.FootMinY, millMinY, pDiag.AppliedArmDownDeg, pDiag.MinHandToBodyClearMm,
                            breastClearMm, breastPen, armClearMm, armPen, headClearMm, headPen, torsoClearMm, torsoPen, legClearMm, legPen,
                            dentActive, plugLatMm, plugDepthMm,
                            string.IsNullOrEmpty(outPngNorm) ? "DIAG_ONLY" : Path.GetFileName(outPngNorm), pngBytes, meanLuma, pDiag.AppliedScale, millKneeDeg, millTorsoLeanDeg, pDiag.AppliedLegSpreadDeg));

                        if (!firstItem) jsonItems.Append(",");
                        firstItem = false;
                        jsonItems.Append("{");
                        jsonItems.Append("\"id\":\"" + entry.idLabel + "\"");
                        jsonItems.Append(",\"clip\":\"" + clip.name + "\"");
                        jsonItems.Append(",\"socket_mode\":\"" + mode + "\"");
                        jsonItems.Append(",\"contact_mode\":\"" + recMode + "\"");
                        jsonItems.Append(",\"applied_scale\":" + pDiag.AppliedScale.ToString("F4", CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"applied_leg_spread_deg\":" + pDiag.AppliedLegSpreadDeg.ToString("F2", CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"mill_knee_deg\":" + millKneeDeg.ToString("F1", CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"mill_torso_lean_deg\":" + millTorsoLeanDeg.ToString("F1", CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"plug_y_offset_cm\":" + (plugYOffsetM * 100f).ToString("F1", CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"plug_base_y_m\":" + plugBaseW.y.ToString("F4", CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"plug_base_z_m\":" + plugBaseW.z.ToString("F4", CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"crotch_err_mm\":" + pDiag.ErrorVsPlugBaseMm.magnitude.ToString("F3", CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"partner_foot_min_y_m\":" + pDiag.FootMinY.ToString("F4", CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"mill_min_y_m\":" + millMinY.ToString("F4", CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"arm_down_deg\":" + pDiag.AppliedArmDownDeg.ToString("F1", CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"arm_body_clear_mm\":" + pDiag.MinHandToBodyClearMm.ToString("F1", CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"breast_clear_mm\":" + breastClearMm.ToString("F1", CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"breast_pen_verts\":" + breastPen.ToString(CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"arm_clear_mm\":" + armClearMm.ToString("F1", CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"arm_pen_verts\":" + armPen.ToString(CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"head_clear_mm\":" + headClearMm.ToString("F1", CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"head_pen_verts\":" + headPen.ToString(CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"leg_clear_mm\":" + legClearMm.ToString("F1", CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"leg_pen_verts\":" + legPen.ToString(CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"dent_active\":" + (dentActive ? "true" : "false"));
                        jsonItems.Append(",\"plug_lat_mm\":" + plugLatMm.ToString("F1", CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"plug_depth_mm\":" + plugDepthMm.ToString("F1", CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"mean_luma\":" + meanLuma.ToString("F1", CultureInfo.InvariantCulture));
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
                    + ",\"milltina_mats_ok\":true"
                    + ",\"partner_mats_ok\":true"
                    + ",\"motion_count\":" + requestedIndices.Count.ToString(CultureInfo.InvariantCulture)
                    + ",\"output_dir\":\"" + normDir + "\""
                    + ",\"motions\":" + jsonItems.ToString()
                    + "}";
                Debug.Log("RESULT_JSON:" + json);
            }
            catch (Exception ex)
            {
                Debug.LogError("KNEEL_PARTNER_INIT_ERROR: " + ex);
                exitCode = 1;
            }
            finally
            {
                RenderTexture.active = null;
                UnityPreviewRecorderTool.RestoreSwappedMaterials(swappedMats);
                if (rt != null)
                {
                    rt.Release();
                    UnityEngine.Object.DestroyImmediate(rt);
                }
                if (panelTex != null) UnityEngine.Object.DestroyImmediate(panelTex);
                if (combined != null) UnityEngine.Object.DestroyImmediate(combined);
                if (camGo != null) UnityEngine.Object.DestroyImmediate(camGo);
                if (plugRoot != null) UnityEngine.Object.DestroyImmediate(plugRoot);
                if (plugMat != null) UnityEngine.Object.DestroyImmediate(plugMat);
                if (tmpBake != null) UnityEngine.Object.DestroyImmediate(tmpBake);
                solver?.Dispose();
                if (partnerGo != null) UnityEngine.Object.DestroyImmediate(partnerGo);

                if (hasSavedFloor && floorGo != null)
                {
                    floorGo.transform.position = savedFloorPos;
                    floorGo.transform.localScale = savedFloorScale;
                }

                if (rig != null)
                {
                    rig.ClearContactModeOverride();
                    rig.ClearJointAngleOverrides();
                    rig.ClearLiveFingerBreastConform();
                    rig.ClearExternalBreastGatherOverride();
                    rig.ClearExternalHandFrontStopZ();
                    rig.ClearLateralArmSqueezePartnerGuard();
                    rig.ResetWeightsImmediate(0f, 0f, 0f, 0f, 0f, 0f);
                }
                if (ctrl != null)
                {
                    ctrl.ClearExternalBreastHolds();
                    ctrl.ClearExternalPlugCapsule();
                    ctrl.ClearExternalSupportSurface();
                    ctrl.ClearExternalForwardStretch();
                    ctrl.SetExtraUnderSupportCradle(0f, 0f, 0f, 0f, 1.0f, 0f);
                }
                SoftBodyContactSource.ClearAllRegistered();
                if (gpz != null)
                {
                    gpz.worldPlugTransform = null;
                    gpz.activeSocketMode = CleavageSocketMode.None;
                    gpz.ClearExternalDentOverride();
                    gpz.ClearExternalFrontWallSquishPlane();
                    gpz.ClearExternalBodyContourCapsules();
                }

                if (millSmrs != null && savedRecalc != null)
                {
                    for (int i = 0; i < millSmrs.Length; i++)
                    {
                        if (millSmrs[i] != null)
                        {
                            millSmrs[i].forceMatrixRecalculationPerRender = savedRecalc[i];
                            millSmrs[i].updateWhenOffscreen = savedOff[i];
                            millSmrs[i].quality = savedQuality[i];
                        }
                    }
                }
                if (springBones != null && savedSbTypes != null)
                {
                    for (int i = 0; i < springBones.Length; i++)
                        if (springBones[i] != null) springBones[i].m_updateType = savedSbTypes[i];
                }
                if (animator != null)
                {
                    animator.enabled = prevAnimEnabled;
                    animator.applyRootMotion = prevRootMotion;
                    animator.cullingMode = prevCulling;
                }
            }
            EditorApplication.Exit(exitCode);
        }
    }
}
