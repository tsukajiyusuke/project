using System;
using UnityEngine;

namespace VRProject.Playable
{
    /// <summary>
    /// Stores OpenXR-safe baked timing curves extracted from GPZ_Cum_Exec/Stay/Clear.anim
    /// and the active viscous fluid particle materials &amp; procedural 3D droplet/slug meshes.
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

        [Header("Viscous Liquid Particle System Assets")]
        public Material particleLiquidMaterial;
        public Material particleTrailMaterial;
        public Mesh viscousDropletMesh;
        public Mesh viscousJetSlugMesh;

        [Header("Baked Animation Curves (from GPZ_Cum_Exec / Stay / Clear)")]
        public PhaseCurveSet execPhase = new PhaseCurveSet { durationSec = 2.42f };
        public PhaseCurveSet stayPhase = new PhaseCurveSet { durationSec = 20.0f };
        public PhaseCurveSet clearPhase = new PhaseCurveSet { durationSec = 0.8f };

        public bool HasViscousParticleAssets =>
            particleLiquidMaterial != null &&
            particleTrailMaterial != null &&
            viscousDropletMesh != null &&
            viscousJetSlugMesh != null;

        public bool IsComplete =>
            HasViscousParticleAssets &&
            execPhase != null && execPhase.durationSec > 0.1f &&
            stayPhase != null && stayPhase.durationSec > 0.1f &&
            clearPhase != null && clearPhase.durationSec > 0.05f;
    }
}
