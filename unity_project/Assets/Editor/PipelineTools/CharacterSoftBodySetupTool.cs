using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using VRM;
using VRGame.SoftBody;

namespace VRGame.Editor.PipelineTools
{
    /// <summary>
    /// Reusable, parameterized Unity Editor tool for setting up Humanoid characters with:
    ///   - Shared body/limb VRMSpringBoneColliderGroups (reusable across breast, hair, skirt, and clothing)
    ///   - UniVRM 0.x VRMSpringBone + SoftBodyBreastController (tayuntayun_soft base, No_bra body shapes)
    ///   - Kinematic body surface colliders for non-penetrating VR PhysicsHandFollower push-back
    ///   - Base Prefab + Body Shape Prefab Variants + Interactive Test Scene
    /// </summary>
    public static class CharacterSoftBodySetupTool
    {
        private const string DefaultMilltinaFbxPath = "Assets/GameCharacters/Milltina/Milltina_kisekae.fbx";
        private const string DefaultMilltinaOutputDir = "Assets/GameCharacters/Milltina";
        private const string DefaultMilltinaMaterialsDir = "Assets/GameCharacters/Milltina/Materials";
        private const string DefaultPresetPath = "Assets/GameCharacters/Common/SoftBody/SoftBodyPreset_TayunTayunSoft.asset";
        private const string DefaultTestScenePath = "Assets/Scenes/MilltinaSoftBodyTest.unity";

        [MenuItem("Tools/PipelineTools/Setup Milltina SoftBody & Test Scene")]
        public static void RunMilltinaSetupMenu()
        {
            RunMilltinaSetupInternal();
        }

        /// <summary>
        /// Batchmode entry point:
        /// Unity.exe -batchmode -quit -nographics -projectPath ... -executeMethod VRGame.Editor.PipelineTools.CharacterSoftBodySetupTool.RunMilltinaSetupBatch
        /// </summary>
        public static void RunMilltinaSetupBatch()
        {
            try
            {
                RunMilltinaSetupInternal();
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError($"PIPELINE_ERROR: {ex}");
                EditorApplication.Exit(1);
            }
        }

