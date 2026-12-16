using EmergencyVR.Patient.Presentation;
using UnityEngine;

namespace EmergencyVR.XR
{
    /// <summary>
    /// Presentation-only shape of the patient's body for the learner's gloves and forearms, so that they rest on the clothes
    /// instead of sinking into him. Built every frame from the patient's own bones (any posture: lying, seated, standing,
    /// recovery position): an elliptical trunk whose depth reaches the sternum anchor and whose width follows the shoulders,
    /// spherical shoulders and head, and capsules for the neck and limbs. Nothing here touches the interaction logic: zones,
    /// triggers and scoring keep reading the controllers. No allocations after <see cref="Bind"/>.
    /// </summary>
    public sealed class RescuerBodyContact
    {
        // Trunk: abdomen (pelvis to chest) and chest (chest to neck) as elliptic capsules.
        const float ChestWidthShare = .86f, AbdomenWidthShare = .8f, AbdomenDepthShare = .92f;
        const float ShoulderRadius = .065f, UpperArmRadius = .055f, ForearmRadius = .045f, HandRadius = .04f;
        const float NeckRadius = .06f, HeadRadius = .105f, ThighRadius = .085f, CalfRadius = .06f;

        PatientVisualController visual;
        ArticulatedPatient body;
        Transform head;
        public bool IsBound => body != null && body.pelvis != null && body.spine != null && body.neck != null;

        public void Bind(PatientVisualController patient)
        {
            if (patient == visual && IsBound) return;
            visual = patient;
            body = patient != null && patient.Rig != null ? patient.Rig.GetComponent<ArticulatedPatient>() : null;
            head = patient != null && patient.Rig != null ? patient.Rig.head : null;
        }

        /// <summary>How far <paramref name="point"/> is inside the body (0 when outside, or within <paramref name="margin"/> of it),
        /// with the shortest way out. <paramref name="trunkOnly"/> ignores the patient's arms and legs (arms around a standing
        /// patient in abdominal thrusts).</summary>
        public float Penetration(Vector3 point, float margin, bool trunkOnly, out Vector3 push, out Vector3 normal)
        {
            push = Vector3.zero; normal = Vector3.up;
            if (!IsBound) return 0;
            float best = 0;
            var pelvis = body.pelvis.position; var chest = body.spine.position; var neck = body.neck.position;
            // Trunk frame: across the shoulders and toward the sternum.
            Vector3 across = Vector3.right; float shoulderHalf = .18f;
            bool arms = body.upperArms != null && body.upperArms.Length == 2 && body.upperArms[0] != null && body.upperArms[1] != null;
            if (arms) { across = body.upperArms[1].position - body.upperArms[0].position; shoulderHalf = across.magnitude * .5f; }
            var axis = neck - pelvis; if (axis.sqrMagnitude < 1e-6f) return 0;
            axis.Normalize();
            across = Vector3.ProjectOnPlane(across, axis); across = across.sqrMagnitude > 1e-6f ? across.normalized : Vector3.Cross(axis, Vector3.forward).normalized;
            var sternum = visual.ChestAnchor != null ? visual.ChestRestPosition : chest + Vector3.Cross(across, axis) * .12f;
            var toSternum = Vector3.ProjectOnPlane(sternum - chest, axis);
            var anterior = Vector3.ProjectOnPlane(toSternum, across);
            float depth = Mathf.Clamp(anterior.magnitude, .08f, .17f);
            anterior = anterior.sqrMagnitude > 1e-6f ? anterior.normalized : Vector3.Cross(across, axis);
            float chestHalf = Mathf.Clamp(shoulderHalf * ChestWidthShare, .12f, .2f);
            // The trunk is centred a little in front of the spine bones: the back is flatter than the chest is deep.
            float back = depth * .85f; var offset = anterior * (depth - back) * .5f; float semi = (depth + back) * .5f;
            Ellipse(point, margin, pelvis + offset, chest + offset, across, anterior, chestHalf * AbdomenWidthShare / ChestWidthShare, semi * AbdomenDepthShare, ref best, ref push, ref normal);
            Ellipse(point, margin, chest + offset, neck + offset - axis * .03f, across, anterior, chestHalf, semi, ref best, ref push, ref normal);
            if (head != null)
            {
                var top = head.position + (head.position - neck).normalized * .07f;
                Capsule(point, margin, neck, head.position, NeckRadius, ref best, ref push, ref normal);
                Capsule(point, margin, top, top, HeadRadius, ref best, ref push, ref normal);
            }
            if (arms) for (int s = 0; s < 2; s++) Capsule(point, margin, body.upperArms[s].position, body.upperArms[s].position, ShoulderRadius, ref best, ref push, ref normal);
            if (trunkOnly) return best;
            for (int s = 0; s < 2; s++)
            {
                Limb(point, margin, body.upperArms, body.forearms, s, UpperArmRadius, ref best, ref push, ref normal);
                Limb(point, margin, body.forearms, body.hands, s, ForearmRadius, ref best, ref push, ref normal);
                if (body.hands != null && body.hands.Length > s && body.hands[s] != null && body.forearms != null && body.forearms.Length > s && body.forearms[s] != null)
                {
                    var h = body.hands[s].position; var tip = h + (h - body.forearms[s].position).normalized * .08f;
                    Capsule(point, margin, h, tip, HandRadius, ref best, ref push, ref normal);
                }
                Limb(point, margin, body.thighs, body.calves, s, ThighRadius, ref best, ref push, ref normal);
                Limb(point, margin, body.calves, body.ankles, s, CalfRadius, ref best, ref push, ref normal);
            }
            return best;
        }

