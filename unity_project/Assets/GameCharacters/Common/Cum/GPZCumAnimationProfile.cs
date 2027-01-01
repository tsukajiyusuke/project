using System;
using UnityEngine;
using VRGame.SoftBody;

namespace VRProject.Playable
{
    /// <summary>
    /// Stores OpenXR-safe baked curves extracted from GPZ_Cum_Exec/Stay/Clear.anim,
    /// the plug-tip-pivoted GPZ_Jet mesh, GPZ_Milk &amp; viscous particle materials,
    /// procedural 3D droplet/strand meshes, and exact 4-bone-skinned cleavage / plug / partner surface patches.
    /// </summary>
    [CreateAssetMenu(fileName = "GPZ_Cum_AnimProfile", menuName = "VRProject/GPZ Cum Animation Profile")]
    public class GPZCumAnimationProfile : ScriptableObject
    {
        [Serializable]
        public class MeshChannelCurves
        {
            public AnimationCurve enabled = AnimationCurve.Constant(0f, 1f, 0f);
            public AnimationCurve shape0 = AnimationCurve.Constant(0f, 1f, 0f); // Jet: Retract | Pool: Seed
            public AnimationCurve shape1 = AnimationCurve.Constant(0f, 1f, 0f); // Jet: Droop   | Pool: Less
            public AnimationCurve shape2 = AnimationCurve.Constant(0f, 1f, 0f); // Jet: TipCut  | Pool: Drip
            public AnimationCurve colorR = AnimationCurve.Constant(0f, 1f, 0.962f);
            public AnimationCurve colorG = AnimationCurve.Constant(0f, 1f, 0.942f);
            public AnimationCurve colorB = AnimationCurve.Constant(0f, 1f, 0.935f);
            public AnimationCurve colorA = AnimationCurve.Constant(0f, 1f, 0f);

            public bool EvaluateEnabled(float t) => enabled != null && enabled.length > 0 && enabled.Evaluate(t) >= 0.5f;
            public float EvaluateShape0(float t) => shape0 != null && shape0.length > 0 ? Mathf.Clamp(shape0.Evaluate(t), 0f, 100f) : 0f;
            public float EvaluateShape1(float t) => shape1 != null && shape1.length > 0 ? Mathf.Clamp(shape1.Evaluate(t), 0f, 100f) : 0f;
            public float EvaluateShape2(float t) => shape2 != null && shape2.length > 0 ? Mathf.Clamp(shape2.Evaluate(t), 0f, 100f) : 0f;

            public Color EvaluateColor(float t)
            {
                float r = colorR != null && colorR.length > 0 ? Mathf.Clamp01(colorR.Evaluate(t)) : 0.962f;
                float g = colorG != null && colorG.length > 0 ? Mathf.Clamp01(colorG.Evaluate(t)) : 0.942f;
                float b = colorB != null && colorB.length > 0 ? Mathf.Clamp01(colorB.Evaluate(t)) : 0.935f;
                float a = colorA != null && colorA.length > 0 ? Mathf.Clamp01(colorA.Evaluate(t)) : 0f;
                return new Color(r, g, b, a);
            }
        }

        [Serializable]
        public class PhaseCurveSet
        {
            public float durationSec = 1f;
            public MeshChannelCurves jet = new MeshChannelCurves();
            public MeshChannelCurves poolA = new MeshChannelCurves();
            public MeshChannelCurves poolB = new MeshChannelCurves();
        }

        [Serializable]
        public class VariantPoolSet
        {
            public MilltinaNoBraBodyShape bodyShape = MilltinaNoBraBodyShape.NoBra_Big100_Cow100;
            public Mesh poolAMesh;
            public string[] poolABoneNames = Array.Empty<string>();
            public string poolARootBoneName = "Chest";
            public Mesh poolBMesh;
            public string[] poolBBoneNames = Array.Empty<string>();
            public string poolBRootBoneName = "Chest";
        }

        /// <summary>
        /// Exact 4-bone-skinned parametric surface patch snapped directly onto real mesh vertices
        /// (no cross-valley blurring, zero floating across animated/SoftBody/bent-plug deformation).
        /// </summary>
        [Serializable]
        public class ViscousSurfacePatch
        {
            public MilltinaNoBraBodyShape bodyShape = MilltinaNoBraBodyShape.NoBra_Big100_Cow100;
            public int gridU = 12;
            public int gridV = 12;
            public string primaryBoneName = "Chest";
            public string[] boneNames = Array.Empty<string>();

            public int[] bone0 = Array.Empty<int>();
            public int[] bone1 = Array.Empty<int>();
            public int[] bone2 = Array.Empty<int>();
            public int[] bone3 = Array.Empty<int>();
            public float[] weight0 = Array.Empty<float>();
            public float[] weight1 = Array.Empty<float>();
            public float[] weight2 = Array.Empty<float>();
            public float[] weight3 = Array.Empty<float>();

            public Vector3[] localPos0 = Array.Empty<Vector3>();
            public Vector3[] localPos1 = Array.Empty<Vector3>();
            public Vector3[] localPos2 = Array.Empty<Vector3>();
            public Vector3[] localPos3 = Array.Empty<Vector3>();

            public Vector3[] localNrm0 = Array.Empty<Vector3>();
            public Vector3[] localNrm1 = Array.Empty<Vector3>();
            public Vector3[] localNrm2 = Array.Empty<Vector3>();
            public Vector3[] localNrm3 = Array.Empty<Vector3>();

            public Vector2 impactUvCenter = new Vector2(0.5f, 0.70f);
            public Vector2 impactUvSpread = new Vector2(0.32f, 0.24f);

