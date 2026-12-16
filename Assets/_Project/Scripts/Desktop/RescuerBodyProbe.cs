using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using EmergencyVR.Medical.Interaction;
using EmergencyVR.UI;
using EmergencyVR.XR;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR;

namespace EmergencyVR.Desktop
{
    /// <summary>
    /// Verification of the learner's body in the Quest look (Windows only, explicit flag):
    /// <c>-vital-quest-look -vital-probe-body &lt;dir&gt; [-vital-probe-case gym-arrest|gym-choking]</c>.
    /// Puts the simulated headset and controllers in human, reachable poses for each manoeuvre and saves what the learner
    /// sees (first person) plus two outside views of the body, with a line of measurements per shot in result.txt.
    /// The poses double as the reference for the autopilot (head heights and distances a real arm can reach).
    /// </summary>
    public sealed class RescuerBodyProbe : MonoBehaviour
    {
        const string Flag = "-vital-probe-body", CaseFlag = "-vital-probe-case";
        string output;
        TrainingExperience flow;
        QuestLookSimulation sim;
        readonly List<string> log = new List<string>();
        Vector3 headPos, leftPos, rightPos; Quaternion headRot = Quaternion.identity, leftRot = Quaternion.identity, rightRot = Quaternion.identity;
        bool posing, restHands = true, restLeft, relaxedRest;
        Camera outside;
        Transform focus; // close-up of the hand on an instrument

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Register()
        {
#if UNITY_EDITOR || UNITY_STANDALONE_WIN
            if (Array.IndexOf(System.Environment.GetCommandLineArgs(), Flag) < 0 || !QuestLookSimulation.Requested) return;
            SceneManager.sceneLoaded -= Loaded; SceneManager.sceneLoaded += Loaded;
#endif
        }

        static void Loaded(Scene scene, LoadSceneMode mode)
        {
            if (scene.name == "TrainingRoom") new GameObject("VITAL VR body probe").AddComponent<RescuerBodyProbe>();
        }

        static string Argument(string[] args, string name)
        {
            int index = Array.IndexOf(args, name);
            return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
        }

        MedicalProcedureRig Rig => flow.Review.Procedures;

        IEnumerator Start()
        {
            Application.runInBackground = true;
            var args = System.Environment.GetCommandLineArgs();
            output = Argument(args, Flag); Directory.CreateDirectory(output);
            string id = Argument(args, CaseFlag) ?? "gym-arrest";
            float t0 = Time.realtimeSinceStartup;
            while ((sim = QuestLookSimulation.Instance) == null || (flow = FindFirstObjectByType<TrainingExperience>()) == null || flow.Review == null)
            {
                if (Time.realtimeSinceStartup - t0 > 40) { Finish("FAIL setup: Quest look or training flow missing"); yield break; }
                yield return null;
            }
            sim.ManualControlsEnabled = false;
            TrainingExperience.IgnoreFocusLoss = true;
            UnityEngine.InputSystem.InputSystem.settings.backgroundBehavior = UnityEngine.InputSystem.InputSettings.BackgroundBehavior.IgnoreFocus;
            var steps = Run(id); bool failed = false;
            while (true)
            {
                object next = null; bool more;
                try { more = steps.MoveNext(); if (more) next = steps.Current; }
                catch (Exception error) { log.Add("FAIL " + id + ": " + error); Debug.LogException(error); failed = true; break; }
                if (!more) break;
                yield return next;
            }
            Finish(failed ? null : "ok " + id);
        }

        void Finish(string line)
        {
            if (line != null) log.Add(line);
            bool bad = log.Exists(l => l.StartsWith("FAIL"));
            File.WriteAllText(Path.Combine(output, "result.txt"), (bad ? "FAIL\n" : "PASS\n") + string.Join("\n", log));
            Application.Quit(bad ? 1 : 0);
        }

