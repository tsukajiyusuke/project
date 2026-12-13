using UnityEngine;

namespace VRGame.SoftBody
{
    /// <summary>
    /// Reusable, runtime-safe post-Animator upper-body height adapter for all-fours motions across
    /// Milltina's 3 official body variants (Big100_Cow0, Big100_Cow100, Cow100_PlusXL):
    ///   - Cow100 (cowT=1, xlT=0): deltaY = 0.000m (no-op, 100% bit-identical)
    ///   - Cow0   (cowT=0, xlT=0): lowers upper torso slightly so smaller breasts stay firmly engaged
    ///   - PlusXL (cowT=1, xlT=1): raises upper torso slightly so larger breasts avoid over-squish breakage
    /// Keeps knees/shins/feet 100% locked on the floor, re-solves 2-bone analytical Arm IK so hands stay
    /// planted on the floor without hyperextension, and preserves world-space forward head gaze.
    /// </summary>
    public static class AllFoursUpperBodyPostureRig
    {
        public const float DefaultCow0DeltaY = -0.015f;
        public const float DefaultPlusXlDeltaY = +0.005f;
        public const float DefaultPlusXlKneeBackShift = 0.045f;

        /// <summary>
        /// Computes the variant-calibrated chest height offset (meters) using Milltina's fixed
        /// 3-variant breakpoints (Cow0: r=0.060/cow=0, Cow100: r=0.068/cow=100, PlusXL: r=0.082/cow=100).
        /// </summary>
        public static float GetRecommendedChestDeltaY(
            SoftBodyBreastController ctrl,
            float cow0DeltaY = DefaultCow0DeltaY,
            float plusXlDeltaY = DefaultPlusXlDeltaY)
        {
            if (ctrl == null) return 0f;
            float cowT = Mathf.Clamp01(ctrl.rigTuning.breastsCowWeight / 100f);
            float xlT = Mathf.Clamp01((ctrl.rigTuning.collisionRadius - 0.072f) / 0.008f);
            float baseDelta = Mathf.Lerp(cow0DeltaY, 0f, cowT);
            return Mathf.Lerp(baseDelta, plusXlDeltaY, xlT);
        }

        /// <summary>
        /// Computes variant-calibrated backward knee shift (meters, > 0 moves knees toward -Z) so PlusXL's
        /// thighs/knees stay completely clear of the supine partner's pelvis/legs (0.0m on Cow0 & Cow100).
        /// </summary>
        public static float GetRecommendedKneeBackShift(
            SoftBodyBreastController ctrl,
            float plusXlKneeBackShift = DefaultPlusXlKneeBackShift)
        {
            if (ctrl == null) return 0f;
            float xlT = Mathf.Clamp01((ctrl.rigTuning.collisionRadius - 0.072f) / 0.008f);
            return Mathf.Lerp(0f, plusXlKneeBackShift, xlT);
        }

