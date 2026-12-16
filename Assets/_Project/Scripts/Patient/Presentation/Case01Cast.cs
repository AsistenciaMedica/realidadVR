using System.Collections.Generic;
using EmergencyVR.Dialogue;
using EmergencyVR.Scenarios;
using UnityEngine;

namespace EmergencyVR.Patient.Presentation
{
    /// <summary>
    /// CASE 01 supporting cast (Rocketbox, MIT): the single companion beside Daniel who can phone 112 when asked
    /// (a gym mate, a teammate in sports kit or a passer-by, always in clothes that fit the setting),
    /// and two paramedics who walk in from a sensible access of each environment when the simulated ambulance arrives.
    /// Presentation only: every clinical event still comes from the runtime and PhoneCallController.
    /// </summary>
    [DefaultExecutionOrder(210)]
    public sealed partial class Case01Cast : MonoBehaviour
    {
        const float WalkSpeed = 1.15f;

        // Where the crew steps into the scene. The gym door is in the back wall; on the pitch the crew comes
        // through the end-line fence; in the street they step off the ambulance parked at the kerb (+X side).
        // Read from the environment geometry only; nothing in Scripts/Environment is changed.
        Vector3 Entrance
        {
            get
            {
                switch (review?.Selected.medical?.environment)
                {
                    case "football": return EmergencyVR.Environment.DugoutStaging.Point(new Vector3(-2f, 0, -15.2f));
                    case "street": return new Vector3(3.5f, 0, -3f);
                    default: return new Vector3(0, 0, -2.75f);
                }
            }
        }
        // Offsets of the two paramedics around the access point, spread along the wall, fence line or kerb.
        Vector3 CrewSpread => review?.Selected.medical?.environment == "street" ? new Vector3(0, 0, 1) : new Vector3(1, 0, 0);

        // One companion per environment, in clothes that fit it: gym user, teammate in kit, passer-by.
        string CompanionAppearance
        {
            get
            {
                switch (review?.Selected.medical?.environment)
                {
                    case "football": return "Pablo";
                    case "street": return "Luis";
                    default: return "Mateo";
                }
            }
        }

        sealed class Walker
        {
            public Transform body; public CharacterAnimator motion;
            public Vector3 target; public Vector3 look;
            public ActorPresence presence;
            public float arrivedAt = -1;
            public int role;
            public CapsuleCollider collider;
        }

        ReviewCaseSession review;
        Case01PatientPresentation Body => review == null ? null : review.GetComponent<Case01PatientPresentation>();
        PhoneCallController Phone => review == null ? null : review.GetComponent<PhoneCallController>();
        SupportingActor companion;
        // Mocap hips/legs would drift the companion off their spot: keep them planted, as the other civilians do.
        readonly Dictionary<Transform, Pose> plantedBones = new Dictionary<Transform, Pose>();
        CharacterAnimator colleague;
        ActorPresence colleaguePresence;
        readonly List<Walker> paramedics = new List<Walker>();
        string attemptId;
        float presenceTime, stageChangedAt;
        PhoneCallStage lastStage;
        AudioSource sceneVoice;
        readonly float[] speechSamples = new float[128];

        public void Initialize(ReviewCaseSession owner) { review = owner; }

        void Update()
        {
            // Undo only our previous frame's additive offsets before the Animator evaluates its new pose.
            colleaguePresence?.Restore();
            foreach (var walker in paramedics) walker.presence.Restore();
            var body = Body;
            bool active = body != null && body.IsActive && review.Manager.IsRunning;
            string attempt = review?.Manager?.MedicalSession?.ClinicalState?.AttemptId;
            if (!active || attempt != attemptId) { Clear(); attemptId = active ? attempt : null; }
            if (!active) return;
            if (!review.Manager.IsPaused) presenceTime += Time.deltaTime;

            if (colleague == null)
            {
                // Same Rocketbox appearances as the rest of the cast; all are male, so the m_* clips apply.
                companion = SupportingActor.Create(transform, CompanionAppearance, false, EmergencyVR.Environment.DugoutStaging.IsStaged ? new Vector3(2.0f, 0, .2f) : new Vector3(1.45f, 0, 1.25f), body.HeadPosition);
                colleague = companion.Motion;
                companion.gameObject.name = review.Selected.medical.environment == "gym" ? "Gym companion" :
                    review.Selected.medical.environment == "football" ? "Teammate companion" : "Passer-by companion";
                Face(companion.transform, body.HeadPosition);
                colleaguePresence = new ActorPresence(companion.transform, 1.7f);
                PlantCompanion(companion.Motion.transform);
            }
            var phone = Phone;
            var stage = phone == null ? PhoneCallStage.Idle : phone.Stage;
            if (stage != lastStage) { stageChangedAt = presenceTime; lastStage = stage; }
            if (colleague != null)
            {
                bool reassuring = !body.IsAssisting && stage != PhoneCallStage.Delegated &&
                    ((stage == PhoneCallStage.EnRoute && presenceTime - stageChangedAt < 3.8f) ||
                    (stage == PhoneCallStage.Idle && Mathf.Repeat(presenceTime - 2.2f, 21.7f) < 5.4f));
                colleague.Play(stage == PhoneCallStage.Delegated ? "m_cell_phone_talk_01" :
                    reassuring ? "m_gestic_talk_neutral_01" : "m_idle_breathe_01", .85f, reassuring ? .16f : .08f);
            }

            if (phone != null && (phone.Stage == PhoneCallStage.Arrived || phone.Stage == PhoneCallStage.Done) && paramedics.Count == 0)
            {
                // Both kneel on Daniel's free side (+X), at hip and chest, leaving the learner's side (-X) open.
                var pelvis = body.PelvisPosition; var head = body.HeadPosition;
                var chest = Vector3.Lerp(pelvis, head, .6f);
                Arrive(new Vector3(pelvis.x + .72f, 0, pelvis.z - .25f), pelvis, Entrance + CrewSpread * .3f);
                Arrive(new Vector3(chest.x + .72f, 0, chest.z + .2f), head, Entrance - CrewSpread * .3f - Vector3.forward * .4f);
            }
            foreach (var walker in paramedics) Step(walker, body, stage);
        }

