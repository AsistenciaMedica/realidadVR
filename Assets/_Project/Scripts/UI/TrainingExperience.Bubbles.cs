using System;
using System.Collections.Generic;
using System.Linq;
using EmergencyVR.Desktop;
using EmergencyVR.Dialogue;
using EmergencyVR.Medical;
using EmergencyVR.Medical.Interaction;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit.UI;

namespace EmergencyVR.UI
{
    /// <summary>
    /// Conversacion contextual del visor: 2-3 frases cortas («burbujas») junto a la cabeza del paciente, a su lado y sin
    /// taparle la cara. Primero las que pide el paso actual de la guia y luego las siguientes logicas; las ya hechas no
    /// vuelven. Se eligen con el rayo y el gatillo. Cada burbuja envia exactamente lo que enviaba el boton del panel
    /// antiguo (Dialogue.Ask, Review.Submit, la llamada de PhoneCallController o la accion de la zona del testigo):
    /// no hay un camino paralelo al motor. El movil se saca con un gesto (mano al bolsillo y grip) y la llamada se
    /// maneja con burbujas igual que la conversacion.
    /// </summary>
    public sealed partial class TrainingExperience
    {
        sealed class Chip
        {
            public string Name, Label; public Action Act; public bool Hold, Primary;
        }

        static readonly DialogueIntent[] IntentOrder =
        {
            DialogueIntent.GREETING, DialogueIntent.MAIN_SYMPTOM, DialogueIntent.ONSET, DialogueIntent.SYMPTOM_DESCRIPTION,
            DialogueIntent.LOSS_OF_CONSCIOUSNESS, DialogueIntent.CHEST_PAIN, DialogueIntent.BREATHING_DIFFICULTY,
            DialogueIntent.CONSENT_HELP, DialogueIntent.CURRENT_STATUS, DialogueIntent.PALPITATIONS, DialogueIntent.CARDIAC_HISTORY,
            DialogueIntent.MEDICATION, DialogueIntent.FOOD_DRINK
        };
        const float BubbleWidth = 580, BubbleScale = .001f, BubbleRange = 2.8f;
        /// <summary>Franja de dialogo fija en la vista: 1,1 m del ojo, justo debajo de la barra de la guia (que ocupa 12-22 grados).</summary>
        const float StripDistance = 1.1f, StripTopDrop = 24f, StripMaxTop = 80f, SubtitleSlot = 111f, StripGap = 8f;

        Canvas bubbleCanvas;
        RectTransform bubbleRoot;
        readonly List<string> bubbleNames = new List<string>();
        string bubbleSignature = "";
        float bubbleBlockedUntil;
        Vector3 bubblePosition;
        bool bubblePlaced, phoneRaised;
        // Marco de la franja: giro e inclinacion de la cabeza con amortiguado largo (misma suavidad que la barra de la guia).
        float stripYaw, stripPitch, stripYawVelocity, stripPitchVelocity, stripUpdatedAt = -10;
        int stripFrame = -1;
        Vector3 stripTop; Quaternion stripRotation = Quaternion.identity;
        float phoneGripSince = -1;
        XRNode phoneHand = XRNode.RightHand;
        GameObject phoneProp;
        XROrigin bubbleOrigin;

        /// <summary>Names of the chips shown now (same names the old panel buttons had, for the guide and the autopilot).</summary>
        public IReadOnlyList<string> BubbleNames => bubbleNames;
        public Vector3 BubblePosition => bubblePosition;
        public bool PhoneRaised => phoneRaised;
        public Vector3 PhonePropPosition => phoneProp != null && phoneProp.activeSelf ? phoneProp.transform.position : Vector3.zero;
        public bool BubblesAnchored => bubblePlaced && bubbleSignature.Length > 0;
        /// <summary>Borde superior de la franja de dialogo fija (subtitulo arriba, burbujas debajo).</summary>
        public Vector3 StripTop { get { UpdateStripFrame(); return stripTop; } }
        public Quaternion StripRotation { get { UpdateStripFrame(); return stripRotation; } }

