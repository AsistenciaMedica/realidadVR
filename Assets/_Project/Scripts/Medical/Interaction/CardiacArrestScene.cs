using System.Collections.Generic;
using System.Linq;
using EmergencyVR.Patient.Presentation;
using EmergencyVR.Scenarios;
using UnityEngine;

namespace EmergencyVR.Medical.Interaction
{
    /// <summary>
    /// People around a cardiac arrest (gym, pitch, street): the witness fetches the AED when asked and sets it down on
    /// the floor beside the patient, on the learner's side; bystanders step back while the AED analyses or shocks;
    /// the witness reacts when the patient breathes again; two paramedics walk in when the simulated ambulance
    /// arrives and take over after the learner's handover. Clinical state and timing always come from the case runtime
    /// (timeline events "rosc" and "ems-arrival"); the only action submitted here is the AED arriving (BringAED).
    /// </summary>
    [DefaultExecutionOrder(205)]
    public sealed class CardiacArrestScene : MonoBehaviour
    {
        const float WalkSpeed = 1.3f, ParamedicSpeed = 1.2f, ClearDistance = 1.75f;
        /// <summary>Guided practice only: the wait for the ambulance after the patient is safe in the recovery position
        /// runs this many times faster (the case clock and the report still count the full simulated time).</summary>
        public const float EmsWaitClockScale = 4f;
        public enum ErrandStage { None, ToStorage, PickUp, ToPatient, PutDown, ToStandby, Done }

        sealed class Walker
        {
            public Transform root, bip, hand; public CharacterAnimator motion; public SupportingActor actor;
            public readonly List<Vector3> path = new List<Vector3>();
            public Vector3 bipRest, face; public bool hasFace, plant = true, clearing;
            public string idle, crouch, talk; public float speed = WalkSpeed, busyUntil;
            public bool Moving => path.Count > 0;
        }

        MedicalProcedureRig rig;
        ReviewCaseSession review;
        ScenarioSupportingCast cast;
        object attempt;
        Walker witness;
        readonly Dictionary<SupportingActor, Walker> bystanders = new Dictionary<SupportingActor, Walker>();
        readonly List<Walker> paramedics = new List<Walker>();
        float stageTime, clock, registerAt;
        Pose carryFrom, ground;
        Vector3 dropPoint;
        bool roscSeen, leadGreeted, handoverThanked, callNoticeShown, waitingClockActive;
        float waitingClock;
        /// <summary>Side of the patient the crew works from, fixed when they arrive (the learner may move around).</summary>
        float crewSide = 1;

        public ErrandStage Stage { get; private set; }
        /// <summary>Where the witness set the AED down (world), for tests and the visual tour.</summary>
        public Vector3 DropPoint => dropPoint;
        public bool AedDelivered { get; private set; }
        public string WitnessName => witness?.actor == null ? "" : witness.actor.AppearanceId;
        public SupportingActor Witness => witness?.actor;
        public IReadOnlyList<Transform> Paramedics => paramedics.Select(p => p.root).ToList();
        public bool ClockAccelerated => waitingClockActive;

        public static CardiacArrestScene Attach(ReviewCaseSession owner, ScenarioSupportingCast cast)
        {
            var scene = owner.Procedures.gameObject.AddComponent<CardiacArrestScene>();
            scene.review = owner; scene.rig = owner.Procedures; scene.cast = cast;
            owner.Procedures.Arrest = scene;
            owner.ActionInterceptor = scene.Intercept;
            owner.ActionPromptOverride = scene.Prompt;
            return scene;
        }

        public static bool AppliesTo(MedicalScenarioDefinition definition) =>
            definition != null && definition.clinicalV2 == null &&
            (definition.environment == "gym" || definition.environment == "mall" || definition.environment == "football" || definition.environment == "street") &&
            definition.actions.Any(a => a.action == "BringAED") && definition.actions.Any(a => a.action == "AnalyzeRhythm");

