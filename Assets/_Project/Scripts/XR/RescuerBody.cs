using System.Collections.Generic;
using EmergencyVR.Medical.Interaction;
using EmergencyVR.Patient.Presentation;
using UnityEngine;
using UnityEngine.Rendering;

namespace EmergencyVR.XR
{
    /// <summary>
    /// The learner's own arms in the headset, as in professional VR titles: sleeves from the shoulder to the wrist, joined to
    /// the gloves of <see cref="ProcedureHandAnimator"/>. It is the Rocketbox paramedic re-dyed (so it is not one of the blue
    /// ambulance crew) with a private copy of its mesh that keeps only the triangles skinned to the arms: torso, neck, head,
    /// legs and the bare hands are never drawn, so nothing of the body can sit in front of the eyes.
    /// The (invisible) skeleton hangs from the headset: shoulders under and slightly behind the eyes, turning with the
    /// smoothed head yaw; each arm reaches its glove with an analytic two-bone IK (elbows out, down and back, never stretched).
    /// Driven by ProcedureHandAnimator after the gloves are placed; no Update of its own and no allocation per frame.
    /// </summary>
    public sealed class RescuerBody : MonoBehaviour
    {
        // Bone frames of the Rocketbox biped: each limb bone points at its child along local -X and flexes about local +Z.
        static readonly Quaternion LimbFrame = Quaternion.Inverse(Quaternion.LookRotation(Vector3.left, Vector3.forward));
        // Neck model in head space (neutral gaze: shoulder joints 0.23 m under and 0.08 m behind the eyes, as in an adult). Looking down flexes the
        // neck, which carries the eyes forward of the shoulders; part of the head pitch is the upper back.
        static readonly Vector3 EyeToNeckBase = new Vector3(0, -.17f, -.08f);
        const float NeckBaseToShoulders = .06f, NeckPitchShare = .75f;
        const float ShoulderHalfWidth = .19f;
        const float YawDeadZone = 35f, YawRecentre = 1.6f;       // degrees; recentring rate (1/s)
        const float MaxShoulderReach = .14f;                      // how far the shoulders lean toward a glove out of reach (bending at the waist)
        const float MaxCprShift = .22f;                           // how far CPR may draw the shoulders from the neck model
        const float HandScale = .55f;
        const float SleeveSlim = .74f, WristSlim = .6f;           // the paramedic coat sleeves are bulky this close to the eyes; narrowest at the cuff
        // The Rocketbox arm (0.557 m shoulder to wrist) is short for an adult learner: with real controllers it locked straight.
        const float ArmLength = 1.08f;
        static readonly Color ClothingColour = new Color(.25f, .46f, .41f); // sRGB surgical green-teal, unlike the blue crew

        Transform bip, spine, spine1, spine2, neck;
        readonly Transform[] clavicle = new Transform[2], upper = new Transform[2], fore = new Transform[2], hand = new Transform[2];
        readonly Transform[] gloveHand = new Transform[2];
        readonly float[] upperLength = new float[2], foreLength = new float[2];
        readonly Quaternion[] restHandLocal = new Quaternion[2];
        Quaternion restBip, restSpine, restSpine1, restSpine2, restNeck;
        SkinnedMeshRenderer skin;
        Mesh armsMesh;
        Material clothing;
        Texture2D dyed;
        float bodyYaw;
        bool initialised, snapped;
        /// <summary>Diagnostics for the verification runs: the largest gap between a glove and its arm in the last solve.</summary>
        public float LastReachGap { get; private set; }
        public SkinnedMeshRenderer Skin => skin;
        public Vector3 ElbowPosition(int side) => fore[side].position;

        public static RescuerBody Create(Transform parent, ArticulatedHand leftGlove, ArticulatedHand rightGlove)
        {
            var prefab = Resources.Load<GameObject>("Visual/Characters/Paramedic");
            if (prefab == null || leftGlove == null || rightGlove == null) return null;
            var instance = Instantiate(prefab, Vector3.zero, Quaternion.identity);
            instance.name = "Learner arms (first person)";
            var body = instance.AddComponent<RescuerBody>();
            if (!body.Initialise(leftGlove, rightGlove)) { Destroy(instance); return null; }
            instance.transform.SetParent(parent, true);
            return body;
        }

