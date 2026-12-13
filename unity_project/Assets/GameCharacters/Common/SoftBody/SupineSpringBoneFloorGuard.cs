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
        public struct Handle
        {
            public GameObject FloorColliderGo;
            public Dictionary<VRMSpringBone, VRMSpringBoneColliderGroup[]> SavedGroups;
        }

        /// <summary>
        /// Attaches a flat-plane floor collider (large sphere of radius <paramref name="sphereRadius"/>
        /// whose top sits at y = <paramref name="floorSurfaceY"/>) to all non-breast VRMSpringBone
        /// components on <paramref name="characterRoot"/>. Call <see cref="Detach"/> in finally to restore.
        /// </summary>
        public static Handle Attach(
            GameObject characterRoot,
            Vector3 horizontalCenterWorld,
            float floorSurfaceY = 0.020f,
            float sphereRadius = 25.0f)
        {
            var handle = new Handle
            {
                FloorColliderGo = null,
                SavedGroups = new Dictionary<VRMSpringBone, VRMSpringBoneColliderGroup[]>()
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

            var cg = floorGo.AddComponent<VRMSpringBoneColliderGroup>();
            cg.Colliders = new[]
            {
                new VRMSpringBoneColliderGroup.SphereCollider
                {
                    Offset = Vector3.zero,
                    Radius = sphereRadius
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
                handle.SavedGroups[sp] = orig;

                var list = new List<VRMSpringBoneColliderGroup>();
                if (orig != null)
                {
                    for (int i = 0; i < orig.Length; i++)
                        if (orig[i] != null) list.Add(orig[i]);
                }
                list.Add(cg);
                sp.ColliderGroups = list.ToArray();
            }

            handle.FloorColliderGo = floorGo;
            return handle;
        }

        public static void Detach(Handle handle)
        {
            if (handle.SavedGroups != null)
            {
                foreach (var kv in handle.SavedGroups)
                {
                    if (kv.Key != null) kv.Key.ColliderGroups = kv.Value;
                }
                handle.SavedGroups.Clear();
            }
            if (handle.FloorColliderGo != null)
            {
                if (Application.isPlaying)
                    Object.Destroy(handle.FloorColliderGo);
                else
                    Object.DestroyImmediate(handle.FloorColliderGo);
            }
        }
    }
}
