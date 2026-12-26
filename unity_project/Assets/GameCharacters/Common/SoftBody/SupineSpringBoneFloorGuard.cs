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
            public float StiffnessForce;
            public float GravityPower;
            public Vector3 GravityDir;
        }

        public struct Handle
        {
            public GameObject FloorColliderGo;
            public Dictionary<VRMSpringBone, SavedSpringParams> SavedParams;
        }

        /// <summary>
        /// Attaches a gentle bed-surface floor collider (large sphere of radius <paramref name="sphereRadius"/>
        /// whose top sits at y = <paramref name="floorSurfaceY"/>, strictly BELOW supine hair roots so roots are
        /// never ejected forward/upward) to all non-breast VRMSpringBone components on <paramref name="characterRoot"/>,
        /// and softens standing hair stiffness so hair relaxes naturally downward with gravity onto the bed.
        /// Call <see cref="Detach"/> to restore exact original spring parameters.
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
                FloorColliderGo = null,
                SavedParams = new Dictionary<VRMSpringBone, SavedSpringParams>()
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

            // Guide supine hair downward (-Y) with a moderate pull toward the shoulders (+Z, ~14 deg)
            // targeting a balanced ~3.5/10 upward spread between loose gravity drape (10) and tight pull (1).
            Vector3 supineGravityDir = (characterRoot.transform.forward * 0.245f + Vector3.down * 0.970f).normalized;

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
                    StiffnessForce = sp.m_stiffnessForce,
                    GravityPower = sp.m_gravityPower,
                    GravityDir = sp.m_gravityDir
                };

                var list = new List<VRMSpringBoneColliderGroup>();
                if (orig != null)
                {
                    for (int i = 0; i < orig.Length; i++)
                        if (orig[i] != null) list.Add(orig[i]);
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

            handle.FloorColliderGo = floorGo;
            _activeGuardCount++;
            return handle;
        }

        public static void Detach(Handle handle)
        {
            if (handle.SavedParams != null)
            {
                foreach (var kv in handle.SavedParams)
                {
                    if (kv.Key == null) continue;
                    kv.Key.ColliderGroups = kv.Value.ColliderGroups;
                    kv.Key.m_stiffnessForce = kv.Value.StiffnessForce;
                    kv.Key.m_gravityPower = kv.Value.GravityPower;
                    kv.Key.m_gravityDir = kv.Value.GravityDir;
                }
                handle.SavedParams.Clear();
            }
            if (handle.FloorColliderGo != null)
            {
                if (_activeGuardCount > 0) _activeGuardCount--;
                if (Application.isPlaying)
                    Object.Destroy(handle.FloorColliderGo);
                else
                    Object.DestroyImmediate(handle.FloorColliderGo);
            }
        }
    }
}