        /// <summary>
        /// Applies a smooth, floor-grounded upper-body height shift and optional backward knee shift right after
        /// Animator / PlayableGraph evaluation and BEFORE VRMSpringBone / SoftBodyBreastController.
        /// </summary>
        public static void ApplyUpperBodyHeightDelta(
            Animator animator,
            float chestHeightDeltaMeters,
            out float achievedChestDeltaY,
            out float maxArmReachRatio,
            float maxReachRatio = 0.955f,
            float kneeBackShiftMeters = 0f)
        {
            achievedChestDeltaY = 0f;
            maxArmReachRatio = 0f;
            if (animator == null || !animator.isHuman || (Mathf.Abs(chestHeightDeltaMeters) < 1e-5f && Mathf.Abs(kneeBackShiftMeters) < 1e-5f))
                return;

            Transform hips = animator.GetBoneTransform(HumanBodyBones.Hips);
            Transform chest = animator.GetBoneTransform(HumanBodyBones.Chest);
            Transform neck = animator.GetBoneTransform(HumanBodyBones.Neck);
            Transform head = animator.GetBoneTransform(HumanBodyBones.Head);
            Transform lUpperLeg = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
            Transform rUpperLeg = animator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
            Transform lKnee = animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
            Transform rKnee = animator.GetBoneTransform(HumanBodyBones.RightLowerLeg);
            Transform lFoot = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
            Transform rFoot = animator.GetBoneTransform(HumanBodyBones.RightFoot);
            Transform lUpperArm = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            Transform lLowerArm = animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
            Transform lHand = animator.GetBoneTransform(HumanBodyBones.LeftHand);
            Transform lShoulder = animator.GetBoneTransform(HumanBodyBones.LeftShoulder);
            Transform rUpperArm = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
            Transform rLowerArm = animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
            Transform rHand = animator.GetBoneTransform(HumanBodyBones.RightHand);
            Transform rShoulder = animator.GetBoneTransform(HumanBodyBones.RightShoulder);
            if (hips == null || chest == null) return;

            // 1) Snapshot pre-adjustment world anchors (legs, hands, elbow poles, head orientation, chest Y)
            float chestYBefore = chest.position.y;
            Quaternion savedLUpperLegW = lUpperLeg != null ? lUpperLeg.rotation : Quaternion.identity;
            Quaternion savedRUpperLegW = rUpperLeg != null ? rUpperLeg.rotation : Quaternion.identity;
            Quaternion savedLFootW = lFoot != null ? lFoot.rotation : Quaternion.identity;
            Quaternion savedRFootW = rFoot != null ? rFoot.rotation : Quaternion.identity;
            Quaternion savedHeadRotW = head != null ? head.rotation : Quaternion.identity;

            bool hasLegs = lUpperLeg != null && rUpperLeg != null && lKnee != null && rKnee != null && lFoot != null && rFoot != null;
            Vector3 lKneePos0 = hasLegs ? lKnee.position : Vector3.zero;
            Vector3 rKneePos0 = hasLegs ? rKnee.position : Vector3.zero;
            Vector3 lFootPos0 = hasLegs ? lFoot.position : Vector3.zero;
            Vector3 rFootPos0 = hasLegs ? rFoot.position : Vector3.zero;
            float lThighLen = hasLegs ? Vector3.Distance(lUpperLeg.position, lKnee.position) : 0.258f;
            float rThighLen = hasLegs ? Vector3.Distance(rUpperLeg.position, rKnee.position) : 0.258f;
            float lShinLen = hasLegs ? Vector3.Distance(lKnee.position, lFoot.position) : 0.273f;
            float rShinLen = hasLegs ? Vector3.Distance(rKnee.position, rFoot.position) : 0.273f;

            bool hasLArm = lUpperArm != null && lLowerArm != null && lHand != null;
            bool hasRArm = rUpperArm != null && rLowerArm != null && rHand != null;
            Vector3 lHandPosW = hasLArm ? lHand.position : Vector3.zero;
            Quaternion lHandRotW = hasLArm ? lHand.rotation : Quaternion.identity;
            Vector3 lPoleW = hasLArm ? (lLowerArm.position - 0.5f * (lUpperArm.position + lHand.position)) : Vector3.back;
            float lLen1 = hasLArm ? Vector3.Distance(lUpperArm.position, lLowerArm.position) : 0.25f;
            float lLen2 = hasLArm ? Vector3.Distance(lLowerArm.position, lHand.position) : 0.23f;

            Vector3 rHandPosW = hasRArm ? rHand.position : Vector3.zero;
            Quaternion rHandRotW = hasRArm ? rHand.rotation : Quaternion.identity;
            Vector3 rPoleW = hasRArm ? (rLowerArm.position - 0.5f * (rUpperArm.position + rHand.position)) : Vector3.back;
            float rLen1 = hasRArm ? Vector3.Distance(rUpperArm.position, rLowerArm.position) : 0.25f;
            float rLen2 = hasRArm ? Vector3.Distance(rLowerArm.position, rHand.position) : 0.23f;

            // 1b) Optional backward knee shift (PlusXL): moves floor-planted knees back toward -Z,
            //     lowers Hips cleanly along the rigid femur arc, and keeps shins/feet flat on floor!
            bool didKneeShift = hasLegs && Mathf.Abs(kneeBackShiftMeters) > 1e-5f;
            Vector3 targetLKnee = lKneePos0 - new Vector3(0f, 0f, kneeBackShiftMeters);
            Vector3 targetRKnee = rKneePos0 - new Vector3(0f, 0f, kneeBackShiftMeters);
            if (didKneeShift)
            {
                float avgThigh = 0.5f * (lThighLen + rThighLen);
                float hipCurY = 0.5f * (lUpperLeg.position.y + rUpperLeg.position.y);
                float hipCurZ = 0.5f * (lUpperLeg.position.z + rUpperLeg.position.z);
                float kneeY = 0.5f * (targetLKnee.y + targetRKnee.y);
                float kneeZ = 0.5f * (targetLKnee.z + targetRKnee.z);
                float dx = 0.5f * (Mathf.Abs(lUpperLeg.position.x - targetLKnee.x) + Mathf.Abs(rUpperLeg.position.x - targetRKnee.x));
                float dz = hipCurZ - kneeZ;
                float maxHoriz = avgThigh * 0.92f;
                float horizSq = Mathf.Min(dz * dz + dx * dx, maxHoriz * maxHoriz);
                float desiredHipY = kneeY + Mathf.Sqrt(Mathf.Max(1e-4f, avgThigh * avgThigh - horizSq));
                hips.position += new Vector3(0f, desiredHipY - hipCurY, 0f);
            }

            // 2) Pitch Hips around world +X so Chest reaches exact (chestYBefore + chestHeightDeltaMeters)
            //    (Unity LH coords: -angle around +X pitches +Z UP; +angle pitches +Z DOWN)
            float targetChestY = chestYBefore + chestHeightDeltaMeters;
            float maxPitchAbs = didKneeShift ? 18f : 14f;
            Vector3 lever = chest.position - hips.position;
            float horizLever = Mathf.Max(0.12f, Mathf.Abs(lever.z));
            float neededDeltaY = targetChestY - chest.position.y;
            float sinA = Mathf.Clamp(neededDeltaY / horizLever, -0.55f, 0.55f);
            float pitchUpDeg = Mathf.Clamp(Mathf.Asin(sinA) * Mathf.Rad2Deg, -maxPitchAbs, maxPitchAbs);
            hips.rotation = Quaternion.AngleAxis(-pitchUpDeg, Vector3.right) * hips.rotation;

            // One quick refinement iteration so achieved chest delta matches requested delta sub-millimeter
            float errY = targetChestY - chest.position.y;
            if (Mathf.Abs(errY) > 0.0005f)
            {
                float corrDeg = Mathf.Clamp(Mathf.Asin(Mathf.Clamp(errY / horizLever, -0.30f, 0.30f)) * Mathf.Rad2Deg, -8f, 8f);
                hips.rotation = Quaternion.AngleAxis(-corrDeg, Vector3.right) * hips.rotation;
            }
            achievedChestDeltaY = chest.position.y - chestYBefore;

            // 3) Re-anchor legs on floor:
            //    - Without knee shift: restore UpperLeg world rotations so knees/shins/feet stay 0.00mm locked
            //    - With knee shift: re-solve rigid thigh -> shifted floor knee -> flat floor shin/foot
            if (didKneeShift)
            {
                SolveShiftedKneelingLeg(lUpperLeg, lKnee, lFoot, targetLKnee, lFootPos0.x, lFootPos0.y, lShinLen, savedLFootW);
                SolveShiftedKneelingLeg(rUpperLeg, rKnee, rFoot, targetRKnee, rFootPos0.x, rFootPos0.y, rShinLen, savedRFootW);
            }
            else
            {
                if (lUpperLeg != null) lUpperLeg.rotation = savedLUpperLegW;
                if (rUpperLeg != null) rUpperLeg.rotation = savedRUpperLegW;
            }

            // 3b) When upper body pitch/height raises shoulders toward full arm reach (e.g. PlusXL knee-back + lift),
            //     gently depress clavicles toward the floor only by the exact amount needed so palms NEVER lift off the floor!
            bool raisedUpper = chestHeightDeltaMeters > 0.001f || didKneeShift;
            float activeMaxReach = raisedUpper ? Mathf.Max(maxReachRatio, 0.985f) : maxReachRatio;
            if (raisedUpper)
            {
                if (lShoulder != null && hasLArm)
                {
                    float curDist = Vector3.Distance(lUpperArm.position, lHandPosW);
                    float maxComfort = (lLen1 + lLen2) * 0.955f;
                    float needM = curDist - maxComfort;
                    if (needM > 0.0005f)
                    {
                        float clavLen = Mathf.Max(0.055f, Vector3.Distance(lShoulder.position, lUpperArm.position));
                        float dropDeg = Mathf.Clamp((needM / clavLen) * Mathf.Rad2Deg * 1.25f, 0f, 24f);
                        Vector3 curDir = (lUpperArm.position - lShoulder.position).normalized;
                        Vector3 downAxis = Vector3.Cross(curDir, Vector3.down);
                        if (downAxis.sqrMagnitude > 1e-6f)
                            lShoulder.rotation = Quaternion.AngleAxis(dropDeg, downAxis.normalized) * lShoulder.rotation;
                    }
                }
                if (rShoulder != null && hasRArm)
                {
                    float curDist = Vector3.Distance(rUpperArm.position, rHandPosW);
                    float maxComfort = (rLen1 + rLen2) * 0.955f;
                    float needM = curDist - maxComfort;
                    if (needM > 0.0005f)
                    {
                        float clavLen = Mathf.Max(0.055f, Vector3.Distance(rShoulder.position, rUpperArm.position));
                        float dropDeg = Mathf.Clamp((needM / clavLen) * Mathf.Rad2Deg * 1.25f, 0f, 24f);
                        Vector3 curDir = (rUpperArm.position - rShoulder.position).normalized;
                        Vector3 downAxis = Vector3.Cross(curDir, Vector3.down);
                        if (downAxis.sqrMagnitude > 1e-6f)
                            rShoulder.rotation = Quaternion.AngleAxis(dropDeg, downAxis.normalized) * rShoulder.rotation;
                    }
                }
            }

            // 4) Re-solve 2-bone analytical Arm IK so hands stay grounded on floor (never floating, never hyperextending!)
            if (hasLArm)
            {
                float rL = SolveGroundedTwoBoneArmIK(lUpperArm, lLowerArm, lHand, lHandPosW, lPoleW, lHandRotW, lLen1, lLen2, activeMaxReach);
                if (rL > maxArmReachRatio) maxArmReachRatio = rL;
            }
            if (hasRArm)
            {
                float rR = SolveGroundedTwoBoneArmIK(rUpperArm, rLowerArm, rHand, rHandPosW, rPoleW, rHandRotW, rLen1, rLen2, activeMaxReach);
                if (rR > maxArmReachRatio) maxArmReachRatio = rR;
            }

            // 5) Restore world-space forward head gaze cleanly split across Neck (40%) and Head (60%)
            if (head != null)
            {
                Quaternion deltaHeadW = savedHeadRotW * Quaternion.Inverse(head.rotation);
                if (neck != null)
                {
                    Quaternion neckShare = Quaternion.Slerp(Quaternion.identity, deltaHeadW, 0.40f);
                    neck.rotation = neckShare * neck.rotation;
                }
                head.rotation = savedHeadRotW;
            }
        }

