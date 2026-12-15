using System.Collections.Generic;
using System.Linq;
using EmergencyVR.Dialogue;
using EmergencyVR.Medical;
using EmergencyVR.Medical.Interaction;
using EmergencyVR.Patient.Presentation;
using EmergencyVR.Scenarios;
using UnityEngine;

namespace EmergencyVR.UI
{
    /// <summary>Gesto que enseña la mano fantasma en el visor.</summary>
    public enum GuideGesture { None, Shake, Hold, Press, Grab, CarryPad, Compress, BackBlow, Abdominal, LeanIn }

    /// <summary>
    /// Guided practice: one explicit step at a time, a world-space arrow and floor path to where the learner must go,
    /// the UI control or body zone to use and, in the headset, a ghost hand, a world card and a spoken line.
    /// Steps complete only from evidence recorded by the clinical runtime, never from the guide itself.
    /// Evaluation mode shows nothing. Windows keeps the keyboard/mouse texts; the headset uses Resources/Guide/GuideSteps.json.
    /// </summary>
    public sealed partial class GuidedPracticeDirector : MonoBehaviour
    {
        public enum Target { None, Patient, PatientChest, Phone, TransitionArea, Zone, Object }

        public sealed class Step
        {
            public string Id, Title, Detail;
            public Target Target;
            public string[] Controls;
            /// <summary>Entrada de Resources/Guide/GuideSteps.json: texto de visor y voz.</summary>
            public string Key;
            /// <summary>Zona de HandsOnInteraction que se ilumina (hombros, pecho, cabeza, espalda, DEA...).</summary>
            public string Zone;
            /// <summary>Punto del mundo cuando el paso se refiere a un objeto (telefono, parche).</summary>
            public Vector3? Point, Point2;
            public float Radius = .12f;
            public GuideGesture Gesture;
            /// <summary>El paso avanza dentro del mismo numero (por ejemplo abrir el DEA y luego encenderlo).</summary>
            public bool SubStep;
            /// <summary>Conserva el Detail calculado (cuentas atras, progreso) en lugar del texto fijo del visor.</summary>
            public bool KeepDetail;
            /// <summary>El punto solo guia el camino (flecha y suelo); no se dibuja el anillo de gesto ni la mano.</summary>
            public bool WalkOnly;
        }

        const float ArrivalRadius = 1.35f;
        const int Chevrons = 14;
        const float ChevronSpacing = .45f;

        ReviewCaseSession review;
        Camera viewer;
        bool vr;
        Transform root, arrow, ring, pulse, offscreen;
        readonly List<Transform> chevrons = new List<Transform>();
        Material glow;
        Mesh arrowMesh, chevronMesh, ringMesh, pulseMesh;
        bool approached;
        string attemptId;

        public Step Current { get; private set; }
        public int StepNumber { get; private set; }
        public int StepCount { get; private set; }
        public bool Active => Current != null;
        /// <summary>True cuando la guia se presenta para el visor (textos, mano fantasma, tarjeta y voz de Quest).</summary>
        public bool Headset => vr;
        public MedicalProcedureRig Rig => review == null ? null : review.Procedures;
        public Camera Viewer => viewer;
        HandsOnInteraction Hands => Rig == null ? null : Rig.HandsOn;
        string PatientName => review?.Selected?.medical?.patientIdentity?.displayName ?? "";

        public void Initialize(ReviewCaseSession session, Camera camera, bool headset = false)
        {
            review = session; viewer = camera; vr = headset;
            BuildVisuals();
            if (!vr) return;
            gameObject.AddComponent<GuideNarrator>().Initialize(this);
            gameObject.AddComponent<GuideWorldCard>().Initialize(this);
            gameObject.AddComponent<GuideGhostHand>().Initialize(this);
        }

        Case01PatientPresentation Body => review == null ? null : review.GetComponent<Case01PatientPresentation>();
        ClinicalHelpController Help => review == null ? null : review.GetComponent<ClinicalHelpController>();

