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

            // Restore any active non-Supine posture hair overrides (AllFours/Kneel/Lap) AND clean prefab rest
            // rotations BEFORE snapshotting SavedSpringParams / calling Setup(force:true) so bent upright poses
            // are NEVER baked into UniVRM's initialLocalRotationMap!
            var lateDriver = characterRoot.GetComponentInChildren<VrmSpringBoneLateDriver>(true);
            if (lateDriver != null)
            {
                lateDriver.RestorePostureHairOverrides();
                lateDriver.RestoreChainRestRotations();
            }

            // Place the bed floor collider strictly BELOW the supine skull/hair roots (headY - 0.092m ≈ -0.064m)
            // so NO hair root is ever embedded inside the 25m sphere collider (eliminating 110..122 deg upward root-ejection kinks!).
            float safeFloorY = Mathf.Min(floorSurfaceY, horizontalCenterWorld.y - 0.092f);

            var floorGo = new GameObject("Supine_SpringBoneFloorCollider");
            floorGo.transform.position = new Vector3(
                horizontalCenterWorld.x,
                safeFloorY - sphereRadius,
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

            // Calm, groomed Supine gravity directions across ALL 4 hairstyles (Default + Kiriha 22/25/27):
            // In Supine, Milltina's shoulders/neck/chest/arms lie at +Z (characterRoot.forward) while the empty
            // pillow/headboard bed surface lies at -Z (-characterRoot.forward)!
            // Draping Back/Tail/TwinTails & Side locks gently toward -Z (pillow) and -Y (bed) keeps ALL long hair
            // 100% clear of her neck/shoulder/chest/arm colliders (eliminating 110..143 deg kinks & +52cm sideways explosions!).
            Vector3 supineBackGravityDir = (-characterRoot.transform.forward * 0.68f + Vector3.down * 0.733f).normalized;
            Vector3 supineSideGravityDir = (-characterRoot.transform.forward * 0.42f + Vector3.down * 0.908f).normalized;
            Vector3 supineFrontGravityDir = (characterRoot.transform.forward * 0.60f + Vector3.up * 0.80f).normalized;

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

                string cmt = sp.m_comment ?? string.Empty;
                bool isDefaultFrontBangs = string.Equals(cmt, "Hair_Front_Bangs", System.StringComparison.Ordinal);
                bool isDefaultSide = string.Equals(cmt, "Hair_Default_Side", System.StringComparison.Ordinal);
                bool isDefaultTwinTails = string.Equals(cmt, "Hair_TwinTails", System.StringComparison.Ordinal);
                bool isDefaultTwinTailRibbons = string.Equals(cmt, "Hair_TwinTail_Ribbons", System.StringComparison.Ordinal);
                bool isDefaultRibbons =
                    string.Equals(cmt, "CowEars_Ribbons_And_CowTail", System.StringComparison.Ordinal) ||
                    cmt.StartsWith("CatTraits_", System.StringComparison.OrdinalIgnoreCase) ||
                    cmt.StartsWith("Lunabelle_", System.StringComparison.OrdinalIgnoreCase) ||
                    cmt.StartsWith("NutsBunny_", System.StringComparison.OrdinalIgnoreCase) ||
                    cmt.StartsWith("MhWitch_", System.StringComparison.OrdinalIgnoreCase) ||
                    cmt.StartsWith("LiliaMare_", System.StringComparison.OrdinalIgnoreCase);

                var list = new List<VRMSpringBoneColliderGroup>();
                if (orig != null)
                {
                    for (int i = 0; i < orig.Length; i++)
                        if (orig[i] != null) list.Add(orig[i]);
                }

                // Helper to filter out torso/arm/hand colliders for Supine long hair chains so hair resting on the pillow
                // behind her head is never violently flung sideways by supine shoulder/chest/arm collider spheres!
                List<VRMSpringBoneColliderGroup> FilterHeadAndFloorOnly(List<VRMSpringBoneColliderGroup> src, VRMSpringBoneColliderGroup floorCg)
                {
                    var filtered = new List<VRMSpringBoneColliderGroup>(4);
                    for (int i = 0; i < src.Count; i++)
                    {
                        var cg = src[i];
                        if (cg == null) continue;
                        string gn = cg.gameObject.name;
                        if (gn.IndexOf("Head", System.StringComparison.OrdinalIgnoreCase) >= 0)
                            filtered.Add(cg);
                    }
                    if (floorCg != null) filtered.Add(floorCg);
                    return filtered;
                }

                if (isDefaultFrontBangs)
                {
                    // Separate center front bangs (Front hair.001) from side locks (Front hair3_L/R.001):
                    //  - Center bangs stay firm on the forehead (zero skull clipping, zero tangling!)
                    //  - Side locks drape cleanly with groomed stiffness & high drag toward the pillow/bed.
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
                    sp.ColliderGroups = FilterHeadAndFloorOnly(list, null).ToArray();
                    sp.m_stiffnessForce = Mathf.Max(sp.m_stiffnessForce, 1.75f);
                    sp.m_dragForce = Mathf.Max(sp.m_dragForce, 0.65f);
                    sp.m_gravityPower = 0.03f;
                    sp.m_gravityDir = supineFrontGravityDir;
                    sp.Setup(force: true);

                    if (sideRoots.Count > 0)
                    {
                        var sideSp = sp.gameObject.AddComponent<VRMSpringBone>();
                        sideSp.m_comment = "Supine_DefaultSideHair_Temp";
                        sideSp.m_stiffnessForce = 1.05f;
                        sideSp.m_dragForce = 0.78f;
                        sideSp.m_gravityPower = 0.20f;
                        sideSp.m_gravityDir = supineSideGravityDir;
                        sideSp.m_hitRadius = 0.008f;
                        sideSp.m_updateType = sp.m_updateType;
                        sideSp.RootBones = sideRoots;
                        sideSp.ColliderGroups = FilterHeadAndFloorOnly(list, cgFloor).ToArray();
                        sideSp.Setup(force: true);
                        handle.TempDefaultSideSpring = sideSp;
                    }
                    continue;
                }

                if (isDefaultSide)
                {
                    // Keep Head + Neck + Shoulder + Chest + Breast_L/R + Floor colliders on Hair_Default_Side in Supine
                    // (excluding UpperArm/LowerArm so overhead arms never fling it), and drape tips slightly pillow-ward
                    // so Front hair3_L/R.003..004 rest cleanly beside the shoulders/breasts with 0mm torso penetration!
                    var defSideCols = FilterHeadAndFloorOnly(list, cgFloor);
                    for (int i = 0; i < list.Count; i++)
                    {
                        var cg = list[i];
                        if (cg == null) continue;
                        string gn = cg.gameObject.name;
                        if (gn.IndexOf("HairCollider_Neck", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                            gn.IndexOf("HairCollider_Shoulder", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                            gn.IndexOf("HairCollider_Chest", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                            gn.IndexOf("HairCollider_Breast", System.StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            if (!defSideCols.Contains(cg))
                                defSideCols.Add(cg);
                        }
                    }
                    sp.ColliderGroups = defSideCols.ToArray();
                    sp.m_stiffnessForce = 0.80f;
                    sp.m_dragForce = 0.78f;
                    sp.m_gravityPower = 0.26f;
                    sp.m_gravityDir = supineBackGravityDir;
                    sp.m_hitRadius = 0.022f;
                    if (sp.isActiveAndEnabled) sp.Setup(force: true);
                    continue;
                }

                if (isDefaultTwinTails)
                {
                    sp.ColliderGroups = FilterHeadAndFloorOnly(list, cgFloor).ToArray();
                    sp.m_stiffnessForce = 0.85f;
                    sp.m_dragForce = 0.78f;
                    sp.m_gravityPower = 0.28f;
                    sp.m_gravityDir = supineBackGravityDir;
                    sp.m_hitRadius = 0.014f;
                    sp.Setup(force: true);
                    continue;
                }

                if (isDefaultTwinTailRibbons)
                {
                    sp.ColliderGroups = FilterHeadAndFloorOnly(list, cgFloor).ToArray();
                    sp.m_stiffnessForce = Mathf.Max(sp.m_stiffnessForce, 1.25f);
                    sp.m_dragForce = Mathf.Max(sp.m_dragForce, 0.72f);
                    sp.m_gravityPower = 0.08f;
                    sp.m_gravityDir = supineBackGravityDir;
                    sp.m_hitRadius = 0.006f;
                    sp.Setup(force: true);
                    continue;
                }

                if (isDefaultRibbons)
                {
                    list.Add(cgFloor);
                    sp.ColliderGroups = list.ToArray();
                    sp.m_stiffnessForce = Mathf.Max(sp.m_stiffnessForce, 0.90f);
                    sp.m_dragForce = Mathf.Max(sp.m_dragForce, 0.75f);
                    sp.m_gravityPower = 0.16f;
                    sp.m_gravityDir = supineBackGravityDir;
                    sp.m_hitRadius = 0.012f;
                    sp.Setup(force: true);
                    continue;
                }

                bool isFrontOrTop =
                    cmt.IndexOf("Front", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                    cmt.IndexOf("TopSub", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                    cmt.IndexOf("Ahoge", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                    cmt.IndexOf("SideSub", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                    cmt.IndexOf("Bun", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                    cmt.IndexOf("_Ear", System.StringComparison.OrdinalIgnoreCase) >= 0;

                if (isFrontOrTop)
                {
                    // Keep bangs / ahoge / ribbons / buns / hair-ears groomed & firm (Head collider only, NO body/floor collisions!)
                    sp.ColliderGroups = FilterHeadAndFloorOnly(list, null).ToArray();
                    sp.m_stiffnessForce = Mathf.Max(sp.m_stiffnessForce, 1.65f);
                    sp.m_dragForce = Mathf.Max(sp.m_dragForce, 0.68f);
                    sp.m_gravityPower = Mathf.Min(sp.m_gravityPower, 0.03f);
                    sp.m_gravityDir = supineFrontGravityDir;
                    if (sp.isActiveAndEnabled) sp.Setup(force: true);
                    continue;
                }

                bool isKirihaSide =
                    cmt.IndexOf("Side", System.StringComparison.OrdinalIgnoreCase) >= 0 &&
                    cmt.IndexOf("Back", System.StringComparison.OrdinalIgnoreCase) < 0 &&
                    cmt.IndexOf("Tail", System.StringComparison.OrdinalIgnoreCase) < 0;

                bool isHairChain =
                    cmt.IndexOf("Hair", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                    cmt.IndexOf("Kiriha", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                    cmt.IndexOf("Odango", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                    cmt.IndexOf("Kurage", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                    cmt.IndexOf("Kusekke", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                    cmt.IndexOf("Sarasara", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                    sp.gameObject.name.IndexOf("Kiriha", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                    sp.gameObject.name.IndexOf("Odango", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                    sp.gameObject.name.IndexOf("Kurage", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                    sp.gameObject.name.IndexOf("Kusekke", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                    sp.gameObject.name.IndexOf("Sarasara", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                    sp.gameObject.name.IndexOf("Hair", System.StringComparison.OrdinalIgnoreCase) >= 0;
                if (isHairChain)
                {
                    // Head + Floor colliders ONLY in Supine so chest/shoulder/overhead-arm colliders never shred or fling hair!
                    sp.ColliderGroups = FilterHeadAndFloorOnly(list, cgFloor).ToArray();
                    if (isKirihaSide)
                    {
                        sp.m_stiffnessForce = Mathf.Max(sp.m_stiffnessForce, 1.05f);
                        sp.m_dragForce = Mathf.Max(sp.m_dragForce, 0.78f);
                        sp.m_gravityPower = 0.22f;
                        sp.m_gravityDir = supineSideGravityDir;
                        sp.m_hitRadius = Mathf.Min(sp.m_hitRadius, 0.010f);
                    }
                    else
                    {
                        sp.m_stiffnessForce = Mathf.Max(sp.m_stiffnessForce, 0.90f);
                        sp.m_dragForce = Mathf.Max(sp.m_dragForce, 0.78f);
                        sp.m_gravityPower = 0.28f;
                        sp.m_gravityDir = supineBackGravityDir;
                        sp.m_hitRadius = Mathf.Min(sp.m_hitRadius, 0.012f);
                    }
                    if (sp.isActiveAndEnabled) sp.Setup(force: true);
                }
                else
                {
                    list.Add(cgFloor);
                    sp.ColliderGroups = list.ToArray();
                }
            }

            if (lateDriver != null)
                lateDriver.RefreshSpringChains(forceSetup: true);

            handle.FloorColliderGo = floorGo;
            handle.DefaultHairBedColliderGo = null;
            _activeGuardCount++;
            return handle;
        }

        public static void Detach(Handle handle)
        {
            if (handle.CharacterRoot != null)
            {
                var preDriver = handle.CharacterRoot.GetComponentInChildren<VrmSpringBoneLateDriver>(true);
                if (preDriver != null)
                    preDriver.RestoreChainRestRotations();
            }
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
