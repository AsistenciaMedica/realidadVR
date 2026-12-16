using UnityEngine;

namespace EmergencyVR.Patient.Presentation
{
    // Recovery position (RCUK / ERC), computed from this patient's own bones and skin:
    // lower hip and shoulder on the floor, trunk on its side tipped slightly forward, upper hip and knee at right angles with the
    // knee on the floor, lower leg almost straight, lower arm at right angles with the elbow bent and the palm up, back of the
    // upper hand under the lower cheek and the head tilted back. The final pose is solved once (a few skin bakes, never per
    // frame) and the roll towards the rescuer is played as a timed blend of that pose.
    public sealed partial class ArticulatedPatient
    {
        const float RecoveryRoll = 98f;          // degrees about the long axis: just past side-lying, chest tipped a little forward
        const float RecoverySeconds = 2.3f;      // the whole manoeuvre, arm and knee first, then the roll
        const float AirwayExtension = 16f;       // head tilted back to keep the airway open
        const int Trunk = 0, HeadRegion = 1, UpperArmRegion = 2, ForearmRegion = 4, HandRegion = 6, ThighRegion = 8, CalfRegion = 10, FootRegion = 12, Regions = 14;
        float recoveryProgress, recoverySign = 1;
        bool recoveryReady, recoverySideChosen;
        int recoveryBottom;
        Vector3 recoveryLift, recoveryOrigin; Quaternion recoveryOrientation; Mesh recoveryMesh;
        // Cached final pose: local rotations of the limbs, neck, head and clavicles (indices 14-15).
        Transform[] recoveryBones; readonly Quaternion[] recoveryPose = new Quaternion[16];
        // Skin measurement buffers (filled only while solving the pose).
        Mesh recoverySample, regionMesh; byte[] vertexRegion;
        readonly System.Collections.Generic.List<Vector3> bakedVertices = new System.Collections.Generic.List<Vector3>();
        readonly float[] regionLow = new float[Regions], regionHigh = new float[Regions];
        readonly Vector3[] regionLowPoint = new Vector3[Regions];
        Transform head, leftToe, rightToe, leftCheek, rightCheek;
        Vector3 cheekProbe; float cheekLow;
        /// <summary>0 lying on the back, 1 settled in the recovery position.</summary>
        public float RecoveryProgress => recoveryProgress;
        public int RecoveryLowerSide => recoveryBottom;

        static float Ease(float t) { t = Mathf.Clamp01(t); return t * t * (3 - 2 * t); }
        float RollWeight => Ease((recoveryProgress - .3f) / .7f);

        /// <summary>Advances the manoeuvre; returns true while the recovery pose owns the skeleton root.</summary>
        bool UpdateRecovery(bool wanted, ref Quaternion targetRotation, ref Vector3 targetPosition)
        {
            if (wanted && (!recoveryReady || recoveryMesh != rig.face.sharedMesh ||
                (recoveryOrigin - transform.position).sqrMagnitude > .000001f || Quaternion.Angle(recoveryOrientation, transform.rotation) > .1f))
                SolveRecoveryPose();
            recoveryProgress = Mathf.MoveTowards(recoveryProgress, wanted && recoveryReady ? 1 : 0, Time.deltaTime / RecoverySeconds);
            if (recoveryProgress <= 0) { recoverySideChosen = false; if (!wanted) recoveryReady = false; return false; }
            float roll = RollWeight;
            targetRotation = Quaternion.AngleAxis(recoverySign * RecoveryRoll * roll, Vector3.forward) * rootRotation;
            targetPosition = rootPosition + recoveryLift * LiftCurve(roll);
            return true;
        }

        // Height of the long axis while rolling over the edge of the shoulder: an elliptical trunk section (wider than deep),
        // normalised to the measured final lift, so the body stays on the floor during the roll instead of sinking or floating.
        static float LiftCurve(float roll)
        {
            const float ratio = 1.6f;
            float Support(float degrees) { float a = degrees * Mathf.Deg2Rad; return Mathf.Sqrt(ratio * ratio * Mathf.Sin(a) * Mathf.Sin(a) + Mathf.Cos(a) * Mathf.Cos(a)); }
            float final = Support(RecoveryRoll) - 1;
            return final < .001f ? roll : (Support(RecoveryRoll * roll) - 1) / final;
        }