        void Update()
        {
            Current = Evaluate();
            bool walk = false, anchored = false;
            Vector3 walkPoint = default, anchor = default; float anchorRadius = .1f;
            if (Current != null)
            {
                walk = Current.Target != Target.None && TryTarget(Current, out walkPoint);
                anchored = TryAnchor(Current, out anchor, out anchorRadius);
            }
            root.gameObject.SetActive(walk || anchored);
            if (walk || anchored) Present(walk, walkPoint, anchored, anchor, anchorRadius);
        }

        /// <summary>Returns the first incomplete step in guided practice, or null when guidance must stay hidden.</summary>
        Step Evaluate()
        {
            var manager = review == null ? null : review.Manager;
            var runtime = manager == null ? null : manager.MedicalSession;
            if (runtime == null || !manager.IsRunning || manager.IsPaused || !review.Procedures.TrainingMode)
            { StepCount = 0; return null; }
            // Paro y atragantamiento (motor clasico): solo hay guia en el visor.
            if (!runtime.Capabilities.usesObservedPatientData) return vr ? EvaluateAction(runtime) : Hidden();
            if (Body == null || !Body.IsActive) return Hidden();
            return EvaluateObserved(runtime);
        }

        Step Hidden() { StepCount = 0; return null; }

        Step EvaluateObserved(MedicalScenarioRuntime runtime)
        {
            var clinical = runtime.ClinicalState;
            if (clinical == null) return null;
            if (attemptId != clinical.AttemptId) { attemptId = clinical.AttemptId; approached = false; }

            var observations = runtime.Observations;
            var interviews = observations.Interviews;
            var physical = observations.Physical;
            bool Asked(DialogueIntent intent) => interviews.Any(x => x.intent == intent);
            bool Observed(string type) => physical.Any(x => x.type == type && x.valid);
            bool Achieved(string objective) => runtime.ObjectiveProgress.Any(x => x.objectiveId == objective &&
                (x.result == ObjectiveResult.AchievedIndependently || x.result == ObjectiveResult.AchievedWithGuidance));
            bool lying = clinical.EffectivePhysicalPosition == PhysicalPosition.Supine || Achieved("OBJ_02");
            if (!approached && TryTarget(Target.Patient, out var patientPoint) && viewer != null && Flat(viewer.transform.position - patientPoint) < ArrivalRadius)
                approached = true;
            var help = Help;
            var helpStage = help == null ? ClinicalHelpStage.Idle : help.Status;
            var phone = review.GetComponent<PhoneCallController>();
            var phoneStage = phone == null ? (helpStage == ClinicalHelpStage.Idle ? PhoneCallStage.Idle : PhoneCallStage.Talking) : phone.Stage;

            var steps = new List<(Step step, bool done)>
            {
                (new Step { Id = "approach", Key = "d-approach", Title = "Acércate a Daniel", Target = Target.Patient,
                    Detail = "Sigue las flechas del suelo. " + ClinicalScenarioLocation.SceneSafety(review.Selected.medical.environment) },
                    approached || interviews.Count > 0 || physical.Count > 0),
                (new Step { Id = "greet", Key = "d-greet", Title = "Preséntate y habla con él", Target = Target.Patient,
                    Detail = "Dile quién eres y que vas a ayudarle. Mírale y pulsa E (o mantén M y dilo en voz alta: «Hola, vengo a ayudarte»).",
                    Controls = new[] { "Intent GREETING", "Previous dialogue", "Open dialogue" } },
                    Asked(DialogueIntent.GREETING)),
                (new Step { Id = "responsive", Key = "d-responsive", Title = "Comprueba si responde", Target = Target.Patient,
                    Zone = "shoulders", Gesture = GuideGesture.Shake,
                    Detail = "Una persona que contesta con coherencia está consciente. Haz clic en sus hombros (o pulsa G): apoyas una mano en su hombro y le hablas.",
                    Controls = new[] { "Action AssessResponsiveness", "Open actions" } },
                    Observed("PatientResponsive")),
                (new Step { Id = "breathing", Key = "d-breathing", Title = "Observa cómo respira", Target = Target.PatientChest,
                    Zone = "chest", Gesture = GuideGesture.Hold,
                    Detail = "Mira el pecho y el abdomen, sin tocarle: ritmo regular, sin esfuerzo. Mantén clic sobre su pecho (o pulsa B).",
                    Controls = new[] { "Action ObserveBreathing", "Open actions" } },
                    Observed("BreathingNormal")),
                (new Step { Id = "history", Key = "d-history", Title = "Pregunta qué le pasa y cuándo empezó", Target = Target.Patient,
                    Detail = "Pregunta qué estaba haciendo cuando empezó el malestar. Pulsa E y pregunta «¿Qué te pasa?» y «¿Cuándo empezó?» (o dilo con M).",
                    Controls = new[] { Asked(DialogueIntent.MAIN_SYMPTOM) ? "Intent ONSET" : "Intent MAIN_SYMPTOM", "Previous dialogue", "Open dialogue" } },
                    Asked(DialogueIntent.MAIN_SYMPTOM) && Asked(DialogueIntent.ONSET)),
                (new Step { Id = "red-flags", Key = "d-redflags", Title = "Busca señales de alarma", Target = Target.Patient,
                    Detail = "Pregunta si ha perdido el conocimiento, si le duele el pecho y si le falta el aire. Cualquier «sí» obliga a pedir ayuda ya.",
                    Controls = new[] { RedFlagControl(Asked), "Next dialogue", "Open dialogue" } },
                    Asked(DialogueIntent.LOSS_OF_CONSCIOUSNESS) && Asked(DialogueIntent.CHEST_PAIN) && Asked(DialogueIntent.BREATHING_DIFFICULTY)),
                (new Step { Id = "call", Key = "d-call", Title = "Llama al 112 desde tu móvil", Target = Target.Patient,
                    Detail = "No hace falta medir nada antes de pedir ayuda, y llamar desde tu móvil te permite quedarte con él. Pulsa T y marca 1-1-2.",
                    Controls = phone?.GuideControls() ?? new[] { "Open help conversation" } },
                    phoneStage != PhoneCallStage.Idle),
                (new Step { Id = "call-talk", Key = "d-calltalk", Title = "Responde a la operadora del 112", Target = Target.Patient,
                    Detail = CallDetail(phone), KeepDetail = true,
                    Controls = phone?.GuideControls() ?? new[] { "Open help conversation" } },
                    helpStage == ClinicalHelpStage.Confirmed || helpStage == ClinicalHelpStage.HandoverCompleted),
                (new Step { Id = "consent", Key = "d-consent", Title = "Pide permiso para ayudarle", Target = Target.Patient,
                    Detail = "Explícale que vas a ayudarle a tumbarse para que no se caiga. Pulsa E y pregunta «¿Puedo ayudarte?».",
                    Controls = new[] { "Intent CONSENT_HELP", "Next dialogue", "Open dialogue" } },
                    Asked(DialogueIntent.CONSENT_HELP) || lying),
                (new Step { Id = "lie-down", Key = "d-liedown", Title = "Ayúdale a tumbarse en el suelo", Target = Target.TransitionArea,
                    Detail = "Colócate a su lado (sigue la flecha) y mantén pulsada la tecla F hasta el 100 %. Bájale despacio, sin tirar de los brazos; si sueltas F, el movimiento se detiene.",
                    Controls = new[] { "Action AssistPatient", "Open actions" } },
                    lying),
                (new Step { Id = "reassess", Key = "d-reassess", Title = "Vuelve a valorarle", Target = Target.Patient,
                    Zone = Asked(DialogueIntent.CURRENT_STATUS) ? "shoulders" : null, Gesture = Asked(DialogueIntent.CURRENT_STATUS) ? GuideGesture.Shake : GuideGesture.None,
                    Detail = "Pregunta «¿Cómo te encuentras ahora?» (E) y reevalúa con clic en sus hombros (o H). Compara con cómo estaba al principio.",
                    Controls = new[] { Asked(DialogueIntent.CURRENT_STATUS) ? "Action ReassessPatient" : "Intent CURRENT_STATUS",
                        Asked(DialogueIntent.CURRENT_STATUS) ? "Open actions" : "Next dialogue", "Open dialogue" } },
                    Achieved("OBJ_04")),
                (new Step { Id = "handover", Key = phoneStage == PhoneCallStage.EnRoute ? "d-wait" : "d-handover",
                    Title = phoneStage == PhoneCallStage.EnRoute ? "Espera a la ambulancia junto a Daniel" : "Entrega el relevo al equipo de emergencias",
                    Target = Target.Patient, KeepDetail = phoneStage == PhoneCallStage.EnRoute,
                    Detail = phoneStage == PhoneCallStage.EnRoute ? "Llega en " + Mathf.CeilToInt((float)phone.SecondsToArrival) + " s. No le dejes solo y vigila si empeora." :
                        "Resume cuándo empezó, cómo ha evolucionado y lo que has hecho. Solo datos que hayas comprobado.",
                    Controls = phone?.GuideControls() ?? new[] { "Communicate handover", "Open help conversation" } },
                    helpStage == ClinicalHelpStage.HandoverCompleted),
            };
            StepCount = steps.Count;
            // Safety interrupts the sequence: a rise attempt must be stopped before anything else.
            if (Body.CanPreventRise)
            {
                StepNumber = steps.FindIndex(x => !x.done) + 1;
                return Localize(new Step { Id = "prevent-rise", Key = "d-prevent", Title = "¡Daniel intenta levantarse!", Target = Target.Patient,
                    Detail = "Levantarse puede hacer que vuelva el mareo y se caiga. Pídele que espere y mantenga el apoyo.",
                    Controls = new[] { "Prevent rise attempt" } });
            }
            for (int i = 0; i < steps.Count; i++)
            {
                if (steps[i].done) continue;
                StepNumber = i + 1;
                return Localize(steps[i].step);
            }
            StepNumber = steps.Count;
            return Localize(new Step { Id = "finish", Key = "d-finish", Title = "Práctica completada", Target = Target.None,
                Detail = "Has recorrido todos los pasos. Finaliza para revisar tus decisiones y tiempos.",
                Controls = new[] { "Review completed practice", "Finish training" } });
        }