        /// <summary>The selected case has a witness who can be asked to fetch the AED.</summary>
        public bool HandlesAEDRequests => review != null && AppliesTo(review.Selected.medical) && rig.AllowsEquipment(MedicalToolKind.AED);
        MedicalPhysicalTool aedTool;
        MedicalPhysicalTool Aed
        {
            get
            {
                if (aedTool == null) aedTool = rig.GetComponentsInChildren<MedicalPhysicalTool>(true).FirstOrDefault(t => t.Kind == MedicalToolKind.AED);
                return aedTool;
            }
        }
        bool Active
        {
            get
            {
                var manager = review?.Manager;
                return manager != null && manager.IsRunning && manager.MedicalSession != null && AppliesTo(manager.MedicalDefinition) &&
                    rig.AllowsEquipment(MedicalToolKind.AED) && Aed != null && Aed.gameObject.activeInHierarchy;
            }
        }
        MedicalScenarioRuntime Session => review.Manager.MedicalSession;
        bool Done(string action)
        {
            var definition = review.Manager.MedicalDefinition; var done = Session.Completed;
            return definition.actions.Any(a => a.action == action && a.kind == "required" && done.Contains(a.id));
        }
        PatientFootprint Footprint => PatientFootprint.Of(rig.Visuals);
        static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0, v.z);
        Vector3 Viewer => Camera.main != null ? Camera.main.transform.position : Flat(Footprint.Chest) + Vector3.left;
        // Which side of the patient the rescuer is on: their body, a little behind the eyes. A rescuer leaning over the
        // chest during CPR has the eyes past the midline, but the knees and hips stay on their own side.
        Vector3 RescuerBody => Camera.main != null
            ? Camera.main.transform.position - Vector3.ProjectOnPlane(Camera.main.transform.forward, Vector3.up).normalized * .35f
            : Viewer;
        bool Female(Walker w) => w.idle.StartsWith("f_");

        // ---------------------------------------------------------------- requests

        public bool CanRequestAED => Active && witness != null && (Stage == ErrandStage.None || Stage == ErrandStage.Done) &&
            !Done("BringAED") && Aed.IsAtStorage;

        string Place
        {
            get
            {
                switch (review.Manager.MedicalDefinition.environment)
                {
                    case "football": return "en el vestuario del club";
                    case "street": return "en el armario DEA de la farmacia";
                    default: return "en el armario del fondo";
                }
            }
        }

        /// <summary>Asks the witness to fetch the AED; returns what the learner hears back.</summary>
        public string RequestAED()
        {
            if (!Active) return "No hay ningún DEA que pedir en este caso.";
            if (witness == null) return "No hay nadie cerca: ve tú a por el DEA.";
            string name = WitnessName;
            if (Stage != ErrandStage.None && Stage != ErrandStage.Done && Stage != ErrandStage.ToStandby) return name + " ya ha ido a por el DEA.";
            if (Aed.IsHeld) return "Ya tienes el DEA en la mano: llévalo junto al paciente.";
            if (Done("BringAED") || !Aed.IsAtStorage) return "El DEA ya está aquí.";
            var fp = Footprint; var storage = Aed.StoragePose;
            var front = Flat(storage.rotation * Vector3.back); front = front.sqrMagnitude < .01f ? Vector3.back : front.normalized;
            var stand = SceneWalkPlanner.FreeSpot(Flat(storage.position) + front * .5f, fp);
            Direct(witness, true);
            Go(witness, stand, storage.position);
            Stage = ErrandStage.ToStorage; stageTime = 0;
            rig.Hint = name + " va a por el DEA (" + Place + "). Sigue con la RCP mientras tanto.";
            return name + ": «¡Voy a por el DEA!»";
        }

        bool Intercept(string id)
        {
            var rule = review.Selected.medical?.actions.FirstOrDefault(a => a.id == id);
            if (rule == null || rule.action != "BringAED" || !HandlesAEDRequests || !Active) return false;
            string reply = RequestAED();
            rig.HandsOn?.Announce(WitnessAskPoint() ?? Footprint.Chest + Vector3.up, reply);
            return true;
        }

        string Prompt(string id)
        {
            var rule = review.Selected.medical?.actions.FirstOrDefault(a => a.id == id);
            if (rule == null || rule.action != "BringAED" || !HandlesAEDRequests) return null;
            string name = witness != null ? WitnessName : "un testigo";
            if (Active && (Stage == ErrandStage.ToStorage || Stage == ErrandStage.PickUp || Stage == ErrandStage.ToPatient || Stage == ErrandStage.PutDown))
                return name + " trae el DEA…";
            return "Pedir a " + name + " que traiga el DEA";
        }

