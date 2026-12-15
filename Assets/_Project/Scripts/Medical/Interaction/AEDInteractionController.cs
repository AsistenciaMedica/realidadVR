using System;
using System.Linq;
using UnityEngine;

namespace EmergencyVR.Medical.Interaction
{
    /// <summary>
    /// The AED as a lay rescuer meets it: open, power on, pads, analysis without contact, shock, then 2 minutes of
    /// CPR counted down on its screen before it stops the rescuer and analyses again on its own. Every clinical step
    /// still goes through the scenario runtime (SubmitNext); the device only reads the runtime clock and rules.
    /// </summary>
    public sealed class AEDInteractionController : MonoBehaviour
    {
        /// <summary>Guided practice only: while the learner keeps compressing during the AED's 2-minute CPR interval,
        /// the case clock runs this many times faster. The device still counts the full 2:00 of simulated time
        /// (the protocol and the report are unchanged); the learner compresses for 30 s instead of 2 min per cycle.</summary>
        public const float TrainingCprClockScale = 4f;
        const float StopCprWarningSeconds = 2.5f;
        const string Monitoring = "VIGILE AL PACIENTE\nNO RETIRE PARCHES";
        const string NoShockCheck = "DESCARGA NO ACONSEJADA\nCOMPRUEBE RESPIRACIÓN";
        const string StopCpr = "DEJE LA RCP\nNO TOQUE AL PACIENTE";

        MedicalProcedureRig rig;
        MedicalPhysicalTool rightPad, leftPad, body;
        LineRenderer rightCable, leftCable;
        public AEDProcedureState State { get; private set; } = new AEDProcedureState();
        public Transform Device, Lid;
        public TextMesh Display;
        float analysisStarted, stopCprAt = -1, trainingClock;
        bool contactWarning;
        AEDVoiceController voice;
        /// <summary>Why the last press did nothing (missing step, CPR interval running); empty when it worked.</summary>
        public string Notice { get; private set; } = "";
        /// <summary>Simulated seconds until the AED analyses again; negative when no further analysis is scheduled.</summary>
        public double SecondsToNextAnalysis { get; private set; } = -1;
        /// <summary>True while the case clock runs faster during the CPR interval (guided practice).</summary>
        public bool ClockAccelerated { get; private set; }
        public bool RequiresNoContact => State.Phase == AEDPhase.Analysing || State.Phase == AEDPhase.ShockAdvised || stopCprAt >= 0;
        bool Running => rig != null && rig.Manager != null && rig.Manager.AcceptsInput && rig.Manager.MedicalSession != null;
        bool Touching => rig.CPR != null && rig.CPR.Touching;