        private static float SolveGroundedTwoBoneArmIK(
            Transform upperArm,
            Transform lowerArm,
            Transform hand,
            Vector3 desiredHandPosW,
            Vector3 elbowPoleHintW,
            Quaternion desiredHandRotW,
            float len1,
            float len2,
            float maxReachRatio)
        {
            Vector3 rootPos = upperArm.position;
            float maxLen = (len1 + len2) * Mathf.Clamp(maxReachRatio, 0.85f, 0.99f);
            float minLen = Mathf.Abs(len1 - len2) + 0.015f;

            Vector3 targetPos = desiredHandPosW;
            float rawDist = Vector3.Distance(rootPos, targetPos);
            float reachRatio = rawDist / Mathf.Max(1e-4f, len1 + len2);

            // If raising the chest makes the arm reach exceed maxLen, slide hand horizontally along the FLOOR
            // toward the shoulder's XZ projection so hand stays 100% grounded on floor with soft elbow bend!
            if (rawDist > maxLen)
            {
                float dy = targetPos.y - rootPos.y;
                float availHorizSq = maxLen * maxLen - dy * dy;
                if (availHorizSq > 1e-5f)
                {
                    Vector2 horiz = new Vector2(targetPos.x - rootPos.x, targetPos.z - rootPos.z);
                    float curH = horiz.magnitude;
                    float maxH = Mathf.Sqrt(availHorizSq);
                    if (curH > maxH && curH > 1e-5f)
                    {
                        horiz = horiz * (maxH / curH);
                        targetPos = new Vector3(rootPos.x + horiz.x, desiredHandPosW.y, rootPos.z + horiz.y);
                    }
                }
                else
                {
                    Vector3 dir = (targetPos - rootPos).normalized;
                    targetPos = rootPos + dir * maxLen;
                }
            }

            Vector3 toTarget = targetPos - rootPos;
            float d = Mathf.Clamp(toTarget.magnitude, minLen, maxLen);
            Vector3 dirNorm = toTarget.sqrMagnitude > 1e-8f ? toTarget.normalized : Vector3.down;

            float cosA = Mathf.Clamp((len1 * len1 + d * d - len2 * len2) / Mathf.Max(1e-6f, 2f * len1 * d), -1f, 1f);
            float sinA = Mathf.Sqrt(Mathf.Max(0f, 1f - cosA * cosA));

            Vector3 poleProj = elbowPoleHintW - dirNorm * Vector3.Dot(elbowPoleHintW, dirNorm);
            if (poleProj.sqrMagnitude < 1e-6f)
            {
                poleProj = Vector3.back - dirNorm * Vector3.Dot(Vector3.back, dirNorm);
                if (poleProj.sqrMagnitude < 1e-6f) poleProj = Vector3.right;
            }
            poleProj.Normalize();

            Vector3 desiredElbowPos = rootPos + dirNorm * (len1 * cosA) + poleProj * (len1 * sinA);

            Vector3 curUpperDir = (lowerArm.position - upperArm.position).normalized;
            Vector3 newUpperDir = (desiredElbowPos - upperArm.position).normalized;
            if (curUpperDir.sqrMagnitude > 1e-6f && newUpperDir.sqrMagnitude > 1e-6f)
            {
                upperArm.rotation = Quaternion.FromToRotation(curUpperDir, newUpperDir) * upperArm.rotation;
            }

            Vector3 curLowerDir = (hand.position - lowerArm.position).normalized;
            Vector3 newLowerDir = (targetPos - lowerArm.position).normalized;
            if (curLowerDir.sqrMagnitude > 1e-6f && newLowerDir.sqrMagnitude > 1e-6f)
            {
                lowerArm.rotation = Quaternion.FromToRotation(curLowerDir, newLowerDir) * lowerArm.rotation;
            }

            hand.rotation = desiredHandRotW;
            return reachRatio;
        }

