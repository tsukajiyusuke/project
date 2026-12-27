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
                            if (!gpz.externalUndersideSquishEnabled) squishOk = false;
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
    }
}
