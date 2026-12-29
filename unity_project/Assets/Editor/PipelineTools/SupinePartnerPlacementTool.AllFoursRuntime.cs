using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using VRM;
using VRGame.SoftBody;
using VRGame.UI;

namespace VRGame.Editor.PipelineTools
{
    public static partial class SupinePartnerPlacementTool
    {
        private struct ApprovedAllFoursClipSpec
        {
            public int motionIndex;
            public string idLabel;
            public string clipName;
            public string clipPath;
            public float groinZOffsetMeters;
            public bool followCleavage;
            public float maxYawDeg;
        }

        private static readonly ApprovedAllFoursClipSpec[] ApprovedAllFoursClips = new[]
        {
            new ApprovedAllFoursClipSpec
            {
                motionIndex = 0,
                idLabel = "AF-0",
                clipName = "PZ1_AllFours_001_Grind",
                clipPath = "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_AllFours_001_Grind.anim",
                groinZOffsetMeters = 0.0f,
                followCleavage = false,
                maxYawDeg = 42.0f
            },
            new ApprovedAllFoursClipSpec
            {
                motionIndex = 1,
                idLabel = "AF-1",
                clipName = "PZ1_AllFours_002_Twist",
                clipPath = "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_AllFours_002_Twist.anim",
                groinZOffsetMeters = -0.035f,
                followCleavage = true,
                maxYawDeg = 42.0f
            }
        };

        /// <summary>
        /// Calibrates and wires production runtime AllFoursUpperBodyPostureController
        /// (PostureMode=2, MotionIndex=0..1: PZ1_AllFours_001_Grind &amp; PZ1_AllFours_002_Twist)
        /// across all 3 body variants (Cow100 / Cow0 / PlusXL):
        ///   - Exact approved editor placement (Scale=1.0, LegSpread=54deg, ArmDown=48deg,
        ///     GroinZOffset=0.0/-0.035, PlugBaseEmbed=4mm, SternumClear=3mm, BreastPush=0.28, BreastSquish=0.70,
        ///     root-fixed cleavage-follow on 002_Twist MaxYaw=42deg)
        ///   - Saves calibrated AllFoursPartnerCalibration[6] onto Milltina_Base.prefab
        ///   - Ensures CharacterMotionController.controller PostureMode=2 states carry allFoursMotionIndex.
        /// </summary>
        public static void CalibrateAndWireAllFoursRuntimeBatch()
        {
            int exitCode = 1;
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                bool diagnoseOnly = string.Equals(GetArg(args, "-diagnoseOnly", "false"), "true", StringComparison.OrdinalIgnoreCase);
                string scenePath = GetArg(args, "-scenePath", DefaultScenePath);
                string basePrefabPath = GetArg(args, "-basePrefab", "Assets/GameCharacters/Milltina/Milltina_Base.prefab");
                string controllerPath = GetArg(args, "-controllerPath", "Assets/GameCharacters/Common/Motions/CharacterMotionController.controller");
                string partnerPrefabPath = GetArg(args, "-partnerPrefab", DefaultPartnerPrefabPath);

                var partnerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(partnerPrefabPath);
                if (partnerPrefab == null)
                    throw new FileNotFoundException($"Partner prefab not found: {partnerPrefabPath}");

                const float partnerScale = 1.0f;
                const float legSpreadDeg = 54.0f;
                const float armDownDeg = 48.0f;
                const float plugBaseEmbed = 0.004f;
                const float plugZOffset = 0.0f;
                const float plugTiltOverrideDeg = -1.0f;
                const float plugSternumClearMm = 3.0f;
                const float breastPushGain = 0.28f;
                const float breastSquishGain = 0.70f;

                var clipAssets = new AnimationClip[ApprovedAllFoursClips.Length];
                for (int m = 0; m < ApprovedAllFoursClips.Length; m++)
                {
                    clipAssets[m] = AssetDatabase.LoadAssetAtPath<AnimationClip>(ApprovedAllFoursClips[m].clipPath);
                    if (clipAssets[m] == null)
                        throw new FileNotFoundException($"Missing AllFours clip: {ApprovedAllFoursClips[m].clipPath}");
                }

                var calibratedAll = new AllFoursPartnerCalibration[6];
                int passCount = 0;

                for (int vIdx = 0; vIdx < 3; vIdx++)
                {
                    string vTag = vIdx == 0 ? "cow100" : (vIdx == 1 ? "cow0" : "plusxl");
                    Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                    if (!scene.IsValid()) throw new InvalidOperationException($"Failed to open scene: {scenePath}");

                    var harness = UnityEngine.Object.FindFirstObjectByType<SoftBodyTestHarness>();
                    if (harness == null || harness.variantInstances == null || vIdx >= harness.variantInstances.Length)
                        throw new InvalidOperationException($"SoftBodyTestHarness or variant {vIdx} missing in {scenePath}");

                    harness.PrepareDeterministicDemo();
                    harness.SelectVariant(vIdx);
                    if (harness.handTargetTransform != null) harness.handTargetTransform.gameObject.SetActive(false);
                    if (harness.physicsHand != null) harness.physicsHand.gameObject.SetActive(false);
                    GameObject charGo = harness.variantInstances[vIdx];
                    if (charGo == null) throw new InvalidOperationException($"Variant {vIdx} instance null.");
                    SoftBodyContactSource.ClearAllRegistered();

                    Vector3 baseOrigW = charGo.transform.position;
                    Quaternion baseRotW = charGo.transform.rotation;
                    Quaternion invBaseRotW = Quaternion.Inverse(baseRotW);

                    var animator = charGo.GetComponentInChildren<Animator>(true);
                    var ctrl = charGo.GetComponentInChildren<SoftBodyBreastController>(true);
                    var gpz = charGo.GetComponent<GPZOpenXRContactBridge>() ?? charGo.GetComponentInChildren<GPZOpenXRContactBridge>(true);
                    var springBones = charGo.GetComponentsInChildren<VRMSpringBone>(true);
                    var savedSbTypes = new VRMSpringBone.SpringBoneUpdateType[springBones.Length];
                    for (int i = 0; i < springBones.Length; i++)
                    {
                        savedSbTypes[i] = springBones[i].m_updateType;
                        springBones[i].m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual;
                        springBones[i].Setup(force: true);
                    }

                    try
                    {
                        ctrl.EnsurePreset();
                        ctrl.ApplyBodyShape();
                        ctrl.SyncSpringBoneFromPreset();
                        ctrl.ClearExternalBreastHolds();
                        ctrl.ClearExternalPlugCapsule();
                        ctrl.ClearExternalSupportSurface();
                        ctrl.StepSoftBody(1f / 30f);

                        gpz.CacheReferences();
                        gpz.CalibrateCleavageSockets(true);

                        float chestHeightDeltaY = AllFoursUpperBodyPostureRig.GetRecommendedChestDeltaY(ctrl);
                        float kneeBackShift = AllFoursUpperBodyPostureRig.GetRecommendedKneeBackShift(ctrl);

                        for (int mIdx = 0; mIdx < ApprovedAllFoursClips.Length; mIdx++)
                        {
                            var spec = ApprovedAllFoursClips[mIdx];
                            var clip = clipAssets[mIdx];
                            SupinePlacementResult res = default;
                            try
                            {
                                res = SpawnAndPlaceSupinePartner(
                                    charGo, animator, ctrl, springBones, clip,
                                    partnerPrefabPath, partnerScale, legSpreadDeg, armDownDeg, spec.groinZOffsetMeters,
                                    runClearanceAudit: true, chestHeightDeltaY: chestHeightDeltaY, kneeBackShift: kneeBackShift);

                                var plugRes = SolveSupineGroinVerticalPlug(
                                    charGo, animator, ctrl, gpz, springBones, clip, res,
                                    plugBaseEmbed, plugZOffset, plugTiltOverrideDeg, plugSternumClearMm,
                                    breastPushGain, breastSquishGain, runGpzAudit: true,
                                    chestHeightDeltaY: chestHeightDeltaY, kneeBackShift: kneeBackShift,
                                    followCleavage: spec.followCleavage, maxYawDeg: spec.maxYawDeg);

                                // Snapshot all Humanoid partner bone local rotations
                                var pAnim = res.Instance != null ? res.Instance.GetComponentInChildren<Animator>(true) : null;
                                var bonePoses = new List<PartnerBonePose>(AllFoursUpperBodyPostureController.PartnerBoneOrder.Length);
                                if (pAnim != null)
                                {
                                    for (int bi = 0; bi < AllFoursUpperBodyPostureController.PartnerBoneOrder.Length; bi++)
                                    {
                                        HumanBodyBones hb = AllFoursUpperBodyPostureController.PartnerBoneOrder[bi];
                                        Transform bt = pAnim.GetBoneTransform(hb);
                                        if (bt != null)
                                        {
                                            bonePoses.Add(new PartnerBonePose { bone = hb, localRotation = bt.localRotation });
                                        }
                                    }
                                }

                                calibratedAll[vIdx * 2 + mIdx] = new AllFoursPartnerCalibration
                                {
                                    variantIndex = vIdx,
                                    motionIndex = mIdx,
                                    motionName = spec.clipName,
                                    partnerRootLocalPos = invBaseRotW * (res.Instance.transform.position - baseOrigW),
                                    partnerRootLocalRot = invBaseRotW * res.Instance.transform.rotation,
                                    partnerRootLocalScale = res.Instance.transform.localScale,
                                    bonePoses = bonePoses.ToArray(),
                                    plugBaseLocal = invBaseRotW * (plugRes.PlugBaseWorld - baseOrigW),
                                    plugAxisLocal = (invBaseRotW * plugRes.PlugAxisWorld).normalized,
                                    plugRotLocal = invBaseRotW * plugRes.PlugRotationWorld,
                                    plugLengthMeters = plugRes.PlugLengthM,
                                    plugRadiusMeters = plugRes.PlugRadiusM,
                                    breastPushGain = breastPushGain,
                                    breastSquishGain = breastSquishGain,
                                    supportSurfaceLocalY = plugRes.PartnerSupportSurfaceY - baseOrigW.y,
                                    undersideSquishStrength = 1.0f,
                                    undersideSquishMaxMeters = 0.062f,
                                    undersideSquishMarginMeters = 0.008f,
                                    undersideSquishSpreadBulge = 0.65f,
                                    undersideSquishShadeDepth = 0.26f,
                                    followCleavage = spec.followCleavage,
                                    maxYawDeg = spec.maxYawDeg,
                                    groinZOffsetMeters = spec.groinZOffsetMeters
                                };

                                bool ok = res.MatsWithTex == res.MatsTotal && res.ErrShaders == 0
                                    && Mathf.Abs(res.FloorMinY) <= 0.002f
                                    && plugRes.DentActiveFrames == plugRes.AuditFrames
                                    && plugRes.FinalMinSternumClearMm >= 2.5f;
                                if (ok) passCount++;

                                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                    "ALLFOURS_CALIB_ENTRY[{0} {1}]: Pass={2} Mats={3}/{4} ErrSh={5} FloorMinY={6:F4}m LegClear={7:F1}mm HandClear={8:F1}mm Tilt={9:F1}deg Sternum={10:F1}mm Dent={11}/{12} SupportY={13:F4}m Bones={14}",
                                    spec.idLabel, vTag, ok, res.MatsWithTex, res.MatsTotal, res.ErrShaders,
                                    res.FloorMinY, res.MinLegClearanceMm, res.MinHandClearanceMm,
                                    plugRes.SolvedTiltHeadDeg, plugRes.FinalMinSternumClearMm,
                                    plugRes.DentActiveFrames, plugRes.AuditFrames,
                                    plugRes.PartnerSupportSurfaceY, bonePoses.Count));
                            }
                            finally
                            {
                                ctrl.ClearExternalPlugCapsule();
                                ctrl.ClearExternalSupportSurface();
                                gpz.SetExternalUndersideSquishPlane(false);
                                if (res.Instance != null) UnityEngine.Object.DestroyImmediate(res.Instance);
                            }
                        }
                    }
                    finally
                    {
                        for (int i = 0; i < springBones.Length; i++)
                            springBones[i].m_updateType = savedSbTypes[i];
                    }
                }

                int wiredStates = 0;
                if (!diagnoseOnly)
                {
                    // 1) Save calibrated AllFoursUpperBodyPostureController onto Milltina_Base.prefab
                    GameObject prefabRoot = PrefabUtility.LoadPrefabContents(basePrefabPath);
                    if (prefabRoot == null) throw new FileNotFoundException($"Missing base prefab: {basePrefabPath}");
                    try
                    {
                        var af = prefabRoot.GetComponent<AllFoursUpperBodyPostureController>();
                        if (af == null) af = prefabRoot.AddComponent<AllFoursUpperBodyPostureController>();
                        af.animator = prefabRoot.GetComponentInChildren<Animator>(true);
                        af.softBody = prefabRoot.GetComponentInChildren<SoftBodyBreastController>(true);
                        af.gpz = prefabRoot.GetComponent<GPZOpenXRContactBridge>() ?? prefabRoot.GetComponentInChildren<GPZOpenXRContactBridge>(true);
                        af.allFoursActive = false;
                        af.cow0ChestDeltaY = AllFoursUpperBodyPostureRig.DefaultCow0DeltaY;
                        af.plusXlChestDeltaY = AllFoursUpperBodyPostureRig.DefaultPlusXlDeltaY;
                        af.plusXlKneeBackShift = AllFoursUpperBodyPostureRig.DefaultPlusXlKneeBackShift;
                        af.partnerPrefab = partnerPrefab;
                        af.autoSpawnPartnerInPlayMode = true;
                        af.showPartnerMeshInPlayMode = true;
                        af.isCalibrated = true;
                        af.calibrations = calibratedAll;
                        PrefabUtility.SaveAsPrefabAsset(prefabRoot, basePrefabPath);
                    }
                    finally { PrefabUtility.UnloadPrefabContents(prefabRoot); }

                    // 2) Ensure CharacterMotionController.controller PostureMode=2 states wire allFoursMotionIndex
                    var ac = AssetDatabase.LoadAssetAtPath<AnimatorController>(controllerPath);
                    if (ac == null) throw new FileNotFoundException($"Missing controller: {controllerPath}");
                    foreach (var cs in ac.layers[0].stateMachine.states)
                    {
                        var st = cs.state;
                        if (st == null) continue;
                        if (st.name.IndexOf("AllFours", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        bool isTwist = st.name.IndexOf("Twist", StringComparison.OrdinalIgnoreCase) >= 0;
                        foreach (var bhv in st.behaviours)
                        {
                            if (bhv is SelfHandBreastStateBehaviour sb)
                            {
                                sb.enableAllFoursPosture = true;
                                sb.allFoursMotionIndex = isTwist ? 1 : 0;
                                sb.supineGroinZOffsetMeters = isTwist ? -0.035f : 0.0f;
                                sb.supinePlugFollowCleavage = isTwist;
                                sb.supinePlugMaxYawDeg = 42.0f;
                                sb.cleavageSocketMode = CleavageSocketMode.Vertical;
                                EditorUtility.SetDirty(sb);
                                wiredStates++;
                            }
                        }
                    }
                    EditorUtility.SetDirty(ac);
                    AssetDatabase.SaveAssets();
                    AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

                    Debug.Log($"ALLFOURS_CALIB_WIRED: Prefab={basePrefabPath} Entries={calibratedAll.Length} WiredStates={wiredStates}/2");
                }

                string status = (passCount == 6 && (diagnoseOnly || wiredStates == 2)) ? "ok" : "fail";
                Debug.Log(
                    "RESULT_JSON:{\"status\":\"" + status + "\""
                    + ",\"diagnose_only\":" + (diagnoseOnly ? "true" : "false")
                    + ",\"calibrated_entries\":" + calibratedAll.Length
                    + ",\"passed_entries\":" + passCount
                    + ",\"wired_states\":" + wiredStates + "}");
                exitCode = status == "ok" ? 0 : 1;
            }
            catch (Exception ex)
            {
                Debug.LogError("ALLFOURS_CALIB_ERROR: " + ex);
                exitCode = 1;
            }
            EditorApplication.Exit(exitCode);
        }