        /// <summary>
        /// Read-only diagnostic entry point to verify component wiring, collider overlaps,
        /// material/texture state, and actual bone motion magnitudes across the test demo.
        /// </summary>
        public static void DiagnoseMilltinaSetupBatch()
        {
            try
            {
                Scene scene = EditorSceneManager.OpenScene(DefaultTestScenePath, OpenSceneMode.Single);
                var harness = UnityEngine.Object.FindFirstObjectByType<SoftBodyTestHarness>();
                var diagLines = new List<string>();

                diagLines.Add($"SceneValid={scene.IsValid()} HarnessFound={harness != null}");
                if (harness != null)
                {
                    harness.PrepareDeterministicDemo();
                    diagLines.Add($"VariantCount={(harness.variantInstances != null ? harness.variantInstances.Length : 0)}");
                    for (int i = 0; i < (harness.variantInstances?.Length ?? 0); i++)
                    {
                        var v = harness.variantInstances[i];
                        var ctrl = v != null ? v.GetComponent<SoftBodyBreastController>() : null;
                        var sbs = v != null ? v.GetComponentsInChildren<VRMSpringBone>(true) : Array.Empty<VRMSpringBone>();
                        var sb = ctrl != null ? ctrl.breastSpringBone : (sbs.Length > 0 ? sbs[0] : null);
                        var cgs = v != null ? v.GetComponentsInChildren<VRMSpringBoneColliderGroup>(true) : Array.Empty<VRMSpringBoneColliderGroup>();
                        var rbs = v != null ? v.GetComponentsInChildren<Rigidbody>(true) : Array.Empty<Rigidbody>();
                        var smrs = v != null ? v.GetComponentsInChildren<SkinnedMeshRenderer>(true) : Array.Empty<SkinnedMeshRenderer>();

                        int matCount = 0;
                        int texAssignedCount = 0;
                        foreach (var smr in smrs)
                        {
                            foreach (var m in smr.sharedMaterials)
                            {
                                if (m == null) continue;
                                matCount++;
                                if ((m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap") != null) ||
                                    (m.HasProperty("_MainTex") && m.GetTexture("_MainTex") != null))
                                {
                                    texAssignedCount++;
                                }
                            }
                        }

                        int totalSpringRoots = 0;
                        foreach (var item in sbs) totalSpringRoots += item.RootBones?.Count ?? 0;

                        bool refsOk = ctrl != null
                            && ctrl.preset != null
                            && ctrl.chestBone != null
                            && ctrl.breastLeft != null
                            && ctrl.breastRight != null
                            && ctrl.breastTipLeft != null
                            && ctrl.breastTipRight != null
                            && ctrl.springProxyLeft != null
                            && ctrl.springProxyRight != null
                            && ctrl.breastSpringBone != null
                            && ctrl.surfaceColliderLeft != null
                            && ctrl.surfaceColliderRight != null;

                        diagLines.Add($"Variant[{i}]={v?.name} Active={v?.activeSelf} CtrlRefsOK={refsOk} SpringBones={sbs.Length} TotalSpringRoots={totalSpringRoots} Center={(sb?.m_center != null ? sb.m_center.name : "null")} ColliderGroups={cgs.Length} KinematicRBs={rbs.Length} Mats={matCount} MatsWithTex={texAssignedCount}");
                    }

                    // Inspect active variant [0] bone axes and step demo to measure actual motion!
                    var activeGo = harness.variantInstances[0];
                    var activeCtrl = activeGo.GetComponent<SoftBodyBreastController>();
                    var activeSb = activeCtrl.breastSpringBone;
                    var proxyL = activeCtrl.springProxyLeft;
                    var breastL = activeCtrl.breastLeft;
                    var chest = activeCtrl.chestBone;

                    diagLines.Add($"Axes: Chest.fwd={chest.forward:F3} Chest.up={chest.up:F3} | BreastL.pos={breastL.position:F3} BreastL.fwd={breastL.forward:F3} BreastL.up={breastL.up:F3} BreastL.localRot={breastL.localRotation.eulerAngles:F1}");
                    diagLines.Add($"ProxyL: pos={proxyL.position:F3} tipPos={proxyL.GetChild(0).position:F3} proxy.fwd={proxyL.forward:F3} hitRadius={activeSb.m_hitRadius:F3}");

                    // Check overlap between Chest collider and ProxyL tip at rest!
                    var chestCg = chest.GetComponent<VRMSpringBoneColliderGroup>();
                    if (chestCg != null)
                    {
                        Vector3 tipWorld = proxyL.GetChild(0).position;
                        for (int ci = 0; ci < chestCg.Colliders.Length; ci++)
                        {
                            Vector3 cWorld = chest.TransformPoint(chestCg.Colliders[ci].Offset);
                            float dist = Vector3.Distance(tipWorld, cWorld);
                            float sumR = chestCg.Colliders[ci].Radius + activeSb.m_hitRadius;
                            diagLines.Add($"ChestCollider[{ci}]: world={cWorld:F3} r={chestCg.Colliders[ci].Radius:F3} distToTipL={dist:F3} sumR={sumR:F3} OVERLAP={dist < sumR}");
                        }
                    }

                    // Step 300 frames deterministically and record max proxy, breast, tip, hair, tail, and camera viewport bounds!
                    SoftBodyContactSource.ClearAllRegistered();
                    foreach (var s in UnityEngine.Object.FindObjectsByType<SoftBodyContactSource>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                        s.EnsureRegistered();
                    var handFollowers = UnityEngine.Object.FindObjectsByType<PhysicsHandFollower>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
                    var allSbs = activeGo.GetComponentsInChildren<VRMSpringBone>(false);
                    var cam = Camera.main ?? UnityEngine.Object.FindFirstObjectByType<Camera>();

                    Transform breastTipL = activeCtrl.breastTipLeft;
                    Transform twinTailL = FindTransformByName(activeGo.transform, "twin tail1_L.001");
                    Transform cowTail = FindTransformByName(activeGo.transform, "tail.001");
                    Transform headBone = FindTransformByName(activeGo.transform, "Head");

                    Quaternion restProxyRotL = proxyL.localRotation;
                    Quaternion restBreastRotL = breastL.localRotation;
                    Vector3 restBreastPosL = breastL.localPosition;
                    Quaternion restTipRotL = breastTipL != null ? breastTipL.localRotation : Quaternion.identity;
                    Quaternion restTwinTailRot = twinTailL != null ? twinTailL.localRotation : Quaternion.identity;
                    Quaternion restCowTailRot = cowTail != null ? cowTail.localRotation : Quaternion.identity;

                    foreach (var sbi in allSbs)
                    {
                        sbi.m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual;
                        sbi.Setup(force: true);
                    }
                    SimulationMode prevSim = Physics.simulationMode;
                    Physics.simulationMode = SimulationMode.Script;

                    float minProxyBounce = 999f, maxProxyBounce = 0f, minBreastBounce = 999f, maxBreastBounce = 0f, maxTipBounce = 0f, maxBreastPosBounce = 0f;
                    float minProxyGrav = 999f, maxProxyGrav = 0f, minBreastGrav = 999f, maxBreastGrav = 0f, maxTipGrav = 0f, maxBreastPosGrav = 0f;
                    float minProxyContact = 999f, maxProxyContact = 0f, minBreastContact = 999f, maxBreastContact = 0f, maxTipContact = 0f, maxBreastPosContact = 0f;
                    float maxTwinTailDeg = 0f, maxCowTailDeg = 0f, maxHandLagCm = 0f;
                    float minVpX = 999f, maxVpX = -999f, minVpY = 999f, maxVpY = -999f;
                    float minHeadVpY = 999f, maxHeadVpY = -999f;
                    int outOfFrameCount = 0;
                    float dt = 1f / 30f;

                    // Locate Milltina_body SMR and find the actual front-most Left breast tip vertex + mid/root verts!
                    SkinnedMeshRenderer bodySmr = null;
                    foreach (var s in activeGo.GetComponentsInChildren<SkinnedMeshRenderer>(false))
                    {
                        if (s.name == "Milltina_body") { bodySmr = s; break; }
                    }
                    int tipVertIdx = -1;
                    int midVertIdx = -1;
                    Mesh tmpBake = new Mesh();
                    if (bodySmr != null)
                    {
                        bodySmr.BakeMesh(tmpBake);
                        var verts0 = tmpBake.vertices;
                        float bestZ = -999f;
                        for (int vi = 0; vi < verts0.Length; vi++)
                        {
                            Vector3 wp = bodySmr.transform.TransformPoint(verts0[vi]);
                            // Left breast in Unity world: x < -0.02, y in [0.78, 0.90]
                            if (wp.x < -0.02f && wp.x > -0.16f && wp.y > 0.78f && wp.y < 0.90f && wp.z > bestZ)
                            {
                                bestZ = wp.z;
                                tipVertIdx = vi;
                            }
                        }
                        // Also find a vertex halfway back on the underside/upper slope of Left breast
                        float bestMidDist = 999f;
                        Vector3 wantMid = new Vector3(-0.06f, 0.87f, 0.08f);
                        for (int vi = 0; vi < verts0.Length; vi++)
                        {
                            Vector3 wp = bodySmr.transform.TransformPoint(verts0[vi]);
                            float d = Vector3.Distance(wp, wantMid);
                            if (d < bestMidDist) { bestMidDist = d; midVertIdx = vi; }
                        }
                        if (tipVertIdx >= 0)
                        {
                            Vector3 wTip0 = bodySmr.transform.TransformPoint(verts0[tipVertIdx]);
                            Vector3 cTip0 = chest.InverseTransformPoint(wTip0);
                            diagLines.Add($"TipVert[{tipVertIdx}] rest: world={wTip0:F4} chestLocal={cTip0:F4} | BreastL.tipBone world={breastTipL.position:F4} chestLocal={chest.InverseTransformPoint(breastTipL.position):F4}");
                        }
                    }

                    Vector3 restTipWorld = Vector3.zero, restTipChest = Vector3.zero;
                    Vector3 restMidChest = Vector3.zero;
                    int[] sampleFrames = { 0, 4, 8, 12, 16, 20, 24, 28, 120, 180, 235, 275 };

                    // Build breast-region edge list (upper slope + body) to detect ANY fast-motion folding/creasing/stretch!
                    var breastEdges = new List<(int a, int b, float restLen, float restY, float restZ, bool isUpper)>();
                    if (bodySmr != null)
                    {
                        bodySmr.BakeMesh(tmpBake);
                        var rv = tmpBake.vertices;
                        var tris = bodySmr.sharedMesh.triangles;
                        var seen = new HashSet<long>();
                        for (int ti = 0; ti < tris.Length; ti += 3)
                        {
                            int[] tri = { tris[ti], tris[ti + 1], tris[ti + 2] };
                            for (int ei = 0; ei < 3; ei++)
                            {
                                int a = tri[ei], b = tri[(ei + 1) % 3];
                                if (a > b) { int tmp = a; a = b; b = tmp; }
                                long key = ((long)a << 32) | (uint)b;
                                if (!seen.Add(key)) continue;
                                Vector3 wa = bodySmr.transform.TransformPoint(rv[a]);
                                Vector3 wb = bodySmr.transform.TransformPoint(rv[b]);
                                Vector3 mid = (wa + wb) * 0.5f;
                                // Left & Right breast + upper collarbone slope region
                                if (Mathf.Abs(mid.x) < 0.16f && mid.y > 0.77f && mid.y < 0.96f && mid.z > 0.01f)
                                {
                                    float rl = Vector3.Distance(wa, wb);
                                    if (rl > 1e-4f)
                                    {
                                        breastEdges.Add((a, b, rl, mid.y, mid.z, mid.y >= 0.86f));
                                    }
                                }
                            }
                        }
                    }

                    var frameStrains = new List<(int f, float t, float maxStretch, float minComp, int wa, int wb, float worstY, float worstZ, bool upper, float bAngL, float bAngR, Vector3 rootCmL, Vector3 rootCmR)>();
                    var breastR = activeCtrl.breastRight;
                    Quaternion restBreastRotR = breastR.localRotation;
                    Vector3 restBreastPosR = breastR.localPosition;

                    for (int f = 0; f < 300; f++)
                    {
                        float t = f * dt;
                        harness.StepDeterministicDemo(t, dt);
                        for (int sub = 0; sub < 2; sub++)
                        {
                            foreach (var hf in handFollowers) hf.StepTracking(dt * 0.5f);
                            Physics.Simulate(dt * 0.5f);
                        }
                        foreach (var sbi in allSbs) sbi.ManualUpdate(dt);
                        activeCtrl.StepSoftBody(dt);

                        if (bodySmr != null && breastEdges.Count > 0)
                        {
                            bodySmr.BakeMesh(tmpBake);
                            var vv = tmpBake.vertices;
                            float maxSt = 1f, minCp = 1f, wY = 0f, wZ = 0f;
                            int wA = -1, wB = -1;
                            bool wUp = false;
                            float worstDev = 0f;
                            for (int ei = 0; ei < breastEdges.Count; ei++)
                            {
                                var e = breastEdges[ei];
                                Vector3 wa = bodySmr.transform.TransformPoint(vv[e.a]);
                                Vector3 wb = bodySmr.transform.TransformPoint(vv[e.b]);
                                float ratio = Vector3.Distance(wa, wb) / e.restLen;
                                if (ratio > maxSt) maxSt = ratio;
                                if (ratio < minCp) minCp = ratio;
                                float dev = Mathf.Max(ratio - 1f, (1f / Mathf.Max(0.05f, ratio)) - 1f);
                                if (dev > worstDev) { worstDev = dev; wY = e.restY; wZ = e.restZ; wUp = e.isUpper; wA = e.a; wB = e.b; }
                            }
                            frameStrains.Add((f, t, maxSt, minCp, wA, wB, wY, wZ, wUp,
                                Quaternion.Angle(restBreastRotL, breastL.localRotation),
                                Quaternion.Angle(restBreastRotR, breastR.localRotation),
                                (breastL.localPosition - restBreastPosL) * 100f,
                                (breastR.localPosition - restBreastPosR) * 100f));
                        }

                        if (bodySmr != null && tipVertIdx >= 0 && Array.IndexOf(sampleFrames, f) >= 0)
                        {
                            bodySmr.BakeMesh(tmpBake);
                            var vv = tmpBake.vertices;
                            Vector3 wTip = bodySmr.transform.TransformPoint(vv[tipVertIdx]);
                            Vector3 cTip = chest.InverseTransformPoint(wTip);
                            Vector3 cMid = midVertIdx >= 0 ? chest.InverseTransformPoint(bodySmr.transform.TransformPoint(vv[midVertIdx])) : Vector3.zero;
                            if (f == 0) { restTipWorld = wTip; restTipChest = cTip; restMidChest = cMid; }
                            Vector3 dWorld = (wTip - restTipWorld) * 100f;
                            Vector3 dChest = (cTip - restTipChest) * 100f;
                            Vector3 dMidChest = (cMid - restMidChest) * 100f;
                            Vector3 dRootChest = (breastL.localPosition - restBreastPosL) * 100f;
                            float bAngSample = Quaternion.Angle(restBreastRotL, breastL.localRotation);
                            diagLines.Add($"Frame[{f:D3} t={t:F2}s]: chestY={chest.position.y:F3} | breastAng={bAngSample:F1}deg | rootChest_cm=({dRootChest.x:+0.0;-0.0},{dRootChest.y:+0.0;-0.0},{dRootChest.z:+0.0;-0.0}) | midChest_cm=({dMidChest.x:+0.0;-0.0},{dMidChest.y:+0.0;-0.0},{dMidChest.z:+0.0;-0.0}) | tipChest_cm=({dChest.x:+0.0;-0.0},{dChest.y:+0.0;-0.0},{dChest.z:+0.0;-0.0}) | tipWorld_cm=({dWorld.x:+0.0;-0.0},{dWorld.y:+0.0;-0.0},{dWorld.z:+0.0;-0.0})");
                        }

                        float pAng = Quaternion.Angle(restProxyRotL, proxyL.localRotation);
                        float bAng = Quaternion.Angle(restBreastRotL, breastL.localRotation);
                        float bPos = Vector3.Distance(restBreastPosL, breastL.localPosition);
                        float tAng = breastTipL != null ? Quaternion.Angle(restTipRotL, breastTipL.localRotation) : 0f;
                        if (twinTailL != null) maxTwinTailDeg = Mathf.Max(maxTwinTailDeg, Quaternion.Angle(restTwinTailRot, twinTailL.localRotation));
                        if (cowTail != null) maxCowTailDeg = Mathf.Max(maxCowTailDeg, Quaternion.Angle(restCowTailRot, cowTail.localRotation));
                        foreach (var hf in handFollowers) maxHandLagCm = Mathf.Max(maxHandLagCm, hf.CurrentLagDistance * 100f);

                        if (cam != null)
                        {
                            Vector3 vpChest = cam.WorldToViewportPoint(chest.position);
                            minVpX = Mathf.Min(minVpX, vpChest.x);
                            maxVpX = Mathf.Max(maxVpX, vpChest.x);
                            minVpY = Mathf.Min(minVpY, vpChest.y);
                            maxVpY = Mathf.Max(maxVpY, vpChest.y);
                            if (vpChest.z <= 0f || vpChest.x < 0.10f || vpChest.x > 0.90f || vpChest.y < 0.10f || vpChest.y > 0.90f)
                            {
                                outOfFrameCount++;
                            }
                            if (headBone != null)
                            {
                                Vector3 vpHead = cam.WorldToViewportPoint(headBone.position);
                                minHeadVpY = Mathf.Min(minHeadVpY, vpHead.y);
                                maxHeadVpY = Mathf.Max(maxHeadVpY, vpHead.y);
                            }
                        }

                        if (t < 3.0f)
                        {
                            minProxyBounce = Mathf.Min(minProxyBounce, pAng);
                            maxProxyBounce = Mathf.Max(maxProxyBounce, pAng);
                            minBreastBounce = Mathf.Min(minBreastBounce, bAng);
                            maxBreastBounce = Mathf.Max(maxBreastBounce, bAng);
                            maxTipBounce = Mathf.Max(maxTipBounce, tAng);
                            maxBreastPosBounce = Mathf.Max(maxBreastPosBounce, bPos);
                        }
                        else if (t < 7.0f)
                        {
                            minProxyGrav = Mathf.Min(minProxyGrav, pAng);
                            maxProxyGrav = Mathf.Max(maxProxyGrav, pAng);
                            minBreastGrav = Mathf.Min(minBreastGrav, bAng);
                            maxBreastGrav = Mathf.Max(maxBreastGrav, bAng);
                            maxTipGrav = Mathf.Max(maxTipGrav, tAng);
                            maxBreastPosGrav = Mathf.Max(maxBreastPosGrav, bPos);
                        }
                        else
                        {
                            minProxyContact = Mathf.Min(minProxyContact, pAng);
                            maxProxyContact = Mathf.Max(maxProxyContact, pAng);
                            minBreastContact = Mathf.Min(minBreastContact, bAng);
                            maxBreastContact = Mathf.Max(maxBreastContact, bAng);
                            maxTipContact = Mathf.Max(maxTipContact, tAng);
                            maxBreastPosContact = Mathf.Max(maxBreastPosContact, bPos);
                        }
                    }

                    Physics.simulationMode = prevSim;
                    diagLines.Add($"Motion[Bounce 0-3.0s]: proxy={minProxyBounce:F1}..{maxProxyBounce:F1}deg | breast={minBreastBounce:F1}..{maxBreastBounce:F1}deg (range={maxBreastBounce - minBreastBounce:F1}) tipMax={maxTipBounce:F1}deg posMaxCm={maxBreastPosBounce * 100f:F2}");
                    diagLines.Add($"Motion[Gravity 3.0-7.0s]: proxy={minProxyGrav:F1}..{maxProxyGrav:F1}deg | breast={minBreastGrav:F1}..{maxBreastGrav:F1}deg (range={maxBreastGrav - minBreastGrav:F1}) tipMax={maxTipGrav:F1}deg posMaxCm={maxBreastPosGrav * 100f:F2}");
                    diagLines.Add($"Motion[Contact/Grab 7.0-10s]: proxy={minProxyContact:F1}..{maxProxyContact:F1}deg | breast={minBreastContact:F1}..{maxBreastContact:F1}deg (range={maxBreastContact - minBreastContact:F1}) tipMax={maxTipContact:F1}deg posMaxCm={maxBreastPosContact * 100f:F2} handLagMaxCm={maxHandLagCm:F2}");
                    diagLines.Add($"SecondaryMotion: twinTailMax={maxTwinTailDeg:F1}deg cowTailMax={maxCowTailDeg:F1}deg");
                    diagLines.Add($"FramingCheck: chestViewportX={minVpX:F2}..{maxVpX:F2} chestViewportY={minVpY:F2}..{maxVpY:F2} headViewportY={minHeadVpY:F2}..{maxHeadVpY:F2} outOfFrameFrames={outOfFrameCount}/300");

                    if (frameStrains.Count > 0 && bodySmr != null)
                    {
                        var bw = bodySmr.sharedMesh.boneWeights;
                        var bns = bodySmr.bones;
                        string FmtBW(int vi)
                        {
                            if (vi < 0 || vi >= bw.Length) return "?";
                            var w = bw[vi];
                            var parts = new List<string>();
                            if (w.weight0 > 0.01f) parts.Add($"{bns[w.boneIndex0].name}:{w.weight0:F2}");
                            if (w.weight1 > 0.01f) parts.Add($"{bns[w.boneIndex1].name}:{w.weight1:F2}");
                            if (w.weight2 > 0.01f) parts.Add($"{bns[w.boneIndex2].name}:{w.weight2:F2}");
                            if (w.weight3 > 0.01f) parts.Add($"{bns[w.boneIndex3].name}:{w.weight3:F2}");
                            return string.Join(",", parts);
                        }
                        // Worst per phase!
                        (string name, int s0, int s1)[] phases = {
                            ("Jump 0-1.5s", 0, 44), ("Twist 1.5-3s", 45, 89),
                            ("Lean 3-5s", 90, 149), ("SupineFlip 5-5.8s", 150, 174),
                            ("SupineHold 5.8-7s", 175, 209), ("HandPush 7-8.6s", 210, 257),
                            ("Grab 8.6-10s", 258, 299)
                        };
                        foreach (var ph in phases)
                        {
                            var best = frameStrains[ph.s0];
                            float bestD = -1f;
                            for (int fi = ph.s0; fi <= ph.s1 && fi < frameStrains.Count; fi++)
                            {
                                var s = frameStrains[fi];
                                float d = Mathf.Max(s.maxStretch - 1f, (1f / Mathf.Max(0.05f, s.minComp)) - 1f);
                                if (d > bestD) { bestD = d; best = s; }
                            }
                            diagLines.Add($"PHASE_STRAIN[{ph.name}]: f={best.f:D3}({best.t:F2}s) st={best.maxStretch:F2}x cp={best.minComp:F2}x yz=({best.worstY:F3},{best.worstZ:F3}) angL/R={best.bAngL:F1}/{best.bAngR:F1} rL=({best.rootCmL.x:+0.0;-0.0},{best.rootCmL.y:+0.0;-0.0},{best.rootCmL.z:+0.0;-0.0}) rR=({best.rootCmR.x:+0.0;-0.0},{best.rootCmR.y:+0.0;-0.0},{best.rootCmR.z:+0.0;-0.0}) | vA[{best.wa}]=[{FmtBW(best.wa)}] vB[{best.wb}]=[{FmtBW(best.wb)}]");
                        }
                    }

                    // 28cm jump waveform benchmark (IDENTICAL to VrcRealPbAuditDriver!) to compare directly with REAL VRCPhysBone 007!
                    if (bodySmr != null && tipVertIdx >= 0)
                    {
                        harness.posturePivot.position = Vector3.zero;
                        harness.posturePivot.rotation = Quaternion.identity;
                        if (harness.handTargetTransform != null) harness.handTargetTransform.position = new Vector3(0.8f, 0.8f, 0.8f);
                        SoftBodyContactSource.ClearAllRegistered();
                        foreach (var sbi in allSbs) { sbi.Setup(force: true); sbi.ReinitializeRotation(); }
                        activeCtrl.ResetSimulationState();
                        for (int w = 0; w < 20; w++)
                        {
                            foreach (var sbi in allSbs) sbi.ManualUpdate(dt);
                            activeCtrl.StepSoftBody(dt);
                        }
                        bodySmr.BakeMesh(tmpBake);
                        Vector3 restJumpTip = chest.InverseTransformPoint(bodySmr.transform.TransformPoint(tmpBake.vertices[tipVertIdx]));

                        float jumpMaxY = 0f;
                        int jumpCrossings = 0;
                        float prevJumpY = 0f;
                        var waveSamples = new List<string>();
                        for (int f = 0; f < 65; f++)
                        {
                            if (f <= 10)
                            {
                                float u = f / 10f;
                                harness.posturePivot.position = new Vector3(0f, Mathf.Sin(u * Mathf.PI) * 0.28f, 0f);
                            }
                            else
                            {
                                harness.posturePivot.position = Vector3.zero;
                            }
                            foreach (var sbi in allSbs) sbi.ManualUpdate(dt);
                            activeCtrl.StepSoftBody(dt);

                            bodySmr.BakeMesh(tmpBake);
                            Vector3 cTip = chest.InverseTransformPoint(bodySmr.transform.TransformPoint(tmpBake.vertices[tipVertIdx]));
                            float dy = (cTip.y - restJumpTip.y) * 100f;
                            if (Mathf.Abs(dy) > jumpMaxY) jumpMaxY = Mathf.Abs(dy);
                            if (f > 11 && ((prevJumpY > 0.15f && dy < -0.15f) || (prevJumpY < -0.15f && dy > 0.15f))) jumpCrossings++;
                            if (Mathf.Abs(dy) > 0.15f) prevJumpY = dy;
                            if (f == 5 || f == 10 || f == 13 || f == 16 || f == 20 || f == 25 || f == 30 || f == 35 || f == 45 || f == 60)
                            {
                                waveSamples.Add($"f{f}:{dy:+0.0;-0.0}");
                            }
                        }
                        diagLines.Add($"Jump28cm_Unity6_007: maxAbsY={jumpMaxY:F2}cm (REAL=8.63cm) zeroCrossings={jumpCrossings} (REAL=4) | {string.Join(" ", waveSamples)}");
                    }
                }

                foreach (var l in diagLines) Debug.Log("DIAG_LINE: " + l);
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("DIAG_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }

        private static void RunMilltinaSetupInternal()
        {
            if (!File.Exists(Path.Combine(Directory.GetCurrentDirectory(), DefaultMilltinaFbxPath)))
            {
                throw new FileNotFoundException($"Character FBX not found at {DefaultMilltinaFbxPath}");
            }

            // 1. Ensure 4-bone skinning globally across QualitySettings (prevents 2-bone weight truncation
            //    tears across 3-bone transitions like Breast_L + Breast_L.001 + Chest!)
            EnsureFourBoneSkinWeights();

            // 2. Configure FBX Humanoid import settings
            ConfigureCharacterFbxImport(DefaultMilltinaFbxPath);

            // 2. Ensure reusable tayuntayun_soft preset asset
            SoftBodyBreastPreset preset = EnsurePresetAsset(DefaultPresetPath);

            // 3. Build Base Prefab + 3 No_bra Prefab Variants
            string basePrefabPath = $"{DefaultMilltinaOutputDir}/Milltina_Base.prefab";
            SetupCharacterBasePrefab(
                fbxAssetPath: DefaultMilltinaFbxPath,
                basePrefabPath: basePrefabPath,
                preset: preset,
                out int sharedColliderGroupCount,
                out int totalSphereColliders,
                out int skinnedMeshCount);

            var variants = new (string fileName, MilltinaNoBraBodyShape shape)[]
            {
                ("Milltina_NoBra_Big100_Cow100.prefab", MilltinaNoBraBodyShape.NoBra_Big100_Cow100),
                ("Milltina_NoBra_Big100_Cow0.prefab", MilltinaNoBraBodyShape.NoBra_Big100_Cow0),
                ("Milltina_NoBra_Big100_Cow100_PlusXL.prefab", MilltinaNoBraBodyShape.NoBra_Big100_Cow100_PlusXL)
            };

            var variantPaths = new List<string>();
            foreach (var v in variants)
            {
                string variantPath = $"{DefaultMilltinaOutputDir}/{v.fileName}";
                CreateBodyShapeVariant(basePrefabPath, variantPath, v.shape);
                variantPaths.Add(variantPath);
            }

            // 4. Build Interactive Test Scene
            BuildSoftBodyTestScene(variantPaths.ToArray(), DefaultTestScenePath);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            string json = "{"
                + $"\"fbx\":\"{DefaultMilltinaFbxPath}\","
                + $"\"preset\":\"{DefaultPresetPath}\","
                + $"\"base_prefab\":\"{basePrefabPath}\","
                + $"\"variants\":[\"{string.Join("\",\"", variantPaths)}\"],"
                + $"\"test_scene\":\"{DefaultTestScenePath}\","
                + $"\"shared_collider_groups\":{sharedColliderGroupCount},"
                + $"\"total_spring_sphere_colliders\":{totalSphereColliders},"
                + $"\"skinned_meshes\":{skinnedMeshCount}"
                + "}";
            Debug.Log("PIPELINE_RESULT_JSON:" + json);
        }

        /// <summary>
        /// Ensures QualitySettings allows at least 4 bone weights per vertex across Low/Medium/High/Very High/Ultra.
        /// Unity's VR/Mobile template defaults Low/Medium/High to TwoBones (2), which drops the 3rd bone weight
        /// (e.g., Chest vs Breast_L.001) on adjacent vertices 1mm apart and causes severe upper-breast mesh tearing!
        /// </summary>
        public static void EnsureFourBoneSkinWeights()
        {
            var qsAssets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/QualitySettings.asset");
            if (qsAssets != null && qsAssets.Length > 0 && qsAssets[0] != null)
            {
                var so = new SerializedObject(qsAssets[0]);
                var levels = so.FindProperty("m_QualitySettings");
                if (levels != null && levels.isArray)
                {
                    bool changed = false;
                    for (int i = 0; i < levels.arraySize; i++)
                    {
                        var elem = levels.GetArrayElementAtIndex(i);
                        var nameProp = elem.FindPropertyRelative("name");
                        var swProp = elem.FindPropertyRelative("skinWeights");
                        if (swProp != null && swProp.intValue < 4)
                        {
                            // Upgrade all standard quality tiers (including Very Low so no tier tears character skin)
                            swProp.intValue = 4;
                            changed = true;
                        }
                    }
                    if (changed)
                    {
                        so.ApplyModifiedPropertiesWithoutUndo();
                        EditorUtility.SetDirty(qsAssets[0]);
                        AssetDatabase.SaveAssets();
                    }
                }
            }
            if (QualitySettings.skinWeights < SkinWeights.FourBones)
            {
                QualitySettings.skinWeights = SkinWeights.FourBones;
            }
        }

        public static void ConfigureCharacterFbxImport(string fbxAssetPath)
        {
            AssetDatabase.ImportAsset(fbxAssetPath, ImportAssetOptions.ForceSynchronousImport);
            var importer = AssetImporter.GetAtPath(fbxAssetPath) as ModelImporter;
            if (importer == null)
            {
                throw new InvalidOperationException($"Failed to get ModelImporter for {fbxAssetPath}");
            }

            bool changed = false;
            if (importer.animationType != ModelImporterAnimationType.Human)
            {
                importer.animationType = ModelImporterAnimationType.Human;
                changed = true;
            }
            if (importer.avatarSetup != ModelImporterAvatarSetup.CreateFromThisModel)
            {
                importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                changed = true;
            }
            if (!importer.importBlendShapes)
            {
                importer.importBlendShapes = true;
                changed = true;
            }
            if (importer.importCameras)
            {
                importer.importCameras = false;
                changed = true;
            }
            if (importer.importLights)
            {
                importer.importLights = false;
                changed = true;
            }
            if (importer.materialLocation != ModelImporterMaterialLocation.InPrefab)
            {
                importer.materialLocation = ModelImporterMaterialLocation.InPrefab;
                changed = true;
            }

            if (changed)
            {
                importer.SaveAndReimport();
            }
        }

        public static SoftBodyBreastPreset EnsurePresetAsset(string presetAssetPath)
        {
            EnsureAssetFolderExists(Path.GetDirectoryName(presetAssetPath)?.Replace("\\", "/"));
            var preset = AssetDatabase.LoadAssetAtPath<SoftBodyBreastPreset>(presetAssetPath);
            if (preset == null)
            {
                preset = ScriptableObject.CreateInstance<SoftBodyBreastPreset>();
                preset.ResetToTayunTayunSoftDefaults();
                AssetDatabase.CreateAsset(preset, presetAssetPath);
            }
            else
            {
                preset.ResetToTayunTayunSoftDefaults();
                EditorUtility.SetDirty(preset);
            }
            return preset;
        }

        public static void SetupCharacterBasePrefab(
            string fbxAssetPath,
            string basePrefabPath,
            SoftBodyBreastPreset preset,
            out int sharedColliderGroupCount,
            out int totalSphereColliders,
            out int skinnedMeshCount)
        {
            var fbxAsset = AssetDatabase.LoadAssetAtPath<GameObject>(fbxAssetPath);
            if (fbxAsset == null)
            {
                throw new InvalidOperationException($"Could not load FBX GameObject at {fbxAssetPath}");
            }

            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(fbxAsset);
            try
            {
                instance.name = Path.GetFileNameWithoutExtension(basePrefabPath);

                Transform armature = FindTransformByName(instance.transform, "Armature") ?? instance.transform;
                Transform hips = FindTransformByName(armature, "Hips");
                Transform spine = FindTransformByName(armature, "Spine");
                Transform chest = FindTransformByName(armature, "Chest");
                Transform neck = FindTransformByName(armature, "Neck");
                Transform head = FindTransformByName(armature, "Head");
                Transform upperArmL = FindTransformByName(armature, "Upper_arm_L");
                Transform upperArmR = FindTransformByName(armature, "Upper_arm_R");
                Transform lowerArmL = FindTransformByName(armature, "Lower_arm_L");
                Transform lowerArmR = FindTransformByName(armature, "Lower_arm_R");
                Transform handL = FindTransformByName(armature, "Hand_L");
                Transform handR = FindTransformByName(armature, "Hand_R");
                Transform upperLegL = FindTransformByName(armature, "Upper_leg_L");
                Transform upperLegR = FindTransformByName(armature, "Upper_leg_R");
                Transform lowerLegL = FindTransformByName(armature, "lower_leg_L");
                Transform lowerLegR = FindTransformByName(armature, "lower_leg_R");
                Transform breastL = FindTransformByName(armature, "Breast_L");
                Transform breastR = FindTransformByName(armature, "Breast_R");
                Transform breastTipL = FindTransformByName(armature, "Breast_L.001");
                Transform breastTipR = FindTransformByName(armature, "Breast_R.001");

                if (chest == null || breastL == null || breastR == null)
                {
                    throw new InvalidOperationException(
                        $"Required bones missing: Chest={chest != null}, Breast_L={breastL != null}, Breast_R={breastR != null}");
                }

                // 1. Create SpringCenter directly under character root (prevents world-move/teleport explosions)
                GameObject springCenterGo = new GameObject("SpringCenter");
                springCenterGo.transform.SetParent(instance.transform, false);
                springCenterGo.transform.localPosition = Vector3.zero;
                springCenterGo.transform.localRotation = Quaternion.identity;

                // 2. Configure shared body/limb VRMSpringBoneColliderGroups (reusable by breast, hair, skirt, clothing)
                var colliderGroups = new List<VRMSpringBoneColliderGroup>();
                totalSphereColliders = 0;

                totalSphereColliders += AddColliderGroup(colliderGroups, head, new[]
                {
                    Sphere(new Vector3(0f, 0.095f, -0.005f), 0.105f),
                    Sphere(new Vector3(0f, 0.035f, 0.010f), 0.085f)
                });
                totalSphereColliders += AddColliderGroup(colliderGroups, neck, new[]
                {
                    Sphere(new Vector3(0f, 0.030f, 0.000f), 0.055f)
                });
                totalSphereColliders += AddColliderGroup(colliderGroups, chest, new[]
                {
                    // Positioned slightly toward the back of the ribcage so rest-pose breasts have clean clearance
                    // (OVERLAP=False at rest) while still blocking deep ribcage penetration and hair clipping.
                    Sphere(new Vector3(0f, 0.05f, -0.025f), 0.075f),
                    Sphere(new Vector3(0f, 0.13f, -0.020f), 0.075f)
                });
                totalSphereColliders += AddColliderGroup(colliderGroups, spine, new[]
                {
                    Sphere(new Vector3(0f, 0.05f, 0.00f), 0.10f)
                });
                totalSphereColliders += AddColliderGroup(colliderGroups, hips, new[]
                {
                    Sphere(new Vector3(0f, 0.02f, 0.00f), 0.115f)
                });
                totalSphereColliders += AddLimbColliderGroup(colliderGroups, upperArmL, lowerArmL, 0.045f, 3);
                totalSphereColliders += AddLimbColliderGroup(colliderGroups, upperArmR, lowerArmR, 0.045f, 3);
                totalSphereColliders += AddLimbColliderGroup(colliderGroups, lowerArmL, handL, 0.038f, 2, 0.14f);
                totalSphereColliders += AddLimbColliderGroup(colliderGroups, lowerArmR, handR, 0.038f, 2, 0.14f);
                if (handL != null) totalSphereColliders += AddColliderGroup(colliderGroups, handL, new[] { Sphere(Vector3.zero, 0.036f) });
                if (handR != null) totalSphereColliders += AddColliderGroup(colliderGroups, handR, new[] { Sphere(Vector3.zero, 0.036f) });
                totalSphereColliders += AddLimbColliderGroup(colliderGroups, upperLegL, lowerLegL, 0.072f, 3, 0.24f);
                totalSphereColliders += AddLimbColliderGroup(colliderGroups, upperLegR, lowerLegR, 0.072f, 3, 0.24f);

                sharedColliderGroupCount = colliderGroups.Count;
                var sharedCollidersArray = colliderGroups.ToArray();

                // 3. Create clean single-segment SpringBone proxy roots under Chest
                //    (Avoids simulating Milltina's backward-folding Breast_L.001 / .002 tip bones directly)
                Transform proxyRootL = CreateBreastSpringProxy(chest, breastL, "BreastSpringRoot_L", "BreastSpringTip_L", 0.151f);
                Transform proxyRootR = CreateBreastSpringProxy(chest, breastR, "BreastSpringRoot_R", "BreastSpringTip_R", 0.151f);

                // 4. Attach reusable UniVRM VRMSpringBone container under root
                //    All secondary motion groups share the exact same anti-clipping collider groups!
                GameObject secondaryGo = new GameObject("SecondaryMotion_SpringBones");
                secondaryGo.transform.SetParent(instance.transform, false);
                var breastSpring = secondaryGo.AddComponent<VRMSpringBone>();
                breastSpring.m_comment = "Breast_SoftBody_Primary (Shared Colliders)";
                breastSpring.m_center = null;
                breastSpring.m_stiffnessForce = preset.springStiffness;
                breastSpring.m_dragForce = preset.springDrag;
                breastSpring.m_gravityPower = preset.springGravityPower;
                breastSpring.m_gravityDir = Vector3.down;
                breastSpring.m_hitRadius = 0.030f;
                breastSpring.m_updateType = VRMSpringBone.SpringBoneUpdateType.LateUpdate;
                breastSpring.RootBones = new List<Transform> { proxyRootL, proxyRootR };
                breastSpring.ColliderGroups = sharedCollidersArray;

                var extraSpringBones = new List<VRMSpringBone>();

                // 4b. Front & Side Bangs (forehead-fitted Head collider + tight hitRadius so bangs never bulge forward)
                var bangsHeadColGo = new GameObject("HairCollider_Head");
                bangsHeadColGo.transform.SetParent(head, false);
                var bangsHeadCg = bangsHeadColGo.AddComponent<VRMSpringBoneColliderGroup>();
                bangsHeadCg.Colliders = new[]
                {
                    Sphere(new Vector3(0f, 0.072f, 0.006f), 0.062f),
                    Sphere(new Vector3(0f, 0.024f, 0.008f), 0.054f)
                };
                AddSecondarySpringBoneGroup(
                    secondaryGo, armature, new[] { bangsHeadCg }, extraSpringBones,
                    comment: "Hair_Front_Bangs",
                    rootNames: new[] { "Front hair.001", "Front hair3_L.001", "Front hair3_R.001" },
                    stiffness: 1.45f, drag: 0.44f, gravityPower: 0.04f, hitRadius: 0.008f);

                // 4c. Twin Tails (root at .002 so .001 stays anchored inside Milltina_cloth_hair_ribbon)
                AddSecondarySpringBoneGroup(
                    secondaryGo, armature, sharedCollidersArray, extraSpringBones,
                    comment: "Hair_TwinTails",
                    rootNames: new[] { "twin tail1_L.002", "twin tail1_R.002", "twin tail2_L.002", "twin tail2_R.002" },
                    stiffness: 0.45f, drag: 0.14f, gravityPower: 0.36f, hitRadius: 0.028f);

                // 4d. Twin Tail Hair Ribbons (fitted HairCollider_Head + tight hitRadius so ribbons never flare sideways into twintails)
                AddSecondarySpringBoneGroup(
                    secondaryGo, armature, new[] { bangsHeadCg }, extraSpringBones,
                    comment: "Hair_TwinTail_Ribbons",
                    rootNames: new[]
                    {
                        "Twin tail ribbonA1_L.001", "Twin tail ribbonA2_L.001",
                        "Twin tail ribbonB1_L.001", "Twin tail ribbonB2_L.001",
                        "Twin tail ribbonA1_R.001", "Twin tail ribbonA2_R.001",
                        "Twin tail ribbonB1_R.001", "Twin tail ribbonB2_R.001"
                    },
                    stiffness: 1.15f, drag: 0.42f, gravityPower: 0.12f, hitRadius: 0.006f);

                // 4e. Cow Ears & Cow Tail (shared hips/leg/head anti-clipping)
                AddSecondarySpringBoneGroup(
                    secondaryGo, armature, sharedCollidersArray, extraSpringBones,
                    comment: "CowEars_Ribbons_And_CowTail",
                    rootNames: new[]
                    {
                        "Cow ear_L.001", "Cow ear_R.001",
                        "tail.001"
                    },
                    stiffness: 0.55f, drag: 0.16f, gravityPower: 0.28f, hitRadius: 0.022f);

                // 5. Add Kinematic PhysX surface colliders on Chest/Arms/Breasts so PhysicsHandFollower is pushed back cleanly
                AttachKinematicBodyCollider(chest, new Vector3(0f, 0.08f, -0.01f), 0.115f, "BodySurfaceCollider_Chest");
                AttachKinematicLimbCollider(upperArmL, lowerArmL, 0.045f, "BodySurfaceCollider_UpperArm_L");
                AttachKinematicLimbCollider(upperArmR, lowerArmR, 0.045f, "BodySurfaceCollider_UpperArm_R");
                SphereCollider surfL = AttachKinematicBreastCollider(breastL, chest, 0.055f, "BreastSurfaceCollider_L");
                SphereCollider surfR = AttachKinematicBreastCollider(breastR, chest, 0.055f, "BreastSurfaceCollider_R");

                // 6. Wire SoftBodyBreastController
                var controller = instance.AddComponent<SoftBodyBreastController>();
                controller.preset = preset;
                controller.bodyShape = MilltinaNoBraBodyShape.NoBra_Big100_Cow100;
                controller.rigTuning = BodyShapeRigTuning.CreateDefault(MilltinaNoBraBodyShape.NoBra_Big100_Cow100);
                controller.deactivateBraMeshForNoBra = true;
                controller.contactMode = ContactInteractionMode.Subtle;
                controller.enableGrab = false;
                controller.characterRoot = instance.transform;
                controller.chestBone = chest;
                controller.breastLeft = breastL;
                controller.breastRight = breastR;
                controller.breastTipLeft = breastTipL;
                controller.breastTipRight = breastTipR;
                controller.springProxyLeft = proxyRootL;
                controller.springProxyRight = proxyRootR;
                controller.breastSpringBone = breastSpring;
                controller.additionalSpringBones = extraSpringBones.ToArray();
                controller.surfaceColliderLeft = surfL;
                controller.surfaceColliderRight = surfR;
                controller.selfLimbColliders = BuildSelfLimbColliders(
                    upperArmL, lowerArmL, handL,
                    upperArmR, lowerArmR, handR,
                    upperLegL, lowerLegL,
                    upperLegR, lowerLegR);
                controller.ApplyBodyShape();

                // Remap to external .mat assets (lilToon URP) under Assets/GameCharacters/Milltina/Materials/
                // Keeping materials external allows effortless future shader swaps across all Prefab Variants.
                ApplyExternalMaterials(instance, DefaultMilltinaMaterialsDir);

                // Force 4-bone skinning quality on every SkinnedMeshRenderer (critical for smooth 3-bone upper-breast weights)
                var allSmrs = instance.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                foreach (var smr in allSmrs)
                {
                    smr.quality = SkinQuality.Bone4;
                }
                skinnedMeshCount = allSmrs.Length;

                // Apply canonical Milltina base face proportion BlendShapes
                ApplyMilltinaBaseFaceBlendShapes(instance);

                EnsureAssetFolderExists(Path.GetDirectoryName(basePrefabPath)?.Replace("\\", "/"));
                PrefabUtility.SaveAsPrefabAsset(instance, basePrefabPath);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(instance);
            }
        }

        public static void CreateBodyShapeVariant(
            string basePrefabPath,
            string variantPrefabPath,
            MilltinaNoBraBodyShape shape)
        {
            var basePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(basePrefabPath);
            if (basePrefab == null)
            {
                throw new InvalidOperationException($"Base prefab not found at {basePrefabPath}");
            }

            GameObject variantInstance = (GameObject)PrefabUtility.InstantiatePrefab(basePrefab);
            try
            {
                variantInstance.name = Path.GetFileNameWithoutExtension(variantPrefabPath);
                var ctrl = variantInstance.GetComponent<SoftBodyBreastController>();
                if (ctrl != null)
                {
                    if (shape == MilltinaNoBraBodyShape.NoBra_Big100_Cow100_PlusXL &&
                        ctrl.breastLeft != null && ctrl.breastRight != null)
                    {
                        // Approved Candidate 2 + Droop B (Lush):
                        //   Scale (1.40, 1.20, 1.40), Outward PosX 4mm, DownY 8mm, Outward Yaw 12.5deg, Down Pitch 14.5deg
                        //   Verified zero T-pose inter-breast clipping (CleavageGap = 12.64mm, CrossedVerts = 0).
                        ctrl.breastLeft.localPosition += new Vector3(-0.004f, -0.008f, 0f);
                        ctrl.breastRight.localPosition += new Vector3(+0.004f, -0.008f, 0f);
                        ctrl.breastLeft.localRotation = Quaternion.Euler(14.5f, -12.5f, 0f) * ctrl.breastLeft.localRotation;
                        ctrl.breastRight.localRotation = Quaternion.Euler(14.5f, +12.5f, 0f) * ctrl.breastRight.localRotation;
                        ctrl.breastLeft.localScale = Vector3.Scale(ctrl.breastLeft.localScale, new Vector3(1.40f, 1.20f, 1.40f));
                        ctrl.breastRight.localScale = Vector3.Scale(ctrl.breastRight.localScale, new Vector3(1.40f, 1.20f, 1.40f));

                        if (ctrl.springProxyLeft != null && ctrl.springProxyLeft.childCount > 0)
                            ctrl.springProxyLeft.GetChild(0).localPosition = new Vector3(0f, 0f, 0.180f);
                        if (ctrl.springProxyRight != null && ctrl.springProxyRight.childCount > 0)
                            ctrl.springProxyRight.GetChild(0).localPosition = new Vector3(0f, 0f, 0.180f);
                    }

                    ctrl.SetBodyShape(shape, reinitializeRest: false);
                }

                PrefabUtility.SaveAsPrefabAsset(variantInstance, variantPrefabPath);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(variantInstance);
            }
        }

        public static void BuildSoftBodyTestScene(string[] variantPrefabPaths, string scenePath)
        {
            EnsureAssetFolderExists(Path.GetDirectoryName(scenePath)?.Replace("\\", "/"));

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // Lighting
            GameObject lightGo = new GameObject("Directional Light");
            var dirLight = lightGo.AddComponent<Light>();
            dirLight.type = LightType.Directional;
            dirLight.intensity = 1.25f;
            lightGo.transform.rotation = Quaternion.Euler(40f, -30f, 0f);

            // Camera pulled back cleanly at front-3/4 with wide framing so Milltina's torso, hair, twin tails,
            // forward lean, supine, and hand push-back stay 100% inside the viewport.
            GameObject camGo = new GameObject("Main Camera");
            camGo.tag = "MainCamera";
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.Skybox;
            cam.fieldOfView = 42f;
            cam.nearClipPlane = 0.05f;
            camGo.transform.position = new Vector3(0.46f, 1.02f, 1.54f);
            camGo.transform.LookAt(new Vector3(0f, 0.85f, 0f));

            // Floor plane at Y = 0
            GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
            floor.name = "TestFloor";
            floor.transform.position = Vector3.zero;
            floor.transform.localScale = new Vector3(0.5f, 1f, 0.5f);
            AssignSavedUrpMaterial(floor.GetComponent<Renderer>(), "Assets/GameCharacters/Common/SoftBody/TestMaterials/TestFloor.mat", new Color(0.28f, 0.30f, 0.34f, 1f));

            // Character Posture Pivot
            GameObject pivot = new GameObject("CharacterPosturePivot");
            pivot.transform.position = Vector3.zero;

            var variantObjects = new List<GameObject>();
            for (int i = 0; i < variantPrefabPaths.Length; i++)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(variantPrefabPaths[i]);
                if (prefab == null) continue;
                GameObject inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
                inst.transform.SetParent(pivot.transform, false);
                inst.transform.localPosition = Vector3.zero;
                inst.transform.localRotation = Quaternion.identity;
                inst.SetActive(i == 0);
                variantObjects.Add(inst);
            }

            // Non-penetrating Target-Follower VR Physics Hand test rig
            Vector3 handStartPos = new Vector3(0.055f, 0.84f, 0.23f);

            GameObject handTargetGo = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            handTargetGo.name = "TestVRHand_TargetGhost";
            handTargetGo.transform.position = handStartPos;
            handTargetGo.transform.localScale = Vector3.one * 0.065f;
            UnityEngine.Object.DestroyImmediate(handTargetGo.GetComponent<Collider>());
            var ghostRenderer = handTargetGo.GetComponent<Renderer>();
            AssignSavedUrpMaterial(ghostRenderer, "Assets/GameCharacters/Common/SoftBody/TestMaterials/TestHandGhost.mat", new Color(1f, 0.9f, 0.2f, 0.45f), transparent: true);
            ghostRenderer.enabled = false;

            GameObject physicsHandGo = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            physicsHandGo.name = "TestVRHand_PhysicsFollower";
            physicsHandGo.transform.position = handStartPos;
            physicsHandGo.transform.localScale = Vector3.one * 0.08f;
            AssignSavedUrpMaterial(physicsHandGo.GetComponent<Renderer>(), "Assets/GameCharacters/Common/SoftBody/TestMaterials/TestPhysicsHand.mat", new Color(0.2f, 0.85f, 1f, 1f));
            var handCol = physicsHandGo.GetComponent<SphereCollider>();
            handCol.radius = 0.5f; // local scale 0.08 -> world radius 0.04m
            var handRb = physicsHandGo.AddComponent<Rigidbody>();
            handRb.useGravity = false;
            handRb.isKinematic = false;
            handRb.interpolation = RigidbodyInterpolation.Interpolate;
            handRb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

            var contactSrc = physicsHandGo.AddComponent<SoftBodyContactSource>();
            contactSrc.radius = 0.04f;
            contactSrc.trackingTarget = handTargetGo.transform;

            var follower = physicsHandGo.AddComponent<PhysicsHandFollower>();
            follower.targetTransform = handTargetGo.transform;
            follower.ghostIndicatorRenderer = ghostRenderer;

            // Interactive Test Harness
            GameObject harnessGo = new GameObject("SoftBodyTestHarness");
            var harness = harnessGo.AddComponent<SoftBodyTestHarness>();
            harness.variantInstances = variantObjects.ToArray();
            harness.posturePivot = pivot.transform;
            harness.previewCamera = camGo.transform;
            harness.handTargetTransform = handTargetGo.transform;
            harness.physicsHand = follower;
            harness.handContactSource = contactSrc;

            EditorSceneManager.SaveScene(scene, scenePath);
        }

        private static void AddSecondarySpringBoneGroup(
            GameObject container,
            Transform armature,
            VRMSpringBoneColliderGroup[] sharedColliders,
            List<VRMSpringBone> createdList,
            string comment,
            string[] rootNames,
            float stiffness,
            float drag,
            float gravityPower,
            float hitRadius)
        {
            var roots = new List<Transform>();
            foreach (string name in rootNames)
            {
                Transform t = FindTransformByName(armature, name);
                if (t != null) roots.Add(t);
            }
            if (roots.Count == 0) return;

            var sb = container.AddComponent<VRMSpringBone>();
            sb.m_comment = comment;
            sb.m_center = null;
            sb.m_stiffnessForce = stiffness;
            sb.m_dragForce = drag;
            sb.m_gravityPower = gravityPower;
            sb.m_gravityDir = Vector3.down;
            sb.m_hitRadius = hitRadius;
            sb.m_updateType = VRMSpringBone.SpringBoneUpdateType.LateUpdate;
            sb.RootBones = roots;
            sb.ColliderGroups = sharedColliders;
            createdList.Add(sb);
        }

        private static Transform CreateBreastSpringProxy(
            Transform chest,
            Transform breastBone,
            string rootName,
            string tipName,
            float springLength)
        {
            GameObject rootGo = new GameObject(rootName);
            rootGo.transform.SetParent(chest, false);
            rootGo.transform.position = breastBone.position;

            Vector3 forwardWorld = chest.forward;
            if (breastBone.childCount > 0)
            {
                Vector3 toChild = breastBone.GetChild(0).position - breastBone.position;
                if (toChild.sqrMagnitude > 1e-6f)
                {
                    forwardWorld = toChild.normalized;
                }
            }
            rootGo.transform.rotation = Quaternion.LookRotation(forwardWorld, chest.up);

            GameObject tipGo = new GameObject(tipName);
            tipGo.transform.SetParent(rootGo.transform, false);
            tipGo.transform.localPosition = new Vector3(0f, 0f, springLength);
            tipGo.transform.localRotation = Quaternion.identity;

            return rootGo.transform;
        }

        private static VRMSpringBoneColliderGroup.SphereCollider Sphere(Vector3 offset, float radius)
        {
            return new VRMSpringBoneColliderGroup.SphereCollider
            {
                Offset = offset,
                Radius = radius
            };
        }

        private static int AddColliderGroup(
            List<VRMSpringBoneColliderGroup> groups,
            Transform bone,
            VRMSpringBoneColliderGroup.SphereCollider[] spheres)
        {
            if (bone == null || spheres == null || spheres.Length == 0) return 0;
            var grp = bone.gameObject.GetComponent<VRMSpringBoneColliderGroup>();
            if (grp == null) grp = bone.gameObject.AddComponent<VRMSpringBoneColliderGroup>();
            grp.Colliders = spheres;
            groups.Add(grp);
            return spheres.Length;
        }

        private static int AddLimbColliderGroup(
            List<VRMSpringBoneColliderGroup> groups,
            Transform startBone,
            Transform endBone,
            float radius,
            int count,
            float fallbackLength = 0.18f)
        {
            if (startBone == null || count <= 0) return 0;

            Vector3 localDir;
            float length;
            if (endBone != null && endBone.parent == startBone && endBone.localPosition.sqrMagnitude > 1e-6f)
            {
                length = endBone.localPosition.magnitude;
                localDir = endBone.localPosition / length;
            }
            else if (startBone.childCount > 0 && startBone.GetChild(0).localPosition.sqrMagnitude > 1e-6f)
            {
                Vector3 cp = startBone.GetChild(0).localPosition;
                length = cp.magnitude;
                localDir = cp / length;
            }
            else
            {
                localDir = Vector3.up;
                length = fallbackLength;
            }

            var spheres = new VRMSpringBoneColliderGroup.SphereCollider[count];
            for (int i = 0; i < count; i++)
            {
                float t = count == 1 ? 0.5f : (i + 0.5f) / count;
                spheres[i] = Sphere(localDir * (length * t), radius);
            }
            return AddColliderGroup(groups, startBone, spheres);
        }

        private static void AttachKinematicBodyCollider(Transform parent, Vector3 localOffset, float radius, string name)
        {
            if (parent == null) return;
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localOffset;
            var rb = go.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            rb.useGravity = false;
            var col = go.AddComponent<SphereCollider>();
            col.radius = radius;
        }

        private static void AttachKinematicLimbCollider(Transform startBone, Transform endBone, float radius, string name)
        {
            if (startBone == null) return;
            GameObject go = new GameObject(name);
            go.transform.SetParent(startBone, false);

            Vector3 dir = Vector3.up;
            float len = 0.18f;
            if (endBone != null && endBone.parent == startBone && endBone.localPosition.sqrMagnitude > 1e-6f)
            {
                len = endBone.localPosition.magnitude;
                dir = endBone.localPosition / len;
            }
            go.transform.localPosition = dir * (len * 0.5f);
            go.transform.localRotation = Quaternion.FromToRotation(Vector3.up, dir);

            var rb = go.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            rb.useGravity = false;
            var cap = go.AddComponent<CapsuleCollider>();
            cap.radius = radius;
            cap.height = Mathf.Max(radius * 2f, len);
            cap.direction = 1;
        }

        private static SphereCollider AttachKinematicBreastCollider(Transform breastBone, Transform chestBone, float radius, string name)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(breastBone, false);

            Vector3 offset = Vector3.zero;
            if (breastBone.childCount > 0 && breastBone.GetChild(0).localPosition.sqrMagnitude > 1e-6f)
            {
                offset = breastBone.GetChild(0).localPosition * 0.5f;
            }
            else if (chestBone != null)
            {
                offset = breastBone.InverseTransformDirection(chestBone.forward) * 0.06f;
            }
            go.transform.localPosition = offset;

            var rb = go.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            rb.useGravity = false;
            var col = go.AddComponent<SphereCollider>();
            col.radius = radius;
            return col;
        }

        private static void ApplyExternalMaterials(GameObject root, string materialsFolder)
        {
            if (string.IsNullOrEmpty(materialsFolder) || !AssetDatabase.IsValidFolder(materialsFolder))
            {
                EnsureUrpCompatibleMaterials(root);
                return;
            }

            // Load all external .mat assets under materialsFolder
            var extMats = new Dictionary<string, Material>(StringComparer.OrdinalIgnoreCase);
            string[] guids = AssetDatabase.FindAssets("t:Material", new[] { materialsFolder });
            Shader lilOpaque = Shader.Find("lilToon");
            Shader lilTransparent = Shader.Find("Hidden/lilToonTransparent") ?? Shader.Find("lilToon");

            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (mat == null) continue;

                // Ensure valid lilToon shader if shader ref was lost during import
                if (mat.shader == null || mat.shader.name == "Hidden/InternalErrorShader")
                {
                    bool isAlpha = mat.name.IndexOf("alpha", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                   mat.name.IndexOf("shadow", StringComparison.OrdinalIgnoreCase) >= 0;
                    Shader targetShader = isAlpha ? lilTransparent : lilOpaque;
                    if (targetShader != null)
                    {
                        mat.shader = targetShader;
                        EditorUtility.SetDirty(mat);
                    }
                }
                extMats[mat.name] = mat;
            }

            // Explicit alias mapping from FBX embedded material names -> external Milltina .mat asset names
            var aliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "Milltina_body", "Milltina_Body" },
                { "Milltina_cloth_black", "Milltina_Costume_Black" },
                { "Milltina_cloth_white", "Milltina_Costume_white" },
                { "Milltina_face", "Milltina_Face" },
                { "Milltina_face_alpha", "Milltina_Face_Alpha" },
                { "Milltina_hair", "Milltina_Hair" },
                { "Milltina_hair_alpha", "Milltina_Hair_Alpha" },
                { "Milltina_hair_fakeshadow", "Milltina_Hair_FakeShadow" }
            };

