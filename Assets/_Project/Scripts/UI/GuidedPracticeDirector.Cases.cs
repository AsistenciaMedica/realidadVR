using System;
using System.Collections.Generic;
using System.Linq;
using EmergencyVR.Medical;
using EmergencyVR.Medical.Interaction;
using UnityEngine;

namespace EmergencyVR.UI
{
    /// <summary>
    /// Guia del visor para el paro con RCP y DEA y para el atragantamiento (motor clasico). Los pasos se construyen
    /// con las acciones "required" del caso en curso, en el orden que exige el caso; cada paso se da por hecho
    /// cuando el motor registra la accion (o, en los gestos con contador, cuando lo registra el controlador).
    /// Las acciones que el caso no define no generan paso. El contenido clinico sigue en revision del cliente.
    /// </summary>
    public sealed partial class GuidedPracticeDirector
    {
        const int CompressionsPerRound = 30;
        MedicalPhysicalTool[] toolCache = Array.Empty<MedicalPhysicalTool>();
        float toolCacheAt = -1;

        Step EvaluateAction(MedicalScenarioRuntime runtime)
        {
            var definition = review.Manager.MedicalDefinition;
            var rig = Rig;
            if (definition == null || rig == null || definition.actions == null) return Hidden();
            bool arrest = definition.actions.Any(a => a.action == "StartCPR");
            bool choking = !arrest && definition.actions.Any(a => a.action == ChokingInteractionController.BackBlows);
            if (!arrest && !choking) return Hidden();

            var completed = runtime.Completed;
            bool IsDone(ActionRule rule) => rule != null && Array.IndexOf(completed, rule.id) >= 0;
            var required = definition.actions.Where(a => a.kind == "required").ToList();
            ActionRule Rule(string action, int occurrence = 0) => required.Where(a => a.action == action).Skip(occurrence).FirstOrDefault();
            int Count(string action) => required.Count(a => a.action == action);

            var steps = new List<(Step step, bool done)>();
            void Add(Step step, bool done) => steps.Add((step, done));

            var scene = Rule("CheckSceneSafety");
            var respond = Rule("CheckResponsiveness");
            var call = Rule("CallEmergencyServices");
            var breathing = Rule("CheckBreathing");
            var reassess = Rule("Reassess");
            var handover = Rule("Handover");
            var phone = Tool(MedicalToolKind.Phone);
            var chest = ChestPoint(rig);

            string prefix = arrest ? "a-" : "c-";
            if (scene != null)
                Add(new Step { Id = "scene", Key = prefix + "scene", Target = chest.HasValue ? Target.Object : Target.None, Point = chest, Radius = .35f, WalkOnly = true,
                    Controls = ActionControls(scene.id) }, IsDone(scene));
            if (respond != null)
                Add(new Step { Id = "respond", Key = prefix + "respond", Target = Target.Zone, Zone = "shoulders", Gesture = GuideGesture.Shake }, IsDone(respond));
            if (call != null)
                Add(PhoneStep(prefix + "call", phone, call), IsDone(call));
            // Solo si el caso define esas acciones (el paro y el atragantamiento actuales no las traen).
            var airway = definition.actions.FirstOrDefault(a => a.action == "OpenAirway" && a.kind == "required");
            if (arrest && airway != null)
                Add(new Step { Id = "airway", Key = "a-airway", Target = Target.Zone, Zone = "head", Gesture = GuideGesture.Hold }, IsDone(airway));
            var cough = definition.actions.FirstOrDefault(a => a.action == "EncourageCough" && a.kind == "required");
            if (choking && cough != null)
                Add(new Step { Id = "cough", Key = "c-cough", Target = Target.Zone, Zone = "head", Gesture = GuideGesture.Hold }, IsDone(cough));
            if (breathing != null)
                Add(new Step { Id = "breathing", Key = prefix + "breath", Target = Target.Zone, Zone = "head", Gesture = GuideGesture.LeanIn }, IsDone(breathing));

            if (arrest) AddArrestSteps(steps, rig, required, Rule, Count, IsDone, reassess, handover);
            else AddChokingSteps(steps, rig, Rule, IsDone, reassess, handover);

            StepCount = steps.Count;
            for (int i = 0; i < steps.Count; i++)
            {
                if (steps[i].done) continue;
                StepNumber = i + 1;
                return Localize(steps[i].step);
            }
            StepNumber = steps.Count;
            return Localize(new Step { Id = "finish", Key = prefix + "finish", Target = Target.None,
                Controls = new[] { "Finish training" } });
        }