        /// <summary>
        /// End-to-end production verification of AllFoursUpperBodyPostureController + CharacterMotionController
        /// across all 3 variants x 2 motions (6/6 pairs):
        ///   - Material &amp; shader completeness on partner
        ///   - Floor grounding (FloorMinY ~= 0.000m)
        ///   - Full-cycle GPZ Dent (60/60) &amp; underside squish active
        ///   - Cleavage-follow yaw activity on 002_Twist vs fixed 0.0deg on 001_Grind
        ///   - Dynamic parent Transform move + rotate tracking (err &lt;= 0.1mm)
        ///   - Instant showPartnerMeshInPlayMode toggle
        ///   - Clean state exit restoration upon transitioning to Seiza (PostureMode=1, MotionIndex=0).
        /// </summary>
        public static void VerifyAllFoursRuntimeBatch()
        {
            int exitCode = 1;
            Mesh tmpBake = null;
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string scenePath = GetArg(args, "-scenePath", DefaultScenePath);
                string controllerPath = GetArg(args, "-controllerPath", "Assets/GameCharacters/Common/Motions/CharacterMotionController.controller");
                var ac = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(controllerPath);
                if (ac == null) throw new FileNotFoundException($"Missing controller: {controllerPath}");

                tmpBake = new Mesh { hideFlags = HideFlags.HideAndDontSave };
                const float dt = 1f / 30f;
                int totalChecked = 0;
                int totalPass = 0;
                int exitCleanCount = 0;

                for (int vIdx = 0; vIdx < 3; vIdx++)
                {
                    Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                    if (!scene.IsValid()) throw new InvalidOperationException($"Failed to open scene: {scenePath}");

                    var harness = UnityEngine.Object.FindFirstObjectByType<SoftBodyTestHarness>();
                    if (harness == null) throw new InvalidOperationException("SoftBodyTestHarness not found.");
                    harness.PrepareDeterministicDemo();
                    int safeIdx = Mathf.Clamp(vIdx, 0, Mathf.Max(0, harness.variantInstances.Length - 1));
                    harness.SelectVariant(safeIdx);
                    if (harness.handTargetTransform != null) harness.handTargetTransform.gameObject.SetActive(false);
                    if (harness.physicsHand != null) harness.physicsHand.gameObject.SetActive(false);
                    GameObject charGo = harness.variantInstances[safeIdx];
                    if (charGo == null) throw new InvalidOperationException($"ActiveInstance null for variant {vIdx}.");
                    SoftBodyContactSource.ClearAllRegistered();

                    var anim = charGo.GetComponentInChildren<Animator>(true);
                    var ctrl = charGo.GetComponentInChildren<SoftBodyBreastController>(true);
                    var rig = charGo.GetComponent<SelfHandBreastRigController>() ?? charGo.GetComponentInChildren<SelfHandBreastRigController>(true);
                    var gpz = charGo.GetComponent<GPZOpenXRContactBridge>() ?? charGo.GetComponentInChildren<GPZOpenXRContactBridge>(true);
                    var afCtrl = charGo.GetComponent<AllFoursUpperBodyPostureController>();
                    if (afCtrl == null || !afCtrl.isCalibrated)
                        throw new InvalidOperationException($"AllFoursUpperBodyPostureController missing or uncalibrated on variant {vIdx}.");

                    Transform origPlugTf = gpz.worldPlugTransform;
                    bool origSoftTilt = gpz.enableSoftPlugTilt;

                    var springBones = charGo.GetComponentsInChildren<VRMSpringBone>(true);
                    for (int i = 0; i < springBones.Length; i++)
                    {
                        springBones[i].m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual;
                        springBones[i].Setup(force: true);
                    }

                    anim.runtimeAnimatorController = ac;
                    anim.applyRootMotion = false;
                    anim.enabled = true;
                    anim.Rebind();
                    anim.SetFloat("MotionSpeed", 1.0f);
                    afCtrl.CacheReferences();
                    ctrl.linkedAllFours = afCtrl;

                    for (int mIdx = 0; mIdx < 2; mIdx++)
                    {
                        anim.SetInteger("PostureMode", 2);
                        anim.SetInteger("MotionIndex", mIdx);

                        // Warmup past crossfade (Animator -> AllFours [11400] -> HandRig [11500] -> Spring -> SoftBody [12000] (+PostSoftBodyPlugTracking) -> GPZ [12600])
                        for (int w = 0; w < 30; w++)
                        {
                            anim.Update(dt);
                            afCtrl.StepAllFoursPosture();
                            rig.StepHandFit(dt);
                            foreach (var sp in springBones) sp.ManualUpdate(dt);
                            ctrl.StepSoftBody(dt);
                            gpz.ApplyGPZContactsToRenderer();
                        }

                        // Material, shader & floor grounding check on runtime spawned partner
                        GameObject pGo = afCtrl.ActivePartnerInstance;
                        GameObject plugGo = afCtrl.ActivePlugRoot;
                        int pMatsWithTex = 0, pMatsTotal = 0, pErrShaders = 0;
                        float floorMinY = float.PositiveInfinity;
                        if (pGo != null)
                        {
                            var matSet = new HashSet<Material>();
                            var smrs = pGo.GetComponentsInChildren<SkinnedMeshRenderer>(false);
                            foreach (var s in smrs)
                            {
                                s.BakeMesh(tmpBake, true);
                                var verts = tmpBake.vertices;
                                var l2w = s.transform.localToWorldMatrix;
                                for (int vi = 0; vi < verts.Length; vi++)
                                {
                                    float wy = l2w.MultiplyPoint3x4(verts[vi]).y;
                                    if (wy < floorMinY) floorMinY = wy;
                                }
                                foreach (var mat in s.sharedMaterials)
                                {
                                    if (mat == null) continue;
                                    matSet.Add(mat);
                                    if (mat.shader == null || mat.shader.name.IndexOf("Error", StringComparison.OrdinalIgnoreCase) >= 0)
                                        pErrShaders++;
                                }
                            }
                            pMatsTotal = matSet.Count;
                            foreach (var mat in matSet)
                            {
                                if ((mat.HasProperty("_MainTex") && mat.GetTexture("_MainTex") != null) ||
                                    (mat.HasProperty("_BaseMap") && mat.GetTexture("_BaseMap") != null))
                                    pMatsWithTex++;
                            }
                        }

                        int dentOk = 0;
                        bool activeOk = true;
                        bool squishOk = true;
                        float maxPlugYawAbsDeg = 0f;

                        for (int f = 0; f < 60; f++)
                        {
                            anim.Update(dt);
                            afCtrl.StepAllFoursPosture();
                            rig.StepHandFit(dt);
                            foreach (var sp in springBones) sp.ManualUpdate(dt);
                            ctrl.StepSoftBody(dt);
                            gpz.ApplyGPZContactsToRenderer();

                            if (!afCtrl.allFoursActive || afCtrl.ActiveMotionIndex != mIdx || pGo == null || !pGo.activeSelf || plugGo == null || !plugGo.activeSelf)
                                activeOk = false;
                            if (!gpz.externalHeightMapEnabled && !gpz.externalUndersideSquishEnabled) squishOk = false;
                            if (gpz.LastDentActive) dentOk++;
                            float absYaw = Mathf.Abs(afCtrl.LastLivePlugYawDeg);
                            if (absYaw > maxPlugYawAbsDeg) maxPlugYawAbsDeg = absYaw;
                        }

                        // Parent transform dynamic follow check
                        Vector3 savedPos = charGo.transform.position;
                        Quaternion savedRot = charGo.transform.rotation;
                        Vector3 relPartnerBefore = Quaternion.Inverse(savedRot) * (afCtrl.LastPartnerWorldPos - savedPos);
                        Vector3 relPlugBefore = Quaternion.Inverse(savedRot) * (afCtrl.LastPlugBaseWorld - savedPos);
                        Vector3 movedPos = savedPos + new Vector3(1.20f, 0.35f, -0.80f);
                        Quaternion movedRot = Quaternion.Euler(0f, 45f, 0f) * savedRot;
                        charGo.transform.SetPositionAndRotation(movedPos, movedRot);
                        afCtrl.StepAllFoursPosture();
                        Vector3 expectedPartnerW = movedPos + movedRot * relPartnerBefore;
                        Vector3 expectedPlugW = movedPos + movedRot * relPlugBefore;
                        float parentErrMm = Mathf.Max(
                            Vector3.Distance(afCtrl.LastPartnerWorldPos, expectedPartnerW),
                            Vector3.Distance(afCtrl.LastPlugBaseWorld, expectedPlugW)) * 1000f;
                        charGo.transform.SetPositionAndRotation(savedPos, savedRot);
                        afCtrl.StepAllFoursPosture();

                        // Instant showPartnerMeshInPlayMode toggle check (Renderer.enabled only; GameObject stays active for eye POV)
                        afCtrl.SetShowPartnerMeshInPlayMode(false);
                        bool hiddenOk = pGo != null && pGo.activeSelf && ArePartnerRenderersInState(pGo, false) && plugGo != null && plugGo.activeSelf;
                        afCtrl.SetShowPartnerMeshInPlayMode(true);
                        bool shownOk = pGo != null && pGo.activeSelf && ArePartnerRenderersInState(pGo, true);
                        bool toggleOk = hiddenOk && shownOk;

                        bool yawOk = (mIdx == 0) ? (maxPlugYawAbsDeg <= 0.05f) : (maxPlugYawAbsDeg >= 5.0f);
                        bool matOk = pMatsTotal > 0 && pMatsWithTex == pMatsTotal && pErrShaders == 0;
                        bool floorOk = Mathf.Abs(floorMinY) <= 0.002f;
                        bool pass = activeOk && matOk && floorOk && dentOk == 60 && squishOk
                            && yawOk && parentErrMm <= 0.10f && toggleOk;
                        totalChecked++;
                        if (pass) totalPass++;

                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "ALLFOURS_RUNTIME_DIAG[v{0} AF-{1}]: Pass={2} Active={3} Mats={4}/{5} ErrSh={6} FloorMinY={7:F2}mm Dent={8}/60 Squish={9} PlugYawMax={10:F1}deg ParentErr={11:F3}mm Toggle={12} SupportY={13:F4}m",
                            vIdx, mIdx, pass, activeOk, pMatsWithTex, pMatsTotal, pErrShaders,
                            floorMinY * 1000f, dentOk, squishOk, maxPlugYawAbsDeg, parentErrMm, toggleOk, afCtrl.LastSupportSurfaceWorldY));
                    }

                    // Transition check: AllFours M1 -> M2 -> M1 with 1.0s MotionTransitionPoseBlender
                    // Proves the supine partner stays 100% stationary (<= 0.05mm drift) across every blend frame
                    // while Milltina's root smoothly shifts to M2 and back to M1.
                    var poseBlender = charGo.GetComponent<MotionTransitionPoseBlender>();
                    if (poseBlender == null)
                        poseBlender = charGo.AddComponent<MotionTransitionPoseBlender>();
                    poseBlender.EditorBindReferences(anim, ctrl, gpz);

                    anim.SetInteger("PostureMode", 2);
                    anim.SetInteger("MotionIndex", 0);
                    for (int w = 0; w < 10; w++)
                    {
                        anim.Update(dt);
                        afCtrl.StepAllFoursPosture();
                        ctrl.StepSoftBody(dt);
                    }
                    Vector3 m1PartnerPos = afCtrl.LastPartnerWorldPos;
                    Quaternion m1PartnerRot = afCtrl.LastPartnerWorldRot;
                    Vector3 m1MilltinaRootPos = charGo.transform.position;