        IEnumerator Run(string id)
        {
            int index = Array.FindIndex(flow.Review.Catalog.entries, e => e.medical?.id == id);
            if (index < 0) throw new InvalidOperationException("Case not in the catalogue: " + id);
            Rig.TrainingMode = true;
            while (flow.IsTransitioning) yield return null;
            flow.Prepare(index); yield return Wait(1f);
            flow.BeginTraining(); yield return Wait(3f);
            if (!flow.Review.Manager.IsRunning) throw new InvalidOperationException("The case did not start.");
            if (flow.InterfaceCanvas != null) flow.InterfaceCanvas.enabled = false;
            outside = new GameObject("Probe outside camera").AddComponent<Camera>();
            outside.enabled = false; outside.fieldOfView = 45; outside.nearClipPlane = .05f;
            posing = true;
            if (Rig.Choking != null && Rig.Choking.IsChokingCase) yield return Choking();
            else if (id.Contains("dizziness")) { yield return Wait(2f); yield return Standing("29"); yield return Contact("30-sentado"); yield return Instruments(); }
            else yield return Arrest();
        }

        // ------------------------------------------------------------------------------------------ cardiac arrest (supine)

        IEnumerator Arrest()
        {
            var v = Rig.Visuals;
            var chest = v.ChestRestPosition; var n = v.ChestAnchor.up;
            var headDir = Flat(v.ChinAnchor.position - chest);
            var side = Vector3.Cross(Vector3.up, headDir).normalized;
            float floor = sim.Origin.transform.position.y;
            log.Add("info chest " + chest.ToString("0.00") + " floor " + floor.ToString("0.00"));

            // 1. Standing beside him, looking down at him (hands at rest).
            Head(chest + side * .95f - headDir * .1f + Vector3.up * (floor + 1.66f - chest.y), chest + headDir * .1f);
            restHands = true;
            yield return Wait(2.2f); yield return Shots("01-de-pie-mirando");
            Head(headPos, headPos + Flat(chest - headPos) * .25f + Vector3.down);
            yield return Wait(1.6f); yield return Shots("02-de-pie-mirando-abajo");
            var level = headPos + Flat(chest - headPos);
            Head(headPos, headPos + Quaternion.Euler(0, -50, 0) * (level - headPos) + Vector3.down * .35f);
            yield return Wait(1.6f); yield return Shots("02b-de-pie-mirando-izquierda");
            Head(headPos, headPos + Quaternion.Euler(0, 50, 0) * (level - headPos) + Vector3.down * .35f);
            yield return Wait(1.6f); yield return Shots("02c-de-pie-mirando-derecha");
            Head(headPos, level);
            yield return Wait(1.6f); yield return Shots("02d-de-pie-al-frente");

            // 2. Kneeling at the shoulder: one hand taps the near shoulder.
            var shoulder = NearShoulder(v, side);
            Head(shoulder + side * .24f - headDir * .08f + Vector3.up * (floor + .98f - shoulder.y), shoulder);
            restHands = false;
            leftPos = shoulder + side * .3f + Vector3.down * .05f - headDir * .25f; leftRot = Palm(side, headDir, -1);
            rightPos = shoulder + Vector3.up * .035f + side * .02f; rightRot = Reach(shoulder);
            yield return Wait(2.4f); yield return Shots("03-hombro");
            yield return Contact("31-tumbado");

            // 3. CPR: knees beside the chest, shoulders over the hands, arms straight.
            Head(chest - side * .08f + Vector3.up * .68f, chest - side * .3f);
            var cprRot = Quaternion.LookRotation(-side, n) * Quaternion.Euler(-10, 0, 0);
            leftRot = rightRot = cprRot;
            sim.SetGrip(XRNode.LeftHand, true); sim.SetGrip(XRNode.RightHand, true);
            float start = Time.realtimeSinceStartup; int shot = 0;
            while (Time.realtimeSinceStartup - start < 7f)
            {
                float t = Time.realtimeSinceStartup - start;
                float depth = .0275f * (1 - Mathf.Cos(t / .545f * Mathf.PI * 2));
                var p = chest + n * (.05f - depth);
                leftPos = p + headDir * .015f; rightPos = p - headDir * .015f + n * .02f;
                if (Rig.CPR != null && Rig.CPR.CanCompress) Rig.CPR.Feed(depth, .005f, 3f, true, "XR_CONTROLLERS");
                if (shot == 0 && t > 2.5f && depth < .004f) { shot++; LogCpr(); yield return Shots("04-rcp-arriba"); }
                else if (shot == 1 && t > 3.5f && depth > .05f) { shot++; yield return Shots("05-rcp-abajo"); }
                yield return null;
            }
            sim.SetGrip(XRNode.LeftHand, false); sim.SetGrip(XRNode.RightHand, false);
            Rig.CPR?.ReleaseContact();

            // 4. AED pads: right pad below the right collarbone, left on the side under the armpit.
            if (v.AedRightPadAnchor != null)
            {
                var pad = v.AedRightPadAnchor.position;
                Head(pad + side * .22f + Vector3.up * (floor + 1.0f - pad.y), pad);
                rightPos = pad + v.AedRightPadAnchor.up * .03f; rightRot = Quaternion.LookRotation(Flat(pad - headPos), Vector3.up) * Quaternion.Euler(55, 0, 0);
                leftPos = chest + side * .12f + n * .04f - headDir * .12f; leftRot = Palm(-side, headDir, 1);
                yield return Wait(2.2f); yield return Shots("06-parche-derecho");
            }
            if (v.AedLeftPadAnchor != null)
            {
                var pad = v.AedLeftPadAnchor.position;
                Head(chest + side * .2f + Vector3.up * (floor + 1.0f - chest.y), pad);
                rightPos = pad + v.AedLeftPadAnchor.up * .03f; rightRot = Quaternion.LookRotation(Flat(pad - headPos), Vector3.up) * Quaternion.Euler(60, 0, 0);
                yield return Wait(2.2f); yield return Shots("07-parche-izquierdo");
            }

            // 5. Recovery position: hand on the far shoulder and the far knee, rolling him toward the learner.
            var far = FarShoulder(v, side);
            var thigh = v.ThighAnchor != null ? v.ThighAnchor.position : chest - headDir * .6f;
            Head(chest + side * .02f - headDir * .2f + Vector3.up * (floor + .95f - chest.y), Vector3.Lerp(far, thigh, .5f));
            leftPos = far + Vector3.up * .05f; leftRot = Reach(far);
            rightPos = thigh + Vector3.up * .07f; rightRot = Reach(thigh);
            sim.SetGrip(XRNode.LeftHand, true); sim.SetGrip(XRNode.RightHand, true);
            yield return Wait(2.4f); yield return Shots("08-posicion-lateral");
            sim.SetGrip(XRNode.LeftHand, false); sim.SetGrip(XRNode.RightHand, false);

            // 6. Standing again, looking at the hands in front.
            restHands = true;
            Head(chest + side * 1.1f + Vector3.up * (floor + 1.66f - chest.y), chest);
            yield return Wait(2.5f); yield return Shots("09-de-pie-otra-vez");
            // 7. Standing, both hands raised in front of the chest (as when holding the phone): elbows down and out.
            restHands = false;
            var yawNow = Quaternion.LookRotation(Flat(chest - headPos), Vector3.up);
            leftPos = headPos + yawNow * new Vector3(-.12f, -.3f, .34f); rightPos = headPos + yawNow * new Vector3(.12f, -.28f, .36f);
            leftRot = yawNow * Quaternion.Euler(-20, 20, -70); rightRot = yawNow * Quaternion.Euler(-20, -20, 70);
            Head(headPos, headPos + yawNow * new Vector3(0, -.6f, .7f));
            yield return Wait(2f); yield return Shots("10-manos-delante");
            yield return Instruments();
        }

