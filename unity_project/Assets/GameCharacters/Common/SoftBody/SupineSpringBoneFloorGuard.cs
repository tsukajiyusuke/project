using System.Collections.Generic;
using UnityEngine;
using VRM;

namespace VRGame.SoftBody
{
    /// <summary>
    /// Reusable runtime &amp; batchmode helper that attaches a world-space horizontal floor collider
    /// (large-radius VRMSpringBoneColliderGroup sphere whose apex forms a flat plane at y = floorSurfaceY)
    /// to non-breast VRMSpringBone groups (hair, twin-tails, ribbons, ears, tail) so supine postures
    /// rest naturally on top of the floor with ZERO ground penetration.
    /// </summary>
    public static class SupineSpringBoneFloorGuard
    {
        private static int _activeGuardCount;
        public static bool IsActive => _activeGuardCount > 0;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _activeGuardCount = 0;
        }

        public struct SavedSpringParams
        {
            public VRMSpringBoneColliderGroup[] ColliderGroups;
            public List<Transform> RootBones;
            public float StiffnessForce;
            public float DragForce;
            public float GravityPower;
            public Vector3 GravityDir;
            public float HitRadius;
        }

        public struct Handle
        {
            public GameObject CharacterRoot;
            public GameObject FloorColliderGo;
            public GameObject DefaultHairBedColliderGo;
            public VRMSpringBone TempDefaultSideSpring;
            public Dictionary<VRMSpringBone, SavedSpringParams> SavedParams;
            public Dictionary<Transform, Vector3> SavedLocalPositions;
        }