        bool Initialise(ArticulatedHand leftGlove, ArticulatedHand rightGlove)
        {
            foreach (var animator in GetComponentsInChildren<Animator>(true)) animator.enabled = false;
            skin = GetComponentInChildren<SkinnedMeshRenderer>(true);
            bip = Find(transform, "Bip01"); spine = Find(transform, "Bip01 Spine"); spine1 = Find(transform, "Bip01 Spine1");
            spine2 = Find(transform, "Bip01 Spine2"); neck = Find(transform, "Bip01 Neck");
            for (int s = 0; s < 2; s++)
            {
                string side = s == 0 ? "Bip01 L " : "Bip01 R ";
                clavicle[s] = Find(transform, side + "Clavicle"); upper[s] = Find(transform, side + "UpperArm");
                fore[s] = Find(transform, side + "Forearm"); hand[s] = Find(transform, side + "Hand");
                gloveHand[s] = Find((s == 0 ? leftGlove : rightGlove).transform, side + "Hand");
                if (clavicle[s] == null || upper[s] == null || fore[s] == null || hand[s] == null || gloveHand[s] == null) return false;
            }
            if (skin == null || skin.sharedMesh == null || bip == null || spine == null || spine1 == null || spine2 == null || neck == null) return false;

            // Rest measurements, with the instance at the origin facing +Z.
            restBip = bip.rotation; restSpine = spine.rotation; restSpine1 = spine1.rotation; restSpine2 = spine2.rotation; restNeck = neck.rotation;
            for (int s = 0; s < 2; s++)
            {
                // Lengthen the arm along its own bones (elbow and wrist move out; the sleeve stretches a little).
                fore[s].localPosition *= ArmLength; hand[s].localPosition *= ArmLength;
                upperLength[s] = Vector3.Distance(upper[s].position, fore[s].position);
                foreLength[s] = Vector3.Distance(fore[s].position, hand[s].position);
                restHandLocal[s] = hand[s].localRotation;
            }
            float restHalfWidth = Vector3.Distance(upper[0].position, upper[1].position) * .5f;

            armsMesh = ArmsOnly(skin, out int kept, out int total);
            if (armsMesh == null) return false;
            skin.sharedMesh = armsMesh;

            var source = skin.sharedMaterials.Length > 0 ? skin.sharedMaterials[0] : null;
            clothing = source != null ? new Material(source) : new Material(Shader.Find("Universal Render Pipeline/Lit"));
            clothing.name = "Learner sleeves";
            dyed = Dye(source != null ? source.GetTexture("_BaseMap") : null);
            if (dyed != null) clothing.SetTexture("_BaseMap", dyed);
            else clothing.SetColor("_BaseColor", ClothingColour);
            // Two-sided: the open end of the sleeve at the shoulder reads as cloth, never as a see-through hole.
            clothing.SetFloat("_Cull", (float)CullMode.Off);
            skin.sharedMaterials = new[] { clothing };
            // Floating arms must not throw an armless-body shadow; the gloves keep their own look.
            skin.shadowCastingMode = ShadowCastingMode.Off;
            skin.receiveShadows = true;
            skin.skinnedMotionVectors = false;
            skin.updateWhenOffscreen = false;
            skin.localBounds = new Bounds(Vector3.zero, Vector3.one * 2.6f);
            Debug.Log("RESCUER_BODY: arms only (" + kept + "/" + total + " triangles); arm " + (upperLength[0] + foreLength[0]).ToString("0.000") +
                " m, rest shoulder half-width " + restHalfWidth.ToString("0.000") + " m, dyed=" + (dyed != null));
            initialised = true;
            return true;
        }

        static Transform Find(Transform root, string name)
        {
            if (root.name == name) return root;
            for (int i = 0; i < root.childCount; i++) { var found = Find(root.GetChild(i), name); if (found != null) return found; }
            return null;
        }

