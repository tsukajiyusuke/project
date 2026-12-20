using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using VRM;
using VRGame.SoftBody;

namespace VRGame.Editor.PipelineTools
{
    public static partial class SupinePartnerPlacementTool
    {
        private static readonly (int idx, string idLabel, bool isLeftBreast, string clipPath)[] ApprovedKneel02Clips =
        {
            (0, "02-0", false, "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Kneel_007_Socket_RightBreastGrab.anim"),
            (1, "02-1", true,  "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Kneel_008_Socket_LeftBreastGrab.anim"),
        };

        /// <summary>
        /// Reusable parameterized diagnostic &amp; initial-pose 2x2 PNG preview capture tool for 02-series
        /// kneeling breast-grab + nipple-plug motions (02-0 RightBreastGrab, 02-1 LeftBreastGrab).
        /// Places the full upright partner model with CrotchApex + 3.0cm locked onto the nipple plug base,
        /// solves minimal natural torso lean + 2-bone analytical arm IK + forearm twist distribution so
        /// the already-placed ExternalTwoHandBreastGrabRig hands connect seamlessly to the partner's arms.
        /// Supports -diagnoseOnly true for Verify-First numeric validation before GPU rendering.
        /// </summary>
        public static void CaptureKneel02PartnerInitialPreviewsBatch()
        {
            int exitCode = 1;
            string[] args = Environment.GetCommandLineArgs();
            bool diagnoseOnly = string.Equals(GetArg(args, "-diagnoseOnly", "false"), "true", StringComparison.OrdinalIgnoreCase);

            GameObject partnerGo = null;
            UprightStandingPartnerSolver solver = null;
            GameObject extRigHost = null;
            ExternalTwoHandBreastGrabRig extHandsRig = null;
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
            bool hasSavedAnim = false;
            bool prevAnimEnabled = true;
            bool prevRootMotion = false;
            AnimatorCullingMode prevCulling = AnimatorCullingMode.AlwaysAnimate;
            SelfHandBreastRigController rig = null;
            SoftBodyBreastController ctrl = null;
            GPZOpenXRContactBridge gpz = null;
            bool hasSavedNipplePlugLen = false;
            float prevNipplePlugLen = 0.080f;
            float prevNippleDentReach = 0.125f;
            float prevRealMaxDepth = 0.050f, prevRealSoft = 0.020f, prevRealFadeStart = 0.020f, prevRealFadeEnd = 0.050f;

            try
            {
                if (!diagnoseOnly && SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                    throw new InvalidOperationException("GPU rendering required when -diagnoseOnly is false. Run with -Graphics.");

                string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
                string scenePath = GetArg(args, "-scenePath", DefaultScenePath);
                string partnerPrefabPath = GetArg(args, "-partnerPrefab", DefaultPartnerPrefabPath);
                int variantIndex = Mathf.Clamp(int.Parse(GetArg(args, "-variantIndex", "0"), CultureInfo.InvariantCulture), 0, 2);
                string motionIndicesArg = GetArg(args, "-motionIndices", "0,1");
                int panelW = int.Parse(GetArg(args, "-panelW", "512"), CultureInfo.InvariantCulture);
                int panelH = int.Parse(GetArg(args, "-panelH", "512"), CultureInfo.InvariantCulture);
                int headerH = 36;
                bool showPlug = !string.Equals(GetArg(args, "-showPlug", "true"), "false", StringComparison.OrdinalIgnoreCase);
                bool trimFloor = !string.Equals(GetArg(args, "-trimFloorForPartnerFeet", "true"), "false", StringComparison.OrdinalIgnoreCase);
                string fileSuffix = GetArg(args, "-fileSuffix", "");

                var baseCfg = UprightStandingPartnerSolver.Config.Default;
                baseCfg.PartnerScale = float.Parse(GetArg(args, "-partnerScale", "1.0"), CultureInfo.InvariantCulture);
                baseCfg.LegSpreadDeg = float.Parse(GetArg(args, "-legSpreadDeg", "0.0"), CultureInfo.InvariantCulture);
                bool recordVideo = string.Equals(GetArg(args, "-recordVideo", "false"), "true", StringComparison.OrdinalIgnoreCase);
                int videoFrames = Mathf.Clamp(int.Parse(GetArg(args, "-videoFrames", "120"), CultureInfo.InvariantCulture), 12, 360);
                int videoFps = Mathf.Clamp(int.Parse(GetArg(args, "-videoFps", "30"), CultureInfo.InvariantCulture), 15, 60);
                int diagVideoFrames = Mathf.Clamp(int.Parse(GetArg(args, "-diagVideoFrames", "0"), CultureInfo.InvariantCulture), 0, 240);
                string ffmpegExe = GetArg(args, "-ffmpegPath", @"D:\vr-workspace\tools\ffmpeg\bin\ffmpeg.exe");
                bool runCycle = recordVideo || diagVideoFrames > 0;
                baseCfg.KneeFlexDeg = float.Parse(GetArg(args, "-kneeFlexDeg", "0.0"), CultureInfo.InvariantCulture);
                baseCfg.PelvisPitchDeg = float.Parse(GetArg(args, "-pelvisPitchDeg", "0.0"), CultureInfo.InvariantCulture);
                baseCfg.SpinePitchDeg = float.Parse(GetArg(args, "-spinePitchDeg", "0.0"), CultureInfo.InvariantCulture);
                baseCfg.ChestPitchDeg = float.Parse(GetArg(args, "-chestPitchDeg", "0.0"), CultureInfo.InvariantCulture);
                baseCfg.BaseEmbedMeters = float.Parse(GetArg(args, "-baseEmbedMeters", "0.0"), CultureInfo.InvariantCulture);
                baseCfg.CrotchUpOffsetM = float.Parse(GetArg(args, "-crotchUpOffsetCm", "3.0"), CultureInfo.InvariantCulture) * 0.01f;
                baseCfg.AutoScaleToGround = string.Equals(GetArg(args, "-autoScaleToGround", "false"), "true", StringComparison.OrdinalIgnoreCase);
                baseCfg.AutoLegSpreadToGround = !string.Equals(GetArg(args, "-autoLegSpreadToGround", "true"), "false", StringComparison.OrdinalIgnoreCase);
                baseCfg.MaxAutoLegSpreadDeg = float.Parse(GetArg(args, "-maxAutoLegSpreadDeg", "68.0"), CultureInfo.InvariantCulture);
                baseCfg.TargetGroundY = float.Parse(GetArg(args, "-targetGroundY", "0.0"), CultureInfo.InvariantCulture);

                bool autoTorsoLean = string.Equals(GetArg(args, "-autoTorsoLean", "false"), "true", StringComparison.OrdinalIgnoreCase);
                bool autoTorsoYaw = !string.Equals(GetArg(args, "-autoTorsoYaw", "true"), "false", StringComparison.OrdinalIgnoreCase);
                float maxAutoYawDeg = float.Parse(GetArg(args, "-maxAutoYawDeg", "8.0"), CultureInfo.InvariantCulture);
                float targetMaxReach = float.Parse(GetArg(args, "-targetMaxReach", "0.88"), CultureInfo.InvariantCulture);
                float maxAutoLeanDeg = float.Parse(GetArg(args, "-maxAutoLeanDeg", "54.0"), CultureInfo.InvariantCulture);
                float maxClavicleTiltDeg = float.Parse(GetArg(args, "-maxClavicleTiltDeg", "26.0"), CultureInfo.InvariantCulture);
                float maxArmReachScale = float.Parse(GetArg(args, "-maxArmReachScale", "1.12"), CultureInfo.InvariantCulture);
                float plugBaseShiftCm = float.Parse(GetArg(args, "-plugBaseShiftCm", "3.2"), CultureInfo.InvariantCulture);
                float plugLengthCm = float.Parse(GetArg(args, "-plugLengthCm", "13.5"), CultureInfo.InvariantCulture);
                float plugEmbedInPartnerCm = float.Parse(GetArg(args, "-plugEmbedInPartnerCm", "3.0"), CultureInfo.InvariantCulture);
                float plugYawRightDeg = float.Parse(GetArg(args, "-plugYawRightDeg", "30.0"), CultureInfo.InvariantCulture);
                float closeContactEmbedCm = float.Parse(GetArg(args, "-closeContactEmbedCm", "1.8"), CultureInfo.InvariantCulture);
                bool unburiedPlugAtCrotch = !string.Equals(GetArg(args, "-unburiedPlugAtCrotch", "true"), "false", StringComparison.OrdinalIgnoreCase);
                bool partnerFollowPlugShift = string.Equals(GetArg(args, "-partnerFollowPlugShift", "false"), "true", StringComparison.OrdinalIgnoreCase);
                float handScaleOverride = float.Parse(GetArg(args, "-handScaleOverride", "0.0"), CultureInfo.InvariantCulture);
                bool applySolvedHandScale = !string.Equals(GetArg(args, "-applySolvedHandScale", "true"), "false", StringComparison.OrdinalIgnoreCase);
                bool lockPartnerNeck = !string.Equals(GetArg(args, "-lockPartnerNeck", "true"), "false", StringComparison.OrdinalIgnoreCase);
                string clipPathOverride = GetArg(args, "-clipPathOverride", "");

                string variantTag = variantIndex == 0 ? "cow100" : (variantIndex == 1 ? "cow0" : "plusxl");
                string outDirArg = GetArg(args, "-outputDir", $"work_unity/previews/kneel02_partner_init_{variantTag}");
                string outDirPath = Path.IsPathRooted(outDirArg) ? outDirArg : Path.GetFullPath(Path.Combine(projectRoot, outDirArg));
                if (!diagnoseOnly) Directory.CreateDirectory(outDirPath);

                var requestedIndices = new List<int>();
                foreach (string tok in motionIndicesArg.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    if (int.TryParse(tok.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int idx) &&
                        idx >= 0 && idx < ApprovedKneel02Clips.Length && !requestedIndices.Contains(idx))
                    {
                        requestedIndices.Add(idx);
                    }
                }
                if (requestedIndices.Count == 0)
                {
                    requestedIndices.Add(0);
                    requestedIndices.Add(1);
                }

                EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                var harness = UnityEngine.Object.FindObjectOfType<SoftBodyTestHarness>();
                if (harness == null || harness.variantInstances == null || variantIndex >= harness.variantInstances.Length)
                    throw new InvalidOperationException($"SoftBodyTestHarness or variantIndex={variantIndex} not found in {scenePath}");

                harness.SelectVariant(variantIndex);
                GameObject charGo = harness.variantInstances[variantIndex];
                if (charGo == null)
                    throw new InvalidOperationException($"Variant {variantIndex} instance is null.");

                floorGo = GameObject.Find("TestFloor");
                if (floorGo != null)
                {
                    savedFloorPos = floorGo.transform.position;
                    savedFloorScale = floorGo.transform.localScale;
                    hasSavedFloor = true;
                }

                animator = charGo.GetComponentInChildren<Animator>(true);
                ctrl = charGo.GetComponentInChildren<SoftBodyBreastController>(true);
                rig = charGo.GetComponentInChildren<SelfHandBreastRigController>(true);
                gpz = charGo.GetComponentInChildren<GPZOpenXRContactBridge>(true);
                springBones = charGo.GetComponentsInChildren<VRMSpringBone>(true);
                if (animator == null || ctrl == null || rig == null || gpz == null)
                    throw new InvalidOperationException("Missing required runtime components on Milltina variant.");

                millSmrs = charGo.GetComponentsInChildren<SkinnedMeshRenderer>(false);
                savedRecalc = new bool[millSmrs.Length];
                savedOff = new bool[millSmrs.Length];
                savedQuality = new SkinQuality[millSmrs.Length];
                var millMatSet = new HashSet<Material>();
                int millErrShaders = 0;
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
                        if (m == null) continue;
                        millMatSet.Add(m);
                        if (m.shader == null || m.shader.name.IndexOf("Error", StringComparison.OrdinalIgnoreCase) >= 0)
                            millErrShaders++;
                    }
                }
                int millMatsWithTex = 0;
                foreach (var m in millMatSet)
                {
                    if ((m.HasProperty("_MainTex") && m.GetTexture("_MainTex") != null) ||
                        (m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap") != null))
                        millMatsWithTex++;
                }
                if (millErrShaders > 0 || millMatsWithTex < millMatSet.Count)
                    throw new InvalidOperationException($"Milltina material completeness gate failed: Tex={millMatsWithTex}/{millMatSet.Count}, Err={millErrShaders}");

                var partnerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(partnerPrefabPath);
                if (partnerPrefab == null)
                    throw new FileNotFoundException($"Partner prefab not found: {partnerPrefabPath}");

                partnerGo = (GameObject)PrefabUtility.InstantiatePrefab(partnerPrefab);
                partnerGo.name = "__Kneel02UprightPartner";
                var partnerSmrs = partnerGo.GetComponentsInChildren<SkinnedMeshRenderer>(false);
                var partnerMatSet = new HashSet<Material>();
                int partnerErrShaders = 0;
                foreach (var smr in partnerSmrs)
                {
                    foreach (var m in smr.sharedMaterials)
                    {
                        if (m == null) continue;
                        partnerMatSet.Add(m);
                        if (m.shader == null || m.shader.name.IndexOf("Error", StringComparison.OrdinalIgnoreCase) >= 0)
                            partnerErrShaders++;
                    }
                }
                int partnerMatsWithTex = 0;
                foreach (var m in partnerMatSet)
                {
                    if ((m.HasProperty("_MainTex") && m.GetTexture("_MainTex") != null) ||
                        (m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap") != null))
                        partnerMatsWithTex++;
                }
                if (partnerErrShaders > 0 || partnerMatsWithTex < partnerMatSet.Count)
                    throw new InvalidOperationException($"Partner material completeness gate failed: Tex={partnerMatsWithTex}/{partnerMatSet.Count}, Err={partnerErrShaders}");

                solver = new UprightStandingPartnerSolver();
                if (!solver.Initialize(partnerGo))
                    throw new InvalidOperationException("UprightStandingPartnerSolver.Initialize failed.");

                // Capture rest-pose wrist edge lengths (LowerArm <-> Hand blend region) for quantitative wrist pinch/twist strain check
                var partnerAnim = solver.PartnerAnimator;
                Transform pLHandT = partnerAnim.GetBoneTransform(HumanBodyBones.LeftHand);
                Transform pRHandT = partnerAnim.GetBoneTransform(HumanBodyBones.RightHand);
                Transform pLLAT = partnerAnim.GetBoneTransform(HumanBodyBones.LeftLowerArm);
                Transform pRLAT = partnerAnim.GetBoneTransform(HumanBodyBones.RightLowerArm);
                SkinnedMeshRenderer partnerMainSmr = partnerSmrs.Length > 0 ? partnerSmrs[0] : null;
                foreach (var s in partnerSmrs)
                {
                    if (s != null && s.sharedMesh != null && (partnerMainSmr == null || s.sharedMesh.vertexCount > partnerMainSmr.sharedMesh.vertexCount))
                        partnerMainSmr = s;
                }
                var wristEdgesL = new List<(int a, int b, float restLen)>();
                var wristEdgesR = new List<(int a, int b, float restLen)>();
                var partnerNonHandVertIdxs = new List<int>();
                tmpBake = new Mesh();
                if (partnerMainSmr != null && partnerMainSmr.sharedMesh != null)
                {
                    var pMesh = partnerMainSmr.sharedMesh;
                    var pBones = partnerMainSmr.bones;
                    var pBws = pMesh.boneWeights;
                    var lHandTree = pLHandT != null ? new HashSet<Transform>(pLHandT.GetComponentsInChildren<Transform>(true)) : new HashSet<Transform>();
                    var rHandTree = pRHandT != null ? new HashSet<Transform>(pRHandT.GetComponentsInChildren<Transform>(true)) : new HashSet<Transform>();
                    var lHandSet = new HashSet<int>();
                    var rHandSet = new HashSet<int>();
                    int lLaIdx = -1, rLaIdx = -1;
                    for (int bi = 0; bi < pBones.Length; bi++)
                    {
                        if (pBones[bi] == null) continue;
                        if (lHandTree.Contains(pBones[bi])) lHandSet.Add(bi);
                        if (rHandTree.Contains(pBones[bi])) rHandSet.Add(bi);
                        if (pBones[bi] == pLLAT) lLaIdx = bi;
                        if (pBones[bi] == pRLAT) rLaIdx = bi;
                    }
                    var isWristVertL = new bool[pBws.Length];
                    var isWristVertR = new bool[pBws.Length];
                    for (int vi = 0; vi < pBws.Length; vi++)
                    {
                        var bw = pBws[vi];
                        float wHL = (lHandSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (lHandSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f)
                                  + (lHandSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (lHandSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                        float wHR = (rHandSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (rHandSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f)
                                  + (rHandSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (rHandSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                        float wLLa = (bw.boneIndex0 == lLaIdx ? bw.weight0 : 0f) + (bw.boneIndex1 == lLaIdx ? bw.weight1 : 0f)
                                   + (bw.boneIndex2 == lLaIdx ? bw.weight2 : 0f) + (bw.boneIndex3 == lLaIdx ? bw.weight3 : 0f);
                        float wRLa = (bw.boneIndex0 == rLaIdx ? bw.weight0 : 0f) + (bw.boneIndex1 == rLaIdx ? bw.weight1 : 0f)
                                   + (bw.boneIndex2 == rLaIdx ? bw.weight2 : 0f) + (bw.boneIndex3 == rLaIdx ? bw.weight3 : 0f);
                        if (wHL >= 0.08f && wLLa >= 0.08f) isWristVertL[vi] = true;
                        if (wHR >= 0.08f && wRLa >= 0.08f) isWristVertR[vi] = true;
                        if (wHL < 0.35f && wHR < 0.35f) partnerNonHandVertIdxs.Add(vi);
                    }
                    partnerMainSmr.BakeMesh(tmpBake, true);
                    var rVerts = tmpBake.vertices;
                    var rMat = partnerMainSmr.transform.localToWorldMatrix;
                    var tris = pMesh.triangles;
                    var seenEdge = new HashSet<long>();
                    void TryAddEdge(int a, int b, bool[] mask, List<(int, int, float)> dst)
                    {
                        if (!mask[a] && !mask[b]) return;
                        int lo = a < b ? a : b;
                        int hi = a < b ? b : a;
                        long key = ((long)lo << 32) | (uint)hi;
                        if (!seenEdge.Add(key)) return;
                        float len = Vector3.Distance(rMat.MultiplyPoint3x4(rVerts[lo]), rMat.MultiplyPoint3x4(rVerts[hi]));
                        if (len > 0.002f) dst.Add((lo, hi, len));
                    }
                    for (int ti = 0; ti + 2 < tris.Length; ti += 3)
                    {
                        int a = tris[ti], b = tris[ti + 1], c = tris[ti + 2];
                        TryAddEdge(a, b, isWristVertL, wristEdgesL);
                        TryAddEdge(b, c, isWristVertL, wristEdgesL);
                        TryAddEdge(c, a, isWristVertL, wristEdgesL);
                        TryAddEdge(a, b, isWristVertR, wristEdgesR);
                        TryAddEdge(b, c, isWristVertR, wristEdgesR);
                        TryAddEdge(c, a, isWristVertR, wristEdgesR);
                    }
                }

                if (!diagnoseOnly)
                {
                    var allSmrsForSwap = new List<SkinnedMeshRenderer>(millSmrs);
                    allSmrsForSwap.AddRange(partnerSmrs);
                    swappedMats = UnityPreviewRecorderTool.SwapTransparentLilToonForBatchmode(allSmrsForSwap.ToArray());
                }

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
                hasSavedAnim = true;
                animator.enabled = true;
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

                // Capture clean rest pose and initialize Milltina SoftBody / GPZ
                ctrl.EnsurePreset();
                ctrl.ApplyBodyShape();
                ctrl.SyncSpringBoneFromPreset();
                ctrl.ClearExternalBreastHolds();
                Vector3 restBLPos = ctrl.breastLeft != null ? ctrl.breastLeft.localPosition : Vector3.zero;
                Quaternion restBLRot = ctrl.breastLeft != null ? ctrl.breastLeft.localRotation : Quaternion.identity;
                Vector3 restBLScale = ctrl.breastLeft != null ? ctrl.breastLeft.localScale : Vector3.one;
                Vector3 restBRPos = ctrl.breastRight != null ? ctrl.breastRight.localPosition : Vector3.zero;
                Quaternion restBRRot = ctrl.breastRight != null ? ctrl.breastRight.localRotation : Quaternion.identity;
                Vector3 restBRScale = ctrl.breastRight != null ? ctrl.breastRight.localScale : Vector3.one;
                Quaternion restTipLRot = ctrl.breastTipLeft != null ? ctrl.breastTipLeft.localRotation : Quaternion.identity;
                Quaternion restTipRRot = ctrl.breastTipRight != null ? ctrl.breastTipRight.localRotation : Quaternion.identity;
                rig.CacheReferences();
                rig.ResetWeightsImmediate(0f, 0f, 0f, 0f, 0f, 0f);
                gpz.CacheReferences();
                gpz.CalibrateCleavageSockets(true);
                prevNipplePlugLen = gpz.nipplePlugLengthMeters;
                prevNippleDentReach = gpz.nippleDentReachMeters;
                prevRealMaxDepth = gpz.realMaxDepthMeters;
                prevRealSoft = gpz.realSoftnessMeters;
                prevRealFadeStart = gpz.realBreastFadeStartMeters;
                prevRealFadeEnd = gpz.realBreastFadeEndMeters;
                hasSavedNipplePlugLen = true;
                if (plugLengthCm > 1.0f)
                {
                    gpz.nipplePlugLengthMeters = plugLengthCm * 0.01f;
                    gpz.nippleDentReachMeters = Mathf.Max(gpz.nippleDentReachMeters, gpz.nipplePlugLengthMeters + 0.045f);
                }
                // On PlusXL, tighten GPZ_Real fade/depth so the nipple entry hole stays crisp while NEVER sucking
                // the distant lower breast contour upward during deep thrust (keeps PlusXL full big size constant!).
                if (ctrl.bodyShape == MilltinaNoBraBodyShape.NoBra_Big100_Cow100_PlusXL)
                {
                    gpz.realMaxDepthMeters = 0.032f;
                    gpz.realSoftnessMeters = 0.014f;
                    gpz.realBreastFadeStartMeters = 0.010f;
                    gpz.realBreastFadeEndMeters = 0.026f;
                }

                // Collect Milltina body region vertices for clearance audit (Head, Torso, BreastL, BreastR)
                var bodySmr = gpz.bodySkinnedMesh;
                var millHeadVerts = new List<int>();
                var millTorsoVerts = new List<int>();
                var millBreastLVerts = new List<int>();
                var millBreastRVerts = new List<int>();
                Transform millHeadBone = animator.GetBoneTransform(HumanBodyBones.Head);
                if (bodySmr != null && bodySmr.sharedMesh != null)
                {
                    var mBones = bodySmr.bones;
                    var mBws = bodySmr.sharedMesh.boneWeights;
                    var bLSet = new HashSet<int>();
                    var bRSet = new HashSet<int>();
                    var headSet = new HashSet<int>();
                    var torsoSet = new HashSet<int>();
                    var bLTree = ctrl.breastLeft != null ? new HashSet<Transform>(ctrl.breastLeft.GetComponentsInChildren<Transform>(true)) : new HashSet<Transform>();
                    var bRTree = ctrl.breastRight != null ? new HashSet<Transform>(ctrl.breastRight.GetComponentsInChildren<Transform>(true)) : new HashSet<Transform>();
                    var hTree = millHeadBone != null ? new HashSet<Transform>(millHeadBone.GetComponentsInChildren<Transform>(true)) : new HashSet<Transform>();
                    Transform mHips = animator.GetBoneTransform(HumanBodyBones.Hips);
                    Transform mSpine = animator.GetBoneTransform(HumanBodyBones.Spine);
                    Transform mChest = animator.GetBoneTransform(HumanBodyBones.Chest);
                    Transform mUChest = animator.GetBoneTransform(HumanBodyBones.UpperChest);
                    for (int bi = 0; bi < mBones.Length; bi++)
                    {
                        var bt = mBones[bi];
                        if (bt == null) continue;
                        if (bLTree.Contains(bt)) bLSet.Add(bi);
                        else if (bRTree.Contains(bt)) bRSet.Add(bi);
                        else if (hTree.Contains(bt)) headSet.Add(bi);
                        else if (bt == mHips || bt == mSpine || bt == mChest || bt == mUChest) torsoSet.Add(bi);
                    }
                    for (int vi = 0; vi < mBws.Length; vi += 2)
                    {
                        var bw = mBws[vi];
                        float wBL = (bLSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (bLSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) + (bLSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (bLSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                        float wBR = (bRSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (bRSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) + (bRSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (bRSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                        float wH  = (headSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (headSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) + (headSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (headSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                        float wT  = (torsoSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (torsoSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) + (torsoSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (torsoSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                        if (wBL >= 0.35f) millBreastLVerts.Add(vi);
                        else if (wBR >= 0.35f) millBreastRVerts.Add(vi);
                        else if (wH >= 0.40f) millHeadVerts.Add(vi);
                        else if (wT >= 0.40f) millTorsoVerts.Add(vi);
                    }
                }

                // Setup camera & RT only when rendering PNGs
                Camera cam = null;
                if (!diagnoseOnly)
                {
                    camGo = new GameObject("__Kneel02PreviewCam");
                    cam = camGo.AddComponent<Camera>();
                    cam.clearFlags = CameraClearFlags.SolidColor;
                    cam.backgroundColor = new Color(0.16f, 0.18f, 0.22f, 1f);
                    cam.fieldOfView = 32f;
                    cam.nearClipPlane = 0.05f;
                    cam.farClipPlane = 20f;
                    rt = new RenderTexture(panelW, panelH, 24, RenderTextureFormat.ARGB32);
                    rt.Create();
                    cam.targetTexture = rt;
                    panelTex = new Texture2D(panelW, panelH, TextureFormat.RGB24, false);
                    combined = new Texture2D(panelW * 2, panelH * 2 + headerH, TextureFormat.RGB24, false);

                    // Progressive GPU warm-up
                    cam.transform.position = new Vector3(1.8f, 0.9f, 1.4f);
                    cam.transform.LookAt(new Vector3(0f, 0.65f, 0.1f), Vector3.up);
                    for (int w = 0; w < 2; w++)
                    {
                        cam.Render();
                        RenderTexture.active = rt;
                        panelTex.ReadPixels(new Rect(0, 0, panelW, panelH), 0, 0, false);
                        RenderTexture.active = null;
                        GL.Flush();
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

                float MeasureWristMaxStrain(List<(int a, int b, float restLen)> edges, float partnerScale)
                {
                    if (partnerMainSmr == null || edges.Count == 0) return 1.0f;
                    partnerMainSmr.BakeMesh(tmpBake, true);
                    var verts = tmpBake.vertices;
                    var mat = partnerMainSmr.transform.localToWorldMatrix;
                    float maxStrain = 1.0f;
                    for (int i = 0; i < edges.Count; i++)
                    {
                        var e = edges[i];
                        float curLen = Vector3.Distance(mat.MultiplyPoint3x4(verts[e.a]), mat.MultiplyPoint3x4(verts[e.b]));
                        float expectedLen = e.restLen * partnerScale;
                        if (expectedLen < 1e-5f) continue;
                        float ratio = curLen / expectedLen;
                        float dev = ratio >= 1f ? ratio : (1f / Mathf.Max(0.1f, ratio));
                        if (dev > maxStrain) maxStrain = dev;
                    }
                    return maxStrain;
                }

                void MeasureClearanceVsPartnerNonHand(
                    Vector3[] millVertsW, List<int> millIdxList,
                    Vector3[] partnerPosW, Vector3[] partnerNrmW,
                    out float minSignedMm, out int penCount)
                {
                    minSignedMm = 999f;
                    penCount = 0;
                    if (millVertsW == null || millIdxList == null || millIdxList.Count == 0 || partnerPosW == null || partnerPosW.Length == 0)
                        return;

                    // Coarse spatial hash on partner non-hand verts (cell = 3cm)
                    const float invCell = 1f / 0.03f;
                    long Pack(int ix, int iy, int iz) => ((long)(ix + 4096) << 40) | ((long)(iy + 4096) << 20) | (uint)(iz + 4096);
                    var grid = new Dictionary<long, List<int>>(partnerNonHandVertIdxs.Count / 2);
                    for (int k = 0; k < partnerNonHandVertIdxs.Count; k++)
                    {
                        int pi = partnerNonHandVertIdxs[k];
                        Vector3 p = partnerPosW[pi];
                        long key = Pack(Mathf.FloorToInt(p.x * invCell), Mathf.FloorToInt(p.y * invCell), Mathf.FloorToInt(p.z * invCell));
                        if (!grid.TryGetValue(key, out var b)) { b = new List<int>(8); grid[key] = b; }
                        b.Add(pi);
                    }

                    for (int mi = 0; mi < millIdxList.Count; mi++)
                    {
                        Vector3 av = millVertsW[millIdxList[mi]];
                        int cx0 = Mathf.FloorToInt(av.x * invCell);
                        int cy0 = Mathf.FloorToInt(av.y * invCell);
                        int cz0 = Mathf.FloorToInt(av.z * invCell);
                        float bestSq = float.MaxValue;
                        int bestPi = -1;
                        for (int dx = -2; dx <= 2; dx++)
                        for (int dy = -2; dy <= 2; dy++)
                        for (int dz = -2; dz <= 2; dz++)
                        {
                            if (!grid.TryGetValue(Pack(cx0 + dx, cy0 + dy, cz0 + dz), out var bucket)) continue;
                            for (int bi = 0; bi < bucket.Count; bi++)
                            {
                                int pi = bucket[bi];
                                float dSq = (av - partnerPosW[pi]).sqrMagnitude;
                                if (dSq < bestSq) { bestSq = dSq; bestPi = pi; }
                            }
                        }
                        if (bestPi < 0) continue;
                        float d = Mathf.Sqrt(bestSq);
                        Vector3 diff = av - partnerPosW[bestPi];
                        float sDot = Vector3.Dot(diff, partnerNrmW[bestPi]);
                        float cosA = d > 1e-5f ? (sDot / d) : 0f;
                        float signedMm;
                        if (cosA < -0.22f && sDot < -0.0015f && d < 0.065f)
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

                float dt = 1f / 30f;
                var jsonItems = new StringBuilder();
                jsonItems.Append("[");
                bool firstItem = true;

                foreach (int mIdx in requestedIndices)
                {
                    var entry = ApprovedKneel02Clips[mIdx];
                    string resolvedClipPath = !string.IsNullOrWhiteSpace(clipPathOverride) ? clipPathOverride : entry.clipPath;
                    var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(resolvedClipPath);
                    if (clip == null)
                        throw new FileNotFoundException($"02-series clip not found: {resolvedClipPath}");

                    if (extHandsRig != null) { extHandsRig.Cleanup(); extHandsRig = null; }
                    if (extRigHost != null) { UnityEngine.Object.DestroyImmediate(extRigHost); extRigHost = null; }
                    if (plugRoot != null) { UnityEngine.Object.DestroyImmediate(plugRoot); plugRoot = null; }
                    if (plugMat != null) { UnityEngine.Object.DestroyImmediate(plugMat); plugMat = null; }

                    PlayableGraph graph = default;
                    try
                    {
                        // Reset Milltina state (including non-humanoid breast bones) cleanly in rest pose before calibrating sockets
                        animator.Rebind();
                        ctrl.ClearExternalBreastHolds();
                        if (ctrl.breastLeft != null) { ctrl.breastLeft.localPosition = restBLPos; ctrl.breastLeft.localRotation = restBLRot; ctrl.breastLeft.localScale = restBLScale; }
                        if (ctrl.breastRight != null) { ctrl.breastRight.localPosition = restBRPos; ctrl.breastRight.localRotation = restBRRot; ctrl.breastRight.localScale = restBRScale; }
                        if (ctrl.breastTipLeft != null) ctrl.breastTipLeft.localRotation = restTipLRot;
                        if (ctrl.breastTipRight != null) ctrl.breastTipRight.localRotation = restTipRRot;
                        var extHoldParams = ExternalBreastHoldParams.CreateTwoHandLiftDefault(1.0f);
                        ctrl.SetExternalBreastHold(entry.isLeftBreast, extHoldParams);

                        CleavageSocketMode nipMode = entry.isLeftBreast ? CleavageSocketMode.NippleLeft : CleavageSocketMode.NippleRight;
                        gpz.activeSocketMode = nipMode;
                        gpz.SetExternalTwoHandBreastGrab(true, entry.isLeftBreast, 1.0f, true);
                        gpz.CalibrateNippleSockets(true);

                        // Spawn hidden ExternalTwoHandBreastGrabRig solver clone on the exact same partner prefab
                        extRigHost = new GameObject("__Kneel02ExtHandsSolverHost");
                        extHandsRig = extRigHost.AddComponent<ExternalTwoHandBreastGrabRig>();
                        extHandsRig.grabBackDepthMeters = 0.006f;
                        extHandsRig.handScaleOverride = handScaleOverride;
                        extHandsRig.oppositeOutwardMeters = 0.017f;
                        extHandsRig.oppositeOutwardYawDeg = 22.0f;
                        extHandsRig.enableOppositeBreastOutwardSpread = true;
                        extHandsRig.useExactSkinFingerConformAllVariants = true;
                        extHandsRig.maskToHandsOnly = true;
                        if (!extHandsRig.Initialize(ctrl, bodySmr, gpz, partnerPrefab, false, entry.isLeftBreast))
                            throw new InvalidOperationException($"Failed to initialize ExternalTwoHandBreastGrabRig for {entry.idLabel}");
                        // Hide solver clone mesh so ONLY the unified full-body partnerGo renders (zero duplicate hands!)
                        if (extHandsRig.HandsSkinnedMesh != null)
                            extHandsRig.HandsSkinnedMesh.enabled = false;

                        graph = PlayableGraph.Create($"Kneel02Init_{entry.idLabel}");
                        graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                        var clipPlayable = AnimationClipPlayable.Create(graph, clip);
                        var animOut = AnimationPlayableOutput.Create(graph, "Anim", animator);
                        animOut.SetSourcePlayable(clipPlayable);

                        // Pass 1: Warm up SoftBody at t=0 (12 steps) so scanNips measures the TRUE settled kneeling cycle
                        // (avoids upright-rest transient at sf=0 inflating maxCycleY by ~4cm!)
                        float nipScanMinZ = float.MaxValue;
                        float nipScanMaxZ = float.MinValue;
                        float clipLen = Mathf.Max(0.1f, clip.length);
                        for (int sw = 0; sw < 12; sw++)
                        {
                            clipPlayable.SetTime(0f);
                            graph.Evaluate(0f);
                            for (int si = 0; si < springBones.Length; si++) springBones[si].ManualUpdate(dt);
                            ctrl.StepSoftBody(dt);
                        }
                        // On PlusXL, re-calibrate nipple sockets AFTER kneeling + ExternalBreastHold SoftBody warmup
                        // (so Breast_R.001 tip flex & 1.4x/1.2x/1.4x bone scale are settled when locating the true breast tip!)
                        if (ctrl.bodyShape == MilltinaNoBraBodyShape.NoBra_Big100_Cow100_PlusXL)
                        {
                            gpz.CalibrateNippleSockets(true);
                        }
                        var scanNips = new List<(Vector3 nipW, Vector3 insDirW)>(24);
                        for (int sf = 0; sf < 24; sf++)
                        {
                            float t = (sf / 24f) * clipLen;
                            clipPlayable.SetTime(t);
                            graph.Evaluate(0f);
                            for (int si = 0; si < springBones.Length; si++) springBones[si].ManualUpdate(dt);
                            ctrl.StepSoftBody(dt);
                            if (gpz.GetLiveCleavageSocketWorld(nipMode, out Vector3 scanNipW, out Vector3 scanInsDirW))
                            {
                                scanNips.Add((scanNipW, scanInsDirW));
                                if (scanNipW.z < nipScanMinZ) nipScanMinZ = scanNipW.z;
                                if (scanNipW.z > nipScanMaxZ) nipScanMaxZ = scanNipW.z;
                            }
                        }

                        // Pass 2: Settle Milltina + ExternalTwoHandBreastGrabRig at initial pose (t = 0)
                        // Run 18 warmup steps so _poseStepCount crosses frame 12 (live PlusXL breast re-calibration)
                        extHandsRig.ResetFittedPose();
                        for (int wf = 0; wf < 18; wf++)
                        {
                            clipPlayable.SetTime(0f);
                            graph.Evaluate(0f);
                            for (int si = 0; si < springBones.Length; si++) springBones[si].ManualUpdate(dt);
                            ctrl.StepSoftBody(dt);
                            extHandsRig.StepHandsPose();
                        }

                        if (!gpz.GetLiveCleavageSocketWorld(nipMode, out Vector3 liveNipW, out Vector3 liveInsDirW))
                            throw new InvalidOperationException($"Failed to query live nipple socket ({nipMode}) for {entry.idLabel}");

                        void ComputeCyclePlugAndPartnerAnchor(
                            Vector3 nipW, Vector3 insDirW, float phase01,
                            out Vector3 pBaseOut, out Vector3 pTipOut, out float depthOut, out float tipInOut, out Vector3 pAnchorOut, out Vector3 tiltedAxisOut)
                        {
                            // Rotate plug travel axis toward Partner's Right (+Y rotation in Unity left-handed coords turns -Z toward -X = Partner's Right)
                            // For mirrored 02-1 (isLeftBreast), mirror sign automatically so it points diagonally inward toward center chest.
                            float signedYaw = entry.isLeftBreast ? -plugYawRightDeg : plugYawRightDeg;
                            Vector3 ax = (Quaternion.AngleAxis(signedYaw, Vector3.up) * insDirW.normalized).normalized;
                            // On PlusXL, prevent steep downward plug pitch from diving into the lower breast wall at u=1
                            if (ctrl.bodyShape == MilltinaNoBraBodyShape.NoBra_Big100_Cow100_PlusXL && ax.y < -0.18f)
                            {
                                ax.y = -0.18f;
                                ax.Normalize();
                            }
                            tiltedAxisOut = ax;
                            float farGapM = Mathf.Max(0.005f, plugBaseShiftCm * 0.01f);
                            float closeEmbedM = Mathf.Max(0f, closeContactEmbedCm * 0.01f);
                            float embedPartnerM = Mathf.Max(0f, plugEmbedInPartnerCm * 0.01f);
                            float t01 = Mathf.Clamp01(phase01);

                            if (unburiedPlugAtCrotch)
                            {
                                // Anchor partner's CrotchPlus3 directly on the stroke line through nipW along tilted ax:
                                //   - u = 0 (furthest): CrotchPlus3 sits farGapM (~3.2cm) in front of nipple along -ax
                                //   - u = 1 (closest):  CrotchPlus3 advances to nipW + ax * closeEmbedM (0mm flush breast contact!)
                                //   - PlugBase is embedded embedPartnerM (~3.0cm) inside partner behind CrotchPlus3 along -ax,
                                //     with full 13.5cm total plug length extending forward along tilted ax!
                                Vector3 farAnchor = nipW - ax * farGapM;
                                Vector3 closeAnchor = nipW + ax * closeEmbedM;
                                pAnchorOut = Vector3.Lerp(farAnchor, closeAnchor, t01);
                                pBaseOut = pAnchorOut - ax * embedPartnerM;
                                pTipOut = pBaseOut + ax * gpz.nipplePlugLengthMeters;
                                depthOut = Vector3.Dot(pTipOut - nipW, ax);
                                tipInOut = depthOut - 0.018f;
                                return;
                            }

                            float origNipLen = gpz.nipplePlugLengthMeters;
                            gpz.nipplePlugLengthMeters = 0.080f;
                            gpz.ComputeNipplePlugPoseForPhase(nipW, ax, 0f,
                                out _, out _, out float dMin, out _, out _);
                            gpz.ComputeNipplePlugPoseForPhase(nipW, ax, 1f,
                                out _, out _, out float dMax, out float tipIn1, out _);
                            gpz.nipplePlugLengthMeters = origNipLen;

                            float dMaxEff = Mathf.Max(dMin + 0.012f, dMax - farGapM + closeEmbedM);
                            depthOut = Mathf.Lerp(dMin, dMaxEff, t01);
                            float approxGpuDent = Mathf.Max(0f, dMax - tipIn1);
                            tipInOut = depthOut - approxGpuDent;
                            pTipOut = nipW + ax * depthOut;
                            pBaseOut = pTipOut - ax * gpz.nipplePlugLengthMeters;
                            Vector3 ref8cmBase = pTipOut - ax * 0.080f;
                            pAnchorOut = partnerFollowPlugShift ? pBaseOut : (ref8cmBase + ax * farGapM);
                        }

                        float uFwd = Mathf.Clamp01((liveNipW.z - nipScanMinZ) / Mathf.Max(0.001f, nipScanMaxZ - nipScanMinZ));
                        float nipSpanMm = Mathf.Max(0f, (nipScanMaxZ - nipScanMinZ) * 1000f);
                        ComputeCyclePlugAndPartnerAnchor(liveNipW, liveInsDirW, uFwd,
                            out Vector3 plugBaseW, out Vector3 plugTipW, out float plugDepthM, out float tipInGpuM, out Vector3 partnerAnchorBaseW, out Vector3 plugAxisW);
                        Vector3 initAnchorFromPlug = partnerAnchorBaseW - plugBaseW;

                        // Find peak anchor Y & average anchor Z across the full clip so planted feet are calibrated at
                        // peak hip height -> 0.00mm foot slide and smooth knee flex across every frame of the cycle!
                        Vector3 plantedCalibAnchorW = partnerAnchorBaseW;
                        Vector3 midCycleAnchorW = partnerAnchorBaseW;
                        if (runCycle && scanNips.Count > 0)
                        {
                            float minCycleY = partnerAnchorBaseW.y, maxCycleY = partnerAnchorBaseW.y;
                            float minCycleZ = partnerAnchorBaseW.z, maxCycleZ = partnerAnchorBaseW.z;
                            float minCycleX = partnerAnchorBaseW.x, maxCycleX = partnerAnchorBaseW.x;
                            for (int si = 0; si < scanNips.Count; si++)
                            {
                                float su = Mathf.Clamp01((scanNips[si].nipW.z - nipScanMinZ) / Mathf.Max(0.001f, nipScanMaxZ - nipScanMinZ));
                                ComputeCyclePlugAndPartnerAnchor(scanNips[si].nipW, scanNips[si].insDirW, su,
                                    out Vector3 sPlugB, out _, out _, out _, out _, out _);
                                Vector3 sAnc = sPlugB + initAnchorFromPlug;
                                if (sAnc.y < minCycleY) minCycleY = sAnc.y;
                                if (sAnc.y > maxCycleY) maxCycleY = sAnc.y;
                                if (sAnc.z < minCycleZ) minCycleZ = sAnc.z;
                                if (sAnc.z > maxCycleZ) maxCycleZ = sAnc.z;
                                if (sAnc.x < minCycleX) minCycleX = sAnc.x;
                                if (sAnc.x > maxCycleX) maxCycleX = sAnc.x;
                            }
                            plantedCalibAnchorW = new Vector3(
                                0.5f * (minCycleX + maxCycleX),
                                maxCycleY + 0.015f,
                                0.5f * (minCycleZ + maxCycleZ));
                            midCycleAnchorW = new Vector3(
                                0.5f * (minCycleX + maxCycleX),
                                0.5f * (minCycleY + maxCycleY),
                                0.5f * (minCycleZ + maxCycleZ));
                        }

                        var plugRes = new SupineVerticalPlugResult
                        {
                            PlugBaseWorld = plugBaseW,
                            PlugTipWorld = plugTipW,
                            PlugAxisWorld = plugAxisW,
                            PlugRotationWorld = Quaternion.LookRotation(plugAxisW, Vector3.up),
                            PlugLengthM = gpz.nipplePlugLengthMeters,
                            PlugRadiusM = gpz.nipplePlugRadiusMeters
                        };
                        plugRoot = CreateSupineVerticalPlugVisual(plugRes, out plugMat);
                        if (!showPlug)
                        {
                            foreach (var mr in plugRoot.GetComponentsInChildren<MeshRenderer>(true)) mr.enabled = false;
                        }
                        gpz.worldPlugTransform = plugRoot.transform;
                        gpz.ApplyGPZContactsToRenderer();

                        // Extract exact solved left & right hand poses from ExternalTwoHandBreastGrabRig
                        if (!extHandsRig.TryGetSolvedHandPose(true, out var solvedL) ||
                            !extHandsRig.TryGetSolvedHandPose(false, out var solvedR))
                            throw new InvalidOperationException($"Failed to extract solved hand poses for {entry.idLabel}");

                        Vector3? millHeadPos = millHeadBone != null ? (Vector3?)millHeadBone.position : null;

                        // Pass 3: Solve full partner placement (CrotchApex + 3.0cm == plugBaseW, FootMinY == 0)
                        //         + auto-solved minimal natural forward torso lean + seamless 2-bone arm IK!
                        var bestCfg = baseCfg;
                        UprightStandingPartnerSolver.DiagnosticResult bestDiag = default;
                        UprightStandingPartnerSolver.ArmConnectionResult bestArmL = default;
                        UprightStandingPartnerSolver.ArmConnectionResult bestArmR = default;
                        float chosenLeanDeg = baseCfg.SpinePitchDeg + baseCfg.ChestPitchDeg;

                        if (autoTorsoLean)
                        {
                            float bestScore = float.MaxValue;
                            int steps = Mathf.Max(1, Mathf.RoundToInt(maxAutoLeanDeg / 2f));
                            for (int li = 0; li <= steps; li++)
                            {
                                float lean = Mathf.Lerp(0f, maxAutoLeanDeg, li / (float)steps);
                                var testCfg = baseCfg;
                                testCfg.SpinePitchDeg = lean * 0.55f;
                                testCfg.ChestPitchDeg = lean * 0.45f;
                                var dRes = solver.SolveAndPlace(partnerAnchorBaseW, plugAxisW, testCfg);
                                solver.ConnectArmsToTargetHands(
                                    solvedL, solvedR, out var aL, out var aR,
                                    applySolvedHandScale: applySolvedHandScale,
                                    maxClavicleTiltDeg: maxClavicleTiltDeg,
                                    avoidHeadPosWorld: millHeadPos,
                                    maxArmReachScale: 1.0f);

                                float maxReach = Mathf.Max(aL.ReachRatio, aR.ReachRatio);
                                float maxErrMm = Mathf.Max(aL.WristPosErrMm, aR.WristPosErrMm);
                                float avgFlex = 0.5f * (aL.WristFlexDeg + aR.WristFlexDeg);
                                float maxTwist = Mathf.Max(aL.WristTwistDeg, aR.WristTwistDeg);

                                float reachExcess = Mathf.Max(0f, maxReach - targetMaxReach);
                                float crampedPen = Mathf.Max(0f, 0.58f - Mathf.Min(aL.ReachRatio, aR.ReachRatio)) * 400f;
                                float score = maxErrMm * 80f + reachExcess * 2400f + crampedPen + avgFlex * 1.1f + maxTwist * 0.35f + lean * 0.55f;
                                if (score < bestScore)
                                {
                                    bestScore = score;
                                    bestCfg = testCfg;
                                    chosenLeanDeg = lean;
                                }
                            }
                        }
                        else if (autoTorsoYaw && maxAutoYawDeg > 0.5f)
                        {
                            // Strictly upright (Lean = 0 deg): gently optimize pure-Y Spine/Chest yaw so both shoulders
                            // balance distance to the grabbed breast without any forward torso lean!
                            float bestScore = float.MaxValue;
                            int steps = Mathf.Max(2, Mathf.RoundToInt(maxAutoYawDeg));
                            for (int yi = -steps; yi <= steps; yi++)
                            {
                                float yaw = (yi / (float)steps) * maxAutoYawDeg;
                                var testCfg = baseCfg;
                                testCfg.SpineYawDeg = yaw;
                                solver.SolveAndPlace(partnerAnchorBaseW, plugAxisW, testCfg);
                                solver.ConnectArmsToTargetHands(
                                    solvedL, solvedR, out var aL, out var aR,
                                    applySolvedHandScale: applySolvedHandScale,
                                    maxClavicleTiltDeg: maxClavicleTiltDeg,
                                    avoidHeadPosWorld: millHeadPos,
                                    maxArmReachScale: 1.0f);

                                float maxReach = Mathf.Max(aL.ReachRatio, aR.ReachRatio);
                                float maxErrMm = Mathf.Max(aL.WristPosErrMm, aR.WristPosErrMm);
                                float avgFlex = 0.5f * (aL.WristFlexDeg + aR.WristFlexDeg);
                                float score = maxErrMm * 80f + Mathf.Max(0f, maxReach - 0.94f) * 2400f + avgFlex * 0.8f + Mathf.Abs(yaw) * 0.35f;
                                if (score < bestScore)
                                {
                                    bestScore = score;
                                    bestCfg = testCfg;
                                }
                            }
                        }

                        // Final authoritative placement + planted-foot calibration + arm connection
                        bestDiag = solver.SolveAndPlace(runCycle ? plantedCalibAnchorW : partnerAnchorBaseW, plugAxisW, bestCfg);
                        if (runCycle)
                        {
                            solver.CapturePlantedFeetAnchor(plantedCalibAnchorW, midCycleAnchorW);
                            solver.StepHipsFollowTargetWithPlantedFeet(partnerAnchorBaseW, out _, out _, lockPartnerNeck);
                        }
                        solver.ConnectArmsToTargetHands(
                            solvedL, solvedR, out bestArmL, out bestArmR,
                            applySolvedHandScale: applySolvedHandScale,
                            maxClavicleTiltDeg: maxClavicleTiltDeg,
                            avoidHeadPosWorld: millHeadPos,
                            maxArmReachScale: maxArmReachScale);

                        // Trim TestFloor so feet never clip if partner stands slightly below 0
                        if (trimFloor && floorGo != null)
                        {
                            float floorY = Mathf.Min(0f, bestDiag.FootMinY - 0.002f);
                            floorGo.transform.position = new Vector3(savedFloorPos.x, floorY - 0.5f * savedFloorScale.y, savedFloorPos.z);
                        }

                        // Measure wrist skinning strain & Milltina vs Partner non-hand clearances
                        float wristStrainL = MeasureWristMaxStrain(wristEdgesL, bestDiag.AppliedScale);
                        float wristStrainR = MeasureWristMaxStrain(wristEdgesR, bestDiag.AppliedScale);

                        float headClrMm = 999f, torsoClrMm = 999f, oppBreastClrMm = 999f;
                        int headPen = 0, torsoPen = 0, oppBreastPen = 0;
                        float millMinY = 999f;
                        if (bodySmr != null && partnerMainSmr != null)
                        {
                            bodySmr.BakeMesh(tmpBake, true);
                            var mVerts = tmpBake.vertices;
                            var mMat = bodySmr.transform.localToWorldMatrix;
                            var mVertsW = new Vector3[mVerts.Length];
                            for (int vi = 0; vi < mVerts.Length; vi++)
                            {
                                mVertsW[vi] = mMat.MultiplyPoint3x4(mVerts[vi]);
                                if (mVertsW[vi].y < millMinY) millMinY = mVertsW[vi].y;
                            }

                            partnerMainSmr.BakeMesh(tmpBake, true);
                            tmpBake.RecalculateNormals();
                            var pVerts = tmpBake.vertices;
                            var pNrms = tmpBake.normals;
                            var pMat = partnerMainSmr.transform.localToWorldMatrix;
                            var pVertsW = new Vector3[pVerts.Length];
                            var pNrmsW = new Vector3[pNrms.Length];
                            for (int vi = 0; vi < pVerts.Length; vi++)
                            {
                                pVertsW[vi] = pMat.MultiplyPoint3x4(pVerts[vi]);
                                pNrmsW[vi] = pMat.MultiplyVector(pNrms[vi]).normalized;
                            }

                            MeasureClearanceVsPartnerNonHand(mVertsW, millHeadVerts, pVertsW, pNrmsW, out headClrMm, out headPen);
                            MeasureClearanceVsPartnerNonHand(mVertsW, millTorsoVerts, pVertsW, pNrmsW, out torsoClrMm, out torsoPen);
                            var oppVerts = entry.isLeftBreast ? millBreastRVerts : millBreastLVerts;
                            MeasureClearanceVsPartnerNonHand(mVertsW, oppVerts, pVertsW, pNrmsW, out oppBreastClrMm, out oppBreastPen);

                            // Measure Milltina back-of-chest minZ at breast height, grabbed breast CPU/GPU front Z,
                            // and partner pelvis front/back Z around plug axis so we know exact plug burial & contact gap!
                            var grabVerts = entry.isLeftBreast ? millBreastLVerts : millBreastRVerts;
                            float millBackZ = float.MaxValue;
                            for (int k = 0; k < millTorsoVerts.Count; k++)
                            {
                                Vector3 v = mVertsW[millTorsoVerts[k]];
                                if (Mathf.Abs(v.y - liveNipW.y) < 0.08f && Mathf.Abs(v.x - liveNipW.x) < 0.08f && v.z < millBackZ)
                                    millBackZ = v.z;
                            }
                            bodySmr.BakeMesh(tmpBake, true);
                            tmpBake.RecalculateNormals();
                            var mNrms = tmpBake.normals;
                            float grabCpuMaxZ = float.MinValue, grabGpuEntryMaxZ = float.MinValue, grabGpuOuterMaxZ = float.MinValue;
                            Vector3 grabCpuMaxZPos = liveNipW;
                            float grabChestMaxZ = float.MinValue;
                            Vector3 grabChestMaxZPos = liveNipW;
                            int grabCpuMaxZVi = -1;
                            for (int k = 0; k < grabVerts.Count; k++)
                            {
                                int vi = grabVerts[k];
                                Vector3 wp = mVertsW[vi];
                                Vector3 wn = mMat.MultiplyVector(mNrms[vi]).normalized;
                                if (wp.z > grabCpuMaxZ) { grabCpuMaxZ = wp.z; grabCpuMaxZPos = wp; grabCpuMaxZVi = vi; }
                                float czLoc = ctrl.chestBone.InverseTransformPoint(wp).z;
                                if (czLoc > grabChestMaxZ) { grabChestMaxZ = czLoc; grabChestMaxZPos = wp; }
                                float push = gpz.EvaluateRealDentPushMeters(wp, wn, plugBaseW, plugAxisW, gpz.nipplePlugLengthMeters, gpz.nipplePlugRadiusMeters);
                                Vector3 gpuP = wp - wn * push;
                                float radFromPlug = Vector3.Cross(wp - liveNipW, plugAxisW).magnitude;
                                if (radFromPlug >= 0.010f && radFromPlug <= 0.026f && gpuP.z > grabGpuEntryMaxZ) grabGpuEntryMaxZ = gpuP.z;
                                if (gpuP.z > grabGpuOuterMaxZ) grabGpuOuterMaxZ = gpuP.z;
                            }
                            // Also compute exact anatomical nipple centroid from (Wear bra)Nipple_ON BlendShape delta vertices
                            Vector3 anatNipPos = liveNipW;
                            int anatNipCount = 0;
                            if (bodySmr.sharedMesh != null)
                            {
                                var sm = bodySmr.sharedMesh;
                                int nipBs = -1;
                                for (int bsi = 0; bsi < sm.blendShapeCount; bsi++)
                                {
                                    if (string.Equals(sm.GetBlendShapeName(bsi), "(Wear bra)Nipple_ON", StringComparison.OrdinalIgnoreCase))
                                    { nipBs = bsi; break; }
                                }
                                if (nipBs >= 0)
                                {
                                    var dV = new Vector3[sm.vertexCount];
                                    sm.GetBlendShapeFrameVertices(nipBs, 0, dV, null, null);
                                    Vector3 sumNip = Vector3.zero;
                                    float sumW = 0f;
                                    for (int k = 0; k < grabVerts.Count; k++)
                                    {
                                        int vi = grabVerts[k];
                                        float mag = dV[vi].magnitude;
                                        if (mag > 0.0005f) { sumNip += mVertsW[vi] * mag; sumW += mag; anatNipCount++; }
                                    }
                                    if (sumW > 1e-6f) anatNipPos = sumNip / sumW;
                                }
                            }
                            Transform gbBone = entry.isLeftBreast ? ctrl.breastLeft : ctrl.breastRight;
                            Transform gbTip = entry.isLeftBreast ? ctrl.breastTipLeft : ctrl.breastTipRight;
                            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                "KNEEL02_NIPPLE_AUDIT[{0} {1}]: LiveNip=({2:F4},{3:F4},{4:F4}) | WorldMaxZTip=({5:F4},{6:F4},{7:F4}) d=({8:+0.0;-0.0},{9:+0.0;-0.0},{10:+0.0;-0.0})mm | ChestMaxZTip=({11:F4},{12:F4},{13:F4}) d=({14:+0.0;-0.0},{15:+0.0;-0.0},{16:+0.0;-0.0})mm | AnatNip(n={17})=({18:F4},{19:F4},{20:F4}) d=({21:+0.0;-0.0},{22:+0.0;-0.0},{23:+0.0;-0.0})mm | bScale={24} tipRot={25}",
                                entry.idLabel, variantTag,
                                liveNipW.x, liveNipW.y, liveNipW.z,
                                grabCpuMaxZPos.x, grabCpuMaxZPos.y, grabCpuMaxZPos.z,
                                (grabCpuMaxZPos.x - liveNipW.x) * 1000f, (grabCpuMaxZPos.y - liveNipW.y) * 1000f, (grabCpuMaxZPos.z - liveNipW.z) * 1000f,
                                grabChestMaxZPos.x, grabChestMaxZPos.y, grabChestMaxZPos.z,
                                (grabChestMaxZPos.x - liveNipW.x) * 1000f, (grabChestMaxZPos.y - liveNipW.y) * 1000f, (grabChestMaxZPos.z - liveNipW.z) * 1000f,
                                anatNipCount, anatNipPos.x, anatNipPos.y, anatNipPos.z,
                                (anatNipPos.x - liveNipW.x) * 1000f, (anatNipPos.y - liveNipW.y) * 1000f, (anatNipPos.z - liveNipW.z) * 1000f,
                                gbBone != null ? gbBone.localScale.ToString("F3") : "null",
                                gbTip != null ? gbTip.localRotation.eulerAngles.ToString("F1") : "null"));
                            float pPelvisMinZ = float.MaxValue, pPelvisMaxZ = float.MinValue;
                            for (int k = 0; k < partnerNonHandVertIdxs.Count; k++)
                            {
                                Vector3 v = pVertsW[partnerNonHandVertIdxs[k]];
                                if (Mathf.Abs(v.y - liveNipW.y) < 0.05f && Mathf.Abs(v.x - liveNipW.x) < 0.04f)
                                {
                                    if (v.z < pPelvisMinZ) pPelvisMinZ = v.z;
                                    if (v.z > pPelvisMaxZ) pPelvisMaxZ = v.z;
                                }
                            }
                            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                "KNEEL02_GEOM_AUDIT[{0} {1}]: NipZ={2:F4} MillBackZ={3:F4}(ChestThick={4:F1}mm) | GrabBreast(CpuMaxZ={5:F4} GpuEntryZ={6:F4} GpuOuterZ={7:F4}) | PartnerPelvisZ=[{8:F4}..{9:F4}](Thick={10:F1}mm) | PlugBase=({17:F4},{18:F4},{11:F4}) PlugTip=({19:F4},{20:F4},{12:F4}) Axis=({21:F3},{22:F3},{23:F3}) | CrotchToGpuEntryGap={13:+0.0;-0.0}mm CrotchToGpuOuterGap={14:+0.0;-0.0}mm | PlugBuriedInPartner={15:F1}mm TipClearToMillBack={16:+0.0;-0.0}mm",
                                entry.idLabel, variantTag, liveNipW.z, millBackZ, (liveNipW.z - millBackZ) * 1000f,
                                grabCpuMaxZ, grabGpuEntryMaxZ, grabGpuOuterMaxZ,
                                pPelvisMinZ, pPelvisMaxZ, (pPelvisMaxZ - pPelvisMinZ) * 1000f,
                                plugBaseW.z, plugTipW.z,
                                (partnerAnchorBaseW.z - grabGpuEntryMaxZ) * 1000f, (partnerAnchorBaseW.z - grabGpuOuterMaxZ) * 1000f,
                                Vector3.Dot(partnerAnchorBaseW - plugBaseW, plugAxisW) * 1000f, (plugTipW.z - millBackZ) * 1000f,
                                plugBaseW.x, plugBaseW.y, plugTipW.x, plugTipW.y, plugAxisW.x, plugAxisW.y, plugAxisW.z));
                        }

                        // Compute plug lateral accuracy
                        Vector3 closestOnPlug = plugBaseW + plugAxisW * Mathf.Clamp(Vector3.Dot(liveNipW - plugBaseW, plugAxisW), 0f, gpz.nipplePlugLengthMeters);
                        float plugLatMm = Vector3.Distance(liveNipW, closestOnPlug) * 1000f;

                        // Render 2x2 initial-pose PNG when !diagnoseOnly && !recordVideo
                        string outPngNorm = "";
                        long pngBytes = 0;
                        float meanLuma = 0f;
                        float sideSign = entry.isLeftBreast ? -1f : 1f;
                        Vector3 fullCenter = new Vector3(
                            0.5f * (charGo.transform.position.x + partnerAnchorBaseW.x),
                            Mathf.Clamp(0.5f * bestDiag.HeadTopMaxY, 0.55f, 0.85f),
                            0.5f * (charGo.transform.position.z + partnerAnchorBaseW.z) + 0.04f);
                        Vector3 closeCenter = new Vector3(
                            partnerAnchorBaseW.x,
                            0.5f * (partnerAnchorBaseW.y + 0.5f * (bestArmL.ElbowWorld.y + bestArmR.ElbowWorld.y)) - 0.04f,
                            0.5f * (liveNipW.z + partnerAnchorBaseW.z));

                        if (!diagnoseOnly && !recordVideo && combined != null)
                        {
                            LipsyncPipelineTool.FillRect(combined, 0, combined.height - headerH, combined.width, headerH, new Color32(18, 22, 30, 255));
                            string hdr = string.Format(CultureInfo.InvariantCulture,
                                "{0} {1} | S={2:F2} SPR={3:F1} LEAN={4:F0} | ERR={5:F2}MM | ELB={6:F0}/{7:F0} WRIST={8:F2}/{9:F2}MM",
                                entry.idLabel, variantTag.ToUpperInvariant(), bestDiag.AppliedScale, bestDiag.AppliedLegSpreadDeg,
                                chosenLeanDeg, bestDiag.ErrorVsPlugBaseMm.magnitude,
                                bestArmL.ElbowAngleDeg, bestArmR.ElbowAngleDeg, bestArmL.WristPosErrMm, bestArmR.WristPosErrMm);
                            LipsyncPipelineTool.DrawPixelTextTopDown(combined, 10, 10, 2, hdr, new Color32(235, 245, 255, 255));

                            RenderPanelAt(0, 0, fullCenter, sideSign * 90f, 7f, 2.75f, "SIDE FULL");
                            RenderPanelAt(1, 0, fullCenter, sideSign * 54f, 16f, 2.65f, "3/4 FULL");
                            RenderPanelAt(0, 1, closeCenter, sideSign * 42f, 14f, 0.92f, "CLOSE-UP 3/4 ARMS+HANDS");
                            RenderPanelAt(1, 1, closeCenter, sideSign * 86f, 6f, 0.88f, "CLOSE-UP SIDE PLUG+WRIST");

                            combined.Apply(false);
                            var pix = combined.GetPixels32();
                            double lumaSum = 0;
                            for (int pi = 0; pi < pix.Length; pi += 4)
                                lumaSum += 0.299 * pix[pi].r + 0.587 * pix[pi].g + 0.114 * pix[pi].b;
                            meanLuma = (float)(lumaSum / (pix.Length / 4));

                            string suffix = string.IsNullOrEmpty(fileSuffix) ? "" : ("_" + fileSuffix);
                            string pngFileName = $"{entry.idLabel.Replace("-", "_")}_{variantTag}_initial{suffix}.png";
                            string pngPath = Path.Combine(outDirPath, pngFileName);
                            File.WriteAllBytes(pngPath, combined.EncodeToPNG());
                            outPngNorm = pngPath.Replace("\\", "/");
                            pngBytes = new FileInfo(pngPath).Length;
                        }

                        // Pass 4 (optional): Full-cycle hip-follow verification (-diagVideoFrames N) or H.264 MP4 recording (-recordVideo true)
                        string outMp4Norm = "";
                        long mp4Bytes = 0;
                        if (runCycle)
                        {
                            int totalFrames = (recordVideo && !diagnoseOnly) ? videoFrames : Mathf.Max(12, diagVideoFrames);
                            float frameDt = 1f / videoFps;
                            string tempFramesDir = null;

                            // Pre-compute smoothed periodic plug/hip thrust trajectory & measure arm smoothness (step & jerk!)
                            solver.ResetArmSwivelContinuity();
                            float fixedArmScaleL = Mathf.Clamp(Mathf.Max(bestArmL.AppliedArmLengthScale, 1.0f) + 0.030f, 1.0f, Mathf.Max(maxArmReachScale, 1.18f));
                            float fixedArmScaleR = Mathf.Clamp(Mathf.Max(bestArmR.AppliedArmLengthScale, 1.0f) + 0.030f, 1.0f, Mathf.Max(maxArmReachScale, 1.18f));

                            // Pre-sample raw nipple & hand trajectories over totalFrames, then smooth normalized phase u(fi)
                            // and re-normalize to exact [0..1] so smoothing NEVER attenuates stroke amplitude!
                            var rawNipArr = new Vector3[totalFrames];
                            var rawInsDirArr = new Vector3[totalFrames];
                            var rawUArr = new float[totalFrames];
                            var rawHandPosL = new Vector3[totalFrames];
                            var rawHandRotL = new Quaternion[totalFrames];
                            var rawHandPosR = new Vector3[totalFrames];
                            var rawHandRotR = new Quaternion[totalFrames];

                            // Warm up 12 frames at t=0 before pre-sampling so fi=0 has ZERO startup transient!
                            for (int rw0 = 0; rw0 < 12; rw0++)
                            {
                                clipPlayable.SetTime(0f);
                                graph.Evaluate(0f);
                                for (int si = 0; si < springBones.Length; si++) springBones[si].ManualUpdate(frameDt);
                                ctrl.StepSoftBody(frameDt);
                                extHandsRig.StepHandsPose();
                            }

                            for (int fi = 0; fi < totalFrames; fi++)
                            {
                                float t = (fi * frameDt) % clipLen;
                                clipPlayable.SetTime(t);
                                graph.Evaluate(0f);
                                for (int si = 0; si < springBones.Length; si++) springBones[si].ManualUpdate(frameDt);
                                ctrl.StepSoftBody(frameDt);
                                extHandsRig.StepHandsPose();
                                if (gpz.GetLiveCleavageSocketWorld(nipMode, out Vector3 sNipW, out Vector3 sInsDirW))
                                {
                                    rawNipArr[fi] = sNipW;
                                    rawInsDirArr[fi] = sInsDirW.normalized;
                                    rawUArr[fi] = Mathf.Clamp01((sNipW.z - nipScanMinZ) / Mathf.Max(0.001f, nipScanMaxZ - nipScanMinZ));
                                }
                                if (extHandsRig.TryGetSolvedHandPose(true, out var shL)) { rawHandPosL[fi] = shL.HandWorldPos; rawHandRotL[fi] = shL.HandWorldRot; }
                                if (extHandsRig.TryGetSolvedHandPose(false, out var shR)) { rawHandPosR[fi] = shR.HandWorldPos; rawHandRotR[fi] = shR.HandWorldRot; }
                            }

                            // Non-circular (edge-clamped) zero-phase Gaussian helpers
                            float[] SmoothFloatArr(float[] src, float sigma, int rad, int passes)
                            {
                                var cur = (float[])src.Clone();
                                var buf = new float[totalFrames];
                                float[] wts = new float[rad * 2 + 1];
                                float wSum = 0f;
                                for (int k = -rad; k <= rad; k++) { wts[k + rad] = Mathf.Exp(-(k * k) / (2f * sigma * sigma)); wSum += wts[k + rad]; }
                                for (int k = 0; k < wts.Length; k++) wts[k] /= wSum;
                                for (int p = 0; p < passes; p++)
                                {
                                    for (int fi = 0; fi < totalFrames; fi++)
                                    {
                                        float acc = 0f;
                                        for (int k = -rad; k <= rad; k++)
                                            acc += cur[Mathf.Clamp(fi + k, 0, totalFrames - 1)] * wts[k + rad];
                                        buf[fi] = acc;
                                    }
                                    Array.Copy(buf, cur, totalFrames);
                                }
                                return cur;
                            }
                            Vector3[] SmoothVecArr(Vector3[] src, float sigma, int rad, int passes)
                            {
                                var cur = (Vector3[])src.Clone();
                                var buf = new Vector3[totalFrames];
                                float[] wts = new float[rad * 2 + 1];
                                float wSum = 0f;
                                for (int k = -rad; k <= rad; k++) { wts[k + rad] = Mathf.Exp(-(k * k) / (2f * sigma * sigma)); wSum += wts[k + rad]; }
                                for (int k = 0; k < wts.Length; k++) wts[k] /= wSum;
                                for (int p = 0; p < passes; p++)
                                {
                                    for (int fi = 0; fi < totalFrames; fi++)
                                    {
                                        Vector3 acc = Vector3.zero;
                                        for (int k = -rad; k <= rad; k++)
                                            acc += cur[Mathf.Clamp(fi + k, 0, totalFrames - 1)] * wts[k + rad];
                                        buf[fi] = acc;
                                    }
                                    Array.Copy(buf, cur, totalFrames);
                                }
                                return cur;
                            }
                            Quaternion[] SmoothQuatArr(Quaternion[] src, float sigma, int rad, int passes)
                            {
                                var cur = (Quaternion[])src.Clone();
                                var buf = new Quaternion[totalFrames];
                                float[] wts = new float[rad * 2 + 1];
                                float wSum = 0f;
                                for (int k = -rad; k <= rad; k++) { wts[k + rad] = Mathf.Exp(-(k * k) / (2f * sigma * sigma)); wSum += wts[k + rad]; }
                                for (int k = 0; k < wts.Length; k++) wts[k] /= wSum;
                                for (int p = 0; p < passes; p++)
                                {
                                    for (int fi = 0; fi < totalFrames; fi++)
                                    {
                                        Quaternion qRef = cur[fi];
                                        Vector4 acc = Vector4.zero;
                                        for (int k = -rad; k <= rad; k++)
                                        {
                                            Quaternion q = cur[Mathf.Clamp(fi + k, 0, totalFrames - 1)];
                                            float sgn = (qRef.x * q.x + qRef.y * q.y + qRef.z * q.z + qRef.w * q.w) < 0f ? -1f : 1f;
                                            float w = wts[k + rad] * sgn;
                                            acc.x += q.x * w; acc.y += q.y * w; acc.z += q.z * w; acc.w += q.w * w;
                                        }
                                        float mag = Mathf.Sqrt(acc.x * acc.x + acc.y * acc.y + acc.z * acc.z + acc.w * acc.w);
                                        buf[fi] = mag > 1e-6f ? new Quaternion(acc.x / mag, acc.y / mag, acc.z / mag, acc.w / mag) : qRef;
                                    }
                                    Array.Copy(buf, cur, totalFrames);
                                }
                                return cur;
                            }

                            // Smooth phase u(fi) with sigma=2.2 (2 passes) and re-normalize to exact [0.0 .. 1.0]!
                            // Guarantees 100% full stroke amplitude (exact furthest u=0 & exact breast-contact closest u=1)
                            // with silky zero-jerk velocity!
                            var smUArr = SmoothFloatArr(rawUArr, 2.2f, 5, 2);
                            float smUMin = float.MaxValue, smUMax = float.MinValue;
                            for (int fi = 0; fi < totalFrames; fi++)
                            {
                                if (smUArr[fi] < smUMin) smUMin = smUArr[fi];
                                if (smUArr[fi] > smUMax) smUMax = smUArr[fi];
                            }
                            float smUSpan = Mathf.Max(0.01f, smUMax - smUMin);
                            for (int fi = 0; fi < totalFrames; fi++)
                                smUArr[fi] = Mathf.Clamp01((smUArr[fi] - smUMin) / smUSpan);

                            var smNipArr = SmoothVecArr(rawNipArr, 2.0f, 4, 2);
                            var smoothPlugAxisArr = SmoothVecArr(rawInsDirArr, 2.2f, 5, 2);
                            var smoothPlugBaseArr = new Vector3[totalFrames];
                            var rawTipInArr = new float[totalFrames];
                            var rawDepthArr = new float[totalFrames];
                            var crotchToNipCpuArr = new float[totalFrames];
                            int closestFrameIdx = 0;
                            float maxSmU = -1f;
                            for (int fi = 0; fi < totalFrames; fi++)
                            {
                                Vector3 baseInsDir = smoothPlugAxisArr[fi].sqrMagnitude > 1e-6f ? smoothPlugAxisArr[fi].normalized : liveInsDirW.normalized;
                                ComputeCyclePlugAndPartnerAnchor(smNipArr[fi], baseInsDir, smUArr[fi],
                                    out smoothPlugBaseArr[fi], out _, out rawDepthArr[fi], out rawTipInArr[fi], out Vector3 fAnc, out Vector3 tiltedAx);
                                smoothPlugAxisArr[fi] = tiltedAx;
                                // Signed distance from nipple along -tiltedAx (positive = gap in front of CPU nipple, negative = embedded into GPU dent)
                                crotchToNipCpuArr[fi] = Vector3.Dot(fAnc - smNipArr[fi], -tiltedAx);
                                if (smUArr[fi] > maxSmU) { maxSmU = smUArr[fi]; closestFrameIdx = fi; }
                            }
                            var smoothHandPosL = SmoothVecArr(rawHandPosL, 1.8f, 4, 2);
                            var smoothHandPosR = SmoothVecArr(rawHandPosR, 1.8f, 4, 2);
                            var smoothHandRotL = SmoothQuatArr(rawHandRotL, 1.8f, 4, 2);
                            var smoothHandRotR = SmoothQuatArr(rawHandRotR, 1.8f, 4, 2);

                            // Compute constant fixedArmScaleL/R from the FURTHEST frame of the cycle (u = 0)
                            // so arms NEVER hit the 169.7 deg full-extension wall at the furthest point (0.00mm wrist error & zero snap!).
                            int furthestFrameIdx = 0;
                            float minSmU = float.MaxValue;
                            for (int fi = 0; fi < totalFrames; fi++)
                            {
                                if (smUArr[fi] < minSmU) { minSmU = smUArr[fi]; furthestFrameIdx = fi; }
                            }
                            solver.StepHipsFollowTargetWithPlantedFeet(smoothPlugBaseArr[furthestFrameIdx] + initAnchorFromPlug, out _, out _, lockPartnerNeck);
                            var farHandL = solvedL; farHandL.HandWorldPos = smoothHandPosL[furthestFrameIdx]; farHandL.HandWorldRot = smoothHandRotL[furthestFrameIdx];
                            var farHandR = solvedR; farHandR.HandWorldPos = smoothHandPosR[furthestFrameIdx]; farHandR.HandWorldRot = smoothHandRotR[furthestFrameIdx];
                            solver.ResetArmSwivelContinuity();
                            solver.ConnectArmsToTargetHands(
                                farHandL, farHandR, out var farArmL, out var farArmR,
                                applySolvedHandScale: applySolvedHandScale,
                                maxClavicleTiltDeg: maxClavicleTiltDeg,
                                avoidHeadPosWorld: millHeadPos,
                                maxArmReachScale: Mathf.Max(maxArmReachScale, 1.18f));
                            fixedArmScaleL = Mathf.Clamp(Mathf.Max(bestArmL.AppliedArmLengthScale, farArmL.AppliedArmLengthScale) + 0.015f, 1.0f, 1.20f);
                            fixedArmScaleR = Mathf.Clamp(Mathf.Max(bestArmR.AppliedArmLengthScale, farArmR.AppliedArmLengthScale) + 0.015f, 1.0f, 1.20f);
                            solver.StepHipsFollowTargetWithPlantedFeet(partnerAnchorBaseW, out _, out _, lockPartnerNeck);
                            solver.ResetArmSwivelContinuity();

                            // Re-settle Milltina cleanly at t=0 before authoritative playback loop
                            for (int rw = 0; rw < 12; rw++)
                            {
                                clipPlayable.SetTime(0f);
                                graph.Evaluate(0f);
                                for (int si = 0; si < springBones.Length; si++) springBones[si].ManualUpdate(frameDt);
                                ctrl.StepSoftBody(frameDt);
                                extHandsRig.StepHandsPose();
                            }

                            float minHipZ = float.MaxValue, maxHipZ = float.MinValue;
                            float minPlugZ = float.MaxValue, maxPlugZ = float.MinValue;
                            float maxFootSlideMm = 0f, minKneeDeg = 180f;
                            float maxWristErrMm = 0f;
                            float minElbL = 180f, maxElbL = 0f, minElbR = 180f, maxElbR = 0f;
                            float maxElbAngleStepDeg = 0f, maxElbPosStepMm = 0f, maxElbJerkMm = 0f;
                            int worstElbStepFrame = -1;
                            float prevElbAngL = 0f, prevElbAngR = 0f;
                            Vector3 prevElbPosL = Vector3.zero, prevElbPosR = Vector3.zero;
                            Vector3 prevElbVelL = Vector3.zero, prevElbVelR = Vector3.zero;
                            float minTipInCycleMm = float.MaxValue, maxDepthCycleMm = float.MinValue;
                            int dentCycleFrames = 0;
                            Vector3 initHipsPos = partnerAnim.GetBoneTransform(HumanBodyBones.Hips).position;
                            Vector3 initPlugToHipOffset = initHipsPos - plugBaseW;
                            float maxHipToPlugDriftMm = 0f;
                            Vector3 refNeckPos = solver.CurrentNeckWorldPos;
                            Quaternion refNeckRot = solver.CurrentNeckWorldRot;
                            float maxNeckPosDriftMm = 0f, maxNeckRotDriftDeg = 0f;
                            double lumaAccum = 0;
                            int lumaSamples = 0;

                            try
                            {
                                if (recordVideo && !diagnoseOnly)
                                {
                                    tempFramesDir = Path.Combine(outDirPath, $"_tmp_frames_{entry.idLabel.Replace("-", "_")}_{variantTag}");
                                    if (Directory.Exists(tempFramesDir)) Directory.Delete(tempFramesDir, true);
                                    Directory.CreateDirectory(tempFramesDir);
                                }

                                Transform pHipsT = partnerAnim.GetBoneTransform(HumanBodyBones.Hips);

                                for (int fi = 0; fi < totalFrames; fi++)
                                {
                                    float t = (fi * frameDt) % clipLen;
                                    clipPlayable.SetTime(t);
                                    graph.Evaluate(0f);
                                    for (int si = 0; si < springBones.Length; si++) springBones[si].ManualUpdate(frameDt);
                                    ctrl.StepSoftBody(frameDt);
                                    extHandsRig.StepHandsPose();

                                    Vector3 fPlugBaseW = smoothPlugBaseArr[fi];
                                    Vector3 fPlugAxisW = smoothPlugAxisArr[fi];
                                    plugRoot.transform.position = fPlugBaseW;
                                    plugRoot.transform.rotation = Quaternion.LookRotation(fPlugAxisW, Vector3.up);

                                    // Keep rigid 0.00mm world offset between partner pelvis anchor and smooth moving plug base
                                    Vector3 fAnchorW = fPlugBaseW + initAnchorFromPlug;
                                    solver.StepHipsFollowTargetWithPlantedFeet(fAnchorW, out float fSlideMm, out float fKneeDeg, lockPartnerNeck);
                                    float fNeckPosMm = Vector3.Distance(solver.CurrentNeckWorldPos, refNeckPos) * 1000f;
                                    float fNeckRotDeg = Quaternion.Angle(solver.CurrentNeckWorldRot, refNeckRot);
                                    if (fNeckPosMm > maxNeckPosDriftMm) maxNeckPosDriftMm = fNeckPosMm;
                                    if (fNeckRotDeg > maxNeckRotDriftDeg) maxNeckRotDriftDeg = fNeckRotDeg;

                                    if (extHandsRig.TryGetSolvedHandPose(true, out var fHandL) &&
                                        extHandsRig.TryGetSolvedHandPose(false, out var fHandR))
                                    {
                                        fHandL.HandWorldPos = smoothHandPosL[fi];
                                        fHandL.HandWorldRot = smoothHandRotL[fi];
                                        fHandR.HandWorldPos = smoothHandPosR[fi];
                                        fHandR.HandWorldRot = smoothHandRotR[fi];

                                        Vector3? fHeadPos = millHeadBone != null ? (Vector3?)millHeadBone.position : null;
                                        solver.ConnectArmsToTargetHands(
                                            fHandL, fHandR, out var fArmL, out var fArmR,
                                            applySolvedHandScale: applySolvedHandScale,
                                            maxClavicleTiltDeg: maxClavicleTiltDeg,
                                            avoidHeadPosWorld: fHeadPos,
                                            maxArmReachScale: maxArmReachScale,
                                            fixedArmScaleL: fixedArmScaleL,
                                            fixedArmScaleR: fixedArmScaleR);
                                        maxWristErrMm = Mathf.Max(maxWristErrMm, Mathf.Max(fArmL.WristPosErrMm, fArmR.WristPosErrMm));
                                        if (fArmL.ElbowAngleDeg < minElbL) minElbL = fArmL.ElbowAngleDeg;
                                        if (fArmL.ElbowAngleDeg > maxElbL) maxElbL = fArmL.ElbowAngleDeg;
                                        if (fArmR.ElbowAngleDeg < minElbR) minElbR = fArmR.ElbowAngleDeg;
                                        if (fArmR.ElbowAngleDeg > maxElbR) maxElbR = fArmR.ElbowAngleDeg;

                                        if (fi >= 1)
                                        {
                                            float angStep = Mathf.Max(Mathf.Abs(fArmL.ElbowAngleDeg - prevElbAngL), Mathf.Abs(fArmR.ElbowAngleDeg - prevElbAngR));
                                            if (angStep > maxElbAngleStepDeg) { maxElbAngleStepDeg = angStep; worstElbStepFrame = fi; }
                                            Vector3 vL = fArmL.ElbowWorld - prevElbPosL;
                                            Vector3 vR = fArmR.ElbowWorld - prevElbPosR;
                                            maxElbPosStepMm = Mathf.Max(maxElbPosStepMm, Mathf.Max(vL.magnitude, vR.magnitude) * 1000f);
                                            if (fi >= 2)
                                            {
                                                maxElbJerkMm = Mathf.Max(maxElbJerkMm, Mathf.Max((vL - prevElbVelL).magnitude, (vR - prevElbVelR).magnitude) * 1000f);
                                            }
                                            prevElbVelL = vL;
                                            prevElbVelR = vR;
                                        }
                                        prevElbAngL = fArmL.ElbowAngleDeg;
                                        prevElbAngR = fArmR.ElbowAngleDeg;
                                        prevElbPosL = fArmL.ElbowWorld;
                                        prevElbPosR = fArmR.ElbowWorld;
                                    }

                                    gpz.ApplyGPZContactsToRenderer();
                                    if (gpz.LastDentActive) dentCycleFrames++;

                                    if (fSlideMm > maxFootSlideMm) maxFootSlideMm = fSlideMm;
                                    if (fKneeDeg < minKneeDeg) minKneeDeg = fKneeDeg;
                                    if (rawTipInArr[fi] * 1000f < minTipInCycleMm) minTipInCycleMm = rawTipInArr[fi] * 1000f;
                                    if (rawDepthArr[fi] * 1000f > maxDepthCycleMm) maxDepthCycleMm = rawDepthArr[fi] * 1000f;
                                    if (pHipsT != null)
                                    {
                                        float hz = pHipsT.position.z;
                                        if (hz < minHipZ) minHipZ = hz;
                                        if (hz > maxHipZ) maxHipZ = hz;
                                        float driftMm = Vector3.Distance(pHipsT.position - fPlugBaseW, initPlugToHipOffset) * 1000f;
                                        if (driftMm > maxHipToPlugDriftMm) maxHipToPlugDriftMm = driftMm;
                                    }
                                    if (fPlugBaseW.z < minPlugZ) minPlugZ = fPlugBaseW.z;
                                    if (fPlugBaseW.z > maxPlugZ) maxPlugZ = fPlugBaseW.z;

                                    if (recordVideo && !diagnoseOnly && combined != null)
                                    {
                                        LipsyncPipelineTool.FillRect(combined, 0, combined.height - headerH, combined.width, headerH, new Color32(18, 22, 30, 255));
                                        string vHdr = string.Format(CultureInfo.InvariantCulture,
                                            "{0} {1} | F={2:D3}/{3:D3} | PLUG={4:F1}CM HIP-FOLLOW SMOOTH",
                                            entry.idLabel, variantTag.ToUpperInvariant(), fi + 1, totalFrames, gpz.nipplePlugLengthMeters * 100f);
                                        LipsyncPipelineTool.DrawPixelTextTopDown(combined, 10, 10, 2, vHdr, new Color32(235, 245, 255, 255));

                                        RenderPanelAt(0, 0, fullCenter, sideSign * 90f, 7f, 2.75f, "SIDE FULL");
                                        RenderPanelAt(1, 0, fullCenter, sideSign * 54f, 16f, 2.65f, "3/4 FULL");
                                        RenderPanelAt(0, 1, closeCenter, sideSign * 42f, 14f, 0.92f, "CLOSE-UP 3/4 ARMS+HANDS");
                                        RenderPanelAt(1, 1, closeCenter, sideSign * 86f, 6f, 0.88f, "CLOSE-UP SIDE PLUG+WRIST");

                                        combined.Apply(false);
                                        if (fi == 0 || fi == totalFrames / 2)
                                        {
                                            var pix = combined.GetPixels32();
                                            double ls = 0;
                                            for (int pi = 0; pi < pix.Length; pi += 8)
                                                ls += 0.299 * pix[pi].r + 0.587 * pix[pi].g + 0.114 * pix[pi].b;
                                            lumaAccum += ls / (pix.Length / 8);
                                            lumaSamples++;
                                        }
                                        File.WriteAllBytes(Path.Combine(tempFramesDir, $"frame_{fi:D4}.png"), combined.EncodeToPNG());
                                    }
                                }

                                if (recordVideo && !diagnoseOnly && tempFramesDir != null)
                                {
                                    string suffix = string.IsNullOrEmpty(fileSuffix) ? "" : ("_" + fileSuffix);
                                    string mp4Name = $"{entry.idLabel.Replace("-", "_")}_{variantTag}_hipfollow{suffix}.mp4";
                                    string mp4Path = Path.Combine(outDirPath, mp4Name);
                                    string ffArgs = $"-y -framerate {videoFps} -i \"{Path.Combine(tempFramesDir, "frame_%04d.png")}\" -c:v libx264 -pix_fmt yuv420p -crf 21 -movflags +faststart \"{mp4Path}\"";
                                    var psi = new System.Diagnostics.ProcessStartInfo
                                    {
                                        FileName = ffmpegExe,
                                        Arguments = ffArgs,
                                        UseShellExecute = false,
                                        RedirectStandardOutput = true,
                                        RedirectStandardError = true,
                                        CreateNoWindow = true
                                    };
                                    using (var proc = System.Diagnostics.Process.Start(psi))
                                    {
                                        string ffErr = proc.StandardError.ReadToEnd();
                                        proc.WaitForExit();
                                        if (proc.ExitCode != 0)
                                            throw new InvalidOperationException($"ffmpeg failed (code {proc.ExitCode}): {ffErr}");
                                    }
                                    outMp4Norm = mp4Path.Replace("\\", "/");
                                    mp4Bytes = new FileInfo(mp4Path).Length;
                                    if (lumaSamples > 0) meanLuma = (float)(lumaAccum / lumaSamples);
                                }

                                float hipSpanMm = (maxHipZ > minHipZ) ? (maxHipZ - minHipZ) * 1000f : 0f;
                                float plugSpanMm = (maxPlugZ > minPlugZ) ? (maxPlugZ - minPlugZ) * 1000f : 0f;
                                float maxCrotchNipGapMm = float.MinValue, minCrotchNipGapMm = float.MaxValue;
                                for (int fi = 0; fi < totalFrames; fi++)
                                {
                                    float gMm = crotchToNipCpuArr[fi] * 1000f;
                                    if (gMm > maxCrotchNipGapMm) maxCrotchNipGapMm = gMm;
                                    if (gMm < minCrotchNipGapMm) minCrotchNipGapMm = gMm;
                                }
                                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                    "KNEEL02_VIDEO_DIAG[{0} {1}]: Frames={2} FPS={3} ClipLen={24:F2}s PlugLen={20:F1}cm | HipZSpan={4:F1}mm PlugZSpan={5:F1}mm HipPlugDriftMax={6:F2}mm NeckDrift(Pos={29:F2}mm Rot={30:F2}deg) | " +
                                    "CrotchToNipCpu=[{26:+0.0;-0.0}..{27:+0.0;-0.0}]mm(F{28}) | " +
                                    "FootSlideMax={7:F2}mm MinKnee={8:F1}deg | WristErrMax={9:F2}mm ElbL=[{10:F1}..{11:F1}]deg ElbR=[{12:F1}..{13:F1}]deg Smooth(ElbAngStep={21:F2}deg@F{25} ElbPosStep={22:F2}mm ElbJerk={23:F2}mm) | " +
                                    "Dent={14}/{2} MinTipIn={15:+0.0;-0.0}mm MaxDepth={16:+0.0;-0.0}mm | Mp4={17} ({18}B Luma={19:F1})",
                                    entry.idLabel, variantTag, totalFrames, videoFps,
                                    hipSpanMm, plugSpanMm, maxHipToPlugDriftMm,
                                    maxFootSlideMm, minKneeDeg, maxWristErrMm,
                                    minElbL, maxElbL, minElbR, maxElbR,
                                    dentCycleFrames, minTipInCycleMm, maxDepthCycleMm,
                                    string.IsNullOrEmpty(outMp4Norm) ? "DIAG_ONLY" : Path.GetFileName(outMp4Norm), mp4Bytes, meanLuma,
                                    gpz.nipplePlugLengthMeters * 100f, maxElbAngleStepDeg, maxElbPosStepMm, maxElbJerkMm, clipLen, worstElbStepFrame,
                                    minCrotchNipGapMm, maxCrotchNipGapMm, closestFrameIdx, maxNeckPosDriftMm, maxNeckRotDriftDeg));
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
                            "KNEEL02_PARTNER_DIAG[{0} {1} {2}]: Scale={3:F3} Spread={4:F1}deg Lean={5:F1}deg(Sp={6:F1}/Ch={7:F1}/Yaw={54:+0.0;-0.0}) | " +
                            "PlugBase=({8:F4},{9:F4},{10:F4}) CrotchPlus3=({11:F4},{12:F4},{13:F4}) Err={14:F2}mm | " +
                            "PartnerFootMinY={15:+0.0000;-0.0000}m MillMinY={16:F4}m | " +
                            "ArmL(Reach={17:F3} Elb={18:F1}deg WErr={19:F2}mm WFlex={20:F1}deg WTw={21:F1}deg FRoll={52:+0.0;-0.0}deg Clav={22:F1}deg AScale={55:F3} HScale={23:F3} Strain={24:F2}x) | " +
                            "ArmR(Reach={25:F3} Elb={26:F1}deg WErr={27:F2}mm WFlex={28:F1}deg WTw={29:F1}deg FRoll={53:+0.0;-0.0}deg Clav={30:F1}deg AScale={56:F3} HScale={31:F3} Strain={32:F2}x) | " +
                            "Hands(NativeLen={33:F1}cm PalmGap={34:+0.0;-0.0}/{35:+0.0;-0.0}mm FingGap={36:+0.0;-0.0}/{37:+0.0;-0.0}mm TipClr={38:F1}mm) | " +
                            "ClearVsPartner(Head={39:+0.0;-0.0}mm/P={40} Torso={41:+0.0;-0.0}mm/P={42} OppBreast={43:+0.0;-0.0}mm/P={44}) | " +
                            "Dent={45} Lat={46:F1}mm Depth={47:+0.0;-0.0}mm TipIn={48:+0.0;-0.0}mm(u0={57:F2},Span={58:F1}mm,Shift={59:+0.0;-0.0}cm) | Png={49} ({50}B Luma={51:F1})",
                            entry.idLabel, variantTag, clip.name, bestDiag.AppliedScale, bestDiag.AppliedLegSpreadDeg,
                            chosenLeanDeg, bestCfg.SpinePitchDeg, bestCfg.ChestPitchDeg,
                            plugBaseW.x, plugBaseW.y, plugBaseW.z,
                            bestDiag.CrotchPlus3World.x, bestDiag.CrotchPlus3World.y, bestDiag.CrotchPlus3World.z,
                            bestDiag.ErrorVsPlugBaseMm.magnitude,
                            bestDiag.FootMinY, millMinY,
                            bestArmL.ReachRatio, bestArmL.ElbowAngleDeg, bestArmL.WristPosErrMm, bestArmL.WristFlexDeg, bestArmL.WristTwistDeg, bestArmL.ClavicleTiltDeg, bestArmL.AppliedHandLocalScale, wristStrainL,
                            bestArmR.ReachRatio, bestArmR.ElbowAngleDeg, bestArmR.WristPosErrMm, bestArmR.WristFlexDeg, bestArmR.WristTwistDeg, bestArmR.ClavicleTiltDeg, bestArmR.AppliedHandLocalScale, wristStrainR,
                            extHandsRig.NativeAvgHandLengthMeters * 100f,
                            extHandsRig.LastOuterPalmSkinGapMeters * 1000f, extHandsRig.LastInnerPalmSkinGapMeters * 1000f,
                            extHandsRig.LastOuterFingerMeanGapMeters * 1000f, extHandsRig.LastInnerFingerMeanGapMeters * 1000f,
                            extHandsRig.LastMinTipClearanceMeters * 1000f,
                            headClrMm, headPen, torsoClrMm, torsoPen, oppBreastClrMm, oppBreastPen,
                            gpz.LastDentActive, plugLatMm, plugDepthM * 1000f, tipInGpuM * 1000f,
                            string.IsNullOrEmpty(outPngNorm) ? "DIAG_ONLY" : Path.GetFileName(outPngNorm), pngBytes, meanLuma,
                            bestArmL.ForearmRollDeg, bestArmR.ForearmRollDeg, bestCfg.SpineYawDeg, bestArmL.AppliedArmLengthScale, bestArmR.AppliedArmLengthScale,
                            uFwd, nipSpanMm, plugBaseShiftCm));

                        if (!firstItem) jsonItems.Append(",");
                        firstItem = false;
                        jsonItems.Append("{");
                        jsonItems.Append("\"id\":\"" + entry.idLabel + "\"");
                        jsonItems.Append(",\"clip\":\"" + clip.name + "\"");
                        jsonItems.Append(",\"applied_scale\":" + bestDiag.AppliedScale.ToString("F4", CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"applied_leg_spread_deg\":" + bestDiag.AppliedLegSpreadDeg.ToString("F2", CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"torso_lean_deg\":" + chosenLeanDeg.ToString("F1", CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"crotch_err_mm\":" + bestDiag.ErrorVsPlugBaseMm.magnitude.ToString("F3", CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"partner_foot_min_y_m\":" + bestDiag.FootMinY.ToString("F4", CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"arm_l_reach\":" + bestArmL.ReachRatio.ToString("F3", CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"arm_r_reach\":" + bestArmR.ReachRatio.ToString("F3", CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"arm_l_elbow_deg\":" + bestArmL.ElbowAngleDeg.ToString("F1", CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"arm_r_elbow_deg\":" + bestArmR.ElbowAngleDeg.ToString("F1", CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"wrist_err_l_mm\":" + bestArmL.WristPosErrMm.ToString("F2", CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"wrist_err_r_mm\":" + bestArmR.WristPosErrMm.ToString("F2", CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"wrist_flex_l_deg\":" + bestArmL.WristFlexDeg.ToString("F1", CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"wrist_flex_r_deg\":" + bestArmR.WristFlexDeg.ToString("F1", CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"wrist_twist_l_deg\":" + bestArmL.WristTwistDeg.ToString("F1", CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"wrist_twist_r_deg\":" + bestArmR.WristTwistDeg.ToString("F1", CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"wrist_strain_l\":" + wristStrainL.ToString("F2", CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"wrist_strain_r\":" + wristStrainR.ToString("F2", CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"hand_scale\":" + bestArmL.AppliedHandLocalScale.ToString("F3", CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"head_clear_mm\":" + headClrMm.ToString("F1", CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"head_pen_verts\":" + headPen.ToString(CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"torso_clear_mm\":" + torsoClrMm.ToString("F1", CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"torso_pen_verts\":" + torsoPen.ToString(CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"opp_breast_clear_mm\":" + oppBreastClrMm.ToString("F1", CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"opp_breast_pen_verts\":" + oppBreastPen.ToString(CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"dent_active\":" + (gpz.LastDentActive ? "true" : "false"));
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

                string json = "{"
                    + "\"status\":\"ok\""
                    + ",\"diagnose_only\":" + (diagnoseOnly ? "true" : "false")
                    + ",\"variant\":\"" + variantTag + "\""
                    + ",\"milltina_mats\":\"" + millMatsWithTex + "/" + millMatSet.Count + "\""
                    + ",\"partner_mats\":\"" + partnerMatsWithTex + "/" + partnerMatSet.Count + "\""
                    + ",\"err_shaders\":" + (millErrShaders + partnerErrShaders).ToString(CultureInfo.InvariantCulture)
                    + ",\"motion_count\":" + requestedIndices.Count.ToString(CultureInfo.InvariantCulture)
                    + ",\"motions\":" + jsonItems.ToString()
                    + "}";
                Debug.Log("RESULT_JSON:" + json);
                exitCode = 0;
            }
            catch (Exception ex)
            {
                Debug.LogError("KNEEL02_PARTNER_ERROR: " + ex);
                exitCode = 1;
            }
            finally
            {
                UnityPreviewRecorderTool.RestoreSwappedMaterials(swappedMats);
                if (camGo != null) UnityEngine.Object.DestroyImmediate(camGo);
                if (rt != null)
                {
                    if (RenderTexture.active == rt) RenderTexture.active = null;
                    rt.Release();
                    UnityEngine.Object.DestroyImmediate(rt);
                }
                if (panelTex != null) UnityEngine.Object.DestroyImmediate(panelTex);
                if (combined != null) UnityEngine.Object.DestroyImmediate(combined);
                if (plugRoot != null) UnityEngine.Object.DestroyImmediate(plugRoot);
                if (plugMat != null) UnityEngine.Object.DestroyImmediate(plugMat);
                if (tmpBake != null) UnityEngine.Object.DestroyImmediate(tmpBake);
                if (extHandsRig != null) extHandsRig.Cleanup();
                if (extRigHost != null) UnityEngine.Object.DestroyImmediate(extRigHost);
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
                    rig.ResetWeightsImmediate(0f, 0f, 0f, 0f, 0f, 0f);
                }
                if (ctrl != null) ctrl.ClearExternalBreastHolds();
                SoftBodyContactSource.ClearAllRegistered();
                if (gpz != null)
                {
                    gpz.worldPlugTransform = null;
                    gpz.activeSocketMode = CleavageSocketMode.None;
                    gpz.SetExternalTwoHandBreastGrab(false, false, 0f, false);
                    if (hasSavedNipplePlugLen)
                    {
                        gpz.nipplePlugLengthMeters = prevNipplePlugLen;
                        gpz.nippleDentReachMeters = prevNippleDentReach;
                        gpz.realMaxDepthMeters = prevRealMaxDepth;
                        gpz.realSoftnessMeters = prevRealSoft;
                        gpz.realBreastFadeStartMeters = prevRealFadeStart;
                        gpz.realBreastFadeEndMeters = prevRealFadeEnd;
                    }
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
                if (animator != null && hasSavedAnim)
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