        // ------------------------------------------------------------------------------------------ choking (standing patient)

        IEnumerator Choking()
        {
            var choking = Rig.Choking; var v = Rig.Visuals;
            float floor = sim.Origin.transform.position.y;
            var review = flow.Review;
            review.Submit("CheckSceneSafety"); review.Submit("CheckResponsiveness"); review.Submit("CheckBreathing");
            yield return Wait(2f);
            float t0 = Time.realtimeSinceStartup;
            while (!choking.CanAct && Time.realtimeSinceStartup - t0 < 30) yield return null;
            var ant = Flat(choking.Anterior); var side = Vector3.Cross(Vector3.up, ant);
            var chest = v.ChestRestPosition;
            log.Add("info chest " + chest.ToString("0.00") + " back blows available=" + choking.CanAct + " pending=" + choking.PendingAction);

            // Back blows: beside and a little behind, left hand holding his chest, the heel of the right hand between the blades.
            restHands = false;
            Head(chest - ant * .42f + side * .3f + Vector3.up * (floor + 1.62f - chest.y), chest - ant * .1f + Vector3.down * .05f);
            var down = Quaternion.LookRotation(choking.HeadDirection, choking.Anterior);
            for (float s = 0; s < 3.2f; s += Time.deltaTime)
            {
                float swing = Mathf.Sin(s * 4) * .5f + .5f;
                leftPos = choking.SupportPosition; leftRot = Quaternion.LookRotation(-side, choking.Anterior) * Quaternion.Euler(0, 0, 90);
                rightPos = choking.RestPosition - choking.GestureDirection * (.08f * swing); rightRot = down;
                choking.FeedHands(leftPos, rightPos, headPos, true);
                if (s > 2.4f && s - Time.deltaTime <= 2.4f) yield return Shots("10-golpes-espalda");
                yield return null;
            }
            // Abdominal thrusts: right behind him, both arms around the upper abdomen, fist below the ribs.
            var fist = chest + ant * .12f + Vector3.down * .18f;
            Head(chest - ant * .38f + side * .1f + Vector3.up * (floor + 1.64f - chest.y), fist);
            var thrust = Quaternion.LookRotation(ant, Vector3.up);
            for (float s = 0; s < 3.2f; s += Time.deltaTime)
            {
                float pull = Mathf.Sin(s * 4) * .5f + .5f;
                var p = fist - ant * (.04f * pull) + Vector3.up * (.02f * pull);
                leftPos = p + side * .035f; rightPos = p - side * .035f;
                leftRot = thrust * Quaternion.Euler(0, -70, -90); rightRot = thrust * Quaternion.Euler(0, 70, 90);
                if (s > 2.4f && s - Time.deltaTime <= 2.4f) yield return Shots("11-compresiones-abdominales");
                yield return null;
            }
            restHands = true;
            Head(chest - ant * 1.0f + side * .4f + Vector3.up * (floor + 1.64f - chest.y), chest);
            yield return Wait(2f); yield return Shots("12-de-pie");
        }


