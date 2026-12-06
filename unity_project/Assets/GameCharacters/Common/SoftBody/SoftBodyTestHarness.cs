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
        public Transform handTargetTransform;
        public PhysicsHandFollower physicsHand;
        public SoftBodyContactSource handContactSource;

        [Header("Simulation Settings")]
        public float handMoveSpeed = 0.55f;
        public float bounceAmplitude = 0.055f;
        public float bounceFrequency = 2.2f;

        private int _activeVariantIndex = 0;
        private int _postureMode = 0; // 0=Upright, 1=ForwardLean, 2=Supine, 3=SideLying
        private bool _motionBounceEnabled = true;
        private bool _autoHandSweep = false;
        private Vector3 _initialPivotPos;
        private Vector3 _initialHandTargetPos;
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
            SelectVariant(0);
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
            Vector3 basePos = _initialPivotPos;
            switch (_postureMode)
            {
                case 1: // Forward lean 60 deg
                    targetRot = Quaternion.Euler(60f, 0f, 0f);
                    basePos += new Vector3(0f, 0.25f, 0f);
                    break;
                case 2: // Supine (lying back 85 deg)
                    targetRot = Quaternion.Euler(-85f, 0f, 0f);
                    basePos += new Vector3(0f, 0.65f, 0.35f);
                    break;
                case 3: // Side-lying 75 deg
                    targetRot = Quaternion.Euler(0f, 0f, 75f);
                    basePos += new Vector3(0f, 0.55f, 0f);
                    break;
            }

            if (_motionBounceEnabled)
            {
                float t = Time.time * bounceFrequency * Mathf.PI * 2f;
                basePos.y += Mathf.Sin(t) * bounceAmplitude;
                basePos.z += Mathf.Cos(t * 0.5f) * (bounceAmplitude * 0.7f);
            }

            posturePivot.rotation = Quaternion.Slerp(posturePivot.rotation, targetRot, 1f - Mathf.Exp(-6f * Time.deltaTime));
            posturePivot.position = Vector3.Lerp(posturePivot.position, basePos, 1f - Mathf.Exp(-8f * Time.deltaTime));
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
        ///   0.0 - 2.5s : Upright + vertical/forward bounce (tayuntayun_soft)
        ///   2.5 - 4.5s : Forward lean 60 deg (gravity sag)
        ///   4.5 - 6.5s : Supine 85 deg (gravity spread)
        ///   6.5 - 8.0s : Upright + Physics Hand push in Subtle mode (non-penetrating push-back)
        ///   8.0 - 9.2s : Upright + Physics Hand push in Full mode (expressive squish)
        ///   9.2 - 10.0s: Upright + Grab ON pull & release
        /// </summary>
        public void PrepareDeterministicDemo()
        {
            if (posturePivot != null) _initialPivotPos = posturePivot.position;
            if (handTargetTransform != null) _initialHandTargetPos = handTargetTransform.position;
            SelectVariant(0);
            _sweepPhase = 0f;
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

            if (elapsedSec < 2.5f)
            {
                posture = 0;
                wantBounce = true;
            }
            else if (elapsedSec < 4.5f)
            {
                posture = 1; // Forward lean 60 deg
            }
            else if (elapsedSec < 6.5f)
            {
                posture = 2; // Supine 85 deg
            }
            else if (elapsedSec < 8.0f)
            {
                posture = 0;
                handPush = true;
                mode = ContactInteractionMode.Subtle;
            }
            else if (elapsedSec < 9.2f)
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
            Vector3 basePos = _initialPivotPos;
            if (posture == 1)
            {
                targetRot = Quaternion.Euler(60f, 0f, 0f);
                basePos += new Vector3(0f, 0.25f, 0f);
            }
            else if (posture == 2)
            {
                targetRot = Quaternion.Euler(-85f, 0f, 0f);
                basePos += new Vector3(0f, 0.65f, 0.35f);
            }

            if (wantBounce)
            {
                float t = elapsedSec * bounceFrequency * Mathf.PI * 2f;
                basePos.y += Mathf.Sin(t) * bounceAmplitude;
                basePos.z += Mathf.Cos(t * 0.5f) * (bounceAmplitude * 0.7f);
            }

            posturePivot.rotation = Quaternion.Slerp(posturePivot.rotation, targetRot, 1f - Mathf.Exp(-7f * dt));
            posturePivot.position = Vector3.Lerp(posturePivot.position, basePos, 1f - Mathf.Exp(-9f * dt));

            if (handTargetTransform != null)
            {
                if (handPush)
                {
                    float localT = elapsedSec - 6.5f;
                    // Push straight toward chest surface (z moves from +0.23 toward +0.02 so physics hand is visibly blocked & pushed back!)
                    float zOffset = wantGrab
                        ? -0.05f + Mathf.Sin((elapsedSec - 9.2f) * 6f) * 0.08f
                        : -0.14f - Mathf.Sin(localT * 4.2f) * 0.06f;
                    float xOffset = Mathf.Sin(localT * 2.6f) * 0.07f;
                    handTargetTransform.position = _initialHandTargetPos + new Vector3(xOffset, 0.0f, zOffset);
                }
                else
                {
                    handTargetTransform.position = Vector3.Lerp(
                        handTargetTransform.position,
                        _initialHandTargetPos + new Vector3(0.28f, 0f, 0.12f),
                        1f - Mathf.Exp(-8f * dt));
                }
            }

            if (handContactSource != null)
            {
                handContactSource.isGrabbing = wantGrab && elapsedSec < 9.75f;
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
            if (GUILayout.Button("Big0+Cow100")) SelectVariant(2);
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