        /// <summary>Hint after the 112 call: what to do next with the people present.</summary>
        public string AfterEmergencyCall()
        {
            if (!Active || witness == null || Done("BringAED") || !Aed.IsAtStorage) return null;
            string how = rig.IsWindows ? "clic sobre " + (Female(witness) ? "ella" : "él") + " o panel de acciones" : "panel de acciones o toca su hombro";
            return "112 avisado: envían una ambulancia. Pide a " + WitnessName + " que traiga el DEA (" + how + ") y empieza la RCP.";
        }

        public Vector3? WitnessAskPoint() => witness == null || witness.root == null ? (Vector3?)null : witness.root.position + Vector3.up * 1.25f;

        public bool CanHandover => Active && paramedics.Count > 0 && paramedics[0].hasFace && !paramedics[0].Moving && !Done("Handover");
        public Vector3? ParamedicPoint() => paramedics.Count == 0 || paramedics[0].root == null ? (Vector3?)null : paramedics[0].root.position + Vector3.up * 1.3f;

        // ---------------------------------------------------------------- update

        void Update()
        {
            bool active = Active;
            var session = active ? Session : null;
            if (!active || !ReferenceEquals(session, attempt)) { Clear(); attempt = session; }
            if (!active || review.Manager.IsPaused) return;
            BindCast();
            float dt = Time.deltaTime; clock += dt;
            UpdateErrand(dt);
            UpdateClearing();
            UpdateRecovery();
            UpdateParamedics();
            UpdateWaitingClock(dt);
            RegisterDelivery();
            foreach (var w in AllWalkers()) if (w.Moving) Step(w, dt); else if (w.hasFace) Face(w, w.face, 6);
        }

        IEnumerable<Walker> AllWalkers()
        {
            if (witness != null) yield return witness;
            foreach (var b in bystanders.Values) if (b != witness) yield return b;
            foreach (var p in paramedics) yield return p;
        }

        void BindCast()
        {
            var current = cast == null ? null : cast.Witness;
            if (witness != null && witness.actor != current) { witness = null; Stage = ErrandStage.None; }
            if (cast == null) return;
            foreach (var actor in cast.Actors)
                if (actor != null && !bystanders.ContainsKey(actor)) bystanders[actor] = Make(actor);
            foreach (var gone in bystanders.Keys.Where(a => a == null).ToList()) bystanders.Remove(gone);
            if (witness == null && current != null && bystanders.TryGetValue(current, out var w)) witness = w;
        }

        Walker Make(SupportingActor actor)
        {
            bool female = actor.Motion != null && actor.Motion.Playing != null && actor.Motion.Playing.StartsWith("f_");
            var w = new Walker
            {
                root = actor.transform, actor = actor, motion = actor.Motion,
                idle = female ? "f_idle_breathe_01" : "m_idle_breathe_01", crouch = female ? "f_crouch_idle" : "m_crouch_idle",
                talk = female ? "f_gestic_talk_neutral_01" : "m_gestic_talk_neutral_01",
            };
            Bones(w);
            return w;
        }

        static void Bones(Walker w)
        {
            foreach (var bone in w.root.GetComponentsInChildren<Transform>())
            {
                if (bone.name == "Bip01") w.bip = bone;
                if (bone.name == "Bip01 R Hand") w.hand = bone;
            }
            if (w.bip != null) w.bipRest = w.root.InverseTransformPoint(w.bip.position);
        }

        void Direct(Walker w, bool directed)
        {
            if (w?.actor == null) return;
            var attention = w.actor.GetComponent<WitnessAttentionBehaviour>();
            if (!directed) { w.motion.Play(w.idle, .5f); w.hasFace = false; w.plant = true; }
            if (attention != null) attention.Directed = directed;
        }

        void Go(Walker w, Vector3 to, Vector3 face)
        {
            w.path.Clear();
            w.path.AddRange(SceneWalkPlanner.Plan(w.root.position, to, Footprint));
            w.face = face; w.hasFace = true; w.plant = true;
        }