        /// <summary>A private copy of the body mesh with only the sleeves: triangles whose three vertices are skinned more than
        /// half to the arm (clavicle, upper arm, forearm, hand), dropping the bare hand (the glove replaces it) and the yoke over
        /// the collarbone. The kept vertices are re-weighted to the arm bones only, so nothing stretches back toward the
        /// (unposed) trunk, and the bulky coat sleeves are slimmed toward the bone by <see cref="SleeveSlim"/>.</summary>
        static Mesh ArmsOnly(SkinnedMeshRenderer renderer, out int kept, out int total)
        {
            kept = total = 0;
            var source = renderer.sharedMesh;
            if (!source.isReadable) return null;
            var bones = renderer.bones;
            // 0 = other, 1 = clavicle, 2 = upper arm, 3 = forearm, 4 = hand or finger
            var kind = new int[bones.Length];
            int[] upperIndex = { -1, -1 }, foreIndex = { -1, -1 }, handIndex = { -1, -1 };
            for (int i = 0; i < bones.Length; i++)
            {
                if (bones[i] == null) continue;
                string n = bones[i].name; int side = n.Contains(" L ") ? 0 : 1;
                if (n.Contains("Finger")) kind[i] = 4;
                else if (n.EndsWith(" Hand")) { kind[i] = 4; handIndex[side] = i; }
                else if (n.Contains("Forearm")) { kind[i] = 3; foreIndex[side] = i; }
                else if (n.Contains("UpperArm")) { kind[i] = 2; upperIndex[side] = i; }
                else if (n.Contains("Clavicle")) kind[i] = 1;
            }
            var weights = source.boneWeights;
            int count = weights.Length;
            var arm = new float[count]; var palm = new float[count]; var yoke = new float[count];
            for (int v = 0; v < count; v++)
            {
                var w = weights[v];
                for (int k = 0; k < 4; k++)
                {
                    int b = k == 0 ? w.boneIndex0 : k == 1 ? w.boneIndex1 : k == 2 ? w.boneIndex2 : w.boneIndex3;
                    float x = k == 0 ? w.weight0 : k == 1 ? w.weight1 : k == 2 ? w.weight2 : w.weight3;
                    if (kind[b] != 0) arm[v] += x;
                    if (kind[b] == 4) palm[v] += x;
                    if (kind[b] == 1) yoke[v] += x;
                }
            }
            var triangles = source.GetTriangles(0);
            var keep = new List<int>(triangles.Length / 3);
            var used = new bool[count];
            total = triangles.Length / 3;
            for (int t = 0; t < triangles.Length; t += 3)
            {
                int a = triangles[t], b = triangles[t + 1], c = triangles[t + 2];
                if (arm[a] <= .5f || arm[b] <= .5f || arm[c] <= .5f) continue;
                if (palm[a] > .5f && palm[b] > .5f && palm[c] > .5f) continue;
                if (yoke[a] > .5f && yoke[b] > .5f && yoke[c] > .5f) continue;
                keep.Add(a); keep.Add(b); keep.Add(c); used[a] = used[b] = used[c] = true;
            }
            kept = keep.Count / 3;

            // Re-weight to the arm bones only, and slim each sleeve toward its bone (in the bind pose, mesh space).
            var bind = source.bindposes;
            var vertices = source.vertices;
            for (int v = 0; v < count; v++)
            {
                if (!used[v]) continue;
                var w = weights[v];
                if (kind[w.boneIndex0] == 0) w.weight0 = 0;
                if (kind[w.boneIndex1] == 0) w.weight1 = 0;
                if (kind[w.boneIndex2] == 0) w.weight2 = 0;
                if (kind[w.boneIndex3] == 0) w.weight3 = 0;
                float sum = w.weight0 + w.weight1 + w.weight2 + w.weight3;
                if (sum > 1e-4f) { w.weight0 /= sum; w.weight1 /= sum; w.weight2 /= sum; w.weight3 /= sum; }
                weights[v] = w;
                // Strongest bone: slim the upper-arm and forearm parts of the sleeve.
                int strongest = w.boneIndex0; float best = w.weight0;
                if (w.weight1 > best) { best = w.weight1; strongest = w.boneIndex1; }
                if (w.weight2 > best) { best = w.weight2; strongest = w.boneIndex2; }
                if (w.weight3 > best) { strongest = w.boneIndex3; }
                // The coat cuff is skinned to the hand bone: slim it too, around the forearm axis carried past the wrist.
                bool cuff = strongest == handIndex[0] || strongest == handIndex[1];
                if (kind[strongest] != 2 && kind[strongest] != 3 && !cuff) continue;
                int side = strongest == upperIndex[0] || strongest == foreIndex[0] || strongest == handIndex[0] ? 0 : 1;
                int from = cuff ? foreIndex[side] : strongest, to = kind[strongest] == 2 ? foreIndex[side] : handIndex[side];
                if (from < 0) continue;
                if (to < 0) continue;
                var p0 = bind[from].inverse.MultiplyPoint3x4(Vector3.zero);
                var p1 = bind[to].inverse.MultiplyPoint3x4(Vector3.zero);
                var axis = p1 - p0; float length = axis.sqrMagnitude;
                if (length < 1e-6f) continue;
                float along = Mathf.Clamp(Vector3.Dot(vertices[v] - p0, axis) / length, 0, cuff ? 1.3f : 1);
                var centre = p0 + axis * along;
                // Upper arm and elbow at SleeveSlim, tapering toward the cuff.
                float slim = kind[strongest] == 2 ? SleeveSlim : Mathf.Lerp(SleeveSlim, WristSlim, cuff ? 1 : along);
                vertices[v] = centre + (vertices[v] - centre) * slim;
            }
            var copy = Object.Instantiate(source);
            copy.name = source.name + " (learner arms)";
            copy.subMeshCount = 1;
            copy.vertices = vertices;
            copy.boneWeights = weights;
            copy.SetTriangles(keep, 0, true);
            return copy;
        }