        /// <summary>En el visor el texto sale de GuideSteps.json (sin teclas ni clic); en PC se conserva el de siempre.</summary>
        Step Localize(Step step)
        {
            if (vr) step.Controls = VrControls(step.Controls);
            if (!vr || string.IsNullOrEmpty(step.Key) || !GuideTexts.Has(step.Key)) return step;
            string name = PatientName;
            step.Title = GuideTexts.Title(step.Key, name);
            if (!step.KeepDetail) step.Detail = GuideTexts.Vr(step.Key, name);
            return step;
        }

        /// <summary>En el visor no hay pestañas ni paginas: los botones de la guia son burbujas junto al paciente o la muñeca.</summary>
        static string[] VrControls(string[] names)
        {
            if (names == null) return null;
            var list = new List<string>();
            foreach (var name in names)
            {
                string n = name;
                if (n == "Open actions" || n == "Open dialogue" || n == "Previous dialogue" || n == "Next dialogue" || n == "Open help conversation" ||
                    n == "Next actions" || n == "Previous actions" || n == "Review completed practice") continue;
                if (n.StartsWith("Phone key") || n == "Phone erase" || n == "Phone call") n = "Phone call 112";
                if (!list.Contains(n)) list.Add(n);
            }
            return list.ToArray();
        }