        void Step(Walker w, float dt)
        {
            var target = w.path[0]; target.y = w.root.position.y;
            var to = target - w.root.position; to.y = 0;
            float step = w.speed * dt;
            if (to.sqrMagnitude > 1e-4f)
                w.root.rotation = Quaternion.Slerp(w.root.rotation, Quaternion.LookRotation(to.normalized), 1 - Mathf.Exp(-dt * 9));
            if (to.magnitude <= step) { w.root.position = target; w.path.RemoveAt(0); }
            else w.root.position += to.normalized * step;
            w.motion.Play(w.path.Count > 0 ? "m_walk_neutral_01" : w.idle, w.path.Count > 0 ? .25f : .45f);
        }

        /// <summary>Turned towards the point it was sent to look at (so control can return to its idle presence).</summary>
        static bool Facing(Walker w)
        {
            if (!w.hasFace) return true;
            var direction = Flat(w.face - w.root.position);
            return direction.sqrMagnitude < .0004f || Vector3.Angle(Flat(w.root.forward), direction) < 12;
        }

        static void Face(Walker w, Vector3 point, float rate)
        {
            var direction = Flat(point - w.root.position);
            if (direction.sqrMagnitude < .0004f) return;
            w.root.rotation = Quaternion.Slerp(w.root.rotation, Quaternion.LookRotation(direction.normalized), 1 - Mathf.Exp(-Time.deltaTime * rate));
        }

        // ---------------------------------------------------------------- the witness brings the AED

        void UpdateErrand(float dt)
        {
            if (witness == null || Stage == ErrandStage.None || Stage == ErrandStage.Done) return;
            var aed = Aed; stageTime += dt;
            switch (Stage)
            {
                case ErrandStage.ToStorage:
                    if (!aed.IsAtStorage) { GiveUp("¡Ah, ya lo tienes tú!"); return; }
                    if (witness.Moving) return;
                    Stage = ErrandStage.PickUp; stageTime = 0;
                    witness.motion.Play(aed.StoragePose.position.y < .75f ? witness.crouch : witness.idle, .35f);
                    witness.plant = false;
                    return;
                case ErrandStage.PickUp:
                    if (stageTime < .5f) return;
                    if (!aed.IsCarried)
                    {
                        if (!aed.IsAtStorage) { GiveUp("¡Ah, ya lo tienes tú!"); return; }
                        carryFrom = new Pose(aed.transform.position, aed.transform.rotation); aed.BeginCarry();
                    }
                    if (stageTime < 1.25f) return;
                    var fp = Footprint; float side = fp.SideOf(RescuerBody);
                    dropPoint = fp.Chest + fp.Lateral * side * .55f + fp.HeadAxis * .1f;
                    var stand = SceneWalkPlanner.FreeSpot(dropPoint + fp.Lateral * side * .4f + fp.HeadAxis * .42f, fp);
                    witness.motion.Play(witness.idle, .3f);
                    Go(witness, stand, dropPoint);
                    Stage = ErrandStage.ToPatient; stageTime = 0;
                    return;
                case ErrandStage.ToPatient:
                    if (witness.Moving) return;
                    {
                        // The learner may have moved meanwhile: set it down on their side of the patient now.
                        var fp2 = Footprint; float side2 = fp2.SideOf(RescuerBody);
                        dropPoint = fp2.Chest + fp2.Lateral * side2 * .55f + fp2.HeadAxis * .1f;
                        if (!MedicalPhysicalTool.FindSurface(dropPoint + Vector3.up * .8f, 2f, out var surface)) surface = new Vector3(dropPoint.x, witness.root.position.y, dropPoint.z);
                        ground = new Pose(surface, Quaternion.LookRotation(-fp2.Lateral * side2, Vector3.up));
                        witness.face = dropPoint; witness.hasFace = true;
                    }
                    Stage = ErrandStage.PutDown; stageTime = 0;
                    witness.motion.Play(witness.crouch, .4f); witness.plant = false;
                    return;
                case ErrandStage.PutDown:
                    if (aed.IsCarried && stageTime >= 1.25f)
                    {
                        aed.PlaceAt(ground.position, ground.rotation); AedDelivered = true;
                        string reply = WitnessName + ": «Aquí tienes el DEA. Ábrelo y sigue lo que dice.»";
                        rig.HandsOn?.Announce(WitnessAskPoint() ?? dropPoint, reply);
                        if (rig.SubmitNext("BringAED")) rig.Hint = "El DEA está a tu lado: abre la tapa, enciéndelo y coloca los parches.";
                        else rig.Hint = "El DEA está a tu lado. Antes de usarlo, llama al 112 con el teléfono.";
                    }
                    if (stageTime < 2f) return;
                    var fp3 = Footprint; float side3 = fp3.SideOf(RescuerBody);
                    var standby = SceneWalkPlanner.FreeSpot(fp3.Chest + fp3.HeadAxis * 1.75f - fp3.Lateral * side3 * .7f, fp3);
                    witness.motion.Play(witness.idle, .3f);
                    Go(witness, standby, fp3.Chest);
                    Stage = ErrandStage.ToStandby; stageTime = 0;
                    return;
                case ErrandStage.ToStandby:
                    if (witness.Moving || !Facing(witness)) return;
                    Direct(witness, false); Stage = ErrandStage.Done;
                    return;
            }
        }