        /// <summary>
        /// Attaches a gentle bed-surface floor collider (large sphere of radius <paramref name="sphereRadius"/>
        /// whose top sits at y = <paramref name="floorSurfaceY"/>, strictly BELOW supine hair roots so roots are
        /// never ejected forward/upward) to all non-breast VRMSpringBone components on <paramref name="characterRoot"/>,
        /// and softens standing hair stiffness so hair relaxes naturally downward with gravity onto the bed.
        /// Default Milltina hairstyle chains are tuned cleanly for Supine:
        ///   - Center front bangs (Front hair.001..003) keep firm forehead stiffness so bangs never clip into the skull.
        ///   - Side locks (Front hair3_L/R.001..004) are temporarily split onto a bed-draping spring resting on the duvet.
        ///   - Twin tails + ribbons lift gently to mattress level and rest on top of the duvet with zero bed clipping.
        /// Kiriha hairstyles (preset 1..3) stay bit-identical.
        /// Call <see cref="Detach"/> to restore exact original spring parameters and root positions.
        /// </summary>
        public static Handle Attach(
            GameObject characterRoot,
            Vector3 horizontalCenterWorld,
            float floorSurfaceY = -0.014f,
            float sphereRadius = 25.0f,
            float maxHairStiffness = 0.45f,
            float minHairGravity = 0.76f)
        {
            var handle = new Handle
            {
                CharacterRoot = characterRoot,
                FloorColliderGo = null,
                DefaultHairBedColliderGo = null,
                TempDefaultSideSpring = null,
                SavedParams = new Dictionary<VRMSpringBone, SavedSpringParams>(),
                SavedLocalPositions = new Dictionary<Transform, Vector3>()
            };
            if (characterRoot == null) return handle;

            var springs = characterRoot.GetComponentsInChildren<VRMSpringBone>(true);
            if (springs == null || springs.Length == 0) return handle;

            // Restore any active non-Supine posture hair overrides (AllFours/Kneel/Lap) to prefab baseline
            // before snapshotting SavedSpringParams, since callers ([11435]/[11500]) run before LateDriver ([11800]).
            var lateDriver = characterRoot.GetComponentInChildren<VrmSpringBoneLateDriver>(true);
            if (lateDriver != null)
                lateDriver.RestorePostureHairOverrides();

            var floorGo = new GameObject("Supine_SpringBoneFloorCollider");
            floorGo.transform.position = new Vector3(
                horizontalCenterWorld.x,
                floorSurfaceY - sphereRadius,
                horizontalCenterWorld.z);
            floorGo.transform.rotation = Quaternion.identity;
            floorGo.transform.localScale = Vector3.one;

            var cgFloor = floorGo.AddComponent<VRMSpringBoneColliderGroup>();
            cgFloor.Colliders = new[]
            {
                new VRMSpringBoneColliderGroup.SphereCollider
                {
                    Offset = Vector3.zero,
                    Radius = sphereRadius
                }
            };

            // Dedicated bed-top collider for Default Milltina twin tails & ribbons (hitRadius=0.030m):
            // Collider top at floorSurfaceY + 0.034m (+0.020m) rests twin-tail bone centers at y ≈ +0.046..+0.050m
            // so the full ~25mm strand radius clears the +0.022m duvet fold cleanly without floating.
            float defaultBedTopY = floorSurfaceY + 0.034f;
            var defaultBedGo = new GameObject("Supine_DefaultHairBedCollider");
            defaultBedGo.transform.position = new Vector3(
                horizontalCenterWorld.x,
                defaultBedTopY - sphereRadius,
                horizontalCenterWorld.z);
            defaultBedGo.transform.rotation = Quaternion.identity;
            defaultBedGo.transform.localScale = Vector3.one;

            var cgDefaultBedTop = defaultBedGo.AddComponent<VRMSpringBoneColliderGroup>();
            cgDefaultBedTop.Colliders = new[]
            {
                new VRMSpringBoneColliderGroup.SphereCollider
                {
                    Offset = Vector3.zero,
                    Radius = sphereRadius
                }
            };

            // Dedicated bed-top collider for Default Milltina side hair (Front hair3_L/R, hitRadius=0.008m to stay
            // compatible with HairCollider_Head): collider top at defaultBedTopY + 0.010m (+0.030m) rests side lock
            // bone centers cleanly at y ≈ +0.038m so the full strand width sits above the +0.022m duvet fold!
            var cgDefaultSideBedTop = defaultBedGo.AddComponent<VRMSpringBoneColliderGroup>();
            cgDefaultSideBedTop.Colliders = new[]
            {
                new VRMSpringBoneColliderGroup.SphereCollider
                {
                    Offset = new Vector3(0f, 0.010f, 0f),
                    Radius = sphereRadius
                }
            };

            // Guide supine hair downward (-Y) with a moderate pull toward the shoulders (+Z, ~14 deg)
            // targeting a balanced ~3.5/10 upward spread between loose gravity drape (10) and tight pull (1).
            Vector3 supineGravityDir = (characterRoot.transform.forward * 0.245f + Vector3.down * 0.970f).normalized;
            // Default center bangs: gentle shoulder-ward (+Z) pull, ZERO -Y pull into the forehead.
            Vector3 defaultFrontGravityDir = (characterRoot.transform.forward * 0.92f + Vector3.up * 0.39f).normalized;
            // Default side locks: natural drape along cheeks toward shoulders (+Z) resting on the bed-top collider.
            Vector3 defaultSideGravityDir = (characterRoot.transform.forward * 0.58f + Vector3.down * 0.815f).normalized;
            // Default twin tails: smooth horizontal-leaning drape along the bed surface toward shoulders (+Z).
            Vector3 defaultTwinTailGravityDir = (characterRoot.transform.forward * 0.62f + Vector3.down * 0.785f).normalized;

            // Lift Default twin-tail + ribbon roots in Head-local space (frame-independent: in Supine Head.fwd≈(0,+0.702,-0.712)
            // and Head.up≈(0,-0.712,-0.702), so Head-local (0,-0.712,+0.702) == exact World +Y and (±1,0,0) == World ±X).
            // Lifts twin-tail & ribbon roots +52mm in World +Y and +18mm outward ±X so they emerge cleanly at mattress level!
            string[] twinAndRibbonRoots =
            {
                "twin tail1_L.001", "twin tail2_L.001",
                "Twin tail ribbonA1_L.001", "Twin tail ribbonA2_L.001",
                "Twin tail ribbonB1_L.001", "Twin tail ribbonB2_L.001",
                "twin tail1_R.001", "twin tail2_R.001",
                "Twin tail ribbonA1_R.001", "Twin tail ribbonA2_R.001",
                "Twin tail ribbonB1_R.001", "Twin tail ribbonB2_R.001"
            };
            var allTransforms = characterRoot.GetComponentsInChildren<Transform>(true);
            var nameToTransform = new Dictionary<string, Transform>(allTransforms.Length);
            for (int ti = 0; ti < allTransforms.Length; ti++)
            {
                if (allTransforms[ti] != null && !nameToTransform.ContainsKey(allTransforms[ti].name))
                    nameToTransform[allTransforms[ti].name] = allTransforms[ti];
            }
            for (int ri = 0; ri < twinAndRibbonRoots.Length; ri++)
            {
                string rName = twinAndRibbonRoots[ri];
                if (!nameToTransform.TryGetValue(rName, out Transform rt) || rt == null || rt.parent == null)
                    continue;
                handle.SavedLocalPositions[rt] = rt.localPosition;
                float signX = rName.IndexOf("_L.", System.StringComparison.Ordinal) >= 0 ? -1f : 1f;
                Vector3 headLocalDelta = new Vector3(0.018f * signX, -0.712f * 0.052f, 0.702f * 0.052f);
                rt.localPosition += headLocalDelta;
            }

            foreach (var sp in springs)
            {
                if (sp == null) continue;
                // Keep breast SoftBody spring proxy untouched!
                if (!string.IsNullOrEmpty(sp.m_comment) &&
                    sp.m_comment.IndexOf("Breast", System.StringComparison.OrdinalIgnoreCase) >= 0)
                    continue;

                var orig = sp.ColliderGroups;
                handle.SavedParams[sp] = new SavedSpringParams
                {
                    ColliderGroups = orig,
                    RootBones = sp.RootBones != null ? new List<Transform>(sp.RootBones) : null,
                    StiffnessForce = sp.m_stiffnessForce,
                    DragForce = sp.m_dragForce,
                    GravityPower = sp.m_gravityPower,
                    GravityDir = sp.m_gravityDir,
                    HitRadius = sp.m_hitRadius
                };

                bool isDefaultFrontBangs = string.Equals(sp.m_comment, "Hair_Front_Bangs", System.StringComparison.Ordinal);
                bool isDefaultTwinTails = string.Equals(sp.m_comment, "Hair_TwinTails", System.StringComparison.Ordinal);
                bool isDefaultRibbons = string.Equals(sp.m_comment, "CowEars_Ribbons_And_CowTail", System.StringComparison.Ordinal);

                var list = new List<VRMSpringBoneColliderGroup>();
                if (orig != null)
                {
                    for (int i = 0; i < orig.Length; i++)
                        if (orig[i] != null) list.Add(orig[i]);
                }

                if (isDefaultFrontBangs)
                {
                    // Separate center front bangs (Front hair.001) from side locks (Front hair3_L/R.001):
                    //  - Center bangs stay stiff on the forehead (zero head penetration!)
                    //  - Side locks drape naturally downward onto the bed-top collider (zero bed penetration, zero floating!)
                    var centerRoots = new List<Transform>(2);
                    var sideRoots = new List<Transform>(2);
                    if (sp.RootBones != null)
                    {
                        for (int r = 0; r < sp.RootBones.Count; r++)
                        {
                            Transform rb = sp.RootBones[r];
                            if (rb == null) continue;
                            if (rb.name.IndexOf("Front hair3_", System.StringComparison.OrdinalIgnoreCase) >= 0)
                                sideRoots.Add(rb);
                            else
                                centerRoots.Add(rb);
                        }
                    }

                    sp.RootBones = centerRoots;
                    sp.ColliderGroups = list.ToArray();
                    sp.m_stiffnessForce = Mathf.Max(sp.m_stiffnessForce, 1.65f);
                    sp.m_gravityPower = 0.04f;
                    sp.m_gravityDir = defaultFrontGravityDir;
                    sp.Setup(force: true);

                    if (sideRoots.Count > 0)
                    {
                        var sideSp = sp.gameObject.AddComponent<VRMSpringBone>();
                        sideSp.m_comment = "Supine_DefaultSideHair_Temp";
                        sideSp.m_stiffnessForce = 0.55f;
                        sideSp.m_dragForce = 0.28f;
                        sideSp.m_gravityPower = 0.60f;
                        sideSp.m_gravityDir = defaultSideGravityDir;
                        sideSp.m_hitRadius = 0.008f; // Matches HairCollider_Head rest clearance (no cheek/forehead ejection!)
                        sideSp.m_updateType = sp.m_updateType;
                        sideSp.RootBones = sideRoots;
                        var sideCols = new List<VRMSpringBoneColliderGroup>(list) { cgDefaultSideBedTop };
                        sideSp.ColliderGroups = sideCols.ToArray();
                        sideSp.Setup(force: true);
                        handle.TempDefaultSideSpring = sideSp;
                    }
                    continue;
                }

                if (isDefaultTwinTails)
                {
                    list.Add(cgDefaultBedTop);
                    sp.ColliderGroups = list.ToArray();
                    sp.m_stiffnessForce = 0.35f;
                    sp.m_gravityPower = 0.62f;
                    sp.m_gravityDir = defaultTwinTailGravityDir;
                    sp.m_hitRadius = 0.030f;
                    sp.Setup(force: true);
                    continue;
                }

                if (isDefaultRibbons)
                {
                    list.Add(cgDefaultBedTop);
                    sp.ColliderGroups = list.ToArray();
                    sp.Setup(force: true);
                    continue;
                }

                list.Add(cgFloor);
                sp.ColliderGroups = list.ToArray();

                bool isHairChain =
                    (!string.IsNullOrEmpty(sp.m_comment) && sp.m_comment.IndexOf("Hair", System.StringComparison.OrdinalIgnoreCase) >= 0) ||
                    sp.gameObject.name.IndexOf("Kiriha", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                    sp.gameObject.name.IndexOf("Hair", System.StringComparison.OrdinalIgnoreCase) >= 0;
                if (isHairChain)
                {
                    if (sp.m_stiffnessForce > maxHairStiffness)
                        sp.m_stiffnessForce = maxHairStiffness;
                    if (sp.m_gravityPower < minHairGravity)
                        sp.m_gravityPower = minHairGravity;
                    sp.m_gravityDir = supineGravityDir;
                }
            }

            if (lateDriver != null)
                lateDriver.RefreshSpringChains(forceSetup: true);

            handle.FloorColliderGo = floorGo;
            handle.DefaultHairBedColliderGo = defaultBedGo;
            _activeGuardCount++;
            return handle;
        }

        public static void Detach(Handle handle)
        {
            if (handle.TempDefaultSideSpring != null)
            {
                if (Application.isPlaying)
                    Object.Destroy(handle.TempDefaultSideSpring);
                else
                    Object.DestroyImmediate(handle.TempDefaultSideSpring);
            }
            if (handle.SavedLocalPositions != null)
            {
                foreach (var kv in handle.SavedLocalPositions)
                {
                    if (kv.Key != null)
                        kv.Key.localPosition = kv.Value;
                }
                handle.SavedLocalPositions.Clear();
            }
            if (handle.SavedParams != null)
            {
                foreach (var kv in handle.SavedParams)
                {
                    if (kv.Key == null) continue;
                    kv.Key.ColliderGroups = kv.Value.ColliderGroups;
                    if (kv.Value.RootBones != null)
                        kv.Key.RootBones = kv.Value.RootBones;
                    kv.Key.m_stiffnessForce = kv.Value.StiffnessForce;
                    kv.Key.m_dragForce = kv.Value.DragForce;
                    kv.Key.m_gravityPower = kv.Value.GravityPower;
                    kv.Key.m_gravityDir = kv.Value.GravityDir;
                    kv.Key.m_hitRadius = kv.Value.HitRadius;
                    kv.Key.Setup(force: true);
                }
                handle.SavedParams.Clear();
            }
            if (handle.DefaultHairBedColliderGo != null)
            {
                if (Application.isPlaying)
                    Object.Destroy(handle.DefaultHairBedColliderGo);
                else
                    Object.DestroyImmediate(handle.DefaultHairBedColliderGo);
            }
            if (handle.FloorColliderGo != null)
            {
                if (_activeGuardCount > 0) _activeGuardCount--;
                if (Application.isPlaying)
                    Object.Destroy(handle.FloorColliderGo);
                else
                    Object.DestroyImmediate(handle.FloorColliderGo);
            }
            if (handle.CharacterRoot != null)
            {
                var lateDriver = handle.CharacterRoot.GetComponentInChildren<VrmSpringBoneLateDriver>(true);
                if (lateDriver != null)
                    lateDriver.RefreshSpringChains(forceSetup: true);
            }
        }
    }
}
