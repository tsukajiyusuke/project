using System;
using UnityEngine;
using VRGame.SoftBody;

namespace VRProject.Playable
{
    /// <summary>
    /// Stores OpenXR-safe baked curves extracted from GPZ_Cum_Exec/Stay/Clear.anim,
    /// the plug-tip-pivoted GPZ_Jet mesh, GPZ_Milk material, and per-body-variant
    /// skinned GPZ_Pool_A / GPZ_Pool_B meshes conformed to Milltina's 3 body variants.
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

        [Header("Shared Visual Assets")]
        public Material milkMaterial;
        public Mesh jetMesh;
        public float jetScale = 1.0f;
        public Vector3 jetNozzleLocalOffset = Vector3.zero;

        [Header("Per-Body-Variant Skinned Pool Meshes (Milltina Upper Cleavage Root)")]
        public VariantPoolSet[] variantPools = Array.Empty<VariantPoolSet>();

        [Header("Scene 3 (AllFours) Partner Sub-Navel Skinned Pool Meshes")]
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

        public bool HasPartnerSubNavelPool =>
            partnerSubNavelPool != null &&
            partnerSubNavelPool.poolAMesh != null &&
            partnerSubNavelPool.poolBMesh != null;

        public bool IsComplete =>
            milkMaterial != null &&
            jetMesh != null &&
            variantPools != null &&
            variantPools.Length >= 3 &&
            execPhase != null && execPhase.durationSec > 0.1f &&
            stayPhase != null && stayPhase.durationSec > 0.1f &&
            clearPhase != null && clearPhase.durationSec > 0.05f;
    }
}