        public void Initialize(MedicalProcedureRig rig)
        {
            this.rig = rig;
            voice = gameObject.AddComponent<AEDVoiceController>();
            voice.Initialize(rig);
        }
        public void RegisterDevice(MedicalPhysicalTool device) { body = device; }
        public void RegisterPad(MedicalPhysicalTool pad, bool right)
        {
            if (right) { rightPad = pad; rightCable = Cable(); }
            else { leftPad = pad; leftCable = Cable(); }
        }
        LineRenderer Cable()
        {
            var go = new GameObject("AED electrode cable");
            go.transform.SetParent(transform, false);
            var line = go.AddComponent<LineRenderer>();
            line.useWorldSpace = true; line.positionCount = 14; line.numCornerVertices = 2; line.numCapVertices = 2;
            line.startWidth = line.endWidth = .0045f; line.sharedMaterial = rig.TubeMaterial;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            return line;
        }
        public void ResetAttempt()
        {
            State = new AEDProcedureState(); analysisStarted = 0; contactWarning = false; stopCprAt = -1; trainingClock = 0;
            Notice = ""; SecondsToNextAnalysis = -1; ClockAccelerated = false;
            SetDisplay("DEA\nABRIR / ENCENDER");
            if (Lid != null) Lid.localRotation = Quaternion.identity;
        }
        public void Grabbed()
        {
            if (!Running) return;
            rig.SubmitNext("BringAED");
            rig.Hint = "DEA: llévalo junto al paciente y suéltalo en el suelo. Q para abrir y encender; en VR, gatillo con el objeto cogido.";
        }
        public void Use()
        {
            Notice = "";
            if (!Running) return;
            // Retrieval may have occurred before its configured prerequisite; carrying the actual device remains required.
            rig.SubmitNext("BringAED");
            if (State.Phase == AEDPhase.Closed)
            {
                State.Open(); rig.Audio.Pulse(.04f, 650); SetDisplay("ABIERTO\nENCENDER"); return;
            }
            if (State.Phase == AEDPhase.Open)
            {
                State.PowerOn(); rig.Audio.Pulse(.12f, 850); SetDisplay("RETIRAR RESPALDO\nCOLOCAR PARCHES"); return;
            }
            if (State.Phase == AEDPhase.Powered)
            {
                rig.Hint = "Coge cada parche, retira el respaldo con Q y colócalo en su zona."; return;
            }
            if (State.Phase == AEDPhase.PadsReady || State.Phase == AEDPhase.ContinueCPR)
            {
                if (State.Phase == AEDPhase.ContinueCPR)
                {
                    // After a shock the device owns the rhythm checks: it analyses again when its 2 minutes are over.
                    if (SecondsToNextAnalysis > 0) { Tell("Sigue con la RCP: el DEA analizará de nuevo en " + Clock(SecondsToNextAnalysis) + "."); return; }
                    if (NextAnalysis() == null) { Tell("El DEA no indica más análisis: comprueba si respira y vigila al paciente."); return; }
                    if (stopCprAt >= 0) return;
                }
                if (Touching) { RejectContact("NO TOCAR\nAL PACIENTE"); return; }
                StartAnalysis();
                return;
            }
            if (State.Phase == AEDPhase.ShockAdvised)
            {
                if (Touching) { RejectContact("ALEJARSE\nANTES DE DESCARGAR"); return; }
                // Capture the pre-action rhythm: a correctly accepted shock may change the clinical state immediately.
                bool shockable = rig.Manager.MedicalSession.Patient.shockAdvised;
                if (!shockable) { SetDisplay("DESCARGA BLOQUEADA\nREVISAR ESTADO"); return; }
                if (rig.SubmitNext("DeliverAEDShock") && State.Shock(Touching, shockable))
                {
                    rig.Visuals.TriggerShockReaction(); rig.Audio.Pulse(.12f, 450); MedicalHaptics.Pulse(.25f, .06f,"AEDShock");
                    SetDisplay("DESCARGA SIMULADA\nREANUDAR RCP");
                    rig.Hint = "Descarga administrada. Reanuda la RCP ya: el DEA cuenta 2 minutos y vuelve a analizar.";
                }
            }
        }

        /// <summary>Registers the pads when they are placed, then asks the case for the next analysis. When a step is
        /// missing the learner is told which one (for example the 112 call), instead of a generic refusal.</summary>
        bool StartAnalysis()
        {
            if (State.RightPad && State.LeftPad) rig.SubmitNext("AttachAEDPads");
            if (!rig.SubmitNext("AnalyzeRhythm")) { Tell(MissingStepsMessage()); return false; }
            if (!State.BeginAnalysis(Touching)) return false;
            analysisStarted = Time.time; contactWarning = false; stopCprAt = -1;
            SetDisplay("ANALIZANDO\nNO TOCAR"); rig.Audio.Pulse(.08f, 650);
            rig.Hint = "El DEA analiza: nadie toca al paciente.";
            return true;
        }

        ActionRule NextAnalysis()
        {
            var session = rig.Manager?.MedicalSession; var definition = rig.Manager?.MedicalDefinition;
            if (session == null || definition == null) return null;
            var done = session.Completed;
            return definition.actions.FirstOrDefault(r => r.action == "AnalyzeRhythm" && r.kind == "required" && !done.Contains(r.id));
        }

        string MissingStepsMessage()
        {
            var session = rig.Manager.MedicalSession; var next = NextAnalysis();
            if (next == null) return "El DEA no indica más análisis: comprueba si respira y vigila al paciente.";
            var steps = session.MissingSteps(next.id).Where(id =>
            {
                var action = rig.Manager.MedicalDefinition.actions.First(r => r.id == id).action;
                // The device in use is the AED and placed pads already count: name only what the learner still has to do.
                return action != "BringAED" && !(action == "AttachAEDPads" && State.RightPad && State.LeftPad);
            }).Select(id => StepText(id, session)).Distinct().ToArray();
            if (steps.Length > 0) return "Antes de analizar: " + string.Join(", ", steps) + ".";
            double wait = session.EarliestTime(next.id) - session.Elapsed;
            if (wait > 0 && !double.IsInfinity(wait)) return "Sigue con la RCP: el DEA analizará de nuevo en " + Clock(wait) + ".";
            if (!State.RightPad || !State.LeftPad) return "Antes de analizar: coloca los dos parches en el pecho.";
            return "Revisa los pasos del caso antes de analizar.";
        }