        /// <summary>Blends the limbs, neck and head from the lying pose already applied this frame to the cached recovery pose.</summary>
        void ApplyRecoveryBlend()
        {
            if (recoveryProgress <= 0 || !recoveryReady) return;
            float u = recoveryProgress, roll = RollWeight;
            int bottom = recoveryBottom, top = 1 - bottom;
            // Far arm first (back of the hand to the near cheek), near arm out at right angles on the floor, far knee up, then the roll.
            // Elbow bends before the shoulder swings, so the hand travels close over the chest instead of high in the air.
            Blend(top, 2, Ease(u / .3f)); Blend(top, 4, Ease(u / .35f)); Blend(top, 0, Ease((u - .05f) / .45f));
            float nearArm = Ease(u / .35f);
            // The near arm stays where it was laid on the floor while the body rolls over it: undo the roll still to come.
            Blend(bottom, 14, nearArm);
            var axis = skeleton.parent.TransformDirection(Vector3.forward);
            var held = Quaternion.AngleAxis(recoverySign * RecoveryRoll * (1 - roll), axis) * (upperArms[bottom].parent.rotation * recoveryPose[bottom]);
            upperArms[bottom].localRotation = Quaternion.Slerp(upperArms[bottom].localRotation, Quaternion.Inverse(upperArms[bottom].parent.rotation) * held, nearArm);
            Blend(bottom, 2, nearArm); Blend(bottom, 4, nearArm);
            // Far knee bent first with the foot near the floor (knee up), then the hip flexes as the body rolls onto its side.
            // The knee never bends more than the hip allows with the foot on the floor (knee flexion ~ twice hip flexion).
            float farHip = Ease((u - .05f) / .6f), farKnee = Mathf.Min(Ease((u - .05f) / .35f), farHip * 1.8f);
            Blend(top, 6, farHip); Blend(top, 8, farKnee); Blend(top, 10, farKnee);
            Blend(bottom, 6, roll); Blend(bottom, 8, roll); Blend(bottom, 10, roll);
            if (recoveryBones[12] != null) recoveryBones[12].localRotation = Quaternion.Slerp(recoveryBones[12].localRotation, recoveryPose[12], roll);
            if (recoveryBones[13] != null) recoveryBones[13].localRotation = Quaternion.Slerp(recoveryBones[13].localRotation, recoveryPose[13], roll);
        }
        void Blend(int side, int offset, float weight)
        {
            var bone = recoveryBones[offset + side];
            if (bone != null && weight > 0) bone.localRotation = Quaternion.Slerp(bone.localRotation, recoveryPose[offset + side], weight);
        }

        // ------------------------------------------------------------------ solving the final pose (once per manoeuvre)