                    poseBlender.BeginSmoothBlend(1.0f);
                    anim.SetInteger("MotionIndex", 1);
                    float maxPartnerPosDriftMm = 0f;
                    float maxPartnerRotDriftDeg = 0f;
                    float maxMilltinaMidShiftMm = 0f;
                    for (int bf = 0; bf < 36; bf++)
                    {
                        anim.Update(dt);
                        afCtrl.StepAllFoursPosture();
                        ctrl.StepSoftBody(dt);
                        poseBlender.StepBlend(dt);
                        gpz.ApplyGPZContactsToRenderer();

                        float pPosMm = Vector3.Distance(afCtrl.LastPartnerWorldPos, m1PartnerPos) * 1000f;
                        float pRotDeg = Quaternion.Angle(afCtrl.LastPartnerWorldRot, m1PartnerRot);
                        if (pPosMm > maxPartnerPosDriftMm) maxPartnerPosDriftMm = pPosMm;
                        if (pRotDeg > maxPartnerRotDriftDeg) maxPartnerRotDriftDeg = pRotDeg;
                        float mShiftMm = Vector3.Distance(charGo.transform.position, m1MilltinaRootPos) * 1000f;
                        if (mShiftMm > maxMilltinaMidShiftMm) maxMilltinaMidShiftMm = mShiftMm;
                    }
                    // Also blend M2 -> M1 back AND test repeated M1 Play() mid-blend (must have 0.000mm cumulative drift!)
                    int m1Hash = anim.GetCurrentAnimatorStateInfo(0).fullPathHash;
                    for (int rep = 0; rep < 3; rep++)
                    {
                        poseBlender.BeginSmoothBlend(1.0f);
                        anim.SetInteger("MotionIndex", 1);
                        for (int bf = 0; bf < 12; bf++)
                        {
                            anim.Update(dt);
                            afCtrl.StepAllFoursPosture();
                            ctrl.StepSoftBody(dt);
                            poseBlender.StepBlend(dt);
                            gpz.ApplyGPZContactsToRenderer();
                        }

                        // Interrupt mid-blend back to M1 via direct Play() (exercises OnStateExit -> OnStateEnter mid-blend!)
                        poseBlender.BeginSmoothBlend(1.0f);
                        anim.SetInteger("MotionIndex", 0);
                        anim.Update(0f);
                        AnimatorStateInfo dSt = anim.IsInTransition(0) ? anim.GetNextAnimatorStateInfo(0) : anim.GetCurrentAnimatorStateInfo(0);
                        anim.Play(dSt.fullPathHash != 0 ? dSt.fullPathHash : m1Hash, 0, 0.15f);
                        anim.Update(0f);

                        for (int bf = 0; bf < 36; bf++)
                        {
                            anim.Update(dt);
                            afCtrl.StepAllFoursPosture();
                            ctrl.StepSoftBody(dt);
                            poseBlender.StepBlend(dt);
                            gpz.ApplyGPZContactsToRenderer();

                            float pPosMm = Vector3.Distance(afCtrl.LastPartnerWorldPos, m1PartnerPos) * 1000f;
                            float pRotDeg = Quaternion.Angle(afCtrl.LastPartnerWorldRot, m1PartnerRot);
                            if (pPosMm > maxPartnerPosDriftMm) maxPartnerPosDriftMm = pPosMm;
                            if (pRotDeg > maxPartnerRotDriftDeg) maxPartnerRotDriftDeg = pRotDeg;
                        }
                    }
                    float returnErrMm = Vector3.Distance(charGo.transform.position, m1MilltinaRootPos) * 1000f;
                    bool stationaryPartnerBlendOk = maxPartnerPosDriftMm <= 0.05f && maxPartnerRotDriftDeg <= 0.01f && returnErrMm <= 0.05f;
                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "ALLFOURS_RUNTIME_DIAG[v{0} M1<->M2_BLEND]: Pass={1} PartnerPosDriftMax={2:F4}mm PartnerRotDriftMax={3:F4}deg MilltinaShiftMax={4:F2}mm ReturnErr={5:F4}mm",
                        vIdx, stationaryPartnerBlendOk, maxPartnerPosDriftMm, maxPartnerRotDriftDeg, maxMilltinaMidShiftMm, returnErrMm));
                    totalChecked++;
                    if (stationaryPartnerBlendOk) totalPass++;

                    // Clean exit verification: transition to Seiza (PostureMode=1, MotionIndex=0)
                    anim.SetInteger("PostureMode", 1);
                    anim.SetInteger("MotionIndex", 0);
                    for (int w = 0; w < 20; w++)
                    {
                        anim.Update(dt);
                        afCtrl.StepAllFoursPosture();
                        rig.StepHandFit(dt);
                        foreach (var sp in springBones) sp.ManualUpdate(dt);
                        ctrl.StepSoftBody(dt);
                        gpz.ApplyGPZContactsToRenderer();
                    }

                    var seizaCtrl = charGo.GetComponent<SeizaSupinePartnerController>();
                    bool afInactive = !afCtrl.allFoursActive && afCtrl.ActivePartnerInstance == null && afCtrl.ActivePlugRoot == null;
                    // Also check clean transition to Kneel_001 (no partner hijack when Seiza isn't overriding plug)
                    anim.SetInteger("PostureMode", 0);
                    anim.SetInteger("MotionIndex", 0);
                    if (seizaCtrl != null) seizaCtrl.ForceClearSeizaStates(true);
                    var kneelCtrl = charGo.GetComponent<KneelUprightPartnerController>();
                    if (kneelCtrl != null) kneelCtrl.ForceClearKneelStates(true);
                    afCtrl.ForceClearAllFoursStates();
                    bool gpzClean = !gpz.externalUndersideSquishEnabled
                        && !gpz.externalHeightMapEnabled
                        && gpz.worldPlugTransform == origPlugTf
                        && gpz.enableSoftPlugTilt == origSoftTilt;
                    bool exitClean = afInactive && gpzClean;
                    if (exitClean) exitCleanCount++;

                    Debug.Log($"ALLFOURS_RUNTIME_EXIT[v{vIdx}]: Clean={exitClean} AfActive={afCtrl.allFoursActive} UndersideSquish={gpz.externalUndersideSquishEnabled} PlugRestored={gpz.worldPlugTransform == origPlugTf}");
                    if (!exitClean) throw new InvalidOperationException($"Residual AllFours state after exit on variant {vIdx}.");
                }

                bool allOk = (totalPass == totalChecked) && (exitCleanCount == 3);
                Debug.Log(
                    "RESULT_JSON:{\"status\":\"" + (allOk ? "ok" : "fail") + "\""
                    + ",\"checked_pairs\":" + totalChecked
                    + ",\"passed_pairs\":" + totalPass
                    + ",\"exit_clean_variants\":" + exitCleanCount + "}");
                exitCode = allOk ? 0 : 1;
            }
            catch (Exception ex)
            {
                Debug.LogError("ALLFOURS_RUNTIME_VERIFY_ERROR: " + ex);
                exitCode = 1;
            }
            finally
            {
                if (tmpBake != null) UnityEngine.Object.DestroyImmediate(tmpBake);
            }
            EditorApplication.Exit(exitCode);
        }

        /// <summary>
        /// Records a 2x2 multi-view H.264 preview MP4 driven strictly by the production
        /// AllFoursUpperBodyPostureController + CharacterMotionController across selected
        /// variant(s) and motion(s). Default captures all 6 pairs (3 variants x 2 motions = 6 segments)
        /// into a single lightweight H.264 MP4 (&lt; 8MB) with RTX 50-series transparent guard &amp; warm-up.
        /// </summary>
        public static void RecordAllFoursRuntimePreviewBatch()
        {
            int exitCode = 1;
            var swappedMats = new List<(Material mat, Shader origSh, int origQ)>();
            var springBackups = new List<(VRMSpringBone sp, VRMSpringBone.SpringBoneUpdateType origType)>();
            var smrBackups = new List<(SkinnedMeshRenderer smr, SkinQuality origQual, bool origOffscreen, bool origRecalc)>();
            AllFoursUpperBodyPostureController afCtrlRef = null;
            GameObject camGo = null;
            GameObject visualPlugCapsule = null;
            Material plugMat = null;
            RenderTexture rt = null;
            Texture2D panelTex = null;
            Texture2D combined = null;
            string tempFramesDir = null;

            try
            {
                string[] args = Environment.GetCommandLineArgs();
                if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                    throw new InvalidOperationException("GPU rendering required for RecordAllFoursRuntimePreviewBatch. Run with -Graphics.");

                string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
                string scenePath = GetArg(args, "-scenePath", DefaultScenePath);
                string controllerPath = GetArg(args, "-controllerPath", "Assets/GameCharacters/Common/Motions/CharacterMotionController.controller");
                string variantArg = GetArg(args, "-variantIndices", "0,1,2");
                string motionArg = GetArg(args, "-motionIndices", "0,1");
                int framesPerSegment = Mathf.Clamp(int.Parse(GetArg(args, "-framesPerSegment", "45"), CultureInfo.InvariantCulture), 15, 180);
                int fps = Mathf.Clamp(int.Parse(GetArg(args, "-videoFps", "30"), CultureInfo.InvariantCulture), 15, 60);
                int panelW = int.Parse(GetArg(args, "-panelW", "512"), CultureInfo.InvariantCulture);
                int panelH = int.Parse(GetArg(args, "-panelH", "512"), CultureInfo.InvariantCulture);
                int headerH = 36;
                string outMp4Arg = GetArg(args, "-outputMp4", "work_unity/previews/allfours_runtime_6pairs_v01.mp4");
                string outMp4Path = Path.IsPathRooted(outMp4Arg) ? outMp4Arg : Path.GetFullPath(Path.Combine(projectRoot, outMp4Arg));
                string ffmpegExe = GetArg(args, "-ffmpegPath", @"D:\vr-workspace\tools\ffmpeg\bin\ffmpeg.exe");
                if (!File.Exists(ffmpegExe)) throw new FileNotFoundException($"Missing ffmpeg: {ffmpegExe}");

                var ac = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(controllerPath);
                if (ac == null) throw new FileNotFoundException($"Missing controller: {controllerPath}");

                var variantList = ParseAllFoursIntCsv(variantArg, 0, 2);
                var motionList = ParseAllFoursIntCsv(motionArg, 0, 1);
                if (variantList.Count == 0 || motionList.Count == 0)
                    throw new ArgumentException("variantIndices and motionIndices must not be empty.");

                tempFramesDir = Path.Combine(projectRoot, "work_unity", "previews", "_tmp_allfours_rt_" + Guid.NewGuid().ToString("N").Substring(0, 8));
                Directory.CreateDirectory(tempFramesDir);

                rt = new RenderTexture(panelW, panelH, 24, RenderTextureFormat.ARGB32) { hideFlags = HideFlags.HideAndDontSave };
                panelTex = new Texture2D(panelW, panelH, TextureFormat.RGB24, false) { hideFlags = HideFlags.HideAndDontSave };
                combined = new Texture2D(panelW * 2, panelH * 2 + headerH, TextureFormat.RGB24, false) { hideFlags = HideFlags.HideAndDontSave };

                // Create reusable visual plug capsule (parented dynamically to ActivePlugRoot during recording)
                Shader litSh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                plugMat = new Material(litSh) { hideFlags = HideFlags.HideAndDontSave };
                if (plugMat.HasProperty("_BaseColor")) plugMat.SetColor("_BaseColor", new Color(0.84f, 0.78f, 0.76f, 1.0f));
                if (plugMat.HasProperty("_Color")) plugMat.SetColor("_Color", new Color(0.84f, 0.78f, 0.76f, 1.0f));
                if (plugMat.HasProperty("_Smoothness")) plugMat.SetFloat("_Smoothness", 0.25f);

                float dt = 1f / fps;
                int globalFrame = 0;
                int totalSegments = 0;
                int totalDentFrames = 0;

                foreach (int vIdx in variantList)
                {
                    string vTag = vIdx == 0 ? "Cow100" : (vIdx == 1 ? "Cow0" : "PlusXL");
                    Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                    if (!scene.IsValid()) throw new InvalidOperationException($"Failed to open scene: {scenePath}");

                    var harness = UnityEngine.Object.FindFirstObjectByType<SoftBodyTestHarness>();
                    if (harness == null || harness.variantInstances == null || vIdx >= harness.variantInstances.Length)
                        throw new InvalidOperationException($"SoftBodyTestHarness or variant {vIdx} missing.");

                    harness.PrepareDeterministicDemo();
                    harness.SelectVariant(vIdx);
                    if (harness.handTargetTransform != null) harness.handTargetTransform.gameObject.SetActive(false);
                    if (harness.physicsHand != null) harness.physicsHand.gameObject.SetActive(false);
                    GameObject charGo = harness.variantInstances[vIdx];
                    SoftBodyContactSource.ClearAllRegistered();

                    var anim = charGo.GetComponentInChildren<Animator>(true);
                    var ctrl = charGo.GetComponentInChildren<SoftBodyBreastController>(true);
                    var rig = charGo.GetComponent<SelfHandBreastRigController>() ?? charGo.GetComponentInChildren<SelfHandBreastRigController>(true);
                    var gpz = charGo.GetComponent<GPZOpenXRContactBridge>() ?? charGo.GetComponentInChildren<GPZOpenXRContactBridge>(true);
                    var afCtrl = charGo.GetComponent<AllFoursUpperBodyPostureController>();
                    afCtrlRef = afCtrl;
                    if (afCtrl == null || !afCtrl.isCalibrated)
                        throw new InvalidOperationException($"AllFoursUpperBodyPostureController uncalibrated on variant {vIdx}.");

                    var springBones = charGo.GetComponentsInChildren<VRMSpringBone>(true);
                    for (int i = 0; i < springBones.Length; i++)
                    {
                        springBackups.Add((springBones[i], springBones[i].m_updateType));
                        springBones[i].m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual;
                        springBones[i].Setup(force: true);
                    }

                    anim.runtimeAnimatorController = ac;
                    anim.applyRootMotion = false;
                    anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                    anim.enabled = true;
                    anim.Rebind();
                    anim.SetFloat("MotionSpeed", 1.0f);
                    afCtrl.CacheReferences();
                    ctrl.linkedAllFours = afCtrl;

                    // Create camera for this freshly loaded scene
                    camGo = new GameObject("__AllFoursRuntimePreviewCam");
                    var cam = camGo.AddComponent<Camera>();
                    cam.clearFlags = CameraClearFlags.SolidColor;
                    cam.backgroundColor = new Color(0.18f, 0.21f, 0.26f, 1f);
                    cam.fieldOfView = 32f;
                    cam.nearClipPlane = 0.04f;
                    cam.farClipPlane = 30f;
                    cam.targetTexture = rt;

                    var millSmrs = charGo.GetComponentsInChildren<SkinnedMeshRenderer>(false);
                    for (int i = 0; i < millSmrs.Length; i++)
                    {
                        smrBackups.Add((millSmrs[i], millSmrs[i].quality, millSmrs[i].updateWhenOffscreen, millSmrs[i].forceMatrixRecalculationPerRender));
                        millSmrs[i].quality = SkinQuality.Bone4;
                        millSmrs[i].forceMatrixRecalculationPerRender = true;
                        millSmrs[i].updateWhenOffscreen = true;
                    }
                    var mSwapped = UnityPreviewRecorderTool.SwapTransparentLilToonForBatchmode(millSmrs);
                    if (mSwapped != null) swappedMats.AddRange(mSwapped);

                    bool partnerWarmed = false;

                    foreach (int mIdx in motionList)
                    {
                        var spec = ApprovedAllFoursClips[mIdx];
                        anim.SetInteger("PostureMode", 2);
                        anim.SetInteger("MotionIndex", mIdx);

                        // Warmup past crossfade so state, springs, partner & plug are settled
                        for (int w = 0; w < 30; w++)
                        {
                            anim.Update(dt);
                            afCtrl.StepAllFoursPosture();
                            rig.StepHandFit(dt);
                            foreach (var sp in springBones) sp.ManualUpdate(dt);
                            ctrl.StepSoftBody(dt);
                            gpz.ApplyGPZContactsToRenderer();
                        }

                        GameObject pGo = afCtrl.ActivePartnerInstance;
                        GameObject plugGo = afCtrl.ActivePlugRoot;
                        if (pGo == null || plugGo == null)
                            throw new InvalidOperationException($"Partner or plug did not activate for v{vIdx} AF-{mIdx}.");

                        if (!partnerWarmed)
                        {
                            var partnerSmrs = pGo.GetComponentsInChildren<SkinnedMeshRenderer>(false);
                            for (int i = 0; i < partnerSmrs.Length; i++)
                            {
                                smrBackups.Add((partnerSmrs[i], partnerSmrs[i].quality, partnerSmrs[i].updateWhenOffscreen, partnerSmrs[i].forceMatrixRecalculationPerRender));
                                partnerSmrs[i].quality = SkinQuality.Bone4;
                                partnerSmrs[i].forceMatrixRecalculationPerRender = true;
                                partnerSmrs[i].updateWhenOffscreen = true;
                            }
                            var pSwapped = UnityPreviewRecorderTool.SwapTransparentLilToonForBatchmode(partnerSmrs);
                            if (pSwapped != null) swappedMats.AddRange(pSwapped);

                            // Progressive GPU warm-up (RTX 50-series TDR guard)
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
                            partnerWarmed = true;
                        }

                        // Attach visual plug capsule to runtime ActivePlugRoot so plug motion is clearly visible
                        if (visualPlugCapsule == null)
                        {
                            visualPlugCapsule = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                            visualPlugCapsule.name = "__AllFoursRuntimeVisualPlug";
                            var col = visualPlugCapsule.GetComponent<Collider>();
                            if (col != null) UnityEngine.Object.DestroyImmediate(col);
                            visualPlugCapsule.GetComponent<MeshRenderer>().sharedMaterial = plugMat;
                        }
                        visualPlugCapsule.transform.SetParent(plugGo.transform, false);
                        visualPlugCapsule.transform.localPosition = new Vector3(0f, 0f, 0.135f * 0.5f);
                        visualPlugCapsule.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                        visualPlugCapsule.transform.localScale = new Vector3(0.017f * 2f, 0.135f * 0.5f, 0.017f * 2f);

                        // Fixed segment camera targets (zero camera jitter)
                        Vector3 plugBase0 = afCtrl.LastPlugBaseWorld;
                        Vector3 plugTip0 = afCtrl.LastPlugTipWorld;
                        Vector3 bMid0 = 0.5f * (ctrl.breastLeft.position + ctrl.breastRight.position);
                        Vector3 fullCenter = new Vector3(plugBase0.x, 0.30f, plugBase0.z + 0.02f);
                        Vector3 cleavClose = new Vector3(plugBase0.x, 0.5f * (plugBase0.y + plugTip0.y) + 0.02f, 0.5f * (plugBase0.z + bMid0.z));

                        void RenderPanel(int col, int rowFromTop, Vector3 target, float azDeg, float elDeg, float dist, string label)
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

                        for (int f = 0; f < framesPerSegment; f++)
                        {
                            anim.Update(dt);
                            afCtrl.StepAllFoursPosture();
                            rig.StepHandFit(dt);
                            foreach (var sp in springBones) sp.ManualUpdate(dt);
                            ctrl.StepSoftBody(dt);
                            gpz.ApplyGPZContactsToRenderer();
                            if (gpz.LastDentActive) totalDentFrames++;

                            LipsyncPipelineTool.FillRect(combined, 0, 0, combined.width, combined.height, new Color32(22, 25, 32, 255));
                            RenderPanel(0, 0, fullCenter, 86f, 10f, 1.60f, "RIGHT SIDE");
                            RenderPanel(1, 0, fullCenter, 36f, 28f, 1.58f, "FRONT-3/4");
                            RenderPanel(0, 1, cleavClose, 0f, 8f, 0.54f, "FRONT CLEAVAGE");
                            RenderPanel(1, 1, cleavClose, 44f, 14f, 0.66f, "CLOSE-UP 3/4");

                            string yawTag = mIdx == 1 ? $" | YAW={afCtrl.LastLivePlugYawDeg:+0.0;-0.0;0.0}deg" : " | FIXED";
                            string header = $"[AF-{mIdx}] {spec.clipName} | {vTag.ToUpperInvariant()}{yawTag} | F={f + 1:D2}/{framesPerSegment:D2}";
                            LipsyncPipelineTool.DrawPixelTextTopDown(combined, 10, 11, 2, header, new Color32(255, 240, 160, 255));
                            combined.Apply(false);
                            File.WriteAllBytes(Path.Combine(tempFramesDir, $"frame_{globalFrame:D4}.png"), combined.EncodeToPNG());
                            globalFrame++;
                        }
                        totalSegments++;
                    }

                    // Clean up scene-bound helper objects before loading next variant's scene
                    if (visualPlugCapsule != null)
                    {
                        UnityEngine.Object.DestroyImmediate(visualPlugCapsule);
                        visualPlugCapsule = null;
                    }
                    if (camGo != null)
                    {
                        UnityEngine.Object.DestroyImmediate(camGo);
                        camGo = null;
                    }
                    afCtrl.ForceClearAllFoursStates();
                }

                string outDir = Path.GetDirectoryName(outMp4Path);
                if (!string.IsNullOrEmpty(outDir)) Directory.CreateDirectory(outDir);
                string inPattern = Path.Combine(tempFramesDir, "frame_%04d.png");
                var psi = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = ffmpegExe,
                    Arguments = $"-y -framerate {fps} -i \"{inPattern}\" -c:v libx264 -pix_fmt yuv420p -crf 23 -movflags +faststart \"{outMp4Path}\"",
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

                long fileBytes = new FileInfo(outMp4Path).Length;
                string normMp4 = outMp4Path.Replace("\\", "/");
                string durStr = ((float)globalFrame / fps).ToString("F2", CultureInfo.InvariantCulture);
                Debug.Log(
                    "RESULT_JSON:{\"status\":\"ok\""
                    + ",\"segments\":" + totalSegments
                    + ",\"frames\":" + globalFrame
                    + ",\"fps\":" + fps
                    + ",\"duration_sec\":" + durStr
                    + ",\"dent_frames\":" + totalDentFrames
                    + ",\"file_size_bytes\":" + fileBytes
                    + ",\"output_mp4\":\"" + normMp4 + "\"}");
                exitCode = 0;
            }
            catch (Exception ex)
            {
                Debug.LogError("ALLFOURS_RUNTIME_PREVIEW_ERROR: " + ex);
                exitCode = 1;
            }
            finally
            {
                if (afCtrlRef != null) afCtrlRef.ForceClearAllFoursStates();
                foreach (var sb in springBackups)
                {
                    if (sb.sp != null) sb.sp.m_updateType = sb.origType;
                }
                foreach (var smrB in smrBackups)
                {
                    if (smrB.smr != null)
                    {
                        smrB.smr.quality = smrB.origQual;
                        smrB.smr.updateWhenOffscreen = smrB.origOffscreen;
                        smrB.smr.forceMatrixRecalculationPerRender = smrB.origRecalc;
                    }
                }
                foreach (var s in swappedMats)
                {
                    if (s.mat != null && s.origSh != null)
                    {
                        s.mat.shader = s.origSh;
                        s.mat.renderQueue = s.origQ;
                    }
                }
                if (visualPlugCapsule != null) UnityEngine.Object.DestroyImmediate(visualPlugCapsule);
                if (plugMat != null) UnityEngine.Object.DestroyImmediate(plugMat);
                if (camGo != null) UnityEngine.Object.DestroyImmediate(camGo);
                if (rt != null)
                {
                    if (RenderTexture.active == rt) RenderTexture.active = null;
                    rt.Release();
                    UnityEngine.Object.DestroyImmediate(rt);
                }
                if (panelTex != null) UnityEngine.Object.DestroyImmediate(panelTex);
                if (combined != null) UnityEngine.Object.DestroyImmediate(combined);
                if (!string.IsNullOrEmpty(tempFramesDir) && Directory.Exists(tempFramesDir))
                {
                    try { Directory.Delete(tempFramesDir, true); } catch { }
                }
            }
            EditorApplication.Exit(exitCode);
        }

        private static List<int> ParseAllFoursIntCsv(string csv, int minVal, int maxVal)
        {
            var list = new List<int>();
            if (string.IsNullOrWhiteSpace(csv)) return list;
            foreach (var tok in csv.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (int.TryParse(tok.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v))
                {
                    v = Mathf.Clamp(v, minVal, maxVal);
                    if (!list.Contains(v)) list.Add(v);
                }
            }
            return list;
        }

        private const string AllFoursHeightMapFolder = "Assets/GameCharacters/Milltina/Data";

        private static void ConfigureGpzClothMaterial(Material mat, Shader targetShader, bool keepRtao)
        {
            if (mat == null || targetShader == null) return;
            mat.shader = targetShader;
            if (mat.HasProperty("_GPZ_DentEnable")) mat.SetFloat("_GPZ_DentEnable", 0f);
            if (mat.HasProperty("_GPZ_DentOn")) mat.SetFloat("_GPZ_DentOn", 0f);
            if (mat.HasProperty("_GPZ_TouchEnable")) mat.SetFloat("_GPZ_TouchEnable", 0f);
            if (mat.HasProperty("_GPZ_OccEnable")) mat.SetFloat("_GPZ_OccEnable", 0f);
            if (mat.HasProperty("_GPZ_AOEnable")) mat.SetFloat("_GPZ_AOEnable", 0f);
            if (mat.HasProperty("_GPZ_CSEnable")) mat.SetFloat("_GPZ_CSEnable", 0f);
            if (mat.HasProperty("_GPZ_SquishEnable")) mat.SetFloat("_GPZ_SquishEnable", 0f);
            if (mat.HasProperty("_GPZ_RodEnable")) mat.SetFloat("_GPZ_RodEnable", 0f);
            if (mat.HasProperty("_GPZ_RealEnable")) mat.SetFloat("_GPZ_RealEnable", 0f);
            if (mat.HasProperty("_GPZ_Mask")) mat.SetTexture("_GPZ_Mask", null);
            if (mat.HasProperty("_GPZ_ShadowMask")) mat.SetTexture("_GPZ_ShadowMask", null);
            if (mat.HasProperty("_LilSSRTAO")) mat.SetFloat("_LilSSRTAO", keepRtao ? 1f : 0f);
            if (mat.HasProperty("_LilSSRTAOStrength")) mat.SetFloat("_LilSSRTAOStrength", keepRtao ? 0.72f : 0f);
            if (keepRtao) mat.EnableKeyword("LILSSRT_DYN_RTAO_ONLY");
            else mat.DisableKeyword("LILSSRT_DYN_RTAO_ONLY");
            mat.EnableKeyword("GPZ_NO_LIGHT");
            EditorUtility.SetDirty(mat);
        }

        /// <summary>
        /// Non-destructively bakes exact premultiplied 2D XZ real-mesh heightfield assets
        /// (AllFoursHeightMap_v0/v1/v2.asset) from AllFoursUpperBodyPostureController's calibrated supine
        /// partner poses, wires them onto Milltina_Base.prefab, and upgrades chest-covering outfit materials
        /// (Lunabelle_UV2_BW, Lunabelle_UV3_BW, Lunabelle_NameCard_BW, NutsBunny_Black) to GPZ_lilSSRT
        /// with all non-HeightMap GPZ flags off so cloth deforms in lockstep with breasts in AllFours.
        /// </summary>
        public static void CalibrateAllFoursHeightMapsAndOutfitsBatch()
        {
            int exitCode = 1;
            GameObject prefabRoot = null;
            GameObject partnerInst = null;
            Mesh tmpBake = new Mesh { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                string basePrefabPath = "Assets/GameCharacters/Milltina/Milltina_Base.prefab";
                const int tileSize = 128;
                const float softnessM = 0.0015f;

                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

                Shader shGpzOpaque = Shader.Find("Hidden/GPZ_lilSSRT/OpaqueOutline");
                Shader shGpzTrans = Shader.Find("Hidden/GPZ_lilSSRT/TransparentOutline");
                if (shGpzOpaque == null || shGpzTrans == null)
                    throw new InvalidOperationException($"Missing GPZ_lilSSRT shaders: opaque={shGpzOpaque != null} trans={shGpzTrans != null}");

                prefabRoot = PrefabUtility.LoadPrefabContents(basePrefabPath);
                if (prefabRoot == null) throw new FileNotFoundException($"Missing {basePrefabPath}");

                var afCtrl = prefabRoot.GetComponent<AllFoursUpperBodyPostureController>();
                if (afCtrl == null || !afCtrl.isCalibrated || afCtrl.calibrations == null || afCtrl.calibrations.Length < 6)
                    throw new InvalidOperationException("AllFoursUpperBodyPostureController missing or uncalibrated on Milltina_Base.prefab.");
                if (afCtrl.partnerPrefab == null)
                    throw new InvalidOperationException("AllFoursUpperBodyPostureController.partnerPrefab is null.");

                partnerInst = UnityEngine.Object.Instantiate(afCtrl.partnerPrefab);
                partnerInst.name = "__BakeAllFoursHMapPartnerTemp";
                partnerInst.hideFlags = HideFlags.HideAndDontSave;
                var pAnim = partnerInst.GetComponentInChildren<Animator>(true);
                if (pAnim == null || !pAnim.isHuman)
                    throw new InvalidOperationException("Partner prefab lacks a Humanoid Animator.");
                pAnim.enabled = false;
                var pBones = new Dictionary<HumanBodyBones, Transform>(32);
                for (int i = 0; i < AllFoursUpperBodyPostureController.PartnerBoneOrder.Length; i++)
                {
                    HumanBodyBones hb = AllFoursUpperBodyPostureController.PartnerBoneOrder[i];
                    Transform bt = pAnim.GetBoneTransform(hb);
                    if (bt != null) pBones[hb] = bt;
                }
                foreach (var smr in partnerInst.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    if (smr != null) smr.quality = SkinQuality.Bone4;

                int bakedVariants = 0;
                float worstErrMm = 0f;
                for (int vIdx = 0; vIdx < 3; vIdx++)
                {
                    AllFoursPartnerCalibration refCal = null;
                    for (int i = 0; i < afCtrl.calibrations.Length; i++)
                    {
                        var c = afCtrl.calibrations[i];
                        if (c != null && c.variantIndex == vIdx && c.motionIndex == 0) { refCal = c; break; }
                    }
                    if (refCal == null) throw new InvalidOperationException($"Missing AllFours refCal for variant {vIdx}.");

                    partnerInst.transform.SetPositionAndRotation(refCal.partnerRootLocalPos, refCal.partnerRootLocalRot);
                    partnerInst.transform.localScale = refCal.partnerRootLocalScale;
                    if (refCal.bonePoses != null)
                    {
                        for (int bi = 0; bi < refCal.bonePoses.Length; bi++)
                            if (pBones.TryGetValue(refCal.bonePoses[bi].bone, out Transform bt) && bt != null)
                                bt.localRotation = refCal.bonePoses[bi].localRotation;
                    }

                    // Tight 52cm x 52cm window centered on the vertical groin plug XZ (~4.06mm/texel at 128x128)
                    Vector4 boundsXZ = new Vector4(-0.26f, refCal.plugBaseLocal.z - 0.24f, 0.52f, 0.52f);
                    var tex = new Texture2D(tileSize, tileSize, TextureFormat.RGBAHalf, false, true);
                    var pixels = new Color[tileSize * tileSize];
                    RasterizePartnerHeightTile(partnerInst, boundsXZ, tileSize, tileSize, pixels, tileSize, 0, 0, tmpBake,
                        out int occCells, out float maxTopY, out float maxErrMm);
                    tex.SetPixels(pixels);

                    string assetPath = $"{AllFoursHeightMapFolder}/AllFoursHeightMap_v{vIdx}.asset";
                    var hmAsset = SaveHeightMapAsset(assetPath, tex, tileSize, tileSize, 1, 1, 1, boundsXZ);

                    for (int i = 0; i < afCtrl.calibrations.Length; i++)
                    {
                        var c = afCtrl.calibrations[i];
                        if (c != null && c.variantIndex == vIdx)
                        {
                            c.heightMapAsset = hmAsset;
                            c.heightMapSoftnessMeters = softnessM;
                            c.heightMapMaxSpreadMeters = 0.012f;
                            c.heightMapSpreadGain = 0.28f;
                            c.heightMapNormalBlend = 0.65f;
                            c.heightMapShadeDepthMeters = 0.032f;
                        }
                    }

                    bakedVariants++;
                    if (maxErrMm > worstErrMm) worstErrMm = maxErrMm;
                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "BAKE_ALLFOURS_HMAP[v{0}]: cells={1}/{2} maxTopY={3:F1}mm maxVertErr={4:F2}mm bounds=({5:F2},{6:F2},{7:F2},{8:F2}) path={9}",
                        vIdx, occCells, tileSize * tileSize, maxTopY * 1000f, maxErrMm,
                        boundsXZ.x, boundsXZ.y, boundsXZ.z, boundsXZ.w, assetPath));
                }

                // Upgrade the 4 chest-top outfit materials to GPZ_lilSSRT (zero non-HeightMap GPZ effects!)
                var matUpgrades = new (string path, Shader sh, bool rtao)[]
                {
                    ("Assets/GameCharacters/Milltina/Outfits/Lunabelle/Materials/Lunabelle_UV3_BW.mat", shGpzTrans, false),
                    ("Assets/GameCharacters/Milltina/Outfits/Lunabelle/Materials/Lunabelle_UV2_BW.mat", shGpzOpaque, true),
                    ("Assets/GameCharacters/Milltina/Outfits/Lunabelle/Materials/Lunabelle_NameCard_BW.mat", shGpzOpaque, true),
                    ("Assets/GameCharacters/Milltina/Outfits/NutsBunny/Materials/NutsBunny_Black.mat", shGpzOpaque, true),
                };
                int upgradedMats = 0;
                for (int mi = 0; mi < matUpgrades.Length; mi++)
                {
                    var m = AssetDatabase.LoadAssetAtPath<Material>(matUpgrades[mi].path);
                    if (m == null) throw new FileNotFoundException($"Missing outfit material: {matUpgrades[mi].path}");
                    ConfigureGpzClothMaterial(m, matUpgrades[mi].sh, matUpgrades[mi].rtao);
                    upgradedMats++;
                    Debug.Log($"UPGRADE_OUTFIT_GPZ_MAT: {m.name} -> {m.shader.name} (rtao={matUpgrades[mi].rtao})");
                }

                EditorUtility.SetDirty(afCtrl);
                PrefabUtility.SaveAsPrefabAsset(prefabRoot, basePrefabPath);
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

                bool ok = bakedVariants == 3 && upgradedMats == 4;
                Debug.Log($"RESULT_JSON:{{\"ok\":{(ok ? "true" : "false")},\"bakedVariants\":{bakedVariants},\"worstErrMm\":{worstErrMm.ToString("F2", CultureInfo.InvariantCulture)},\"upgradedMats\":{upgradedMats}}}");
                exitCode = ok ? 0 : 1;
            }
            catch (Exception ex)
            {
                Debug.LogError("ALLFOURS_HMAP_BAKE_ERROR: " + ex);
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

        /// <summary>
        /// Fast (-nographics ~25s) end-to-end diagnostic verifying:
        ///   1) AllFours live PartnerHeightMapAsset GPU squish (zero empty-air over-squish, 0mm partner pen)
        ///   2) Lunabelle &amp; Nuts Bunny breast-underside cloth fit in AllFours (dual-offset GPU HeightMap lockstep)
        ///   3) KneelB (Scene_Kneel_NSeries) forced top-off &amp; UI lock across Default / Lunabelle / Nuts Bunny
        ///      plus clean restoration upon leaving KneelB.
        /// </summary>
        public static void DiagnoseAllFoursOutfitsAndGuardBatch()
        {
            int exitCode = 1;
            Mesh bodyBake = null;
            Mesh clothBake = null;
            GameObject charGo = null;
            try
            {
                string playableScenePath = "Assets/Scenes/MilltinaPlayableScene.unity";
                string basePrefabPath = "Assets/GameCharacters/Milltina/Milltina_Base.prefab";
                string controllerPath = "Assets/GameCharacters/Common/Motions/CharacterMotionController.controller";

                var ac = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(controllerPath);
                if (ac == null) throw new FileNotFoundException($"Missing controller: {controllerPath}");
                var basePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(basePrefabPath);
                if (basePrefab == null) throw new FileNotFoundException($"Missing prefab: {basePrefabPath}");

                EditorSceneManager.OpenScene(playableScenePath, OpenSceneMode.Single);
                var menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
                if (menuCtrl == null) throw new InvalidOperationException("SettingsMenuController missing.");
                var app = menuCtrl.CharacterAppearance ?? menuCtrl.GetComponent<CharacterAppearanceController>();
                menuCtrl.InitializeState();

                foreach (var root in menuCtrl.gameObject.scene.GetRootGameObjects())
                    if (root != null) root.SetActive(false);

                charGo = UnityEngine.Object.Instantiate(basePrefab);
                charGo.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                charGo.transform.localScale = Vector3.one;
                app.BindCharacter(charGo);

                var anim = charGo.GetComponentInChildren<Animator>(true);
                var ctrl = charGo.GetComponentInChildren<SoftBodyBreastController>(true);
                var rig = charGo.GetComponent<SelfHandBreastRigController>() ?? charGo.GetComponentInChildren<SelfHandBreastRigController>(true);
                var gpz = charGo.GetComponent<GPZOpenXRContactBridge>() ?? charGo.GetComponentInChildren<GPZOpenXRContactBridge>(true);
                var afCtrl = charGo.GetComponent<AllFoursUpperBodyPostureController>();
                var springBones = charGo.GetComponentsInChildren<VRMSpringBone>(true);
                for (int i = 0; i < springBones.Length; i++)
                {
                    springBones[i].m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual;
                    springBones[i].Setup(force: true);
                }

                anim.runtimeAnimatorController = ac;
                anim.applyRootMotion = false;
                anim.enabled = true;
                afCtrl.CacheReferences();
                gpz.CacheReferences();
                ctrl.linkedAllFours = afCtrl;

                SkinnedMeshRenderer bodySmr = null;
                SkinnedMeshRenderer lunaTopSmr = null;
                SkinnedMeshRenderer nutsBodySmr = null;
                SkinnedMeshRenderer mhBikiniSmr = null;
                SkinnedMeshRenderer liliaTopSmr = null;
                foreach (var smr in charGo.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    if (smr == null) continue;
                    smr.quality = SkinQuality.Bone4;
                    smr.updateWhenOffscreen = true;
                    smr.forceMatrixRecalculationPerRender = true;
                    if (smr.name == "Milltina_body") bodySmr = smr;
                    else if (smr.name == "Lunabelle_Maid_Top") lunaTopSmr = smr;
                    else if (smr.name == "NutsBunny_Body") nutsBodySmr = smr;
                    else if (smr.name == "MhWitch_Bikini") mhBikiniSmr = smr;
                    else if (smr.name == "LiliaMare_Bikini_Top") liliaTopSmr = smr;
                }

                var bodyBws = bodySmr.sharedMesh.boneWeights;
                var bodyBones = bodySmr.bones;
                var breastBoneIdx = new HashSet<int>();
                for (int bi = 0; bi < bodyBones.Length; bi++)
                {
                    if (bodyBones[bi] != null && bodyBones[bi].name.IndexOf("Breast", StringComparison.OrdinalIgnoreCase) >= 0)
                        breastBoneIdx.Add(bi);
                }
                var breastVertList = new List<int>(2048);
                for (int vi = 0; vi < bodyBws.Length; vi++)
                {
                    var bw = bodyBws[vi];
                    float wb = (breastBoneIdx.Contains(bw.boneIndex0) ? bw.weight0 : 0f)
                             + (breastBoneIdx.Contains(bw.boneIndex1) ? bw.weight1 : 0f)
                             + (breastBoneIdx.Contains(bw.boneIndex2) ? bw.weight2 : 0f)
                             + (breastBoneIdx.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                    if (wb >= 0.25f) breastVertList.Add(vi);
                }

                bodyBake = new Mesh { hideFlags = HideFlags.HideAndDontSave };
                clothBake = new Mesh { hideFlags = HideFlags.HideAndDontSave };

                const float dt = 1f / 30f;
                int[] uiVariants = { 0, 1, 2 }; // 0=Cow0, 1=Cow100, 2=PlusXL
                string[] vNames = { "Cow0", "Cow100", "PlusXL" };
                int hmapChecksPassed = 0;
                int outfitChecksPassed = 0;

                for (int vi = 0; vi < uiVariants.Length; vi++)
                {
                    app.SelectBodyVariant(uiVariants[vi]);
                    app.SelectOutfitPreset(0);
                    anim.Rebind();
                    anim.SetFloat("MotionSpeed", 1.0f);
                    anim.SetInteger("PostureMode", 2);
                    anim.SetInteger("MotionIndex", 0);

                    for (int w = 0; w < 30; w++)
                    {
                        anim.Update(dt);
                        afCtrl.StepAllFoursPosture();
                        if (rig != null) rig.StepHandFit(dt);
                        foreach (var sp in springBones) if (sp != null && sp.isActiveAndEnabled) sp.ManualUpdate(dt);
                        ctrl.StepSoftBody(dt);
                        gpz.ApplyGPZContactsToRenderer();
                    }

                    bool hasHm = gpz.TryGetExternalHeightMapSquish(out PartnerHeightMapAsset hmAsset, out Matrix4x4 hmW2L, out Matrix4x4 hmL2W,
                        out int f0, out int f1, out float fFrac, out float softM, out float maxSpr, out float sprGain, out float nBlend);
                    bool liveHmOk = afCtrl.ActiveHeightMapSquish && hasHm;
                    if (!liveHmOk || hmAsset == null || !hmAsset.IsValid)
                        throw new InvalidOperationException($"AllFours live HeightMap not active on {vNames[vi]}!");
                    hmAsset.WarmupCpuCache();

                    Vector3 bMid = 0.5f * (ctrl.breastLeft.position + ctrl.breastRight.position);
                    bodySmr.BakeMesh(bodyBake, true);
                    var bVertsRaw = bodyBake.vertices;
                    var bNormsRaw = bodyBake.normals;
                    Matrix4x4 bToW = Matrix4x4.TRS(bodySmr.transform.position, bodySmr.transform.rotation, Vector3.one);

                    var bCpuW = new Vector3[breastVertList.Count];
                    var bHmNakedW = new Vector3[breastVertList.Count];
                    var bHmClothedW = new Vector3[breastVertList.Count];
                    Matrix4x4 bodyClothedW2L = Matrix4x4.Translate(new Vector3(0f, -0.0032f, 0f)) * hmW2L;
                    Matrix4x4 bodyClothedL2W = hmL2W * Matrix4x4.Translate(new Vector3(0f, +0.0032f, 0f));
                    Matrix4x4 clothSyncW2L = Matrix4x4.Translate(new Vector3(0f, -0.0005f, 0f)) * hmW2L;
                    Matrix4x4 clothSyncL2W = hmL2W * Matrix4x4.Translate(new Vector3(0f, +0.0005f, 0f));

                    float hmMaxSq = 0f;
                    int hmVerts = 0;
                    int partnerPenVerts = 0;
                    for (int k = 0; k < breastVertList.Count; k++)
                    {
                        int idx = breastVertList[k];
                        Vector3 pw = bToW.MultiplyPoint3x4(bVertsRaw[idx]);
                        Vector3 nw = bToW.MultiplyVector(bNormsRaw[idx]).normalized;
                        bCpuW[k] = pw;
                        Vector3 n1 = nw;
                        bHmNakedW[k] = GPZOpenXRContactBridge.EvaluateHeightMapSquishWorld(
                            pw, ref n1, hmAsset, hmW2L, hmL2W, f0, f1, fFrac, softM, maxSpr, sprGain, nBlend, 1f, bMid.x, out float push1);
                        if (push1 > 0.001f) hmVerts++;
                        if (push1 > hmMaxSq) hmMaxSq = push1;

                        Vector3 n2 = nw;
                        bHmClothedW[k] = GPZOpenXRContactBridge.EvaluateHeightMapSquishWorld(
                            pw, ref n2, hmAsset, bodyClothedW2L, bodyClothedL2W, f0, f1, fFrac, softM, maxSpr, sprGain, nBlend, 1f, bMid.x, out _);

                        Vector3 pL = hmW2L.MultiplyPoint3x4(bHmNakedW[k]);
                        if (hmAsset.TrySampleLocal(pL.x, pL.z, f0, f1, fFrac, out float pTopY, out _, out float occ) && occ > 0.65f && pL.y < pTopY - 0.0015f)
                            partnerPenVerts++;
                    }
                    bool hmPass = !gpz.externalUndersideSquishEnabled && gpz.externalHeightMapEnabled && partnerPenVerts == 0 && hmMaxSq <= 0.028f;
                    if (hmPass) hmapChecksPassed++;
                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "ALLFOURS_GUARD_DIAG[{0}]: liveHMap={1} flatPlaneOff={2} hmSquishVerts={3} hmMaxSquish={4:F1}mm partnerPenVerts={5} ok={6}",
                        vNames[vi], gpz.externalHeightMapEnabled, !gpz.externalUndersideSquishEnabled, hmVerts, hmMaxSq * 1000f, partnerPenVerts, hmPass));

                    // Verify Lunabelle & Nuts Bunny breast-underside cloth fit (strictly lower-bust cup zone <= 18mm from CPU breast!)
                    void CheckOutfit(string label, SkinnedMeshRenderer smr, int presetIdx)
                    {
                        app.SelectOutfitPreset(presetIdx);
                        gpz.ApplyGPZContactsToRenderer();
                        if (smr == null || !smr.gameObject.activeInHierarchy)
                            throw new InvalidOperationException($"{label} inactive for preset {presetIdx}");
                        bool hasGpzShader = false;
                        foreach (var m in smr.sharedMaterials)
                            if (m != null && m.shader != null && m.shader.name.IndexOf("GPZ_lilSSRT", StringComparison.OrdinalIgnoreCase) >= 0)
                                hasGpzShader = true;

                        smr.BakeMesh(clothBake, true);
                        var cvRaw = clothBake.vertices;
                        Matrix4x4 cToW = Matrix4x4.TRS(smr.transform.position, smr.transform.rotation, Vector3.one);

                        // Filter strictly to breast-weighted cloth vertices when the mesh carries breast bone weights
                        // (so one-piece waist bows / metal hip chains on MhWitch_Bikini or lower leotard on NutsBunny are never miscounted as bust cup).
                        var clothBws = smr.sharedMesh != null ? smr.sharedMesh.boneWeights : null;
                        var clothBones = smr.bones;
                        var clothBreastBoneIdx = new HashSet<int>();
                        if (clothBones != null)
                        {
                            for (int bi = 0; bi < clothBones.Length; bi++)
                                if (clothBones[bi] != null && clothBones[bi].name.IndexOf("Breast", StringComparison.OrdinalIgnoreCase) >= 0)
                                    clothBreastBoneIdx.Add(bi);
                        }
                        bool filterByBreastWeight = clothBws != null && clothBws.Length == cvRaw.Length && clothBreastBoneIdx.Count > 0;

                        double sumCpu = 0, sumSync = 0;
                        float maxSync = 0f, maxPartnerPen = 0f;
                        int cnt = 0;
                        for (int ci = 0; ci < cvRaw.Length; ci++)
                        {
                            if (filterByBreastWeight)
                            {
                                var bw = clothBws[ci];
                                float wb = (clothBreastBoneIdx.Contains(bw.boneIndex0) ? bw.weight0 : 0f)
                                         + (clothBreastBoneIdx.Contains(bw.boneIndex1) ? bw.weight1 : 0f)
                                         + (clothBreastBoneIdx.Contains(bw.boneIndex2) ? bw.weight2 : 0f)
                                         + (clothBreastBoneIdx.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                                if (wb < 0.25f) continue;
                            }
                            Vector3 cw = cToW.MultiplyPoint3x4(cvRaw[ci]);
                            if (Mathf.Abs(cw.x - bMid.x) < 0.015f || Mathf.Abs(cw.x - bMid.x) > 0.125f ||
                                Mathf.Abs(cw.z - bMid.z) > 0.10f || cw.y > bMid.y - 0.025f)
                                continue;
                            float dCpu2 = 999f;
                            for (int k = 0; k < bCpuW.Length; k++)
                            {
                                float d = (cw - bCpuW[k]).sqrMagnitude;
                                if (d < dCpu2) dCpu2 = d;
                            }
                            if (dCpu2 > 0.018f * 0.018f) continue; // strictly breast-underside cloth cup

                            Vector3 dn = Vector3.down;
                            Vector3 cwSync = GPZOpenXRContactBridge.EvaluateHeightMapSquishWorld(
                                cw, ref dn, hmAsset, clothSyncW2L, clothSyncL2W, f0, f1, fFrac, softM, maxSpr, sprGain, nBlend, 1f, bMid.x, out _);
                            float dSync2 = 999f;
                            for (int k = 0; k < bHmClothedW.Length; k++)
                            {
                                float d = (cwSync - bHmClothedW[k]).sqrMagnitude;
                                if (d < dSync2) dSync2 = d;
                            }
                            float gCpu = Mathf.Sqrt(dCpu2) * 1000f;
                            float gSync = Mathf.Sqrt(dSync2) * 1000f;
                            sumCpu += gCpu;
                            sumSync += gSync;
                            if (gSync > maxSync) maxSync = gSync;

                            Vector3 cL = hmW2L.MultiplyPoint3x4(cwSync);
                            if (hmAsset.TrySampleLocal(cL.x, cL.z, f0, f1, fFrac, out float pTopY, out _, out float occ) && occ > 0.65f && cL.y < pTopY)
                            {
                                float pPen = (pTopY - cL.y) * 1000f;
                                if (pPen > maxPartnerPen) maxPartnerPen = pPen;
                            }
                            cnt++;
                        }
                        float meanCpu = cnt > 0 ? (float)(sumCpu / cnt) : 999f;
                        float meanSync = cnt > 0 ? (float)(sumSync / cnt) : 999f;
                        bool pass = hasGpzShader && cnt > 0 && meanSync <= 8.5f && maxPartnerPen <= 1.5f;
                        if (pass) outfitChecksPassed++;
                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "ALLFOURS_OUTFIT_DIAG[{0} {1}]: n={2} gpzSh={3} cupCpuGapMean={4:F1}mm cupSyncedGapMean={5:F1}mm max={6:F1}mm partnerPenMax={7:F2}mm ok={8}",
                            vNames[vi], label, cnt, hasGpzShader, meanCpu, meanSync, maxSync, maxPartnerPen, pass));
                    }

                    CheckOutfit("Lunabelle_Top", lunaTopSmr, 1);
                    CheckOutfit("NutsBunny_Body", nutsBodySmr, 2);
                    if (mhBikiniSmr != null)
                        CheckOutfit("MhWitch_Bikini", mhBikiniSmr, 3);
                    if (liliaTopSmr != null)
                        CheckOutfit("LiliaMare_Bikini_Top", liliaTopSmr, 4);
                }

                // 3) Verify KneelB (Scene_Kneel_NSeries) forced top-off & UI lock for restricted outfits
                //    AND exception (selectable tops + 3-variant KneelB_Mekuri_* / KneelB_Shift_*) for Nuts Bunny & MH_Witch!
                int kneelIdx = -1, kneelBIdx = -1;
                for (int si = 0; si < menuCtrl.Catalog.scenes.Length; si++)
                {
                    var s = menuCtrl.Catalog.scenes[si];
                    if (s == null) continue;
                    if (s.sceneId == "Scene_Kneel") kneelIdx = si;
                    if (s.sceneId == "Scene_Kneel_NSeries") kneelBIdx = si;
                }
                if (kneelIdx < 0 || kneelBIdx < 0)
                    throw new InvalidOperationException($"Missing Scene_Kneel ({kneelIdx}) or Scene_Kneel_NSeries ({kneelBIdx}).");

                Transform chipTopsT = null;
                foreach (var t in menuCtrl.GetComponentsInChildren<Transform>(true))
                    if (t != null && t.name == "Chip_tops") { chipTopsT = t; break; }
                var chipTopsBtn = chipTopsT != null ? chipTopsT.GetComponent<UnityEngine.UI.Button>() : null;

                float GetBsW(SkinnedMeshRenderer smr, string bsName)
                {
                    if (smr == null || smr.sharedMesh == null) return -1f;
                    int idx = smr.sharedMesh.GetBlendShapeIndex(bsName);
                    return idx >= 0 ? smr.GetBlendShapeWeight(idx) : -1f;
                }

                // Start on Scene_Kneel with Lunabelle tops=ON (and verify KneelB_* weights = 0 outside KneelB)
                app.SelectBodyVariant(1, allowBlackout: false); // Cow100
                menuCtrl.SelectScene(kneelIdx, applyDefaultMotion: false);
                app.SelectOutfitPreset(1);
                bool startLunaOn = app.IsOutfitPartEnabledById("tops") && lunaTopSmr.gameObject.activeSelf && (chipTopsBtn == null || chipTopsBtn.interactable);

                // Enter Scene_Kneel_NSeries (膝立ち B) -> Lunabelle tops forced OFF & locked!
                menuCtrl.SelectScene(kneelBIdx, applyDefaultMotion: false);
                bool kbLunaOff = app.IsTopsForcedOffByScene &&
                                 app.IsOutfitPartLockedDisabled("tops") &&
                                 !app.IsOutfitPartEnabledById("tops") &&
                                 !lunaTopSmr.gameObject.activeSelf &&
                                 (chipTopsBtn == null || !chipTopsBtn.interactable);
                bool kbLunaToggleBlocked = !app.ToggleOutfitPartById("tops") && !lunaTopSmr.gameObject.activeSelf;

                // Switch to Nuts Bunny WHILE in Scene_Kneel_NSeries -> tops REMAINS selectable, ON by default, KneelB_Mekuri_Cow100 = 100!
                app.SelectOutfitPreset(2);
                bool kbNutsSelectable = app.IsTopsForcedOffByScene &&
                                        !app.IsOutfitPartLockedDisabled("tops") &&
                                        app.IsOutfitPartEnabledById("tops") &&
                                        nutsBodySmr.gameObject.activeSelf &&
                                        (chipTopsBtn == null || chipTopsBtn.interactable) &&
                                        GetBsW(nutsBodySmr, "KneelB_Mekuri_Cow100") > 99f &&
                                        GetBsW(nutsBodySmr, "KneelB_Mekuri_Cow0") < 0.5f &&
                                        GetBsW(nutsBodySmr, "KneelB_Mekuri_PlusXL") < 0.5f;
                bool kbNutsToggleOk = !app.ToggleOutfitPartById("tops") && !nutsBodySmr.gameObject.activeSelf &&
                                      app.ToggleOutfitPartById("tops") && nutsBodySmr.gameObject.activeSelf &&
                                      GetBsW(nutsBodySmr, "KneelB_Mekuri_Cow100") > 99f;

                // Switch to MH_Witch WHILE in Scene_Kneel_NSeries -> tops REMAINS selectable, ON by default, KneelB_Shift_Cow100 = 100!
                bool kbMhSelectable = true;
                bool kbMhToggleOk = true;
                if (mhBikiniSmr != null)
                {
                    app.SelectOutfitPreset(3);
                    kbMhSelectable = app.IsTopsForcedOffByScene &&
                                     !app.IsOutfitPartLockedDisabled("tops") &&
                                     app.IsOutfitPartEnabledById("tops") &&
                                     mhBikiniSmr.gameObject.activeSelf &&
                                     (chipTopsBtn == null || chipTopsBtn.interactable) &&
                                     GetBsW(mhBikiniSmr, "KneelB_Shift_Cow100") > 99f &&
                                     GetBsW(mhBikiniSmr, "KneelB_Shift_Cow0") < 0.5f &&
                                     GetBsW(mhBikiniSmr, "KneelB_Shift_PlusXL") < 0.5f;
                    kbMhToggleOk = !app.ToggleOutfitPartById("tops") && !mhBikiniSmr.gameObject.activeSelf &&
                                   app.ToggleOutfitPartById("tops") && mhBikiniSmr.gameObject.activeSelf &&
                                   GetBsW(mhBikiniSmr, "KneelB_Shift_Cow100") > 99f;
                }

                // Switch to Lilia Mare WHILE in Scene_Kneel_NSeries -> LiliaMare_Bikini_Top forced OFF & locked!
                bool kbLiliaOff = true;
                bool kbLiliaToggleBlocked = true;
                if (liliaTopSmr != null)
                {
                    app.SelectOutfitPreset(4);
                    kbLiliaOff = app.IsTopsForcedOffByScene &&
                                 app.IsOutfitPartLockedDisabled("tops") &&
                                 !app.IsOutfitPartEnabledById("tops") &&
                                 !liliaTopSmr.gameObject.activeSelf &&
                                 (chipTopsBtn == null || !chipTopsBtn.interactable);
                    kbLiliaToggleBlocked = !app.ToggleOutfitPartById("tops") && !liliaTopSmr.gameObject.activeSelf;
                }

                // Switch to Default WHILE in Scene_Kneel_NSeries -> tops remains unequipped/hidden
                app.SelectOutfitPreset(0);
                bool kbDefOk = app.IsTopsForcedOffByScene && (chipTopsT == null || !chipTopsT.gameObject.activeSelf);

                // Leave Scene_Kneel_NSeries -> Nuts Bunny & MH_Witch stay ON with KneelB_* cleared to 0; Lunabelle & Lilia Mare restored ON & unlocked!
                app.SelectOutfitPreset(2);
                menuCtrl.SelectScene(kneelIdx, applyDefaultMotion: false);
                bool leaveNutsRestored = !app.IsTopsForcedOffByScene &&
                                         !app.IsOutfitPartLockedDisabled("tops") &&
                                         app.IsOutfitPartEnabledById("tops") &&
                                         nutsBodySmr.gameObject.activeSelf &&
                                         GetBsW(nutsBodySmr, "KneelB_Mekuri_Cow0") < 0.5f &&
                                         GetBsW(nutsBodySmr, "KneelB_Mekuri_Cow100") < 0.5f &&
                                         GetBsW(nutsBodySmr, "KneelB_Mekuri_PlusXL") < 0.5f &&
                                         (chipTopsBtn == null || chipTopsBtn.interactable);

                bool leaveMhRestored = true;
                if (mhBikiniSmr != null)
                {
                    app.SelectOutfitPreset(3);
                    leaveMhRestored = app.IsOutfitPartEnabledById("tops") && mhBikiniSmr.gameObject.activeSelf &&
                                      GetBsW(mhBikiniSmr, "KneelB_Shift_Cow0") < 0.5f &&
                                      GetBsW(mhBikiniSmr, "KneelB_Shift_Cow100") < 0.5f &&
                                      GetBsW(mhBikiniSmr, "KneelB_Shift_PlusXL") < 0.5f;
                }

                bool leaveLiliaRestored = true;
                if (liliaTopSmr != null)
                {
                    app.SelectOutfitPreset(4);
                    leaveLiliaRestored = app.IsOutfitPartEnabledById("tops") && liliaTopSmr.gameObject.activeSelf;
                }

                // Verify Lunabelle also restored ON, AND test manual-OFF preserved across KneelB round-trip!
                app.SelectOutfitPreset(1);
                bool leaveLunaOn = app.IsOutfitPartEnabledById("tops") && lunaTopSmr.gameObject.activeSelf;
                app.ToggleOutfitPartById("tops"); // manual OFF
                bool manualOffOk = !app.IsOutfitPartEnabledById("tops") && !lunaTopSmr.gameObject.activeSelf;
                menuCtrl.SelectScene(kneelBIdx, applyDefaultMotion: false);
                menuCtrl.SelectScene(kneelIdx, applyDefaultMotion: false);
                bool manualOffPreserved = !app.IsTopsForcedOffByScene && !app.IsOutfitPartEnabledById("tops") && !lunaTopSmr.gameObject.activeSelf &&
                                          (chipTopsBtn == null || chipTopsBtn.interactable);

                bool kneelBOk = startLunaOn && kbLunaOff && kbLunaToggleBlocked &&
                                kbNutsSelectable && kbNutsToggleOk &&
                                kbMhSelectable && kbMhToggleOk &&
                                kbLiliaOff && kbLiliaToggleBlocked && kbDefOk &&
                                leaveNutsRestored && leaveMhRestored && leaveLiliaRestored &&
                                leaveLunaOn && manualOffOk && manualOffPreserved;
                Debug.Log($"KNEELB_TOPS_LOCK_DIAG: ok={kneelBOk} startLunaOn={startLunaOn} kbLunaOff={kbLunaOff} kbLunaBlocked={kbLunaToggleBlocked} kbNutsSel={kbNutsSelectable} kbNutsTog={kbNutsToggleOk} kbMhSel={kbMhSelectable} kbMhTog={kbMhToggleOk} kbLiliaOff={kbLiliaOff} kbLiliaBlocked={kbLiliaToggleBlocked} kbDefOk={kbDefOk} leaveNutsRestored={leaveNutsRestored} leaveMhRestored={leaveMhRestored} leaveLiliaRestored={leaveLiliaRestored} leaveLunaOn={leaveLunaOn} manualOffPreserved={manualOffPreserved}");

                // 4) Quantitative 3-variant live KneelB pose check (02-0) for Nuts Bunny (Mekuri) & MH_Witch (Shift):
                //    Verify BlendShape activation, nipple exposure clearance (>=15mm), and bust skin penetration (<=2.5mm)!
                afCtrl.ForceClearAllFoursStates();
                menuCtrl.SelectScene(kneelBIdx, applyDefaultMotion: false);
                int kneelBPoseChecksPassed = 0;
                int kneelBPoseExpected = 3 + (mhBikiniSmr != null ? 3 : 0);
                string[] nbKbKeys = { "KneelB_Mekuri_Cow0", "KneelB_Mekuri_Cow100", "KneelB_Mekuri_PlusXL" };
                string[] mhKbKeys = { "KneelB_Shift_Cow0", "KneelB_Shift_Cow100", "KneelB_Shift_PlusXL" };

                Vector3 ClosestPtTri(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
                {
                    Vector3 ab = b - a, ac = c - a, ap = p - a;
                    float d1 = Vector3.Dot(ab, ap), d2 = Vector3.Dot(ac, ap);
                    if (d1 <= 0f && d2 <= 0f) return a;
                    Vector3 bp = p - b;
                    float d3 = Vector3.Dot(ab, bp), d4 = Vector3.Dot(ac, bp);
                    if (d3 >= 0f && d4 <= d3) return b;
                    float vc = d1 * d4 - d3 * d2;
                    if (vc <= 0f && d1 >= 0f && d3 <= 0f) return a + (d1 / (d1 - d3)) * ab;
                    Vector3 cp = p - c;
                    float d5 = Vector3.Dot(ab, cp), d6 = Vector3.Dot(ac, cp);
                    if (d6 >= 0f && d5 <= d6) return c;
                    float vb = d5 * d2 - d1 * d6;
                    if (vb <= 0f && d2 >= 0f && d6 <= 0f) return a + (d2 / (d2 - d6)) * ac;
                    float va = d3 * d6 - d5 * d4;
                    if (va <= 0f && (d4 - d3) >= 0f && (d5 - d6) >= 0f) return b + ((d4 - d3) / ((d4 - d3) + (d5 - d6))) * (c - b);
                    float denom = 1f / (va + vb + vc);
                    return a + ab * (vb * denom) + ac * (vc * denom);
                }

                for (int vi = 0; vi < 3; vi++)
                {
                    app.SelectBodyVariant(vi, allowBlackout: false);
                    anim.SetFloat("MotionSpeed", 1.0f);
                    anim.SetInteger("PostureMode", 0);
                    anim.SetInteger("MotionIndex", 6); // 02-0
                    for (int w = 0; w < 24; w++)
                    {
                        anim.Update(dt);
                        if (rig != null) rig.StepHandFit(dt);
                        foreach (var sp in springBones) if (sp != null && sp.isActiveAndEnabled) sp.ManualUpdate(dt);
                        ctrl.StepSoftBody(dt);
                    }
                    bool hasNipL = gpz.GetLiveCleavageSocketWorld(CleavageSocketMode.NippleLeft, out Vector3 nipLW, out _);
                    bool hasNipR = gpz.GetLiveCleavageSocketWorld(CleavageSocketMode.NippleRight, out Vector3 nipRW, out _);

                    bodySmr.BakeMesh(bodyBake, useScale: true);
                    Matrix4x4 bToW = Matrix4x4.TRS(bodySmr.transform.position, bodySmr.transform.rotation, Vector3.one);
                    Vector3[] bvRaw = bodyBake.vertices;
                    var bvL = new Vector3[bvRaw.Length];
                    for (int i = 0; i < bvRaw.Length; i++)
                        bvL[i] = charGo.transform.InverseTransformPoint(bToW.MultiplyPoint3x4(bvRaw[i]));
                    Vector3 nipLL = hasNipL ? charGo.transform.InverseTransformPoint(nipLW) : new Vector3(0.06f, 0.84f, 0.16f);
                    Vector3 nipRL = hasNipR ? charGo.transform.InverseTransformPoint(nipRW) : new Vector3(-0.06f, 0.84f, 0.16f);

                    var bTris = new List<(Vector3 a, Vector3 b, Vector3 c, Vector3 n, Vector3 cent)>(2048);
                    for (int s = 0; s < bodyBake.subMeshCount; s++)
                    {
                        int[] idx = bodyBake.GetTriangles(s);
                        for (int t = 0; t < idx.Length; t += 3)
                        {
                            int i0 = idx[t], i1 = idx[t + 1], i2 = idx[t + 2];
                            Vector3 a = bvL[i0], b = bvL[i1], c = bvL[i2];
                            Vector3 cent = (a + b + c) * (1f / 3f);
                            if (Mathf.Abs(cent.x) > 0.28f || cent.y < 0.35f || cent.y > 0.98f || cent.z < -0.05f) continue;
                            Vector3 n = Vector3.Cross(b - a, c - a);
                            float len = n.magnitude;
                            if (len <= 1e-8f) continue;
                            n /= len;
                            // Strictly exclude hidden ribcage behind breasts using triBrW < 0.05 && n.z > 0.25 rule!
                            float triBrW = 0f;
                            if (bodyBws != null && i0 < bodyBws.Length && i1 < bodyBws.Length && i2 < bodyBws.Length)
                            {
                                float Wv(BoneWeight bw) =>
                                    (breastBoneIdx.Contains(bw.boneIndex0) ? bw.weight0 : 0f) +
                                    (breastBoneIdx.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                                    (breastBoneIdx.Contains(bw.boneIndex2) ? bw.weight2 : 0f) +
                                    (breastBoneIdx.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                                triBrW = (Wv(bodyBws[i0]) + Wv(bodyBws[i1]) + Wv(bodyBws[i2])) * (1f / 3f);
                            }
                            if (triBrW < 0.05f && n.z > 0.25f) continue;
                            bTris.Add((a, b, c, n, cent));
                        }
                    }

                    void CheckKneelBOutfitPose(string label, int presetIdx, SkinnedMeshRenderer osm, string expectedBs, float minClothZ)
                    {
                        app.SelectOutfitPreset(presetIdx);
                        float bsW = GetBsW(osm, expectedBs);
                        osm.BakeMesh(clothBake, useScale: true);
                        Matrix4x4 cToW = Matrix4x4.TRS(osm.transform.position, osm.transform.rotation, Vector3.one);
                        Vector3[] cv = clothBake.vertices;
                        var cBws = osm.sharedMesh != null ? osm.sharedMesh.boneWeights : null;
                        var cBones = osm.bones;
                        var cBreastIdx = new HashSet<int>();
                        if (cBones != null)
                            for (int bi = 0; bi < cBones.Length; bi++)
                                if (cBones[bi] != null && cBones[bi].name.IndexOf("Breast", StringComparison.OrdinalIgnoreCase) >= 0)
                                    cBreastIdx.Add(bi);

                        float minNipLMm = 999f, minNipRMm = 999f, maxPenMm = 0f;
                        Vector3 worstCp = Vector3.zero, worstTriN = Vector3.zero;
                        for (int ci = 0; ci < cv.Length; ci++)
                        {
                            Vector3 cp = charGo.transform.InverseTransformPoint(cToW.MultiplyPoint3x4(cv[ci]));
                            float dL = Vector3.Distance(cp, nipLL) * 1000f;
                            float dR = Vector3.Distance(cp, nipRL) * 1000f;
                            if (dL < minNipLMm) minNipLMm = dL;
                            if (dR < minNipRMm) minNipRMm = dR;

                            if (cBws != null && ci < cBws.Length && cBreastIdx.Count > 0)
                            {
                                var bw = cBws[ci];
                                float wb = (cBreastIdx.Contains(bw.boneIndex0) ? bw.weight0 : 0f) +
                                           (cBreastIdx.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                                           (cBreastIdx.Contains(bw.boneIndex2) ? bw.weight2 : 0f) +
                                           (cBreastIdx.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                                if (wb < 0.25f) continue;
                            }
                            if (cp.z < minClothZ) continue;
                            float bestD2 = 0.045f * 0.045f;
                            float bestSd = 1f;
                            Vector3 bestN = Vector3.zero;
                            for (int ti = 0; ti < bTris.Count; ti++)
                            {
                                var tr = bTris[ti];
                                if ((cp - tr.cent).sqrMagnitude > 0.055f * 0.055f) continue;
                                Vector3 q = ClosestPtTri(cp, tr.a, tr.b, tr.c);
                                float d2 = (cp - q).sqrMagnitude;
                                if (d2 < bestD2)
                                {
                                    bestD2 = d2;
                                    bestSd = Vector3.Dot(cp - q, tr.n);
                                    bestN = tr.n;
                                }
                            }
                            if (bestD2 < 0.044f * 0.044f && bestSd < 0f)
                            {
                                float pen = -bestSd * 1000f;
                                if (pen > maxPenMm)
                                {
                                    maxPenMm = pen;
                                    worstCp = cp;
                                    worstTriN = bestN;
                                }
                            }
                        }
                        bool ok = bsW > 99f && minNipLMm >= 15.0f && minNipRMm >= 15.0f && maxPenMm <= 2.5f;
                        if (ok) kneelBPoseChecksPassed++;
                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "KNEELB_OUTFIT_POSE_DIAG[{0} {1}]: bs={2}({3:F0}) minNipL={4:F1}mm minNipR={5:F1}mm maxPen={6:F2}mm worstCp=({7:F3},{8:F3},{9:F3}) n=({10:F2},{11:F2},{12:F2}) nipL=({13:F3},{14:F3},{15:F3}) bScale=({16:F2},{17:F2},{18:F2}) ok={19}",
                            vNames[vi], label, expectedBs, bsW, minNipLMm, minNipRMm, maxPenMm,
                            worstCp.x, worstCp.y, worstCp.z, worstTriN.x, worstTriN.y, worstTriN.z,
                            nipLL.x, nipLL.y, nipLL.z,
                            ctrl.breastLeft.localScale.x, ctrl.breastLeft.localScale.y, ctrl.breastLeft.localScale.z, ok));
                    }

                    CheckKneelBOutfitPose("NutsBunny_Body", 2, nutsBodySmr, nbKbKeys[vi], 0.095f);
                    if (mhBikiniSmr != null)
                        CheckKneelBOutfitPose("MhWitch_Bikini", 3, mhBikiniSmr, mhKbKeys[vi], 0.03f);
                }

                int expectedOutfitChecks = 6 + (mhBikiniSmr != null ? 3 : 0) + (liliaTopSmr != null ? 3 : 0);
                bool allOk = hmapChecksPassed == 3 && outfitChecksPassed == expectedOutfitChecks && kneelBOk && kneelBPoseChecksPassed == kneelBPoseExpected;
                Debug.Log($"RESULT_JSON:{{\"ok\":{(allOk ? "true" : "false")},\"hmapChecksPassed\":{hmapChecksPassed},\"outfitChecksPassed\":{outfitChecksPassed},\"kneelBTopsLockOk\":{(kneelBOk ? "true" : "false")},\"kneelBPoseChecksPassed\":{kneelBPoseChecksPassed},\"kneelBPoseExpected\":{kneelBPoseExpected}}}");
                exitCode = allOk ? 0 : 1;
            }
            catch (Exception ex)
            {
                Debug.LogError("ALLFOURS_GUARD_DIAG_ERROR: " + ex);
                exitCode = 1;
            }
            finally
            {
                if (bodyBake != null) UnityEngine.Object.DestroyImmediate(bodyBake);
                if (clothBake != null) UnityEngine.Object.DestroyImmediate(clothBake);
                if (charGo != null) UnityEngine.Object.DestroyImmediate(charGo);
            }
            EditorApplication.Exit(exitCode);
        }

        /// <summary>
        /// Captures clean multi-panel preview sheets (-Graphics) for:
        ///   - Sheet 1 (3x2): AllFours (PostureMode=2, M0) side-3/4 closeup across Cow0/Cow100/PlusXL
        ///     Top row = Lunabelle (with HeightMap guard + GPZ_lilSSRT lockstep), Bottom row = Nuts Bunny.
        ///   - Sheet 2 (3x1): KneelB (Scene_Kneel_NSeries) showing Default / Lunabelle / Nuts Bunny
        ///     with tops forced OFF cleanly across all 3 outfits.
        /// </summary>
        public static void CaptureAllFoursOutfitsAndKneelBPreviewBatch()
        {
            int exitCode = 1;
            GameObject charGo = null;
            GameObject camGo = null;
            GameObject keyLightGo = null;
            GameObject fillLightGo = null;
            RenderTexture rt = null;
            Texture2D tileTex = null;
            Texture2D sheet1 = null;
            Texture2D sheet2 = null;
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string outSheet1 = GetArg(args, "-outputSheet1", "../work_unity/previews/allfours_outfits_3variants_v01.png");
                string outSheet2 = GetArg(args, "-outputSheet2", "../work_unity/previews/kneelb_forced_tops_off_v01.png");
                string fullOut1 = Path.GetFullPath(Path.Combine(Application.dataPath, "..", outSheet1));
                string fullOut2 = Path.GetFullPath(Path.Combine(Application.dataPath, "..", outSheet2));
                Directory.CreateDirectory(Path.GetDirectoryName(fullOut1) ?? ".");
                Directory.CreateDirectory(Path.GetDirectoryName(fullOut2) ?? ".");

                string playableScenePath = "Assets/Scenes/MilltinaPlayableScene.unity";
                string basePrefabPath = "Assets/GameCharacters/Milltina/Milltina_Base.prefab";
                string controllerPath = "Assets/GameCharacters/Common/Motions/CharacterMotionController.controller";
                var ac = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(controllerPath);
                var basePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(basePrefabPath);

                EditorSceneManager.OpenScene(playableScenePath, OpenSceneMode.Single);
                var menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
                var app = menuCtrl.CharacterAppearance ?? menuCtrl.GetComponent<CharacterAppearanceController>();
                menuCtrl.InitializeState();

                foreach (var root in menuCtrl.gameObject.scene.GetRootGameObjects())
                    if (root != null) root.SetActive(false);

                charGo = UnityEngine.Object.Instantiate(basePrefab);
                charGo.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                charGo.transform.localScale = Vector3.one;
                app.BindCharacter(charGo);

                var anim = charGo.GetComponentInChildren<Animator>(true);
                var ctrl = charGo.GetComponentInChildren<SoftBodyBreastController>(true);
                var rig = charGo.GetComponent<SelfHandBreastRigController>() ?? charGo.GetComponentInChildren<SelfHandBreastRigController>(true);
                var gpz = charGo.GetComponent<GPZOpenXRContactBridge>() ?? charGo.GetComponentInChildren<GPZOpenXRContactBridge>(true);
                var afCtrl = charGo.GetComponent<AllFoursUpperBodyPostureController>();
                var springBones = charGo.GetComponentsInChildren<VRMSpringBone>(true);
                for (int i = 0; i < springBones.Length; i++)
                {
                    springBones[i].m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual;
                    springBones[i].Setup(force: true);
                }
                foreach (var smr in charGo.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    if (smr == null) continue;
                    smr.quality = SkinQuality.Bone4;
                    smr.updateWhenOffscreen = true;
                    smr.forceMatrixRecalculationPerRender = true;
                }

                anim.runtimeAnimatorController = ac;
                anim.applyRootMotion = false;
                anim.enabled = true;
                afCtrl.CacheReferences();
                gpz.CacheReferences();
                ctrl.linkedAllFours = afCtrl;

                foreach (var c in UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                    if (c != null) c.enabled = false;
                foreach (var l in UnityEngine.Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                    if (l != null) l.enabled = false;

                RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
                RenderSettings.ambientSkyColor = new Color(0.64f, 0.62f, 0.60f, 1f);
                RenderSettings.ambientEquatorColor = new Color(0.48f, 0.46f, 0.46f, 1f);
                RenderSettings.ambientGroundColor = new Color(0.32f, 0.30f, 0.32f, 1f);

                keyLightGo = new GameObject("PreviewKeyLight");
                var keyL = keyLightGo.AddComponent<Light>();
                keyL.type = LightType.Directional;
                keyL.intensity = 1.25f;
                keyL.color = new Color(1.0f, 0.97f, 0.94f);
                keyLightGo.transform.rotation = Quaternion.Euler(32f, -145f, 0f);

                fillLightGo = new GameObject("PreviewFillLight");
                var fillL = fillLightGo.AddComponent<Light>();
                fillL.type = LightType.Directional;
                fillL.intensity = 0.65f;
                fillL.color = new Color(0.90f, 0.94f, 1.0f);
                fillLightGo.transform.rotation = Quaternion.Euler(12f, 50f, 0f);

                const int tileW = 600;
                const int tileH = 700;
                const int headerH = 40;
                rt = new RenderTexture(tileW, tileH, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
                tileTex = new Texture2D(tileW, tileH, TextureFormat.RGB24, false);
                camGo = new GameObject("AllFoursOutfitPreviewCam");
                var cam = camGo.AddComponent<Camera>();
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.22f, 0.23f, 0.27f, 1f);
                cam.fieldOfView = 30f;
                cam.nearClipPlane = 0.03f;
                cam.farClipPlane = 20f;
                cam.targetTexture = rt;

                sheet1 = new Texture2D(tileW * 3, (tileH + headerH) * 2, TextureFormat.RGB24, false);
                sheet2 = new Texture2D(tileW * 3, tileH + headerH, TextureFormat.RGB24, false);
                Color32 bgBar = new Color32(34, 37, 45, 255);
                var fill1 = new Color32[sheet1.width * sheet1.height];
                for (int i = 0; i < fill1.Length; i++) fill1[i] = bgBar;
                sheet1.SetPixels32(fill1);
                var fill2 = new Color32[sheet2.width * sheet2.height];
                for (int i = 0; i < fill2.Length; i++) fill2[i] = bgBar;
                sheet2.SetPixels32(fill2);

                float minTileLuma = 999f;
                void RenderTileInto(Texture2D dstSheet, int col, int rowFromTop, Vector3 camPos, Vector3 lookAt)
                {
                    camGo.transform.position = camPos;
                    camGo.transform.LookAt(lookAt, Vector3.up);
                    cam.Render();
                    RenderTexture.active = rt;
                    tileTex.ReadPixels(new Rect(0, 0, tileW, tileH), 0, 0);
                    tileTex.Apply(false, false);
                    RenderTexture.active = null;

                    Color32[] px = tileTex.GetPixels32();
                    double lSum = 0;
                    for (int i = 0; i < px.Length; i += 4)
                        lSum += 0.299 * px[i].r + 0.587 * px[i].g + 0.114 * px[i].b;
                    float luma = (float)(lSum / (px.Length / 4.0));
                    if (luma < minTileLuma) minTileLuma = luma;

                    int totalRows = dstSheet.height / (tileH + headerH);
                    int dstY = (totalRows - 1 - rowFromTop) * (tileH + headerH);
                    dstSheet.SetPixels32(col * tileW, dstY, tileW, tileH, px);
                }

                const float dt = 1f / 30f;
                // Sheet 1: AllFours M0 side-3/4 bust/partner closeup (Top row: Lunabelle, Bottom row: Nuts Bunny; Cols: Cow0/Cow100/PlusXL)
                for (int vi = 0; vi < 3; vi++)
                {
                    app.SelectBodyVariant(vi);
                    app.SelectOutfitPreset(1);
                    anim.Rebind();
                    anim.SetFloat("MotionSpeed", 1.0f);
                    anim.SetInteger("PostureMode", 2);
                    anim.SetInteger("MotionIndex", 0);
                    for (int w = 0; w < 30; w++)
                    {
                        anim.Update(dt);
                        afCtrl.StepAllFoursPosture();
                        if (rig != null) rig.StepHandFit(dt);
                        foreach (var sp in springBones) if (sp != null && sp.isActiveAndEnabled) sp.ManualUpdate(dt);
                        ctrl.StepSoftBody(dt);
                        gpz.ApplyGPZContactsToRenderer();
                    }
                    Vector3 bMid = 0.5f * (ctrl.breastLeft.position + ctrl.breastRight.position);
                    Vector3 lookPt = bMid + new Vector3(0f, -0.025f, -0.01f);
                    // Side-rear 3/4 window cleanly between forward-planted arms (+Z) and kneeling thighs (-Z) — zero bolero sleeve occlusion!
                    Vector3 camPos = lookPt + new Vector3(0.58f, 0.04f, -0.18f);

                    // Top row: Lunabelle (preset 1)
                    app.SelectOutfitPreset(1);
                    gpz.ApplyGPZContactsToRenderer();
                    RenderTileInto(sheet1, vi, 0, camPos, lookPt);

                    // Bottom row: Nuts Bunny (preset 2)
                    app.SelectOutfitPreset(2);
                    gpz.ApplyGPZContactsToRenderer();
                    RenderTileInto(sheet1, vi, 1, camPos, lookPt);
                }

                // Sheet 2: KneelB (Scene_Kneel_NSeries) showing Default / Lunabelle / Nuts Bunny on Cow100 with tops forced OFF!
                int kneelBIdx = -1;
                for (int si = 0; si < menuCtrl.Catalog.scenes.Length; si++)
                    if (menuCtrl.Catalog.scenes[si] != null && menuCtrl.Catalog.scenes[si].sceneId == "Scene_Kneel_NSeries")
                        kneelBIdx = si;
                afCtrl.ForceClearAllFoursStates();
                app.SelectBodyVariant(1); // Cow100
                menuCtrl.SelectScene(kneelBIdx, applyDefaultMotion: false);
                anim.Rebind();
                anim.SetFloat("MotionSpeed", 1.0f);
                anim.SetInteger("PostureMode", 0);
                anim.SetInteger("MotionIndex", 6);
                for (int w = 0; w < 20; w++)
                {
                    anim.Update(dt);
                    if (rig != null) rig.StepHandFit(dt);
                    foreach (var sp in springBones) if (sp != null && sp.isActiveAndEnabled) sp.ManualUpdate(dt);
                    ctrl.StepSoftBody(dt);
                    gpz.ApplyGPZContactsToRenderer();
                }
                Vector3 kbMid = 0.5f * (ctrl.breastLeft.position + ctrl.breastRight.position);
                Vector3 kbLook = kbMid + new Vector3(0f, 0.02f, 0f);
                Vector3 kbCam = kbLook + new Vector3(0.24f, 0.06f, 0.72f);
                for (int op = 0; op < 3; op++)
                {
                    app.SelectOutfitPreset(op);
                    gpz.ApplyGPZContactsToRenderer();
                    RenderTileInto(sheet2, op, 0, kbCam, kbLook);
                }

                sheet1.Apply(false, false);
                sheet2.Apply(false, false);
                File.WriteAllBytes(fullOut1, sheet1.EncodeToPNG());
                File.WriteAllBytes(fullOut2, sheet2.EncodeToPNG());
                long b1 = new FileInfo(fullOut1).Length;
                long b2 = new FileInfo(fullOut2).Length;
                Debug.Log($"ALLFOURS_KNEELB_PREVIEW_DIAG: sheet1={b1}B sheet2={b2}B minTileLuma={minTileLuma:F1} ok=True");
                Debug.Log($"RESULT_JSON:{{\"ok\":true,\"sheet1\":\"{fullOut1.Replace("\\", "\\\\")}\",\"sheet1Bytes\":{b1},\"sheet2\":\"{fullOut2.Replace("\\", "\\\\")}\",\"sheet2Bytes\":{b2},\"minTileLuma\":{minTileLuma.ToString("F1", CultureInfo.InvariantCulture)}}}");
                exitCode = 0;
            }
            catch (Exception ex)
            {
                Debug.LogError("ALLFOURS_KNEELB_PREVIEW_ERROR: " + ex);
                exitCode = 1;
            }
            finally
            {
                if (sheet1 != null) UnityEngine.Object.DestroyImmediate(sheet1);
                if (sheet2 != null) UnityEngine.Object.DestroyImmediate(sheet2);
                if (tileTex != null) UnityEngine.Object.DestroyImmediate(tileTex);
                if (rt != null) { if (RenderTexture.active == rt) RenderTexture.active = null; rt.Release(); UnityEngine.Object.DestroyImmediate(rt); }
                if (camGo != null) UnityEngine.Object.DestroyImmediate(camGo);
                if (keyLightGo != null) UnityEngine.Object.DestroyImmediate(keyLightGo);
                if (fillLightGo != null) UnityEngine.Object.DestroyImmediate(fillLightGo);
                if (charGo != null) UnityEngine.Object.DestroyImmediate(charGo);
            }
            EditorApplication.Exit(exitCode);
        }

        /// <summary>
        /// Captures 2 verified 3x2 contact sheets (Cow0 / Cow100 / PlusXL x [MH_Witch Shift, Nuts Bunny Mekuri])
        /// in Kneel B (Scene_Kneel_NSeries, 02-0) from Front-3/4 and Side-3/4 angles for Discord visual approval.
        /// Requires -Graphics (GPU).
        /// </summary>
        public static void CaptureKneelBShiftMekuriPreviewBatch()
        {
            int exitCode = 1;
            GameObject charGo = null;
            GameObject camGo = null;
            GameObject keyLightGo = null;
            GameObject fillLightGo = null;
            RenderTexture rt = null;
            Texture2D tileTex = null;
            Texture2D sheetFront = null;
            Texture2D sheetSide = null;
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string outFront = GetArg(args, "-outputFront", "../work_unity/previews/kneelb_shift_mekuri_front_v01.png");
                string outSide = GetArg(args, "-outputSide", "../work_unity/previews/kneelb_shift_mekuri_side_v01.png");
                string fullFront = Path.GetFullPath(Path.Combine(Application.dataPath, "..", outFront));
                string fullSide = Path.GetFullPath(Path.Combine(Application.dataPath, "..", outSide));
                Directory.CreateDirectory(Path.GetDirectoryName(fullFront) ?? ".");
                Directory.CreateDirectory(Path.GetDirectoryName(fullSide) ?? ".");

                string playableScenePath = "Assets/Scenes/MilltinaPlayableScene.unity";
                string basePrefabPath = "Assets/GameCharacters/Milltina/Milltina_Base.prefab";
                string controllerPath = "Assets/GameCharacters/Common/Motions/CharacterMotionController.controller";
                var ac = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(controllerPath);
                var basePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(basePrefabPath);

                EditorSceneManager.OpenScene(playableScenePath, OpenSceneMode.Single);
                var menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
                var app = menuCtrl.CharacterAppearance ?? menuCtrl.GetComponent<CharacterAppearanceController>();
                menuCtrl.InitializeState();

                foreach (var root in menuCtrl.gameObject.scene.GetRootGameObjects())
                    if (root != null) root.SetActive(false);

                charGo = UnityEngine.Object.Instantiate(basePrefab);
                charGo.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                charGo.transform.localScale = Vector3.one;
                app.BindCharacter(charGo);

                var anim = charGo.GetComponentInChildren<Animator>(true);
                var ctrl = charGo.GetComponentInChildren<SoftBodyBreastController>(true);
                var rig = charGo.GetComponent<SelfHandBreastRigController>() ?? charGo.GetComponentInChildren<SelfHandBreastRigController>(true);
                var gpz = charGo.GetComponent<GPZOpenXRContactBridge>() ?? charGo.GetComponentInChildren<GPZOpenXRContactBridge>(true);
                var afCtrl = charGo.GetComponent<AllFoursUpperBodyPostureController>();
                var springBones = charGo.GetComponentsInChildren<VRMSpringBone>(true);
                for (int i = 0; i < springBones.Length; i++)
                {
                    springBones[i].m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual;
                    springBones[i].Setup(force: true);
                }
                foreach (var smr in charGo.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    if (smr == null) continue;
                    smr.quality = SkinQuality.Bone4;
                    smr.updateWhenOffscreen = true;
                    smr.forceMatrixRecalculationPerRender = true;
                }

                anim.runtimeAnimatorController = ac;
                anim.applyRootMotion = false;
                anim.enabled = true;
                if (afCtrl != null) afCtrl.ForceClearAllFoursStates();
                gpz.CacheReferences();

                foreach (var c in UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                    if (c != null) c.enabled = false;
                foreach (var l in UnityEngine.Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                    if (l != null) l.enabled = false;

                RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
                RenderSettings.ambientSkyColor = new Color(0.68f, 0.66f, 0.64f, 1f);
                RenderSettings.ambientEquatorColor = new Color(0.52f, 0.50f, 0.50f, 1f);
                RenderSettings.ambientGroundColor = new Color(0.36f, 0.34f, 0.36f, 1f);

                keyLightGo = new GameObject("PreviewKeyLight");
                var keyL = keyLightGo.AddComponent<Light>();
                keyL.type = LightType.Directional;
                keyL.intensity = 1.20f;
                keyL.color = new Color(1.0f, 0.97f, 0.94f);
                keyLightGo.transform.rotation = Quaternion.Euler(28f, -152f, 0f);

                fillLightGo = new GameObject("PreviewFillLight");
                var fillL = fillLightGo.AddComponent<Light>();
                fillL.type = LightType.Directional;
                fillL.intensity = 0.65f;
                fillL.color = new Color(0.92f, 0.96f, 1.0f);
                fillLightGo.transform.rotation = Quaternion.Euler(18f, 138f, 0f);

                const int tw = 480, th = 480;
                camGo = new GameObject("KneelBPreviewCam");
                var cam = camGo.AddComponent<Camera>();
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.14f, 0.15f, 0.18f, 1f);
                cam.fieldOfView = 27f;
                cam.nearClipPlane = 0.03f;
                cam.farClipPlane = 20f;
                cam.allowMSAA = false;
                cam.allowHDR = false;

                rt = new RenderTexture(tw, th, 24, RenderTextureFormat.ARGB32);
                rt.antiAliasing = 1;
                rt.Create();
                cam.targetTexture = rt;
                tileTex = new Texture2D(tw, th, TextureFormat.RGB24, false);
                sheetFront = new Texture2D(tw * 3, th * 2, TextureFormat.RGB24, false);
                sheetSide = new Texture2D(tw * 3, th * 2, TextureFormat.RGB24, false);

                float minTileLuma = 999f;
                void RenderTileInto(Texture2D dst, int col, int rowFromTop, Vector3 camPos, Vector3 lookAt)
                {
                    camGo.transform.position = camPos;
                    camGo.transform.LookAt(lookAt, Vector3.up);
                    cam.Render();
                    RenderTexture.active = rt;
                    tileTex.ReadPixels(new Rect(0, 0, tw, th), 0, 0);
                    tileTex.Apply(false, false);
                    RenderTexture.active = null;
                    Color32[] px = tileTex.GetPixels32();
                    double lum = 0.0;
                    for (int i = 0; i < px.Length; i += 16)
                        lum += 0.299 * px[i].r + 0.587 * px[i].g + 0.114 * px[i].b;
                    float avgLum = (float)(lum / (px.Length / 16));
                    if (avgLum < minTileLuma) minTileLuma = avgLum;
                    int dstY = (dst.height - th) - rowFromTop * th;
                    dst.SetPixels32(col * tw, dstY, tw, th, px);
                }

                int kneelBIdx = -1;
                for (int si = 0; si < menuCtrl.Catalog.scenes.Length; si++)
                    if (menuCtrl.Catalog.scenes[si] != null && menuCtrl.Catalog.scenes[si].sceneId == "Scene_Kneel_NSeries")
                        kneelBIdx = si;
                if (kneelBIdx < 0) throw new InvalidOperationException("Missing Scene_Kneel_NSeries.");

                // Render in clean symmetric neutral upright pose (Animator disabled -> ZERO asymmetric 02-0 breast grab shift!)
                // while Scene_Kneel_NSeries appearance mode is active, AND numerically prove Milltina_body breast verts
                // move 0.000mm between Naked (Preset 0) vs MH_Witch (Preset 3) vs Nuts Bunny (Preset 2)!
                anim.enabled = false;
                menuCtrl.SelectScene(kneelBIdx, applyDefaultMotion: false);

                SkinnedMeshRenderer previewBodySmr = null;
                foreach (var s in charGo.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    if (s != null && s.gameObject.name == "Milltina_body") { previewBodySmr = s; break; }
                Mesh tmpB0 = new Mesh(), tmpBMh = new Mesh(), tmpBNb = new Mesh();
                float maxBodyBreastDiffMhMm = 0f, maxBodyBreastDiffNbMm = 0f;

                try
                {
                    for (int vi = 0; vi < 3; vi++)
                    {
                        app.SelectBodyVariant(vi, allowBlackout: false);
                        ctrl.ClearExternalBreastHolds();

                        // Measure Milltina_body chest/breast verts across Preset 0 (naked) vs Preset 3 (MH_Witch) vs Preset 2 (Nuts Bunny)
                        app.SelectOutfitPreset(0);
                        if (previewBodySmr != null) previewBodySmr.BakeMesh(tmpB0, true);

                        Vector3 bMid = 0.5f * (ctrl.breastLeft.position + ctrl.breastRight.position);
                        Vector3 lookPt = bMid + new Vector3(0f, -0.015f, 0.05f);
                        Vector3 camFront = lookPt + new Vector3(0.06f, 0.02f, 0.58f);
                        Vector3 camSide = lookPt + new Vector3(0.44f, 0.02f, 0.40f);

                        // Top row (row 0): MH_Witch (Preset 3, outward shift — tops ONLY, body 0.000mm unchanged!)
                        app.SelectOutfitPreset(3);
                        if (previewBodySmr != null)
                        {
                            previewBodySmr.BakeMesh(tmpBMh, true);
                            var v0 = tmpB0.vertices;
                            var vm = tmpBMh.vertices;
                            for (int k = 0; k < v0.Length && k < vm.Length; k++)
                                if (v0[k].y >= 0.68f && v0[k].y <= 0.96f)
                                {
                                    float dmm = Vector3.Distance(v0[k], vm[k]) * 1000f;
                                    if (dmm > maxBodyBreastDiffMhMm) maxBodyBreastDiffMhMm = dmm;
                                }
                        }
                        gpz.ApplyGPZContactsToRenderer();
                        RenderTileInto(sheetFront, vi, 0, camFront, lookPt);
                        RenderTileInto(sheetSide, vi, 0, camSide, lookPt);

                        // Bottom row (row 1): Nuts Bunny (Preset 2, deep downward mekuri)
                        app.SelectOutfitPreset(2);
                        if (previewBodySmr != null)
                        {
                            previewBodySmr.BakeMesh(tmpBNb, true);
                            var v0 = tmpB0.vertices;
                            var vn = tmpBNb.vertices;
                            for (int k = 0; k < v0.Length && k < vn.Length; k++)
                                if (v0[k].y >= 0.68f && v0[k].y <= 0.96f)
                                {
                                    float dmm = Vector3.Distance(v0[k], vn[k]) * 1000f;
                                    if (dmm > maxBodyBreastDiffNbMm) maxBodyBreastDiffNbMm = dmm;
                                }
                        }
                        gpz.ApplyGPZContactsToRenderer();
                        RenderTileInto(sheetFront, vi, 1, camFront, lookPt);
                        RenderTileInto(sheetSide, vi, 1, camSide, lookPt);
                    }
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(tmpB0);
                    UnityEngine.Object.DestroyImmediate(tmpBMh);
                    UnityEngine.Object.DestroyImmediate(tmpBNb);
                }

                sheetFront.Apply(false, false);
                sheetSide.Apply(false, false);
                File.WriteAllBytes(fullFront, sheetFront.EncodeToPNG());
                File.WriteAllBytes(fullSide, sheetSide.EncodeToPNG());
                long b1 = new FileInfo(fullFront).Length;
                long b2 = new FileInfo(fullSide).Length;
                bool bodyUnchangedOk = maxBodyBreastDiffMhMm < 0.01f && maxBodyBreastDiffNbMm < 0.01f;
                Debug.Log($"KNEELB_SHIFT_MEKURI_PREVIEW_DIAG: front={b1}B side={b2}B minTileLuma={minTileLuma:F1} bodyBustDiffMh={maxBodyBreastDiffMhMm:F3}mm bodyBustDiffNb={maxBodyBreastDiffNbMm:F3}mm bodyUnchangedOk={bodyUnchangedOk} ok={(minTileLuma > 25f && bodyUnchangedOk)}");
                Debug.Log($"RESULT_JSON:{{\"ok\":{(minTileLuma > 25f && bodyUnchangedOk ? "true" : "false")},\"front\":\"{fullFront.Replace("\\", "\\\\")}\",\"frontBytes\":{b1},\"side\":\"{fullSide.Replace("\\", "\\\\")}\",\"sideBytes\":{b2},\"minTileLuma\":{minTileLuma.ToString("F1", CultureInfo.InvariantCulture)},\"bodyBustDiffMhMm\":{maxBodyBreastDiffMhMm.ToString("F3", CultureInfo.InvariantCulture)},\"bodyBustDiffNbMm\":{maxBodyBreastDiffNbMm.ToString("F3", CultureInfo.InvariantCulture)}}}");
                exitCode = (minTileLuma > 25f && bodyUnchangedOk) ? 0 : 1;
            }
            catch (Exception ex)
            {
                Debug.LogError("KNEELB_SHIFT_MEKURI_PREVIEW_ERROR: " + ex);
                exitCode = 1;
            }
            finally
            {
                if (sheetFront != null) UnityEngine.Object.DestroyImmediate(sheetFront);
                if (sheetSide != null) UnityEngine.Object.DestroyImmediate(sheetSide);
                if (tileTex != null) UnityEngine.Object.DestroyImmediate(tileTex);
                if (rt != null) { if (RenderTexture.active == rt) RenderTexture.active = null; rt.Release(); UnityEngine.Object.DestroyImmediate(rt); }
                if (camGo != null) UnityEngine.Object.DestroyImmediate(camGo);
                if (keyLightGo != null) UnityEngine.Object.DestroyImmediate(keyLightGo);
                if (fillLightGo != null) UnityEngine.Object.DestroyImmediate(fillLightGo);
                if (charGo != null) UnityEngine.Object.DestroyImmediate(charGo);
            }
            EditorApplication.Exit(exitCode);
        }
    }
}