        /// <summary>La franja sigue a la cabeza con un amortiguado perezoso: se percibe fija, sin saltos ni temblor.</summary>
        void UpdateStripFrame()
        {
            if (viewer == null || stripFrame == Time.frameCount) return;
            stripFrame = Time.frameCount;
            var forward = viewer.transform.forward; var eye = viewer.transform.position;
            float headYaw = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
            float headPitch = Mathf.Clamp(-Mathf.Asin(Mathf.Clamp(forward.y, -1, 1)) * Mathf.Rad2Deg, -20f, 60f);
            if (Time.unscaledTime - stripUpdatedAt > .5f) { stripYaw = headYaw; stripPitch = headPitch; stripYawVelocity = stripPitchVelocity = 0; }
            stripUpdatedAt = Time.unscaledTime;
            float dt = Time.unscaledDeltaTime;
            stripYaw = Mathf.SmoothDampAngle(stripYaw, headYaw, ref stripYawVelocity, .55f, 120f, dt);
            stripPitch = Mathf.SmoothDampAngle(stripPitch, headPitch, ref stripPitchVelocity, .7f, 80f, dt);
            var direction = Quaternion.Euler(Mathf.Min(stripPitch + StripTopDrop, StripMaxTop), stripYaw, 0) * Vector3.forward;
            stripTop = eye + direction * StripDistance;
            stripRotation = Quaternion.LookRotation(direction, Vector3.up);
        }

        bool PatientAnchor(out Vector3 head, out Vector3 chest)
        {
            head = chest = default;
            var body = CaseBody;
            if (body != null && body.IsActive) { head = body.HeadPosition; chest = Vector3.Lerp(body.PelvisPosition, body.HeadPosition, .6f); return true; }
            var visuals = Review.Procedures == null ? null : Review.Procedures.Visuals;
            if (visuals == null || visuals.ChestAnchor == null) return false;
            chest = visuals.ChestRestPosition;
            head = visuals.ChinAnchor != null ? visuals.ChinAnchor.position + Vector3.up * .08f : chest + Vector3.up * .3f;
            return true;
        }

        static TrainingExperience fixedTextOwner;

        void UpdateBubbles()
        {
            bool active = !IsDesktop && Page == ExperiencePage.Training && viewer != null && Review.Manager.IsRunning && Review.Manager.AcceptsInput;
            // Lo que el paciente responde al tocarle se lee fijo encima de la franja, no flotando sobre su cabeza.
            if (fixedTextOwner != this)
            {
                fixedTextOwner = this;
                HandsOnInteraction.FixedTextAnchor = () => this == null || IsDesktop || viewer == null ? (Vector3?)null : StripTop + StripRotation * Vector3.up * .06f;
            }
            if (!active) { ClearBubbles(); SetPhoneProp(false); return; }
            UpdatePhoneGesture();

            // Zone speech bubbles (witness / paramedics) when the learner looks at them; otherwise the patient's cluster.
            var chips = new List<Chip>(); Vector3 anchor = default; bool anchored = false; Vector3 head = default, chest = default;
            bool patient = PatientAnchor(out head, out chest);
            var hands = Review.Procedures?.HandsOn;
            var eye = viewer.transform.position;
            foreach (var zoneId in new[] { "witness", "paramedic" })
            {
                if (hands == null || !hands.ZoneActionable(zoneId) || !hands.TryGetZonePoint(zoneId, out var point, out _)) continue;
                var toPoint = point - eye;
                if (toPoint.magnitude > 9f || Vector3.Angle(viewer.transform.forward, toPoint) > 24f) continue;
                string id = zoneId, label = hands.ZoneLabel(zoneId);
                if (string.IsNullOrEmpty(label)) continue;
                chips.Add(new Chip { Name = "Zone " + zoneId, Label = ZoneBubbleText(zoneId, label), Primary = true, Act = () => hands.TryPerformZone(id) });
                anchor = point + Vector3.up * .35f; anchored = true; break;
            }
            if (!anchored && patient)
            {
                var toChest = chest - eye;
                bool near = Vector3.ProjectOnPlane(toChest, Vector3.up).magnitude < BubbleRange || (toChest.magnitude < 6f && Vector3.Angle(viewer.transform.forward, toChest) < 25f);
                if (near && Time.unscaledTime >= bubbleBlockedUntil)
                {
                    chips = PatientChips();
                    anchor = head; anchored = true;
                }
            }
            if (!anchored || chips.Count == 0) { ClearBubbles(); return; }

            // Franja fija en la vista (antes junto a la cabeza del paciente: de cerca quedaba a pocos centimetros del ojo).
            UpdateStripFrame();
            bubblePlaced = true;

            string signature = string.Join("|", chips.Select(c => c.Name + ":" + c.Label));
            if (signature != bubbleSignature) BuildBubbles(chips, signature);
            if (bubbleRoot != null)
            {
                bubbleRoot.rotation = stripRotation;
                bubbleRoot.position = stripTop - stripRotation * Vector3.up * ((SubtitleSlot + StripGap) * BubbleScale);
                bubblePosition = bubbleRoot.position;
            }
        }