        void SolveRecoveryPose()
        {
            if (head == null) head = rig.head;
            if (recoveryBones == null)
            {
                recoveryBones = new[] { upperArms[0], upperArms[1], forearms[0], forearms[1], hands[0], hands[1], thighs[0], thighs[1], calves[0], calves[1], ankles[0], ankles[1], neck, head };
                leftToe = ankles[0] != null && ankles[0].childCount > 0 ? ankles[0].GetChild(0) : null;
                rightToe = ankles[1] != null && ankles[1].childCount > 0 ? ankles[1].GetChild(0) : null;
                if (head != null) foreach (var bone in head.GetComponentsInChildren<Transform>()) { if (bone.name == "Bip01 LCheek") leftCheek = bone; if (bone.name == "Bip01 RCheek") rightCheek = bone; }
                var clavicles = new Transform[2];
                for (int side = 0; side < 2; side++) if (upperArms[side] != null && upperArms[side].parent != null && upperArms[side].parent.name.Contains("Clavicle")) clavicles[side] = upperArms[side].parent;
                System.Array.Resize(ref recoveryBones, 16); recoveryBones[14] = clavicles[0]; recoveryBones[15] = clavicles[1];
            }
            var livePosition = skeleton.localPosition; var liveRotation = skeleton.localRotation;
            recoveryMesh = rig.face.sharedMesh; recoveryOrigin = transform.position; recoveryOrientation = transform.rotation;
            bool freshSide = false;
            if (!recoverySideChosen)
            {
                // Rolled towards the rescuer (the one kneeling beside the patient): the near side ends underneath.
                var viewer = Camera.main != null ? Camera.main.transform.position - Vector3.ProjectOnPlane(Camera.main.transform.forward, Vector3.up).normalized * .35f : transform.position - transform.right;   // body, not eyes
                float across = skeleton.parent.InverseTransformPoint(viewer).x - skeleton.parent.InverseTransformPoint(pelvis.position).x;
                recoverySign = across < 0 ? 1 : -1; recoverySideChosen = true; freshSide = true;
            }
            float lift = SolveSide(out float floor, out var heights);
            // Towards the rescuer unless that side is taken (the AED set down beside the chest, furniture): then the other way.
            string blocker = freshSide ? Obstruction(floor) : null;
            if (blocker != null)
            {
                recoverySign = -recoverySign;
                float otherLift = SolveSide(out float otherFloor, out var otherHeights);
                string other = Obstruction(otherFloor);
                if (other == null) { lift = otherLift; floor = otherFloor; heights = otherHeights; Debug.Log("[Recovery] rescuer side taken by " + blocker + ": rolled the other way"); }
                else { recoverySign = -recoverySign; lift = SolveSide(out floor, out heights); Debug.Log("[Recovery] both sides taken (" + blocker + ", " + other + ")"); }
            }
            for (int i = 0; i < recoveryBones.Length; i++) if (recoveryBones[i] != null) recoveryPose[i] = recoveryBones[i].localRotation;
            recoveryLift = skeleton.parent.InverseTransformVector(Vector3.up * lift);
            float lowest = float.PositiveInfinity; int lowestRegion = 0;
            for (int i = 0; i < Regions; i++) if (regionLow[i] < lowest) { lowest = regionLow[i]; lowestRegion = i; }
            Debug.Log("[Recovery] floor " + floor.ToString("0.000") + " lift " + lift.ToString("0.000") + " lowerSide " + (recoveryBottom == 0 ? "L" : "R") +
                " bend " + heights.bend.ToString("0") + " lowest region " + lowestRegion + " at " + (lowest - floor).ToString("+0.000;-0.000") +
                " head " + (regionLow[HeadRegion] - floor).ToString("0.000") + " trunk " + (regionLow[Trunk] - floor).ToString("0.000") +
                " lowerArm " + (regionLow[UpperArmRegion + recoveryBottom] - floor).ToString("0.000") + " protraction " + heights.protraction.ToString("0") +
                " upperHand " + (regionLow[HandRegion + 1 - recoveryBottom] - floor).ToString("0.000"));
            ResetToRest();
            skeleton.localPosition = livePosition; skeleton.localRotation = liveRotation;
            recoveryReady = true;
        }

