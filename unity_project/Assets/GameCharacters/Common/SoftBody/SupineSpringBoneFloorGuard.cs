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
        public struct SavedSpringParams
        {
            public VRMSpringBoneColliderGroup[] ColliderGroups;
            public float HitRadius;
            public float StiffnessForce;
            public float GravityPower;
        }

        public struct Handle
        {
            public GameObject FloorColliderGo;
            public GameObject PillowColliderGo;
            public Dictionary<VRMSpringBone, SavedSpringParams> SavedParams;
        }

        /// <summary>
        /// Attaches a flat-plane bed surface collider (large sphere of radius <paramref name="sphereRadius"/>
        /// whose top sits at y = <paramref name="floorSurfaceY"/>) plus a smooth pillow-slope collider behind the head
        /// to all non-breast VRMSpringBone components on <paramref name="characterRoot"/> so hair drapes naturally
        /// on top of the bed and pillow with ZERO mattress penetration. Call <see cref="Detach"/> to restore.
        /// </summary>
        public static Handle Attach(
            GameObject characterRoot,
            Vector3 horizontalCenterWorld,
            float floorSurfaceY = 0.058f,
            float sphereRadius = 25.0f,
            float minHairHitRadius = 0.032f,
            float maxHairStiffness = 0.55f,
            float minHairGravity = 0.50f)
        {
            var handle = new Handle
            {
                FloorColliderGo = null,
                PillowColliderGo = null,
                SavedParams = new Dictionary<VRMSpringBone, SavedSpringParams>()
            };
            if (characterRoot == null) return handle;

            var springs = characterRoot.GetComponentsInChildren<VRMSpringBone>(true);
            if (springs == null || springs.Length == 0) return handle;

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

            // Smooth pillow ramp behind Milltina's head (z ≈ -0.68..-1.05m in supineBedPos=(0,-0.715,-0.10))
            // so long back hair / ponytails drape up onto the pillow surface instead of piercing through it.
            const float pillowRadius = 0.65f;
            float pillowApexY = floorSurfaceY + 0.145f;
            var pillowGo = new GameObject("Supine_SpringBonePillowCollider");
            pillowGo.transform.position = new Vector3(
                horizontalCenterWorld.x,
                pillowApexY - pillowRadius,
                horizontalCenterWorld.z - 0.60f);
            pillowGo.transform.rotation = Quaternion.identity;
            pillowGo.transform.localScale = Vector3.one;

            var cgPillow = pillowGo.AddComponent<VRMSpringBoneColliderGroup>();
            cgPillow.Colliders = new[]
            {
                new VRMSpringBoneColliderGroup.SphereCollider
                {
                    Offset = Vector3.zero,
                    Radius = pillowRadius
                }
            };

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
                    HitRadius = sp.m_hitRadius,
                    StiffnessForce = sp.m_stiffnessForce,
                    GravityPower = sp.m_gravityPower
                };

                var list = new List<VRMSpringBoneColliderGroup>();
                if (orig != null)
                {
                    for (int i = 0; i < orig.Length; i++)
                        if (orig[i] != null) list.Add(orig[i]);
                }
                list.Add(cgFloor);
                list.Add(cgPillow);
                sp.ColliderGroups = list.ToArray();

                // Soften rigid vertical bind-pose stiffness on hair chains & expand collision radius slightly
                // so hair mesh thickness rests cleanly on top of the duvet and drapes naturally across the bed.
                bool isHairChain =
                    (!string.IsNullOrEmpty(sp.m_comment) && sp.m_comment.IndexOf("Hair", System.StringComparison.OrdinalIgnoreCase) >= 0) ||
                    sp.gameObject.name.IndexOf("Kiriha", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                    sp.gameObject.name.IndexOf("Hair", System.StringComparison.OrdinalIgnoreCase) >= 0;
                if (isHairChain)
                {
                    if (sp.m_hitRadius < minHairHitRadius)
                        sp.m_hitRadius = minHairHitRadius;
                    if (sp.m_stiffnessForce > maxHairStiffness)
                        sp.m_stiffnessForce = maxHairStiffness;
                    if (sp.m_gravityPower < minHairGravity)
                        sp.m_gravityPower = minHairGravity;
                }
            }

            handle.FloorColliderGo = floorGo;
            handle.PillowColliderGo = pillowGo;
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
                    kv.Key.m_hitRadius = kv.Value.HitRadius;
                    kv.Key.m_stiffnessForce = kv.Value.StiffnessForce;
                    kv.Key.m_gravityPower = kv.Value.GravityPower;
                }
                handle.SavedParams.Clear();
            }
            if (handle.FloorColliderGo != null)
            {
                if (Application.isPlaying)
                    Object.Destroy(handle.FloorColliderGo);
                else
                    Object.DestroyImmediate(handle.FloorColliderGo);
            }
            if (handle.PillowColliderGo != null)
            {
                if (Application.isPlaying)
                    Object.Destroy(handle.PillowColliderGo);
                else
                    Object.DestroyImmediate(handle.PillowColliderGo);
            }
        }
    }
}