        static string CallDetail(PhoneCallController phone)
        {
            if (phone == null || phone.Current == null) return "Espera a que contesten y responde con lo que has comprobado.";
            if (phone.Current.Prerequisite?.Invoke() != null) return "Aún no lo has comprobado. Hazlo ahora sin colgar y después responde.";
            return "Contesta solo con información que hayas comprobado. La respuesta recomendada está iluminada.";
        }

        static string RedFlagControl(System.Func<DialogueIntent, bool> asked)
        {
            if (!asked(DialogueIntent.LOSS_OF_CONSCIOUSNESS)) return "Intent LOSS_OF_CONSCIOUSNESS";
            if (!asked(DialogueIntent.CHEST_PAIN)) return "Intent CHEST_PAIN";
            return "Intent BREATHING_DIFFICULTY";
        }

        bool TryTarget(Step step, out Vector3 point)
        {
            point = default;
            switch (step.Target)
            {
                case Target.Zone: return TryAnchor(step, out point, out _);
                case Target.Object:
                    if (!step.Point.HasValue) return false;
                    point = step.Point.Value; return true;
                default: return TryTarget(step.Target, out point);
            }
        }

        bool TryTarget(Target target, out Vector3 point)
        {
            point = default;
            var body = Body;
            if (body == null || !body.IsActive) return false;
            switch (target)
            {
                case Target.Patient: point = body.HeadPosition; return true;
                case Target.PatientChest: point = Vector3.Lerp(body.PelvisPosition, body.HeadPosition, .6f); return true;
                case Target.TransitionArea: point = body.TransitionAreaCenter; return true;
                case Target.Phone:
                    if (body.PhoneAnchor == null) return false;
                    point = body.PhoneAnchor.position; return true;
                default: return false;
            }
        }