        /// <summary>Solves the final pose for the current roll direction; leaves it applied and returns the lift of the body.</summary>
        float SolveSide(out float floor, out RecoveryHeights heights)
        {
            skeleton.localRotation = Quaternion.AngleAxis(recoverySign * RecoveryRoll, Vector3.forward) * rootRotation;
            skeleton.localPosition = rootPosition;
            ResetToRest();
            floor = FloorUnder(pelvis.position);
            // Side lying lowest: world up seen from the body (x is the patient's left-right axis, left = -x).
            float upX = (Quaternion.Inverse(skeleton.rotation) * Vector3.up).x;
            recoveryBottom = upX > 0 ? 0 : 1;
            // 1. Lower hip and shoulder on the floor (trunk skin only; the limbs are posed next).
            MeasureRegions();
            float lift = floor + .003f - regionLow[Trunk];
            skeleton.position += Vector3.up * lift;
            // 2. Limbs and head from estimated contact heights, then corrected twice from the skin.
            heights = new RecoveryHeights { elbow = .045f, nearHand = .03f, farWrist = .028f, knee = .055f, foot = .06f, lowerKnee = .055f, lowerFoot = .055f, bend = 22f, protraction = 12f };
            const int Passes = 5;
            for (int pass = 0; pass < Passes; pass++)
            {
                ResetToRest();
                PoseRecovery(floor, heights);
                MeasureRegions();
                if (pass == Passes - 1) break;
                int b = recoveryBottom, t = 1 - recoveryBottom;
                // Keep the lower hip and shoulder on the floor as the limbs settle (shoulder skin moves with the arm).
                // Late passes: if the drawn-forward arm is still under the shoulder, the body rests on it (shoulder on the arm).
                // (up to 3 cm of the arm may stay hidden under the shoulder rather than lifting the hip off the floor).
                float support = pass >= 2 ? Mathf.Min(regionLow[Trunk], regionLow[UpperArmRegion + b] + .03f) : regionLow[Trunk];
                float settle = floor + .003f - support;
                skeleton.position += Vector3.up * settle; lift += settle;
                // The lower shoulder is drawn forward so the arm comes out from under the body instead of through the floor.
                float trapped = floor - .002f - regionLow[UpperArmRegion + b];
                heights.protraction = Mathf.Clamp(heights.protraction + Mathf.Asin(Mathf.Clamp(trapped / .15f, -.5f, .5f)) * Mathf.Rad2Deg, 0, 38);
                heights.elbow = Mathf.Clamp(heights.elbow - (regionLow[ForearmRegion + b] - floor - .002f), 0, .3f);
                heights.nearHand = Mathf.Clamp(heights.nearHand - (regionLow[HandRegion + b] - floor - .002f), 0, .3f);
                heights.farWrist = Mathf.Clamp(heights.farWrist - (regionLow[HandRegion + t] - floor - .002f), 0, .3f);
                heights.knee = Mathf.Clamp(heights.knee - (Mathf.Min(regionLow[ThighRegion + t], regionLow[CalfRegion + t]) - floor - .002f), 0, .4f);
                heights.foot = Mathf.Clamp(heights.foot - (regionLow[FootRegion + t] - floor - .002f), 0, .4f);
                heights.lowerKnee = Mathf.Clamp(heights.lowerKnee - (Mathf.Min(regionLow[ThighRegion + b], regionLow[CalfRegion + b]) - floor - .002f), 0, .3f);
                heights.lowerFoot = Mathf.Clamp(heights.lowerFoot - (regionLow[FootRegion + b] - floor - .002f), 0, .3f);
                // The cheek rests on the back of the hand (a flat adult hand is ~3.5 cm thick): bend the neck by the measured gap.
                float handTop = Mathf.Max(floor, regionLow[HandRegion + t]) + .035f;
                float contact = float.IsPositiveInfinity(cheekLow) ? regionLow[HeadRegion] : cheekLow;
                float gap = contact - handTop;
                // Nothing else of the head may go through the floor.
                gap = Mathf.Min(gap, regionLow[HeadRegion] - floor - .004f);
                float lever = Mathf.Max(.08f, Vector3.Distance(neck.position, regionLowPoint[HeadRegion]));
                heights.bend = Mathf.Clamp(heights.bend + Mathf.Asin(Mathf.Clamp(gap / lever, -.9f, .9f)) * Mathf.Rad2Deg, 0, 50);
            }
            return lift;
        }

        readonly Collider[] recoveryOverlaps = new Collider[32];

        /// <summary>Name of whatever occupies the place of the posed limbs and head (null when clear).</summary>
        string Obstruction(float floor)
        {
            Physics.SyncTransforms();
            int b = recoveryBottom, t = 1 - recoveryBottom;
            var middle = b == 0 ? leftMiddleFinger : rightMiddleFinger;
            var farMiddle = t == 0 ? leftMiddleFinger : rightMiddleFinger;
            return Occupied(upperArms[b].position, forearms[b].position, .045f, floor) ?? Occupied(forearms[b].position, hands[b].position, .04f, floor) ??
                Occupied(hands[b].position, middle != null ? middle.position : hands[b].position, .035f, floor) ??
                Occupied(thighs[t].position, calves[t].position, .065f, floor) ?? Occupied(calves[t].position, ankles[t].position, .05f, floor) ??
                Occupied(forearms[t].position, hands[t].position, .04f, floor) ?? Occupied(hands[t].position, farMiddle != null ? farMiddle.position : hands[t].position, .035f, floor) ??
                Occupied(head.position, head.position + skeleton.up * .12f, .09f, floor);
        }