        void Arrive(Vector3 target, Vector3 look, Vector3 start)
        {
            var motion = Spawn("Paramedic", start);
            if (motion == null) return;
            paramedics.Add(new Walker { body = motion.transform, motion = motion, target = target, look = look,
                role = paramedics.Count, presence = new ActorPresence(motion.transform, 3.4f + paramedics.Count * 2.9f),
                collider = motion.GetComponent<CapsuleCollider>() });
        }

        void Step(Walker walker, Case01PatientPresentation patient, PhoneCallStage stage)
        {
            var to = walker.target - walker.body.position; to.y = 0;
            if (to.magnitude > .05f)
            {
                walker.motion.Play("m_walk_neutral_01", .25f);
                walker.body.rotation = Quaternion.Slerp(walker.body.rotation, Quaternion.LookRotation(to), 1 - Mathf.Exp(-Time.deltaTime * 6));
                walker.body.position += to.normalized * Mathf.Min(to.magnitude, WalkSpeed * Time.deltaTime);
                return;
            }
            if (walker.arrivedAt < 0) walker.arrivedAt = presenceTime;
            // The first clinician receives the learner's handover; the second attends to Daniel.
            // Kneeling only makes sense beside a patient on the floor, not beside a seated face.
            bool receivingHandover = walker.role == 0 && stage == PhoneCallStage.Arrived;
            bool kneeling = !receivingHandover && patient.HeadPosition.y < 1.05f;
            walker.look = receivingHandover && Camera.main != null ? Camera.main.transform.position :
                walker.role == 0 ? patient.HeadPosition : Vector3.Lerp(patient.PelvisPosition, patient.HeadPosition, .7f);
            bool greeting = receivingHandover && presenceTime - walker.arrivedAt < 3.1f;
            walker.motion.Play(kneeling ? "m_crouch_idle" : greeting ? "m_gestic_talk_neutral_01" :
                walker.role == 0 ? "m_idle_breathe_01" : "m_idle_breathe_02", .7f);
            // Finish the arrival turn once; later attention is handled by head and torso, not sliding feet.
            if (presenceTime - walker.arrivedAt < 1.2f) Face(walker.body, patient.HeadPosition, 2.5f);
            if (walker.collider != null)
            {
                walker.collider.height = kneeling ? 1.2f : 1.8f;
                walker.collider.center = Vector3.up * (walker.collider.height * .5f);
            }
        }

        void PlantCompanion(Transform model)
        {
            plantedBones.Clear();
            plantedBones[model] = new Pose(model.localPosition, model.localRotation);
            foreach (var bone in model.GetComponentsInChildren<Transform>())
            {
                if (bone.name == "Bip01" || bone.name == "Bip01 Pelvis" || bone.name == "Bip01 Spine")
                    plantedBones[bone] = new Pose(bone.localPosition, bone.localRotation);
                if (bone.name != "Bip01 L Thigh" && bone.name != "Bip01 R Thigh") continue;
                foreach (var legBone in bone.GetComponentsInChildren<Transform>())
                    plantedBones[legBone] = new Pose(legBone.localPosition, legBone.localRotation);
            }
        }

        static void Face(Transform body, Vector3 point, float rate = 0)
        {
            var direction = point - body.position; direction.y = 0;
            if (direction.sqrMagnitude < .0001f) return;
            var rotation = Quaternion.LookRotation(direction);
            body.rotation = rate <= 0 ? rotation : Quaternion.Slerp(body.rotation, rotation, 1 - Mathf.Exp(-Time.deltaTime * rate));
        }

        CharacterAnimator Spawn(string character, Vector3 position)
        {
            var prefab = Resources.Load<GameObject>("Visual/Characters/" + character);
            if (prefab == null) return null;
            var instance = Instantiate(prefab, position, Quaternion.identity, transform);
            var collider = instance.AddComponent<CapsuleCollider>();
            collider.center = Vector3.up * .9f; collider.height = 1.8f; collider.radius = .22f;
            CharacterContactShadow.Attach(instance, instance.GetComponentInChildren<SkinnedMeshRenderer>());
            return instance.AddComponent<CharacterAnimator>();
        }

        void Clear()
        {
            if (companion != null) Destroy(companion.gameObject);
            companion = null; colleague = null; colleaguePresence = null; plantedBones.Clear();
            foreach (var walker in paramedics) if (walker.body != null) Destroy(walker.body.gameObject);
            paramedics.Clear();
            presenceTime = stageChangedAt = 0; lastStage = PhoneCallStage.Idle; sceneVoice = null;
        }

        void OnDisable() { Clear(); }
    }
}
