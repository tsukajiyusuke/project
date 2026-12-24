using System;
using UnityEngine;

namespace VRGame.UI
{
    /// <summary>
    /// Manages the active 3D room map stage (e.g. Modern Bedroom) in MilltinaPlayableScene.
    /// Automatically switches the map Transform between Bed placement (膝上 / 四つん這い / 仰向け)
    /// and Open Floor placement (膝立ち / 膝立ち B) inside SettingsMenuController.OnSceneChanged
    /// (which executes mid-blackout during SceneTransitionFader transitions) while keeping
    /// Milltina and all calibrated partner/GPZ controllers strictly at world origin (0, 0, 0).
    /// </summary>
    public class PlayableMapStageController : MonoBehaviour
    {
        public enum StagePlacementMode
        {
            Floor = 0,
            Bed = 1,
            BedPillowBg = 2
        }

        [Header("Links")]
        [SerializeField] private SettingsMenuController menuController;
        [SerializeField] private Transform mapTransform;
        [SerializeField] private GameObject fallbackStudioFloor;

        [Header("Per-Scene Map Offsets")]
        [SerializeField] private Vector3 bedLocalPosition = new Vector3(0f, -0.625f, 0.18f);
        [SerializeField] private Vector3 bedLocalEulerAngles = new Vector3(0f, 180f, 0f);
        [SerializeField] private Vector3 supineBedLocalPosition = new Vector3(0f, -0.715f, -0.10f);
        [SerializeField] private Vector3 supineBedLocalEulerAngles = Vector3.zero;
        [SerializeField] private Vector3 floorLocalPosition = new Vector3(0f, 0.000f, 2.20f);
        [SerializeField] private Vector3 floorLocalEulerAngles = new Vector3(0f, 180f, 0f);

        [Header("Visual Controls (Ready for Tab 3 Environment Settings)")]
        [SerializeField] private bool mapEnabled = true;
        [Range(0.25f, 1.50f)] [SerializeField] private float mapBrightness = 1.0f;

        private bool _listenersBound;

        public StagePlacementMode CurrentPlacementMode { get; private set; } = StagePlacementMode.Bed;
        public bool IsMapEnabled => mapEnabled;
        public float MapBrightness => mapBrightness;
        public Transform MapTransform => mapTransform;

        private void Awake()
        {
            BindListeners();
        }

        private void Start()
        {
            if (menuController == null)
                menuController = FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
            BindListeners();
            ApplyVisibility();
            if (menuController != null)
                ApplyPlacementForSceneIndex(menuController.ActiveSceneIndex);
        }

        private void OnDestroy()
        {
            if (menuController != null)
                menuController.OnSceneChanged -= HandleSceneChanged;
        }

        public void SetMapEnabled(bool enabled)
        {
            mapEnabled = enabled;
            ApplyVisibility();
        }

        public void ApplyPlacementForSceneIndex(int sceneIndex)
        {
            if (menuController == null || menuController.Catalog == null || menuController.Catalog.scenes == null)
                return;

            var scenes = menuController.Catalog.scenes;
            if (sceneIndex < 0 || sceneIndex >= scenes.Length)
                return;

            ApplyPlacementForScene(scenes[sceneIndex]);
        }

        public void ApplyPlacementForScene(SettingsUiSceneCatalog.SceneEntry scene)
        {
            StagePlacementMode mode = ResolvePlacementMode(scene);
            ApplyPlacementMode(mode);
        }

        public void ApplyPlacementMode(StagePlacementMode mode)
        {
            CurrentPlacementMode = mode;
            if (mapTransform == null)
                return;

            if (mode == StagePlacementMode.Bed)
            {
                mapTransform.localPosition = bedLocalPosition;
                mapTransform.localEulerAngles = bedLocalEulerAngles;
            }
            else if (mode == StagePlacementMode.BedPillowBg)
            {
                mapTransform.localPosition = supineBedLocalPosition;
                mapTransform.localEulerAngles = supineBedLocalEulerAngles;
            }
            else
            {
                mapTransform.localPosition = floorLocalPosition;
                mapTransform.localEulerAngles = floorLocalEulerAngles;
            }
        }

        public static StagePlacementMode ResolvePlacementMode(SettingsUiSceneCatalog.SceneEntry scene)
        {
            if (scene == null)
                return StagePlacementMode.Bed;

            // PostureMode 0 = Scene_Kneel (膝立ち) & Scene_Kneel_NSeries (膝立ち B) -> Open Floor in front of bed
            // PostureMode 3 = Scene_Supine (仰向け) -> Bed with pillows/headboard at -Z behind Milltina's head
            // PostureMode 1 (膝上), 2 (四つん這い) -> Bed with room & window at -Z behind Milltina
            if (scene.postureMode == 0 ||
                string.Equals(scene.sceneId, "Scene_Kneel", StringComparison.Ordinal) ||
                string.Equals(scene.sceneId, "Scene_Kneel_NSeries", StringComparison.Ordinal))
            {
                return StagePlacementMode.Floor;
            }

            if (scene.postureMode == 3 ||
                string.Equals(scene.sceneId, "Scene_Supine", StringComparison.Ordinal))
            {
                return StagePlacementMode.BedPillowBg;
            }

            return StagePlacementMode.Bed;
        }

        private void ApplyVisibility()
        {
            if (mapTransform != null)
                mapTransform.gameObject.SetActive(mapEnabled);
            if (fallbackStudioFloor != null)
                fallbackStudioFloor.SetActive(!mapEnabled);
        }

        private void HandleSceneChanged(int sceneIndex, SettingsUiSceneCatalog.SceneEntry scene)
        {
            ApplyPlacementForScene(scene);
        }

        private void BindListeners()
        {
            if (_listenersBound) return;
            if (menuController == null) return;
            _listenersBound = true;
            menuController.OnSceneChanged += HandleSceneChanged;
        }

#if UNITY_EDITOR
        public void EditorBindReferences(
            SettingsMenuController menu,
            Transform mapRoot,
            GameObject studioFloor,
            Vector3 bedPos,
            Vector3 bedEuler,
            Vector3 supineBedPos,
            Vector3 supineBedEuler,
            Vector3 floorPos,
            Vector3 floorEuler)
        {
            menuController = menu;
            mapTransform = mapRoot;
            fallbackStudioFloor = studioFloor;
            bedLocalPosition = bedPos;
            bedLocalEulerAngles = bedEuler;
            supineBedLocalPosition = supineBedPos;
            supineBedLocalEulerAngles = supineBedEuler;
            floorLocalPosition = floorPos;
            floorLocalEulerAngles = floorEuler;
            mapEnabled = true;
            ApplyVisibility();
            ApplyPlacementMode(StagePlacementMode.Bed);
        }
#endif
    }
}