        string Occupied(Vector3 from, Vector3 to, float radius, float floor)
        {
            int count = Physics.OverlapCapsuleNonAlloc(from, to, radius, recoveryOverlaps, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                var c = recoveryOverlaps[i];
                if (c == null || !c.enabled || c.transform.IsChildOf(visual.transform)) continue;
                // The rescuer moves aside; the ground (any flat surface just under the body) is support, not an obstacle.
                if (c is CharacterController || c.GetComponentInParent<Unity.XR.CoreUtils.XROrigin>() != null) continue;
                if (c.bounds.max.y <= floor + .03f) continue;
                return c.gameObject.name;
            }
            return null;
        }

        struct RecoveryHeights { public float elbow, nearHand, farWrist, knee, foot, lowerKnee, lowerFoot, bend, protraction; }

        void ResetToRest()
        {
            foreach (var pair in rest) pair.Key.localRotation = pair.Value;
            foreach (var pair in positions) pair.Key.localPosition = pair.Value;
        }

        /// <summary>Poses limbs, neck and head in world space against the floor, with the trunk already lying on its side.</summary>
        void PoseRecovery(float floor, RecoveryHeights h)
        {
            int bottom = recoveryBottom, top = 1 - bottom;
            var up = Vector3.up;
            var anterior3 = skeleton.forward; var cranial3 = skeleton.up;
            var anterior = Flat(anterior3); var cranial = Flat(cranial3);
            // Head: tilted back to open the airway and bent towards the floor so the lower cheek rests on the upper hand.
            var bendAxis = Vector3.Cross(cranial3, Vector3.down).normalized;
            var extensionAxis = Vector3.Cross(anterior3, cranial3).normalized;
            neck.rotation = Quaternion.AngleAxis(h.bend * .6f, bendAxis) * Quaternion.AngleAxis(AirwayExtension * .55f, extensionAxis) * neck.rotation;
            if (head != null) head.rotation = Quaternion.AngleAxis(h.bend * .4f, bendAxis) * Quaternion.AngleAxis(AirwayExtension * .45f, extensionAxis) * head.rotation;
            // Lower shoulder drawn forward (protraction): the patient lies on the shoulder blade, not on a trapped arm.
            var clavicle = recoveryBones[14 + bottom];
            if (clavicle != null && h.protraction > 0)
            {
                var outward = upperArms[bottom].position - clavicle.position;
                var protractAxis = Vector3.Cross(outward, anterior3);
                if (protractAxis.sqrMagnitude > 1e-8f) clavicle.rotation = Quaternion.AngleAxis(h.protraction, protractAxis.normalized) * clavicle.rotation;
            }
            // Lower (near) arm: upper arm straight out in front on the floor, elbow at a right angle, forearm towards the head, palm up.
            float upperArm = Vector3.Distance(upperArms[bottom].position, forearms[bottom].position), forearm = Vector3.Distance(forearms[bottom].position, hands[bottom].position);
            var shoulder = upperArms[bottom].position;
            var elbow = Reach(shoulder, (anterior + cranial * .12f).normalized, upperArm, floor + h.elbow);
            var wrist = Reach(elbow, (cranial + anterior * .12f).normalized, forearm * .985f, floor + h.nearHand);
            SolveTwoBone(upperArms[bottom], forearms[bottom], hands[bottom], wrist, elbow);
            OrientHand(bottom, (cranial + anterior * .1f).normalized, up);
            // Upper (far) arm: back of the hand flat under the lower cheek, elbow bent in front of the chest.
            var cheekBone = bottom == 0 ? leftCheek : rightCheek;
            var cheek = cheekBone != null ? cheekBone.position : head.position + cranial3 * .08f + anterior3 * .03f + Vector3.down * .09f;
            cheekProbe = cheek;
            var fingers = (cranial * .85f - anterior * .25f).normalized;
            float palm = PalmLength(top) * .55f;
            var farWrist = new Vector3(cheek.x, floor + h.farWrist, cheek.z) - fingers * palm;
            var farShoulder = upperArms[top].position;
            SolveTwoBone(upperArms[top], forearms[top], hands[top], farWrist, farShoulder + anterior * .32f + Vector3.down * .22f - cranial * .06f);
            OrientHand(top, fingers, Vector3.down);
            // Upper (far) leg: hip and knee at right angles, knee on the floor in front of the body.
            float thigh = Vector3.Distance(thighs[top].position, calves[top].position), calf = Vector3.Distance(calves[top].position, ankles[top].position);
            var knee = Reach(thighs[top].position, (anterior + cranial * .08f).normalized, thigh, floor + h.knee);
            var ankle = Reach(knee, -cranial, calf, floor + h.foot);
            SolveTwoBone(thighs[top], calves[top], ankles[top], ankle, knee);
            PlantarFlex(top, 28f);
            // Lower (near) leg: almost straight, slightly flexed at hip and knee, lying along the floor.
            thigh = Vector3.Distance(thighs[bottom].position, calves[bottom].position); calf = Vector3.Distance(calves[bottom].position, ankles[bottom].position);
            var lowerKnee = Reach(thighs[bottom].position, (-cranial + anterior * .26f).normalized, thigh, floor + h.lowerKnee);
            var lowerAnkle = Reach(lowerKnee, (-cranial + anterior * .02f).normalized, calf, floor + h.lowerFoot);
            SolveTwoBone(thighs[bottom], calves[bottom], ankles[bottom], lowerAnkle, lowerKnee + anterior * .1f);
            PlantarFlex(bottom, 22f);
        }