        /// <summary>Re-dyes the paramedic jacket once on the GPU: luminance kept, hue replaced, reflective bands toned down.</summary>
        static Texture2D Dye(Texture source)
        {
            var shader = Resources.Load<Shader>("Visual/RescuerClothingDye");
            if (source == null || shader == null || !shader.isSupported) return null;
            var material = new Material(shader);
            var linear = ClothingColour.linear; material.SetVector("_Target", new Vector4(linear.r, linear.g, linear.b, 1)); // a vector is not gamma-converted
            const int size = 1024;
            var target = RenderTexture.GetTemporary(size, size, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var previous = RenderTexture.active;
            Graphics.Blit(source, target, material);
            RenderTexture.active = target;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, true, false) { name = "Learner sleeves (dyed)", wrapMode = TextureWrapMode.Clamp, anisoLevel = 2 };
            texture.ReadPixels(new Rect(0, 0, size, size), 0, 0, true);
            texture.Apply(true, true);
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(target);
            Destroy(material);
            return texture;
        }

        /// <summary>Poses the arms for this frame. With <paramref name="cpr"/> the shoulders go over the hands (arms straight);
        /// <paramref name="patient"/> (optional) lets the elbows swing round instead of passing through the patient (<paramref name="trunkOnly"/>:
        /// only his trunk counts, as when the arms go round a standing patient).</summary>
        public void Solve(Transform eye, float floor, bool leftTracked, bool rightTracked, RescuerBodyContact patient, bool trunkOnly, bool cpr, Vector3 cprPoint, Vector3 cprAcross)
        {
            if (!initialised || eye == null) return;
            float dt = Mathf.Clamp(Time.deltaTime, 0, .1f);

            // ---- Yaw: follows the head beyond a dead zone, then recentres gently; never pitch or roll.
            var look = eye.forward;
            // Looking straight down the camera's up vector is where the face points; looking up, it is behind.
            var facing = look.y < 0 ? look + eye.up : look - eye.up;
            var flat = new Vector3(facing.x, 0, facing.z);
            if (flat.sqrMagnitude < 1e-6f) flat = transform.forward;
            float headYaw = Mathf.Atan2(flat.x, flat.z) * Mathf.Rad2Deg;
            if (!snapped) bodyYaw = headYaw;
            float delta = Mathf.DeltaAngle(bodyYaw, headYaw);
            if (Mathf.Abs(delta) > YawDeadZone) bodyYaw += delta - Mathf.Sign(delta) * YawDeadZone;
            bodyYaw = Mathf.LerpAngle(bodyYaw, headYaw, 1 - Mathf.Exp(-dt * YawRecentre * Mathf.Clamp01((Mathf.Abs(delta) - 8) / 20)));
            // CPR: kneeling beside the chest, facing across the patient.
            if (cpr && cprAcross.sqrMagnitude > .5f) bodyYaw = Mathf.LerpAngle(bodyYaw, Mathf.Atan2(cprAcross.x, cprAcross.z) * Mathf.Rad2Deg, 1 - Mathf.Exp(-dt * 8));
            var yaw = Quaternion.Euler(0, bodyYaw, 0);
            var forward = yaw * Vector3.forward; var right = yaw * Vector3.right;

            // ---- Shoulders from the eyes through a simple neck.
            float pitch = Mathf.Clamp(Mathf.Asin(Mathf.Clamp(-look.y, -1, 1)) * Mathf.Rad2Deg, -60, 85) * NeckPitchShare;
            var shoulders = eye.position + Quaternion.Euler(pitch, headYaw, 0) * EyeToNeckBase + Vector3.down * NeckBaseToShoulders;
            if (cpr && leftTracked && rightTracked)
            {
                // Shoulders straight over the hands, elbows locked: the arms drop vertically to the sternum and ride every stroke.
                var wrists = (gloveHand[0].position + gloveHand[1].position) * .5f;
                float reach = (upperLength[0] + foreLength[0]) * .985f;
                var over = wrists + Vector3.up * Mathf.Sqrt(Mathf.Max(.01f, reach * reach - ShoulderHalfWidth * ShoulderHalfWidth)) - cprAcross * .03f;
                shoulders += Vector3.ClampMagnitude(over - shoulders, MaxCprShift);
            }
            // Leaning in: a glove beyond the arm's reach draws the shoulders toward it (bounded).
            var lean = Vector3.zero; LastReachGap = 0;
            for (int s = 0; s < 2; s++)
            {
                if (!(s == 0 ? leftTracked : rightTracked)) continue;
                var joint = shoulders + right * (s == 0 ? -ShoulderHalfWidth : ShoulderHalfWidth);
                var d = gloveHand[s].position - joint; float excess = d.magnitude - (upperLength[s] + foreLength[s]) * .98f;
                if (excess > 0) lean += d.normalized * excess;
            }
            shoulders += Vector3.ClampMagnitude(lean, MaxShoulderReach);

            // ---- Invisible trunk, upright with the yaw, just to carry the clavicles; then each shoulder joint where it belongs.
            transform.SetPositionAndRotation(new Vector3(shoulders.x, floor, shoulders.z), yaw);
            bip.rotation = yaw * restBip; spine.rotation = yaw * restSpine; spine1.rotation = yaw * restSpine1;
            spine2.rotation = yaw * restSpine2; neck.rotation = yaw * restNeck;
            bip.position += shoulders - (upper[0].position + upper[1].position) * .5f;
            for (int s = 0; s < 2; s++)
            {
                var joint = shoulders + right * (s == 0 ? -ShoulderHalfWidth : ShoulderHalfWidth);
                var from = upper[s].position - clavicle[s].position; var to = joint - clavicle[s].position;
                if (from.sqrMagnitude > 1e-6f && to.sqrMagnitude > 1e-6f) clavicle[s].rotation = Quaternion.FromToRotation(from, to) * clavicle[s].rotation;
            }

            // ---- Arms.
            for (int s = 0; s < 2; s++)
            {
                float sign = s == 0 ? -1 : 1;
                bool tracked = s == 0 ? leftTracked : rightTracked;
                var target = tracked ? gloveHand[s].position : upper[s].position + Vector3.down * .5f + forward * .06f + right * sign * .04f;
                // Elbows out, down and a little back: the natural bend for work in front of the chest.
                var pole = right * sign * .7f + Vector3.down - forward * .3f;
                float gap = TwoBone(upper[s], fore[s], target, upperLength[s], foreLength[s], pole);
                // If the forearm or the elbow would pass through the patient (reaching over a seated patient's shoulder, arms
                // round a standing one), try the elbow wide and the elbow low, and keep the bend that goes least into him.
                if (tracked && patient != null && patient.IsBound && !cpr)
                {
                    float inside = ArmInside(patient, trunkOnly, s, target);
                    if (inside > 0)
                    {
                        int bestPole = 0; float bestInside = inside, bestGap = gap;
                        for (int k = 1; k <= 2; k++)
                        {
                            var alternative = k == 1 ? right * sign * 1.6f + Vector3.down * .35f - forward * .25f : right * sign * .25f + Vector3.down - forward * .15f;
                            float g = TwoBone(upper[s], fore[s], target, upperLength[s], foreLength[s], alternative);
                            float a = ArmInside(patient, trunkOnly, s, target);
                            if (a < bestInside - .002f) { bestInside = a; bestPole = k; bestGap = g; }
                        }
                        var chosen = bestPole == 0 ? pole : bestPole == 1 ? right * sign * 1.6f + Vector3.down * .35f - forward * .25f : right * sign * .25f + Vector3.down - forward * .15f;
                        gap = TwoBone(upper[s], fore[s], target, upperLength[s], foreLength[s], chosen);
                    }
                }
                if (tracked)
                {
                    LastReachGap = Mathf.Max(LastReachGap, gap);
                    // Split the wrist roll between forearm and hand, as the radius does; the hand matches the glove exactly.
                    var handRotation = gloveHand[s].rotation;
                    var relative = Quaternion.Inverse(fore[s].rotation) * handRotation * Quaternion.Inverse(restHandLocal[s]);
                    float twist = Twist(relative, Vector3.left);
                    fore[s].rotation = fore[s].rotation * Quaternion.AngleAxis(Mathf.Clamp(twist * .5f, -80, 80), Vector3.left);
                    hand[s].rotation = handRotation;
                }
                else hand[s].localRotation = restHandLocal[s];
                hand[s].localScale = Vector3.one * HandScale; // the cuff's last ring tucks into the glove
            }
            snapped = true;
        }