        string StepText(string id, MedicalScenarioRuntime session)
        {
            switch (rig.Manager.MedicalDefinition.actions.First(r => r.id == id).action)
            {
                case "CheckSceneSafety": return "comprueba que la escena es segura";
                case "CheckResponsiveness": return "comprueba si responde";
                case "CallEmergencyServices": return "llama al 112 con el teléfono";
                case "CheckBreathing": return "comprueba si respira";
                case "StartCPR": return "empieza la RCP";
                case "AttachAEDPads": return "coloca los dos parches en el pecho";
                case "ContinueCPR": return "reanuda la RCP";
                default: return session.StepLabel(id);
            }
        }

        void Tell(string message)
        {
            Notice = message; rig.Hint = message;
        }

        public bool Peel(bool right)
        {
            if (!Running) return false;
            bool ok = State.Peel(right);
            if (ok) { rig.Audio.Pulse(.02f, 1000); rig.Hint = "Parche preparado. Colocar siguiendo el dibujo del DEA."; }
            else rig.Hint = "Abrir y encender el DEA antes de sacar parches.";
            return ok;
        }
        public bool Place(MedicalPhysicalTool pad, bool right)
        {
            if (!Running || pad == null || rig.Visuals == null) return false;
            var target = right ? rig.Visuals.AedRightPadAnchor : rig.Visuals.AedLeftPadAnchor;
            if (target == null) return false;
            bool close = Vector3.Distance(pad.transform.position, target.position) <= rig.Settings.padSnapDistance;
            bool aligned = Vector3.Angle(pad.transform.up, target.up) <= rig.Settings.padSnapAngle;
            if (!State.PlacePad(right, close, aligned))
            {
                if (close) rig.Hint = "Comprueba respaldo retirado y orientación del parche.";
                return false;
            }
            pad.AttachTo(target); pad.FeedbackPulse(.13f, .04f,"PadPlaced"); rig.Audio.Pulse(.04f, 700);
            if (State.RightPad && State.LeftPad)
            {
                rig.SubmitNext("AttachAEDPads"); SetDisplay("PARCHES CONECTADOS\nINICIAR ANÁLISIS");
            }
            return true;
        }
        void Update()
        {
            if (Device == null) return;
            bool visible = Device.gameObject.activeInHierarchy;
            UpdatePads(visible);
            if (!visible) return;
            if (Lid != null)
                Lid.localRotation = Quaternion.Slerp(Lid.localRotation, Quaternion.Euler(State.Phase == AEDPhase.Closed ? 0 : -95, 0, 0), Time.deltaTime * 5);
            Draw(rightCable, rightPad); Draw(leftCable, leftPad);
            ClockAccelerated = false;
            if (!Running) return;
            if (State.Phase == AEDPhase.ContinueCPR) { UpdateCprInterval(); return; }
            SecondsToNextAnalysis = -1; stopCprAt = -1;
            if (State.Phase != AEDPhase.Analysing) return;
            if (Touching)
            {
                analysisStarted = Time.time;
                if (!contactWarning) { rig.UnsafeAttempts++; contactWarning = true; }
                SetDisplay("CONTACTO DETECTADO\nRETIRAR MANOS");
                return;
            }
            SetDisplay("ANALIZANDO\nNO TOCAR");
            if (Time.time - analysisStarted < rig.Settings.readingDelaySeconds ||
                !State.FinishAnalysis(rig.Manager.MedicalSession.Patient.shockAdvised, Touching)) return;
            bool shock = State.Phase == AEDPhase.ShockAdvised;
            SetDisplay(shock ? "DESCARGA INDICADA\nNADIE TOCA: PULSAR" : NoShockCheck);
            rig.Hint = shock ? "Descarga indicada: comprueba que nadie toca al paciente y pulsa el botón naranja." :
                "Descarga no aconsejada: comprueba si respira con normalidad. Si no respira, sigue con la RCP.";
            if (!shock) rig.SubmitNext("FollowNoShock");
            rig.Audio.Pulse(.12f, shock ? 1000 : 650);
        }