        static Vector3 Flat(Vector3 v) { v.y = 0; return v.sqrMagnitude < 1e-6f ? Vector3.forward : v.normalized; }

        /// <summary>Point at <paramref name="length"/> from <paramref name="from"/>, heading horizontally along <paramref name="direction"/>, at height <paramref name="y"/>.</summary>
        static Vector3 Reach(Vector3 from, Vector3 direction, float length, float y)
        {
            float drop = Mathf.Clamp(y - from.y, -length * .95f, length * .95f);
            return from + Flat(direction) * Mathf.Sqrt(length * length - drop * drop) + Vector3.up * drop;
        }

        float PalmLength(int side)
        {
            var middle = side == 0 ? leftMiddleFinger : rightMiddleFinger;
            return middle == null ? .09f : Vector3.Distance(middle.position, hands[side].position);
        }

        /// <summary>Turns the hand so the fingers point along <paramref name="fingers"/> and the palm faces <paramref name="palm"/>.</summary>
        void OrientHand(int side, Vector3 fingers, Vector3 palm)
        {
            var middle = side == 0 ? leftMiddleFinger : rightMiddleFinger;
            var index = side == 0 ? leftIndexFinger : rightIndexFinger;
            var little = side == 0 ? leftLittleFinger : rightLittleFinger;
            if (middle == null || index == null || little == null) return;
            var along = middle.position - hands[side].position;
            // Mirrored hands: index x little points out of the left palm and out of the back of the right hand (left = -x).
            var normal = Vector3.Cross(index.position - hands[side].position, little.position - hands[side].position) * (side == 0 ? 1 : -1);
            if (along.sqrMagnitude < 1e-6f || normal.sqrMagnitude < 1e-10f) return;
            var current = Quaternion.LookRotation(along, normal);
            var desired = Quaternion.LookRotation(fingers, palm);
            hands[side].rotation = desired * Quaternion.Inverse(current) * hands[side].rotation;
        }

        /// <summary>Relaxed foot of an unconscious patient: toes pointing away from the shin.</summary>
        void PlantarFlex(int side, float degrees)
        {
            var toe = side == 0 ? leftToe : rightToe;
            if (toe == null || calves[side] == null) return;
            var toes = toe.position - ankles[side].position; var shin = ankles[side].position - calves[side].position;
            var axis = Vector3.Cross(toes, shin);
            if (axis.sqrMagnitude < 1e-8f) return;
            ankles[side].rotation = Quaternion.AngleAxis(degrees, axis.normalized) * ankles[side].rotation;
        }