        // ------------------------------------------------------------------------------------------ standing in front, phone

        /// <summary>Standing in front of the patient: looking ahead, looking at him (with and without the interface, which
        /// shows the wrist menu over the left glove) and holding the phone as during the 112 call.</summary>
        IEnumerator Standing(string prefix)
        {
            var v = Rig.Visuals;
            float floor = sim.Origin.transform.position.y;
            var chest = v.ChestRestPosition; var n = v.ChestAnchor.up;
            var flatN = new Vector3(n.x, 0, n.z);
            var toward = flatN.magnitude > .3f ? flatN.normalized : Vector3.Cross(Vector3.up, Flat(v.ChinAnchor.position - chest)).normalized;
            restHands = true;
            Head(chest + toward * 1.0f + Vector3.up * (floor + 1.66f - chest.y), chest + toward * 1.0f - toward + Vector3.up * (floor + 1.66f - chest.y));
            yield return Wait(1.6f); yield return Shots(prefix + "a-de-pie-al-frente");
            Head(headPos, chest);
            yield return Wait(1.6f); yield return Shots(prefix + "b-mirando-al-paciente");
            if (flow.InterfaceCanvas != null)
            {
                flow.InterfaceCanvas.enabled = true;
                yield return Wait(1.6f); yield return Shots(prefix + "c-mirando-al-paciente-con-interfaz");
                flow.InterfaceCanvas.enabled = false;
            }
            // The same two views with the hands at the proposed relaxed rest (low, beside the body).
            relaxedRest = true;
            Head(headPos, headPos + Quaternion.Euler(0, headRot.eulerAngles.y, 0) * Vector3.forward);
            yield return Wait(1.4f); yield return Shots(prefix + "e-reposo-relajado-al-frente");
            Head(headPos, chest);
            yield return Wait(1.4f); yield return Shots(prefix + "f-reposo-relajado-mirando-al-paciente");
            relaxedRest = false;
            // Phone: the right hand raised in front of the chest, as when reading the call screen.
            var phone = EmergencyVR.Environment.Presentation.GymPropSet.Spawn("smartphone", .146f, null);
            if (phone != null)
            {
                Rig.Hands.HeldProp = phone;
                restHands = false; restLeft = true;
                var yaw = Quaternion.Euler(0, headRot.eulerAngles.y, 0);
                Head(headPos, headPos + yaw * new Vector3(.05f, -.35f, .6f));
                rightPos = headPos + yaw * new Vector3(.1f, -.3f, .3f); rightRot = yaw * Quaternion.Euler(-10, -10, 20);
                yield return Wait(1.6f); yield return Shots(prefix + "d-movil-en-la-mano");
                Rig.Hands.HeldProp = null; Destroy(phone.gameObject);
                restHands = true; restLeft = false;
            }
            else log.Add("info phone prop not found");
        }