        /// <summary>Where the step must be done: the lit body zone or the object point. False when it is not available now.</summary>
        public bool TryAnchor(Step step, out Vector3 point, out float radius)
        {
            point = default; radius = step == null ? .1f : step.Radius;
            if (step == null || !vr || step.WalkOnly) return false;
            if (!string.IsNullOrEmpty(step.Zone) && Hands != null && Hands.TryGetZonePoint(step.Zone, out point, out radius)) return true;
            if (step.Point.HasValue) { point = step.Point.Value; radius = step.Radius; return true; }
            return false;
        }

        void Present(bool walk, Vector3 target, bool anchored, Vector3 anchor, float anchorRadius)
        {
            float t = Time.unscaledTime;
            var eye = viewer == null ? Vector3.zero : viewer.transform.position;
            var color = Color.Lerp(new Color(.28f, .85f, .73f), new Color(.55f, 1, .9f), .5f + Mathf.Sin(t * 4) * .5f);
            glow.SetColor("_BaseColor", color);
            if (glow.HasProperty("_EmissionColor")) glow.SetColor("_EmissionColor", color * 1.4f);

            // Beside the target the arrow would cover it; the floor ring and the pulsing ring mark the spot.
            bool near = walk && viewer != null && Flat(eye - target) < ArrivalRadius;
            arrow.gameObject.SetActive(walk && !near);
            // El aro del suelo no se dibuja si el alumno ya esta casi encima: llenaria la parte baja de la vista.
            ring.gameObject.SetActive(walk && !(viewer != null && Flat(eye - target) < .8f));
            if (walk)
            {
                var floorTarget = new Vector3(target.x, .012f, target.z);
                // Discreta: una flecha pequeña sobre el objetivo (antes era casi tan grande como el paciente).
                arrow.localScale = Vector3.one * .38f;
                arrow.position = target + Vector3.up * (.2f + Mathf.Sin(t * 3.2f) * .025f);
                arrow.rotation = Quaternion.Euler(0, t * 90, 0);
                ring.position = floorTarget;
                float breath = 1 + Mathf.Sin(t * 4) * .08f;
                ring.localScale = new Vector3(breath, 1, breath);

                var from = viewer == null ? floorTarget : new Vector3(eye.x, .012f, eye.z);
                var delta = floorTarget - from;
                float distance = delta.magnitude;
                bool far = distance > ArrivalRadius;
                var direction = distance > .001f ? delta / distance : Vector3.forward;
                float offset = t * .9f % ChevronSpacing;
                for (int i = 0; i < chevrons.Count; i++)
                {
                    float along = .6f + offset + i * ChevronSpacing;
                    bool visible = far && along < distance - .55f;
                    chevrons[i].gameObject.SetActive(visible);
                    if (!visible) continue;
                    chevrons[i].position = from + direction * along;
                    chevrons[i].rotation = Quaternion.LookRotation(direction, Vector3.up);
                }
            }
            else foreach (var chevron in chevrons) chevron.gameObject.SetActive(false);

            // Pulsing ring around the zone or object that this step uses (facing the learner).
            // Resalte acotado: no se dibuja a menos de 0,45 m del ojo y su tamaño aparente no pasa de unos 9 grados.
            bool pulseVisible = anchored && Vector3.Distance(eye, anchor) > .45f;
            pulse.gameObject.SetActive(pulseVisible);
            if (pulseVisible)
            {
                var toEye = eye - anchor;
                pulse.position = anchor;
                pulse.rotation = toEye.sqrMagnitude < 1e-6f ? Quaternion.identity : Quaternion.FromToRotation(Vector3.up, toEye.normalized);
                float size = Mathf.Max(.07f, anchorRadius) * (1.25f + Mathf.Sin(t * 5f) * .16f);
                size = Mathf.Min(size, Mathf.Max(.06f, toEye.magnitude * .16f));
                pulse.localScale = new Vector3(size, 1, size);
            }

            // Arrow in front of the eyes when what the step needs is outside the view.
            var focus = anchored ? anchor : target;
            bool outside = viewer != null && Vector3.Angle(viewer.transform.forward, focus - eye) > 38f;
            offscreen.gameObject.SetActive(outside);
            if (outside)
            {
                var head = viewer.transform;
                var toFocus = (focus - eye).normalized;
                var inPlane = Vector3.ProjectOnPlane(toFocus, head.forward);
                inPlane = inPlane.sqrMagnitude < 1e-4f ? head.right : inPlane.normalized;
                // Un chevron pequeño en el borde de la vista, hacia donde esta el objetivo.
                offscreen.position = eye + head.forward * .8f + inPlane * (.52f - Mathf.Sin(t * 5) * .015f);
                offscreen.rotation = Quaternion.LookRotation(inPlane, -head.forward);
                offscreen.localScale = Vector3.one * .45f;
            }
        }

