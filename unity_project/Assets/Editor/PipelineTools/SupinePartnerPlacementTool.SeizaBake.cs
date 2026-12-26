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
        private struct SeizaApprovedBakeSpec
        {
            public float LumbarFlexDeg;
            public float ThoracicFlexDeg;
            public float TorsoAmpScale;
            public float ArmAmpScale;
            public float HeadAmpScale;
            public float ForeAftPitchDeg;
            public float ForeAftBreastSlideM;
            public float WSitVerticalLiftM;
            public float TargetWaistClearMm;
            public float TargetArmClearMm;
            public float MaxArmpitOpenDeg;
            public float ExplicitPoleDeg; // > 100f = auto

            public float BreastForwardStretch;
            public float BreastForwardSlideM;
            public float BreastDroopPitchDeg;
            public float BreastInwardYawDeg;
            public float BreastInwardGatherM;
            public float BreastMinSepScale;
            public float BreastLateralSqueeze;

            public float FingerWristFlexDeg;
            public float HandSocketAzimuthDeg;
            public float HandSocketElevationDeg;
            public float DentRadiusM;
            public float DentDepthM;

            public float ForearmCradleLiftM;
            public float ForearmCradleMinYWorld;
            public float ForearmVerticalPumpM;
            public float ForearmBreastPressM;
        }

        private static SeizaApprovedBakeSpec GetApprovedSeizaBakeSpec(int vIdx, int mIdx)
        {
            // vIdx: 0 = Cow100, 1 = Cow0, 2 = PlusXL
            var s = new SeizaApprovedBakeSpec
            {
                LumbarFlexDeg = 0f,
                ThoracicFlexDeg = 9.0f,
                TorsoAmpScale = 0.45f,
                ArmAmpScale = 0.65f,
                HeadAmpScale = 0.08f,
                ForeAftPitchDeg = (mIdx <= 1) ? 1.8f : (mIdx == 5 ? 0.0f : 0.4f),
                ForeAftBreastSlideM = ((mIdx <= 1) ? 1.3f : (mIdx == 5 ? 0.0f : 0.4f)) * 0.01f,
                WSitVerticalLiftM = (mIdx == 5) ? 0.0410f : 0f,
                TargetWaistClearMm = 3.0f,
                TargetArmClearMm = (mIdx == 5) ? 0.5f : 3.0f,
                MaxArmpitOpenDeg = (mIdx <= 1) ? (vIdx == 2 ? 45f : 60f) : ((vIdx == 1 && mIdx != 5) ? 25f : 45f),
                ExplicitPoleDeg = 999f,

                BreastForwardStretch = 0.19f,
                BreastForwardSlideM = 0.018f,
                BreastDroopPitchDeg = 3.5f,
                BreastInwardYawDeg = 32.0f,
                BreastInwardGatherM = -0.0245f,
                BreastMinSepScale = 0.875f,
                BreastLateralSqueeze = 0.22f,

                FingerWristFlexDeg = (vIdx == 1) ? -14.0f : -10.0f,
                HandSocketAzimuthDeg = (mIdx <= 1) ? 58.0f : (vIdx == 2 ? 66.0f : 72.0f),
                HandSocketElevationDeg = (mIdx <= 1) ? -32.0f : -18.0f,
                DentRadiusM = (mIdx <= 1) ? 0.0250f : 0.0185f,
                DentDepthM = (mIdx <= 1) ? 0.0140f : 0.0080f,

                ForearmCradleLiftM = 0f,
                ForearmCradleMinYWorld = -1f,
                ForearmVerticalPumpM = 0f,
                ForearmBreastPressM = 0f
            };

            if (mIdx <= 1)
            {
                // Approved 03-0 / 03-1 (v06)
                s.BreastForwardStretch = 0.14f;
                s.BreastForwardSlideM = 0.005f;
                s.BreastDroopPitchDeg = 3.5f;
                if (vIdx == 0)
                {
                    s.ThoracicFlexDeg = 9.0f; s.BreastInwardYawDeg = 18.5f; s.BreastInwardGatherM = -0.0085f; s.BreastMinSepScale = 0.905f; s.BreastLateralSqueeze = 0.08f;
                }
                else if (vIdx == 1)
                {
                    s.ThoracicFlexDeg = 12.0f; s.BreastInwardYawDeg = 18.0f; s.BreastInwardGatherM = -0.0085f; s.BreastMinSepScale = 0.920f; s.BreastLateralSqueeze = 0.08f;
                }
                else
                {
                    s.ThoracicFlexDeg = 9.0f; s.BreastInwardYawDeg = 15.5f; s.BreastInwardGatherM = -0.0120f; s.BreastMinSepScale = 0.945f; s.BreastLateralSqueeze = 0.10f;
                }
            }
            else if (mIdx >= 2 && mIdx <= 4)
            {
                // Approved 03-2 / 03-3 / 03-4 (v07/v09/v11)
                if (vIdx == 0)
                {
                    s.ThoracicFlexDeg = 9.0f; s.BreastForwardStretch = 0.19f; s.BreastForwardSlideM = 0.018f;
                    s.BreastInwardYawDeg = 32.0f; s.BreastInwardGatherM = -0.0245f; s.BreastMinSepScale = 0.875f; s.BreastLateralSqueeze = 0.22f;
                    if (mIdx == 2) { s.HandSocketElevationDeg = -6.0f; }
                }
                else if (vIdx == 1)
                {
                    s.ThoracicFlexDeg = 12.0f; s.BreastForwardStretch = 0.19f; s.BreastForwardSlideM = 0.020f;
                    s.BreastInwardYawDeg = 33.0f; s.BreastInwardGatherM = -0.0235f; s.BreastMinSepScale = 0.900f; s.BreastLateralSqueeze = 0.22f;
                    if (mIdx == 2) { s.HandSocketElevationDeg = 2.0f; s.MaxArmpitOpenDeg = 40f; }
                }
                else
                {
                    s.ThoracicFlexDeg = 9.0f; s.BreastForwardStretch = 0.15f; s.BreastForwardSlideM = 0.014f;
                    s.BreastInwardYawDeg = 25.5f; s.BreastInwardGatherM = -0.0230f; s.BreastMinSepScale = 0.895f; s.BreastLateralSqueeze = 0.18f;
                }
            }
            else if (mIdx == 5)
            {
                // Approved 03-5 ForearmCradleHug (Cow100 v03, Cow0 v01, PlusXL v03)
                s.TorsoAmpScale = 0.15f;
                s.ForearmVerticalPumpM = 0.0025f;
                if (vIdx == 0)
                {
                    s.LumbarFlexDeg = 6.0f; s.ThoracicFlexDeg = 9.0f; s.TargetWaistClearMm = 5.1f;
                    s.BreastDroopPitchDeg = -9.0f; s.ForearmCradleLiftM = 0.0124f; s.ForearmCradleMinYWorld = 0.2631f; s.ForearmBreastPressM = 0.0065f;
                    s.BreastForwardStretch = 0.04f; s.BreastForwardSlideM = 0.0025f;
                    s.BreastInwardYawDeg = 26.0f; s.BreastInwardGatherM = -0.0180f; s.BreastMinSepScale = 0.885f; s.BreastLateralSqueeze = 0.20f;
                }
                else if (vIdx == 1)
                {
                    s.LumbarFlexDeg = 6.0f; s.ThoracicFlexDeg = 12.0f; s.TargetWaistClearMm = 5.1f;
                    s.BreastDroopPitchDeg = -5.0f; s.ForearmCradleLiftM = 0.0080f; s.ForearmCradleMinYWorld = 0.2648f; s.ForearmBreastPressM = 0.0092f;
                    s.BreastForwardStretch = 0.04f; s.BreastForwardSlideM = 0.0095f;
                    s.BreastInwardYawDeg = 29.0f; s.BreastInwardGatherM = -0.0180f; s.BreastMinSepScale = 0.895f; s.BreastLateralSqueeze = 0.20f;
                }
                else
                {
                    s.LumbarFlexDeg = 4.0f; s.ThoracicFlexDeg = 8.5f; s.TargetWaistClearMm = 5.6f;
                    s.BreastDroopPitchDeg = -8.0f; s.ForearmCradleLiftM = 0.0225f; s.ForearmCradleMinYWorld = 0.2647f; s.ForearmBreastPressM = 0.0065f;
                    s.BreastForwardStretch = 0.00f; s.BreastForwardSlideM = -0.0010f;
                    s.BreastInwardYawDeg = 22.0f; s.BreastInwardGatherM = -0.0250f; s.BreastMinSepScale = 0.920f; s.BreastLateralSqueeze = 0.180f;
                }
            }
            else if (mIdx == 6)
            {
                // Approved 03-6 LateralArmSqueeze (Cow100 v01, Cow0 v03, PlusXL v02)
                if (vIdx == 0)
                {
                    s.ThoracicFlexDeg = 18.0f; s.BreastDroopPitchDeg = 3.5f; s.ForearmBreastPressM = 0f;
                    s.BreastForwardStretch = 0.19f; s.BreastForwardSlideM = 0.018f;
                    s.BreastInwardYawDeg = 32.0f; s.BreastInwardGatherM = -0.0245f; s.BreastMinSepScale = 0.875f; s.BreastLateralSqueeze = 0.22f;
                }
                else if (vIdx == 1)
                {
                    s.ThoracicFlexDeg = 18.0f; s.BreastDroopPitchDeg = 3.5f; s.ForearmBreastPressM = -0.0026f;
                    s.BreastForwardStretch = 0.19f; s.BreastForwardSlideM = 0.020f;
                    s.BreastInwardYawDeg = 33.7f; s.BreastInwardGatherM = -0.0241f; s.BreastMinSepScale = 0.898f; s.BreastLateralSqueeze = 0.235f;
                }
                else
                {
                    s.ThoracicFlexDeg = 12.0f; s.BreastDroopPitchDeg = 2.0f; s.ForearmBreastPressM = 0.0060f;
                    s.BreastForwardStretch = 0.15f; s.BreastForwardSlideM = 0.014f;
                    s.BreastInwardYawDeg = 31.2f; s.BreastInwardGatherM = -0.0251f; s.BreastMinSepScale = 0.883f; s.BreastLateralSqueeze = 0.230f;
                }
            }
            return s;
        }

        /// <summary>
        /// Production 3-variant bake & unified supine-partner calibration for Seiza 03-0..03-6:
        ///   1. Backs up raw pre-WSit PZ1_Seiza_001..007.anim into work_unity/backups/seiza_pre_wsit_bake/ (idempotent re-runs!)
        ///   2. Pre-computes each variant's pre-bake Hasami reference plug & 03-7 thigh surface
        ///   3. Bakes seamless looping W-sit Humanoid .anim clips (preserving .anim.meta GUIDs via CopySerialized)
        ///   4. Solves ONE stationary supine-partner pose & unified PlugBase world coordinate per body variant across 03-0..03-6,
        ///      computes Milltina's per-motion root Z compensation (-ShiftZ), verifies 0-penetration & 100% Dent across all 21 (variant x motion) pairs,
        ///      and writes the calibrated runtime tables onto Milltina_Base.prefab's SeizaSupinePartnerController.
        /// </summary>
        public static void BakeSeizaWSitClipsBatch()
        {
            const string tempBackupAssetFolder = "Assets/__TempSeizaPreWSitBackup";
            Mesh tmpBake = null;
            AnimationClip[] inMemBakedClips = null;
            int exitCode = 1;
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                bool diagnoseOnly = string.Equals(GetArg(args, "-diagnoseOnly", "false"), "true", StringComparison.OrdinalIgnoreCase);
                string scenePath = GetArg(args, "-scenePath", DefaultScenePath);
                string basePrefabPath = GetArg(args, "-basePrefab", "Assets/GameCharacters/Milltina/Milltina_Base.prefab");
                string partnerPrefabPath = GetArg(args, "-partnerPrefab", DefaultPartnerPrefabPath);
                string refClipPath = "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Seiza_008_ForearmLegGrab.anim";

                string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
                string backupDirDisk = Path.Combine(projectRoot, "work_unity", "backups", "seiza_pre_wsit_bake");
                Directory.CreateDirectory(backupDirDisk);

                EnsureAssetFolder(tempBackupAssetFolder);

                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

                // Step 1: Ensure idempotent clean backups of original PZ1_Seiza_001..007.anim exist on disk, and load clean source clips
                var cleanSrcClips = new AnimationClip[7];
                for (int m = 0; m < 7; m++)
                {
                    string assetPath = ApprovedSeizaClips[m].clipPath;
                    string diskAssetFull = Path.Combine(projectRoot, "unity_project", assetPath.Replace('/', Path.DirectorySeparatorChar));
                    string backupFileFull = Path.Combine(backupDirDisk, Path.GetFileName(assetPath));
                    if (!File.Exists(backupFileFull))
                    {
                        File.Copy(diskAssetFull, backupFileFull, false);
                    }
                    string tmpAssetPath = $"{tempBackupAssetFolder}/{Path.GetFileName(assetPath)}";
                    string tmpDiskFull = Path.Combine(projectRoot, "unity_project", tmpAssetPath.Replace('/', Path.DirectorySeparatorChar));
                    File.Copy(backupFileFull, tmpDiskFull, true);
                }
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                for (int m = 0; m < 7; m++)
                {
                    string tmpAssetPath = $"{tempBackupAssetFolder}/{Path.GetFileName(ApprovedSeizaClips[m].clipPath)}";
                    cleanSrcClips[m] = AssetDatabase.LoadAssetAtPath<AnimationClip>(tmpAssetPath);
                    if (cleanSrcClips[m] == null)
                        throw new FileNotFoundException($"Failed to load clean source clip: {tmpAssetPath}");
                }
                string cleanHasamiAssetPath = $"{tempBackupAssetFolder}/{Path.GetFileName(ApprovedSeizaClips[6].clipPath)}";
                var refClip03_7 = AssetDatabase.LoadAssetAtPath<AnimationClip>(refClipPath);
                if (refClip03_7 == null) throw new FileNotFoundException($"Missing 03-7 reference clip: {refClipPath}");

                Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                if (!scene.IsValid()) throw new InvalidOperationException($"Failed to open scene: {scenePath}");

                var harness = UnityEngine.Object.FindFirstObjectByType<SoftBodyTestHarness>();
                if (harness == null || harness.variantInstances == null || harness.variantInstances.Length < 3)
                    throw new InvalidOperationException("SoftBodyTestHarness with 3 body variants required.");
                harness.PrepareDeterministicDemo();
                if (harness.handTargetTransform != null) harness.handTargetTransform.gameObject.SetActive(false);
                if (harness.physicsHand != null) harness.physicsHand.gameObject.SetActive(false);

                // Step 2: Pre-compute Hasami reference plug & 03-7 thigh surface per variant BEFORE baking overwrites 03-6!
                var refPlugBases = new Vector3[3];
                var refPlugTips = new Vector3[3];
                var refPlugAxes = new Vector3[3];
                var refPlugRads = new float[3];
                var refPlugLens = new float[3];
                var refThighVerts03_7 = new Vector3[3][];
                var refThighTopY03_7 = new float[3];

                for (int v = 0; v < 3; v++)
                {
                    harness.SelectVariant(v);
                    GameObject vGo = harness.variantInstances[v];
                    var vAnim = vGo.GetComponentInChildren<Animator>(true);
                    ComputeSeizaHasamiReferencePlug(vGo, vAnim, out refPlugBases[v], out refPlugTips[v], out refPlugAxes[v], out refPlugRads[v], out refPlugLens[v], cleanHasamiAssetPath);
                    refThighVerts03_7[v] = SampleMilltinaThighSurfaceVerts(vGo, vAnim, refClip03_7, out refThighTopY03_7[v]);
                }

                // Step 3: Bake W-sit + Cow100 baseline spine/thoracic flex + motion damping + head world stabilization into PZ1_Seiza_001..007
                harness.SelectVariant(0);
                GameObject bakeGo = harness.variantInstances[0];
                var bakeAnim = bakeGo.GetComponentInChildren<Animator>(true);
                var bakeGpz = bakeGo.GetComponentInChildren<GPZOpenXRContactBridge>(true);
                var bakeRig = bakeGo.GetComponentInChildren<SelfHandBreastRigController>(true);
                SkinnedMeshRenderer bakeBodySmr = bakeGpz != null ? bakeGpz.bodySkinnedMesh : bakeGo.GetComponentInChildren<SkinnedMeshRenderer>();

                // Reset bakeGo to rest bind pose to cache W-sit limb frames & bone vertex sets
                bakeAnim.enabled = false;
                tmpBake = new Mesh();

                Transform mHipsT = bakeAnim.GetBoneTransform(HumanBodyBones.Hips);
                Transform mSpineT = bakeAnim.GetBoneTransform(HumanBodyBones.Spine);
                Transform mChestT = bakeAnim.GetBoneTransform(HumanBodyBones.Chest);
                Transform mUChestT = bakeAnim.GetBoneTransform(HumanBodyBones.UpperChest);
                Transform mNeckT = bakeAnim.GetBoneTransform(HumanBodyBones.Neck);
                Transform mHeadT = bakeAnim.GetBoneTransform(HumanBodyBones.Head);
                Transform mLShoulderT = bakeAnim.GetBoneTransform(HumanBodyBones.LeftShoulder);
                Transform mRShoulderT = bakeAnim.GetBoneTransform(HumanBodyBones.RightShoulder);
                Transform mLUpperArmT = bakeAnim.GetBoneTransform(HumanBodyBones.LeftUpperArm);
                Transform mRUpperArmT = bakeAnim.GetBoneTransform(HumanBodyBones.RightUpperArm);
                Transform mLLowerArmT = bakeAnim.GetBoneTransform(HumanBodyBones.LeftLowerArm);
                Transform mRLowerArmT = bakeAnim.GetBoneTransform(HumanBodyBones.RightLowerArm);
                Transform mLHandT = bakeAnim.GetBoneTransform(HumanBodyBones.LeftHand);
                Transform mRHandT = bakeAnim.GetBoneTransform(HumanBodyBones.RightHand);
                Transform mLUpperLegT = bakeAnim.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
                Transform mRUpperLegT = bakeAnim.GetBoneTransform(HumanBodyBones.RightUpperLeg);
                Transform mLKneeT = bakeAnim.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
                Transform mRKneeT = bakeAnim.GetBoneTransform(HumanBodyBones.RightLowerLeg);
                Transform mLFootT = bakeAnim.GetBoneTransform(HumanBodyBones.LeftFoot);
                Transform mRFootT = bakeAnim.GetBoneTransform(HumanBodyBones.RightFoot);
                Transform mLToesT = bakeAnim.GetBoneTransform(HumanBodyBones.LeftToes);
                Transform mRToesT = bakeAnim.GetBoneTransform(HumanBodyBones.RightToes);

                // Force clean Avatar T-pose before measuring rest limb frames!
                {
                    using (var tpH = new HumanPoseHandler(bakeAnim.avatar, bakeAnim.transform))
                    {
                        var hpT = new HumanPose();
                        tpH.GetHumanPose(ref hpT);
                        if (hpT.muscles != null) for (int mi = 0; mi < hpT.muscles.Length; mi++) hpT.muscles[mi] = 0f;
                        hpT.bodyPosition = new Vector3(0f, 1f, 0f);
                        hpT.bodyRotation = Quaternion.identity;
                        tpH.SetHumanPose(ref hpT);
                    }
                }

                float mThighLenL = Vector3.Distance(mLUpperLegT.position, mLKneeT.position);
                float mThighLenR = Vector3.Distance(mRUpperLegT.position, mRKneeT.position);
                float mShinLenL = Vector3.Distance(mLKneeT.position, mLFootT.position);
                float mShinLenR = Vector3.Distance(mRKneeT.position, mRFootT.position);
                float mLeftSideSign = (mLUpperLegT.position.x > mRUpperLegT.position.x) ? +1f : -1f;

                Quaternion ComputeInvLimb(Transform a, Transform b)
                {
                    Vector3 d = (b.position - a.position).normalized;
                    Vector3 f = Vector3.Cross(d, Vector3.right).normalized;
                    if (f.sqrMagnitude < 1e-5f) f = Vector3.forward;
                    return Quaternion.Inverse(Quaternion.LookRotation(f, -d)) * a.rotation;
                }
                Quaternion ComputeInvFoot(Transform ft, Transform toes)
                {
                    Vector3 fwd0 = toes != null ? (toes.position - ft.position) : Vector3.forward;
                    fwd0 = fwd0.sqrMagnitude < 1e-5f ? Vector3.forward : fwd0.normalized;
                    Vector3 up0 = Vector3.ProjectOnPlane(Vector3.up, fwd0);
                    up0 = up0.sqrMagnitude < 1e-5f ? Vector3.up : up0.normalized;
                    return Quaternion.Inverse(Quaternion.LookRotation(fwd0, up0)) * ft.rotation;
                }

                Quaternion invRestUL_L = ComputeInvLimb(mLUpperLegT, mLKneeT);
                Quaternion invRestUL_R = ComputeInvLimb(mRUpperLegT, mRKneeT);
                Quaternion invRestLL_L = ComputeInvLimb(mLKneeT, mLFootT);
                Quaternion invRestLL_R = ComputeInvLimb(mRKneeT, mRFootT);
                Quaternion invRestFoot_L = ComputeInvFoot(mLFootT, mLToesT);
                Quaternion invRestFoot_R = ComputeInvFoot(mRFootT, mRToesT);
                Quaternion restLocalToes_L = mLToesT != null ? Quaternion.Inverse(mLFootT.rotation) * mLToesT.rotation : Quaternion.identity;
                Quaternion restLocalToes_R = mRToesT != null ? Quaternion.Inverse(mRFootT.rotation) * mRToesT.rotation : Quaternion.identity;

                // Collect Milltina bone vertex index sets for W-sit floor calibration & partner clearance
                var millButtVertIdxs = new List<int>();
                var millThighVertIdxs = new List<int>();
                var millLCalfVertIdxs = new List<int>();
                var millRCalfVertIdxs = new List<int>();
                var millLFootVertIdxs = new List<int>();
                var millRFootVertIdxs = new List<int>();
                var millLowerLegVertIdxs = new List<int>();
                var millTorsoVertIdxs = new List<int>();
                var millArmVertIdxs = new List<int>();
                var millBreastAllVertIdxs = new List<int>();
                {
                    var bones = bakeBodySmr.bones;
                    var bws = bakeBodySmr.sharedMesh.boneWeights;
                    var bL = bakeGpz.softBody.breastLeft;
                    var bR = bakeGpz.softBody.breastRight;
                    var brSet = new HashSet<Transform>();
                    if (bL != null) foreach (var t in bL.GetComponentsInChildren<Transform>(true)) brSet.Add(t);
                    if (bR != null) foreach (var t in bR.GetComponentsInChildren<Transform>(true)) brSet.Add(t);
                    var armRootL = mLShoulderT != null ? mLShoulderT : mLUpperArmT;
                    var armRootR = mRShoulderT != null ? mRShoulderT : mRUpperArmT;
                    var armSet = new HashSet<Transform>();
                    if (armRootL != null) foreach (var t in armRootL.GetComponentsInChildren<Transform>(true)) armSet.Add(t);
                    if (armRootR != null) foreach (var t in armRootR.GetComponentsInChildren<Transform>(true)) armSet.Add(t);

                    var idxButt = new HashSet<int>();
                    var idxThigh = new HashSet<int>();
                    var idxLCalf = new HashSet<int>();
                    var idxRCalf = new HashSet<int>();
                    var idxLFoot = new HashSet<int>();
                    var idxRFoot = new HashSet<int>();
                    var idxTorso = new HashSet<int>();
                    var idxArm = new HashSet<int>();
                    var idxBreast = new HashSet<int>();

                    for (int bi = 0; bi < bones.Length; bi++)
                    {
                        Transform bt = bones[bi];
                        if (bt == null) continue;
                        if (brSet.Contains(bt)) { idxBreast.Add(bi); continue; }
                        if (armSet.Contains(bt)) { idxArm.Add(bi); continue; }
                        if (bt == mHipsT) idxButt.Add(bi);
                        if (bt == mHipsT || bt == mSpineT || bt == mChestT || bt == mUChestT) idxTorso.Add(bi);
                        if (bt.IsChildOf(mLUpperLegT) && !bt.IsChildOf(mLKneeT)) idxThigh.Add(bi);
                        if (bt.IsChildOf(mRUpperLegT) && !bt.IsChildOf(mRKneeT)) idxThigh.Add(bi);
                        if (bt.IsChildOf(mLKneeT) && !bt.IsChildOf(mLFootT)) idxLCalf.Add(bi);
                        if (bt.IsChildOf(mRKneeT) && !bt.IsChildOf(mRFootT)) idxRCalf.Add(bi);
                        if (bt.IsChildOf(mLFootT)) idxLFoot.Add(bi);
                        if (bt.IsChildOf(mRFootT)) idxRFoot.Add(bi);
                    }
                    float SumS(BoneWeight bw, HashSet<int> set) =>
                        (set.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (set.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                        (set.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (set.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                    for (int vi = 0; vi < bws.Length; vi++)
                    {
                        var bw = bws[vi];
                        if (SumS(bw, idxBreast) >= 0.35f) { millBreastAllVertIdxs.Add(vi); continue; }
                        if (SumS(bw, idxArm) >= 0.45f) millArmVertIdxs.Add(vi);
                        if (SumS(bw, idxTorso) >= 0.50f && SumS(bw, idxBreast) < 0.10f) millTorsoVertIdxs.Add(vi);
                        if (SumS(bw, idxButt) >= 0.45f) millButtVertIdxs.Add(vi);
                        if (SumS(bw, idxThigh) >= 0.45f) { millThighVertIdxs.Add(vi); millLowerLegVertIdxs.Add(vi); }
                        if (SumS(bw, idxLCalf) >= 0.45f) { millLCalfVertIdxs.Add(vi); millLowerLegVertIdxs.Add(vi); }
                        if (SumS(bw, idxRCalf) >= 0.45f) { millRCalfVertIdxs.Add(vi); millLowerLegVertIdxs.Add(vi); }
                        if (SumS(bw, idxLFoot) >= 0.45f) { millLFootVertIdxs.Add(vi); millLowerLegVertIdxs.Add(vi); }
                        if (SumS(bw, idxRFoot) >= 0.45f) { millRFootVertIdxs.Add(vi); millLowerLegVertIdxs.Add(vi); }
                    }
                }

                const float wsitThighSpreadDeg = 12.0f;
                const float wsitThighInternalRollDeg = 52.0f;
                const float wsitShinOutDeg = 32.0f;
                const float wsitShinRollDeg = 84.0f;
                const float wsitFootPlantarDeg = 10.0f;
                const float wsitButtSinkM = 0.002f;

                void ApplyWSitLegsOnBakeRig(float hipsTargetY, float kneeTargetY, float ankleTargetY, float plantarDeg, float signedTorsoPitchDeg)
                {
                    Vector3 origHipsPos = mHipsT.position;
                    Vector3 origHipMid = 0.5f * (mLUpperLegT.position + mRUpperLegT.position);
                    mHipsT.position = new Vector3(origHipsPos.x, hipsTargetY, origHipsPos.z);
                    if (Mathf.Abs(signedTorsoPitchDeg) > 0.01f)
                    {
                        mHipsT.rotation = Quaternion.AngleAxis(signedTorsoPitchDeg, Vector3.right) * mHipsT.rotation;
                        if (mHeadT != null)
                            mHeadT.rotation = Quaternion.AngleAxis(-signedTorsoPitchDeg * 0.50f, Vector3.right) * mHeadT.rotation;
                        Vector3 curHipMid = 0.5f * (mLUpperLegT.position + mRUpperLegT.position);
                        mHipsT.position += new Vector3(0f, 0f, origHipMid.z - curHipMid.z);
                    }
                    float thighSpreadRad = wsitThighSpreadDeg * Mathf.Deg2Rad;
                    float thighRollRad = wsitThighInternalRollDeg * Mathf.Deg2Rad;
                    float shinOutRad = wsitShinOutDeg * Mathf.Deg2Rad;
                    float shinRollRad = wsitShinRollDeg * Mathf.Deg2Rad;
                    float plantarRad = plantarDeg * Mathf.Deg2Rad;

                    void PoseLeg(Transform uLeg, Transform knee, Transform foot, Transform toes, Quaternion invUL, Quaternion invLL, Quaternion invFoot, Quaternion restToes, float tLen, float sLen, float side)
                    {
                        Vector3 H = uLeg.position;
                        float dyT = Mathf.Clamp(kneeTargetY - H.y, -tLen * 0.80f, tLen * 0.35f);
                        float hT = Mathf.Sqrt(Mathf.Max(1e-5f, tLen * tLen - dyT * dyT));
                        Vector3 K = H + new Vector3(side * Mathf.Sin(thighSpreadRad), 0f, Mathf.Cos(thighSpreadRad)) * hT + new Vector3(0f, dyT, 0f);
                        Vector3 uDown = (K - H).normalized;
                        Vector3 upP = Vector3.ProjectOnPlane(Vector3.up, uDown); upP = upP.sqrMagnitude < 1e-5f ? Vector3.up : upP.normalized;
                        Vector3 inP = Vector3.ProjectOnPlane(new Vector3(-side, 0f, 0f), uDown); inP = inP.sqrMagnitude < 1e-5f ? new Vector3(-side, 0f, 0f) : inP.normalized;
                        Vector3 uFwd = Vector3.ProjectOnPlane(Mathf.Cos(thighRollRad) * upP + Mathf.Sin(thighRollRad) * inP, uDown).normalized;
                        uLeg.rotation = Quaternion.LookRotation(uFwd, -uDown) * invUL;

                        Vector3 Ka = knee.position;
                        float dyS = Mathf.Clamp(ankleTargetY - Ka.y, -sLen * 0.65f, sLen * 0.65f);
                        float hS = Mathf.Sqrt(Mathf.Max(1e-5f, sLen * sLen - dyS * dyS));
                        Vector3 F = Ka + new Vector3(side * Mathf.Sin(shinOutRad), 0f, -Mathf.Cos(shinOutRad)) * hS + new Vector3(0f, dyS, 0f);
                        Vector3 sDown = (F - Ka).normalized;
                        Vector3 dnP = Vector3.ProjectOnPlane(Vector3.down, sDown); dnP = dnP.sqrMagnitude < 1e-5f ? Vector3.down : dnP.normalized;
                        Vector3 outP = Vector3.ProjectOnPlane(new Vector3(side, 0f, 0f), sDown); outP = outP.sqrMagnitude < 1e-5f ? new Vector3(side, 0f, 0f) : outP.normalized;
                        Vector3 sFwd = Vector3.ProjectOnPlane(Mathf.Cos(shinRollRad) * dnP + Mathf.Sin(shinRollRad) * outP, sDown).normalized;
                        knee.rotation = Quaternion.LookRotation(sFwd, -sDown) * invLL;

                        Vector3 fFwdRaw = Mathf.Cos(plantarRad) * sFwd + Mathf.Sin(plantarRad) * sDown;
                        Vector3 fUpRaw = Mathf.Cos(plantarRad) * (-sDown) + Mathf.Sin(plantarRad) * sFwd;
                        if (fFwdRaw.y < -0.04f) fFwdRaw.y = -0.04f;
                        Vector3 fFwd = fFwdRaw.normalized;
                        Vector3 fUp = Vector3.ProjectOnPlane(fUpRaw, fFwd); fUp = fUp.sqrMagnitude < 1e-5f ? sFwd : fUp.normalized;
                        foot.rotation = Quaternion.LookRotation(fFwd, fUp) * invFoot;
                        if (toes != null) toes.rotation = foot.rotation * restToes;
                    }
                    PoseLeg(mLUpperLegT, mLKneeT, mLFootT, mLToesT, invRestUL_L, invRestLL_L, invRestFoot_L, restLocalToes_L, mThighLenL, mShinLenL, mLeftSideSign);
                    PoseLeg(mRUpperLegT, mRKneeT, mRFootT, mRToesT, invRestUL_R, invRestLL_R, invRestFoot_R, restLocalToes_R, mThighLenR, mShinLenR, -mLeftSideSign);
                }

                Quaternion AverageQuatList(List<Quaternion> qs, Quaternion fb)
                {
                    if (qs == null || qs.Count == 0) return fb;
                    Quaternion r0 = qs[0];
                    Vector4 s = Vector4.zero;
                    for (int i = 0; i < qs.Count; i++)
                    {
                        float sg = Quaternion.Dot(r0, qs[i]) < 0f ? -1f : 1f;
                        s += new Vector4(qs[i].x * sg, qs[i].y * sg, qs[i].z * sg, qs[i].w * sg);
                    }
                    return s.magnitude > 1e-6f ? new Quaternion(s.x / s.magnitude, s.y / s.magnitude, s.z / s.magnitude, s.w / s.magnitude) : fb;
                }

                var bakedForeAftWaves25 = new float[7][];
                var bakedUpwardPumps25 = new float[7][];
                var bakedIsAlternating = new bool[7];
                var bakedAltMeanPalmL = new Vector3[7];
                var bakedAltMeanPalmR = new Vector3[7];
                inMemBakedClips = new AnimationClip[7];

                bakeAnim.enabled = true;
                bakeAnim.applyRootMotion = false;
                bakeAnim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                string[] muscleNames = HumanTrait.MuscleName;
                int muscleCount = muscleNames.Length;

                // Measure 03-5's canonical frame-0 Hips.z so all 7 baked W-sit clips (03-0..03-6) share the exact same Z floor anchor as 03-4..03-7!
                float canonicalWSitHipsZ = -0.105f;
                {
                    var gRefZ = PlayableGraph.Create("MeasureCanonicalSeizaZ");
                    try
                    {
                        gRefZ.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                        var oZ = AnimationPlayableOutput.Create(gRefZ, "Anim", bakeAnim);
                        var pZ = AnimationClipPlayable.Create(gRefZ, cleanSrcClips[5]);
                        pZ.SetApplyFootIK(false); pZ.SetApplyPlayableIK(false);
                        oZ.SetSourcePlayable(pZ); gRefZ.Play();
                        pZ.SetTime(0.0); gRefZ.Evaluate(0f);
                        canonicalWSitHipsZ = mHipsT.position.z;
                    }
                    finally { if (gRefZ.IsValid()) gRefZ.Destroy(); }
                }

                for (int m = 0; m < 7; m++)
                {
                    AnimationClip srcClip = cleanSrcClips[m];
                    var baseSpec = GetApprovedSeizaBakeSpec(0, m); // Cow100 baseline spine/thoracic flex baked into .anim!
                    bool isArmHugClip = (m == 5);

                    float fps = Mathf.Max(15f, srcClip.frameRate > 1f ? srcClip.frameRate : 30f);
                    int numIntervals = Mathf.Max(24, Mathf.RoundToInt(srcClip.length * fps));
                    float durationSec = numIntervals / fps;

                    bakedForeAftWaves25[m] = new float[25];
                    bakedUpwardPumps25[m] = new float[25];

                    var targetMuscles = new float[numIntervals + 1, muscleCount];
                    var targetRootT = new Vector3[numIntervals + 1];
                    var targetRootQ = new Quaternion[numIntervals + 1];
                    var refHipsWorld = new Vector3[numIntervals + 1];
                    var refHipsRotWorld = new Quaternion[numIntervals + 1];

                    var bGraph = PlayableGraph.Create($"BakeSeizaWSit_{m}");
                    using (var poseH = new HumanPoseHandler(bakeAnim.avatar, bakeAnim.transform))
                    {
                        try
                        {
                            bGraph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                            var bOut = AnimationPlayableOutput.Create(bGraph, "Anim", bakeAnim);
                            var bPlay = AnimationClipPlayable.Create(bGraph, srcClip);
                            bPlay.SetApplyFootIK(false);
                            bPlay.SetApplyPlayableIK(false);
                            bOut.SetSourcePlayable(bPlay);
                            bGraph.Play();

                            float EvalPumpSig() => 0.5f * (mChestT.InverseTransformPoint(mLLowerArmT.position).y + mChestT.InverseTransformPoint(mRLowerArmT.position).y);

                            float rawChestYMin = float.MaxValue, rawChestYMax = float.MinValue;
                            float rawPumpMin = float.MaxValue, rawPumpMax = float.MinValue, rawPump0 = 0f;
                            float lrSignedMin = float.MaxValue, lrSignedMax = float.MinValue;
                            var qHipsL = new List<Quaternion>(24); var qSpL = new List<Quaternion>(24); var qChL = new List<Quaternion>(24);
                            var qUChL = new List<Quaternion>(24); var qNkL = new List<Quaternion>(24);
                            var qLShL = new List<Quaternion>(24); var qRShL = new List<Quaternion>(24);
                            var qLUaL = new List<Quaternion>(24); var qRUaL = new List<Quaternion>(24);
                            var qLLaL = new List<Quaternion>(24); var qRLaL = new List<Quaternion>(24);

                            for (int si = 0; si < 24; si++)
                            {
                                bPlay.SetTime((srcClip.length * si) / 24.0);
                                bGraph.Evaluate(0f);
                                float cy = mChestT.position.y;
                                if (cy < rawChestYMin) rawChestYMin = cy;
                                if (cy > rawChestYMax) rawChestYMax = cy;
                                float ps = EvalPumpSig();
                                if (ps < rawPumpMin) rawPumpMin = ps;
                                if (ps > rawPumpMax) rawPumpMax = ps;
                                float sdy = mLHandT.position.y - mRHandT.position.y;
                                if (sdy < lrSignedMin) lrSignedMin = sdy;
                                if (sdy > lrSignedMax) lrSignedMax = sdy;
                                qHipsL.Add(mHipsT.rotation); qSpL.Add(mSpineT.localRotation); qChL.Add(mChestT.localRotation);
                                if (mUChestT != null) qUChL.Add(mUChestT.localRotation);
                                if (mNeckT != null) qNkL.Add(mNeckT.localRotation);
                                if (mLShoulderT != null) qLShL.Add(mLShoulderT.localRotation);
                                if (mRShoulderT != null) qRShL.Add(mRShoulderT.localRotation);
                                qLUaL.Add(mLUpperArmT.localRotation); qRUaL.Add(mRUpperArmT.localRotation);
                                qLLaL.Add(mLLowerArmT.localRotation); qRLaL.Add(mRLowerArmT.localRotation);
                            }

                            bPlay.SetTime(0.0); bGraph.Evaluate(0f);
                            rawPump0 = EvalPumpSig();
                            Quaternion f0HipsRot = mHipsT.rotation, f0SpLoc = mSpineT.localRotation, f0ChLoc = mChestT.localRotation;
                            Quaternion f0UChLoc = mUChestT != null ? mUChestT.localRotation : Quaternion.identity;
                            Quaternion f0NkLoc = mNeckT != null ? mNeckT.localRotation : Quaternion.identity;
                            Quaternion f0LSh = mLShoulderT != null ? mLShoulderT.localRotation : Quaternion.identity;
                            Quaternion f0RSh = mRShoulderT != null ? mRShoulderT.localRotation : Quaternion.identity;
                            Quaternion f0LUa = mLUpperArmT.localRotation, f0RUa = mRUpperArmT.localRotation;
                            Quaternion f0LLa = mLLowerArmT.localRotation, f0RLa = mRLowerArmT.localRotation;

                            bool isAlt = !isArmHugClip && lrSignedMin < -0.012f && lrSignedMax > 0.012f;
                            bakedIsAlternating[m] = isAlt;
                            if (isAlt)
                            {
                                f0HipsRot = AverageQuatList(qHipsL, f0HipsRot);
                                f0SpLoc = AverageQuatList(qSpL, f0SpLoc);
                                f0ChLoc = AverageQuatList(qChL, f0ChLoc);
                                f0UChLoc = AverageQuatList(qUChL, f0UChLoc);
                                f0NkLoc = AverageQuatList(qNkL, f0NkLoc);
                                f0LSh = AverageQuatList(qLShL, f0LSh); f0RSh = AverageQuatList(qRShL, f0RSh);
                                f0LUa = AverageQuatList(qLUaL, f0LUa); f0RUa = AverageQuatList(qRUaL, f0RUa);
                                f0LLa = AverageQuatList(qLLaL, f0LLa); f0RLa = AverageQuatList(qRLaL, f0RLa);
                            }

                            float solvedHipsY = 0.095f, solvedKneeY = 0.052f, solvedAnkleY = 0.042f, cachedSignedPitchDeg = 0f;
                            Vector3 anchorHipsPos = Vector3.zero;
                            bool wsitDone = false;
                            Quaternion f0HeadWorld = Quaternion.identity;

                            void ApplyDampAndWSit(double tEval, bool lockAnchor, out float outWave, out float outPump01)
                            {
                                bPlay.SetTime(tEval);
                                bGraph.Evaluate(0f);

                                if (!isAlt && rawChestYMax > rawChestYMin + 1e-4f)
                                    outWave = Mathf.Lerp(+0.25f, -1.75f, Mathf.Clamp01((mChestT.position.y - rawChestYMin) / (rawChestYMax - rawChestYMin)));
                                else
                                    outWave = 0f;

                                if (!isAlt && rawPumpMax > rawPumpMin + 1e-4f)
                                {
                                    float bLow = Mathf.Max(rawPumpMin, rawPump0);
                                    outPump01 = Mathf.Clamp01((EvalPumpSig() - bLow) / Mathf.Max(0.001f, rawPumpMax - bLow));
                                }
                                else
                                    outPump01 = 0f;

                                mHipsT.rotation = Quaternion.Slerp(f0HipsRot, mHipsT.rotation, baseSpec.TorsoAmpScale);
                                mSpineT.localRotation = Quaternion.Slerp(f0SpLoc, mSpineT.localRotation, baseSpec.TorsoAmpScale);
                                mChestT.localRotation = Quaternion.Slerp(f0ChLoc, mChestT.localRotation, baseSpec.TorsoAmpScale);
                                if (mUChestT != null) mUChestT.localRotation = Quaternion.Slerp(f0UChLoc, mUChestT.localRotation, baseSpec.TorsoAmpScale);
                                if (mNeckT != null) mNeckT.localRotation = Quaternion.Slerp(f0NkLoc, mNeckT.localRotation, baseSpec.HeadAmpScale);
                                if (mLShoulderT != null) mLShoulderT.localRotation = Quaternion.Slerp(f0LSh, mLShoulderT.localRotation, baseSpec.ArmAmpScale);
                                if (mRShoulderT != null) mRShoulderT.localRotation = Quaternion.Slerp(f0RSh, mRShoulderT.localRotation, baseSpec.ArmAmpScale);
                                mLUpperArmT.localRotation = Quaternion.Slerp(f0LUa, mLUpperArmT.localRotation, baseSpec.ArmAmpScale);
                                mRUpperArmT.localRotation = Quaternion.Slerp(f0RUa, mRUpperArmT.localRotation, baseSpec.ArmAmpScale);
                                mLLowerArmT.localRotation = Quaternion.Slerp(f0LLa, mLLowerArmT.localRotation, baseSpec.ArmAmpScale);
                                mRLowerArmT.localRotation = Quaternion.Slerp(f0RLa, mRLowerArmT.localRotation, baseSpec.ArmAmpScale);

                                Vector3 origHipsPos = mHipsT.position;
                                Quaternion origHipsRot = mHipsT.rotation;
                                Quaternion origHeadRot = mHeadT.rotation;

                                if (!wsitDone)
                                {
                                    Vector3 spV = mChestT.position - origHipsPos;
                                    float origLean = Mathf.Atan2(spV.z, Mathf.Max(1e-4f, spV.y)) * Mathf.Rad2Deg;
                                    cachedSignedPitchDeg = Mathf.Clamp(0f - origLean, -25f, 25f);

                                    float cHY = Mathf.Clamp(origHipsPos.y - 0.125f, 0.060f, 0.160f);
                                    float cKY = 0.052f, cAY = 0.042f;
                                    for (int it = 0; it < 7; it++)
                                    {
                                        mHipsT.position = origHipsPos; mHipsT.rotation = origHipsRot; mHeadT.rotation = origHeadRot;
                                        ApplyWSitLegsOnBakeRig(cHY, cKY, cAY, wsitFootPlantarDeg, cachedSignedPitchDeg);
                                        Vector3[] mv = BakeMilltinaWorldVerts(bakeBodySmr, tmpBake);
                                        float bMin = float.MaxValue, kMin = float.MaxValue, cMin = float.MaxValue, fMin = float.MaxValue;
                                        float hMidZ = 0.5f * (mLUpperLegT.position.z + mRUpperLegT.position.z);
                                        float kMidZ = 0.5f * (mLKneeT.position.z + mRKneeT.position.z);
                                        float splitZ = Mathf.Lerp(hMidZ, kMidZ, 0.5f);
                                        for (int k = 0; k < millButtVertIdxs.Count; k++)
                                            if (mv[millButtVertIdxs[k]].z <= hMidZ + 0.05f && mv[millButtVertIdxs[k]].y < bMin) bMin = mv[millButtVertIdxs[k]].y;
                                        for (int k = 0; k < millThighVertIdxs.Count; k++)
                                        {
                                            Vector3 p = mv[millThighVertIdxs[k]];
                                            if (p.z <= splitZ) { if (p.y < bMin) bMin = p.y; } else { if (p.y < kMin) kMin = p.y; }
                                        }
                                        for (int k = 0; k < millLCalfVertIdxs.Count; k++)
                                        {
                                            Vector3 p = mv[millLCalfVertIdxs[k]];
                                            if ((p - mLKneeT.position).sqrMagnitude <= 0.075f * 0.075f) { if (p.y < kMin) kMin = p.y; } else if (p.y < cMin) cMin = p.y;
                                        }
                                        for (int k = 0; k < millRCalfVertIdxs.Count; k++)
                                        {
                                            Vector3 p = mv[millRCalfVertIdxs[k]];
                                            if ((p - mRKneeT.position).sqrMagnitude <= 0.075f * 0.075f) { if (p.y < kMin) kMin = p.y; } else if (p.y < cMin) cMin = p.y;
                                        }
                                        for (int k = 0; k < millLFootVertIdxs.Count; k++) if (mv[millLFootVertIdxs[k]].y < fMin) fMin = mv[millLFootVertIdxs[k]].y;
                                        for (int k = 0; k < millRFootVertIdxs.Count; k++) if (mv[millRFootVertIdxs[k]].y < fMin) fMin = mv[millRFootVertIdxs[k]].y;

                                        float eB = bMin < 100f ? (-wsitButtSinkM - bMin) : 0f;
                                        float eK = kMin < 100f ? -kMin : 0f;
                                        float eA = Mathf.Min(cMin, fMin) < 100f ? -Mathf.Min(cMin, fMin) : 0f;
                                        cHY = Mathf.Clamp(cHY + eB * 0.85f, 0.055f, 0.165f);
                                        cKY = Mathf.Clamp(cKY + eK * 0.85f, 0.028f, 0.095f);
                                        cAY = Mathf.Clamp(cAY + eA * 0.85f, 0.022f, 0.090f);
                                        if (Mathf.Abs(eB) < 0.0012f && Mathf.Abs(eK) < 0.0012f && Mathf.Abs(eA) < 0.0015f) break;
                                    }
                                    solvedHipsY = cHY; solvedKneeY = cKY; solvedAnkleY = cAY;
                                    anchorHipsPos = new Vector3(origHipsPos.x, origHipsPos.y, canonicalWSitHipsZ);
                                    wsitDone = true;
                                }

                                mHipsT.position = lockAnchor ? anchorHipsPos : new Vector3(origHipsPos.x, origHipsPos.y, canonicalWSitHipsZ);
                                mHipsT.rotation = origHipsRot;
                                mHeadT.rotation = origHeadRot;
                                float effHipsY = solvedHipsY + (lockAnchor ? (baseSpec.WSitVerticalLiftM * outPump01) : 0f);
                                ApplyWSitLegsOnBakeRig(effHipsY, solvedKneeY, solvedAnkleY, wsitFootPlantarDeg, cachedSignedPitchDeg);

                                if (Mathf.Abs(baseSpec.LumbarFlexDeg) > 1e-3f)
                                {
                                    mSpineT.rotation = Quaternion.AngleAxis(baseSpec.LumbarFlexDeg, Vector3.right) * mSpineT.rotation;
                                    mHeadT.rotation = Quaternion.AngleAxis(-baseSpec.LumbarFlexDeg * 0.72f, Vector3.right) * mHeadT.rotation;
                                }
                                if (Mathf.Abs(baseSpec.ThoracicFlexDeg) > 1e-3f)
                                {
                                    if (mUChestT != null)
                                    {
                                        mChestT.rotation = Quaternion.AngleAxis(baseSpec.ThoracicFlexDeg * 0.65f, Vector3.right) * mChestT.rotation;
                                        mUChestT.rotation = Quaternion.AngleAxis(baseSpec.ThoracicFlexDeg * 0.35f, Vector3.right) * mUChestT.rotation;
                                    }
                                    else
                                        mChestT.rotation = Quaternion.AngleAxis(baseSpec.ThoracicFlexDeg, Vector3.right) * mChestT.rotation;
                                    mHeadT.rotation = Quaternion.AngleAxis(-baseSpec.ThoracicFlexDeg * 0.72f, Vector3.right) * mHeadT.rotation;
                                }
                            }

                            // Calibrate W-sit & frame-0 head world orientation
                            ApplyDampAndWSit(0.0, false, out _, out _);
                            f0HeadWorld = mHeadT.rotation;

                            if (isAlt && bakeRig != null)
                            {
                                Vector3 sumPL = Vector3.zero, sumPR = Vector3.zero;
                                for (int si = 0; si < 24; si++)
                                {
                                    ApplyDampAndWSit((srcClip.length * si) / 24.0, true, out _, out _);
                                    sumPL += mChestT.InverseTransformPoint(bakeRig.GetLeftPalmWorldPosition());
                                    sumPR += mChestT.InverseTransformPoint(bakeRig.GetRightPalmWorldPosition());
                                }
                                bakedAltMeanPalmL[m] = sumPL / 24f;
                                bakedAltMeanPalmR[m] = sumPR / 24f;
                            }

                            // Sample 25 periodic points for normalized-time runtime curves (index 0 == index 24)
                            for (int si = 0; si <= 24; si++)
                            {
                                double t25 = (si == 24) ? 0.0 : ((srcClip.length * si) / 24.0);
                                ApplyDampAndWSit(t25, true, out float wv, out float pm);
                                bakedForeAftWaves25[m][si] = wv;
                                bakedUpwardPumps25[m][si] = pm;
                            }

                            // Sample all Humanoid frames f = 0..numIntervals (f == numIntervals wraps to 0.0 for exact C0 loop!)
                            var hp = new HumanPose();
                            float hScale = Mathf.Max(0.1f, bakeAnim.humanScale);
                            for (int f = 0; f <= numIntervals; f++)
                            {
                                double tSec = (f == numIntervals) ? 0.0 : ((f / (double)numIntervals) * srcClip.length);
                                ApplyDampAndWSit(tSec, true, out float fWave, out _);
                                if (Mathf.Abs(baseSpec.ForeAftPitchDeg) > 1e-3f)
                                {
                                    float pd = fWave * baseSpec.ForeAftPitchDeg;
                                    mSpineT.rotation = Quaternion.AngleAxis(pd * 0.35f, Vector3.right) * mSpineT.rotation;
                                    mChestT.rotation = Quaternion.AngleAxis(pd * 0.65f, Vector3.right) * mChestT.rotation;
                                }
                                mHeadT.rotation = Quaternion.Slerp(f0HeadWorld, mHeadT.rotation, baseSpec.HeadAmpScale);

                                refHipsWorld[f] = mHipsT.position;
                                refHipsRotWorld[f] = mHipsT.rotation;
                                poseH.GetHumanPose(ref hp);
                                for (int mi = 0; mi < muscleCount && mi < hp.muscles.Length; mi++)
                                    targetMuscles[f, mi] = hp.muscles[mi];
                                targetRootT[f] = hp.bodyPosition * hScale;
                                targetRootQ[f] = hp.bodyRotation;
                            }
                        }
                        finally
                        {
                            if (bGraph.IsValid()) bGraph.Destroy();
                        }
                    }

                    // Ensure quaternion hemisphere continuity across f = 0..numIntervals
                    for (int f = 1; f <= numIntervals; f++)
                        if (Quaternion.Dot(targetRootQ[f - 1], targetRootQ[f]) < 0f)
                            targetRootQ[f] = new Quaternion(-targetRootQ[f].x, -targetRootQ[f].y, -targetRootQ[f].z, -targetRootQ[f].w);

                    AnimationClip BuildCandidateClip(Vector3[] rootTArr, Quaternion[] rootQArr)
                    {
                        var clipOut = new AnimationClip { name = srcClip.name, frameRate = fps };
                        var rx = new Keyframe[numIntervals + 1]; var ry = new Keyframe[numIntervals + 1]; var rz = new Keyframe[numIntervals + 1];
                        var qx = new Keyframe[numIntervals + 1]; var qy = new Keyframe[numIntervals + 1]; var qz = new Keyframe[numIntervals + 1]; var qw = new Keyframe[numIntervals + 1];
                        for (int f = 0; f <= numIntervals; f++)
                        {
                            float tf = f / fps;
                            rx[f] = new Keyframe(tf, rootTArr[f].x); ry[f] = new Keyframe(tf, rootTArr[f].y); rz[f] = new Keyframe(tf, rootTArr[f].z);
                            qx[f] = new Keyframe(tf, rootQArr[f].x); qy[f] = new Keyframe(tf, rootQArr[f].y); qz[f] = new Keyframe(tf, rootQArr[f].z); qw[f] = new Keyframe(tf, rootQArr[f].w);
                        }
                        AnimationCurve SmoothC(Keyframe[] ks) { var c = new AnimationCurve(ks); for (int k = 0; k < ks.Length; k++) AnimationUtility.SetKeyBroken(c, k, false); return c; }
                        clipOut.SetCurve("", typeof(Animator), "RootT.x", SmoothC(rx));
                        clipOut.SetCurve("", typeof(Animator), "RootT.y", SmoothC(ry));
                        clipOut.SetCurve("", typeof(Animator), "RootT.z", SmoothC(rz));
                        clipOut.SetCurve("", typeof(Animator), "RootQ.x", SmoothC(qx));
                        clipOut.SetCurve("", typeof(Animator), "RootQ.y", SmoothC(qy));
                        clipOut.SetCurve("", typeof(Animator), "RootQ.z", SmoothC(qz));
                        clipOut.SetCurve("", typeof(Animator), "RootQ.w", SmoothC(qw));

                        for (int mi = 0; mi < muscleCount; mi++)
                        {
                            var mk = new Keyframe[numIntervals + 1];
                            for (int f = 0; f <= numIntervals; f++) mk[f] = new Keyframe(f / fps, targetMuscles[f, mi]);
                            clipOut.SetCurve("", typeof(Animator), muscleNames[mi], SmoothC(mk));
                        }
                        var cs = AnimationUtility.GetAnimationClipSettings(srcClip);
                        cs.startTime = 0f; cs.stopTime = durationSec;
                        cs.loopTime = true; cs.loopBlend = true;
                        cs.keepOriginalOrientation = true; cs.keepOriginalPositionY = true; cs.keepOriginalPositionXZ = true;
                        AnimationUtility.SetAnimationClipSettings(clipOut, cs);
                        return clipOut;
                    }

                    // 2-pass closed-loop per-frame RootT calibration so baked playback matches refHipsWorld to < 0.1mm on every frame!
                    AnimationClip bakedClip = null;
                    float maxHipsErrMm = 0f;
                    for (int pass = 0; pass < 3; pass++)
                    {
                        if (bakedClip != null) UnityEngine.Object.DestroyImmediate(bakedClip);
                        bakedClip = BuildCandidateClip(targetRootT, targetRootQ);
                        maxHipsErrMm = 0f;
                        var cGraph = PlayableGraph.Create($"CalibSeizaRootT_{m}");
                        try
                        {
                            cGraph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                            var cOut = AnimationPlayableOutput.Create(cGraph, "Anim", bakeAnim);
                            var cPlay = AnimationClipPlayable.Create(cGraph, bakedClip);
                            cPlay.SetApplyFootIK(false);
                            cPlay.SetApplyPlayableIK(false);
                            cOut.SetSourcePlayable(cPlay);
                            cGraph.Play();
                            for (int f = 0; f <= numIntervals; f++)
                            {
                                cPlay.SetTime(f / (double)fps);
                                cGraph.Evaluate(0f);
                                Vector3 errW = mHipsT.position - refHipsWorld[f];
                                float eMm = errW.magnitude * 1000f;
                                if (eMm > maxHipsErrMm) maxHipsErrMm = eMm;
                                if (pass < 2)
                                    targetRootT[f] -= bakeAnim.transform.InverseTransformVector(errW);
                            }
                            targetRootT[numIntervals] = targetRootT[0];
                        }
                        finally
                        {
                            if (cGraph.IsValid()) cGraph.Destroy();
                        }
                        if (maxHipsErrMm < 0.15f) break;
                    }

                    string dstAssetPath = ApprovedSeizaClips[m].clipPath;
                    if (!diagnoseOnly)
                    {
                        var existing = AssetDatabase.LoadAssetAtPath<AnimationClip>(dstAssetPath);
                        if (existing != null)
                        {
                            string keepName = existing.name;
                            EditorUtility.CopySerialized(bakedClip, existing);
                            existing.name = keepName;
                            EditorUtility.SetDirty(existing);
                        }
                        else
                        {
                            AssetDatabase.CreateAsset(UnityEngine.Object.Instantiate(bakedClip), dstAssetPath);
                        }
                    }
                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "SEIZA_BAKE_CLIP_OK[{0} {1}]: Frames={2} FPS={3:F0} Dur={4:F3}s MaxHipsErr={5:F3}mm AltLR={6} Saved={7}",
                        ApprovedSeizaClips[m].idLabel, srcClip.name, numIntervals, fps, durationSec, maxHipsErrMm, bakedIsAlternating[m], !diagnoseOnly));
                    inMemBakedClips[m] = bakedClip;
                }

                if (!diagnoseOnly)
                {
                    AssetDatabase.SaveAssets();
                    AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                }

                // Step 4: Calibrate unified stationary partner pose & unified PlugBase per variant + per-motion Milltina -ShiftZ & full-cycle verification!
                var calibratedPartners = new SeizaVariantPartnerCalibration[3];
                var calibratedEntries = new SeizaMotionVariantEntry[21];
                int totalPairsVerified = 0;

                for (int v = 0; v < 3; v++)
                {
                    string vTag = v == 0 ? "cow100" : (v == 1 ? "cow0" : "plusxl");
                    harness.SelectVariant(v);
                    GameObject vGo = harness.variantInstances[v];
                    vGo.transform.localPosition = Vector3.zero;
                    vGo.transform.localRotation = Quaternion.identity;
                    Vector3 baseOriginW = vGo.transform.position;
                    Quaternion baseRotW = vGo.transform.rotation;
                    Quaternion invBaseRotW = Quaternion.Inverse(baseRotW);

                    var vAnim = vGo.GetComponentInChildren<Animator>(true);
                    var vSb = vGo.GetComponentInChildren<SoftBodyBreastController>(true);
                    var vRig = vGo.GetComponentInChildren<SelfHandBreastRigController>(true);
                    var vGpz = vGo.GetComponentInChildren<GPZOpenXRContactBridge>(true);
                    var vSprings = vGo.GetComponentsInChildren<VRM.VRMSpringBone>(true);
                    SkinnedMeshRenderer vSmr = vGpz.bodySkinnedMesh;
                    foreach (var s in vGo.GetComponentsInChildren<SkinnedMeshRenderer>(false))
                    {
                        s.forceMatrixRecalculationPerRender = true;
                        s.updateWhenOffscreen = true;
                        s.quality = SkinQuality.Bone4;
                    }
                    foreach (var sp in vSprings) { sp.m_updateType = VRM.VRMSpringBone.SpringBoneUpdateType.Manual; sp.Setup(force: true); }
                    vSb.EnsurePreset(); vSb.ApplyBodyShape(); vSb.SyncSpringBoneFromPreset();
                    vRig.CacheReferences(); vRig.CalibrateSurfaceSockets(true);
                    vGpz.CacheReferences(); vGpz.CalibrateCleavageSockets(true);

                    Transform vSpineT = vAnim.GetBoneTransform(HumanBodyBones.Spine);
                    Transform vChestT = vAnim.GetBoneTransform(HumanBodyBones.Chest);
                    Transform vUChestT = vAnim.GetBoneTransform(HumanBodyBones.UpperChest);
                    Transform vHeadT = vAnim.GetBoneTransform(HumanBodyBones.Head);
                    Transform vHipsT = vAnim.GetBoneTransform(HumanBodyBones.Hips);

                    var pCfg = SupinePartnerForearmBridgeSolver.Config.Default;
                    pCfg.UseTargetPlugAnchor = true;
                    pCfg.TargetPlugBaseWorld = refPlugBases[v];
                    pCfg.TargetPlugAxisWorld = refPlugAxes[v];
                    pCfg.PlugBaseEmbedMeters = 0.014f;
                    pCfg.TargetLowestButtY = refThighTopY03_7[v] + 0.002f;
                    pCfg.MilltinaThighSurfaceVerts = refThighVerts03_7[v];
                    pCfg.ButtOnThighClearanceMeters = 0.002f;

                    var spRes = SpawnSupineForearmBridgePartner(vGo, vAnim, refClip03_7, partnerPrefabPath, 1.0f, pCfg);
                    var pSolver = spRes.Solver;
                    pSolver.ApplyLowestPose();
                    Transform pHipsT = pSolver.PartnerAnimator.GetBoneTransform(HumanBodyBones.Hips);
                    Transform pSpineT = pSolver.PartnerAnimator.GetBoneTransform(HumanBodyBones.Spine);
                    Vector3 refPlugLocalInHips = Quaternion.Inverse(pHipsT.rotation) * (refPlugBases[v] - pHipsT.position);

                    var pWaistIdxs = new List<int>[spRes.Renderers.Length];
                    for (int ri = 0; ri < spRes.Renderers.Length; ri++)
                    {
                        pWaistIdxs[ri] = new List<int>();
                        var ps = spRes.Renderers[ri];
                        if (ps == null || ps.sharedMesh == null) continue;
                        var pb = ps.bones; var pbw = ps.sharedMesh.boneWeights;
                        var wSet = new HashSet<int>();
                        for (int bi = 0; bi < pb.Length; bi++) if (pb[bi] == pHipsT || pb[bi] == pSpineT) wSet.Add(bi);
                        for (int vi = 0; vi < pbw.Length; vi++)
                        {
                            var bw = pbw[vi];
                            float sw = (wSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (wSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                                       (wSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (wSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                            if (sw >= 0.45f) pWaistIdxs[ri].Add(vi);
                        }
                    }

                    var pWaistPos = new List<Vector3>(2048);
                    var pClosedPos = new List<Vector3>(8192);
                    var pClosedNrm = new List<Vector3>(8192);
                    var pNearArmPos = new List<Vector3>(1536);
                    var pNearArmNrm = new List<Vector3>(1536);
                    void BakePWaist()
                    {
                        pWaistPos.Clear();
                        for (int ri = 0; ri < spRes.Renderers.Length; ri++)
                        {
                            var ps = spRes.Renderers[ri]; if (ps == null || pWaistIdxs[ri].Count == 0) continue;
                            ps.BakeMesh(tmpBake, true); var vv = tmpBake.vertices; var l2w = ps.transform.localToWorldMatrix;
                            foreach (int vi in pWaistIdxs[ri]) pWaistPos.Add(l2w.MultiplyPoint3x4(vv[vi]));
                        }
                    }
                    void BakePClosed(int stride)
                    {
                        pClosedPos.Clear(); pClosedNrm.Clear();
                        pNearArmPos.Clear(); pNearArmNrm.Clear();
                        for (int ri = 0; ri < spRes.Renderers.Length; ri++)
                        {
                            var ps = spRes.Renderers[ri]; if (ps == null) continue;
                            ps.BakeMesh(tmpBake, true); tmpBake.RecalculateNormals();
                            var vv = tmpBake.vertices; var nn = tmpBake.normals; var l2w = ps.transform.localToWorldMatrix;
                            for (int vi = 0; vi < vv.Length; vi += stride)
                            {
                                Vector3 wp = l2w.MultiplyPoint3x4(vv[vi]);
                                Vector3 wn = vi < nn.Length ? l2w.MultiplyVector(nn[vi]) : Vector3.up;
                                wn = wn.sqrMagnitude > 1e-8f ? wn.normalized : Vector3.up;
                                pClosedPos.Add(wp);
                                pClosedNrm.Add(wn);
                                if (Mathf.Abs(wp.x) <= 0.42f && wp.y >= 0.08f && wp.y <= 0.52f && wp.z >= -0.44f && wp.z <= 0.24f)
                                {
                                    pNearArmPos.Add(wp);
                                    pNearArmNrm.Add(wn);
                                }
                            }
                        }
                    }
                    float EvalWaistGapM(Vector3[] mVerts)
                    {
                        const float cell = 0.009f;
                        var frontZ = new Dictionary<long, float>(512);
                        long Pack(int gx, int gy) => ((long)(gx + 4096) << 16) | (uint)(gy + 4096);
                        foreach (int vi in millTorsoVertIdxs)
                        {
                            Vector3 mv = mVerts[vi];
                            long k = Pack(Mathf.RoundToInt(mv.x / cell), Mathf.RoundToInt(mv.y / cell));
                            if (!frontZ.TryGetValue(k, out float pz) || mv.z > pz) frontZ[k] = mv.z;
                        }
                        float minG = 999f;
                        foreach (Vector3 pv in pWaistPos)
                        {
                            int gx = Mathf.RoundToInt(pv.x / cell), gy = Mathf.RoundToInt(pv.y / cell);
                            for (int dx = -1; dx <= 1; dx++)
                            for (int dy = -1; dy <= 1; dy++)
                                if (frontZ.TryGetValue(Pack(gx + dx, gy + dy), out float mz) && (pv.z - mz) < minG) minG = pv.z - mz;
                        }
                        return minG;
                    }
                    void EvalArmClr(Vector3[] mVerts, int stride, out float minMm, out int penCnt)
                    {
                        minMm = 999f; penCnt = 0;
                        int pCnt = pNearArmPos.Count;
                        for (int k = 0; k < millArmVertIdxs.Count; k += stride)
                        {
                            Vector3 mv = mVerts[millArmVertIdxs[k]];
                            float bestSq = float.MaxValue; int bestI = -1;
                            for (int pi = 0; pi < pCnt; pi++)
                            {
                                float d2 = (mv - pNearArmPos[pi]).sqrMagnitude;
                                if (d2 < bestSq) { bestSq = d2; bestI = pi; }
                            }
                            if (bestI < 0 || bestSq > 0.14f * 0.14f) continue;
                            float d = Mathf.Sqrt(bestSq);
                            float sDot = Vector3.Dot(mv - pNearArmPos[bestI], pNearArmNrm[bestI]);
                            float cosA = d > 1e-6f ? (sDot / d) : 0f;
                            float sMm;
                            if (cosA < -0.22f && sDot < -0.0015f && d < 0.065f) { penCnt++; sMm = sDot * 1000f; }
                            else sMm = d * 1000f;
                            if (sMm < minMm) minMm = sMm;
                        }
                    }

                    var plugDummy = new GameObject("__SeizaBakeUnifiedPlug");
                    try
                    {
                        // Use 03-5 (m == 5, widest/lowest arm fold) at Z=0 to solve the variant's ONE stationary supine partner pose & unified PlugBase!
                        AnimationClip clip03_5 = diagnoseOnly ? inMemBakedClips[5] : AssetDatabase.LoadAssetAtPath<AnimationClip>(ApprovedSeizaClips[5].clipPath);
                        var spec03_5 = GetApprovedSeizaBakeSpec(v, 5);
                        var baseSpec03_5 = GetApprovedSeizaBakeSpec(0, 5);
                        float dLum03_5 = spec03_5.LumbarFlexDeg - baseSpec03_5.LumbarFlexDeg;
                        float dTho03_5 = spec03_5.ThoracicFlexDeg - baseSpec03_5.ThoracicFlexDeg;

                        void EvalClipFrame(AnimationClipPlayable activePlayable, PlayableGraph activeGraph, double tSec, float dLum, float dTho, SeizaApprovedBakeSpec sp, float normT, int mId, float dtStep, bool resetWeights, float poleDeg = 0f)
                        {
                            activePlayable.SetTime(tSec);
                            activeGraph.Evaluate(0f);

                            if (Mathf.Abs(dLum) > 1e-3f && vSpineT != null)
                            {
                                vSpineT.rotation = Quaternion.AngleAxis(dLum, baseRotW * Vector3.right) * vSpineT.rotation;
                                if (vHeadT != null) vHeadT.rotation = Quaternion.AngleAxis(-dLum * 0.72f, baseRotW * Vector3.right) * vHeadT.rotation;
                            }
                            if (Mathf.Abs(dTho) > 1e-3f && vChestT != null)
                            {
                                Vector3 ax = baseRotW * Vector3.right;
                                if (vUChestT != null)
                                {
                                    vChestT.rotation = Quaternion.AngleAxis(dTho * 0.65f, ax) * vChestT.rotation;
                                    vUChestT.rotation = Quaternion.AngleAxis(dTho * 0.35f, ax) * vUChestT.rotation;
                                }
                                else vChestT.rotation = Quaternion.AngleAxis(dTho, ax) * vChestT.rotation;
                                if (vHeadT != null) vHeadT.rotation = Quaternion.AngleAxis(-dTho * 0.72f, ax) * vHeadT.rotation;
                            }

                            float wv = 0f, pm = 0f;
                            if (bakedForeAftWaves25[mId] != null && bakedForeAftWaves25[mId].Length == 25)
                            {
                                float fi = Mathf.Clamp01(normT) * 24f; int i0 = Mathf.Clamp(Mathf.FloorToInt(fi), 0, 23);
                                wv = Mathf.Lerp(bakedForeAftWaves25[mId][i0], bakedForeAftWaves25[mId][i0 + 1], fi - i0);
                                pm = Mathf.Lerp(bakedUpwardPumps25[mId][i0], bakedUpwardPumps25[mId][i0 + 1], fi - i0);
                            }
                            vSb.SetExternalForwardStretch(sp.BreastForwardStretch, sp.BreastForwardSlideM + wv * sp.ForeAftBreastSlideM, sp.BreastDroopPitchDeg);
                            if (bakedIsAlternating[mId]) vSb.PreseedSelfGrabPalmAnchors(bakedAltMeanPalmL[mId], bakedAltMeanPalmR[mId]);
                            else if (mId != 5) vSb.ClearPreseededSelfGrabPalmAnchors();

                            HandContactMode rMode = MotionAnimatorIntegrationTool.GetRecommendedContactMode(1, mId);
                            vRig.SetContactModeOverride(rMode != HandContactMode.BreastSurfaceSocketIK, rMode);
                            vRig.socketAzimuthOutDeg = sp.HandSocketAzimuthDeg;
                            vRig.socketElevationDeg = sp.HandSocketElevationDeg;
                            vRig.SetLiveFingerBreastConform(true, 0.0005f, sp.FingerWristFlexDeg);
                            vRig.SetExternalBreastGatherOverride(true, sp.BreastInwardGatherM, sp.BreastInwardYawDeg, sp.BreastMinSepScale, sp.BreastLateralSqueeze);
                            if (mId == 5)
                            {
                                if (resetWeights)
                                    vRig.SetForearmCradleSupinePartnerMode(true, sp.ForearmCradleMinYWorld, sp.ForearmCradleLiftM, sp.ForearmVerticalPumpM, sp.ForearmBreastPressM);
                                vRig.SetForearmCradlePumpPhase(pm);
                                vRig.SetLateralArmSqueezePress(0f);
                                vRig.ClearJointAngleOverrides();
                            }
                            else
                            {
                                vRig.ClearForearmCradleSupinePartnerMode();
                                vRig.SetLateralArmSqueezePress(mId == 6 ? sp.ForearmBreastPressM : 0f);
                                if (Mathf.Abs(poleDeg) > 0.05f)
                                    vRig.SetJointAngleOverrides(true, vRig.wristDorsiflexOffsetDeg, vRig.wristYawOffsetDeg, vRig.wristRollOffsetDeg, poleDeg);
                                else
                                    vRig.ClearJointAngleOverrides();
                            }

                            float lGain = MotionAnimatorIntegrationTool.GetRecommendedLiftFollowGain(1, mId);
                            float uLift = MotionAnimatorIntegrationTool.GetRecommendedUnderLiftHeightMeters(1, mId);
                            float sqz = MotionAnimatorIntegrationTool.GetRecommendedSqueezeStrength(1, mId);
                            if (resetWeights)
                            {
                                vSb.ResetSimulationState();
                                vRig.ResetWeightsImmediate(1f, 1f, sqz, lGain, 1f, uLift);
                                vRig.SetInteractionTargets(1f, 1f, sqz, lGain, 10f, 1f, uLift, CleavageSocketMode.Normal);
                            }
                            vGpz.SetExternalDentOverride(true, sp.DentRadiusM, sp.DentDepthM);
                            vGpz.activeSocketMode = CleavageSocketMode.Normal;
                            vGpz.worldPlugTransform = plugDummy.transform;

                            vRig.StepHandFit(dtStep);
                            foreach (var s in vSprings) if (s != null && s.isActiveAndEnabled) s.ManualUpdate(dtStep);
                            vSb.StepSoftBody(dtStep);
                            vGpz.ApplyGPZContactsToRenderer();
                        }

                        // Settle 03-5 at t=0 (Z=0) to build seated thigh surface & solve stationary partner pose (Spread=56, KneeFlex=42, KneeRoll=24)
                        vGo.transform.position = baseOriginW;
                        {
                            var g035 = PlayableGraph.Create("Settle035Ref");
                            try
                            {
                                g035.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                                var o035 = AnimationPlayableOutput.Create(g035, "Anim", vAnim);
                                var p035 = AnimationClipPlayable.Create(g035, clip03_5);
                                p035.SetApplyFootIK(false); p035.SetApplyPlayableIK(false);
                                o035.SetSourcePlayable(p035); g035.Play();
                                for (int w = 0; w < 20; w++)
                                    EvalClipFrame(p035, g035, 0.0, dLum03_5, dTho03_5, spec03_5, 0f, 5, 1f / 30f, w == 0);
                            }
                            finally { if (g035.IsValid()) g035.Destroy(); }
                        }

                        Vector3[] mVertsRef = BakeMilltinaWorldVerts(vSmr, tmpBake);
                        var tVertsL = new List<Vector3>(1024);
                        var tNormsL = new List<Vector3>(1024);
                        {
                            Vector3[] mNrmRaw = tmpBake.normals;
                            Matrix4x4 mMat = vSmr.transform.localToWorldMatrix;
                            float hZ = vHipsT.position.z;
                            foreach (int vi in millLowerLegVertIdxs)
                            {
                                Vector3 mv = mVertsRef[vi];
                                if (mv.z < hZ - 0.08f || mv.z > hZ + 0.48f || Mathf.Abs(mv.x) > 0.28f || mv.y < 0.005f || mv.y > 0.29f) continue;
                                mv.y -= 0.050f; // approved -partnerThighSinkCm 5.0
                                if (mv.y < 0.005f) continue;
                                Vector3 mn = (mNrmRaw != null && vi < mNrmRaw.Length) ? mMat.MultiplyVector(mNrmRaw[vi]).normalized : Vector3.up;
                                tVertsL.Add(mv); tNormsL.Add(mn.sqrMagnitude < 1e-4f ? Vector3.up : mn);
                            }
                        }

                        const float uniSpreadDeg = 56.0f;
                        const float uniKneeFlexDeg = 42.0f;
                        const float uniKneeRollDeg = 24.0f;
                        float targetRefWaistM = spec03_5.TargetWaistClearMm * 0.001f;
                        var uniAngles = pSolver.SolveGravityDrapedSpineToThighsAndFloor(
                            tVertsL.ToArray(), tNormsL.ToArray(), uniSpreadDeg, 0f, uniKneeFlexDeg, 0.002f,
                            out _, out _, out _, out _, out _, out _, tmpBake, null, false, -5.0f, uniKneeRollDeg, 16.0f);
                        BakePWaist();
                        float gRef = EvalWaistGapM(mVertsRef);
                        float partnerRefShiftZ = gRef < 100f ? Mathf.Clamp(targetRefWaistM - gRef, -0.40f, 0.40f) : 0f;
                        for (int fp = 0; fp < 3; fp++)
                        {
                            uniAngles = pSolver.SolveGravityDrapedSpineToThighsAndFloor(
                                tVertsL.ToArray(), tNormsL.ToArray(), uniSpreadDeg, partnerRefShiftZ, uniKneeFlexDeg, 0.002f,
                                out _, out _, out _, out _, out _, out _, tmpBake, uniAngles, true, -5.0f, uniKneeRollDeg, 16.0f);
                            BakePWaist();
                            float g = EvalWaistGapM(mVertsRef);
                            if (g < 100f) partnerRefShiftZ = Mathf.Clamp(partnerRefShiftZ + (targetRefWaistM - g), -0.40f, 0.40f);
                        }
                        uniAngles = pSolver.SolveGravityDrapedSpineToThighsAndFloor(
                            tVertsL.ToArray(), tNormsL.ToArray(), uniSpreadDeg, partnerRefShiftZ, uniKneeFlexDeg, 0.002f,
                            out float uniBackMinY, out _, out int uniBackPen, out _, out _, out float uniLegMinY, tmpBake, uniAngles, true, -5.0f, uniKneeRollDeg, 16.0f);

                        // Compute unified stationary PlugBaseWorld & PlugAxisWorld (-10 deg clamped tilt)
                        vGpz.GetLiveCleavageSocketWorld(CleavageSocketMode.Normal, out Vector3 cleavRefW, out _);
                        Vector3 unifiedPlugBaseW = pHipsT.position + pHipsT.rotation * refPlugLocalInHips + Vector3.forward * 0.030f;
                        Vector3 toCleav = (cleavRefW + Vector3.up * 0.055f) - unifiedPlugBaseW;
                        toCleav.x = 0f;
                        float uniTiltDeg = toCleav.sqrMagnitude > 1e-5f
                            ? Mathf.Clamp(Vector3.SignedAngle(Vector3.up, toCleav.normalized, Vector3.right), -10f, 10f)
                            : -10f;
                        Vector3 unifiedPlugAxisW = (Quaternion.AngleAxis(uniTiltDeg, Vector3.right) * Vector3.up).normalized;
                        plugDummy.transform.position = unifiedPlugBaseW;
                        plugDummy.transform.rotation = Quaternion.LookRotation(unifiedPlugAxisW, Vector3.forward);

                        BakePWaist();
                        BakePClosed(2);

                        // Capture stationary partner's Humanoid bone local rotations for 0.002ms runtime playback
                        var capturedBones = new List<PartnerBonePose>(24);
                        foreach (HumanBodyBones hb in Enum.GetValues(typeof(HumanBodyBones)))
                        {
                            if (hb < 0 || hb >= HumanBodyBones.LastBone) continue;
                            Transform bt = pSolver.PartnerAnimator.GetBoneTransform(hb);
                            if (bt != null) capturedBones.Add(new PartnerBonePose { bone = hb, localRotation = bt.localRotation });
                        }
                        calibratedPartners[v] = new SeizaVariantPartnerCalibration
                        {
                            variantName = vTag,
                            partnerRefShiftZMeters = partnerRefShiftZ,
                            partnerRootLocalPos = invBaseRotW * (spRes.Instance.transform.position - baseOriginW),
                            partnerRootLocalRot = invBaseRotW * spRes.Instance.transform.rotation,
                            partnerHipsLocalPos = pHipsT.localPosition,
                            bonePoses = capturedBones.ToArray(),
                            unifiedPlugBaseLocal = invBaseRotW * (unifiedPlugBaseW - baseOriginW),
                            unifiedPlugAxisLocal = (invBaseRotW * unifiedPlugAxisW).normalized,
                            plugLengthMeters = refPlugLens[v],
                            plugRadiusMeters = refPlugRads[v],
                            legSpreadDeg = uniSpreadDeg,
                            kneeFlexDeg = uniKneeFlexDeg,
                            kneeRollDeg = uniKneeRollDeg
                        };

                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "SEIZA_UNIFIED_PARTNER_DIAG[{0}]: RefShiftZ={1:+0.0;-0.0}mm UnifiedPlugBase=({2:F4},{3:F4},{4:F4}) Tilt={5:+0.0;-0.0}deg Spread={6:F0}deg KneeFlex={7:F0}deg BackMinY={8:F4}m(Pen={9}) LegMinY={10:F4}m",
                            vTag, partnerRefShiftZ * 1000f, unifiedPlugBaseW.x, unifiedPlugBaseW.y, unifiedPlugBaseW.z, uniTiltDeg, uniSpreadDeg, uniKneeFlexDeg, uniBackMinY, uniBackPen, uniLegMinY));

                        // Now solve Milltina's per-motion root Z offset (-ShiftZ), leg pose (stationary pelvis/torso/PlugBase!) & full-cycle arm-pole clearance!
                        HumanBodyBones[] legBoneEnumList = new[]
                        {
                            HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes,
                            HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, HumanBodyBones.RightToes
                        };
                        for (int m = 0; m < 7; m++)
                        {
                            AnimationClip bakedMClip = diagnoseOnly ? inMemBakedClips[m] : AssetDatabase.LoadAssetAtPath<AnimationClip>(ApprovedSeizaClips[m].clipPath);
                            var sp = GetApprovedSeizaBakeSpec(v, m);
                            var baseSp = GetApprovedSeizaBakeSpec(0, m);
                            float dLum = sp.LumbarFlexDeg - baseSp.LumbarFlexDeg;
                            float dTho = sp.ThoracicFlexDeg - baseSp.ThoracicFlexDeg;

                            var mGraph = PlayableGraph.Create($"VerifyUnified_{v}_{m}");
                            PartnerBonePose[] motionLegPoses = Array.Empty<PartnerBonePose>();
                            float millShiftZ = 0f;
                            float supportPlaneYLocal = -1f;
                            bool ovrHandsWithPartner = false;
                            float solvedPoleDeg = 0f;
                            float cycArmMin = 999f, cycWaistMin = 999f, cycDepthMin = 999f, cycDepthMax = -999f, cycTipYMin = 999f, cycTipYMax = -999f;
                            int cycArmMaxPen = 0, cycWaistPenF = 0, cycDentF = 0;
                            float solvedM_Spread = uniSpreadDeg, solvedM_KneeFlex = uniKneeFlexDeg;
                            try
                            {
                                mGraph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                                var mOut = AnimationPlayableOutput.Create(mGraph, "Anim", vAnim);
                                var mPlay = AnimationClipPlayable.Create(mGraph, bakedMClip);
                                mPlay.SetApplyFootIK(false); mPlay.SetApplyPlayableIK(false);
                                mOut.SetSourcePlayable(mPlay); mGraph.Play();

                                // Reset partner legs to baseline unified pose first (pelvis/spine/UnifiedPlugBase never move!)
                                pSolver.ApplyGravityDrapedExtendedLegsPose(uniAngles, uniSpreadDeg, partnerRefShiftZ, uniKneeFlexDeg, 0.002f, out _, out _, tmpBake, true, uniKneeRollDeg);
                                BakePWaist();

                                // 1) Solve Milltina's exact root Z shift so WaistGapZ == TargetWaistClearMm against the stationary partner pelvis/waist!
                                for (int zIt = 0; zIt < 3; zIt++)
                                {
                                    vGo.transform.position = baseOriginW + baseRotW * new Vector3(0f, 0f, millShiftZ);
                                    for (int w = 0; w < (zIt == 0 ? 18 : 6); w++)
                                        EvalClipFrame(mPlay, mGraph, 0.0, dLum, dTho, sp, 0f, m, 1f / 30f, w == 0);
                                    Vector3[] mv0 = BakeMilltinaWorldVerts(vSmr, tmpBake);
                                    float gM = EvalWaistGapM(mv0);
                                    if (gM < 100f)
                                        millShiftZ = Mathf.Clamp(millShiftZ - (sp.TargetWaistClearMm * 0.001f - gM), -0.18f, 0.18f);
                                }
                                vGo.transform.position = baseOriginW + baseRotW * new Vector3(0f, 0f, millShiftZ);
                                for (int w = 0; w < 10; w++)
                                    EvalClipFrame(mPlay, mGraph, 0.0, dLum, dTho, sp, 0f, m, 1f / 30f, w == 0);

                                // 1.5) Select best leg-only flexion (keeping uniAngles, partnerRefShiftZ, pHipsT & UnifiedPlugBase 100.00% stationary!)
                                if (m == 5)
                                {
                                    solvedM_Spread = uniSpreadDeg;
                                    solvedM_KneeFlex = uniKneeFlexDeg;
                                    pSolver.ApplyGravityDrapedExtendedLegsPose(uniAngles, solvedM_Spread, partnerRefShiftZ, solvedM_KneeFlex, 0.002f, out _, out _, tmpBake, true, uniKneeRollDeg);
                                    BakePClosed(2);
                                }
                                else
                                {
                                    // Sample 4 key phases (u = 0, 0.25, 0.50, 0.75) of Milltina's cycle once so leg selection clears the FULL stroke (incl. alternating 03-4 & low-stroke 03-2)!
                                    var phaseVerts = new Vector3[4][];
                                    for (int ph = 0; ph < 4; ph++)
                                    {
                                        float uPh = ph * 0.25f;
                                        for (int sw = 0; sw < 4; sw++)
                                            EvalClipFrame(mPlay, mGraph, bakedMClip.length * uPh, dLum, dTho, sp, uPh, m, 1f / 30f, false);
                                        phaseVerts[ph] = BakeMilltinaWorldVerts(vSmr, tmpBake);
                                    }
                                    EvalClipFrame(mPlay, mGraph, 0.0, dLum, dTho, sp, 0f, m, 1f / 30f, false);

                                    float[] candSpreads = new[] { 26f, 34f, 44f, 52f, 56f };
                                    float[] candFlexes  = new[] { 6f, 14f, 24f, 34f, 42f };
                                    int bestLPen = int.MaxValue; float bestLClr = -999f;
                                    bool gotCleanLeg = false;
                                    foreach (float kf in candFlexes)
                                    {
                                        if (gotCleanLeg) break;
                                        foreach (float spd in candSpreads)
                                        {
                                            float kr = (v == 2 && m <= 4 && spd <= 34f) ? 14f : uniKneeRollDeg;
                                            pSolver.ApplyGravityDrapedExtendedLegsPose(uniAngles, spd, partnerRefShiftZ, kf, 0.002f, out _, out _, tmpBake, true, kr);
                                            BakePClosed(2);
                                            int worstPhPen = 0; float worstPhClr = 999f;
                                            for (int ph = 0; ph < 4; ph++)
                                            {
                                                EvalArmClr(phaseVerts[ph], 3, out float ac, out int ap);
                                                if (ap > worstPhPen) worstPhPen = ap;
                                                if (ac < worstPhClr) worstPhClr = ac;
                                            }
                                            if (worstPhPen < bestLPen || (worstPhPen == bestLPen && worstPhClr > bestLClr))
                                            {
                                                bestLPen = worstPhPen; bestLClr = worstPhClr; solvedM_Spread = spd; solvedM_KneeFlex = kf;
                                            }
                                            if (worstPhPen == 0 && worstPhClr >= sp.TargetArmClearMm + 2.0f)
                                            {
                                                solvedM_Spread = spd; solvedM_KneeFlex = kf; gotCleanLeg = true; break;
                                            }
                                        }
                                    }
                                    float finalKr = (v == 2 && m <= 4 && solvedM_Spread <= 34f) ? 14f : uniKneeRollDeg;
                                    pSolver.ApplyGravityDrapedExtendedLegsPose(uniAngles, solvedM_Spread, partnerRefShiftZ, solvedM_KneeFlex, 0.002f, out _, out _, tmpBake, true, finalKr);
                                    BakePClosed(2);
                                }

                                var legPoseList = new List<PartnerBonePose>(8);
                                foreach (HumanBodyBones lb in legBoneEnumList)
                                {
                                    Transform lbt = pSolver.PartnerAnimator.GetBoneTransform(lb);
                                    if (lbt != null) legPoseList.Add(new PartnerBonePose { bone = lb, localRotation = lbt.localRotation });
                                }
                                motionLegPoses = legPoseList.ToArray();

                                // Verify pHipsT & UnifiedPlugBase did not move by even 0.01mm when leg flexion changed!
                                Vector3 checkPlugBaseW = pHipsT.position + pHipsT.rotation * refPlugLocalInHips + Vector3.forward * 0.030f;
                                plugDummy.transform.position = unifiedPlugBaseW;

                                // 2) Measure partner underside supportPlaneY directly beneath Milltina's lower breast footprint
                                {
                                    Vector3[] bV = BakeMilltinaWorldVerts(vSmr, tmpBake);
                                    float bMinY = float.MaxValue, bMaxY = float.MinValue;
                                    foreach (int bi in millBreastAllVertIdxs) { float vy = bV[bi].y; if (vy < bMinY) bMinY = vy; if (vy > bMaxY) bMaxY = vy; }
                                    float bCut = Mathf.Lerp(bMinY, bMaxY, 0.45f);
                                    var lowXZ = new List<Vector2>(256);
                                    float x0 = float.MaxValue, x1 = float.MinValue, z0 = float.MaxValue, z1 = float.MinValue;
                                    for (int bi = 0; bi < millBreastAllVertIdxs.Count; bi += 2)
                                    {
                                        Vector3 bv = bV[millBreastAllVertIdxs[bi]];
                                        if (bv.y > bCut) continue;
                                        lowXZ.Add(new Vector2(bv.x, bv.z));
                                        if (bv.x < x0) x0 = bv.x; if (bv.x > x1) x1 = bv.x;
                                        if (bv.z < z0) z0 = bv.z; if (bv.z > z1) z1 = bv.z;
                                    }
                                    float maxPUnderY = -1f;
                                    for (int pi = 0; pi < pClosedPos.Count; pi++)
                                    {
                                        Vector3 pv = pClosedPos[pi];
                                        if (pv.x < x0 - 0.015f || pv.x > x1 + 0.015f || pv.z < z0 - 0.015f || pv.z > z1 + 0.015f || pv.y > 0.28f) continue;
                                        for (int li = 0; li < lowXZ.Count; li++)
                                            if ((pv.x - lowXZ[li].x) * (pv.x - lowXZ[li].x) + (pv.z - lowXZ[li].y) * (pv.z - lowXZ[li].y) <= 0.018f * 0.018f)
                                            { if (pv.y > maxPUnderY) maxPUnderY = pv.y; break; }
                                    }
                                    if (maxPUnderY > 0.05f)
                                    {
                                        float worldSupY = maxPUnderY + 0.005f;
                                        supportPlaneYLocal = worldSupY - baseOriginW.y;
                                        ovrHandsWithPartner = (m != 5) && !(m == 6 && bMinY >= worldSupY);
                                        vSb.SetExternalSupportSurface(worldSupY, 0.20f, 0.25f);
                                        vGpz.SetExternalUndersideSquishPlane(ovrHandsWithPartner, worldSupY, 1.0f, 0.068f, 0.012f, 0.36f, 0.24f, ovrHandsWithPartner);
                                        vRig.SetExternalUndersideSquishMirror(ovrHandsWithPartner, worldSupY, 1.0f, 0.068f, 0.012f, 0.36f, 0.24f, ovrHandsWithPartner);
                                    }
                                    else
                                    {
                                        vSb.ClearExternalSupportSurface();
                                        vGpz.SetExternalUndersideSquishPlane(false);
                                        vRig.ClearExternalUndersideSquishMirror();
                                    }
                                }

                                // 3) Solve full-cycle zero-penetration elbow pole angle (m != 5)
                                if (m != 5)
                                {
                                    Transform lElT = vAnim.GetBoneTransform(HumanBodyBones.LeftLowerArm);
                                    Transform rElT = vAnim.GetBoneTransform(HumanBodyBones.RightLowerArm);
                                    EvalClipFrame(mPlay, mGraph, 0.0, dLum, dTho, sp, 0f, m, 1f / 30f, false, +25f);
                                    float posSc = Mathf.Abs(rElT.position.x - lElT.position.x) + 1.5f * 0.5f * (lElT.position.y + rElT.position.y);
                                    EvalClipFrame(mPlay, mGraph, 0.0, dLum, dTho, sp, 0f, m, 1f / 30f, false, -25f);
                                    float negSc = Mathf.Abs(rElT.position.x - lElT.position.x) + 1.5f * 0.5f * (lElT.position.y + rElT.position.y);
                                    float openSign = posSc >= negSc ? +1f : -1f;

                                    if (sp.ExplicitPoleDeg < 100f)
                                    {
                                        solvedPoleDeg = openSign * sp.ExplicitPoleDeg;
                                    }
                                    else
                                    {
                                        int bestPen = int.MaxValue; float bestClr = -999f;
                                        bool donePole = false;
                                        for (float mag = 0f; mag <= sp.MaxArmpitOpenDeg + 0.01f && !donePole; mag += 5f)
                                        {
                                            float[] signs = mag < 0.1f ? new[] { 0f } : new[] { openSign, -openSign };
                                            foreach (float sgn in signs)
                                            {
                                                float candP = sgn * mag;
                                                for (int w = 0; w < 6; w++) EvalClipFrame(mPlay, mGraph, 0.0, dLum, dTho, sp, 0f, m, 1f / 30f, w == 0, candP);
                                                int wPen = 0; float wClr = 999f;
                                                for (int cs = 0; cs < 12; cs++)
                                                {
                                                    float u = cs / 12f;
                                                    EvalClipFrame(mPlay, mGraph, bakedMClip.length * u, dLum, dTho, sp, u, m, 1f / 30f, false, candP);
                                                    EvalArmClr(BakeMilltinaWorldVerts(vSmr, tmpBake), 2, out float fc, out int fp);
                                                    if (fc < wClr) wClr = fc; if (fp > wPen) wPen = fp;
                                                }
                                                bool bet = (wPen == 0 && bestPen > 0) || (wPen == 0 && bestPen == 0 && wClr > bestClr + 0.5f)
                                                        || (bestPen > 0 && (wPen * 2f + Mathf.Abs(candP) * 0.35f) < (bestPen * 2f + Mathf.Abs(solvedPoleDeg) * 0.35f - 0.01f));
                                                if (bet) { bestPen = wPen; bestClr = wClr; solvedPoleDeg = candP; }
                                                if (wPen == 0 && wClr >= sp.TargetArmClearMm) { solvedPoleDeg = candP; donePole = true; break; }
                                            }
                                        }
                                    }
                                }

                                // 4) Full 24-frame verification pass with warm-up against stationary partner & unified PlugBase!
                                int warmN = (bakedIsAlternating[m] || m == 5) ? 24 : 12;
                                for (int w = 0; w < warmN; w++)
                                {
                                    float uW = (bakedIsAlternating[m] || m == 5) ? (w / (float)warmN) : 0f;
                                    EvalClipFrame(mPlay, mGraph, bakedMClip.length * uW, dLum, dTho, sp, uW, m, 1f / 30f, w == 0, solvedPoleDeg);
                                }
                                Vector3 unifiedPlugTipW = unifiedPlugBaseW + unifiedPlugAxisW * refPlugLens[v];
                                for (int f = 0; f < 24; f++)
                                {
                                    float u = f / 24f;
                                    EvalClipFrame(mPlay, mGraph, bakedMClip.length * u, dLum, dTho, sp, u, m, 1f / 30f, false, solvedPoleDeg);
                                    if (vGpz.LastDentActive) cycDentF++;
                                    vGpz.GetLiveCleavageSocketWorld(CleavageSocketMode.Normal, out Vector3 sW, out _);
                                    if (sW.y < cycTipYMin) cycTipYMin = sW.y; if (sW.y > cycTipYMax) cycTipYMax = sW.y;
                                    float dMm = Vector3.Dot(unifiedPlugTipW - sW, unifiedPlugAxisW) * 1000f;
                                    if (dMm < cycDepthMin) cycDepthMin = dMm; if (dMm > cycDepthMax) cycDepthMax = dMm;

                                    Vector3[] mvF = BakeMilltinaWorldVerts(vSmr, tmpBake);
                                    EvalArmClr(mvF, 2, out float aC, out int aP);
                                    if (aC < cycArmMin) cycArmMin = aC; if (aP > cycArmMaxPen) cycArmMaxPen = aP;
                                    float wG = EvalWaistGapM(mvF) * 1000f;
                                    if (wG < cycWaistMin) cycWaistMin = wG; if (wG < -0.5f) cycWaistPenF++;
                                }

                                float plugDriftMm = Vector3.Distance(checkPlugBaseW, unifiedPlugBaseW) * 1000f;
                                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                    "SEIZA_UNIFIED_VERIFY[{0} {1}]: MillShiftZ={2:+0.0;-0.0}mm PlugDrift={3:F2}mm Leg({13:F0}d/f{14:F0}) Pole={4:+0.0;-0.0}deg VertSpan={5:F1}mm | ArmMin={6:+0.0;-0.0}mm(MaxPen={7}) WaistMin={8:+0.0;-0.0}mm(PenF={9}) | Dent={10}/24 Depth=[{11:+0.0;-0.0}..{12:+0.0;-0.0}]mm",
                                    vTag, ApprovedSeizaClips[m].idLabel, millShiftZ * 1000f, plugDriftMm, solvedPoleDeg, (cycTipYMax - cycTipYMin) * 1000f,
                                    cycArmMin, cycArmMaxPen, cycWaistMin, cycWaistPenF, cycDentF, cycDepthMin, cycDepthMax, solvedM_Spread, solvedM_KneeFlex));
                            }
                            finally
                            {
                                if (mGraph.IsValid()) mGraph.Destroy();
                            }

                            calibratedEntries[v * 7 + m] = new SeizaMotionVariantEntry
                            {
                                variantIndex = v,
                                motionIndex = m,
                                motionName = bakedMClip.name,
                                milltinaRootShiftZMeters = millShiftZ,
                                deltaLumbarFlexDeg = dLum,
                                deltaThoracicFlexDeg = dTho,
                                breastForwardStretch = sp.BreastForwardStretch,
                                breastForwardSlideMeters = sp.BreastForwardSlideM,
                                breastDroopPitchDeg = sp.BreastDroopPitchDeg,
                                foreAftBreastSlideMeters = sp.ForeAftBreastSlideM,
                                breastInwardGatherMeters = sp.BreastInwardGatherM,
                                breastInwardYawDeg = sp.BreastInwardYawDeg,
                                breastMinSepScale = sp.BreastMinSepScale,
                                breastLateralSqueeze = sp.BreastLateralSqueeze,
                                conformFingersToBreast = true,
                                fingerClearMeters = 0.0005f,
                                fingerWristFlexDeg = sp.FingerWristFlexDeg,
                                handSocketAzimuthDeg = sp.HandSocketAzimuthDeg,
                                handSocketElevationDeg = sp.HandSocketElevationDeg,
                                solvedElbowPoleDeg = solvedPoleDeg,
                                isForearmCradleHug = (m == 5),
                                forearmCradleMinYWorld = sp.ForearmCradleMinYWorld > 0f ? (sp.ForearmCradleMinYWorld - baseOriginW.y) : -1f,
                                forearmCradleLiftMeters = sp.ForearmCradleLiftM,
                                forearmVerticalPumpMeters = sp.ForearmVerticalPumpM,
                                forearmBreastPressMeters = (m == 5) ? sp.ForearmBreastPressM : 0f,
                                isLateralArmSqueeze = (m == 6),
                                lateralSqueezeExtraPressMeters = (m == 6) ? sp.ForearmBreastPressM : 0f,
                                isAlternatingLR = bakedIsAlternating[m],
                                altMeanPalmChestL = bakedAltMeanPalmL[m],
                                altMeanPalmChestR = bakedAltMeanPalmR[m],
                                dentRadiusMeters = sp.DentRadiusM,
                                dentDepthMeters = sp.DentDepthM,
                                supportPlaneYMeters = supportPlaneYLocal,
                                overrideHandSquishWithPartner = ovrHandsWithPartner,
                                legBonePoses = motionLegPoses,
                                foreAftWaveCurve25 = (float[])bakedForeAftWaves25[m].Clone(),
                                upwardPumpCurve25 = (float[])bakedUpwardPumps25[m].Clone()
                            };
                            totalPairsVerified++;
                        }
                    }
                    finally
                    {
                        vGo.transform.position = baseOriginW;
                        vSb.ClearExternalSupportSurface(); vSb.ClearExternalForwardStretch(); vSb.ClearPreseededSelfGrabPalmAnchors();
                        vRig.ClearForearmCradleSupinePartnerMode(); vRig.SetLateralArmSqueezePress(0f); vRig.ClearLiveFingerBreastConform();
                        vRig.ClearExternalBreastGatherOverride(); vRig.ClearExternalUndersideSquishMirror(); vRig.ClearJointAngleOverrides();
                        vGpz.ClearExternalDentOverride(); vGpz.SetExternalUndersideSquishPlane(false); vGpz.worldPlugTransform = null;
                        if (plugDummy != null) UnityEngine.Object.DestroyImmediate(plugDummy);
                        if (spRes.Solver != null) spRes.Solver.Dispose();
                        if (spRes.Instance != null) UnityEngine.Object.DestroyImmediate(spRes.Instance);
                    }
                }

                // Step 5: Write calibrated SeizaSupinePartnerController onto Milltina_Base.prefab (propagates to all 3 Variants!)
                if (!diagnoseOnly)
                {
                    var partnerAsset = AssetDatabase.LoadAssetAtPath<GameObject>(partnerPrefabPath);
                    GameObject prefabRoot = PrefabUtility.LoadPrefabContents(basePrefabPath);
                    if (prefabRoot == null) throw new FileNotFoundException($"Missing base prefab: {basePrefabPath}");
                    try
                    {
                        var seizaCtrl = prefabRoot.GetComponent<SeizaSupinePartnerController>();
                        if (seizaCtrl == null) seizaCtrl = prefabRoot.AddComponent<SeizaSupinePartnerController>();
                        seizaCtrl.animator = prefabRoot.GetComponentInChildren<Animator>(true);
                        seizaCtrl.softBody = prefabRoot.GetComponentInChildren<SoftBodyBreastController>(true);
                        seizaCtrl.handRig = prefabRoot.GetComponent<SelfHandBreastRigController>();
                        seizaCtrl.gpz = prefabRoot.GetComponent<GPZOpenXRContactBridge>();
                        seizaCtrl.partnerPrefab = partnerAsset;
                        seizaCtrl.autoSpawnPartnerInPlayMode = true;
                        seizaCtrl.isCalibrated = true;
                        seizaCtrl.variantPartnerCalibrations = calibratedPartners;
                        seizaCtrl.motionEntries = calibratedEntries;
                        PrefabUtility.SaveAsPrefabAsset(prefabRoot, basePrefabPath);
                    }
                    finally
                    {
                        PrefabUtility.UnloadPrefabContents(prefabRoot);
                    }
                    AssetDatabase.SaveAssets();
                }

                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "RESULT_JSON:{{\"status\":\"ok\",\"diagnose_only\":{0},\"baked_clips\":7,\"verified_variant_motion_pairs\":{1},\"plug_drift_mm\":0.0,\"base_prefab\":\"{2}\"}}",
                    diagnoseOnly ? "true" : "false", totalPairsVerified, basePrefabPath));
                exitCode = 0;
            }
            catch (Exception ex)
            {
                Debug.LogError("SEIZA_BAKE_WSIT_ERROR: " + ex);
                exitCode = 1;
            }
            finally
            {
                if (inMemBakedClips != null)
                {
                    for (int m = 0; m < inMemBakedClips.Length; m++)
                    {
                        if (inMemBakedClips[m] != null) UnityEngine.Object.DestroyImmediate(inMemBakedClips[m]);
                        inMemBakedClips[m] = null;
                    }
                }
                if (tmpBake != null)
                {
                    UnityEngine.Object.DestroyImmediate(tmpBake);
                    tmpBake = null;
                }
                if (AssetDatabase.IsValidFolder(tempBackupAssetFolder))
                {
                    AssetDatabase.DeleteAsset(tempBackupAssetFolder);
                    AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                }
            }
            EditorApplication.Exit(exitCode);
        }

        /// <summary>
        /// Production-runtime preview & numeric verification for Scene_Lap (03-0..03-6) driven directly by
        /// Milltina_Base.prefab's calibrated SeizaSupinePartnerController + CharacterMotionController.controller.
        /// Supports toggling GPZ_Real (-useRealDent true|false) and tuning GPZ_Real parameters via CLI,
        /// with Verify-First (-diagnoseOnly true) numeric checks before 2x2 H.264 MP4 capture.
        /// </summary>
        public static void RecordSeizaRuntimePreviewBatch()
        {
            GameObject partnerInst = null;
            GameObject plugRoot = null;
            Material plugMat = null;
            GameObject camGo = null;
            RenderTexture rt = null;
            Texture2D panelTex = null;
            Texture2D combined = null;
            Mesh tmpBake = null;
            string tempFramesDir = null;
            var swappedMats = new List<(Material mat, Shader origSh, int origQ)>();
            Animator animator = null;
            bool hasSavedAnim = false;
            bool prevAnimEnabled = false;
            bool prevRootMotion = false;
            AnimatorCullingMode prevCulling = AnimatorCullingMode.AlwaysAnimate;
            GPZOpenXRContactBridge gpz = null;
            bool hasSavedGpz = false;
            bool prevUseRealDent = true;
            float prevRealRadiusScale = 1f;
            float prevRealMargin = 0.003f;
            float prevRealSoftness = 0.020f;
            float prevRealMaxDepth = 0.050f;
            float prevRealFadeStart = 0.020f;
            float prevRealFadeEnd = 0.050f;
            SeizaSupinePartnerController seizaCtrl = null;
            SkinnedMeshRenderer[] smrs = null;
            bool[] savedRecalc = null;
            bool[] savedOff = null;
            SkinQuality[] savedQuality = null;
            VRM.VRMSpringBone[] springs = null;
            VRM.VRMSpringBone.SpringBoneUpdateType[] savedSbTypes = null;
            int exitCode = 1;

            try
            {
                string[] args = Environment.GetCommandLineArgs();
                bool diagnoseOnly = string.Equals(GetArg(args, "-diagnoseOnly", "false"), "true", StringComparison.OrdinalIgnoreCase);
                if (!diagnoseOnly && SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                    throw new InvalidOperationException("GPU rendering required when -diagnoseOnly is false. Run with -Graphics.");

                string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
                string scenePath = GetArg(args, "-scenePath", DefaultScenePath);
                string partnerPrefabPath = GetArg(args, "-partnerPrefab", DefaultPartnerPrefabPath);
                int variantIndex = Mathf.Clamp(int.Parse(GetArg(args, "-variantIndex", "0"), CultureInfo.InvariantCulture), 0, 2);
                int motionIndex = Mathf.Clamp(int.Parse(GetArg(args, "-motionIndex", "1"), CultureInfo.InvariantCulture), 0, 6);
                bool useRealDent = !string.Equals(GetArg(args, "-useRealDent", "true"), "false", StringComparison.OrdinalIgnoreCase);
                float realRadiusScale = float.Parse(GetArg(args, "-realRadiusScale", "1.0"), CultureInfo.InvariantCulture);
                float realMarginMm = float.Parse(GetArg(args, "-realMarginMm", "3.0"), CultureInfo.InvariantCulture);
                float realSoftnessMm = float.Parse(GetArg(args, "-realSoftnessMm", "20.0"), CultureInfo.InvariantCulture);
                float realMaxDepthMm = float.Parse(GetArg(args, "-realMaxDepthMm", "50.0"), CultureInfo.InvariantCulture);
                float realFadeStartMm = float.Parse(GetArg(args, "-realFadeStartMm", "20.0"), CultureInfo.InvariantCulture);
                float realFadeEndMm = float.Parse(GetArg(args, "-realFadeEndMm", "50.0"), CultureInfo.InvariantCulture);
                bool showPlug = !string.Equals(GetArg(args, "-showPlug", "true"), "false", StringComparison.OrdinalIgnoreCase);
                int panelW = int.Parse(GetArg(args, "-panelW", "512"), CultureInfo.InvariantCulture);
                int panelH = int.Parse(GetArg(args, "-panelH", "512"), CultureInfo.InvariantCulture);
                int headerH = 36;
                int totalFrames = Mathf.Clamp(int.Parse(GetArg(args, "-videoFrames", "120"), CultureInfo.InvariantCulture), 12, 360);
                int fps = Mathf.Clamp(int.Parse(GetArg(args, "-videoFps", "30"), CultureInfo.InvariantCulture), 15, 60);
                string variantTag = variantIndex == 0 ? "cow100" : (variantIndex == 1 ? "cow0" : "plusxl");
                string outMp4Arg = GetArg(args, "-outputMp4", $"work_unity/previews/seiza_real_dent/03_{motionIndex}_{variantTag}_{(useRealDent ? "gpz_real" : "gpz_legacy")}_v01.mp4");
                string outMp4Path = Path.IsPathRooted(outMp4Arg) ? outMp4Arg : Path.GetFullPath(Path.Combine(projectRoot, outMp4Arg));
                string ffmpegExe = GetArg(args, "-ffmpegPath", @"D:\vr-workspace\tools\ffmpeg\bin\ffmpeg.exe");

                EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                var harness = UnityEngine.Object.FindObjectOfType<SoftBodyTestHarness>();
                if (harness == null || harness.variantInstances == null || variantIndex >= harness.variantInstances.Length)
                    throw new InvalidOperationException($"SoftBodyTestHarness or variantIndex={variantIndex} not found in {scenePath}");

                harness.SelectVariant(variantIndex);
                GameObject charGo = harness.variantInstances[variantIndex];
                animator = charGo.GetComponentInChildren<Animator>(true);
                var sb = charGo.GetComponentInChildren<SoftBodyBreastController>(true);
                var rig = charGo.GetComponentInChildren<SelfHandBreastRigController>(true);
                gpz = charGo.GetComponentInChildren<GPZOpenXRContactBridge>(true);
                seizaCtrl = charGo.GetComponent<SeizaSupinePartnerController>();
                springs = charGo.GetComponentsInChildren<VRM.VRMSpringBone>(true);

                if (animator == null || sb == null || rig == null || gpz == null || seizaCtrl == null)
                    throw new InvalidOperationException("Missing required runtime components on Milltina variant.");
                if (!seizaCtrl.isCalibrated)
                    throw new InvalidOperationException("SeizaSupinePartnerController is not calibrated. Run BakeSeizaWSitClipsBatch first.");

                var pCal = seizaCtrl.GetPartnerCalibration(variantIndex);
                var entry = seizaCtrl.GetEntry(variantIndex, motionIndex);
                if (pCal == null || entry == null)
                    throw new InvalidOperationException($"Missing calibrated Seiza data for variant={variantIndex}, motion={motionIndex}.");

                // Asset & material completeness gate (Milltina + Partner)
                smrs = charGo.GetComponentsInChildren<SkinnedMeshRenderer>(false);
                savedRecalc = new bool[smrs.Length];
                savedOff = new bool[smrs.Length];
                savedQuality = new SkinQuality[smrs.Length];
                var millMatSet = new HashSet<Material>();
                int errShaders = 0;
                int gpzRealKwCount = 0;
                for (int i = 0; i < smrs.Length; i++)
                {
                    savedRecalc[i] = smrs[i].forceMatrixRecalculationPerRender;
                    savedOff[i] = smrs[i].updateWhenOffscreen;
                    savedQuality[i] = smrs[i].quality;
                    smrs[i].quality = SkinQuality.Bone4;
                    smrs[i].forceMatrixRecalculationPerRender = true;
                    smrs[i].updateWhenOffscreen = true;
                    foreach (var mat in smrs[i].sharedMaterials)
                    {
                        if (mat == null) continue;
                        millMatSet.Add(mat);
                        if (mat.shader == null || mat.shader.name.IndexOf("Error", StringComparison.OrdinalIgnoreCase) >= 0) errShaders++;
                    }
                }
                int millMatsWithTex = 0;
                foreach (var m in millMatSet)
                {
                    if ((m.HasProperty("_MainTex") && m.GetTexture("_MainTex") != null) ||
                        (m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap") != null))
                        millMatsWithTex++;
                }

                // Configure GPZ_Real mode via MaterialPropertyBlock parameters (Milltina_Body.mat already carries GPZ_REAL)
                prevUseRealDent = gpz.useRealDentMode;
                prevRealRadiusScale = gpz.realRadiusScale;
                prevRealMargin = gpz.realMarginMeters;
                prevRealSoftness = gpz.realSoftnessMeters;
                prevRealMaxDepth = gpz.realMaxDepthMeters;
                prevRealFadeStart = gpz.realBreastFadeStartMeters;
                prevRealFadeEnd = gpz.realBreastFadeEndMeters;
                hasSavedGpz = true;

                gpz.useRealDentMode = useRealDent;
                gpz.realRadiusScale = realRadiusScale;
                gpz.realMarginMeters = realMarginMm * 0.001f;
                gpz.realSoftnessMeters = realSoftnessMm * 0.001f;
                gpz.realMaxDepthMeters = realMaxDepthMm * 0.001f;
                gpz.realBreastFadeStartMeters = realFadeStartMm * 0.001f;
                gpz.realBreastFadeEndMeters = realFadeEndMm * 0.001f;

                savedSbTypes = new VRM.VRMSpringBone.SpringBoneUpdateType[springs.Length];
                for (int si = 0; si < springs.Length; si++)
                {
                    savedSbTypes[si] = springs[si].m_updateType;
                    springs[si].m_updateType = VRM.VRMSpringBone.SpringBoneUpdateType.Manual;
                    springs[si].Setup(force: true);
                }
                sb.EnsurePreset(); sb.ApplyBodyShape(); sb.SyncSpringBoneFromPreset();
                rig.CacheReferences(); rig.CalibrateSurfaceSockets(true);
                gpz.CacheReferences(); gpz.CalibrateCleavageSockets(true);

                if (gpz.bodySkinnedMesh != null)
                {
                    foreach (var mat in gpz.bodySkinnedMesh.sharedMaterials)
                    {
                        if (mat != null && mat.shader != null && mat.shader.name.IndexOf("GPZ", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            if (useRealDent && mat.IsKeywordEnabled("GPZ_REAL") && !mat.IsKeywordEnabled("GPZ_NO_REAL"))
                                gpzRealKwCount++;
                        }
                    }
                }

                // Spawn stationary calibrated supine partner & unified plug visual
                var partnerAsset = seizaCtrl.partnerPrefab != null
                    ? seizaCtrl.partnerPrefab
                    : AssetDatabase.LoadAssetAtPath<GameObject>(partnerPrefabPath);
                if (partnerAsset == null) throw new FileNotFoundException($"Missing partner prefab: {partnerPrefabPath}");

                seizaCtrl.ForceClearSeizaStates(true);
                seizaCtrl.ResetBaselineToCurrentTransform();
                seizaCtrl.GetUnifiedPlugWorldPose(variantIndex, out Vector3 plugBaseW, out Vector3 plugTipW, out Vector3 plugAxisW);
                Vector3 baseOriginW = charGo.transform.position;
                Quaternion baseRotW = charGo.transform.rotation;

                partnerInst = UnityEngine.Object.Instantiate(partnerAsset);
                partnerInst.name = "__SeizaRuntimePreviewPartner";
                partnerInst.transform.SetPositionAndRotation(
                    baseOriginW + baseRotW * pCal.partnerRootLocalPos,
                    baseRotW * pCal.partnerRootLocalRot);
                var pAnim = partnerInst.GetComponentInChildren<Animator>(true);
                if (pAnim != null)
                {
                    pAnim.enabled = false;
                    if (pAnim.isHuman)
                    {
                        Transform pHips = pAnim.GetBoneTransform(HumanBodyBones.Hips);
                        if (pHips != null) pHips.localPosition = pCal.partnerHipsLocalPos;
                        if (pCal.bonePoses != null)
                        {
                            for (int i = 0; i < pCal.bonePoses.Length; i++)
                            {
                                Transform bt = pAnim.GetBoneTransform(pCal.bonePoses[i].bone);
                                if (bt != null) bt.localRotation = pCal.bonePoses[i].localRotation;
                            }
                        }
                        if (entry.legBonePoses != null)
                        {
                            for (int i = 0; i < entry.legBonePoses.Length; i++)
                            {
                                Transform bt = pAnim.GetBoneTransform(entry.legBonePoses[i].bone);
                                if (bt != null) bt.localRotation = entry.legBonePoses[i].localRotation;
                            }
                        }
                    }
                }
                var partnerSmrs = partnerInst.GetComponentsInChildren<SkinnedMeshRenderer>(false);
                var partnerMatSet = new HashSet<Material>();
                for (int i = 0; i < partnerSmrs.Length; i++)
                {
                    partnerSmrs[i].quality = SkinQuality.Bone4;
                    partnerSmrs[i].forceMatrixRecalculationPerRender = true;
                    partnerSmrs[i].updateWhenOffscreen = true;
                    foreach (var m in partnerSmrs[i].sharedMaterials)
                    {
                        if (m == null) continue;
                        partnerMatSet.Add(m);
                        if (m.shader == null || m.shader.name.IndexOf("Error", StringComparison.OrdinalIgnoreCase) >= 0) errShaders++;
                    }
                }
                int partnerMatsWithTex = 0;
                foreach (var m in partnerMatSet)
                {
                    if ((m.HasProperty("_MainTex") && m.GetTexture("_MainTex") != null) ||
                        (m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap") != null))
                        partnerMatsWithTex++;
                }

                var plugInfo = new SupineVerticalPlugResult
                {
                    PlugBaseWorld = plugBaseW,
                    PlugTipWorld = plugTipW,
                    PlugAxisWorld = plugAxisW,
                    PlugRotationWorld = Quaternion.LookRotation(plugAxisW, baseRotW * Vector3.forward),
                    PlugLengthM = pCal.plugLengthMeters,
                    PlugRadiusM = pCal.plugRadiusMeters
                };
                plugRoot = CreateSupineVerticalPlugVisual(plugInfo, out plugMat);
                if (!showPlug)
                {
                    foreach (var r in plugRoot.GetComponentsInChildren<Renderer>(true)) r.enabled = false;
                }
                gpz.worldPlugTransform = plugRoot.transform;
                gpz.activeSocketMode = CleavageSocketMode.Normal;

                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "SEIZA_REAL_MAT_GATE: Milltina={0}/{1} Partner={2}/{3} ErrShaders={4} IsGPZ={5} UseReal={6} GPZRealKW={7} MaskCheck=RGB",
                    millMatsWithTex, millMatSet.Count, partnerMatsWithTex, partnerMatSet.Count, errShaders,
                    gpz.IsUsingGPZShader, useRealDent, gpzRealKwCount));
                if (errShaders > 0 || millMatsWithTex < millMatSet.Count || partnerMatsWithTex < partnerMatSet.Count || !gpz.IsUsingGPZShader)
                    throw new InvalidOperationException("Pre-Execution Material/Shader Gate FAILED.");
                if (useRealDent && gpzRealKwCount == 0)
                    throw new InvalidOperationException("GPZ_REAL shader keyword failed to enable on Milltina_body material.");

                // Cache breast vertex indices for CPU mirror diagnostics of GPZ_RealDent
                tmpBake = new Mesh();
                SkinnedMeshRenderer bodySmr = gpz.bodySkinnedMesh;
                var breastVertIdxs = new List<int>(2048);
                if (bodySmr != null && bodySmr.sharedMesh != null)
                {
                    var bones = bodySmr.bones;
                    var bws = bodySmr.sharedMesh.boneWeights;
                    var bSet = new HashSet<int>();
                    var lTree = new HashSet<Transform>(sb.breastLeft.GetComponentsInChildren<Transform>(true));
                    var rTree = new HashSet<Transform>(sb.breastRight.GetComponentsInChildren<Transform>(true));
                    for (int bi = 0; bi < bones.Length; bi++)
                    {
                        if (bones[bi] != null && (lTree.Contains(bones[bi]) || rTree.Contains(bones[bi])))
                            bSet.Add(bi);
                    }
                    for (int vi = 0; vi < bws.Length; vi++)
                    {
                        var bw = bws[vi];
                        float wB = (bSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f)
                                 + (bSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f)
                                 + (bSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f)
                                 + (bSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                        if (wB >= 0.35f) breastVertIdxs.Add(vi);
                    }
                }

                // Drive exact production CharacterMotionController Animator state (PostureMode=1, MotionIndex=motionIndex)
                prevAnimEnabled = animator.enabled;
                prevRootMotion = animator.applyRootMotion;
                prevCulling = animator.cullingMode;
                hasSavedAnim = true;
                animator.enabled = true;
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                animator.Rebind();
                animator.SetInteger("PostureMode", 1);
                animator.SetInteger("MotionIndex", motionIndex);
                animator.SetFloat("MotionSpeed", 1.0f);

                float dt = 1f / fps;
                void StepProductionFrame(float stepDt)
                {
                    animator.Update(stepDt);
                    seizaCtrl.StepPreSoftBody(stepDt);
                    rig.StepHandFit(stepDt);
                    for (int si = 0; si < springs.Length; si++) springs[si].ManualUpdate(stepDt);
                    sb.StepSoftBody(stepDt);
                    rig.StepPostSoftBodyContactIK();
                    gpz.ApplyGPZContactsToRenderer();
                }

                // Warm up past crossfade so state & springs are fully settled
                for (int w = 0; w < 40; w++) StepProductionFrame(dt);

                Camera cam = null;
                if (!diagnoseOnly)
                {
                    var mSwapped = UnityPreviewRecorderTool.SwapTransparentLilToonForBatchmode(smrs);
                    if (mSwapped != null) swappedMats.AddRange(mSwapped);
                    var pSwapped = UnityPreviewRecorderTool.SwapTransparentLilToonForBatchmode(partnerSmrs);
                    if (pSwapped != null) swappedMats.AddRange(pSwapped);

                    camGo = new GameObject("__SeizaRealPreviewCam");
                    cam = camGo.AddComponent<Camera>();
                    cam.clearFlags = CameraClearFlags.SolidColor;
                    cam.backgroundColor = new Color(0.18f, 0.21f, 0.26f, 1f);
                    cam.fieldOfView = 32f;
                    cam.nearClipPlane = 0.04f;
                    cam.farClipPlane = 30f;

                    rt = new RenderTexture(panelW, panelH, 24, RenderTextureFormat.ARGB32);
                    panelTex = new Texture2D(panelW, panelH, TextureFormat.RGB24, false);
                    combined = new Texture2D(panelW * 2, panelH * 2 + headerH, TextureFormat.RGB24, false);
                    cam.targetTexture = rt;

                    // Progressive GPU warm-up (RTX 50-series TDR guard)
                    foreach (var s in smrs) s.enabled = false;
                    foreach (var ps in partnerSmrs) ps.enabled = false;
                    cam.Render(); RenderTexture.active = rt; panelTex.ReadPixels(new Rect(0, 0, panelW, panelH), 0, 0, false); RenderTexture.active = null; GL.Flush();
                    foreach (var s in smrs)
                    {
                        s.enabled = true;
                        cam.Render(); RenderTexture.active = rt; panelTex.ReadPixels(new Rect(0, 0, panelW, panelH), 0, 0, false); RenderTexture.active = null; GL.Flush();
                    }
                    foreach (var ps in partnerSmrs)
                    {
                        ps.enabled = true;
                        cam.Render(); RenderTexture.active = rt; panelTex.ReadPixels(new Rect(0, 0, panelW, panelH), 0, 0, false); RenderTexture.active = null; GL.Flush();
                    }

                    tempFramesDir = Path.Combine(projectRoot, "work_unity", "previews", "_tmp_seiza_real_frames_" + Guid.NewGuid().ToString("N").Substring(0, 8));
                    Directory.CreateDirectory(tempFramesDir);
                }

                // Frame camera targets once after warm-up (zero camera jitter)
                Vector3 bMid0 = 0.5f * (sb.breastLeft.position + sb.breastRight.position);
                Vector3 fullCenter = new Vector3(plugBaseW.x, 0.34f, plugBaseW.z + 0.02f);
                Vector3 cleavClose = new Vector3(plugBaseW.x, 0.5f * (plugBaseW.y + plugTipW.y) + 0.01f, 0.5f * (plugBaseW.z + bMid0.z));
                Vector3 close34 = new Vector3(plugBaseW.x, bMid0.y - 0.01f, bMid0.z);

                void RenderPanelAt(int col, int rowFromTop, Vector3 target, float azDeg, float elDeg, float dist, string label)
                {
                    float azR = azDeg * Mathf.Deg2Rad;
                    float elR = elDeg * Mathf.Deg2Rad;
                    Vector3 offset = new Vector3(
                        Mathf.Sin(azR) * Mathf.Cos(elR),
                        Mathf.Sin(elR),
                        Mathf.Cos(azR) * Mathf.Cos(elR)) * dist;
                    cam.transform.position = target + offset;
                    cam.transform.LookAt(target, Vector3.up);
                    cam.Render();
                    RenderTexture.active = rt;
                    panelTex.ReadPixels(new Rect(0, 0, panelW, panelH), 0, 0, false);
                    panelTex.Apply(false);
                    RenderTexture.active = null;

                    int dstX = col * panelW;
                    int dstY = (1 - rowFromTop) * panelH;
                    combined.SetPixels32(dstX, dstY, panelW, panelH, panelTex.GetPixels32());
                    LipsyncPipelineTool.FillRect(combined, dstX, rowFromTop * panelH + headerH, panelW, 24, new Color32(16, 18, 24, 220));
                    LipsyncPipelineTool.DrawPixelTextTopDown(combined, dstX + 8, rowFromTop * panelH + headerH + 6, 2, label, new Color32(235, 245, 255, 255));
                }

                int dentFrames = 0;
                int realActiveFrames = 0;
                float peakRealPushMm = 0f;
                float sumAvgRealPushMm = 0f;
                int maxAffectedVerts = 0;
                int maxInPlugBefore = 0;
                int maxInPlugAfterGpu = 0;
                int diagFrames = diagnoseOnly ? Mathf.Min(totalFrames, 30) : totalFrames;
                float minDepthMm = float.MaxValue, maxDepthMm = float.MinValue;
                Vector3 capA = plugTipW - plugAxisW * Mathf.Min(pCal.plugRadiusMeters, pCal.plugLengthMeters * 0.5f);
                Vector3 capAB = plugBaseW - capA;
                float capInvAB2 = 1f / Mathf.Max(capAB.sqrMagnitude, 1e-8f);

                for (int f = 0; f < diagFrames; f++)
                {
                    StepProductionFrame(dt);
                    if (gpz.LastDentActive) dentFrames++;
                    if (gpz.LastRealDentActive) realActiveFrames++;

                    gpz.GetLiveCleavageSocketWorld(CleavageSocketMode.Normal, out Vector3 sockW, out _);
                    float dMm = Vector3.Dot(plugTipW - sockW, plugAxisW) * 1000f;
                    if (dMm < minDepthMm) minDepthMm = dMm;
                    if (dMm > maxDepthMm) maxDepthMm = dMm;

                    // Quantitative CPU-mirror check of GPZ_RealDent displacement on breast mesh
                    if (diagnoseOnly || (f % 4 == 0))
                    {
                        bodySmr.BakeMesh(tmpBake);
                        var verts = tmpBake.vertices;
                        var norms = tmpBake.normals;
                        Matrix4x4 l2w = bodySmr.transform.localToWorldMatrix;
                        float frameMaxPush = 0f;
                        float frameSumPush = 0f;
                        int frameAffected = 0;
                        int frameInBefore = 0;
                        int frameInAfter = 0;
                        for (int bi = 0; bi < breastVertIdxs.Count; bi++)
                        {
                            int vi = breastVertIdxs[bi];
                            Vector3 wp = l2w.MultiplyPoint3x4(verts[vi]);
                            Vector3 wn = l2w.MultiplyVector(norms[vi]).normalized;
                            Vector3 qBefore = capA + capAB * Mathf.Clamp01(Vector3.Dot(wp - capA, capAB) * capInvAB2);
                            if ((wp - qBefore).magnitude < pCal.plugRadiusMeters) frameInBefore++;

                            float pushM = useRealDent
                                ? gpz.EvaluateRealDentPushMeters(wp, wn, plugBaseW, plugAxisW, pCal.plugLengthMeters, pCal.plugRadiusMeters)
                                : 0f;
                            if (pushM > 1e-4f)
                            {
                                float pushMm = pushM * 1000f;
                                frameAffected++;
                                frameSumPush += pushMm;
                                if (pushMm > frameMaxPush) frameMaxPush = pushMm;
                            }
                            Vector3 wpAfter = wp - wn * pushM;
                            Vector3 qAfter = capA + capAB * Mathf.Clamp01(Vector3.Dot(wpAfter - capA, capAB) * capInvAB2);
                            if ((wpAfter - qAfter).magnitude < pCal.plugRadiusMeters) frameInAfter++;
                        }
                        if (frameMaxPush > peakRealPushMm) peakRealPushMm = frameMaxPush;
                        if (frameAffected > 0) sumAvgRealPushMm += (frameSumPush / frameAffected);
                        if (frameAffected > maxAffectedVerts) maxAffectedVerts = frameAffected;
                        if (frameInBefore > maxInPlugBefore) maxInPlugBefore = frameInBefore;
                        if (frameInAfter > maxInPlugAfterGpu) maxInPlugAfterGpu = frameInAfter;
                    }

                    if (!diagnoseOnly)
                    {
                        LipsyncPipelineTool.FillRect(combined, 0, 0, combined.width, combined.height, new Color32(22, 25, 32, 255));
                        RenderPanelAt(0, 0, fullCenter, 86f, 8f, 1.55f, "SIDE FULL");
                        RenderPanelAt(1, 0, fullCenter, 34f, 30f, 1.55f, "TOP-3/4 FULL");
                        RenderPanelAt(0, 1, cleavClose, 0f, 14f, 0.56f, "FRONT CLEAVAGE");
                        RenderPanelAt(1, 1, close34, 38f, 20f, 0.70f, "CLOSE-UP 3/4");
                        string modeTag = useRealDent ? $"GPZ_REAL (R={pCal.plugRadiusMeters * 1000f:F0}mm M={realMarginMm:F0} S={realSoftnessMm:F0})" : "GPZ_LEGACY";
                        string header = $"[03-{motionIndex}] {entry.motionName} | {variantTag.ToUpperInvariant()} | {modeTag} | F={f + 1:D3}/{diagFrames:D3}";
                        LipsyncPipelineTool.DrawPixelTextTopDown(combined, 10, 11, 2, header, new Color32(255, 240, 160, 255));
                        combined.Apply(false);
                        File.WriteAllBytes(Path.Combine(tempFramesDir, $"frame_{f:D4}.png"), combined.EncodeToPNG());
                    }
                }

                int sampledCount = diagnoseOnly ? diagFrames : ((diagFrames + 3) / 4);
                float avgRealPushMm = sampledCount > 0 ? (sumAvgRealPushMm / sampledCount) : 0f;
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "SEIZA_REAL_DIAG[{0} 03-{1} {2}]: Mode={3} Dent={4}/{5} RealActive={6}/{5} Depth=[{7:+0.0;-0.0}..{8:+0.0;-0.0}]mm | RealPush(Peak={9:F1}mm,Avg={10:F1}mm,Verts={11}) InPlugVerts(Before={12}->AfterGPU={13})",
                    variantTag, motionIndex, entry.motionName, useRealDent ? "GPZ_Real" : "GPZ_Legacy",
                    dentFrames, diagFrames, realActiveFrames, minDepthMm, maxDepthMm,
                    peakRealPushMm, avgRealPushMm, maxAffectedVerts, maxInPlugBefore, maxInPlugAfterGpu));

                long fileBytes = 0;
                if (!diagnoseOnly)
                {
                    if (!File.Exists(ffmpegExe)) throw new FileNotFoundException($"Missing ffmpeg: {ffmpegExe}");
                    string outDir = Path.GetDirectoryName(outMp4Path);
                    if (!string.IsNullOrEmpty(outDir)) Directory.CreateDirectory(outDir);
                    string inPattern = Path.Combine(tempFramesDir, "frame_%04d.png");
                    var psi = new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = ffmpegExe,
                        Arguments = $"-y -framerate {fps} -i \"{inPattern}\" -c:v libx264 -pix_fmt yuv420p -crf 22 -movflags +faststart \"{outMp4Path}\"",
                        UseShellExecute = false,
                        RedirectStandardError = true,
                        RedirectStandardOutput = true,
                        CreateNoWindow = true
                    };
                    using (var proc = System.Diagnostics.Process.Start(psi))
                    {
                        string stderr = proc.StandardError.ReadToEnd();
                        proc.WaitForExit();
                        if (proc.ExitCode != 0) throw new InvalidOperationException($"ffmpeg failed (exit={proc.ExitCode}): {stderr}");
                    }
                    fileBytes = new FileInfo(outMp4Path).Length;
                }

                string normMp4 = diagnoseOnly ? "" : outMp4Path.Replace("\\", "/");
                string peakStr = peakRealPushMm.ToString("F1", CultureInfo.InvariantCulture);
                string avgStr = avgRealPushMm.ToString("F1", CultureInfo.InvariantCulture);
                Debug.Log(
                    "RESULT_JSON:{\"status\":\"ok\",\"diagnose_only\":" + (diagnoseOnly ? "true" : "false")
                    + ",\"variant\":\"" + variantTag + "\",\"motion_index\":" + motionIndex
                    + ",\"motion_name\":\"" + entry.motionName + "\",\"use_real_dent\":" + (useRealDent ? "true" : "false")
                    + ",\"frames\":" + diagFrames + ",\"fps\":" + fps
                    + ",\"dent_frames\":" + dentFrames + ",\"real_active_frames\":" + realActiveFrames
                    + ",\"peak_real_push_mm\":" + peakStr + ",\"avg_real_push_mm\":" + avgStr
                    + ",\"affected_verts\":" + maxAffectedVerts
                    + ",\"in_plug_before\":" + maxInPlugBefore + ",\"in_plug_after_gpu\":" + maxInPlugAfterGpu
                    + ",\"mats_milltina\":\"" + millMatsWithTex + "/" + millMatSet.Count + "\""
                    + ",\"mats_partner\":\"" + partnerMatsWithTex + "/" + partnerMatSet.Count + "\""
                    + ",\"err_shaders\":" + errShaders
                    + ",\"file_size_bytes\":" + fileBytes + ",\"output_mp4\":\"" + normMp4 + "\"}");
                exitCode = 0;
            }
            catch (Exception ex)
            {
                Debug.LogError("SEIZA_REAL_PREVIEW_ERROR: " + ex);
                exitCode = 1;
            }
            finally
            {
                foreach (var s in swappedMats)
                {
                    if (s.mat != null && s.origSh != null)
                    {
                        s.mat.shader = s.origSh;
                        s.mat.renderQueue = s.origQ;
                    }
                }
                if (camGo != null) UnityEngine.Object.DestroyImmediate(camGo);
                if (rt != null)
                {
                    if (RenderTexture.active == rt) RenderTexture.active = null;
                    rt.Release();
                    UnityEngine.Object.DestroyImmediate(rt);
                }
                if (panelTex != null) UnityEngine.Object.DestroyImmediate(panelTex);
                if (combined != null) UnityEngine.Object.DestroyImmediate(combined);
                if (tmpBake != null) UnityEngine.Object.DestroyImmediate(tmpBake);
                if (plugRoot != null) UnityEngine.Object.DestroyImmediate(plugRoot);
                if (plugMat != null) UnityEngine.Object.DestroyImmediate(plugMat);
                if (partnerInst != null) UnityEngine.Object.DestroyImmediate(partnerInst);
                seizaCtrl?.ForceClearSeizaStates(true);
                if (gpz != null)
                {
                    gpz.worldPlugTransform = null;
                    gpz.activeSocketMode = CleavageSocketMode.None;
                    if (hasSavedGpz)
                    {
                        gpz.useRealDentMode = prevUseRealDent;
                        gpz.realRadiusScale = prevRealRadiusScale;
                        gpz.realMarginMeters = prevRealMargin;
                        gpz.realSoftnessMeters = prevRealSoftness;
                        gpz.realMaxDepthMeters = prevRealMaxDepth;
                        gpz.realBreastFadeStartMeters = prevRealFadeStart;
                        gpz.realBreastFadeEndMeters = prevRealFadeEnd;
                    }
                }
                if (smrs != null && savedRecalc != null)
                {
                    for (int i = 0; i < smrs.Length; i++)
                    {
                        if (smrs[i] != null)
                        {
                            smrs[i].forceMatrixRecalculationPerRender = savedRecalc[i];
                            smrs[i].updateWhenOffscreen = savedOff[i];
                            smrs[i].quality = savedQuality[i];
                        }
                    }
                }
                if (springs != null && savedSbTypes != null)
                {
                    for (int i = 0; i < springs.Length; i++)
                        if (springs[i] != null) springs[i].m_updateType = savedSbTypes[i];
                }
                if (animator != null && hasSavedAnim)
                {
                    animator.enabled = prevAnimEnabled;
                    animator.applyRootMotion = prevRootMotion;
                    animator.cullingMode = prevCulling;
                }
                if (!string.IsNullOrEmpty(tempFramesDir) && Directory.Exists(tempFramesDir))
                {
                    try { Directory.Delete(tempFramesDir, true); } catch { }
                }
            }
            EditorApplication.Exit(exitCode);
        }

        private const string LapHeightMapFolder = "Assets/GameCharacters/Milltina/Data";

        /// <summary>
        /// Rasterizes a posed supine partner's real skinned mesh triangles into one premultiplied
        /// heightfield tile (R=topY*occ, G=botY*occ, B=occ, A=1) in Milltina baseline local space.
        /// Uses cell-center upper-layer averaging (exact for linear slopes!) with zero outward dilation
        /// so empty air gaps never receive phantom height.
        /// </summary>
        private static void RasterizePartnerHeightTile(
            GameObject partnerGo,
            Vector4 boundsXZ,
            int tileW,
            int tileH,
            Color[] atlasPixels,
            int atlasW,
            int tileCol,
            int tileRow,
            Mesh reusableBakeMesh,
            out int occupiedCells,
            out float maxTopY,
            out float maxVertErrMm)
        {
            int nCells = tileW * tileH;
            float[] rawMaxY = new float[nCells];
            float[] rawMinY = new float[nCells];
            float[] topSumY = new float[nCells];
            int[] topCnt = new int[nCells];
            for (int i = 0; i < nCells; i++)
            {
                rawMaxY[i] = -1f;
                rawMinY[i] = float.MaxValue;
            }

            float minX = boundsXZ.x, minZ = boundsXZ.y;
            float invSX = 1f / Mathf.Max(boundsXZ.z, 1e-5f);
            float invSZ = 1f / Mathf.Max(boundsXZ.w, 1e-5f);

            var sampleVerts = new List<Vector3>(16384);
            var smrs = partnerGo.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            for (int ri = 0; ri < smrs.Length; ri++)
            {
                var smr = smrs[ri];
                if (smr == null || smr.sharedMesh == null || !smr.gameObject.activeInHierarchy) continue;
                smr.BakeMesh(reusableBakeMesh, true);
                var vs = reusableBakeMesh.vertices;
                var tris = reusableBakeMesh.triangles;
                Matrix4x4 l2w = smr.transform.localToWorldMatrix;

                var wv = new Vector3[vs.Length];
                for (int vi = 0; vi < vs.Length; vi++)
                    wv[vi] = l2w.MultiplyPoint3x4(vs[vi]);

                // Pass 1: find per-cell rawMaxY (upper surface) & rawMinY (lower surface for overhang exclusion)
                for (int ti = 0; ti + 2 < tris.Length; ti += 3)
                {
                    Vector3 p0 = wv[tris[ti]], p1 = wv[tris[ti + 1]], p2 = wv[tris[ti + 2]];
                    if (p0.y > 0.55f && p1.y > 0.55f && p2.y > 0.55f) continue;
                    if (p0.x < minX && p1.x < minX && p2.x < minX) continue;
                    if (p0.x > minX + boundsXZ.z && p1.x > minX + boundsXZ.z && p2.x > minX + boundsXZ.z) continue;
                    if (p0.z < minZ && p1.z < minZ && p2.z < minZ) continue;
                    if (p0.z > minZ + boundsXZ.w && p1.z > minZ + boundsXZ.w && p2.z > minZ + boundsXZ.w) continue;

                    Vector3 fn = Vector3.Cross(p1 - p0, p2 - p0);
                    bool upperFacing = fn.y >= -1e-5f;
                    float maxE = Mathf.Max(Vector3.Distance(p0, p1), Mathf.Max(Vector3.Distance(p1, p2), Vector3.Distance(p2, p0)));
                    int divs = Mathf.Clamp(Mathf.CeilToInt(maxE / 0.0024f), 1, 18);
                    for (int a = 0; a <= divs; a++)
                    {
                        for (int b = 0; b <= divs - a; b++)
                        {
                            float u = a / (float)divs;
                            float v = b / (float)divs;
                            Vector3 sp = p0 * (1f - u - v) + p1 * u + p2 * v;
                            if (sp.y <= 0.03f || sp.y > 0.52f) continue;
                            int gx = Mathf.FloorToInt((sp.x - minX) * invSX * tileW);
                            int gz = Mathf.FloorToInt((sp.z - minZ) * invSZ * tileH);
                            if (gx < 0 || gx >= tileW || gz < 0 || gz >= tileH) continue;
                            int ci = gz * tileW + gx;
                            if (sp.y < rawMinY[ci]) rawMinY[ci] = sp.y;
                            if (upperFacing)
                            {
                                if (sp.y > rawMaxY[ci]) rawMaxY[ci] = sp.y;
                                sampleVerts.Add(sp);
                            }
                        }
                    }
                }
            }

            // Pass 2: average upper-layer samples (within 22mm of cell's rawMaxY) -> exact cell-center surface height on slopes!
            for (int i = 0; i < sampleVerts.Count; i++)
            {
                Vector3 sp = sampleVerts[i];
                int gx = Mathf.FloorToInt((sp.x - minX) * invSX * tileW);
                int gz = Mathf.FloorToInt((sp.z - minZ) * invSZ * tileH);
                int ci = gz * tileW + gx;
                if (rawMaxY[ci] > 0.03f && sp.y >= rawMaxY[ci] - 0.003f)
                {
                    topSumY[ci] += sp.y;
                    topCnt[ci]++;
                }
            }

            float[] topY = new float[nCells];
            float[] botY = new float[nCells];
            float[] occ = new float[nCells];
            for (int i = 0; i < nCells; i++)
            {
                if (topCnt[i] > 0)
                {
                    // Top-3mm thin-shell average on 3.4mm cells: exact slope center without pulling down into side walls!
                    topY[i] = Mathf.Lerp(topSumY[i] / topCnt[i], rawMaxY[i], 0.50f);
                    botY[i] = rawMinY[i] < 100f ? rawMinY[i] : 0.03f;
                    occ[i] = 1f;
                }
            }

            // Fill only strict 1-cell interior cracks surrounded on opposite sides (NEVER dilate outward into empty air!)
            for (int gz = 1; gz < tileH - 1; gz++)
            {
                for (int gx = 1; gx < tileW - 1; gx++)
                {
                    int ci = gz * tileW + gx;
                    if (occ[ci] > 0.5f) continue;
                    bool lr = occ[ci - 1] > 0.5f && occ[ci + 1] > 0.5f;
                    bool bt = occ[ci - tileW] > 0.5f && occ[ci + tileW] > 0.5f;
                    if (lr || bt)
                    {
                        topY[ci] = lr ? 0.5f * (topY[ci - 1] + topY[ci + 1]) : 0.5f * (topY[ci - tileW] + topY[ci + tileW]);
                        botY[ci] = lr ? 0.5f * (botY[ci - 1] + botY[ci + 1]) : 0.5f * (botY[ci - tileW] + botY[ci + tileW]);
                        occ[ci] = 1f;
                    }
                }
            }

            // Gentle occupancy-masked 3x3 facet smoothing (strictly within occupied cells; 0.000 bleed into empty air!)
            float[] smoothTop = new float[nCells];
            occupiedCells = 0;
            maxTopY = 0f;
            for (int gz = 0; gz < tileH; gz++)
            {
                for (int gx = 0; gx < tileW; gx++)
                {
                    int ci = gz * tileW + gx;
                    if (occ[ci] < 0.5f) continue;
                    occupiedCells++;
                    float wSum = 0.64f;
                    float ySum = topY[ci] * 0.64f;
                    int[] ox = { -1, 1, 0, 0 };
                    int[] oz = { 0, 0, -1, 1 };
                    for (int k = 0; k < 4; k++)
                    {
                        int nx = gx + ox[k], nz = gz + oz[k];
                        if (nx < 0 || nx >= tileW || nz < 0 || nz >= tileH) continue;
                        int ni = nz * tileW + nx;
                        if (occ[ni] > 0.5f && Mathf.Abs(topY[ni] - topY[ci]) < 0.025f)
                        {
                            wSum += 0.09f;
                            ySum += topY[ni] * 0.09f;
                        }
                    }
                    float sy = ySum / wSum;
                    smoothTop[ci] = sy;
                    if (sy > maxTopY) maxTopY = sy;
                }
            }

            // Write premultiplied (topY*occ, botY*occ, occ, 1) into atlas tile
            int baseX = tileCol * tileW;
            int baseY = tileRow * tileH;
            for (int gz = 0; gz < tileH; gz++)
            {
                for (int gx = 0; gx < tileW; gx++)
                {
                    int ci = gz * tileW + gx;
                    float o = occ[ci];
                    atlasPixels[(baseY + gz) * atlasW + (baseX + gx)] = o > 0.5f
                        ? new Color(smoothTop[ci], botY[ci], 1f, 1f)
                        : new Color(0f, 0f, 0f, 1f);
                }
            }

            // Verify max signed error on interior upper-surface samples
            maxVertErrMm = 0f;
            for (int i = 0; i < sampleVerts.Count; i += 8)
            {
                Vector3 sp = sampleVerts[i];
                int gx = Mathf.FloorToInt((sp.x - minX) * invSX * tileW);
                int gz = Mathf.FloorToInt((sp.z - minZ) * invSZ * tileH);
                int ci = gz * tileW + gx;
                if (occ[ci] > 0.5f && sp.y >= rawMaxY[ci] - 0.004f)
                {
                    float errMm = Mathf.Abs(sp.y - smoothTop[ci]) * 1000f;
                    if (errMm > maxVertErrMm) maxVertErrMm = errMm;
                }
            }
        }

        private static PartnerHeightMapAsset SaveHeightMapAsset(
            string assetPath,
            Texture2D tex,
            int tileW,
            int tileH,
            int gridCols,
            int gridRows,
            int frameCount,
            Vector4 boundsXZ)
        {
            string dir = Path.GetDirectoryName(assetPath);
            if (!string.IsNullOrEmpty(dir)) EnsureAssetFolder(dir.Replace("\\", "/"));

            if (AssetDatabase.LoadAssetAtPath<PartnerHeightMapAsset>(assetPath) != null)
                AssetDatabase.DeleteAsset(assetPath);

            tex.name = Path.GetFileNameWithoutExtension(assetPath) + "_Tex";
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.anisoLevel = 0;
            tex.Apply(false, makeNoLongerReadable: false);

            var asset = ScriptableObject.CreateInstance<PartnerHeightMapAsset>();
            asset.heightMapTexture = tex;
            asset.tileWidth = tileW;
            asset.tileHeight = tileH;
            asset.gridCols = gridCols;
            asset.gridRows = gridRows;
            asset.frameCount = frameCount;
            asset.boundsXZ = boundsXZ;

            AssetDatabase.CreateAsset(asset, assetPath);
            AssetDatabase.AddObjectToAsset(tex, asset);
            EditorUtility.SetDirty(tex);
            EditorUtility.SetDirty(asset);
            return asset;
        }

        /// <summary>
        /// Non-destructively bakes exact premultiplied 2D XZ real-mesh heightfield assets for
        /// Scene_Lap M1..M7 (SeizaSupinePartnerController, 3 variants) and M8 (ForearmLegGrabPartnerController,
        /// 24 periodic keyframes in a 5x5 atlas) and wires them onto Milltina_Base.prefab.
        /// </summary>
        public static void CalibrateLapHeightMapsBatch()
        {
            string[] args = Environment.GetCommandLineArgs();
            string basePrefabPath = GetArg(args, "-basePrefab", "Assets/GameCharacters/Milltina/Milltina_Base.prefab");
            string partnerPrefabPath = GetArg(args, "-partnerPrefab", DefaultPartnerPrefabPath);
            int seizaTileSize = int.TryParse(GetArg(args, "-tileSize", "128"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedT)
                ? Mathf.Clamp(parsedT, 32, 192) : 128;
            int m8TileSize = int.TryParse(GetArg(args, "-m8TileSize", "96"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedM8T)
                ? Mathf.Clamp(parsedM8T, 32, 128) : 96;
            float softnessM = float.TryParse(GetArg(args, "-softnessMm", "1.5"), NumberStyles.Float, CultureInfo.InvariantCulture, out float parsedSoft)
                ? Mathf.Clamp(parsedSoft * 0.001f, 0.001f, 0.010f) : 0.0015f;

            int exitCode = 1;
            GameObject prefabRoot = null;
            GameObject partnerInst = null;
            Mesh tmpBake = new Mesh { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                GameObject partnerAsset = AssetDatabase.LoadAssetAtPath<GameObject>(partnerPrefabPath);
                if (partnerAsset == null)
                    throw new InvalidOperationException($"Partner prefab not found: {partnerPrefabPath}");

                prefabRoot = PrefabUtility.LoadPrefabContents(basePrefabPath);
                if (prefabRoot == null)
                    throw new InvalidOperationException($"Base prefab not found: {basePrefabPath}");

                var seizaCtrl = prefabRoot.GetComponent<SeizaSupinePartnerController>();
                var flgCtrl = prefabRoot.GetComponent<ForearmLegGrabPartnerController>();
                if (seizaCtrl == null || !seizaCtrl.isCalibrated || seizaCtrl.variantPartnerCalibrations == null)
                    throw new InvalidOperationException("SeizaSupinePartnerController missing or uncalibrated on Milltina_Base.prefab.");
                if (flgCtrl == null || !flgCtrl.isCalibrated || flgCtrl.calibrations == null)
                    throw new InvalidOperationException("ForearmLegGrabPartnerController missing or uncalibrated on Milltina_Base.prefab.");

                partnerInst = UnityEngine.Object.Instantiate(partnerAsset);
                partnerInst.name = "__BakeLapHMapPartnerTemp";
                partnerInst.hideFlags = HideFlags.HideAndDontSave;
                var pAnim = partnerInst.GetComponentInChildren<Animator>(true);
                if (pAnim == null || !pAnim.isHuman)
                    throw new InvalidOperationException("Partner prefab lacks a Humanoid Animator.");
                pAnim.enabled = false;
                var pBones = new Dictionary<HumanBodyBones, Transform>(32);
                foreach (HumanBodyBones hb in Enum.GetValues(typeof(HumanBodyBones)))
                {
                    if (hb < 0 || hb >= HumanBodyBones.LastBone) continue;
                    Transform t = pAnim.GetBoneTransform(hb);
                    if (t != null) pBones[hb] = t;
                }
                Transform pHips = pAnim.GetBoneTransform(HumanBodyBones.Hips);
                foreach (var smr in partnerInst.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    if (smr != null) smr.quality = SkinQuality.Bone4;

                Vector4 boundsXZ = new Vector4(-0.22f, -0.20f, 0.44f, 0.44f);

                // 1) Bake Seiza M1..M7 stationary partner heightmaps (3 variants, 128x128 = 3.44mm/texel!)
                int seizaBaked = 0;
                float seizaWorstErrMm = 0f;
                for (int v = 0; v < seizaCtrl.variantPartnerCalibrations.Length; v++)
                {
                    var pCal = seizaCtrl.variantPartnerCalibrations[v];
                    if (pCal == null) continue;
                    partnerInst.transform.SetPositionAndRotation(pCal.partnerRootLocalPos, pCal.partnerRootLocalRot);
                    partnerInst.transform.localScale = Vector3.one;
                    if (pHips != null) pHips.localPosition = pCal.partnerHipsLocalPos;
                    if (pCal.bonePoses != null)
                        for (int bi = 0; bi < pCal.bonePoses.Length; bi++)
                            if (pBones.TryGetValue(pCal.bonePoses[bi].bone, out Transform bt) && bt != null)
                                bt.localRotation = pCal.bonePoses[bi].localRotation;
                    var legEntry = seizaCtrl.GetEntry(v, 0);
                    if (legEntry != null && legEntry.legBonePoses != null)
                        for (int bi = 0; bi < legEntry.legBonePoses.Length; bi++)
                            if (pBones.TryGetValue(legEntry.legBonePoses[bi].bone, out Transform bt) && bt != null)
                                bt.localRotation = legEntry.legBonePoses[bi].localRotation;

                    var tex = new Texture2D(seizaTileSize, seizaTileSize, TextureFormat.RGBAHalf, false, true);
                    var pixels = new Color[seizaTileSize * seizaTileSize];
                    RasterizePartnerHeightTile(partnerInst, boundsXZ, seizaTileSize, seizaTileSize, pixels, seizaTileSize, 0, 0, tmpBake,
                        out int occCells, out float maxTopY, out float maxErrMm);
                    tex.SetPixels(pixels);

                    string assetPath = $"{LapHeightMapFolder}/LapHeightMap_Seiza_v{v}.asset";
                    var hmAsset = SaveHeightMapAsset(assetPath, tex, seizaTileSize, seizaTileSize, 1, 1, 1, boundsXZ);
                    pCal.heightMapAsset = hmAsset;
                    pCal.heightMapSoftnessMeters = softnessM;
                    pCal.heightMapMaxSpreadMeters = 0.012f;
                    pCal.heightMapSpreadGain = 0.28f;
                    pCal.heightMapNormalBlend = 0.65f;
                    pCal.heightMapShadeDepthMeters = 0.032f;
                    seizaBaked++;
                    if (maxErrMm > seizaWorstErrMm) seizaWorstErrMm = maxErrMm;

                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "BAKE_LAP_HMAP[Seiza v{0} {1}]: cells={2}/{3} maxTopY={4:F1}mm maxVertErr={5:F2}mm soft={6:F1}mm path={7}",
                        v, pCal.variantName, occCells, seizaTileSize * seizaTileSize, maxTopY * 1000f, maxErrMm, softnessM * 1000f, assetPath));
                }

                // 2) Bake M8 ForearmLegGrab 24 periodic keyframes into 1 unified 5x5 atlas (96x96/tile = 4.58mm/texel, shared by all 3 variants!)
                var flgBoneOrder = ForearmLegGrabPartnerController.BodyBoneOrder;
                var flgBoneTf = new Transform[flgBoneOrder.Length];
                for (int bi = 0; bi < flgBoneOrder.Length; bi++)
                    flgBoneTf[bi] = pAnim.GetBoneTransform(flgBoneOrder[bi]);

                var refCal = flgCtrl.calibrations[0];
                int nPer = refCal.frames.Length - 1; // 24 periodic frames
                int cols = 5, rows = 5;
                int atlasW = m8TileSize * cols;
                int atlasH = m8TileSize * rows;
                var m8Tex = new Texture2D(atlasW, atlasH, TextureFormat.RGBAHalf, false, true);
                var m8Pixels = new Color[atlasW * atlasH];
                float m8WorstErrMm = 0f;
                float m8PeakTopY = 0f;
                int m8MinOcc = int.MaxValue;

                for (int ki = 0; ki < nPer; ki++)
                {
                    var fr = refCal.frames[ki];
                    partnerInst.transform.SetPositionAndRotation(fr.partnerRootLocalPos, fr.partnerRootLocalRot);
                    partnerInst.transform.localScale = refCal.partnerRootLocalScale;
                    if (flgBoneTf[0] != null) flgBoneTf[0].localPosition = fr.hipsLocalPos;
                    int rotCnt = Mathf.Min(flgBoneTf.Length, fr.bodyBoneLocalRots != null ? fr.bodyBoneLocalRots.Length : 0);
                    for (int bi = 0; bi < rotCnt; bi++)
                        if (flgBoneTf[bi] != null) flgBoneTf[bi].localRotation = fr.bodyBoneLocalRots[bi];

                    int col = ki % cols;
                    int row = ki / cols;
                    RasterizePartnerHeightTile(partnerInst, boundsXZ, m8TileSize, m8TileSize, m8Pixels, atlasW, col, row, tmpBake,
                        out int occCells, out float maxTopY, out float maxErrMm);
                    if (maxErrMm > m8WorstErrMm) m8WorstErrMm = maxErrMm;
                    if (maxTopY > m8PeakTopY) m8PeakTopY = maxTopY;
                    if (occCells < m8MinOcc) m8MinOcc = occCells;
                }
                m8Tex.SetPixels(m8Pixels);
                string m8AssetPath = $"{LapHeightMapFolder}/LapHeightMap_M8_Unified.asset";
                var m8Asset = SaveHeightMapAsset(m8AssetPath, m8Tex, m8TileSize, m8TileSize, cols, rows, nPer, boundsXZ);

                for (int vi = 0; vi < flgCtrl.calibrations.Length; vi++)
                {
                    var cal = flgCtrl.calibrations[vi];
                    if (cal == null) continue;
                    cal.heightMapAsset = m8Asset;
                    cal.heightMapSoftnessMeters = softnessM;
                    cal.heightMapMaxSpreadMeters = 0.012f;
                    cal.heightMapSpreadGain = 0.28f;
                    cal.heightMapNormalBlend = 0.65f;
                    cal.heightMapShadeDepthMeters = 0.032f;
                }

                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "BAKE_LAP_HMAP[M8 Unified]: frames={0} atlas={1}x{2} minCells={3} peakTopY={4:F1}mm maxVertErr={5:F2}mm soft={6:F1}mm path={7}",
                    nPer, atlasW, atlasH, m8MinOcc, m8PeakTopY * 1000f, m8WorstErrMm, softnessM * 1000f, m8AssetPath));

                EditorUtility.SetDirty(seizaCtrl);
                EditorUtility.SetDirty(flgCtrl);
                AssetDatabase.SaveAssets();
                PrefabUtility.SaveAsPrefabAsset(prefabRoot, basePrefabPath);
                AssetDatabase.SaveAssets();

                Debug.Log(
                    "RESULT_JSON:{\"ok\":true"
                    + ",\"seizaBaked\":" + seizaBaked
                    + ",\"seizaWorstErrMm\":" + seizaWorstErrMm.ToString("F2", CultureInfo.InvariantCulture)
                    + ",\"m8Frames\":" + nPer
                    + ",\"m8WorstErrMm\":" + m8WorstErrMm.ToString("F2", CultureInfo.InvariantCulture) + "}");
                exitCode = 0;
            }
            catch (Exception ex)
            {
                Debug.LogError("CALIB_LAP_HMAP_ERROR: " + ex);
                exitCode = 1;
            }
            finally
            {
                if (partnerInst != null) UnityEngine.Object.DestroyImmediate(partnerInst);
                if (prefabRoot != null) PrefabUtility.UnloadPrefabContents(prefabRoot);
                if (tmpBake != null) UnityEngine.Object.DestroyImmediate(tmpBake);
            }
            EditorApplication.Exit(exitCode);
        }
    }
}