        void GiveUp(string line)
        {
            if (Aed.IsCarried) Aed.RestBelow();
            rig.HandsOn?.Announce(WitnessAskPoint() ?? Footprint.Chest, WitnessName + ": " + line);
            var fp = Footprint;
            Go(witness, SceneWalkPlanner.FreeSpot(fp.Chest + fp.HeadAxis * 1.75f - fp.Lateral * fp.SideOf(RescuerBody) * .7f, fp), fp.Chest);
            Stage = ErrandStage.ToStandby; stageTime = 0;
        }

        /// <summary>Hand pose of a person carrying the AED by its handle, screen facing outwards.</summary>
        Pose CarryPose()
        {
            var hand = witness.hand != null ? witness.hand.position : witness.root.position + Vector3.up * .8f + witness.root.right * .22f;
            var rotation = Quaternion.LookRotation(Vector3.up, witness.root.right);
            return new Pose(hand - rotation * new Vector3(0, -.02f, .13f), rotation);
        }

        void LateUpdate()
        {
            if (!Active || review.Manager.IsPaused) return;
            // Mocap clips carry hip translation; keep each walking body over its own feet.
            foreach (var w in AllWalkers())
                if (w.bip != null && w.plant && (w.actor == null || w.actor.GetComponent<WitnessAttentionBehaviour>()?.Directed == true))
                {
                    var rest = w.root.TransformPoint(w.bipRest); var p = w.bip.position;
                    w.bip.position = new Vector3(rest.x, p.y, rest.z);
                }
            if (witness == null || !Aed.IsCarried) return;
            var carry = CarryPose();
            if (Stage == ErrandStage.PickUp)
            {
                float k = Mathf.SmoothStep(0, 1, Mathf.Clamp01((stageTime - .5f) / .6f));
                Aed.CarryTo(Vector3.Lerp(carryFrom.position, carry.position, k), Quaternion.Slerp(carryFrom.rotation, carry.rotation, k));
            }
            else if (Stage == ErrandStage.PutDown)
            {
                float k = Mathf.SmoothStep(0, 1, Mathf.Clamp01((stageTime - .45f) / .75f));
                var rest = ground.position + Vector3.up * (MedicalPhysicalTool.AEDSoleOffset + .002f);
                Aed.CarryTo(Vector3.Lerp(carry.position, rest, k), Quaternion.Slerp(carry.rotation, ground.rotation, k));
            }
            else Aed.CarryTo(carry.position, carry.rotation);
        }

        void RegisterDelivery()
        {
            if (clock < registerAt) return;
            registerAt = clock + .25f;
            var aed = Aed;
            if (Done("BringAED") || aed.IsCarried || aed.IsHeld || float.IsNaN(aed.RestSurfaceY) || Footprint.Distance(aed.transform.position) > 1.4f) return;
            if (rig.SubmitNext("BringAED")) { rig.Hint = "DEA junto al paciente: abre la tapa y enciéndelo."; return; }
            if (!callNoticeShown && !Done("CallEmergencyServices")) { callNoticeShown = true; rig.Hint = "El DEA está junto al paciente. Llama también al 112 con el teléfono."; }
        }