        static string ZoneBubbleText(string zone, string label) =>
            zone == "witness" ? "¡Trae el DEA!" : zone == "paramedic" ? "Comunicar el relevo" : label;

        void ClearBubbles()
        {
            if (bubbleSignature.Length == 0 && bubbleRoot == null) return;
            bubbleSignature = ""; bubbleNames.Clear(); bubblePlaced = false;
            if (bubbleRoot != null) foreach (Transform child in bubbleRoot) Destroy(child.gameObject);
            if (bubbleCanvas != null) bubbleCanvas.gameObject.SetActive(false);
        }

        void BuildBubbles(List<Chip> chips, string signature)
        {
            if (bubbleCanvas == null)
            {
                var go = new GameObject("VITAL VR conversation bubbles", typeof(RectTransform), typeof(Canvas)); go.layer = 5; go.transform.SetParent(transform, false);
                bubbleCanvas = go.GetComponent<Canvas>(); bubbleCanvas.renderMode = RenderMode.WorldSpace; bubbleCanvas.worldCamera = viewer; bubbleCanvas.sortingOrder = 60;
                go.AddComponent<TrackedDeviceGraphicRaycaster>();
                bubbleRoot = (RectTransform)go.transform; bubbleRoot.localScale = Vector3.one * BubbleScale;
                bubbleRoot.pivot = new Vector2(.5f, 1f);
            }
            foreach (Transform child in bubbleRoot) Destroy(child.gameObject);
            bubbleNames.Clear(); bubbleSignature = signature;
            float y = 0;
            foreach (var chip in chips)
            {
                int lines = Mathf.Clamp(Mathf.CeilToInt(chip.Label.Length / 34f) + chip.Label.Count(c => c == '\n'), 1, 3);
                float height = 26 + lines * 33;
                var button = Button(bubbleRoot, chip.Name, chip.Label, 0, y, BubbleWidth, height, chip.Act ?? (() => { }), chip.Primary);
                var chipLabel = button.GetComponentInChildren<Text>(); chipLabel.fontSize = 26; chipLabel.resizeTextForBestFit = true; chipLabel.resizeTextMinSize = 20; chipLabel.resizeTextMaxSize = 26;
                var action = chip.Act;
                if (chip.Hold) button.gameObject.AddComponent<ClinicalAssistanceHold>().Configure(() => CaseBody);
                else button.onClick.AddListener(() => { bubbleBlockedUntil = Time.unscaledTime + 1.1f; });
                bubbleNames.Add(chip.Name);
                y += height + 10;
            }
            bubbleRoot.sizeDelta = new Vector2(BubbleWidth, y - 10);
            UiOverlay.Apply(bubbleCanvas.gameObject);
            bubbleCanvas.gameObject.SetActive(true);
            nextRefresh = 0;
        }