        void BuildVisuals()
        {
            root = new GameObject("Guided practice markers").transform;
            root.SetParent(transform, false);
            // A saved unlit material survives player shader stripping; the runtime copy is animated.
            var saved = Resources.Load<Material>("Visual/Materials/GuideGlow");
            var shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Universal Render Pipeline/Lit");
            glow = saved != null ? new Material(saved) : new Material(shader);
            glow.name = "Guided practice glow";
            arrowMesh = ArrowMesh();
            chevronMesh = ChevronMesh();
            ringMesh = RingMesh(.42f, .5f, 48);
            pulseMesh = RingMesh(.88f, 1f, 48);
            arrow = Part("Target arrow", arrowMesh, root);
            ring = Part("Target ring", ringMesh, root);
            pulse = Part("Target pulse", pulseMesh, root);
            offscreen = Part("Off-screen chevron", chevronMesh, root);
            for (int i = 0; i < Chevrons; i++) chevrons.Add(Part("Path chevron", chevronMesh, root));
            root.gameObject.SetActive(false);
        }

        Transform Part(string name, Mesh mesh, Transform parent)
        {
            var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(parent, false);
            go.GetComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = glow;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return go.transform;
        }

        // A downward-pointing 3D arrow (square shaft + pyramid head), tip at the local origin.
        static Mesh ArrowMesh()
        {
            var v = new List<Vector3>(); var tris = new List<int>();
            void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d) { int s = v.Count; v.AddRange(new[] { a, b, c, d }); tris.AddRange(new[] { s, s + 1, s + 2, s, s + 2, s + 3 }); }
            void Tri(Vector3 a, Vector3 b, Vector3 c) { int s = v.Count; v.AddRange(new[] { a, b, c }); tris.AddRange(new[] { s, s + 1, s + 2 }); }
            float h = .09f, head = .16f, shaft = .035f, top = .42f;
            var corners = new[] { new Vector3(-1, 0, -1), new Vector3(1, 0, -1), new Vector3(1, 0, 1), new Vector3(-1, 0, 1) };
            for (int i = 0; i < 4; i++)
            {
                var a = corners[i]; var b = corners[(i + 1) % 4];
                Tri(Vector3.zero, a * h + Vector3.up * head, b * h + Vector3.up * head);
                Quad(a * shaft + Vector3.up * head, a * shaft + Vector3.up * top, b * shaft + Vector3.up * top, b * shaft + Vector3.up * head);
            }
            Quad(corners[3] * h + Vector3.up * head, corners[2] * h + Vector3.up * head, corners[1] * h + Vector3.up * head, corners[0] * h + Vector3.up * head);
            Quad(corners[0] * shaft + Vector3.up * top, corners[1] * shaft + Vector3.up * top, corners[2] * shaft + Vector3.up * top, corners[3] * shaft + Vector3.up * top);
            return Build("Guide arrow", v, tris);
        }