        // ------------------------------------------------------------------------------------------ gloves on the body (no sinking)

        /// <summary>Right hand on the near shoulder and on the chest: once just touching and once with the controller pushed 10 cm
        /// into the body. The glove must stay on the clothes in both (visor shot, close-up and the glove's depth in result.txt).</summary>
        IEnumerator Contact(string prefix)
        {
            var v = Rig.Visuals; var hands = Rig.Hands;
            float floor = sim.Origin.transform.position.y;
            var chest = v.ChestRestPosition; var n = v.ChestAnchor.up;
            var headDir = Flat(v.ChinAnchor.position - chest);
            // Where the learner is: in front of a seated or standing patient, beside a lying one.
            var flatN = new Vector3(n.x, 0, n.z);
            var toward = flatN.magnitude > .3f ? flatN.normalized : Vector3.Cross(Vector3.up, headDir).normalized;
            var shoulder = NearShoulder(v, Vector3.Cross(Vector3.up, headDir).normalized);
            var rig = v.Rig.GetComponent<EmergencyVR.Patient.Presentation.ArticulatedPatient>();
            if (rig != null && rig.upperArms != null && rig.upperArms.Length == 2)
                shoulder = Vector3.Dot(rig.upperArms[0].position - rig.upperArms[1].position, toward) > 0 ? rig.upperArms[0].position : rig.upperArms[1].position;
            log.Add("info contact " + prefix + ": chest y=" + (chest.y - floor).ToString("0.00") + " sternum normal=" + n.ToString("0.00") + (flatN.magnitude > .3f ? " (upright)" : " (lying)"));
            var marker = new GameObject("Probe contact focus").transform;
            focus = marker;
            restHands = false; restLeft = true;
            for (int zone = 0; zone < 2; zone++)
            {
                var normal = zone == 0 ? n : (shoulder - chest + n * .12f + Vector3.up * .05f).normalized;
                var point = zone == 0 ? chest : shoulder + normal * .065f; // shoulder joint to the surface of the shoulder
                string name = zone == 0 ? "pecho" : "hombro";
                float eyeY = Mathf.Max(point.y + .38f, floor + .95f);
                Head(point + toward * .45f + Vector3.up * (eyeY - point.y), point);
                // Palm onto the surface: back of the hand along the surface normal, fingers toward the head.
                var fingers = Vector3.ProjectOnPlane(headDir + Vector3.up * .5f, normal); if (fingers.sqrMagnitude < 1e-4f) fingers = Vector3.ProjectOnPlane(Vector3.up, normal);
                rightRot = Quaternion.LookRotation(fingers.normalized, normal);
                marker.position = point;
                for (int depthStep = 0; depthStep < 2; depthStep++)
                {
                    float push = depthStep == 0 ? -.01f : .10f; // palm 1 cm off the surface, then 10 cm inside
                    rightPos = point - normal * push - rightRot * hands.PalmCentreLocal(1); // the middle of the palm on that spot
                    yield return Wait(1.2f);
                    string shot = prefix + "-" + name + (depthStep == 0 ? "-toca" : "-dentro-10cm");
                    log.Add("info " + shot + ": controller inside by=" + hands.GloveContactDepth(1).ToString("0.000") + " glove still inside=" + hands.GloveInside(1).ToString("0.000"));
                    if (hands.GloveInside(1) > .01f) log.Add("FAIL " + shot + ": the glove sinks " + hands.GloveInside(1).ToString("0.000") + " m into the patient");
                    yield return Shots(shot);
                }
                // Pull the hand away: the glove must come off smoothly (no jump).
                rightPos = point + normal * .2f;
                yield return Wait(.8f);
            }
            focus = null; Destroy(marker.gameObject);
            restHands = true; restLeft = false;
        }

        // ------------------------------------------------------------------------------------------ instruments (grip)