        void AddArrestSteps(List<(Step step, bool done)> steps, MedicalProcedureRig rig, List<ActionRule> required,
            Func<string, int, ActionRule> rule, Func<string, int> count, Func<ActionRule, bool> isDone, ActionRule reassess, ActionRule handover)
        {
            var aedRule = rule("BringAED", 0); var cpr = rule("StartCPR", 0); var pads = rule("AttachAEDPads", 0);
            var aed = rig.AED; var arrest = rig.Arrest;
            string patient = PatientName;
            bool aedHere = aedRule == null || isDone(aedRule);

            // Pedir el DEA al testigo: el motor registra "BringAED" cuando llega; la peticion es lo que hace el alumno.
            if (aedRule != null && arrest != null && arrest.HandlesAEDRequests)
                steps.Add((new Step { Id = "ask-aed", Key = "a-askaed", Target = Target.Zone, Zone = "witness", Gesture = GuideGesture.Press, Radius = .3f, Controls = new[] { "Zone witness" } },
                    isDone(aedRule) || arrest.Stage != CardiacArrestScene.ErrandStage.None));

            if (cpr != null)
            {
                int pushes = rig.CPR == null ? 0 : rig.CPR.Metrics.compressions;
                bool enough = isDone(cpr) && pushes >= CompressionsPerRound;
                bool waiting = enough && !aedHere;
                string key = waiting ? "a-cpr-wait" : "a-cpr";
                var step = new Step { Id = "cpr", Key = key, Target = Target.Zone, Zone = "chest", Gesture = GuideGesture.Compress, KeepDetail = true };
                step.Detail = GuideTexts.Vr(key, patient) + (waiting ? "" : "\nCompresiones: " + Mathf.Min(pushes, CompressionsPerRound) + " de " + CompressionsPerRound);
                steps.Add((step, enough && aedHere));
            }

            if (pads != null && aed != null)
            {
                var state = aed.State;
                bool padsDone = isDone(pads) || (state.RightPad && state.LeftPad);
                // Abrir la tapa y encender el DEA: la fase del aparato es lo que registra el controlador del DEA.
                bool powered = state.Phase >= AEDPhase.Powered;
                bool lid = state.Phase == AEDPhase.Closed;
                steps.Add((new Step { Id = "aed-on", Key = lid ? "a-aed-lid" : "a-aed-power", Target = Target.Zone, Gesture = GuideGesture.Press,
                    Zone = lid ? "aed-lid" : "aed-power", Radius = .05f, SubStep = !lid }, powered || padsDone));

                bool right = !state.RightPad;
                bool peeled = right ? state.RightPeeled : state.LeftPeeled;
                var padTool = Tool(right ? MedicalToolKind.RightPad : MedicalToolKind.LeftPad);
                var anchor = right ? rig.Visuals.AedRightPadAnchor : rig.Visuals.AedLeftPadAnchor;
                int placed = (state.RightPad ? 1 : 0) + (state.LeftPad ? 1 : 0);
                Step pad;
                if (!peeled)
                    pad = new Step { Id = "pads", Key = "a-pad-peel", Target = Target.Zone, Zone = right ? "tool-RightPad" : "tool-LeftPad", Gesture = GuideGesture.Press, Radius = .06f };
                else
                    pad = new Step { Id = "pads", Key = "a-pad-place", Target = Target.Object, Gesture = GuideGesture.CarryPad, Radius = .09f,
                        Point = padTool == null ? (Vector3?)null : padTool.transform.position, Point2 = anchor == null ? (Vector3?)null : anchor.position,
                        SubStep = true };
                pad.KeepDetail = true;
                pad.Detail = GuideTexts.Vr(pad.Key, patient) + "\nParche " + Mathf.Min(2, placed + 1) + " de 2";
                steps.Add((pad, padsDone));
            }

            var seconds = aed == null ? -1 : aed.SecondsToNextAnalysis;
            int analyses = count("AnalyzeRhythm"), shocks = count("DeliverAEDShock"), continues = count("ContinueCPR");
            for (int i = 0; i < analyses; i++)
            {
                var analyze = rule("AnalyzeRhythm", i);
                if (analyze == null) continue;
                if (i == 0)
                    steps.Add((new Step { Id = "analyze", Key = "a-analyze", Target = Target.Zone, Zone = "aed-shock", Gesture = GuideGesture.Press, Radius = .05f }, isDone(analyze)));
                else
                {
                    // Los siguientes analisis los inicia el propio DEA tras dos minutos de RCP: el alumno sigue y aparta las manos.
                    bool handsOff = aed != null && (aed.RequiresNoContact || aed.State.Phase == AEDPhase.Analysing);
                    string key = handsOff ? "a-hands-off" : "a-cpr-aed";
                    var step = new Step { Id = "analyze" + i, Key = key, Target = Target.Zone, Zone = "chest",
                        Gesture = handsOff ? GuideGesture.None : GuideGesture.Compress, KeepDetail = true };
                    step.Detail = GuideTexts.Vr(key, patient) + (!handsOff && seconds > 0 ? "\nEl DEA analiza en " + AEDInteractionController.Clock(seconds) : "");
                    steps.Add((step, isDone(analyze)));
                }
                var shock = rule("DeliverAEDShock", i);
                if (i < shocks && shock != null)
                {
                    bool analysing = aed != null && aed.State.Phase == AEDPhase.Analysing;
                    string key = analysing ? "a-hands-off" : "a-shock";
                    steps.Add((new Step { Id = "shock" + i, Key = key, Target = Target.Zone, Zone = analysing ? "chest" : "aed-shock",
                        Gesture = analysing ? GuideGesture.None : GuideGesture.Press, Radius = .05f }, isDone(shock)));
                }
                var next = rule("ContinueCPR", i);
                if (i < continues && next != null)
                    steps.Add((new Step { Id = "continue" + i, Key = "a-cpr2", Target = Target.Zone, Zone = "chest", Gesture = GuideGesture.Compress }, isDone(next)));
            }

            if (reassess != null)
                steps.Add((new Step { Id = "reassess", Key = "a-reassess", Target = Target.Zone, Zone = "shoulders", Gesture = GuideGesture.Shake }, isDone(reassess)));
            var recovery = rule("RecoveryPosition", 0);
            if (recovery != null)
                steps.Add((new Step { Id = "recovery", Key = "a-recovery", Target = Target.Zone, Zone = "shoulders", Gesture = GuideGesture.Hold }, isDone(recovery)));
            if (handover != null)
            {
                bool ready = arrest != null && arrest.CanHandover;
                steps.Add((new Step { Id = "handover", Key = ready ? "a-handover" : "a-handover-wait", Target = ready ? Target.Zone : Target.None,
                    Zone = ready ? "paramedic" : null, Gesture = ready ? GuideGesture.Press : GuideGesture.None, Radius = .3f, Controls = ready ? new[] { "Zone paramedic" } : null }, isDone(handover)));
            }
        }