        /// <summary>2 minutes of CPR between analyses, read from the case runtime (anchor + earliestSeconds of the
        /// next analysis). At zero the device asks to stop CPR and, once nobody touches the patient, analyses.</summary>
        void UpdateCprInterval()
        {
            var session = rig.Manager.MedicalSession;
            var next = NextAnalysis();
            if (next == null)
            {
                SecondsToNextAnalysis = -1; stopCprAt = -1;
                var p = session.Patient;
                if (p.circulation != "pulseless" && p.respiration != "absent" && Display != null && Display.text != Monitoring) SetDisplay(Monitoring);
                return;
            }
            double due = session.EarliestTime(next.id);
            // CPR not resumed yet after the shock: keep "reanudar RCP" until the first compressions.
            if (double.IsInfinity(due) || double.IsNaN(due)) { SecondsToNextAnalysis = -1; return; }
            double wait = due - session.Elapsed;
            SecondsToNextAnalysis = Math.Max(0, wait);
            if (wait > 0)
            {
                stopCprAt = -1;
                SetDisplay("CONTINÚE LA RCP\n" + Clock(wait));
                AccelerateTrainingClock();
                return;
            }
            if (stopCprAt < 0) { stopCprAt = Time.time + StopCprWarningSeconds; SetDisplay(StopCpr); rig.Hint = "El DEA va a analizar: retira las manos del pecho (C) y que nadie toque al paciente."; return; }
            if (Time.time < stopCprAt) return;
            if (Touching) { SetDisplay("NO TOCAR\nAL PACIENTE"); return; }
            stopCprAt = -1;
            StartAnalysis();
        }

        void AccelerateTrainingClock()
        {
            if (!rig.TrainingMode || rig.CPR == null || !rig.CPR.RecentlyCompressing || Time.timeScale <= 0) { trainingClock = 0; return; }
            ClockAccelerated = true;
            trainingClock += Time.deltaTime * (TrainingCprClockScale - 1);
            // Whole seconds keep the case clock and its once-per-second interface refresh in step.
            float whole = Mathf.Floor(Mathf.Min(trainingClock, (float)SecondsToNextAnalysis));
            if (whole < 1) return;
            trainingClock -= whole;
            rig.Manager.AdvanceTrainingTime(whole);
        }

        void UpdatePads(bool visible)
        {
            // Pads travel inside the AED: they come out when it is opened and stay with it while it is carried.
            bool stow = !visible || State.Phase == AEDPhase.Closed || (body != null && (body.IsCarried || body.IsHeld));
            Stow(rightPad, stow, rightCable); Stow(leftPad, stow, leftCable);
        }
        static void Stow(MedicalPhysicalTool pad, bool stow, LineRenderer cable)
        {
            if (pad == null) return;
            bool hidden = stow && !pad.IsAttached && !pad.IsHeld;
            pad.SetStowed(hidden);
            if (cable != null) cable.enabled = !hidden && pad.gameObject.activeInHierarchy;
        }
        public static string Clock(double seconds)
        {
            int s = Mathf.Max(0, Mathf.CeilToInt((float)seconds));
            return (s / 60) + ":" + (s % 60).ToString("00");
        }
        void RejectContact(string message)
        {
            rig.UnsafeAttempts++; SetDisplay(message); Tell("Contacto detectado: retira las manos y que nadie toque al paciente antes de usar el DEA.");
        }
        void SetDisplay(string text)
        {
            if (Display != null) Display.text = text;
            if (voice != null) voice.Present(text, Device, Running);
        }
        /// <summary>Electrode lead from the connector on the device to the pad, sagging to the floor between them.</summary>
        void Draw(LineRenderer line, MedicalPhysicalTool pad)
        {
            if (line == null || pad == null || !line.enabled) return;
            var start = Device.TransformPoint(new Vector3(.155f, .02f, .07f)); var end = pad.transform.position;
            float ground = body != null && !float.IsNaN(body.RestSurfaceY) ? body.RestSurfaceY : Mathf.Min(start.y, end.y) - .3f;
            float low = Mathf.Max(ground + .006f, Mathf.Min(start.y, end.y) - .14f);
            var middle = (start + end) * .5f;
            // Quadratic curve whose midpoint lies at the sag height.
            var control = new Vector3(middle.x, 2 * low - (start.y + end.y) * .5f, middle.z);
            int count = line.positionCount;
            for (int i = 0; i < count; i++)
            {
                float t = i / (count - 1f), u = 1 - t;
                var point = u * u * start + 2 * u * t * control + t * t * end;
                point.y = Mathf.Max(point.y, ground + .004f);
                line.SetPosition(i, point);
            }
        }
    }
}