            public bool IsValid
            {
                get
                {
                    int n = gridU * gridV;
                    return gridU >= 4 && gridV >= 4
                        && boneNames != null && boneNames.Length > 0
                        && bone0 != null && bone0.Length == n
                        && bone1 != null && bone1.Length == n
                        && bone2 != null && bone2.Length == n
                        && bone3 != null && bone3.Length == n
                        && weight0 != null && weight0.Length == n
                        && weight1 != null && weight1.Length == n
                        && weight2 != null && weight2.Length == n
                        && weight3 != null && weight3.Length == n
                        && localPos0 != null && localPos0.Length == n
                        && localPos1 != null && localPos1.Length == n
                        && localPos2 != null && localPos2.Length == n
                        && localPos3 != null && localPos3.Length == n
                        && localNrm0 != null && localNrm0.Length == n
                        && localNrm1 != null && localNrm1.Length == n
                        && localNrm2 != null && localNrm2.Length == n
                        && localNrm3 != null && localNrm3.Length == n;
                }
            }
        }

        /// <summary>
        /// Pair of strictly separated Left &amp; Right inner-breast cleavage wall patches per body variant
        /// so droplets never bridge or float across the empty cleavage gap.
        /// </summary>
        [Serializable]
        public class VariantCleavagePatchPair
        {
            public MilltinaNoBraBodyShape bodyShape = MilltinaNoBraBodyShape.NoBra_Big100_Cow100;
            public ViscousSurfacePatch leftBreastCleavage;
            public ViscousSurfacePatch rightBreastCleavage;

            public bool IsValid =>
                leftBreastCleavage != null && leftBreastCleavage.IsValid &&
                rightBreastCleavage != null && rightBreastCleavage.IsValid;
        }

        [Header("Shared Visual Assets")]
        public Material milkMaterial;
        public Mesh jetMesh;
        public float jetScale = 1.0f;
        public Vector3 jetNozzleLocalOffset = Vector3.zero;

        [Header("Viscous Liquid Particle System Assets")]
        public Material particleLiquidMaterial;
        public Material particleTrailMaterial;
        public Mesh viscousDropletMesh;
        public Mesh viscousJetSlugMesh;
        public Mesh viscousStrandMesh;

        [Header("Per-Body-Variant Strict Left/Right Breast Cleavage Patches (4-Bone Skinned)")]
        public VariantCleavagePatchPair[] variantCleavagePatches = Array.Empty<VariantCleavagePatchPair>();

        [Header("Live Plug Surface Patch (GST_HBC_Plug_v01 Upper Shaft & Glans, 4-Bone Skinned)")]
        public ViscousSurfacePatch plugSurfacePatch;

        [Header("Scene 3 (AllFours) Partner Sub-Navel Skinned Surface Patch")]
        public ViscousSurfacePatch partnerSubNavelSurfacePatch;

        [Header("Legacy Per-Body-Variant Skinned Surface Patches / Pool Meshes (Retained for Reference)")]
        public ViscousSurfacePatch[] variantSurfacePatches = Array.Empty<ViscousSurfacePatch>();
        public VariantPoolSet[] variantPools = Array.Empty<VariantPoolSet>();
        public VariantPoolSet partnerSubNavelPool;

        [Header("Baked Animation Curves (from GPZ_Cum_Exec / Stay / Clear)")]
        public PhaseCurveSet execPhase = new PhaseCurveSet { durationSec = 2.42f };
        public PhaseCurveSet stayPhase = new PhaseCurveSet { durationSec = 20.0f };
        public PhaseCurveSet clearPhase = new PhaseCurveSet { durationSec = 0.8f };

        public VariantPoolSet FindVariantPools(MilltinaNoBraBodyShape shape)
        {
            if (variantPools == null || variantPools.Length == 0)
                return null;
            for (int i = 0; i < variantPools.Length; i++)
            {
                if (variantPools[i] != null && variantPools[i].bodyShape == shape)
                    return variantPools[i];
            }
            return variantPools[0];
        }

        public VariantCleavagePatchPair FindVariantCleavagePatches(MilltinaNoBraBodyShape shape)
        {
            if (variantCleavagePatches == null || variantCleavagePatches.Length == 0)
                return null;
            for (int i = 0; i < variantCleavagePatches.Length; i++)
            {
                if (variantCleavagePatches[i] != null && variantCleavagePatches[i].bodyShape == shape && variantCleavagePatches[i].IsValid)
                    return variantCleavagePatches[i];
            }
            return variantCleavagePatches[0];
        }

        public bool HasPartnerSubNavelPool =>
            partnerSubNavelPool != null &&
            partnerSubNavelPool.poolAMesh != null &&
            partnerSubNavelPool.poolBMesh != null;

        public bool HasPartnerSurfacePatch =>
            partnerSubNavelSurfacePatch != null &&
            partnerSubNavelSurfacePatch.IsValid;

        public bool HasPlugSurfacePatch =>
            plugSurfacePatch != null &&
            plugSurfacePatch.IsValid;

        public bool HasViscousParticleAssets
        {
            get
            {
                if (particleLiquidMaterial == null || particleTrailMaterial == null ||
                    viscousDropletMesh == null || viscousJetSlugMesh == null || viscousStrandMesh == null ||
                    !HasPlugSurfacePatch ||
                    variantCleavagePatches == null || variantCleavagePatches.Length < 3)
                    return false;
                for (int i = 0; i < variantCleavagePatches.Length; i++)
                {
                    if (variantCleavagePatches[i] == null || !variantCleavagePatches[i].IsValid)
                        return false;
                }
                return true;
            }
        }

        public bool IsComplete =>
            HasViscousParticleAssets &&
            execPhase != null && execPhase.durationSec > 0.1f &&
            stayPhase != null && stayPhase.durationSec > 0.1f &&
            clearPhase != null && clearPhase.durationSec > 0.05f;
    }
}