        /// <summary>Analytic two-bone IK in the plane of the pole; never stretches. Returns how far the end stays from the target.</summary>
        static float TwoBone(Transform root, Transform mid, Vector3 target, float a, float b, Vector3 pole)
        {
            var origin = root.position;
            var toTarget = target - origin; float distance = toTarget.magnitude;
            var direction = distance > 1e-5f ? toTarget / distance : Vector3.down;
            float reach = Mathf.Clamp(distance, Mathf.Abs(a - b) + .01f, a + b - .0005f);
            float cosA = Mathf.Clamp((a * a + reach * reach - b * b) / (2 * a * reach), -1, 1);
            var bend = Vector3.ProjectOnPlane(pole, direction);
            if (bend.sqrMagnitude < 1e-6f) bend = Vector3.ProjectOnPlane(Vector3.down, direction);
            if (bend.sqrMagnitude < 1e-6f) bend = Vector3.ProjectOnPlane(Vector3.forward, direction);
            bend.Normalize();
            var elbow = origin + direction * (cosA * a) + bend * (Mathf.Sqrt(1 - cosA * cosA) * a);
            var end = origin + direction * reach;
            var hinge = Vector3.Cross(bend, direction).normalized;
            Aim(root, elbow - origin, hinge);
            Aim(mid, end - mid.position, hinge);
            return Mathf.Max(0, distance - reach);
        }

