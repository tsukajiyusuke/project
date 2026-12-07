using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace VRGame.SoftBody
{
    /// <summary>
    /// Interactive Play-mode harness for MilltinaSoftBodyTest.unity.
    /// Allows quick verification without a headset:
    ///   - Posture / gravity tests (upright, forward lean, supine, side-lying, motion bounce)
    ///   - Contact Mode toggle (Subtle vs Full)
    ///   - Grab ON/OFF toggle + simulated grab hold
    ///   - Non-penetrating Target-Follower Physics Hand movement & auto-sweep test
    ///   - Switching among the 3 No_bra Milltina body variants (Big100_Cow100 / Big100_Cow0 / Big0_Cow100)
    /// </summary>
    public class SoftBodyTestHarness : MonoBehaviour
    {
        [Header("Scene References")]
        public GameObject[] variantInstances;
        public Transform posturePivot;
        public Transform previewCamera;
        public Transform handTargetTransform;
        public PhysicsHandFollower physicsHand;
        public SoftBodyContactSource handContactSource;

        [Header("Simulation Settings")]
        public float handMoveSpeed = 0.55f;
        public float bounceAmplitude = 0.085f;
        public float bounceFrequency = 2.0f;

        private int _activeVariantIndex = 0;
        private int _postureMode = 0; // 0=Upright, 1=ForwardLean, 2=Supine, 3=SideLying
        private bool _motionBounceEnabled = true;
        private bool _autoHandSweep = false;
        private Vector3 _initialPivotPos;
        private Vector3 _initialHandTargetPos;
        private Vector3 _initialCamPos;
        private float _chestLocalHeight = 0.85f;
        private float _sweepPhase;

        private SoftBodyBreastController ActiveController
        {
            get
            {
                if (variantInstances == null || variantInstances.Length == 0) return null;
                var go = variantInstances[Mathf.Clamp(_activeVariantIndex, 0, variantInstances.Length - 1)];
                return go != null ? go.GetComponent<SoftBodyBreastController>() : null;
            }
        }

        private void Start()
        {
            if (posturePivot != null) _initialPivotPos = posturePivot.position;
            if (handTargetTransform != null) _initialHandTargetPos = handTargetTransform.position;
            if (previewCamera == null && Camera.main != null) previewCamera = Camera.main.transform;
            if (previewCamera != null) _initialCamPos = previewCamera.position;
            SelectVariant(0);
            CacheChestHeight();
        }

        private void CacheChestHeight()
        {
            var ctrl = ActiveController;
            if (ctrl != null && ctrl.chestBone != null && posturePivot != null)
            {
                _chestLocalHeight = Mathf.Clamp(posturePivot.InverseTransformPoint(ctrl.chestBone.position).y, 0.55f, 1.35f);
            }
        }

        /// <summary>
        /// Computes posturePivot world position so the character rotates cleanly around chest height,
        /// keeping the torso centered in frame across upright, forward-lean, supine, and side-lying poses!
        /// </summary>
        private Vector3 ComputeCenteredPivotPosition(Quaternion rot, Vector3 desiredChestWorldOffset)
        {
            Vector3 chestLocal = new Vector3(0f, _chestLocalHeight, 0f);
            Vector3 desiredChestWorld = _initialPivotPos + chestLocal + desiredChestWorldOffset;
            return desiredChestWorld - (rot * chestLocal);
        }

        private void Update()
        {
            HandleKeyboardShortcuts();
            UpdatePostureAndMotion();
            UpdateHandTarget();
        }

        private static bool WasKeyPressedThisFrame(string keyName)
        {
#if ENABLE_INPUT_SYSTEM
            var kb = Keyboard.current;
            if (kb == null) return false;
            switch (keyName)
            {
                case "1": return kb.digit1Key.wasPressedThisFrame;
                case "2": return kb.digit2Key.wasPressedThisFrame;
                case "3": return kb.digit3Key.wasPressedThisFrame;
                case "4": return kb.digit4Key.wasPressedThisFrame;
                case "5": return kb.digit5Key.wasPressedThisFrame;
                case "F1": return kb.f1Key.wasPressedThisFrame;
                case "F2": return kb.f2Key.wasPressedThisFrame;
                case "F3": return kb.f3Key.wasPressedThisFrame;
                case "T": return kb.tKey.wasPressedThisFrame;
                case "C": return kb.cKey.wasPressedThisFrame;
                case "G": return kb.gKey.wasPressedThisFrame;
                default: return false;
            }
#else
            return false;
#endif
        }

        private static bool IsKeyHeld(string keyName)
        {
#if ENABLE_INPUT_SYSTEM
            var kb = Keyboard.current;
            if (kb == null) return false;
            switch (keyName)
            {
                case "W": return kb.wKey.isPressed;
                case "S": return kb.sKey.isPressed;
                case "A": return kb.aKey.isPressed;
                case "D": return kb.dKey.isPressed;
                case "Q": return kb.qKey.isPressed;
                case "E": return kb.eKey.isPressed;
                case "Space": return kb.spaceKey.isPressed;
                default: return false;
            }
#else
            return false;
#endif
        }

        private void HandleKeyboardShortcuts()
        {
            if (WasKeyPressedThisFrame("1")) _postureMode = 0;
            if (WasKeyPressedThisFrame("2")) _postureMode = 1;
            if (WasKeyPressedThisFrame("3")) _postureMode = 2;
            if (WasKeyPressedThisFrame("4")) _postureMode = 3;
            if (WasKeyPressedThisFrame("5")) _motionBounceEnabled = !_motionBounceEnabled;

            if (WasKeyPressedThisFrame("F1")) SelectVariant(0);
            if (WasKeyPressedThisFrame("F2")) SelectVariant(1);
            if (WasKeyPressedThisFrame("F3")) SelectVariant(2);

            if (WasKeyPressedThisFrame("T")) _autoHandSweep = !_autoHandSweep;

            var ctrl = ActiveController;
            if (ctrl != null)
            {
                if (WasKeyPressedThisFrame("C"))
                {
                    ctrl.contactMode = ctrl.contactMode == ContactInteractionMode.Subtle
                        ? ContactInteractionMode.Full
                        : ContactInteractionMode.Subtle;
                }
                if (WasKeyPressedThisFrame("G"))
                {
                    ctrl.enableGrab = !ctrl.enableGrab;
                }
            }

            if (handContactSource != null)
            {
                handContactSource.isGrabbing = IsKeyHeld("Space");
            }
        }

        private void UpdatePostureAndMotion()
        {
            if (posturePivot == null) return;

            Quaternion targetRot = Quaternion.identity;
            Vector3 chestOffset = Vector3.zero;
            switch (_postureMode)
            {
                case 1: // Forward lean 65 deg (centered around chest)
                    targetRot = Quaternion.Euler(65f, 0f, 0f);
                    chestOffset = new Vector3(0f, 0.02f, 0f);
                    break;
                case 2: // Supine 82 deg (centered around chest, well above floor)
                    targetRot = Quaternion.Euler(-82f, 0f, 0f);
                    chestOffset = new Vector3(0f, -0.08f, 0f);
                    break;
                case 3: // Side-lying 75 deg (centered around chest)
                    targetRot = Quaternion.Euler(0f, 0f, 75f);
                    chestOffset = new Vector3(0f, -0.06f, 0f);
                    break;
            }

            if (_motionBounceEnabled)
            {
                float t = Time.time * bounceFrequency * Mathf.PI * 2f;
                chestOffset.y += Mathf.Sin(t) * bounceAmplitude;
                chestOffset.z += Mathf.Cos(t * 0.5f) * (bounceAmplitude * 0.55f);
            }

            Quaternion nextRot = Quaternion.Slerp(posturePivot.rotation, targetRot, 1f - Mathf.Exp(-6f * Time.deltaTime));
            Vector3 targetPos = ComputeCenteredPivotPosition(nextRot, chestOffset);
            posturePivot.rotation = nextRot;
            posturePivot.position = Vector3.Lerp(posturePivot.position, targetPos, 1f - Mathf.Exp(-10f * Time.deltaTime));
        }

        private void UpdateHandTarget()
        {
            if (handTargetTransform == null) return;

            if (_autoHandSweep)
            {
                _sweepPhase += Time.deltaTime * 1.4f;
                Vector3 sweepOffset = new Vector3(
                    Mathf.Sin(_sweepPhase) * 0.14f,
                    Mathf.Sin(_sweepPhase * 2f) * 0.04f,
                    Mathf.Cos(_sweepPhase) * 0.10f - 0.04f
                );
                handTargetTransform.position = _initialHandTargetPos + sweepOffset;
                return;
            }

            Vector3 move = Vector3.zero;
            if (IsKeyHeld("W")) move.z -= 1f;
            if (IsKeyHeld("S")) move.z += 1f;
            if (IsKeyHeld("A")) move.x -= 1f;
            if (IsKeyHeld("D")) move.x += 1f;
            if (IsKeyHeld("E")) move.y += 1f;
            if (IsKeyHeld("Q")) move.y -= 1f;

            if (move.sqrMagnitude > 1e-4f)
            {
                handTargetTransform.position += move.normalized * (handMoveSpeed * Time.deltaTime);
            }
        }

        public void SelectVariant(int index)
        {
            if (variantInstances == null || variantInstances.Length == 0) return;
            _activeVariantIndex = Mathf.Clamp(index, 0, variantInstances.Length - 1);
            for (int i = 0; i < variantInstances.Length; i++)
            {
                if (variantInstances[i] != null)
                {
                    variantInstances[i].SetActive(i == _activeVariantIndex);
                }
            }
            var ctrl = ActiveController;
            if (ctrl != null)
            {
                ctrl.ResetSimulationState();
            }
        }

        /// <summary>
        /// Deterministic 10-second verification showcase used by UnityPreviewRecorderTool:
        ///   0.0 - 3.0s : Upright + 3 crisp bounce impulses with sudden stop-holds (clear tayuntayun & hair afterglow)
        ///   3.0 - 5.0s : Forward lean 65 deg (centered around chest — zero cropping, gravity sag + hair fall)
        ///   5.0 - 7.0s : Supine 82 deg (centered around chest — natural lateral spread + cascading twin tails)
        ///   7.0 - 8.6s : Upright + Physics Hand push (Subtle 7.0-7.8s -> Full 7.8-8.6s, aligned on Breast_R)
        ///   8.6 - 10.0s: Upright + Grab ON pull & snap-release rebound jiggle
        /// </summary>
        public void PrepareDeterministicDemo()
        {
            if (posturePivot != null) _initialPivotPos = posturePivot.position;
            if (handTargetTransform != null) _initialHandTargetPos = handTargetTransform.position;
            if (previewCamera == null && Camera.main != null) previewCamera = Camera.main.transform;
            if (previewCamera != null) _initialCamPos = previewCamera.position;
            SelectVariant(0);
            CacheChestHeight();
            _sweepPhase = 0f;
        }

        private static float EvaluateStopBounceWave(float t)
        {
            // Three crisp hop-and-stop cycles over 0.0 - 3.0s (0.38s hop + 0.62s dead-stop)
            // so the post-stop tayuntayun ring (3-5 free oscillations) is crystal clear!
            float cycle = t % 1.0f;
            if (cycle < 0.38f)
            {
                float u = cycle / 0.38f;
                return Mathf.Sin(u * Mathf.PI);
            }
            return 0f;
        }

        public void StepDeterministicDemo(float elapsedSec, float dt)
        {
            var ctrl = ActiveController;
            if (posturePivot == null || ctrl == null) return;

            bool wantBounce = false;
            int posture = 0;
            bool handPush = false;
            bool wantGrab = false;
            ContactInteractionMode mode = ContactInteractionMode.Subtle;

            if (elapsedSec < 3.0f)
            {
                posture = 0;
                wantBounce = true;
            }
            else if (elapsedSec < 5.0f)
            {
                posture = 1; // Forward lean 65 deg
            }
            else if (elapsedSec < 7.0f)
            {
                posture = 2; // Supine 82 deg
            }
            else if (elapsedSec < 7.8f)
            {
                posture = 0;
                handPush = true;
                mode = ContactInteractionMode.Subtle;
            }
            else if (elapsedSec < 8.6f)
            {
                posture = 0;
                handPush = true;
                mode = ContactInteractionMode.Full;
            }
            else
            {
                posture = 0;
                handPush = true;
                wantGrab = true;
                mode = ContactInteractionMode.Full;
            }

            ctrl.contactMode = mode;
            ctrl.enableGrab = wantGrab;

            Quaternion targetRot = Quaternion.identity;
            Vector3 chestOffset = Vector3.zero;
            if (posture == 1)
            {
                // Rotate slightly yawed toward camera so forward lean silhouette & breast hang are crystal clear
                targetRot = Quaternion.Euler(65f, -15f, 0f);
                chestOffset = new Vector3(0f, 0.02f, 0f);
            }
            else if (posture == 2)
            {
                targetRot = Quaternion.Euler(-82f, 0f, 0f);
                chestOffset = new Vector3(0f, -0.06f, 0f);
            }

            if (wantBounce)
            {
                if (elapsedSec < 1.5f)
                {
                    // 0.0 - 1.5s: Crisp 24cm jump (0.34s) + 1.16s dead-stop (shows calibrated 007 tayuntayun ring!)
                    if (elapsedSec < 0.34f)
                    {
                        chestOffset.y += Mathf.Sin((elapsedSec / 0.34f) * Mathf.PI) * 0.24f;
                    }
                }
                else
                {
                    // 1.5 - 3.0s: Crisp side-step (14cm) + 30 deg twist (0.36s) + 1.14s dead-stop
                    float lt = elapsedSec - 1.5f;
                    if (lt < 0.36f)
                    {
                        float s = Mathf.Sin((lt / 0.36f) * Mathf.PI);
                        chestOffset.x += s * 0.14f;
                        targetRot = Quaternion.Euler(0f, s * 30f, 0f);
                    }
                }
            }

            Quaternion nextRot = wantBounce
                ? targetRot
                : Quaternion.Slerp(posturePivot.rotation, targetRot, 1f - Mathf.Exp(-7f * dt));
            Vector3 desiredPivotPos = ComputeCenteredPivotPosition(nextRot, chestOffset);
            posturePivot.rotation = nextRot;
            posturePivot.position = wantBounce
                ? desiredPivotPos
                : Vector3.Lerp(posturePivot.position, desiredPivotPos, 1f - Mathf.Exp(-12f * dt));

            // Keep preview camera comfortably framed on chest & upper body across all postures (including Supine!)
            if (previewCamera != null && ctrl.chestBone != null)
            {
                Vector3 desiredCamPos = _initialCamPos + new Vector3(-0.08f, -0.04f, -0.26f);
                Vector3 lookTarget = _initialPivotPos + new Vector3(0f, _chestLocalHeight + 0.03f, 0f);
                if (wantBounce)
                {
                    desiredCamPos.y += chestOffset.y * 0.45f;
                    lookTarget.y += chestOffset.y * 0.45f;
                }
                else if (posture == 1)
                {
                    // Front-side angle during forward lean to show downward gravity hang & hair fall
                    desiredCamPos = _initialCamPos + new Vector3(0.28f, -0.06f, -0.10f);
                    lookTarget = ctrl.chestBone.position + new Vector3(0f, 0.02f, 0f);
                }
                else if (posture == 2)
                {
                    // Elevated front-3/4 close-up during supine (5.0-7.0s) so outward lateral spread & flattening are crystal clear!
                    desiredCamPos = _initialCamPos + new Vector3(0.14f, 0.46f, -0.46f);
                    lookTarget = ctrl.chestBone.position + new Vector3(0f, 0.02f, 0f);
                }
                previewCamera.position = Vector3.Lerp(previewCamera.position, desiredCamPos, 1f - Mathf.Exp(-6f * dt));
                previewCamera.LookAt(lookTarget, Vector3.up);
            }

            if (handTargetTransform != null)
            {
                if (handPush && ctrl.breastRight != null && ctrl.chestBone != null)
                {
                    // Aim dynamically at the real Breast_R surface scaled to the active body variant!
                    float fwdDist = Mathf.Clamp(ctrl.rigTuning.springLength * 0.46f, 0.065f, 0.105f);
                    Vector3 breastSurface = ctrl.breastRight.position + ctrl.chestBone.forward * fwdDist;
                    if (wantGrab)
                    {
                        float grabT = elapsedSec - 8.6f; // 0..1.4s
                        if (grabT < 0.80f)
                        {
                            // Pull gently forward & slightly outward/upward while holding grab
                            float pull = Mathf.Clamp01(grabT / 0.55f);
                            handTargetTransform.position = breastSurface
                                + ctrl.chestBone.forward * (0.01f + pull * 0.09f)
                                + ctrl.chestBone.right * (-pull * 0.04f)
                                + ctrl.chestBone.up * (pull * 0.04f);
                        }
                        else
                        {
                            // Snap away cleanly after release at 9.40s so free rebound jiggle is unobstructed!
                            handTargetTransform.position = Vector3.Lerp(
                                handTargetTransform.position,
                                breastSurface + new Vector3(-0.24f, 0.05f, 0.25f),
                                1f - Mathf.Exp(-12f * dt));
                        }
                    }
                    else
                    {
                        float localT = elapsedSec - 7.0f;
                        // Press firmly inward past the surface so non-penetrating PhysicsHandFollower lags & pushes back!
                        float pressDepth = 0.03f - Mathf.Sin(localT * 4.5f) * 0.075f;
                        float lateralSweep = Mathf.Sin(localT * 2.5f) * 0.045f;
                        handTargetTransform.position = breastSurface
                            + ctrl.chestBone.forward * pressDepth
                            + ctrl.chestBone.right * lateralSweep;
                    }
                }
                else
                {
                    handTargetTransform.position = Vector3.Lerp(
                        handTargetTransform.position,
                        _initialHandTargetPos + new Vector3(0.45f, -0.10f, 0.10f),
                        1f - Mathf.Exp(-8f * dt));
                }
            }

            if (handContactSource != null)
            {
                handContactSource.isGrabbing = wantGrab && elapsedSec < 9.40f;
            }
        }

        private void OnGUI()
        {
            var ctrl = ActiveController;
            GUILayout.BeginArea(new Rect(14, 14, 390, 340), GUI.skin.box);
            GUILayout.Label("<b>Milltina SoftBody & Physics Hand Test</b>");

            string variantName = (variantInstances != null && _activeVariantIndex < variantInstances.Length && variantInstances[_activeVariantIndex] != null)
                ? variantInstances[_activeVariantIndex].name
                : "None";
            GUILayout.Label($"Variant (F1/F2/F3): {variantName}");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Big100+Cow100")) SelectVariant(0);
            if (GUILayout.Button("Big100+Cow0")) SelectVariant(1);
            if (GUILayout.Button("PlusXL")) SelectVariant(2);
            GUILayout.EndHorizontal();

            string[] postureNames = { "Upright", "Forward 60°", "Supine 85°", "Side 75°" };
            GUILayout.Label($"Posture (1-4): {postureNames[_postureMode]} | Motion (5): {(_motionBounceEnabled ? "ON" : "OFF")}");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("1:Stand")) _postureMode = 0;
            if (GUILayout.Button("2:Lean")) _postureMode = 1;
            if (GUILayout.Button("3:Supine")) _postureMode = 2;
            if (GUILayout.Button("4:Side")) _postureMode = 3;
            if (GUILayout.Button("5:Motion")) _motionBounceEnabled = !_motionBounceEnabled;
            GUILayout.EndHorizontal();

            if (ctrl != null)
            {
                GUILayout.Label($"Contact Mode (C): {ctrl.contactMode} | Grab (G): {(ctrl.enableGrab ? "ON" : "OFF")}");
                GUILayout.BeginHorizontal();
                if (GUILayout.Button($"Mode: {ctrl.contactMode}"))
                {
                    ctrl.contactMode = ctrl.contactMode == ContactInteractionMode.Subtle
                        ? ContactInteractionMode.Full
                        : ContactInteractionMode.Subtle;
                }
                if (GUILayout.Button($"Grab: {(ctrl.enableGrab ? "ON" : "OFF")}"))
                {
                    ctrl.enableGrab = !ctrl.enableGrab;
                }
                if (GUILayout.Button("Reset"))
                {
                    ctrl.ResetSimulationState();
                }
                GUILayout.EndHorizontal();
                GUILayout.Label($"Squish L/R: {ctrl.LastLeftSquish:F2} / {ctrl.LastRightSquish:F2} | Grabbed: {ctrl.IsAnyBreastGrabbed}");
            }

            float lag = physicsHand != null ? physicsHand.CurrentLagDistance : 0f;
            bool pushed = physicsHand != null && physicsHand.IsPushedBack;
            GUILayout.Label($"Hand WASD/QE | AutoSweep (T): {(_autoHandSweep ? "ON" : "OFF")} | Hold Space=Grab");
            GUILayout.Label($"PhysicsHand PushBack: {(pushed ? "PUSHED" : "Free")} (Lag: {lag * 100f:F1} cm)");
            if (GUILayout.Button($"Toggle Hand Auto-Sweep (T): {(_autoHandSweep ? "ON" : "OFF")}"))
            {
                _autoHandSweep = !_autoHandSweep;
            }

            GUILayout.EndArea();
        }
    }
}