        /// <summary>Takes each exam instrument with the right controller (grip), lifts it into view and puts it on the patient:
        /// shots of the glove closing on it, in the hand, over its place and just after letting go.</summary>
        IEnumerator Instruments()
        {
            foreach (var near in FindObjectsByType<UnityEngine.XR.Interaction.Toolkit.Interactors.NearFarInteractor>(FindObjectsSortMode.None))
                near.selectActionTrigger = UnityEngine.XR.Interaction.Toolkit.Interactors.XRBaseInputInteractor.InputTriggerType.State;
            float floor = sim.Origin.transform.position.y;
            var patient = Rig.Visuals.ChestRestPosition;
            var kinds = new[] { MedicalToolKind.Oximeter, MedicalToolKind.BloodPressure, MedicalToolKind.Glucose, MedicalToolKind.Stethoscope, MedicalToolKind.Phone };
            restHands = false; restLeft = true;
            foreach (var kind in kinds)
            {
                MedicalPhysicalTool tool = null;
                foreach (var candidate in Rig.GetComponentsInChildren<MedicalPhysicalTool>(true))
                    if (candidate.Kind == kind && candidate.gameObject.activeInHierarchy && candidate.CanBeGrabbed) { tool = candidate; break; }
                if (tool == null) { log.Add("info grip " + kind + ": not available"); continue; }
                string tag = kind.ToString().ToLowerInvariant(); focus = tool.transform;
                var p = tool.transform.position;
                // Kneel or crouch beside it, reach from above with the palm down.
                var away = Flat(p - patient); if (Vector3.Distance(p, patient) < .2f) away = Flat(headPos - p);
                Head(p + away * .3f + Vector3.up * Mathf.Max(.5f, floor + .95f - p.y), p);
                leftPos = headPos + Quaternion.Euler(0, headRot.eulerAngles.y, 0) * new Vector3(-.24f, -.38f, .3f); leftRot = Quaternion.Euler(0, headRot.eulerAngles.y, 0) * Quaternion.Euler(25, 0, 0);
                var reach = Quaternion.LookRotation(Flat(p - headPos), Vector3.up);
                rightPos = p + Vector3.up * .03f + reach * new Vector3(0, 0, -.04f); rightRot = reach * Quaternion.Euler(50, 0, 0);
                yield return Wait(1f);
                sim.SetGrip(XRNode.RightHand, true);
                float t0 = Time.realtimeSinceStartup;
                while (!tool.IsHeld && Time.realtimeSinceStartup - t0 < 1.5f) yield return null;
                if (!tool.IsHeld) { log.Add("info grip " + kind + ": not taken"); sim.SetGrip(XRNode.RightHand, false); continue; }
                yield return Wait(.35f); yield return Shots("20-coger-" + tag);
                log.Add("info grip " + kind + ": glove on instrument=" + (Rig.Hands.HeldInstrument(1) == tool));
                // Lift it into view, in front of the chest.
                var yaw = Quaternion.Euler(0, headRot.eulerAngles.y, 0);
                Vector3 from = rightPos, to = headPos + yaw * new Vector3(.08f, -.3f, .34f); Quaternion fromRot = rightRot, toRot = yaw * Quaternion.Euler(-10, -15, 15);
                Head(headPos, headPos + yaw * new Vector3(0, -.45f, .6f));
                for (float s = 0; s < .7f; s += Time.deltaTime) { float k = Mathf.SmoothStep(0, 1, s / .7f); rightPos = Vector3.Lerp(from, to, k); rightRot = Quaternion.Slerp(fromRot, toRot, k); yield return null; }
                rightPos = to; rightRot = toRot;
                yield return Wait(.4f); yield return Shots("21-en-mano-" + tag);
                var target = tool.PlacementTarget;
                if (target != null && kind != MedicalToolKind.Phone)
                {
                    var tp = target.position;
                    var side = Flat(tp - patient); if (Vector3.Distance(tp, patient) < .12f) side = Flat(headPos - patient);
                    Head(tp + side * .35f + Vector3.up * Mathf.Max(.45f, floor + .95f - tp.y), tp);
                    var aim = Quaternion.LookRotation(Flat(tp - headPos), Vector3.up);
                    from = headPos + aim * new Vector3(.1f, -.3f, .3f); to = tp + target.up * .03f; fromRot = aim * Quaternion.Euler(20, 0, 0); toRot = aim * Quaternion.Euler(60, 0, 0);
                    for (float s = 0; s < .8f; s += Time.deltaTime) { float k = Mathf.SmoothStep(0, 1, s / .8f); rightPos = Vector3.Lerp(from, to, k); rightRot = Quaternion.Slerp(fromRot, toRot, k); yield return null; }
                    rightPos = to; rightRot = toRot;
                    yield return Wait(.3f); yield return Shots("22-sobre-paciente-" + tag);
                    sim.SetGrip(XRNode.RightHand, false);
                    yield return Wait(.1f); yield return Shots("23-colocando-" + tag);
                    log.Add("info grip " + kind + ": attached=" + tool.IsAttached);
                    // The real hand moves away; the glove follows after the short dwell.
                    from = rightPos; to = headPos + aim * new Vector3(.2f, -.38f, .3f);
                    for (float s = 0; s < .5f; s += Time.deltaTime) { rightPos = Vector3.Lerp(from, to, Mathf.SmoothStep(0, 1, s / .5f)); yield return null; }
                }
                sim.SetGrip(XRNode.RightHand, false);
                yield return Wait(.8f);
            }
            restHands = true; restLeft = false; focus = null;
        }
        // ------------------------------------------------------------------------------------------ helpers