        private static void SolveShiftedKneelingLeg(
            Transform upperLeg,
            Transform knee,
            Transform foot,
            Vector3 targetKneePosW,
            float targetFootX,
            float targetFootY,
            float shinLen,
            Quaternion savedFootRotW)
        {
            if (upperLeg == null || knee == null || foot == null) return;
            // Aim thigh cleanly from hip socket to shifted floor knee
            Vector3 curThighDir = (knee.position - upperLeg.position).normalized;
            Vector3 desThighDir = (targetKneePosW - upperLeg.position).normalized;
            if (curThighDir.sqrMagnitude > 1e-6f && desThighDir.sqrMagnitude > 1e-6f)
            {
                upperLeg.rotation = Quaternion.FromToRotation(curThighDir, desThighDir) * upperLeg.rotation;
            }

            // Aim shin flat backward (-Z) along floor from actual knee position to floor foot
            Vector3 actualKnee = knee.position;
            float dxF = targetFootX - actualKnee.x;
            float dyF = targetFootY - actualKnee.y;
            float backZ = Mathf.Sqrt(Mathf.Max(1e-4f, shinLen * shinLen - dxF * dxF - dyF * dyF));
            Vector3 targetFootPosW = new Vector3(targetFootX, targetFootY, actualKnee.z - backZ);

            Vector3 curShinDir = (foot.position - actualKnee).normalized;
            Vector3 desShinDir = (targetFootPosW - actualKnee).normalized;
            if (curShinDir.sqrMagnitude > 1e-6f && desShinDir.sqrMagnitude > 1e-6f)
            {
                knee.rotation = Quaternion.FromToRotation(curShinDir, desShinDir) * knee.rotation;
            }
            foot.rotation = savedFootRotW;
        }
    }
}