        List<Chip> PatientChips()
        {
            var chips = new List<Chip>();
            var session = Review.Manager.MedicalSession;
            var step = guide == null || !Review.Procedures.TrainingMode ? null : guide.Current;
            bool Add(Chip chip) { if (chips.Count >= 3 || chips.Any(c => c.Name == chip.Name)) return false; chips.Add(chip); return true; }

            if (UsesObservedData)
            {
                var interviews = session.Observations.Interviews;
                bool Asked(DialogueIntent intent) => interviews.Any(x => x.intent == intent);
                var phone = Phone;
                // Phone: the call is handled with bubbles once the phone is out (or while a call is going on).
                // Solo mientras el paso de la guia es de llamada (o no hay guia): al terminar la llamada la ambulancia va de camino y la
                // conversacion con el paciente tiene que poder seguir (antes las burbujas del movil la bloqueaban hasta el final de la llamada).
                if (phone != null && phone.InCall && phone.Current == null) return chips; // sonando: se espera a la operadora
                bool phoneStep = step == null || step.Controls == null || step.Controls.Any(n => n.StartsWith("Call option") || n.StartsWith("Phone") || n == "Communicate handover");
                if (phone != null && phoneStep && (phoneRaised || phone.Stage != PhoneCallStage.Idle) && phone.Stage != PhoneCallStage.Done)
                {
                    var phoneChips = PhoneChips(phone);
                    if (phoneChips.Count > 0) return phoneChips;
                }
                var body = CaseBody;
                if (body != null && body.CanPreventRise)
                { Add(new Chip { Name = "Prevent rise attempt", Label = "Espera, quédate sentado con apoyo", Primary = true, Act = () => body.PreventRiseAttempt() }); return chips; }
                if (step != null && step.Id == "lie-down" && body != null)
                {
                    Add(new Chip { Name = "Action AssistPatient", Label = "Ayudarle a tumbarse\n(mantén el gatillo)", Primary = true, Hold = true });
                    return chips;
                }
                if (step != null && step.Controls != null)
                    foreach (var name in step.Controls)
                    {
                        if (name.StartsWith("Intent ") && Enum.TryParse<DialogueIntent>(name.Substring(7), out var wanted) && !Asked(wanted))
                            Add(new Chip { Name = name, Label = IntentLabel(wanted), Primary = chips.Count == 0, Act = () => Review.Manager.Dialogue.Ask(wanted) });
                        else if (name == "Action ReassessPatient" || name == "Action AssessResponsiveness" || name == "Action ObserveBreathing") { /* gestos sobre el cuerpo */ }
                    }
                if (step != null && step.Id == "finish") return chips;
                // Next logical questions: the ones not asked yet, in the order a first-aider would ask them.
                bool basics = Asked(DialogueIntent.GREETING) && Asked(DialogueIntent.MAIN_SYMPTOM) && Asked(DialogueIntent.ONSET);
                bool flags = Asked(DialogueIntent.LOSS_OF_CONSCIOUSNESS) && Asked(DialogueIntent.CHEST_PAIN) && Asked(DialogueIntent.BREATHING_DIFFICULTY);
                foreach (var intent in IntentOrder)
                {
                    if (chips.Count >= 3) break;
                    if (Asked(intent)) continue;
                    if (intent == DialogueIntent.CONSENT_HELP && !flags) continue;
                    if (intent == DialogueIntent.CURRENT_STATUS && !Asked(DialogueIntent.CONSENT_HELP)) continue;
                    if ((intent == DialogueIntent.PALPITATIONS || intent == DialogueIntent.CARDIAC_HISTORY || intent == DialogueIntent.MEDICATION || intent == DialogueIntent.FOOD_DRINK) && !(basics && flags)) continue;
                    var captured = intent;
                    Add(new Chip { Name = "Intent " + intent, Label = IntentLabel(intent), Primary = chips.Count == 0, Act = () => Review.Manager.Dialogue.Ask(captured) });
                }
                return chips;
            }

            // Classic engine (arrest / choking): decisions that have no gesture on the body (scene, monitoring, handover...).
            var rig = Review.Procedures;
            bool Physical(string id) => rig.IsPhysicalAction(id);
            if (step != null && step.Controls != null)
                foreach (var name in step.Controls)
                {
                    if (!name.StartsWith("Action ")) continue;
                    string id = name.Substring(7);
                    if (Physical(id)) continue;
                    Add(new Chip { Name = name, Label = Review.ActionButtonLabel(id), Primary = true, Act = () => Review.Submit(id) });
                }
            if (chips.Count == 0 && step == null)
            {
                var definition = Review.Manager.MedicalDefinition;
                foreach (var rule in definition.actions)
                {
                    if (chips.Count >= 2) break;
                    if (rule.kind == "dangerous" || session.Completed.Contains(rule.id) || Physical(rule.id)) continue;
                    if (!rule.prerequisites.All(session.Completed.Contains) || session.Elapsed < session.EarliestTime(rule.id)) continue;
                    string id = rule.id;
                    Add(new Chip { Name = "Action " + id, Label = Review.ActionButtonLabel(id), Act = () => Review.Submit(id) });
                }
            }
            return chips;
        }