        static void Aim(Transform bone, Vector3 direction, Vector3 hinge)
        {
            if (direction.sqrMagnitude < 1e-8f) return;
            var up = Vector3.ProjectOnPlane(hinge, direction);
            if (up.sqrMagnitude < 1e-8f) return;
            bone.rotation = Quaternion.LookRotation(direction, up) * LimbFrame;
        }

        /// <summary>Signed angle (degrees) of the twist part of <paramref name="q"/> about <paramref name="axis"/>.</summary>
        /// <summary>How deep the forearm (elbow, middle, three quarters) and the lower upper arm go into the patient, summed.</summary>
        float ArmInside(RescuerBodyContact patient, bool trunkOnly, int s, Vector3 wrist)
        {
            var elbow = fore[s].position;
            return patient.Penetration(elbow, .01f, trunkOnly, out _, out _) +
                patient.Penetration(Vector3.Lerp(elbow, wrist, .5f), .01f, trunkOnly, out _, out _) +
                patient.Penetration(Vector3.Lerp(elbow, wrist, .75f), .005f, trunkOnly, out _, out _) +
                patient.Penetration(Vector3.Lerp(upper[s].position, elbow, .7f), .01f, trunkOnly, out _, out _);
        }
        static float Twist(Quaternion q, Vector3 axis)
        {
            float p = Vector3.Dot(new Vector3(q.x, q.y, q.z), axis);
            return Mathf.DeltaAngle(0, 2 * Mathf.Atan2(p, q.w) * Mathf.Rad2Deg);
        }

        void OnDestroy()
        {
            if (armsMesh != null) Destroy(armsMesh);
            if (clothing != null) Destroy(clothing);
            if (dyed != null) Destroy(dyed);
        }
    }
}