        float FloorUnder(Vector3 point)
        {
            Physics.SyncTransforms();
            float floor = transform.position.y;
            int count = Physics.RaycastNonAlloc(point + Vector3.up * .6f, Vector3.down, seatedFloorHits, 3f, ~0, QueryTriggerInteraction.Ignore);
            if (count >= seatedFloorHits.Length) return floor;
            float best = float.NegativeInfinity;
            for (int i = 0; i < count; i++)
            {
                var hit = seatedFloorHits[i];
                if (hit.normal.y < .95f || hit.collider.transform.IsChildOf(visual.transform) || hit.point.y > point.y + .05f) continue;
                best = Mathf.Max(best, hit.point.y);
            }
            return float.IsNegativeInfinity(best) ? floor : best;
        }

        /// <summary>Lowest and highest world height of the skin per body region (dominant bone of each vertex).</summary>
        void MeasureRegions()
        {
            var skin = rig.face;
            for (int i = 0; i < Regions; i++) { regionLow[i] = float.PositiveInfinity; regionHigh[i] = float.NegativeInfinity; regionLowPoint[i] = Vector3.zero; }
            cheekLow = float.PositiveInfinity;
            if (skin == null || skin.sharedMesh == null) return;
            if (regionMesh != skin.sharedMesh || vertexRegion == null) MapRegions(skin);
            if (recoverySample == null) recoverySample = new Mesh { name = "Recovery position calibration" };
            skin.BakeMesh(recoverySample, true);
            recoverySample.GetVertices(bakedVertices);
            var toWorld = Matrix4x4.TRS(skin.transform.position, skin.transform.rotation, Vector3.one);
            int count = Mathf.Min(bakedVertices.Count, vertexRegion.Length);
            for (int i = 0; i < count; i++)
            {
                var p = toWorld.MultiplyPoint3x4(bakedVertices[i]); int r = vertexRegion[i];
                if (p.y < regionLow[r]) { regionLow[r] = p.y; regionLowPoint[r] = p; }
                if (p.y > regionHigh[r]) regionHigh[r] = p.y;
                if (r == HeadRegion && p.y < cheekLow) { float dx = p.x - cheekProbe.x, dz = p.z - cheekProbe.z; if (dx * dx + dz * dz < .0036f) cheekLow = p.y; }
            }
            for (int i = 0; i < Regions; i++) if (float.IsPositiveInfinity(regionLow[i])) { regionLow[i] = regionHigh[i] = Trunk == i ? 0 : regionLow[Trunk]; }
        }

        void MapRegions(SkinnedMeshRenderer skin)
        {
            regionMesh = skin.sharedMesh;
            var bones = skin.bones; var boneRegion = new byte[bones.Length];
            for (int i = 0; i < bones.Length; i++) boneRegion[i] = (byte)RegionOf(bones[i]);
            var weights = regionMesh.boneWeights;
            vertexRegion = new byte[weights.Length];
            for (int i = 0; i < weights.Length; i++)
            {
                int bone = weights[i].boneIndex0;
                vertexRegion[i] = bone >= 0 && bone < boneRegion.Length ? boneRegion[bone] : (byte)Trunk;
            }
        }

        int RegionOf(Transform bone)
        {
            if (bone == null) return Trunk;
            if (head != null && (bone == head || bone.IsChildOf(head)) || bone == neck) return HeadRegion;
            for (int side = 0; side < 2; side++)
            {
                if (hands[side] != null && (bone == hands[side] || bone.IsChildOf(hands[side]))) return HandRegion + side;
                if (bone == forearms[side]) return ForearmRegion + side;
                if (bone == upperArms[side]) return UpperArmRegion + side;
                if (ankles[side] != null && (bone == ankles[side] || bone.IsChildOf(ankles[side]))) return FootRegion + side;
                if (bone == calves[side]) return CalfRegion + side;
                if (bone == thighs[side]) return ThighRegion + side;
            }
            // Twist and helper bones under a limb belong to that limb.
            for (int side = 0; side < 2; side++)
            {
                if (forearms[side] != null && bone.IsChildOf(forearms[side])) return ForearmRegion + side;
                if (upperArms[side] != null && bone.IsChildOf(upperArms[side])) return UpperArmRegion + side;
                if (calves[side] != null && bone.IsChildOf(calves[side])) return CalfRegion + side;
                if (thighs[side] != null && bone.IsChildOf(thighs[side])) return ThighRegion + side;
            }
            return Trunk;
        }
    }
}