        // ---------------------------------------------------------------- stand clear, recovery, paramedics

        void UpdateClearing()
        {
            if (rig.AED == null || !rig.AED.RequiresNoContact) return;
            var fp = Footprint;
            foreach (var w in bystanders.Values)
            {
                if (w.actor == null || w.clearing || (w == witness && Stage != ErrandStage.None && Stage != ErrandStage.Done)) continue;
                var away = Flat(w.root.position - fp.Chest);
                if (away.magnitude >= 1.3f && fp.Distance(w.root.position) > .9f) continue;
                if (away.sqrMagnitude < .01f) away = -fp.Lateral * fp.SideOf(RescuerBody);
                Direct(w, true); w.clearing = true; w.speed = .9f;
                Go(w, SceneWalkPlanner.FreeSpot(fp.Chest + away.normalized * ClearDistance, fp), fp.Chest);
            }
            foreach (var w in bystanders.Values)
                if (w.clearing && !w.Moving && w.actor != null && Facing(w))
                { w.clearing = false; w.speed = WalkSpeed; Direct(w, false); }
        }

        void UpdateRecovery()
        {
            if (roscSeen || !Session.HasFired("rosc")) return;
            roscSeen = true;
            rig.Hint = "Ha vuelto a respirar: comprueba cómo respira (pecho) y colócale en posición lateral de seguridad (hombro). No retires los parches.";
            if (witness == null || (Stage != ErrandStage.None && Stage != ErrandStage.Done)) return;
            Direct(witness, true); witness.face = Footprint.Chest; witness.hasFace = true;
            witness.motion.Play(witness.talk, .4f); witness.busyUntil = clock + 3.4f;
            rig.HandsOn?.Announce(WitnessAskPoint() ?? Footprint.Chest, WitnessName + ": «¡Está respirando! ¡Ha tosido!»");
        }

        void UpdateParamedics()
        {
            if (witness != null && witness.busyUntil > 0 && clock >= witness.busyUntil) { witness.busyUntil = 0; Direct(witness, false); }
            if (paramedics.Count == 0 && Session.HasFired("ems-arrival")) SpawnParamedics();
            if (paramedics.Count == 0) return;
            var fp = Footprint; float far = crewSide;
            bool handedOver = Done("Handover");
            for (int i = 0; i < paramedics.Count; i++)
            {
                var p = paramedics[i];
                if (p.Moving) continue;
                if (!p.hasFace) continue;
                bool kneel = i == 1 || handedOver;
                if (i == 0 && !leadGreeted)
                {
                    leadGreeted = true; p.busyUntil = clock + 3.2f;
                    rig.HandsOn?.Announce(ParamedicPoint() ?? fp.Chest, "Sanitario: «Somos del 112. ¿Qué ha pasado?»");
                    rig.Hint = "Han llegado los sanitarios: comunica el relevo (" + (rig.IsWindows ? "clic sobre el sanitario" : "toca su hombro") + " o panel de acciones).";
                }
                if (i == 0 && !kneel) { p.face = Viewer; p.motion.Play(clock < p.busyUntil ? p.talk : p.idle, .5f); }
                if (i == 0 && handedOver && !handoverThanked)
                {
                    handoverThanked = true;
                    rig.HandsOn?.Announce(ParamedicPoint() ?? fp.Chest, "Sanitario: «Gracias, nos hacemos cargo. Buen trabajo.»");
                    rig.Hint = "Relevo hecho. Puedes finalizar el caso y revisar el resultado.";
                    Go(p, SceneWalkPlanner.FreeSpot(fp.Chest - fp.HeadAxis * .45f + fp.Lateral * far * .7f, fp), fp.Chest);
                    p.speed = .8f;
                    continue;
                }
                if (kneel) { p.face = fp.Chest; p.motion.Play(p.crouch, .5f); p.plant = false; }
            }
        }