        void LogCpr()
        {
            var v = Rig.Visuals; var hands = Rig.Hands;
            if (hands == null || v.ChinAnchor == null) return;
            var n = v.ChestAnchor.up;
            float anchorToChin = Vector3.ProjectOnPlane(v.ChinAnchor.position - v.ChestRestPosition, n).magnitude;
            float handsToChin = Vector3.ProjectOnPlane(v.ChinAnchor.position - hands.CprPoint, n).magnitude;
            log.Add("info cpr: gloves on CPR pose=" + hands.CprHandsActive + " anchor-chin=" + anchorToChin.ToString("0.000") + " hands-chin=" + handsToChin.ToString("0.000"));
        }
        static Vector3 Flat(Vector3 v) { v.y = 0; return v.sqrMagnitude < 1e-6f ? Vector3.forward : v.normalized; }
        void Head(Vector3 position, Vector3 lookAt) { headPos = position; headRot = Quaternion.LookRotation(lookAt - position, Vector3.up); }
        Quaternion Reach(Vector3 point) => Quaternion.LookRotation(Flat(point - headPos), Vector3.up) * Quaternion.Euler(40, 0, 0);
        static Quaternion Palm(Vector3 forward, Vector3 head, float sign) => Quaternion.LookRotation(forward, Vector3.up) * Quaternion.Euler(30, 0, 0);

        static Vector3 NearShoulder(EmergencyVR.Patient.Presentation.PatientVisualController v, Vector3 side)
        {
            var a = v.UpperArmAnchor.position; var c = v.ChestRestPosition;
            var mirrored = new Vector3(2 * c.x - a.x, a.y, 2 * c.z - a.z);
            return Vector3.Dot(a - c, side) > 0 ? a : mirrored;
        }
        static Vector3 FarShoulder(EmergencyVR.Patient.Presentation.PatientVisualController v, Vector3 side)
        {
            var a = v.UpperArmAnchor.position; var c = v.ChestRestPosition;
            var mirrored = new Vector3(2 * c.x - a.x, a.y, 2 * c.z - a.z);
            return Vector3.Dot(a - c, side) > 0 ? mirrored : a;
        }

