using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace VRProject.Playable
{
    /// <summary>
    /// VRC-free, OpenXR/URP-compatible 5-direction 16x16 bounce-light capture rig for lilSSRT Fake Bounce Light.
    /// Cycles one directional camera per update interval (zero VR stereo overhead, no shadows/post-processing)
    /// while staying world-axis-aligned around the character's chest/anchor position.
    /// </summary>
    [DisallowMultipleComponent]
    public class LilSSRTBounceCameraRig : MonoBehaviour
    {
        [Header("Tracking")]
        [Tooltip("Optional world position anchor (e.g., Milltina Chest bone). Falls back to parent/self + fallbackLocalOffset.")]
        public Transform anchorTransform;
        public Vector3 fallbackLocalOffset = new Vector3(0f, 0.75f, 0f);

        [Header("Capture Settings")]
        [Min(1)]
        [Tooltip("Advance to the next directional camera every N frames (1 = 1 camera/frame, 2 = every 2nd frame).")]
        public int framesPerStep = 2;
        [Tooltip("Initial frames during which all 5 cameras render simultaneously to warm up every direction immediately.")]
        [Min(1)]
        public int warmupFrames = 3;
        public LayerMask cullingMask = ~(1 << 5); // Exclude UI layer
        public float fieldOfView = 120f;
        public float nearClipPlane = 0.25f;
        public float farClipPlane = 8.0f;

        [Header("Target RenderTextures (+X, -X, +Z, -Z, -Y)")]
        public RenderTexture texPosX;
        public RenderTexture texNegX;
        public RenderTexture texPosZ;
        public RenderTexture texNegZ;
        public RenderTexture texNegY;

        [SerializeField] private Camera[] directionCameras = new Camera[5];

        private int frameCounter;
        private int activeCameraIndex;

        private static readonly string[] CameraNames = { "+X", "-X", "+Z", "-Z", "-Y" };
        private static readonly Quaternion[] CameraRotations =
        {
            new Quaternion(-0.18301266f,  0.6830127f,  0.18301266f, 0.6830127f), // +X
            new Quaternion(-0.18301266f, -0.6830127f, -0.18301266f, 0.6830127f), // -X
            new Quaternion(-0.25881900f,  0.0000000f,  0.00000000f, 0.9659259f), // +Z
            new Quaternion( 0.00000000f,  0.9659259f,  0.25881900f, 0.0000000f), // -Z
            new Quaternion( 0.70710680f,  0.0000000f,  0.00000000f, 0.7071068f), // -Y
        };

        public Camera[] DirectionCameras => directionCameras;

        public void EnsureCameras()
        {
            if (directionCameras == null || directionCameras.Length != 5)
                directionCameras = new Camera[5];

            RenderTexture[] rts = { texPosX, texNegX, texPosZ, texNegZ, texNegY };

            for (int i = 0; i < 5; i++)
            {
                Transform child = transform.Find(CameraNames[i]);
                if (child == null)
                {
                    var go = new GameObject(CameraNames[i]);
                    child = go.transform;
                    child.SetParent(transform, false);
                }

                child.localPosition = Vector3.zero;
                child.localRotation = CameraRotations[i];
                child.localScale = Vector3.one;

                var cam = child.GetComponent<Camera>();
                if (cam == null) cam = child.gameObject.AddComponent<Camera>();

                ConfigureCamera(cam, rts[i], i == 0);
                directionCameras[i] = cam;
            }
        }

        private void ConfigureCamera(Camera cam, RenderTexture rt, bool initialEnabled)
        {
            cam.fieldOfView = fieldOfView;
            cam.nearClipPlane = nearClipPlane;
            cam.farClipPlane = farClipPlane;
            cam.cullingMask = cullingMask;
            cam.depth = -100f;
            cam.allowMSAA = false;
            cam.allowHDR = false;
            cam.useOcclusionCulling = false;
            cam.stereoTargetEye = StereoTargetEyeMask.None;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.145f, 0.128f, 0.114f, 1f);
            cam.targetTexture = rt;
            cam.enabled = initialEnabled && rt != null;

            var urpData = cam.GetComponent<UniversalAdditionalCameraData>();
            if (urpData == null) urpData = cam.gameObject.AddComponent<UniversalAdditionalCameraData>();
            urpData.renderPostProcessing = false;
            urpData.renderShadows = false;
            urpData.requiresDepthOption = CameraOverrideOption.Off;
            urpData.requiresColorOption = CameraOverrideOption.Off;
            urpData.antialiasing = AntialiasingMode.None;
            urpData.dithering = false;
            urpData.stopNaN = false;
        }

        private void Awake()
        {
            if (Application.isPlaying && Application.platform == RuntimePlatform.Android)
            {
                // Quest 3 standalone is locked to Quality Low (FakeBounce OFF); disable all 5 depthless RT cameras on frame 0
                // before Unity 6 Render Graph schedules them.
                SetAllEnabled(false);
                enabled = false;
            }
        }

        private void OnEnable()
        {
            if (Application.isPlaying && Application.platform == RuntimePlatform.Android)
            {
                SetAllEnabled(false);
                enabled = false;
                return;
            }

            frameCounter = 0;
            activeCameraIndex = 0;
            EnsureCameras();
            SyncPose();
            SetAllEnabled(true);
        }

        private void OnDisable()
        {
            SetAllEnabled(false);
        }

        private void LateUpdate()
        {
            SyncPose();

            if (directionCameras == null || directionCameras.Length != 5)
                return;

            frameCounter++;
            if (frameCounter <= warmupFrames)
            {
                SetAllEnabled(true);
                return;
            }

            int interval = Mathf.Max(1, framesPerStep);
            if ((frameCounter - warmupFrames) % interval == 1 || interval == 1)
            {
                activeCameraIndex = (activeCameraIndex + 1) % 5;
                for (int i = 0; i < 5; i++)
                {
                    var cam = directionCameras[i];
                    if (cam != null)
                        cam.enabled = (i == activeCameraIndex) && cam.targetTexture != null;
                }
            }
            else
            {
                // Idle frames between captures keep all 5 cameras off for minimal VR GPU cost.
                SetAllEnabled(false);
            }
        }

        public void TriggerWarmup()
        {
            frameCounter = 0;
            SetAllEnabled(true);
        }

        public void SetBackgroundColor(Color bgColor)
        {
            if (directionCameras == null) return;
            for (int i = 0; i < directionCameras.Length; i++)
            {
                var cam = directionCameras[i];
                if (cam == null) continue;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = bgColor;
            }
        }

        private void SyncPose()
        {
            if (anchorTransform != null)
            {
                transform.position = anchorTransform.position;
            }
            else if (transform.parent != null)
            {
                transform.position = transform.parent.TransformPoint(fallbackLocalOffset);
            }
            // Keep world-axis aligned so +X/-X/+Z/-Z/-Y always match world-space surface normals.
            transform.rotation = Quaternion.identity;
        }

        private void SetAllEnabled(bool enabledState)
        {
            if (directionCameras == null) return;
            for (int i = 0; i < directionCameras.Length; i++)
            {
                var cam = directionCameras[i];
                if (cam != null)
                    cam.enabled = enabledState && cam.targetTexture != null;
            }
        }
    }
}
