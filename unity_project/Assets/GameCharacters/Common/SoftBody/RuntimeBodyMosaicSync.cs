using System;
using UnityEngine;

namespace VRGame.SoftBody
{
    /// <summary>
    /// Attached directly to the standalone separate mosaic GameObject (e.g. "Milltina_CrotchMosaic").
    /// Keeps the partial duplicated SkinnedMeshRenderer in sync with the source body's BlendShapes
    /// and automatically hides the mosaic renderer whenever any configured underwear/bottom mesh
    /// is actively covering the area so mosaic pixels never poke through tight clothing.
    ///
    /// Self-contained on the mosaic GameObject: deleting or disabling the mosaic GameObject removes
    /// the mosaic cleanly with zero side effects on the character body.
    /// </summary>
    [DefaultExecutionOrder(12660)]
    public class RuntimeBodyMosaicSync : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private SkinnedMeshRenderer sourceBodyRenderer;
        [SerializeField] private SkinnedMeshRenderer mosaicRenderer;
        [SerializeField] private Renderer[] coveringUnderwearRenderers = Array.Empty<Renderer>();

        [Header("Visibility")]
        [SerializeField] private bool enableMosaic = true;
        [SerializeField] private bool hideWhenCoveredByUnderwear = true;

        private int[] _srcBlendShapeIndices = Array.Empty<int>();
        private float[] _lastAppliedWeights = Array.Empty<float>();
        private bool _mappingInitialized;

        public bool EnableMosaic => enableMosaic;
        public bool IsCoveredByUnderwear { get; private set; }
        public bool IsMosaicRendererEnabled => mosaicRenderer != null && mosaicRenderer.enabled && gameObject.activeInHierarchy;
        public SkinnedMeshRenderer SourceBodyRenderer => sourceBodyRenderer;
        public SkinnedMeshRenderer MosaicRenderer => mosaicRenderer;
        public int UnderwearBindingCount => coveringUnderwearRenderers != null ? coveringUnderwearRenderers.Length : 0;

        private void Awake()
        {
            EnsureReferences();
            InitBlendShapeMapping();
            StepSync();
        }

        private void OnEnable()
        {
            EnsureReferences();
            InitBlendShapeMapping();
            StepSync();
        }

        private void LateUpdate()
        {
            if (!Application.isPlaying)
                return;
            StepSync();
        }

        public void SetEnableMosaic(bool enable)
        {
            enableMosaic = enable;
            StepSync();
        }

        public void SetHideWhenCoveredByUnderwear(bool hide)
        {
            hideWhenCoveredByUnderwear = hide;
            StepSync();
        }

        /// <summary>
        /// Synchronizes BlendShape weights and underwear occlusion visibility.
        /// Public so deterministic EditMode diagnostics match PlayMode 1:1.
        /// </summary>
        public void StepSync()
        {
            EnsureReferences();
            if (mosaicRenderer == null)
                return;

            if (!_mappingInitialized)
                InitBlendShapeMapping();

            bool covered = false;
            if (hideWhenCoveredByUnderwear && coveringUnderwearRenderers != null)
            {
                for (int i = 0; i < coveringUnderwearRenderers.Length; i++)
                {
                    Renderer r = coveringUnderwearRenderers[i];
                    if (r != null && r.enabled && r.gameObject.activeInHierarchy)
                    {
                        covered = true;
                        break;
                    }
                }
            }
            IsCoveredByUnderwear = covered;

            bool shouldRender = enableMosaic && !covered &&
                                (sourceBodyRenderer == null || (sourceBodyRenderer.enabled && sourceBodyRenderer.gameObject.activeInHierarchy));
            if (mosaicRenderer.enabled != shouldRender)
                mosaicRenderer.enabled = shouldRender;

            if (!shouldRender || sourceBodyRenderer == null)
                return;

            for (int i = 0; i < _srcBlendShapeIndices.Length; i++)
            {
                int srcIdx = _srcBlendShapeIndices[i];
                if (srcIdx < 0) continue;
                float w = sourceBodyRenderer.GetBlendShapeWeight(srcIdx);
                if (Mathf.Abs(w - _lastAppliedWeights[i]) > 0.01f)
                {
                    mosaicRenderer.SetBlendShapeWeight(i, w);
                    _lastAppliedWeights[i] = w;
                }
            }
        }

        private void EnsureReferences()
        {
            if (mosaicRenderer == null)
                mosaicRenderer = GetComponent<SkinnedMeshRenderer>();

            if (sourceBodyRenderer == null && transform.parent != null)
            {
                foreach (var smr in transform.parent.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    if (smr != null && smr != mosaicRenderer &&
                        string.Equals(smr.gameObject.name, "Milltina_body", StringComparison.OrdinalIgnoreCase))
                    {
                        sourceBodyRenderer = smr;
                        break;
                    }
                }
            }
        }

        private void InitBlendShapeMapping()
        {
            _mappingInitialized = true;
            if (mosaicRenderer == null || mosaicRenderer.sharedMesh == null ||
                sourceBodyRenderer == null || sourceBodyRenderer.sharedMesh == null)
            {
                _srcBlendShapeIndices = Array.Empty<int>();
                _lastAppliedWeights = Array.Empty<float>();
                return;
            }

            Mesh dstMesh = mosaicRenderer.sharedMesh;
            Mesh srcMesh = sourceBodyRenderer.sharedMesh;
            int dstCount = dstMesh.blendShapeCount;
            _srcBlendShapeIndices = new int[dstCount];
            _lastAppliedWeights = new float[dstCount];

            for (int i = 0; i < dstCount; i++)
            {
                string name = dstMesh.GetBlendShapeName(i);
                _srcBlendShapeIndices[i] = srcMesh.GetBlendShapeIndex(name);
                _lastAppliedWeights[i] = -999f;
            }
        }

#if UNITY_EDITOR
        public void EditorConfigure(
            SkinnedMeshRenderer sourceBody,
            SkinnedMeshRenderer mosaic,
            Renderer[] underwearRenderers)
        {
            sourceBodyRenderer = sourceBody;
            mosaicRenderer = mosaic;
            coveringUnderwearRenderers = underwearRenderers ?? Array.Empty<Renderer>();
            enableMosaic = true;
            hideWhenCoveredByUnderwear = true;
            _mappingInitialized = false;
            InitBlendShapeMapping();
            StepSync();
        }
#endif
    }
}