        void AddChokingSteps(List<(Step step, bool done)> steps, MedicalProcedureRig rig, Func<string, int, ActionRule> rule,
            Func<ActionRule, bool> isDone, ActionRule reassess, ActionRule handover)
        {
            var back = rule(ChokingInteractionController.BackBlows, 0);
            var abdominal = rule(ChokingInteractionController.AbdominalThrusts, 0);
            var choking = rig.Choking;
            string patient = PatientName;
            if (back != null)
            {
                bool active = choking != null && choking.PendingAction == ChokingInteractionController.BackBlows;
                var step = new Step { Id = "back-blows", Key = "c-back", Target = Target.Zone, Zone = "back", Gesture = GuideGesture.BackBlow, KeepDetail = true };
                step.Detail = GuideTexts.Vr("c-back", patient) + (active ? "\nGolpes: " + choking.GesturesInBlock + " de 5" : "");
                steps.Add((step, isDone(back)));
            }
            if (abdominal != null)
            {
                bool active = choking != null && choking.PendingAction == ChokingInteractionController.AbdominalThrusts;
                var step = new Step { Id = "abdominal", Key = "c-abd", Target = Target.Zone, Zone = "back", Gesture = GuideGesture.Abdominal, KeepDetail = true };
                step.Detail = GuideTexts.Vr("c-abd", patient) + (active ? "\nCompresiones: " + choking.GesturesInBlock + " de 5" : "");
                steps.Add((step, isDone(abdominal)));
            }
            if (reassess != null)
            {
                // El motor admite reevaluar pasados unos segundos de la maniobra: mientras tanto se observa.
                bool ready = (back == null || isDone(back)) && (abdominal == null || isDone(abdominal)) && ReadyToReassess(reassess);
                steps.Add((new Step { Id = "reassess", Key = ready ? "c-reassess" : "c-wait", Target = ready ? Target.Zone : Target.None,
                    Zone = ready ? "shoulders" : null, Gesture = ready ? GuideGesture.Shake : GuideGesture.None }, isDone(reassess)));
            }
            var monitor = rule("Monitor", 0);
            if (monitor != null)
                steps.Add((new Step { Id = "monitor", Key = "c-monitor", Target = Target.None, Controls = ActionControls(monitor.id) }, isDone(monitor)));
            if (handover != null)
                steps.Add((new Step { Id = "handover", Key = "c-handover", Target = Target.None, Controls = ActionControls(handover.id) }, isDone(handover)));
        }