        List<Chip> PhoneChips(PhoneCallController phone)
        {
            var chips = new List<Chip>();
            if (phone.Stage == PhoneCallStage.Idle)
            {
                chips.Add(new Chip { Name = "Phone call 112", Label = "Llamar al 112", Primary = true, Act = () =>
                {
                    phone.Erase(); foreach (char digit in PhoneCallController.EmergencyNumber) phone.Press(digit);
                    phone.Dial();
                } });
                return chips;
            }
            if (phone.Current != null)
            {
                var recommended = new List<int>(); var others = new List<int>();
                for (int i = 0; i < phone.Current.Options.Count; i++)
                    (phone.Current.Options[i].Recommended == null || phone.Current.Options[i].Recommended() ? recommended : others).Add(i);
                foreach (int i in recommended.Concat(others))
                {
                    if (chips.Count >= 3) break;
                    int index = i;
                    string text = phone.Current.Options[i].Text;
                    if (text.Length > 72) text = text.Substring(0, 69).TrimEnd() + "…";
                    chips.Add(new Chip { Name = "Call option " + i, Label = text, Primary = chips.Count == 0, Act = () => phone.Choose(index) });
                }
            }
            return chips;
        }

        // ------------------------------------------------------------------------------------------------ movil

        /// <summary>Mano al bolsillo (a la altura de la cadera) y grip durante medio segundo: se saca el movil.</summary>
        void UpdatePhoneGesture()
        {
            var phone = Phone;
            if (!UsesObservedData || phone == null) { SetPhoneProp(false); phoneRaised = false; return; }
            if (phone.Stage == PhoneCallStage.Done) phoneRaised = false;
            if (bubbleOrigin == null) bubbleOrigin = FindFirstObjectByType<XROrigin>();
            var yaw = Quaternion.Euler(0, viewer.transform.eulerAngles.y, 0);
            bool detected = false;
            foreach (var node in new[] { XRNode.RightHand, XRNode.LeftHand })
            {
                if (!GuideInput.TryHand(bubbleOrigin, node, out var hand)) continue;
                GuideInput.TriggerGrip(node, out _, out var grip);
                float side = node == XRNode.RightHand ? 1 : -1;
                var pocket = viewer.transform.position + yaw * new Vector3(.2f * side, -.72f, .04f);
                if (grip > .5f && Vector3.Distance(hand, pocket) < .3f) { detected = true; phoneHand = node; }
            }
            if (!detected) phoneGripSince = -1;
            else if (phoneGripSince < 0) phoneGripSince = Time.unscaledTime;
            else if (Time.unscaledTime - phoneGripSince > .5f && !phoneRaised && phone.Stage == PhoneCallStage.Idle)
            { phoneRaised = true; phoneGripSince = -1; MedicalHaptics.Pulse(phoneHand, .3f, .08f, "PhoneOut"); bubbleSignature = ""; }
            SetPhoneProp(phoneRaised || phone.InCall);
            if (phoneProp != null && phoneProp.activeSelf && GuideInput.TryHand(bubbleOrigin, phoneHand, out var position))
            {
                var rotation = QuestLookSimulation.TryGetControllerPose(phoneHand, out _, out var simulated, out _) ? simulated
                    : Quaternion.LookRotation(Vector3.ProjectOnPlane(viewer.transform.forward, Vector3.up), Vector3.up);
                phoneProp.transform.SetPositionAndRotation(position + rotation * new Vector3(0, .02f, .09f), rotation);
            }
        }
        void SetPhoneProp(bool shown)
        {
            if (shown && phoneProp == null)
            {
                phoneProp = GameObject.CreatePrimitive(PrimitiveType.Cube); phoneProp.name = "VITAL VR phone in hand";
                Destroy(phoneProp.GetComponent<Collider>());
                phoneProp.transform.SetParent(transform, true); phoneProp.transform.localScale = new Vector3(.072f, .012f, .15f);
                var material = new Material(Shader.Find("Universal Render Pipeline/Lit")); material.SetColor("_BaseColor", new Color(.04f, .05f, .06f));
                phoneProp.GetComponent<Renderer>().sharedMaterial = material;
                var screen = GameObject.CreatePrimitive(PrimitiveType.Quad); Destroy(screen.GetComponent<Collider>());
                screen.transform.SetParent(phoneProp.transform, false); screen.transform.localPosition = new Vector3(0, .52f, 0); screen.transform.localRotation = Quaternion.Euler(90, 0, 0);
                screen.transform.localScale = new Vector3(.88f, .93f, 1);
                var glow = new Material(Shader.Find("Universal Render Pipeline/Unlit")); glow.SetColor("_BaseColor", new Color(.2f, .75f, .7f));
                screen.GetComponent<Renderer>().sharedMaterial = glow;
            }
            if (phoneProp != null && phoneProp.activeSelf != shown) phoneProp.SetActive(shown);
        }
    }
}