        // Flat chevron on the floor pointing along +Z.
        static Mesh ChevronMesh()
        {
            var v = new List<Vector3>
            {
                new Vector3(-.16f, 0, -.07f), new Vector3(0, 0, .09f), new Vector3(.16f, 0, -.07f),
                new Vector3(.16f, 0, -.15f), new Vector3(0, 0, .01f), new Vector3(-.16f, 0, -.15f)
            };
            var tris = new List<int> { 0, 1, 4, 0, 4, 5, 1, 2, 3, 1, 3, 4 };
            return Build("Guide chevron", v, tris);
        }

        static Mesh RingMesh(float inner, float outer, int segments)
        {
            var v = new List<Vector3>(); var tris = new List<int>();
            for (int i = 0; i <= segments; i++)
            {
                float a = i * Mathf.PI * 2 / segments;
                var d = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                v.Add(d * inner); v.Add(d * outer);
                if (i == segments) break;
                int s = i * 2;
                tris.AddRange(new[] { s, s + 1, s + 3, s, s + 3, s + 2 });
            }
            return Build("Guide ring", v, tris);
        }

        static Mesh Build(string name, List<Vector3> vertices, List<int> triangles)
        {
            // Double-sided so the markers read from any viewpoint without a custom shader.
            int count = triangles.Count;
            for (int i = 0; i < count; i += 3) triangles.AddRange(new[] { triangles[i], triangles[i + 2], triangles[i + 1] });
            var mesh = new Mesh { name = name };
            mesh.SetVertices(vertices); mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals(); mesh.RecalculateBounds();
            return mesh;
        }

        static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;

        void OnDestroy()
        {
            if (glow != null) Destroy(glow);
            if (arrowMesh != null) Destroy(arrowMesh);
            if (chevronMesh != null) Destroy(chevronMesh);
            if (ringMesh != null) Destroy(ringMesh);
            if (pulseMesh != null) Destroy(pulseMesh);
        }
    }
}