        bool ReadyToReassess(ActionRule rule)
        {
            var session = review.Manager.MedicalSession; var completed = session.Completed;
            return rule.prerequisites.All(p => Array.IndexOf(completed, p) >= 0) && session.Elapsed >= session.EarliestTime(rule.id);
        }

        Step PhoneStep(string key, MedicalPhysicalTool phone, ActionRule call)
        {
            if (phone == null || !phone.gameObject.activeInHierarchy)
                return new Step { Id = "call", Key = key, Target = Target.None, Controls = ActionControls(call.id) };
            return new Step { Id = "call", Key = key, Target = Target.Object, Point = phone.transform.position, Radius = .1f, Gesture = GuideGesture.Grab };
        }

        /// <summary>The button of the action in the side panel; the panel pages are resolved by TrainingExperience.</summary>
        static string[] ActionControls(string id) => new[] { "Action " + id, "Open actions" };

        static Vector3? ChestPoint(MedicalProcedureRig rig) =>
            rig.Visuals == null || rig.Visuals.ChestAnchor == null ? (Vector3?)null : rig.Visuals.ChestAnchor.position;

        MedicalPhysicalTool Tool(MedicalToolKind kind)
        {
            if (Time.unscaledTime - toolCacheAt > .5f && Rig != null)
            { toolCache = Rig.GetComponentsInChildren<MedicalPhysicalTool>(true); toolCacheAt = Time.unscaledTime; }
            foreach (var tool in toolCache) if (tool != null && tool.Kind == kind) return tool;
            return null;
        }
    }
}