        void LateUpdate()
        {
            if (!posing || sim == null) return;
            sim.SetHeadPose(headPos, headRot);
            if (restHands)
            {
                // Hands at rest in front of the waist, as the autopilot holds them (yaw only, wrists tilted 25 degrees).
                var yaw = Quaternion.Euler(0, headRot.eulerAngles.y, 0);
                if (relaxedRest)
                {
                    // Proposed rest for the simulator and the autopilot: hands low beside the body, wrists relaxed.
                    sim.SetControllerPose(XRNode.LeftHand, headPos + yaw * new Vector3(-.21f, -.55f, .16f), yaw * Quaternion.Euler(35, 0, 12));
                    sim.SetControllerPose(XRNode.RightHand, headPos + yaw * new Vector3(.21f, -.55f, .16f), yaw * Quaternion.Euler(35, 0, -12));
                    return;
                }
                sim.SetControllerPose(XRNode.LeftHand, headPos + yaw * new Vector3(-.24f, -.38f, .35f), yaw * Quaternion.Euler(25, 0, 0));
                sim.SetControllerPose(XRNode.RightHand, headPos + yaw * new Vector3(.24f, -.38f, .35f), yaw * Quaternion.Euler(25, 0, 0));
                return;
            }
            if (restLeft) { var y = Quaternion.Euler(0, headRot.eulerAngles.y, 0); sim.SetControllerPose(XRNode.LeftHand, headPos + y * new Vector3(-.24f, -.38f, .3f), y * Quaternion.Euler(25, 0, 0)); }
            else sim.SetControllerPose(XRNode.LeftHand, leftPos, leftRot);
            sim.SetControllerPose(XRNode.RightHand, rightPos, rightRot);
        }

        static IEnumerator Wait(float seconds) { float end = Time.realtimeSinceStartup + seconds; while (Time.realtimeSinceStartup < end) yield return null; }

        IEnumerator Shots(string name)
        {
            yield return new WaitForEndOfFrame();
            var grab = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
            grab.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0, false); grab.Apply();
            File.WriteAllBytes(Path.Combine(output, name + "-visor.png"), RuntimeCapture.EncodePng(grab));
            Destroy(grab);
            var body = Rig.Hands != null ? Rig.Hands.Body : null;
            if (body == null) { log.Add("FAIL " + name + ": no learner body"); yield break; }
            var centre = body.transform.position + Vector3.up * .7f;
            var patient = Rig.Visuals.ChestRestPosition;
            var across = Vector3.Cross(Vector3.up, Flat(patient - centre));
            var mid = Vector3.Lerp(centre, patient, .35f);
            Outside(mid + across * 2.3f + Vector3.up * .5f, mid, name + "-lado.png");
            Outside(centre - Flat(patient - centre) * 1.9f + across * .9f + Vector3.up * 1.2f, mid, name + "-detras.png");
            if (focus != null)
            {
                var fp = focus.position; var back = Flat(headPos - fp);
                Outside(fp + back * .06f + Vector3.up * .34f + Vector3.Cross(Vector3.up, back) * .16f, fp, name + "-mano.png");
            }
            Measure(name, body);
        }

        void Outside(Vector3 position, Vector3 target, string file)
        {
            outside.transform.SetPositionAndRotation(position, Quaternion.LookRotation(target - position, Vector3.up));
            RuntimeCapture.Save(outside, Path.Combine(output, file), 1280, 900);
        }

        void Measure(string name, RescuerBody body)
        {
            int inside = 0; string insideBones = "";
            foreach (var bone in body.Skin.bones)
            {
                if (bone == null || !(bone.name.Contains("UpperArm") || bone.name.Contains("Forearm") || bone.name.Contains("Clavicle"))) continue;
                if (Rig.Visuals.IsPatientContact(bone.position, 0)) { inside++; insideBones += bone.name + " "; }
            }
            var eye = sim.View.transform;
            float floor = sim.Origin.transform.position.y;
            var ghost = FindFirstObjectByType<EmergencyVR.UI.GuideGhostHand>();
            log.Add("info " + name + ": ghost hand " + (ghost != null && ghost.Visible ? "VISIBLE (" + ghost.Showing + ")" : "hidden") + ", wrist menu " + (flow.WristPanelShown ? "SHOWN" : "hidden") + (flow.InterfaceCanvas != null && flow.InterfaceCanvas.enabled ? "" : " (interface off for the shot)"));
            log.Add("info " + name + ": eye=" + (eye.position.y - floor).ToString("0.00") + " pitch=" + eye.eulerAngles.x.ToString("0") + " reachGap=" + body.LastReachGap.ToString("0.000") +
                " elbowsBelowEye=" + (eye.position.y - body.ElbowPosition(0).y).ToString("0.00") + "/" + (eye.position.y - body.ElbowPosition(1).y).ToString("0.00") +
                " armBonesInsidePatient=" + inside + (inside > 0 ? " (" + insideBones.Trim() + ")" : ""));
        }
    }
}