            var renderers = root.GetComponentsInChildren<Renderer>(true);
            foreach (var r in renderers)
            {
                var mats = r.sharedMaterials;
                bool modified = false;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (mats[i] == null) continue;
                    string srcName = mats[i].name;
                    Material mapped = null;
                    if (!extMats.TryGetValue(srcName, out mapped) && aliases.TryGetValue(srcName, out string aliasName))
                    {
                        extMats.TryGetValue(aliasName, out mapped);
                    }
                    if (mapped != null)
                    {
                        mats[i] = mapped;
                        modified = true;
                    }
                }
                if (modified)
                {
                    r.sharedMaterials = mats;
                }
            }
        }

        private static void EnsureUrpCompatibleMaterials(GameObject root)
        {
            Shader urpLit = Shader.Find("Universal Render Pipeline/Lit");
            if (urpLit == null) return;

            var renderers = root.GetComponentsInChildren<Renderer>(true);
            foreach (var r in renderers)
            {
                var mats = r.sharedMaterials;
                bool modified = false;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (mats[i] != null && !AssetDatabase.IsSubAsset(mats[i]) &&
                        mats[i].shader != null && mats[i].shader.name == "Standard")
                    {
                        mats[i].shader = urpLit;
                        modified = true;
                    }
                }
                if (modified)
                {
                    r.sharedMaterials = mats;
                }
            }
        }

        private static void AssignSavedUrpMaterial(Renderer renderer, string matAssetPath, Color color, bool transparent = false)
        {
            if (renderer == null) return;
            EnsureAssetFolderExists(Path.GetDirectoryName(matAssetPath)?.Replace("\\", "/"));
            var mat = AssetDatabase.LoadAssetAtPath<Material>(matAssetPath);
            if (mat == null)
            {
                Shader urpLit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Sprites/Default");
                if (urpLit == null) return;
                mat = new Material(urpLit);
                AssetDatabase.CreateAsset(mat, matAssetPath);
            }
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
            else mat.color = color;

            if (transparent && mat.HasProperty("_Surface"))
            {
                mat.SetFloat("_Surface", 1f);
                mat.SetFloat("_Blend", 0f);
                mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                mat.SetInt("_ZWrite", 0);
                mat.renderQueue = 3000;
                mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            }
            EditorUtility.SetDirty(mat);
            renderer.sharedMaterial = mat;
        }

        private static SelfLimbCollider[] BuildSelfLimbColliders(
            Transform upperArmL, Transform lowerArmL, Transform handL,
            Transform upperArmR, Transform lowerArmR, Transform handR,
            Transform upperLegL, Transform lowerLegL,
            Transform upperLegR, Transform lowerLegR)
        {
            var list = new List<SelfLimbCollider>();
            void AddCapsule(string label, Transform start, Transform end, float startFrac, float radius, float strength)
            {
                if (start == null || end == null) return;
                list.Add(new SelfLimbCollider
                {
                    name = label,
                    startBone = start,
                    endBone = end,
                    startFraction = startFrac,
                    localOffset = Vector3.zero,
                    radius = radius,
                    pushStrength = strength
                });
            }
            void AddHandSphere(string label, Transform hand, Transform lowerArm, float radius, float strength)
            {
                if (hand == null) return;
                Vector3 fwdLocal = lowerArm != null
                    ? hand.InverseTransformDirection((hand.position - lowerArm.position).normalized)
                    : Vector3.up;
                list.Add(new SelfLimbCollider
                {
                    name = label,
                    startBone = hand,
                    endBone = null,
                    startFraction = 0f,
                    localOffset = fwdLocal * 0.035f,
                    radius = radius,
                    pushStrength = strength
                });
            }

            // Matches marshmallow_PB 053.asset UpperArm (r=0.025)/UpperLeg (r=0.060) + VRChat Hand + Forearm anti-clipping
            AddCapsule("UpperArm_L", upperArmL, lowerArmL, 0.15f, 0.026f, 1.0f);
            AddCapsule("UpperArm_R", upperArmR, lowerArmR, 0.15f, 0.026f, 1.0f);
            AddCapsule("LowerArm_L", lowerArmL, handL, 0.05f, 0.026f, 1.0f);
            AddCapsule("LowerArm_R", lowerArmR, handR, 0.05f, 0.026f, 1.0f);
            AddHandSphere("Hand_L", handL, lowerArmL, 0.030f, 1.0f);
            AddHandSphere("Hand_R", handR, lowerArmR, 0.030f, 1.0f);
            AddCapsule("UpperLeg_L", upperLegL, lowerLegL, 0.10f, 0.060f, 1.0f);
            AddCapsule("UpperLeg_R", upperLegR, lowerLegR, 0.10f, 0.060f, 1.0f);
            return list.ToArray();
        }

        private static Transform FindTransformByName(Transform root, string targetName)
        {
            if (root == null) return null;
            if (root.name == targetName) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                Transform found = FindTransformByName(root.GetChild(i), targetName);
                if (found != null) return found;
            }
            return null;
        }

        private static void EnsureAssetFolderExists(string assetFolderPath)
        {
            if (string.IsNullOrEmpty(assetFolderPath)) return;
            string[] parts = assetFolderPath.Split('/');
            string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = $"{current}/{parts[i]}";
                if (!AssetDatabase.IsValidFolder(next))
                {
                    AssetDatabase.CreateFolder(current, parts[i]);
                }
                current = next;
            }
        }

        private static string GetBatchArg(string[] args, string name, string defaultVal)
        {
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                    return args[i + 1];
            }
            return defaultVal;
        }

        /// <summary>
        /// Reusable batch tool: imports any character FBX as Unity Humanoid Avatar,
        /// configures NormalMap import + external URP Material remap, creates a 4-bone Prefab,
        /// and verifies all required Humanoid bones & material/texture bindings.
        /// </summary>
        public static void SetupGenericHumanoidCharacterBatch()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string fbxPath = GetBatchArg(args, "-fbxPath", "");
                string matPath = GetBatchArg(args, "-matPath", "");
                string baseMapPath = GetBatchArg(args, "-baseMapPath", "");
                string normalMapPath = GetBatchArg(args, "-normalMapPath", "");
                string prefabPath = GetBatchArg(args, "-prefabPath", "");
                string shaderName = GetBatchArg(args, "-shaderName", "Universal Render Pipeline/Lit");
                string remapMatName = GetBatchArg(args, "-remapMatName", "");

                if (string.IsNullOrWhiteSpace(fbxPath))
                    throw new ArgumentException("-fbxPath is required.");

                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                EnsureFourBoneSkinWeights();

                // 1. Configure textures (ensure NormalMap type on normal texture)
                if (!string.IsNullOrWhiteSpace(normalMapPath))
                {
                    var nrmImp = AssetImporter.GetAtPath(normalMapPath) as TextureImporter;
                    if (nrmImp != null && nrmImp.textureType != TextureImporterType.NormalMap)
                    {
                        nrmImp.textureType = TextureImporterType.NormalMap;
                        nrmImp.SaveAndReimport();
                    }
                }

                // 2. Create or update external Material
                Material extMat = null;
                if (!string.IsNullOrWhiteSpace(matPath))
                {
                    EnsureAssetFolderExists(Path.GetDirectoryName(matPath)?.Replace("\\", "/"));
                    Shader sh = Shader.Find(shaderName) ?? Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                    extMat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
                    if (extMat == null)
                    {
                        extMat = new Material(sh) { name = Path.GetFileNameWithoutExtension(matPath) };
                        AssetDatabase.CreateAsset(extMat, matPath);
                    }
                    else
                    {
                        extMat.shader = sh;
                    }

                    if (!string.IsNullOrWhiteSpace(baseMapPath))
                    {
                        var baseTex = AssetDatabase.LoadAssetAtPath<Texture2D>(baseMapPath);
                        if (baseTex != null)
                        {
                            if (extMat.HasProperty("_BaseMap")) extMat.SetTexture("_BaseMap", baseTex);
                            if (extMat.HasProperty("_MainTex")) extMat.SetTexture("_MainTex", baseTex);
                        }
                    }
                    if (!string.IsNullOrWhiteSpace(normalMapPath))
                    {
                        var nrmTex = AssetDatabase.LoadAssetAtPath<Texture2D>(normalMapPath);
                        if (nrmTex != null && extMat.HasProperty("_BumpMap"))
                        {
                            extMat.SetTexture("_BumpMap", nrmTex);
                            extMat.EnableKeyword("_NORMALMAP");
                        }
                    }
                    if (extMat.HasProperty("_Smoothness")) extMat.SetFloat("_Smoothness", 0.25f);
                    if (extMat.HasProperty("_BaseColor")) extMat.SetColor("_BaseColor", Color.white);
                    EditorUtility.SetDirty(extMat);
                    AssetDatabase.SaveAssets();
                }

                // 3. Configure FBX as Humanoid + CreateFromThisModel + external material remap
                ConfigureCharacterFbxImport(fbxPath);
                var importer = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
                if (importer == null)
                    throw new InvalidOperationException($"ModelImporter not found for {fbxPath}");

                if (extMat != null)
                {
                    string targetSlotName = !string.IsNullOrWhiteSpace(remapMatName)
                        ? remapMatName
                        : Path.GetFileNameWithoutExtension(matPath);
                    importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), targetSlotName), extMat);
                    importer.SaveAndReimport();
                }

                // 4. Verify Avatar & Humanoid bone mapping
                Avatar avatar = null;
                foreach (var obj in AssetDatabase.LoadAllAssetsAtPath(fbxPath))
                {
                    if (obj is Avatar av) { avatar = av; break; }
                }

                GameObject fbxGo = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
                if (fbxGo == null)
                    throw new InvalidOperationException($"Failed to load FBX GameObject: {fbxPath}");

                GameObject tempInst = (GameObject)PrefabUtility.InstantiatePrefab(fbxGo);
                int mappedCount = 0;
                var missingReq = new List<string>();
                int matsTotal = 0, matsWithTex = 0, errShaders = 0;
                bool allFourBones = true;

                try
                {
                    var anim = tempInst.GetComponent<Animator>();
                    if (anim == null) anim = tempInst.AddComponent<Animator>();
                    if (avatar != null) anim.avatar = avatar;

                    var reqBones = new[]
                    {
                        HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest,
                        HumanBodyBones.Neck, HumanBodyBones.Head,
                        HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand,
                        HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand,
                        HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot,
                        HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot,
                    };

                    if (anim.avatar != null && anim.avatar.isHuman)
                    {
                        foreach (HumanBodyBones hb in Enum.GetValues(typeof(HumanBodyBones)))
                        {
                            if (hb == HumanBodyBones.LastBone) continue;
                            if (anim.GetBoneTransform(hb) != null) mappedCount++;
                        }
                        foreach (var rb in reqBones)
                        {
                            if (anim.GetBoneTransform(rb) == null) missingReq.Add(rb.ToString());
                        }
                    }
                    else
                    {
                        foreach (var rb in reqBones) missingReq.Add(rb.ToString());
                    }

                    var smrs = tempInst.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                    var seenMats = new HashSet<Material>();
                    foreach (var smr in smrs)
                    {
                        smr.quality = SkinQuality.Bone4;
                        if (extMat != null)
                        {
                            var ms = smr.sharedMaterials;
                            for (int i = 0; i < ms.Length; i++) ms[i] = extMat;
                            smr.sharedMaterials = ms;
                        }
                        if (smr.quality != SkinQuality.Bone4) allFourBones = false;
                        foreach (var m in smr.sharedMaterials)
                        {
                            if (m == null || !seenMats.Add(m)) continue;
                            matsTotal++;
                            if (m.shader == null || m.shader.name == "Hidden/InternalErrorShader") errShaders++;
                            if ((m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap") != null) ||
                                (m.HasProperty("_MainTex") && m.GetTexture("_MainTex") != null))
                                matsWithTex++;
                        }
                    }

                    // 5. Save ready-to-use Prefab
                    if (!string.IsNullOrWhiteSpace(prefabPath))
                    {
                        EnsureAssetFolderExists(Path.GetDirectoryName(prefabPath)?.Replace("\\", "/"));
                        PrefabUtility.SaveAsPrefabAsset(tempInst, prefabPath);
                    }
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(tempInst);
                }

                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

                bool isValid = avatar != null && avatar.isValid;
                bool isHuman = avatar != null && avatar.isHuman;
                string missingJson = "[" + string.Join(",", missingReq.ConvertAll(s => $"\"{s}\"")) + "]";
                string json = "{"
                    + $"\"fbx_path\":\"{fbxPath}\","
                    + $"\"mat_path\":\"{matPath}\","
                    + $"\"prefab_path\":\"{prefabPath}\","
                    + $"\"avatar_name\":\"{(avatar != null ? avatar.name : "NONE")}\","
                    + $"\"avatar_valid\":{(isValid ? "true" : "false")},"
                    + $"\"avatar_human\":{(isHuman ? "true" : "false")},"
                    + $"\"mapped_bones\":{mappedCount},"
                    + $"\"missing_required_bones\":{missingJson},"
                    + $"\"mats_with_tex\":{matsWithTex},"
                    + $"\"mats_total\":{matsTotal},"
                    + $"\"err_shaders\":{errShaders},"
                    + $"\"skin_quality_4bone\":{(allFourBones ? "true" : "false")}"
                    + "}";
                Debug.Log("HUMANOID_SETUP_DIAG: " + json);
                Debug.Log("RESULT_JSON:" + json);

                if (!isValid || !isHuman || missingReq.Count > 0 || errShaders > 0 || matsWithTex < matsTotal)
                {
                    Debug.LogError($"HUMANOID_SETUP_ERROR: valid={isValid} human={isHuman} missing={missingReq.Count} mats={matsWithTex}/{matsTotal} errShaders={errShaders}");
                    EditorApplication.Exit(1);
                }
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("HUMANOID_SETUP_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }

        /// <summary>
        /// Reusable GPU batchmode capture comparing Before vs After textures on any Humanoid character prefab
        /// under URP studio lighting (2x2 Front/Back close-up compare + 4-panel After multi-angle strip).
        /// </summary>
        public static void CaptureCharacterTextureCompareBatch()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string prefabPath = GetBatchArg(args, "-prefabPath", "Assets/GameCharacters/SuperheroMale/Superhero_Male_HeadlessNoShorts_v02.prefab");
                string matPath = GetBatchArg(args, "-matPath", "Assets/GameCharacters/SuperheroMale/Materials/MI_Superhero_Male.mat");
                string beforeBase = GetBatchArg(args, "-beforeBaseMap", "");
                string beforeNrm = GetBatchArg(args, "-beforeNormalMap", "");
                string afterBase = GetBatchArg(args, "-afterBaseMap", "");
                string afterNrm = GetBatchArg(args, "-afterNormalMap", "");
                string outCompare = GetBatchArg(args, "-outComparePng", "../work_unity/previews/character_tex_compare.png");
                string outMulti = GetBatchArg(args, "-outMultiPng", "../work_unity/previews/character_tex_multiview.png");
                float focusYFrac = float.TryParse(GetBatchArg(args, "-focusYFrac", "0.60"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float fy) ? fy : 0.60f;

                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
                if (prefab == null || mat == null)
                    throw new InvalidOperationException($"Missing prefab ({prefabPath}) or material ({matPath}).");

                Texture origBase = mat.HasProperty("_BaseMap") ? mat.GetTexture("_BaseMap") : null;
                Texture origMain = mat.HasProperty("_MainTex") ? mat.GetTexture("_MainTex") : null;
                Texture origBump = mat.HasProperty("_BumpMap") ? mat.GetTexture("_BumpMap") : null;
                Texture2D texBeforeBase = !string.IsNullOrEmpty(beforeBase) ? AssetDatabase.LoadAssetAtPath<Texture2D>(beforeBase) : origBase as Texture2D;
                Texture2D texBeforeNrm = !string.IsNullOrEmpty(beforeNrm) ? AssetDatabase.LoadAssetAtPath<Texture2D>(beforeNrm) : origBump as Texture2D;
                Texture2D texAfterBase = !string.IsNullOrEmpty(afterBase) ? AssetDatabase.LoadAssetAtPath<Texture2D>(afterBase) : origBase as Texture2D;
                Texture2D texAfterNrm = !string.IsNullOrEmpty(afterNrm) ? AssetDatabase.LoadAssetAtPath<Texture2D>(afterNrm) : origBump as Texture2D;
                if (texBeforeBase == null || texAfterBase == null)
                    throw new InvalidOperationException("Before or After BaseMap texture could not be loaded.");

                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
                RenderSettings.ambientLight = new Color(0.28f, 0.27f, 0.29f, 1f);

                GameObject inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                inst.transform.position = Vector3.zero;
                inst.transform.rotation = Quaternion.identity;

                var smrs = inst.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                Bounds wb = new Bounds(Vector3.zero, Vector3.zero);
                bool hasBounds = false;
                foreach (var smr in smrs)
                {
                    smr.forceMatrixRecalculationPerRender = true;
                    smr.updateWhenOffscreen = true;
                    smr.quality = SkinQuality.Bone4;
                    var b = smr.bounds;
                    if (!hasBounds) { wb = b; hasBounds = true; } else wb.Encapsulate(b);
                }

                // Determine anatomical front direction from Left/Right UpperLeg (falls back to +Z)
                Vector3 frontDir = Vector3.forward;
                var anim = inst.GetComponentInChildren<Animator>();
                if (anim != null && anim.isHuman)
                {
                    var lu = anim.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
                    var ru = anim.GetBoneTransform(HumanBodyBones.RightUpperLeg);
                    if (lu != null && ru != null)
                    {
                        Vector3 lr = ru.position - lu.position;
                        lr.y = 0f;
                        if (lr.sqrMagnitude > 1e-5f)
                            frontDir = Vector3.Cross(lr.normalized, Vector3.up).normalized;
                    }
                }
                Vector3 rightDir = Vector3.Cross(Vector3.up, frontDir).normalized;

                // Create 3-point studio lighting (angled grazing lights to reveal any bump/step honestly)
                void AddDirLight(string name, Vector3 dir, float intensity, Color col)
                {
                    var go = new GameObject(name);
                    var l = go.AddComponent<Light>();
                    l.type = LightType.Directional;
                    l.intensity = intensity;
                    l.color = col;
                    l.shadows = LightShadows.None;
                    go.transform.rotation = Quaternion.LookRotation(dir.normalized, Vector3.up);
                }
                AddDirLight("KeyFront", (-frontDir * 0.78f - rightDir * 0.45f - Vector3.up * 0.42f), 1.35f, new Color(1.0f, 0.98f, 0.95f));
                AddDirLight("FillFront", (-frontDir * 0.55f + rightDir * 0.72f - Vector3.up * 0.15f), 0.55f, new Color(0.90f, 0.94f, 1.0f));
                AddDirLight("KeyBack", (frontDir * 0.78f + rightDir * 0.45f - Vector3.up * 0.42f), 1.25f, new Color(1.0f, 0.98f, 0.95f));

                int tileW = 720, tileH = 720;
                var camGo = new GameObject("__CharCompareCam");
                var cam = camGo.AddComponent<Camera>();
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.14f, 0.15f, 0.18f, 1f);
                cam.fieldOfView = 28f;
                cam.nearClipPlane = 0.05f;
                cam.farClipPlane = 20f;
                var rt = new RenderTexture(tileW, tileH, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                cam.targetTexture = rt;

                bool prevAsync = ShaderUtil.allowAsyncCompilation;
                try
                {
                    ShaderUtil.allowAsyncCompilation = false;
                    void SetMatTex(Texture2D bm, Texture2D nm)
                    {
                        if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", bm);
                        if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", bm);
                        if (nm != null && mat.HasProperty("_BumpMap")) { mat.SetTexture("_BumpMap", nm); mat.EnableKeyword("_NORMALMAP"); }
                    }

                    Texture2D RenderView(Vector3 target, Vector3 dirFromTarget, float dist)
                    {
                        cam.transform.position = target + dirFromTarget.normalized * dist;
                        cam.transform.LookAt(target, Vector3.up);
                        cam.Render();
                        GL.Flush();
                        RenderTexture.active = rt;
                        var t = new Texture2D(tileW, tileH, TextureFormat.RGBA32, false, false);
                        t.ReadPixels(new Rect(0, 0, tileW, tileH), 0, 0);
                        t.Apply();
                        RenderTexture.active = null;
                        return t;
                    }

                    Vector3 focusCenter = new Vector3(wb.center.x, wb.min.y + wb.size.y * focusYFrac, wb.center.z);
                    Vector3 fullCenter = wb.center;
                    float closeDist = Mathf.Max(0.85f, wb.size.y * 0.82f);
                    float fullDist = Mathf.Max(2.0f, wb.size.y * 2.15f);

                    // Warm-up render
                    SetMatTex(texBeforeBase, texBeforeNrm);
                    cam.transform.position = focusCenter + frontDir * closeDist;
                    cam.transform.LookAt(focusCenter, Vector3.up);
                    cam.Render();
                    GL.Flush();

                    // Capture BEFORE (v01) front & back close-ups
                    var tBefFront = RenderView(focusCenter, frontDir + Vector3.up * 0.04f, closeDist);
                    var tBefBack = RenderView(focusCenter, -frontDir + Vector3.up * 0.04f, closeDist);

                    // Capture AFTER (v02) front, back, front-3/4, side, and full body
                    SetMatTex(texAfterBase, texAfterNrm);
                    var tAftFront = RenderView(focusCenter, frontDir + Vector3.up * 0.04f, closeDist);
                    var tAftBack = RenderView(focusCenter, -frontDir + Vector3.up * 0.04f, closeDist);
                    var tAftFull = RenderView(fullCenter, frontDir * 0.96f + rightDir * 0.28f + Vector3.up * 0.05f, fullDist);
                    var tAftFront34 = RenderView(focusCenter, frontDir * 0.78f + rightDir * 0.62f + Vector3.up * 0.05f, closeDist);
                    var tAftSide = RenderView(focusCenter, rightDir + Vector3.up * 0.04f, closeDist);

                    // Compute rendered pixel metrics (mean luma & Before vs After RMS diff on front/back)
                    float MeanLuma(Color32[] px)
                    {
                        double s = 0;
                        for (int i = 0; i < px.Length; i++) s += (0.299 * px[i].r + 0.587 * px[i].g + 0.114 * px[i].b) / 255.0;
                        return (float)(s / px.Length);
                    }
                    float MeanDiff(Color32[] a, Color32[] b)
                    {
                        double s = 0; int cnt = 0;
                        for (int i = 0; i < a.Length; i++)
                        {
                            double d = Math.Abs(a[i].r - b[i].r) + Math.Abs(a[i].g - b[i].g) + Math.Abs(a[i].b - b[i].b);
                            if (d > 2.0) { s += d / 3.0; cnt++; }
                        }
                        return cnt > 0 ? (float)(s / cnt) : 0f;
                    }

                    var cBefF = tBefFront.GetPixels32();
                    var cAftF = tAftFront.GetPixels32();
                    var cBefB = tBefBack.GetPixels32();
                    var cAftB = tAftBack.GetPixels32();

                    // Save 2x2 Compare PNG (Top: Front Before|After, Bottom: Back Before|After)
                    string absCompare = Path.GetFullPath(Path.Combine(Application.dataPath, "..", outCompare));
                    Directory.CreateDirectory(Path.GetDirectoryName(absCompare));
                    var grid = new Texture2D(tileW * 2, tileH * 2, TextureFormat.RGBA32, false, false);
                    grid.SetPixels32(0, tileH, tileW, tileH, cBefF);
                    grid.SetPixels32(tileW, tileH, tileW, tileH, cAftF);
                    grid.SetPixels32(0, 0, tileW, tileH, cBefB);
                    grid.SetPixels32(tileW, 0, tileW, tileH, cAftB);
                    grid.Apply();
                    File.WriteAllBytes(absCompare, grid.EncodeToPNG());

                    // Save 4x1 Multi-view PNG (Full | Front34 | Side | Back)
                    string absMulti = Path.GetFullPath(Path.Combine(Application.dataPath, "..", outMulti));
                    Directory.CreateDirectory(Path.GetDirectoryName(absMulti));
                    var strip = new Texture2D(tileW * 4, tileH, TextureFormat.RGBA32, false, false);
                    strip.SetPixels32(0, 0, tileW, tileH, tAftFull.GetPixels32());
                    strip.SetPixels32(tileW, 0, tileW, tileH, tAftFront34.GetPixels32());
                    strip.SetPixels32(tileW * 2, 0, tileW, tileH, tAftSide.GetPixels32());
                    strip.SetPixels32(tileW * 3, 0, tileW, tileH, cAftB);
                    strip.Apply();
                    File.WriteAllBytes(absMulti, strip.EncodeToPNG());

                    string inv(float v) => v.ToString("F3", System.Globalization.CultureInfo.InvariantCulture);
                    string json = "{"
                        + $"\"status\":\"ok\","
                        + $"\"compare_png\":\"{absCompare.Replace("\\", "/")}\","
                        + $"\"multiview_png\":\"{absMulti.Replace("\\", "/")}\","
                        + $"\"compare_bytes\":{new FileInfo(absCompare).Length},"
                        + $"\"multiview_bytes\":{new FileInfo(absMulti).Length},"
                        + $"\"luma_before_front\":{inv(MeanLuma(cBefF))},"
                        + $"\"luma_after_front\":{inv(MeanLuma(cAftF))},"
                        + $"\"luma_after_back\":{inv(MeanLuma(cAftB))},"
                        + $"\"changed_px_mean_diff_front\":{inv(MeanDiff(cBefF, cAftF))},"
                        + $"\"changed_px_mean_diff_back\":{inv(MeanDiff(cBefB, cAftB))}"
                        + "}";
                    Debug.Log("CHAR_TEX_COMPARE_DIAG: " + json);
                    Debug.Log("RESULT_JSON:" + json);

                    UnityEngine.Object.DestroyImmediate(tBefFront);
                    UnityEngine.Object.DestroyImmediate(tBefBack);
                    UnityEngine.Object.DestroyImmediate(tAftFront);
                    UnityEngine.Object.DestroyImmediate(tAftBack);
                    UnityEngine.Object.DestroyImmediate(tAftFull);
                    UnityEngine.Object.DestroyImmediate(tAftFront34);
                    UnityEngine.Object.DestroyImmediate(tAftSide);
                    UnityEngine.Object.DestroyImmediate(grid);
                    UnityEngine.Object.DestroyImmediate(strip);
                }
                finally
                {
                    ShaderUtil.allowAsyncCompilation = prevAsync;
                    if (mat.HasProperty("_BaseMap") && origBase != null) mat.SetTexture("_BaseMap", origBase);
                    if (mat.HasProperty("_MainTex") && origMain != null) mat.SetTexture("_MainTex", origMain);
                    if (mat.HasProperty("_BumpMap") && origBump != null) mat.SetTexture("_BumpMap", origBump);
                    cam.targetTexture = null;
                    rt.Release();
                    UnityEngine.Object.DestroyImmediate(rt);
                    UnityEngine.Object.DestroyImmediate(camGo);
                    UnityEngine.Object.DestroyImmediate(inst);
                }

                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("CHAR_TEX_COMPARE_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }

        private static readonly (string Name, float Weight)[] MilltinaBaseFaceBlendShapes = new[]
        {
            ("eye_position_down", 100.0f),
            ("eye_size_wide", 14.4f),
            ("eye_size_top_wide", 15.0f),
            ("mouth_\u03c9_1", 20.8f),
            ("mouth_position_up", 32.5f),
            ("option_contour_small", 100.0f),
            ("option_morph_maru", 18.1f),
            ("option_jaw_short", 100.0f),
            ("option_face_up", 100.0f),
            ("option_face_otona", 100.0f),
            ("option_nose_down", 100.0f),
        };

        public static SkinnedMeshRenderer FindMilltinaFaceSmr(GameObject root)
        {
            if (root == null) return null;
            foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr != null && smr.sharedMesh != null && smr.sharedMesh.blendShapeCount > 500
                    && (string.Equals(smr.gameObject.name, "Face", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(smr.gameObject.name, "Body", StringComparison.OrdinalIgnoreCase)))
                {
                    if (smr.sharedMesh.GetBlendShapeIndex("option_face_otona") >= 0)
                        return smr;
                }
            }
            return null;
        }

        public static int ApplyMilltinaBaseFaceBlendShapes(GameObject root)
        {
            var faceSmr = FindMilltinaFaceSmr(root);
            if (faceSmr == null || faceSmr.sharedMesh == null)
                throw new InvalidOperationException($"Milltina Face SkinnedMeshRenderer not found under '{root?.name}'.");

            int applied = 0;
            foreach (var entry in MilltinaBaseFaceBlendShapes)
            {
                int idx = faceSmr.sharedMesh.GetBlendShapeIndex(entry.Name);
                if (idx < 0)
                    throw new InvalidOperationException($"BlendShape '{entry.Name}' not found on '{faceSmr.name}'.");
                faceSmr.SetBlendShapeWeight(idx, entry.Weight);
                applied++;
            }
            return applied;
        }

        /// <summary>
        /// Applies canonical base face BlendShapes cleanly to Milltina_Base.prefab and verifies inheritance
        /// across all 3 body variants, MilltinaPlayableScene, and CharacterFaceExpressionController modes.
        /// </summary>
        public static void ApplyMilltinaBaseFaceBlendShapesBatch()
        {
            try
            {
                const string basePrefabPath = DefaultMilltinaOutputDir + "/Milltina_Base.prefab";
                string[] variantPaths = new[]
                {
                    basePrefabPath,
                    DefaultMilltinaOutputDir + "/Milltina_NoBra_Big100_Cow0.prefab",
                    DefaultMilltinaOutputDir + "/Milltina_NoBra_Big100_Cow100.prefab",
                    DefaultMilltinaOutputDir + "/Milltina_NoBra_Big100_Cow100_PlusXL.prefab",
                };

                // 1. Apply exact 11 base face BlendShapes cleanly to Milltina_Base.prefab
                GameObject contents = PrefabUtility.LoadPrefabContents(basePrefabPath);
                int appliedCount;
                try
                {
                    appliedCount = ApplyMilltinaBaseFaceBlendShapes(contents);
                    PrefabUtility.SaveAsPrefabAsset(contents, basePrefabPath);
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(contents);
                }
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

                // 2. Verify inheritance on Base + all 3 body variant prefabs
                float maxPrefabErr = 0f;
                int prefabsVerified = 0;
                foreach (string vp in variantPaths)
                {
                    var pf = AssetDatabase.LoadAssetAtPath<GameObject>(vp);
                    if (pf == null) throw new InvalidOperationException($"Prefab missing: {vp}");
                    var inst = (GameObject)PrefabUtility.InstantiatePrefab(pf);
                    try
                    {
                        var smr = FindMilltinaFaceSmr(inst);
                        if (smr == null) throw new InvalidOperationException($"Face SMR missing on {vp}");
                        foreach (var e in MilltinaBaseFaceBlendShapes)
                        {
                            int idx = smr.sharedMesh.GetBlendShapeIndex(e.Name);
                            float got = smr.GetBlendShapeWeight(idx);
                            maxPrefabErr = Mathf.Max(maxPrefabErr, Mathf.Abs(got - e.Weight));
                        }
                        prefabsVerified++;
                    }
                    finally
                    {
                        UnityEngine.Object.DestroyImmediate(inst);
                    }
                }

                // 3. Verify MilltinaPlayableScene + zero overwrite across CharacterFaceExpressionController modes
                EditorSceneManager.OpenScene("Assets/Scenes/MilltinaPlayableScene.unity", OpenSceneMode.Single);
                var exprCtrl = UnityEngine.Object.FindFirstObjectByType<VRGame.Lipsync.CharacterFaceExpressionController>(FindObjectsInactive.Include);
                if (exprCtrl == null)
                    throw new InvalidOperationException("CharacterFaceExpressionController not found in MilltinaPlayableScene.");

                var sceneFace = FindMilltinaFaceSmr(exprCtrl.gameObject);
                if (sceneFace == null)
                    throw new InvalidOperationException("Face SMR not found under scene Milltina.");

                float MeasureMaxErr(SkinnedMeshRenderer smr)
                {
                    float err = 0f;
                    foreach (var e in MilltinaBaseFaceBlendShapes)
                    {
                        int idx = smr.sharedMesh.GetBlendShapeIndex(e.Name);
                        err = Mathf.Max(err, Mathf.Abs(smr.GetBlendShapeWeight(idx) - e.Weight));
                    }
                    return err;
                }

                float sceneRestErr = MeasureMaxErr(sceneFace);
                float maxExprErr = sceneRestErr;
                exprCtrl.EnsureInitialized(forceRebuild: true);
                exprCtrl.ResetAllManagedBlendShapes();
                maxExprErr = Mathf.Max(maxExprErr, MeasureMaxErr(sceneFace));

                foreach (var mode in new[] { VRGame.Lipsync.ExpressionSceneMode.Normal, VRGame.Lipsync.ExpressionSceneMode.NSeries })
                {
                    foreach (bool excited in new[] { false, true })
                    {
                        exprCtrl.SetSceneMode(mode, resetExcitedFlag: false);
                        exprCtrl.SetExcitedFlag(excited);
                        exprCtrl.SnapExpressionImmediate();
                        maxExprErr = Mathf.Max(maxExprErr, MeasureMaxErr(sceneFace));
                    }
                }

                bool ok = appliedCount == MilltinaBaseFaceBlendShapes.Length
                    && prefabsVerified == variantPaths.Length
                    && maxPrefabErr < 0.01f
                    && maxExprErr < 0.01f;

                string inv(float v) => v.ToString("F4", System.Globalization.CultureInfo.InvariantCulture);
                string json = "{"
                    + $"\"ok\":{(ok ? "true" : "false")},"
                    + $"\"applied_shapes\":{appliedCount},"
                    + $"\"prefabs_verified\":{prefabsVerified},"
                    + $"\"max_prefab_err\":{inv(maxPrefabErr)},"
                    + $"\"scene_rest_err\":{inv(sceneRestErr)},"
                    + $"\"max_expr_drift\":{inv(maxExprErr)}"
                    + "}";
                Debug.Log("BASE_FACE_DIAG: " + json);
                Debug.Log("RESULT_JSON:" + json);

                if (!ok) EditorApplication.Exit(1);
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("BASE_FACE_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }
    }
}