        public bool Inside(Vector3 point, float margin, bool trunkOnly) => Penetration(point, margin, trunkOnly, out _, out _) > 0;

        static void Limb(Vector3 point, float margin, Transform[] from, Transform[] to, int s, float radius, ref float best, ref Vector3 push, ref Vector3 normal)
        {
            if (from == null || to == null || from.Length <= s || to.Length <= s || from[s] == null || to[s] == null) return;
            Capsule(point, margin, from[s].position, to[s].position, radius, ref best, ref push, ref normal);
        }

        static void Capsule(Vector3 point, float margin, Vector3 a, Vector3 b, float radius, ref float best, ref Vector3 push, ref Vector3 normal)
        {
            var ab = b - a; float t = ab.sqrMagnitude > 1e-8f ? Mathf.Clamp01(Vector3.Dot(point - a, ab) / ab.sqrMagnitude) : 0;
            var d = point - (a + ab * t); float distance = d.magnitude; float depth = radius + margin - distance;
            if (depth <= best) return;
            var n = distance > 1e-5f ? d / distance : Vector3.up;
            best = depth; normal = n; push = n * depth;
        }

        // Elliptic capsule along a→b: semi-axes width (across) and depth (anterior); rounded ends with the depth semi-axis.
        static void Ellipse(Vector3 point, float margin, Vector3 a, Vector3 b, Vector3 across, Vector3 anterior, float width, float depth, ref float best, ref Vector3 push, ref Vector3 normal)
        {
            var ab = b - a; float length = ab.magnitude; if (length < 1e-4f) return;
            var axis = ab / length;
            float along = Vector3.Dot(point - a, axis), excess = along < 0 ? along : along > length ? along - length : 0;
            var c = a + axis * Mathf.Clamp(along, 0, length); var d = point - c;
            float x = Vector3.Dot(d, across), z = Vector3.Dot(d, anterior);
            float wa = width + margin, da = depth + margin;
            float r = Mathf.Sqrt(x * x / (wa * wa) + z * z / (da * da) + excess * excess / (da * da));
            if (r >= 1) return;
            // Way out: the shortest of straight out the front or back, out the side, or out the end cap. (Scaling radially
            // from the axis would send a hand pushed into the sternum out through the armpit.)
            float e2 = excess * excess / (da * da);
            float front = da * Mathf.Sqrt(Mathf.Max(0, 1 - x * x / (wa * wa) - e2));
            var way = anterior * ((z >= 0 ? front : -front) - z);
            float side = wa * Mathf.Sqrt(Mathf.Max(0, 1 - z * z / (da * da) - e2));
            var lateral = across * ((x >= 0 ? side : -side) - x);
            if (lateral.sqrMagnitude < way.sqrMagnitude) way = lateral;
            if (excess != 0)
            {
                float end = da * Mathf.Sqrt(Mathf.Max(0, 1 - x * x / (wa * wa) - z * z / (da * da)));
                var cap = axis * ((excess > 0 ? end : -end) - excess);
                if (cap.sqrMagnitude < way.sqrMagnitude) way = cap;
            }
            float depthOut = way.magnitude;
            if (depthOut <= best) return;
            best = depthOut; normal = depthOut > 1e-5f ? way / depthOut : anterior; push = way;
        }
    }
}
