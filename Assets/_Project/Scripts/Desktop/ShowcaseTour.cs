using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EmergencyVR.Medical;
using EmergencyVR.Medical.Interaction;
using EmergencyVR.UI;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace EmergencyVR.Desktop
{
    /// <summary>
    /// Visual review of the whole release in a real desktop player (-vital-showcase-tour &lt;dir&gt;): every
    /// environment and case from the doctor's viewpoint, then the examination kit, each instrument working on the
    /// patient and the cardiac arrest protocol (witness fetching the AED, shocks, 2-minute CPR cycles, recovery,
    /// paramedics) with -vital-showcase-only kit or paro. It only drives public entry points that the learner's input also
    /// reaches, so the pictures show what the product does. Normal launches never install it.
    /// </summary>
    [DefaultExecutionOrder(1000)]
    public sealed class ShowcaseTour : MonoBehaviour
    {
        const string Flag = "-vital-showcase-tour";
        const string RecordFlag = "-vital-record";
        // Recording mode (-vital-record <dir>): one JPG per frame at a fixed 30 fps, a game-time clock and a smooth camera.
        static bool recording; static float clock;
        string segment, segmentDir, recordRoot, nextSegment; int segmentFrame; Texture2D grab;
        readonly List<string> marks = new List<string>(); readonly List<string> segmentsDone = new List<string>();
        Vector3 smoothPos, smoothVel, naturalPos; Quaternion smoothRot, naturalRot; bool smoothSnap, smoothApplied;
        string output;
        TrainingExperience flow;
        DesktopDemoController desktop;
        readonly List<string> log = new List<string>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Install()
        {
            if (!System.Environment.GetCommandLineArgs().Contains(Flag)) return;
            SceneManager.sceneLoaded -= Loaded; SceneManager.sceneLoaded += Loaded;
        }
        static void Loaded(Scene scene, LoadSceneMode mode)
        {
            if (scene.name == "TrainingRoom" && FindFirstObjectByType<ShowcaseTour>() == null)
                new GameObject("VITAL showcase tour").AddComponent<ShowcaseTour>();
        }

        IEnumerator Start()
        {
            Application.runInBackground = true;
            var args = System.Environment.GetCommandLineArgs(); int index = Array.IndexOf(args, Flag);
            output = index >= 0 && index + 1 < args.Length && !args[index + 1].StartsWith("-") ? args[index + 1] : Path.Combine(Application.persistentDataPath, "ShowcaseTour");
            Directory.CreateDirectory(output);
            recordRoot = Argument(args, RecordFlag);
            if (recordRoot != null && !recordRoot.StartsWith("-"))
            {
                recording = true; Time.captureFramerate = 30; QualitySettings.vSyncCount = 0;
                Directory.CreateDirectory(Path.Combine(recordRoot, "frames")); StartCoroutine(Recorder());
            }
            yield return null; yield return null; yield return null;
            flow = FindFirstObjectByType<TrainingExperience>(); desktop = FindFirstObjectByType<DesktopDemoController>();
            bool ok = flow != null && desktop != null;
            if (!ok) log.Add("FAIL setup: the desktop experience was not found.");
            else
            {
                string only = Argument(args, "-vital-showcase-only");
                if (recording)
                {
                    if (only == null || only == "calle") yield return Guarded("rec street-dizziness", RecStreet());
                    if (only == null || only == "kit") yield return Guarded("rec kit", RecKit());
                    if (only == null || only == "paro") yield return Guarded("rec protocol", RecProtocol());
                    if (only == null || only == "cancha") yield return Guarded("rec arrest-witnessed", RecFetch("arrest-witnessed", "cancha", "e-cancha"));
                    if (only == null || only == "acera") yield return Guarded("rec street-arrest", RecFetch("street-arrest", "calle", "f-acera"));
                    if (only == null || only == "atragantamiento") yield return Guarded("rec gym-choking", RecChoking("gym-choking", "g-atragantamiento"));
                }
                else if (only == null || only == "overview")
                    foreach (var entry in flow.Review.Catalog.entries.Where(e => e.medical != null).ToArray())
                        yield return Guarded("overview " + entry.medical.id, Overview(entry.medical.id));
                if (!recording && (only == null || only == "kit"))
                    yield return Guarded("instruments gym-arrest", Instruments("gym-arrest", "arrest"));
                if (!recording && (only == null || only == "kit" || only == "paro"))
                {
                    yield return Guarded("protocol gym-arrest", Protocol("gym-arrest"));
                    yield return Guarded("bystanders arrest-witnessed", Bystanders("arrest-witnessed", "cancha"));
                    yield return Guarded("bystanders street-arrest", Bystanders("street-arrest", "calle"));
                }
                if (!recording && (only == null || only == "kit"))
                    yield return Guarded("instruments daniel", Instruments("review-hypotension-v2", "daniel"));
            }
            bool failed = log.Any(line => line.StartsWith("FAIL"));
            if (recording) File.WriteAllText(Path.Combine(recordRoot, "marks.txt"), string.Join("\n", marks) + "\n#\n" + string.Join("\n", segmentsDone));
            File.WriteAllText(Path.Combine(output, "result.txt"), (failed ? "FAIL\n" : "PASS\n") + string.Join("\n", log));
            Debug.Log("VITAL_SHOWCASE_TOUR " + (failed ? "FAIL" : "PASS"));
            Application.Quit(failed ? 1 : 0);
        }

        static string Argument(string[] args, string name)
        {
            int index = Array.IndexOf(args, name);
            return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
        }

        // One broken step must not hide the rest of the review: record it and carry on.
        IEnumerator Guarded(string name, IEnumerator steps)
        {
            // Nested steps are run here, not handed to Unity, so that their exceptions are caught too.
            var stack = new Stack<IEnumerator>(); stack.Push(steps); bool failed = false;
            while (stack.Count > 0)
            {
                object next = null; bool more;
                try { more = stack.Peek().MoveNext(); if (more) next = stack.Peek().Current; }
                catch (Exception error) { log.Add("FAIL " + name + ": " + error); Debug.LogException(error); failed = true; break; }
                if (!more) { stack.Pop(); continue; }
                if (next is IEnumerator nested) { stack.Push(nested); continue; }
                yield return next;
            }
            EndSegment();
            if (!failed) log.Add("ok " + name);
            if (flow.Review.Manager.IsRunning) { try { flow.FinishTraining(); } catch (Exception error) { log.Add("FAIL finish " + name + ": " + error.Message); } }
            yield return Wait(.3f);
        }

        MedicalProcedureRig Rig => flow.Review.Procedures;
        Vector3 Chest => Rig.Visuals.ChestAnchor.position;

        IEnumerator Begin(string id)
        {
            int index = Array.FindIndex(flow.Review.Catalog.entries, e => e.medical?.id == id);
            if (index < 0) throw new InvalidOperationException("Case not in the catalogue: " + id);
            Rig.TrainingMode = true;
            flow.Prepare(index); yield return null;
            flow.BeginTraining(); yield return Wait(2f);
            desktop.Body.enabled = false;
            if (recording)
            {
                flow.InterfaceCanvas.enabled = false;
                if (nextSegment != null) { StartSegment(nextSegment); nextSegment = null; }
            }
        }

        IEnumerator Overview(string id)
        {
            yield return Begin(id);
            // The doctor's own first view, with and without the interface.
            yield return Capture(id + "-1-start", false);
            yield return Capture(id + "-2-start-interface", true);
            // A wider view from behind the doctor's position, standing.
            var eye = desktop.View.transform.position; var chest = Chest;
            var back = Vector3.ProjectOnPlane(eye - chest, Vector3.up);
            back = back.sqrMagnitude < .01f ? Vector3.back : back.normalized;
            View(chest + back * 2.6f + Vector3.up * (1.62f - chest.y) + Vector3.Cross(Vector3.up, back) * .9f, chest + Vector3.up * .2f);
            yield return Wait(.4f); yield return Capture(id + "-3-wide", false);
            // Close on the patient.
            View(chest + back * .95f + Vector3.up * .75f, chest);
            yield return Wait(.4f); yield return Capture(id + "-4-patient", false);
        }

        MedicalPhysicalTool Tool(MedicalToolKind kind) =>
            Rig.GetComponentsInChildren<MedicalPhysicalTool>(true).FirstOrDefault(t => t.Kind == kind && t.gameObject.activeInHierarchy);

        IEnumerator Instruments(string id, string prefix)
        {
            yield return Begin(id);
            var kit = Rig.transform.Find("Portable medical tools");
            if (kit != null)
            {
                View(kit.TransformPoint(new Vector3(.12f, .62f, -.72f)), kit.TransformPoint(new Vector3(.12f, .04f, .02f)));
                yield return Wait(.5f); yield return Capture(prefix + "-kit", false);
                View(kit.TransformPoint(new Vector3(.2f, .3f, -.28f)), kit.TransformPoint(new Vector3(.2f, .03f, .08f)));
                yield return Wait(.3f); yield return Capture(prefix + "-kit-close", false);
            }
            foreach (var kind in new[] { MedicalToolKind.BloodPressure, MedicalToolKind.Oximeter, MedicalToolKind.Glucose })
            {
                var tool = Tool(kind);
                if (tool == null || tool.PlacementTarget == null) { log.Add("skip " + prefix + " " + kind + ": not available in this case"); continue; }
                var target = tool.PlacementTarget.position;
                tool.OnGrabbed(); tool.transform.position = target;
                bool attached = tool.OnReleased();
                if (!attached) { log.Add("FAIL " + prefix + " " + kind + ": did not attach (" + Rig.Hint + ")"); continue; }
                var chest = Chest;
                var side = Vector3.ProjectOnPlane(target - chest, Vector3.up);
                side = side.sqrMagnitude < .001f ? Vector3.right : side.normalized;
                yield return Wait(.9f);
                var focus = Vector3.Lerp(target, tool.transform.position, .5f);
                View(focus + side * .55f + Vector3.up * .5f, focus);
                yield return Wait(.2f); yield return Capture(prefix + "-" + kind + "-1-measuring", false);
                yield return Wait((float)Rig.Settings.readingDelaySeconds + .6f);
                yield return Capture(prefix + "-" + kind + "-2-result", false);
                View(tool.transform.position + side * .2f + Vector3.up * .28f, tool.transform.position);
                yield return Wait(.3f); yield return Capture(prefix + "-" + kind + "-3-device", false);
                if (kind == MedicalToolKind.BloodPressure)
                {
                    View(target + side * .4f + Vector3.up * .32f, target - Vector3.up * .08f);
                    yield return Wait(.3f); yield return Capture(prefix + "-" + kind + "-4-cuff", false);
                }
                yield return Wait(4.2f);   // let the observation bubble fade before the next instrument
            }
        }

        // ---------------------------------------------------------------- cardiac arrest protocol

        CardiacArrestScene Arrest => Rig.Arrest;
        float compressionPhase;

        /// <summary>One frame of chest compressions as the Windows input feeds them (~110/min, 5.5 cm).</summary>
        void Compress()
        {
            compressionPhase += Time.deltaTime;
            float depth = .055f * Mathf.Max(0, Mathf.Sin(compressionPhase * Mathf.PI * 2 * 110 / 60f));
            Rig.CPR.Feed(depth, .005f, 3f, true, "SHOWCASE");
        }

        /// <summary>Keeps compressing until <paramref name="done"/> holds (or the timeout), then lifts the hands.</summary>
        IEnumerator CompressUntil(Func<bool> done, float timeout, string what)
        {
            float end = Now + timeout;
            while (!done() && Now < end) { if (Rig.CPR.CanCompress && !Rig.CPR.DeviceRequiresNoContact) Compress(); else Rig.CPR.ReleaseContact(); yield return null; }
            Rig.CPR.ReleaseContact();
            if (!done()) throw new InvalidOperationException("Timed out waiting for " + what);
        }

        IEnumerator WaitUntil(Func<bool> done, float timeout, string what)
        {
            float end = Now + timeout;
            while (!done() && Now < end) yield return null;
            if (!done()) throw new InvalidOperationException("Timed out waiting for " + what);
        }

        void Learner()
        {
            desktop.ReturnToPatient(); desktop.Body.enabled = false; desktop.SetKneeling(true, true);
            Physics.SyncTransforms();
            if (recording && lockedView) ViewNow(lockedEye, lockedTarget);
            else if (recording) { learnerEye0 = desktop.View.transform.position; wantHands = true; }
        }

        string RuleId(string action, int occurrence = 0) =>
            flow.Review.Manager.MedicalDefinition.actions.Where(a => a.action == action && a.kind == "required").Skip(occurrence).First().id;

        /// <summary>Calls 112 and asks the witness for the AED, then follows the witness to the storage and back.</summary>
        IEnumerator FetchAED(string prefix, bool compress)
        {
            var review = flow.Review;
            Learner();
            learnerEye0 = desktop.View.transform.position;
            if (prefix == "paro") Cap("Se llama al 112 y se pide el DEA a un testigo");
            yield return Wait(.6f);
            review.Submit("CheckSceneSafety"); review.Submit("CheckResponsiveness");
            Tool(MedicalToolKind.Phone).Use();
            yield return Wait(.4f); yield return Capture(prefix + "-01-112-hint", true);
            review.Submit("CheckBreathing");
            string reply = null;
            if (Arrest == null || !Arrest.CanRequestAED) throw new InvalidOperationException("The witness cannot be asked for the AED.");
            if (recording && prefix == "paro") yield return AskShot();   // the on-screen button "Pedir a ... que traiga el DEA" over the witness
            review.Submit(RuleId("BringAED"));   // the same path as the panel button
            reply = Rig.HandsOn.LastObservation;
            log.Add("info " + prefix + " request: " + reply + " | witness=" + Arrest.WitnessName + " stage=" + Arrest.Stage);
            if (Arrest.Stage != CardiacArrestScene.ErrandStage.ToStorage) throw new InvalidOperationException("The witness did not leave for the AED.");
            if (prefix == "paro") Cap("El testigo trae el DEA y lo deja junto al paciente");
            yield return Wait(.5f); yield return Capture(prefix + "-02-request", true);
            Func<bool> atStorage = () => Arrest.Stage == CardiacArrestScene.ErrandStage.PickUp && Rig.GetComponentsInChildren<MedicalPhysicalTool>().First(t => t.Kind == MedicalToolKind.AED).IsCarried;
            if (recording && prefix == "paro") ErrandWide();
            Spd(WalkSpeed);
            if (compress) yield return CompressUntil(atStorage, 40, "witness at the AED storage");
            else yield return WaitUntil(atStorage, 40, "witness at the AED storage");
            var aed = Tool(MedicalToolKind.AED);
            var witness = Arrest.Witness.transform;
            var toChest = Vector3.ProjectOnPlane(Chest - witness.position, Vector3.up).normalized;
            View(OnLearnerSide(witness.position + toChest * 1.9f + Vector3.Cross(Vector3.up, toChest) * .6f + Vector3.up * 1.5f), witness.position + Vector3.up * .9f);
            Spd(1f);
            yield return Wait(.05f); yield return Capture(prefix + "-03-witness-takes-aed", false);
            Spd(WalkSpeed);
            yield return WaitUntil(() => Arrest.Stage == CardiacArrestScene.ErrandStage.ToPatient, 10, "witness walking back");
            yield return Wait(1.1f);
            var eye = Chest + Vector3.ProjectOnPlane(witness.position - Chest, Vector3.up).normalized * -1.6f + Vector3.up * 1.4f;
            View(OnLearnerSide(eye), witness.position + Vector3.up * .8f);
            Spd(1f);
            yield return Wait(.05f); yield return Capture(prefix + "-04-witness-carries-aed", false);
            Learner();
            Func<bool> delivered = () => Arrest.AedDelivered;
            if (compress) yield return CompressUntil(delivered, 40, "AED set down");
            else yield return WaitUntil(delivered, 40, "AED set down");
            yield return Wait(.3f);
            var learnerEye = desktop.View.transform.position;
            yield return Capture(prefix + "-05-aed-arrives-learner-view", false);
            // Numbers behind the picture: the AED rests on the floor, ~0.5 m from the chest, on the learner's side.
            var fp = PatientFootprint.Of(Rig.Visuals);
            float sole = aed.transform.position.y - MedicalPhysicalTool.AEDSoleOffset;
            float fromBody = fp.Distance(aed.transform.position), fromChest = Vector3.Distance(PatientFootprint.Flat(aed.transform.position), fp.Chest);
            bool learnerSide = fp.SideOf(aed.transform.position) == fp.SideOf(learnerEye);
            log.Add("info " + prefix + " AED set down: sole=" + sole.ToString("0.000") + " surface=" + aed.RestSurfaceY.ToString("0.000") +
                " fromChest=" + fromChest.ToString("0.00") + " fromBodyAxis=" + fromBody.ToString("0.00") + " learnerSide=" + learnerSide +
                " upright=" + Vector3.Angle(aed.transform.up, Vector3.up).ToString("0") + "deg BringAED=" + flow.Review.Manager.MedicalSession.Completed.Contains("BringAED"));
            if (Mathf.Abs(sole - aed.RestSurfaceY) > .01f || aed.RestSurfaceY > .05f || fromChest < .3f || fromChest > .9f || !learnerSide)
                log.Add("FAIL " + prefix + ": AED not resting on the floor beside the patient on the learner's side");
            var side = Vector3.ProjectOnPlane(aed.transform.position - Chest, Vector3.up).normalized;
            View(aed.transform.position + side * .75f + Vector3.up * .85f - Vector3.ProjectOnPlane(Rig.Visuals.Rig.head.position - Chest, Vector3.up).normalized * .35f, Vector3.Lerp(aed.transform.position, Chest, .35f));
            yield return Wait(.1f); yield return Capture(prefix + "-06-aed-on-floor", false);
        }

        /// <summary>The scene puts the AED on the side the camera is on when the witness arrives: keep that camera on the learner's side of the patient.</summary>
        Vector3 OnLearnerSide(Vector3 eye)
        {
            var fp = PatientFootprint.Of(Rig.Visuals);
            if (fp.SideOf(eye) == fp.SideOf(learnerEye0)) return eye;
            var lateral = Vector3.ProjectOnPlane(fp.Lateral, Vector3.up).normalized;
            return eye - 2f * Vector3.Dot(eye - fp.Chest, lateral) * lateral;
        }

        IEnumerator Protocol(string id)
        {
            yield return Begin(id);
            var review = flow.Review; var aed = Rig.AED; var session = review.Manager.MedicalSession;
            yield return FetchAED("paro", true);
            Learner();
            // Open, power, pads: the pads come out of the AED once it is open.
            aed.Use(); yield return Wait(.8f); aed.Use(); yield return Wait(.6f);
            var pads = new[] { MedicalToolKind.RightPad, MedicalToolKind.LeftPad };
            View(aed.Device.position + Vector3.ProjectOnPlane(aed.Device.position - Chest, Vector3.up).normalized * .55f + Vector3.up * .6f, aed.Device.position);
            Cap("Se abre el DEA y se colocan los parches");
            yield return Wait(.2f); yield return Capture("paro-07-aed-open-pads-out", false);
            if (recording) { Learner(); FirstPerson(Vector3.Lerp(Chest, aed.Device.position, .6f)); }
            foreach (var kind in pads)
            {
                var pad = Tool(kind);
                pad.OnGrabbed(); pad.Use();
                pad.transform.SetPositionAndRotation(pad.PlacementTarget.position, pad.PlacementTarget.rotation);
                if (!pad.OnReleased()) log.Add("FAIL paro: pad " + kind + " did not attach (" + Rig.Hint + ")");
                yield return Wait(.5f);
            }
            var across = Vector3.ProjectOnPlane(aed.Device.position - Chest, Vector3.up).normalized;
            if (recording) FirstPerson(Vector3.Lerp(Chest, aed.Device.position, .6f));
            else View(Chest + across * 1.25f + Vector3.up * 1.05f, Vector3.Lerp(Chest, aed.Device.position, .5f));
            yield return Wait(.3f); yield return Capture("paro-08-pads-cables", false);
            // First analysis: everyone clear.
            Learner(); aed.Use();
            if (aed.State.Phase != AEDPhase.Analysing) log.Add("FAIL paro: first analysis did not start (" + Rig.Hint + ")");
            Cap("Análisis del ritmo: nadie toca al paciente");
            yield return Wait(.6f);
            View(Chest - across * 2.4f + Vector3.up * 1.7f, Chest);
            yield return Capture("paro-09-analysing-clear", false);
            yield return WaitUntil(() => aed.State.Phase == AEDPhase.ShockAdvised, 8, "shock advised");
            // A shock with someone touching the patient is refused.
            Rig.CPR.SetProximityContact(true); aed.Use(); Rig.CPR.SetProximityContact(false);
            log.Add((aed.State.Shocks == 0 && aed.State.Phase == AEDPhase.ShockAdvised ? "ok" : "FAIL") + " paro: shock refused while touching (" + aed.Display.text.Replace("\n", " ") + ")");
            View(aed.Device.position + aed.Device.TransformDirection(new Vector3(0, .34f, -.36f)), aed.Device.position);
            yield return Wait(.3f); yield return Capture("paro-10-shock-advised", false);
            Cap("Protocolo real: descarga, 2 min de RCP, nuevo análisis");
            aed.Use();
            if (aed.State.Shocks != 1) log.Add("FAIL paro: first shock not delivered");
            yield return Wait(.15f); yield return Capture("paro-11-shock-delivered", false);
            // Two minutes of CPR (guided practice: the case clock runs x4 while compressing), counted on the AED.
            Learner();
            Spd(CprSpeed);
            yield return CompressUntil(() => aed.SecondsToNextAnalysis > 0 && aed.SecondsToNextAnalysis < 75, 40, "first CPR interval");
            Spd(1f);
            if (recording) FirstPerson(Vector3.Lerp(Chest, aed.Device.position, .55f));
            else View(Chest + Vector3.up * .95f - across * .45f + Vector3.ProjectOnPlane(Rig.Visuals.Rig.head.position - Chest, Vector3.up).normalized * -.25f, Vector3.Lerp(Chest, aed.Device.position, .55f));
            for (int i = 0; i < 4; i++) { Compress(); yield return null; }
            yield return Capture("paro-12-cpr-countdown", false);
            log.Add("info paro: countdown " + aed.Display.text.Replace("\n", " ") + " accelerated=" + aed.ClockAccelerated + " t=" + session.Elapsed.ToString("0"));
            Learner();
            Spd(CprSpeed);
            yield return CompressUntil(() => aed.RequiresNoContact, 60, "second analysis");
            Spd(1f);
            yield return WaitUntil(() => aed.State.Phase == AEDPhase.Analysing, 8, "second analysis start");
            View(Chest - across * 2.4f + Vector3.up * 1.7f, Chest);
            yield return Wait(.3f); yield return Capture("paro-13-second-analysis", false);
            yield return WaitUntil(() => aed.State.Phase == AEDPhase.ShockAdvised, 8, "second shock advised");
            aed.Use();
            log.Add((aed.State.Shocks == 2 ? "ok" : "FAIL") + " paro: second shock t=" + session.Elapsed.ToString("0") + " completed=" + session.Completed.Contains("DeliverAEDShock2"));
            Learner();
            Spd(CprSpeed);
            yield return CompressUntil(() => aed.RequiresNoContact, 60, "third analysis");
            Spd(1f);
            yield return WaitUntil(() => aed.State.Phase == AEDPhase.ContinueCPR && aed.Display.text.StartsWith("DESCARGA NO"), 10, "no shock advised");
            View(aed.Device.position + aed.Device.TransformDirection(new Vector3(0, .34f, -.36f)), aed.Device.position);
            yield return Wait(.2f); yield return Capture("paro-14-no-shock", false);
            yield return WaitUntil(() => session.HasFired("rosc"), 10, "ROSC");
            Cap("El paciente recupera la respiración");
            var head = Rig.Visuals.Rig.head.position;
            View(Chest - across * 1.5f + Vector3.up * 1.2f + Vector3.ProjectOnPlane(head - Chest, Vector3.up).normalized * .4f, Vector3.Lerp(Chest, head, .4f));
            yield return Wait(1.2f); yield return Capture("paro-15-rosc-gasp", false);
            var p = session.Patient;
            log.Add("info paro: ROSC t=" + session.Elapsed.ToString("0") + " " + p.consciousness + "/" + p.respiration + "/" + p.circulation + " FC " + p.heartRate + " TA " + p.systolic + "/" + p.diastolic + " SpO2 " + p.spo2 + " gasp=" + Rig.Visuals.RecoveryGasp + " flags=" + string.Join(",", p.flags));
            if (p.respiration != "normal" || p.circulation != "normal") log.Add("FAIL paro: ROSC did not change the patient during the attempt");
            View(head + Vector3.up * .55f - across * .55f, head);
            yield return Wait(.6f); yield return Capture("paro-16-rosc-face", false);
            Learner();
            yield return Wait(.5f);
            Cap("Posición lateral de seguridad");
            if (recording) LogPosture("before");
            review.Submit("Reassess"); yield return Wait(.3f); review.Submit("RecoveryPosition");
            yield return Wait(2.2f);
            if (recording)
            {
                // Floor-level plane from the side: the body can be seen resting (or not) on the floor.
                LogPosture("recovery");
                var fpr = PatientFootprint.Of(Rig.Visuals); float near = fpr.SideOf(learnerEye0);
                // Candidate planes, each one marked so the edit can drop the ones that show the body hovering.
                Spd(1f); View(fpr.Chest + fpr.HeadAxis * 2.3f + fpr.Lateral * near * 1.2f + Vector3.up * .85f, fpr.Chest + Vector3.up * .1f);
                yield return Hold(2.4f, false);
                Spd(1f); View(fpr.Chest + fpr.Lateral * near * 1.7f + fpr.HeadAxis * .9f + Vector3.up * 1.6f, fpr.Chest + Vector3.up * .05f);
                yield return Hold(2.4f, false);
                Spd(1f); View(fpr.Chest - fpr.Lateral * near * 2.6f + Vector3.up * .95f, fpr.Chest + Vector3.up * .15f);
                yield return Hold(2.4f, false);
                yield return Capture("paro-18-recovery-position-ui", true);
                Spd(1f);
                LogPosture("recovery-late");
            }
            else
            {
                LogPosture("recovery");
                View(Chest - across * 1.7f + Vector3.up * 1.4f, Chest);
                yield return Capture("paro-17-recovery-position", false);
                // Check planes for the side-lying posture: grazing side, overhead and from the feet (screenshots only).
                var fp = PatientFootprint.Of(Rig.Visuals); float side = fp.SideOf(learnerEye0);
                View(fp.Chest + fp.Lateral * side * 1.6f + Vector3.up * .35f, fp.Chest + Vector3.up * .1f);
                yield return Wait(.4f); yield return Capture("paro-17-recovery-position-rasante", false);
                View(fp.Chest + Vector3.up * 2.4f + fp.Lateral * .01f, fp.Chest);
                yield return Wait(.4f); yield return Capture("paro-17-recovery-position-cenital", false);
                View(fp.Chest - fp.HeadAxis * 2.2f + Vector3.up * .7f, fp.Chest + Vector3.up * .1f);
                yield return Wait(.4f); yield return Capture("paro-17-recovery-position-pies", false);
                View(fp.Chest + fp.HeadAxis * 1.8f + Vector3.up * .6f, fp.Chest + Vector3.up * .1f);
                yield return Wait(.4f); yield return Capture("paro-17-recovery-position-cabeza", false);
                LogPosture("recovery-late");
                yield return Capture("paro-18-recovery-position-ui", true);
            }
            Learner();
            Spd(WalkSpeed);
            yield return WaitUntil(() => session.HasFired("ems-arrival"), 60, "ambulance arrival");
            Spd(1f); Cap("Llegan los sanitarios: relevo");
            log.Add("info paro: ambulance t=" + session.Elapsed.ToString("0"));
            yield return Wait(1.5f);
            View(Chest - across * 2.6f + Vector3.up * 1.8f, Chest);
            yield return Capture("paro-19-paramedics-walk-in", false);
            yield return WaitUntil(() => Arrest.CanHandover, 30, "paramedics beside the patient");
            yield return Wait(.6f);
            yield return Capture("paro-20-paramedics-arrived", false);
            review.Submit(RuleId("Handover"));
            yield return Wait(recording ? 2f : 3.5f);
            yield return Capture("paro-21-handover", true);
            EndSegment();
            flow.FinishTraining(); yield return Wait(.5f);
            var result = review.Manager.MedicalResult;
            log.Add((result != null && result.outcome == "ROSC" ? "ok" : "FAIL") + " paro: outcome=" + result?.outcome + " score=" + result?.scorePercent.ToString("0") +
                " shocks=" + result?.procedures?.shocks + " compressions=" + result?.procedures?.cpr.compressions + " t=" + result?.durationSeconds.ToString("0") +
                " omitted=" + string.Join(",", result?.omittedActions ?? Array.Empty<string>()) + " errors=" + string.Join(",", result?.incorrectActions ?? Array.Empty<string>()));
            yield return Capture("paro-22-results", true);
        }

        /// <summary>The witness errand and the ambulance crew in another environment (football, street).</summary>
        IEnumerator Bystanders(string id, string prefix)
        {
            yield return Begin(id);
            yield return FetchAED(prefix, false);
            var aed = Rig.AED; aed.Use(); yield return Wait(.6f); aed.Use(); yield return Wait(.6f);
            var across = Vector3.ProjectOnPlane(aed.Device.position - Chest, Vector3.up).normalized;
            View(Chest + across * 1.3f + Vector3.up * 1.1f, Vector3.Lerp(Chest, aed.Device.position, .5f));
            yield return Wait(.2f); yield return Capture(prefix + "-07-aed-open", false);
            // Skip ahead to the ambulance (the case clock, not the protocol): the crew walks in from this environment's access.
            flow.Review.Manager.AdvanceTrainingTime(430);
            yield return WaitUntil(() => flow.Review.Manager.MedicalSession.HasFired("ems-arrival"), 5, "ambulance");
            yield return Wait(2.2f);
            var crew = Arrest.Paramedics;
            if (crew.Count == 2) View(Chest - across * 3f + Vector3.up * 2.2f, Vector3.Lerp(Chest, crew[0].position, .5f) + Vector3.up * .8f);
            yield return Wait(.05f); yield return Capture(prefix + "-08-paramedics-walk-in", false);
            yield return WaitUntil(() => Arrest.CanHandover, 30, "paramedics beside the patient");
            View(Chest - across * 2.4f + Vector3.up * 1.7f, Chest);
            yield return Wait(.6f); yield return Capture(prefix + "-09-paramedics-arrived", false);
        }

        // ---------------------------------------------------------------- recording

        const float WalkSpeed = 2f, CprSpeed = 4f;
        Vector3 learnerEye0; string currentCap = "";
        bool wantHands = true, handsHidden; ProcedureHandAnimator handsRef; Renderer[] handRenderers;

        /// <summary>First person: the eyes of the kneeling doctor, looking at a point (the hands may show).</summary>
        void FirstPerson(Vector3 target) { View(learnerEye0, target); wantHands = true; }

        /// <summary>The doctor's hands are first-person props: they show only while the picture sits at the doctor's own eyes.</summary>
        void ApplyHands()
        {
            var hands = flow?.Review?.Procedures?.Hands; if (hands == null) return;
            if (hands != handsRef) { handsRef = hands; handsHidden = false; handRenderers = null; }
            bool show = wantHands && Vector3.Distance(smoothPos, naturalPos) < .15f;
            if (handRenderers == null || Time.frameCount % 20 == 0) handRenderers = hands.GetComponentsInChildren<Renderer>(true).Where(r => r.name != "Expelled training obstruction").ToArray();   // the obstruction that leaves the mouth is a scene prop, not part of the doctor's hands
            if (!show && !handsHidden) { foreach (var r in handRenderers) if (r != null) r.enabled = false; handsHidden = true; }
            else if (show && handsHidden) { foreach (var r in handRenderers) if (r != null) r.enabled = true; handsHidden = false; }
            else if (!show) foreach (var r in handRenderers) if (r != null) r.enabled = false;
        }

        static void PointerAt(Vector2 position)
        {
            var mouse = UnityEngine.InputSystem.Mouse.current; if (mouse == null) return;
            mouse.WarpCursorPosition(position); UnityEngine.InputSystem.LowLevel.InputState.Change(mouse.position, position);
        }

        /// <summary>Aims at the witness so that the game's own prompt (the button to ask for the AED) shows on screen.</summary>
        IEnumerator AskShot()
        {
            var ask = Arrest.WitnessAskPoint(); if (ask == null) yield break;
            var a = ask.Value; var away = Vector3.ProjectOnPlane(learnerEye0 - a, Vector3.up);
            float dist = Mathf.Min(2.4f, away.magnitude); away = away.sqrMagnitude < .01f ? Vector3.back : away.normalized;
            if (away.magnitude > 0 && Vector3.Distance(learnerEye0, a) < 3.6f) FirstPerson(a);
            else View(new Vector3(a.x, 1.45f, a.z) + away * dist, a);
            // The prompt follows the pointer: park it in the middle of the picture, where the plane is aimed.
            PointerAt(new Vector2(Screen.width / 2f, Screen.height / 2f));
            yield return Hold(2.8f, false);
            PointerAt(new Vector2(3, 3));   // corner: no other zone prompt gets in the picture
        }

        /// <summary>A high, wide plane that takes in the patient and the place the witness is going to.</summary>
        void ErrandWide()
        {
            var storage = Tool(MedicalToolKind.AED).StoragePose.position; var chest = Chest;
            var mid = (chest + storage) * .5f; float span = Vector3.ProjectOnPlane(storage - chest, Vector3.up).magnitude;
            var side = Vector3.ProjectOnPlane(learnerEye0 - mid, Vector3.up); float reach = side.magnitude;
            side = side.sqrMagnitude < .01f ? Vector3.back : side.normalized;
            float r = Mathf.Min(span * .55f + 2.2f, reach + 1f);
            View(new Vector3(mid.x, 2f + span * .12f, mid.z) + side * r, mid + Vector3.up * .4f);
        }

        void Update() { if (recording) clock += 1f / 30f; }

        /// <summary>The picture is eased towards the pose the tour sets, so planes never jump inside a segment.</summary>
        void LateUpdate()
        {
            if (!recording || desktop == null || segment == null) return;
            var t = desktop.View.transform; naturalPos = t.position; naturalRot = t.rotation;
            if (smoothSnap) { smoothPos = naturalPos; smoothRot = naturalRot; smoothVel = Vector3.zero; smoothSnap = false; }
            else
            {
                smoothPos = Vector3.SmoothDamp(smoothPos, naturalPos, ref smoothVel, .5f, float.MaxValue, Time.deltaTime);
                smoothRot = Quaternion.Slerp(smoothRot, naturalRot, 1 - Mathf.Exp(-Time.deltaTime / .25f));
            }
            t.SetPositionAndRotation(smoothPos, smoothRot); smoothApplied = true;
            ApplyHands();
        }

        IEnumerator Recorder()
        {
            var end = new WaitForEndOfFrame();
            while (true)
            {
                yield return end;
                if (segment != null)
                {
                    int w = Screen.width, h = Screen.height;
                    if (grab == null || grab.width != w || grab.height != h) grab = new Texture2D(w, h, TextureFormat.RGB24, false);
                    grab.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
                    File.WriteAllBytes(Path.Combine(segmentDir, (++segmentFrame).ToString("00000") + ".jpg"), grab.EncodeToJPG(95));
                }
                if (smoothApplied && desktop != null) { desktop.View.transform.SetPositionAndRotation(naturalPos, naturalRot); smoothApplied = false; }
            }
        }

        void StartSegment(string name)
        {
            EndSegment();
            segment = name; segmentFrame = 0; segmentDir = Path.Combine(recordRoot, "frames", name);
            Directory.CreateDirectory(segmentDir); smoothSnap = true; PointerAt(new Vector2(3, 3)); lockedView = false;
            log.Add("info recording " + name + " at " + Screen.width + "x" + Screen.height);
        }

        void EndSegment()
        {
            if (segment == null) return;
            segmentsDone.Add(segment + "|" + segmentFrame); segment = null;
        }

        /// <summary>Caption from the next frame on (empty text clears it), written to marks.txt for the editing step.</summary>
        void Cap(string text) { currentCap = text; if (recording && segment != null) marks.Add("C|" + segment + "|" + segmentFrame + "|" + text); }
        /// <summary>Playback speed of the footage from the next frame on (long waits are sped up in the edit).</summary>
        void Spd(float factor) { if (recording && segment != null) marks.Add("X|" + segment + "|" + segmentFrame + "|" + factor.ToString(System.Globalization.CultureInfo.InvariantCulture)); }

        static float HoldFor(string name)
        {
            if (!name.StartsWith("paro")) return 1.4f;
            switch (name.Substring(5, 2))
            {
                case "01": return 1.6f; case "02": return 2f; case "03": case "04": return 1.6f; case "05": return 1.2f; case "06": return 2.2f;
                case "07": return 2.4f; case "08": return 2.6f; case "09": return 3f; case "10": return 2.4f; case "11": return 1.8f;
                case "12": return 5f; case "13": return 2.6f; case "14": return 2.4f; case "15": return 2.6f; case "16": return 2f;
                case "17": return 2f; case "18": return 1.8f; case "19": return 2.2f; case "20": return 2f; default: return 2f;
            }
        }

        /// <summary>Lets the camera settle on the current plane for a while (optionally with the interface or still compressing).</summary>
        IEnumerator Hold(float seconds, bool ui, bool compress = false)
        {
            bool previous = flow.InterfaceCanvas.enabled; flow.InterfaceCanvas.enabled = ui;
            string keep = currentCap; if (ui) Cap("");   // the interface fills the bottom of the picture: no caption over it
            float end = Now + seconds;
            while (Now < end)
            {
                if (compress) { if (Rig.CPR.CanCompress && !Rig.CPR.DeviceRequiresNoContact) Compress(); else Rig.CPR.ReleaseContact(); }
                yield return null;
            }
            flow.InterfaceCanvas.enabled = previous;
            if (ui) Cap(keep);
        }

        IEnumerator RecStreet()
        {
            nextSegment = "b-calle";
            yield return Begin("street-dizziness");
            Cap("Calle: texturas reales y cielo urbano");
            var eye = desktop.View.transform.position; var chest = Chest;
            var back = Vector3.ProjectOnPlane(eye - chest, Vector3.up);
            back = back.sqrMagnitude < .01f ? Vector3.back : back.normalized;
            const float duration = 10f; float start = Now;
            while (Now - start < duration)
            {
                float k = Mathf.SmoothStep(0, 1, (Now - start) / duration);
                var dir = Quaternion.AngleAxis(Mathf.Lerp(-32, 32, k), Vector3.up) * back;
                View(chest + dir * 3.1f + Vector3.up * (1.6f - chest.y), chest + Vector3.up * Mathf.Lerp(.7f, .45f, k));
                yield return null;
            }
        }

        IEnumerator RecKit()
        {
            nextSegment = "c-kit";
            yield return Begin("review-hypotension-v2");
            Cap("Kit del médico: tensiómetro, pulsioxímetro y glucómetro reales");
            var kit = Rig.transform.Find("Portable medical tools");
            if (kit != null)
            {
                View(kit.TransformPoint(new Vector3(.12f, .62f, -.72f)), kit.TransformPoint(new Vector3(.12f, .04f, .02f)));
                yield return Hold(1.9f, false);
                View(kit.TransformPoint(new Vector3(.2f, .3f, -.28f)), kit.TransformPoint(new Vector3(.2f, .03f, .08f)));
                yield return Hold(1.7f, false);
            }
            foreach (var kind in new[] { MedicalToolKind.BloodPressure, MedicalToolKind.Oximeter, MedicalToolKind.Glucose })
            {
                var tool = Tool(kind);
                if (tool == null || tool.PlacementTarget == null) { log.Add("skip kit " + kind); continue; }
                var target = tool.PlacementTarget.position;
                tool.OnGrabbed(); tool.transform.position = target;
                if (!tool.OnReleased()) { log.Add("FAIL kit " + kind + ": did not attach (" + Rig.Hint + ")"); continue; }
                var chest = Chest;
                var side = Vector3.ProjectOnPlane(target - chest, Vector3.up);
                side = side.sqrMagnitude < .001f ? Vector3.right : side.normalized;
                var focus = Vector3.Lerp(target, tool.transform.position, .5f);
                View(focus + side * .55f + Vector3.up * .5f, focus);
                yield return Hold(kind == MedicalToolKind.BloodPressure ? 2.2f : 1.4f, false);
                yield return Hold((float)Rig.Settings.readingDelaySeconds + .4f, true);   // the monitor counting
                if (kind == MedicalToolKind.BloodPressure)
                {
                    View(target + side * .4f + Vector3.up * .32f, target - Vector3.up * .08f);
                    yield return Hold(1.5f, false);
                }
                View(tool.transform.position + side * .2f + Vector3.up * .28f, tool.transform.position);
                yield return Hold(1.5f, false);
            }
        }

        IEnumerator RecProtocol()
        {
            nextSegment = "d-paro";
            yield return Protocol("gym-arrest");
        }

        /// <summary>The witness errand alone, in another environment (football pitch, street).</summary>
        IEnumerator RecFetch(string id, string prefix, string seg)
        {
            nextSegment = seg;
            yield return Begin(id);
            string who = Arrest != null && !string.IsNullOrEmpty(Arrest.WitnessName) ? Arrest.WitnessName : "El testigo";
            Cap(prefix == "cancha" ? "Cancha: " + who + " trae el DEA desde el banquillo" : "Calle: " + who + " trae el DEA de la columna de la acera");
            OpenSidePlane();
            yield return FetchAED(prefix, false);
            yield return Hold(2.6f, false);   // the AED down beside the patient, seen from the same plane
            lockedView = false; if (baseFov > 0) desktop.View.fieldOfView = baseFov;
        }

        /// <summary>
        /// Choking recording: the real controller path. The assessment goes through the review session and every gesture is fed to
        /// ChokingInteractionController.FeedHands (the same entry point the desktop drag and the VR grips use); the object leaves
        /// only when the authored clinical timeline resolves the obstruction.
        /// </summary>
        IEnumerator RecChoking(string id, string seg)
        {
            nextSegment = seg;
            yield return Begin(id);
            var review = flow.Review; var choking = Rig.Choking;
            if (choking == null || !choking.IsChokingCase) throw new InvalidOperationException("Not a choking case: " + id);
            // The tour feeds the hands itself: the pointer-driven and controller-driven providers must not cancel its strokes.
            var windowsInput = choking.GetComponent<WindowsChokingInput>(); var vrInput = choking.GetComponent<VRChokingInput>();
            if (windowsInput != null) windowsInput.enabled = false;
            if (vrInput != null) vrInput.enabled = false;
            Cap("Atragantamiento: el paciente no puede hablar ni toser");
            Vector3 Chest0() => Rig.Visuals.ChestRestPosition;
            Vector3 Flat(Vector3 v) { v = Vector3.ProjectOnPlane(v, Vector3.up); return v.sqrMagnitude < .001f ? Vector3.forward : v.normalized; }
            // Establishing plane: from the front and a little aside, the hands at the throat.
            var ant = Flat(choking.Anterior); var side = Vector3.Cross(Vector3.up, ant);
            View(Chest0() + ant * 2.1f + side * .9f + Vector3.up * .35f, Chest0() + Vector3.up * .22f);
            yield return Hold(1.2f, false);
            review.Submit("CheckSceneSafety"); review.Submit("CheckResponsiveness"); review.Submit("CheckBreathing");
            yield return Hold(2.2f, false);
            // Behind the patient, from the learner's shoulder: back, hand and face in profile.
            Cap("5 golpes en la espalda entre los omóplatos");
            if (!choking.CanAct) { Spd(4f); yield return WaitUntil(() => choking.CanAct, 40, "the back blows to become available"); Spd(1f); }
            ant = Flat(choking.Anterior); side = Vector3.Cross(Vector3.up, ant);
            var chest = Chest0();
            View(chest - ant * 1.05f + side * 1.35f + Vector3.up * .6f, chest - ant * .1f + Vector3.up * .05f);
            yield return Hold(.8f, false);
            wantHands = true;
            choking.SetWindowsEngaged(true);
            if (!choking.WindowsEngaged) throw new InvalidOperationException("The back blows cannot be started.");
            yield return ChokingBlock(choking, ChokingInteractionController.BackBlows);
            // The abdominal thrusts become available once the authored prerequisite time has passed.
            if (choking.PendingAction == ChokingInteractionController.AbdominalThrusts)
            {
                Cap("5 compresiones abdominales");
                if (!choking.CanAct) { Spd(4f); yield return WaitUntil(() => choking.CanAct, 40, "the abdominal thrusts to become available"); Spd(1f); }
                ant = Flat(choking.Anterior); side = Vector3.Cross(Vector3.up, ant); chest = Chest0();
                View(chest - ant * 1.05f + side * 1.35f + Vector3.up * .55f, chest + ant * .02f - Vector3.up * .02f);
                wantHands = true;
                choking.SetWindowsEngaged(true);
                yield return ChokingBlock(choking, ChokingInteractionController.AbdominalThrusts);
            }
            log.Add("info choking: back " + choking.BackBlowGestures + " abdominal " + choking.AbdominalGestures + " pending " + (choking.PendingAction ?? "none"));
            // The object comes out when the clinical timeline says so; the picture waits for it.
            ant = Flat(choking.Anterior); side = Vector3.Cross(Vector3.up, ant); chest = Chest0();
            { var chin = Rig.Visuals.ChinAnchor.position; View(chin + ant * .85f + side * .5f + Vector3.up * .02f, chin + ant * .22f - Vector3.up * .1f); }
            if (!choking.ObjectExpelled) { Spd(4f); yield return WaitUntil(() => choking.ObjectExpelled, 40, "the object to be expelled"); Spd(1f); }
            Cap("El objeto sale: se reevalúa al paciente");
            var flying = choking.transform.Find("Expelled training obstruction");
            if (flying != null) { var flyingRenderer = flying.GetComponent<Renderer>(); if (flyingRenderer != null) flyingRenderer.enabled = true; }
            for (int f = 0; f < 48; f++)
            {
                if (f % 6 == 0 && flying != null)
                {
                    var shown = flying.GetComponent<Renderer>(); var cam = desktop.View; var screen = cam.WorldToScreenPoint(flying.position);
                    log.Add("info flying object f=" + f + " active=" + flying.gameObject.activeInHierarchy + " renderer=" + (shown != null && shown.enabled) + " pos=" + flying.position.ToString("0.00") + " chin=" + Rig.Visuals.ChinAnchor.position.ToString("0.00") + " screen=" + screen.ToString("0") + " camPos=" + cam.transform.position.ToString("0.00"));
                }
                yield return null;
            }
            View(chest + ant * 2.3f + side * .8f + Vector3.up * .35f, chest + ant * .1f + Vector3.up * .2f);
            yield return Hold(3.4f, false);
            if (windowsInput != null) windowsInput.enabled = true;
            if (vrInput != null) vrInput.enabled = true;
        }

        /// <summary>Five strokes of the pending gesture block, hand out and back, fed to the controller frame by frame.</summary>
        IEnumerator ChokingBlock(ChokingInteractionController choking, string action)
        {
            const float strokeSeconds = .75f;
            Func<int> done = () => action == ChokingInteractionController.BackBlows ? choking.BackBlowGestures : choking.AbdominalGestures;
            float end = Now + 40;
            while (choking.PendingAction == action && Now < end)
            {
                float start = Now;
                while (Now - start < strokeSeconds && choking.PendingAction == action)
                {
                    float p = (Now - start) / strokeSeconds;
                    float travel = p < .2f || p > .9f ? 0 : .055f * Mathf.Sin((p - .2f) / .7f * Mathf.PI);
                    FeedChoking(choking, travel);
                    yield return null;
                }
                // A short pause at rest between strokes.
                for (float t = Now + .15f; Now < t && choking.PendingAction == action;) { FeedChoking(choking, 0); yield return null; }
            }
            if (choking.PendingAction == action) throw new InvalidOperationException("The " + action + " block was not registered (" + done() + " gestures).");
            yield return Wait(.4f);
        }

        void FeedChoking(ChokingInteractionController choking, float travel)
        {
            var hand = choking.RestPosition + choking.GestureDirection * travel;
            Vector3 left, right;
            if (choking.IsBackBlow) { left = hand; right = choking.SupportPosition; }
            else { var across = Vector3.Cross(choking.GestureDirection, choking.HeadDirection).normalized; left = hand - across * .04f; right = hand + across * .04f; }
            var learner = Rig.Visuals.ChestRestPosition - choking.Anterior * .65f + choking.HeadDirection * .2f;
            choking.FeedHands(left, right, learner, true);
        }

        int debugBlocked; float baseFov;
        bool lockedView; Vector3 lockedEye, lockedTarget; List<Bounds> occluders;

        /// <summary>True when something tall (building, tree, post) sits between the two points, ignoring the last metre next to the target.</summary>
        string blocker;
        bool Blocked(Vector3 from, Vector3 to)
        {
            var d = to - from; float length = d.magnitude - 1.2f; if (length <= 0) return false; d.Normalize();
            var ray = new Ray(from, d);
            foreach (var b in occluders)
            {
                var wide = b; wide.Expand(.5f);
                if (wide.Contains(from)) { blocker = "inside " + b.center.ToString("0") + b.size.ToString("0"); return true; }
                if (wide.IntersectRay(ray, out float hit) && hit < length) { blocker = "bounds " + b.center.ToString("0") + b.size.ToString("0"); return true; }
            }
            return false;
        }

        /// <summary>An open plane from the side, 6-9 m away and high, that sees the patient and the AED storage with nothing in front.</summary>
        void OpenSidePlane()
        {
            occluders = new List<Bounds>();
            foreach (var r in FindObjectsByType<Renderer>(FindObjectsSortMode.None))
            {
                if (!r.enabled || !r.gameObject.activeInHierarchy || r is SkinnedMeshRenderer) continue;
                var b = r.bounds; if (b.size.y < .7f || b.size.magnitude > 70f) continue;
                if (b.size.x > 25f && b.size.z > 25f) continue;   // ground, terrain, sky
                occluders.Add(b);
            }
            var fp = PatientFootprint.Of(Rig.Visuals); var chest = fp.Chest;
            var storage = PatientFootprint.Flat(Tool(MedicalToolKind.AED).StoragePose.position);
            var mid = (chest + storage) * .5f; var along = storage - chest; float span = along.magnitude;
            var side = Vector3.Cross(Vector3.up, along.sqrMagnitude < .01f ? Vector3.forward : along.normalized).normalized;
            float learnerSide = fp.SideOf(desktop.View.transform.position);
            float baseDistance = Mathf.Clamp(span * .7f + 2.5f, 6f, 8f);
            Vector3 best = default; bool found = false; float bestScore = float.MaxValue;
            foreach (float sign in new[] { 1f, -1f })
                foreach (float turn in new[] { 0f, 20f, -20f, 40f, -40f })
                    foreach (float scale in new[] { 1f, .85f, 1.15f })
                    {
                        var dir = Quaternion.AngleAxis(turn, Vector3.up) * (side * sign);
                        var eye = mid + dir * (baseDistance * scale); eye.y = 2.2f;
                        if (Blocked(eye, chest + Vector3.up * .4f) || Blocked(eye, storage + Vector3.up * 1f) || Blocked(eye, mid + Vector3.up * .5f))
                        { if (debugBlocked++ < 6) log.Add("info open plane candidate " + eye.ToString("0.0") + " blocked by " + blocker); continue; }
                        float score = Mathf.Abs(turn) / 20f + Mathf.Abs(scale - 1) * 2 + (fp.SideOf(eye) == learnerSide ? 0 : 1.5f);
                        if (score < bestScore) { bestScore = score; best = eye; found = true; }
                    }
            if (!found) { best = mid + side * baseDistance; best.y = 2.2f; log.Add("info open plane: no clear viewpoint, using the default one"); }
            lockedEye = best; lockedTarget = mid + Vector3.up * .3f; ViewNow(lockedEye, lockedTarget);
            // A longer lens: both ends of the errand fill the picture instead of leaving tiny figures in a big field.
            if (baseFov <= 0) baseFov = desktop.View.fieldOfView;
            float distance = Vector3.Distance(best, mid), horizontal = 2 * Mathf.Atan(Mathf.Max(span, 3f) * .7f / distance);
            desktop.View.fieldOfView = Mathf.Clamp(2 * Mathf.Atan(Mathf.Tan(horizontal / 2) / 1.7778f) * Mathf.Rad2Deg, 30f, 62f);
            lockedView = true; smoothSnap = true;
            log.Add("info open plane: eye " + best.ToString("0.0") + " span " + span.ToString("0.0") + " clear=" + found);
        }

        void LogPosture(string when)
        {
            var v = Rig.Visuals; var rig = v.Rig; float lo = float.MaxValue, hi = float.MinValue;
            foreach (var r in rig.GetComponentsInChildren<Renderer>()) { if (!r.enabled) continue; lo = Mathf.Min(lo, r.bounds.min.y); hi = Mathf.Max(hi, r.bounds.max.y); }
            var body = rig.GetComponent<EmergencyVR.Patient.Presentation.ArticulatedPatient>(); string ankles = "";
            if (body != null && body.ankles != null) foreach (var a in body.ankles) if (a != null) ankles += a.position.y.ToString("0.000") + " ";
            string skinLow = body != null ? " skinLowY " + body.LowestSkinY().ToString("0.000") : "";
            log.Add("info posture " + when + ": meshY " + lo.ToString("0.000") + ".." + hi.ToString("0.000") + skinLow + " headY " + rig.head.position.y.ToString("0.000") +
                " chestY " + Chest.y.ToString("0.000") + " anklesY " + ankles + "rollRot=" + rig.transform.rotation.eulerAngles.ToString("0"));
            Debug.Log("[Posture] " + log[log.Count - 1] + (body != null && when == "recovery-late" ? body.SkinReport() : ""));
        }

        void View(Vector3 eye, Vector3 target) { if (!lockedView) ViewNow(eye, target); }

        void ViewNow(Vector3 eye, Vector3 target)
        {
            wantHands = false;   // a plane outside the doctor never shows the doctor's hands and sleeves
            desktop.transform.position = new Vector3(eye.x, 0, eye.z);
            var direction = target - eye; var flat = new Vector3(direction.x, 0, direction.z);
            desktop.transform.rotation = Quaternion.LookRotation(flat.sqrMagnitude > .0001f ? flat : Vector3.forward);
            float pitch = -Mathf.Atan2(direction.y, flat.magnitude) * Mathf.Rad2Deg;
            desktop.View.transform.localRotation = Quaternion.Euler(pitch, 0, 0);
            desktop.View.transform.localPosition = Vector3.up * eye.y;
            Physics.SyncTransforms();
        }

        // Recording runs on a frame clock (1/30 s per frame) so the video lasts what the script says, however slow encoding is.
        static float Now => recording ? clock : Time.realtimeSinceStartup;
        static IEnumerator Wait(float seconds) { float end = Now + seconds; while (Now < end) yield return null; }

        IEnumerator Capture(string name, bool interfaceVisible)
        {
            if (recording && lockedView) { yield return null; yield break; }   // one open plane for the whole errand
            if (recording) { yield return Hold(HoldFor(name), interfaceVisible && !name.Contains("handover"), name.Contains("cpr-countdown")); yield break; }
            bool previous = flow.InterfaceCanvas.enabled;
            flow.InterfaceCanvas.enabled = interfaceVisible;
            yield return null;
            yield return new WaitForEndOfFrame();
            var texture = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
            texture.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0); texture.Apply();
            File.WriteAllBytes(Path.Combine(output, name + ".png"), RuntimeCapture.EncodePng(texture)); Destroy(texture);
            flow.InterfaceCanvas.enabled = previous;
        }
    }
}
