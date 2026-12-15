using UnityEngine;

namespace EmergencyVR.Patient.Presentation
{
    // Presentation of a choking person, shared by every character that uses this skeleton (Camila, Lucia, Elena...).
    // It works on the bones after the shared idle clip has been sampled, so legs and feet stay planted for every body,
    // and it never depends on the per-character cough clip. It changes no clinical state.
    public sealed partial class ArticulatedPatient
    {
        // The choking cry for help: both hands at the throat. Cough: fist to the mouth, other hand on the chest. Relief: hand on the chest.
        bool choking;
        float chokeW, coughW, reliefW, coughTimer, reliefTimer, jolt, attempt;
        readonly Transform[][] fingerBones = new Transform[2][];
        readonly bool[][] thumbFlags = new bool[2][];
        /// <summary>Axis in which the imported finger bones curl (checked against the Rocketbox rig).</summary>
        static readonly Vector3 CurlAxis = new Vector3(0, 0, 1);
        const float FistCurl = 80f;
        const string Shapes = "blendShape1.";

        /// <summary>True while a choking pose is held or blending in or out.</summary>
        public float GestureWeight => Mathf.Max(chokeW, Mathf.Max(coughW, reliefW));
        public bool IsChokingPose => choking;

        /// <summary>The airway is blocked: the person grips the throat with both hands, leans forward and struggles.</summary>
        public void SetChoking(bool value) { choking = value; }
        /// <summary>A back blow or abdominal thrust is being received: a small rocking and a weak attempt to cough.</summary>
        public void Jolt(float strength, bool coughAttempt)
        {
            jolt = Mathf.Max(jolt, Mathf.Clamp01(strength));
            if (coughAttempt) attempt = .8f;
        }
        /// <summary>Visible cough (fist to the mouth, free hand on the chest). With relief, it ends in a few relieved breaths.</summary>
        public void Cough(float seconds, bool relief)
        {
            coughTimer = Mathf.Max(coughTimer, seconds);
            if (relief) reliefTimer = Mathf.Max(reliefTimer, seconds + 7f);
        }
        void ResetChoking()
        {
            choking = false; chokeW = coughW = reliefW = coughTimer = reliefTimer = jolt = attempt = 0;
        }

        void FindFingerBones()
        {
            for (int side = 0; side < 2; side++)
            {
                if (hands == null || side >= hands.Length || hands[side] == null) { fingerBones[side] = new Transform[0]; thumbFlags[side] = new bool[0]; continue; }
                var list = new System.Collections.Generic.List<Transform>(); var thumbs = new System.Collections.Generic.List<bool>();
                foreach (var bone in hands[side].GetComponentsInChildren<Transform>())
                {
                    if (bone == hands[side] || !bone.name.Contains("Finger")) continue;
                    list.Add(bone); thumbs.Add(bone.name.Contains("Finger0"));
                }
                fingerBones[side] = list.ToArray(); thumbFlags[side] = thumbs.ToArray();
            }
        }

        void UpdateGestureWeights(float dt)
        {
            chokeW = Mathf.MoveTowards(chokeW, choking ? 1 : 0, dt * 2.2f);
            if (coughTimer > 0) coughTimer -= dt;
            coughW = Mathf.MoveTowards(coughW, coughTimer > 0 ? 1 : 0, dt * 3.5f);
            if (reliefTimer > 0) reliefTimer -= dt;
            reliefW = Mathf.MoveTowards(reliefW, reliefTimer > 0 ? 1 : 0, dt * 1.2f);
            jolt = Mathf.MoveTowards(jolt, 0, dt * 1.6f);
            attempt = Mathf.Max(0, attempt - dt);
        }

        // Sharp onset and quick decay, about 2.2 times a second.
        static float Burst(float time)
        {
            float p = Mathf.Repeat(time * 2.2f, 1);
            return p < .12f ? p / .12f : Mathf.Exp(-(p - .12f) * 5f);
        }

