using UnityEngine;

namespace VRGame.SoftBody
{
    /// <summary>
    /// Shared runtime &amp; editor helper for a groin-root-fixed supine vertical GPZ plug
    /// that smoothly tracks the live breast cleavage laterally (yaw swing around its fixed root)
    /// while preserving the solved sternum-safe headward pitch.
    /// </summary>
    public static class SupinePlugCleavageTracker
    {
        public static bool TryComputeCleavageMidWorld(
            SoftBodyBreastController ctrl,
            float tipBlend,
            out Vector3 cleavageMidW)
        {
            cleavageMidW = Vector3.zero;
            if (ctrl == null || ctrl.breastLeft == null || ctrl.breastRight == null)
                return false;

            Vector3 rootMid = 0.5f * (ctrl.breastLeft.position + ctrl.breastRight.position);
            if (ctrl.breastTipLeft != null && ctrl.breastTipRight != null)
            {
                Vector3 tipMid = 0.5f * (ctrl.breastTipLeft.position + ctrl.breastTipRight.position);
                cleavageMidW = Vector3.Lerp(rootMid, tipMid, Mathf.Clamp01(tipBlend));
            }
            else
            {
                cleavageMidW = rootMid;
            }
            return true;
        }

        public static void SolveRootFixedFollowPoseFromTarget(
            Vector3 plugBaseW,
            Vector3 baseAxisW,
            Quaternion baseRotW,
            float plugLengthM,
            Vector3 cleavageTargetW,
            float maxYawDeg,
            out Vector3 liveAxisW,
            out Vector3 liveTipW,
            out Quaternion liveRotW,
            out float liveYawDeg)
        {
            Vector3 normBaseAxis = baseAxisW.sqrMagnitude > 1e-8f ? baseAxisW.normalized : Vector3.up;
            Vector3 rel = cleavageTargetW - plugBaseW;
            // Use horizontal Z-projection onto the tilted shaft (avoids low-hanging breast Y dragging dot(rel, axis) down and overshooting yaw!)
            float dAlongZ = rel.z / Mathf.Max(0.35f, normBaseAxis.z);
            float dAlong = Mathf.Clamp(dAlongZ, 0.072f, plugLengthM * 0.95f);
            float dx = rel.x;

            float clampedMaxDeg = Mathf.Clamp(maxYawDeg, 0f, 55f);
            float maxSin = Mathf.Sin(clampedMaxDeg * Mathf.Deg2Rad);
            float sinYaw = Mathf.Clamp(dx / dAlong, -maxSin, maxSin);
            float cosYaw = Mathf.Sqrt(Mathf.Max(0.01f, 1f - sinYaw * sinYaw));

            Vector3 sagAxis = new Vector3(0f, normBaseAxis.y, normBaseAxis.z);
            float sagMag = sagAxis.magnitude;
            if (sagMag > 1e-5f) sagAxis /= sagMag;
            else sagAxis = Vector3.up;

            // Gently pitch headward proportional to |yaw| so swung plug tip always clears the lowered ribcage/sternum
            float yawDeg = Mathf.Asin(Mathf.Clamp(sinYaw, -1f, 1f)) * Mathf.Rad2Deg;
            float baseTiltRad = Mathf.Atan2(sagAxis.z, sagAxis.y);
            float extraHeadTiltRad = Mathf.Abs(yawDeg) * 0.25f * Mathf.Deg2Rad;
            float liveTiltRad = Mathf.Min(baseTiltRad + extraHeadTiltRad, 74f * Mathf.Deg2Rad);
            Vector3 tiltedSag = new Vector3(0f, Mathf.Cos(liveTiltRad), Mathf.Sin(liveTiltRad));

            liveAxisW = new Vector3(sinYaw, tiltedSag.y * cosYaw, tiltedSag.z * cosYaw).normalized;
            liveTipW = plugBaseW + liveAxisW * plugLengthM;
            liveRotW = Quaternion.FromToRotation(normBaseAxis, liveAxisW) * baseRotW;
            liveYawDeg = yawDeg;
        }

        /// <summary>
        /// Computes the root-fixed live plug pose whose shaft tracks the live breast cleavage X position.
        /// Plug base remains strictly fixed at <paramref name="plugBaseW"/>; only the shaft swings laterally
        /// within ±<paramref name="maxYawDeg"/> while keeping sternum clearance safe (cos(yaw) <= 1).
        /// </summary>
        public static void SolveRootFixedFollowPose(
            Vector3 plugBaseW,
            Vector3 baseAxisW,
            Quaternion baseRotW,
            float plugLengthM,
            SoftBodyBreastController ctrl,
            float maxYawDeg,
            out Vector3 liveAxisW,
            out Vector3 liveTipW,
            out Quaternion liveRotW,
            out float liveYawDeg,
            float tipBlend = 1.0f)
        {
            Vector3 normBaseAxis = baseAxisW.sqrMagnitude > 1e-8f ? baseAxisW.normalized : Vector3.up;
            liveAxisW = normBaseAxis;
            liveTipW = plugBaseW + normBaseAxis * plugLengthM;
            liveRotW = baseRotW;
            liveYawDeg = 0f;

            if (!TryComputeCleavageMidWorld(ctrl, tipBlend, out Vector3 cleavW))
                return;

            SolveRootFixedFollowPoseFromTarget(
                plugBaseW, normBaseAxis, baseRotW, plugLengthM, cleavW, maxYawDeg,
                out liveAxisW, out liveTipW, out liveRotW, out liveYawDeg);
        }
    }
}