        void SpawnParamedics()
        {
            var prefab = Resources.Load<GameObject>("Visual/Characters/Paramedic");
            if (prefab == null) return;
            var fp = Footprint; float far = crewSide = -fp.SideOf(RescuerBody);
            var entrance = Entrance(review.Manager.MedicalDefinition.environment);
            var targets = new[]
            {
                SceneWalkPlanner.FreeSpot(fp.Chest - fp.HeadAxis * .35f + fp.Lateral * far * 1.05f, fp),
                SceneWalkPlanner.FreeSpot(fp.Chest + fp.HeadAxis * .3f + fp.Lateral * far * .7f, fp),
            };
            for (int i = 0; i < 2; i++)
            {
                var start = entrance + Quaternion.Euler(0, 90, 0) * Flat(fp.Chest - entrance).normalized * (i == 0 ? .35f : -.35f) - Flat(fp.Chest - entrance).normalized * (i * .9f);
                var instance = Instantiate(prefab, start, Quaternion.LookRotation(Flat(fp.Chest - start).normalized), transform);
                instance.name = i == 0 ? "Paramedic (lead)" : "Paramedic";
                var capsule = instance.AddComponent<CapsuleCollider>(); capsule.center = Vector3.up * .9f; capsule.height = 1.8f; capsule.radius = .22f;
                CharacterContactShadow.Attach(instance, instance.GetComponentInChildren<SkinnedMeshRenderer>());
                var motion = instance.GetComponent<CharacterAnimator>() ?? instance.AddComponent<CharacterAnimator>();
                var w = new Walker { root = instance.transform, motion = motion, idle = "m_idle_breathe_01", crouch = "m_crouch_idle", talk = "m_gestic_talk_neutral_01", speed = ParamedicSpeed };
                Bones(w);
                motion.Play(w.idle, 0);
                Go(w, targets[i], fp.Chest);
                paramedics.Add(w);
            }
        }

        /// <summary>Where the ambulance crew comes in: the gym door, the pitch corner from the car park, the pavement from the kerb.</summary>
        static Vector3 Entrance(string environment)
        {
            switch (environment)
            {
                case "football": return new Vector3(-2f, 0, -15.2f);   // gate in the end-line fence, as in Case01Cast
                case "street": return new Vector3(2.6f, 0, -7f);
                default: return new Vector3(0, 0, -2.45f);
            }
        }

        void UpdateWaitingClock(float dt)
        {
            waitingClockActive = false;
            var definition = review.Manager.MedicalDefinition;
            var handover = definition.actions.FirstOrDefault(a => a.action == "Handover" && a.kind == "required");
            if (handover == null || Session.HasFired("ems-arrival") || !Session.HasFired("rosc") || !Done("RecoveryPosition")) { waitingClock = 0; return; }
            double arrival = Session.EarliestTime(handover.id) - Session.Elapsed;
            if (double.IsInfinity(arrival) || arrival <= 0) return;
            if (rig.TrainingMode && Time.timeScale > 0)
            {
                waitingClockActive = true;
                waitingClock += dt * (EmsWaitClockScale - 1);
                float whole = Mathf.Floor(Mathf.Min(waitingClock, (float)arrival));
                if (whole >= 1) { waitingClock -= whole; review.Manager.AdvanceTrainingTime(whole); }
            }
            rig.Hint = "Vigila que siga respirando hasta el relevo. Los sanitarios llegan en " + AEDInteractionController.Clock(arrival) +
                (waitingClockActive ? " (práctica guiada: espera ×4)." : ".");
        }

        void Clear()
        {
            foreach (var w in bystanders.Values) if (w.actor != null) Direct(w, false);
            bystanders.Clear(); witness = null;
            foreach (var p in paramedics) if (p.root != null) Destroy(p.root.gameObject);
            paramedics.Clear();
            Stage = ErrandStage.None; stageTime = 0; AedDelivered = false; roscSeen = leadGreeted = handoverThanked = callNoticeShown = false;
            waitingClock = 0; waitingClockActive = false; dropPoint = default; crewSide = 1;
        }

        void OnDestroy()
        {
            Clear();
            if (review != null && review.ActionInterceptor == (System.Func<string, bool>)Intercept) review.ActionInterceptor = null;
        }
    }
}