        void ApplyGestures()
        {
            if (GestureWeight < .002f || spine == null || neck == null || pelvis == null || rig == null || rig.chestAnchor == null) return;
            var chest = rig.chestAnchor;
            // Body frame from the bones themselves (the skeleton's own axes change with posture).
            var up = (neck.position - pelvis.position).normalized;
            var lat0 = Vector3.ProjectOnPlane(upperArms[0].position - upperArms[1].position, up).normalized;
            var front = Vector3.Cross(-lat0, up).normalized;
            if (Vector3.Dot(front, Vector3.ProjectOnPlane(chest.position - pelvis.position, up)) < 0) front = -front;

            float burst = coughW * Burst(phase);
            float tryBurst = attempt > 0 ? Burst(phase + .3f) * (attempt / .8f) * .6f : 0;
            float struggle = chokeW * (1 - coughW);
            // Trunk: bent forward, rocking sideways with the blows; a cough folds it forward in bursts.
            float lean = struggle * 16f + coughW * (15f + 9f * burst) + reliefW * (1 - coughW) * 4f + tryBurst * 7f + jolt * 8f * Mathf.Max(0, Mathf.Sin(phase * 9f) * .6f + .6f);
            float roll = struggle * Mathf.Sin(phase * 1.7f) * 2.5f + jolt * Mathf.Sin(phase * 8f) * 5f;
            float breathe = reliefW * (1 - coughW) * Mathf.Sin(phase * 1.6f) * -3.5f;
            spine.rotation = Quaternion.AngleAxis(lean + breathe, Vector3.Cross(up, front)) * Quaternion.AngleAxis(roll, front) * spine.rotation;
            // Head: chin down and forward while struggling or coughing; a little back with the relieved breath.
            float headDown = struggle * 7f + coughW * (8f + 8f * burst) + tryBurst * 6f - reliefW * (1 - coughW) * Mathf.Max(0, breathe) * -1.2f;
            neck.rotation = Quaternion.AngleAxis(headDown, Vector3.Cross(up, front)) * neck.rotation;

            // Targets. The hand bone is the wrist: put it a hand's length behind the contact point, along the fingers.
            var chestPoint = chest.position + front * .015f;
            var throat = neck.position + up * .045f + front * .06f;
            var chin = rig.chinAnchor != null ? rig.chinAnchor.position : (rig.head != null ? rig.head.position : neck.position + up * .12f) + front * .07f - up * .05f;
            var mouth = chin + up * .045f;
            for (int side = 0; side < 2; side++)
            {
                if (upperArms[side] == null || forearms[side] == null || hands[side] == null) continue;
                var lat = side == 0 ? lat0 : -lat0;
                var neckFingers = (-lat * .85f + up * .35f - front * .05f).normalized;
                var neckWrist = throat + lat * .035f - neckFingers * .085f + front * .02f;
                Vector3 wrist, fingers, palm; float w; float fist = 0;
                if (side == 1)
                {
                    var mouthFingers = (up * .8f - lat * .35f).normalized;
                    var mouthWrist = mouth - mouthFingers * .075f + front * .05f;
                    wrist = Vector3.Lerp(neckWrist, mouthWrist, coughW); fingers = Vector3.Slerp(neckFingers, mouthFingers, coughW).normalized;
                    w = Mathf.Max(chokeW, coughW); fist = coughW;
                }
                else
                {
                    var chestFingers = (-lat * .85f + up * .3f).normalized;
                    var chestWrist = chestPoint + lat * .03f - chestFingers * .085f + front * .02f;
                    float toChest = Mathf.Max(coughW, reliefW * (1 - chokeW));
                    wrist = Vector3.Lerp(neckWrist, chestWrist, toChest); fingers = Vector3.Slerp(neckFingers, chestFingers, toChest).normalized;
                    w = Mathf.Max(chokeW, toChest);
                }
                palm = -front;
                var pole = upperArms[side].position + lat * .32f - up * .26f + front * .08f;
                PoseArmTowards(side, wrist, pole, fingers, palm, Mathf.SmoothStep(0, 1, w));
                if (fist > 0) CurlFingers(side, fist);
            }

            // Face: mouth open in distress, brows raised, squinting with each cough.
            float distress = Mathf.Max(struggle, reliefW * (1 - coughW) * .35f);
            Face("AK_25_JawOpen", distress * 55f + burst * 30f + tryBurst * 22f);
            Face("AU_01_InnerBrowRaiser", struggle * 70f);
            Face("AA_VI_13_O", struggle * 14f);
            Face("AK_19_EyeSquintLeft", struggle * 18f + burst * 55f);
            Face("AK_20_EyeSquintRight", struggle * 14f + burst * 45f);
            Face("AK_30_MouthFrownLeft", struggle * 28f);
            Face("AK_31_MouthFrownRight", struggle * 24f);
        }

        void Face(string shape, float weight)
        {
            if (weight < .01f || rig == null || rig.face == null || rig.face.sharedMesh == null) return;
            int index = rig.face.sharedMesh.GetBlendShapeIndex(Shapes + shape);
            if (index < 0) index = rig.face.sharedMesh.GetBlendShapeIndex(shape);
            if (index >= 0) rig.face.SetBlendShapeWeight(index, Mathf.Clamp(Mathf.Max(rig.face.GetBlendShapeWeight(index), weight), 0, 100));
        }

        void PoseArmTowards(int side, Vector3 wrist, Vector3 pole, Vector3 fingers, Vector3 palm, float weight)
        {
            var upper = upperArms[side]; var fore = forearms[side]; var hand = hands[side];
            var upperLocal = upper.localRotation; var foreLocal = fore.localRotation; var handLocal = hand.localRotation;
            SolveTwoBone(upper, fore, hand, wrist, pole);
            var middle = side == 0 ? leftMiddleFinger : rightMiddleFinger;
            var index = side == 0 ? leftIndexFinger : rightIndexFinger;
            var little = side == 0 ? leftLittleFinger : rightLittleFinger;
            if (middle != null && index != null && little != null)
            {
                var current = middle.position - hand.position;
                var normal = Vector3.Cross(index.position - hand.position, little.position - hand.position);
                if (current.sqrMagnitude > .00001f && normal.sqrMagnitude > .00000001f)
                {
                    // For the left hand the cross product points out of the palm, for the right hand out of the back of the hand.
                    var desired = Quaternion.LookRotation(fingers, side == 0 ? palm : -palm);
                    hand.rotation = desired * Quaternion.Inverse(Quaternion.LookRotation(current, normal)) * hand.rotation;
                }
            }
            upper.localRotation = Quaternion.Slerp(upperLocal, upper.localRotation, weight);
            fore.localRotation = Quaternion.Slerp(foreLocal, fore.localRotation, weight);
            hand.localRotation = Quaternion.Slerp(handLocal, hand.localRotation, weight);
        }

        void CurlFingers(int side, float amount)
        {
            var bones = fingerBones[side]; var thumbs = thumbFlags[side];
            for (int i = 0; i < bones.Length; i++)
                bones[i].localRotation *= Quaternion.AngleAxis(FistCurl * amount * (thumbs[i] ? .35f : 1f), CurlAxis);
        }
    }
}
