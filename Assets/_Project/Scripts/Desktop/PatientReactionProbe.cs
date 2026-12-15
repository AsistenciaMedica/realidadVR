using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EmergencyVR.Medical.Interaction;
using EmergencyVR.UI;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace EmergencyVR.Desktop
{
    /// <summary>
    /// Check of the choking patient's visible reactions in the real player:
    /// <c>-vital-probe-choking &lt;dir&gt; [-vital-probe-case gym-choking|football-choking|street-choking]</c>.
    /// It plays the case through the same entry points as the learner's hands (ChokingInteractionController.FeedHands) and saves
    /// stills (JPG) of the obstructed pose, the blows, the cough and the relief, plus result.txt. Normal launches never install it.
    /// </summary>
    [DefaultExecutionOrder(1000)]
    public sealed class PatientReactionProbe : MonoBehaviour
    {
        const string Flag = "-vital-probe-choking", CprFlag = "-vital-probe-cpr", CaseFlag = "-vital-probe-case";
        string output;
        TrainingExperience flow;
        DesktopDemoController desktop;
        readonly List<string> log = new List<string>();
        Texture2D grab;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Install()
        {
            if (!System.Environment.GetCommandLineArgs().Contains(Flag) && !System.Environment.GetCommandLineArgs().Contains(CprFlag)) return;
            SceneManager.sceneLoaded -= Loaded; SceneManager.sceneLoaded += Loaded;
        }
        static void Loaded(Scene scene, LoadSceneMode mode)
        {
            if (scene.name == "TrainingRoom" && FindFirstObjectByType<PatientReactionProbe>() == null)
                new GameObject("VITAL patient reaction probe").AddComponent<PatientReactionProbe>();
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
            bool cpr = Array.IndexOf(args, CprFlag) >= 0;
            output = Argument(args, cpr ? CprFlag : Flag); Directory.CreateDirectory(output);
            string argumentCase = Argument(args, CaseFlag);
            string id = argumentCase ?? "gym-choking";
            yield return null; yield return null; yield return null;
            flow = FindFirstObjectByType<TrainingExperience>(); desktop = FindFirstObjectByType<DesktopDemoController>();
            if (flow == null || desktop == null) log.Add("FAIL setup: the desktop experience was not found.");
            else
            {
                IEnumerator steps = cpr ? RunCpr(argumentCase ?? "gym-arrest") : Run(id);
                bool failed = false;
                while (!failed)
                {
                    object next = null; bool more;
                    try { more = steps.MoveNext(); if (more) next = steps.Current; }
                    catch (Exception error) { log.Add("FAIL " + id + ": " + error); Debug.LogException(error); failed = true; break; }
                    if (!more) break;
                    yield return next;
                }
                if (!failed) log.Add("ok " + id);
            }
            bool bad = log.Any(line => line.StartsWith("FAIL"));
            File.WriteAllText(Path.Combine(output, "result.txt"), (bad ? "FAIL\n" : "PASS\n") + string.Join("\n", log));
            Application.Quit(bad ? 1 : 0);
        }

        IEnumerator Run(string id)
        {
            int index = Array.FindIndex(flow.Review.Catalog.entries, e => e.medical?.id == id);
            if (index < 0) throw new InvalidOperationException("Case not in the catalogue: " + id);
            Rig.TrainingMode = true;
            flow.Prepare(index); yield return null;
            flow.BeginTraining(); yield return Wait(2f);
            desktop.Body.enabled = false; flow.InterfaceCanvas.enabled = false;
            var review = flow.Review; var choking = Rig.Choking;
            if (choking == null || !choking.IsChokingCase) throw new InvalidOperationException("Not a choking case: " + id);
            var windowsInput = choking.GetComponent<WindowsChokingInput>(); var vrInput = choking.GetComponent<VRChokingInput>();
            if (windowsInput != null) windowsInput.enabled = false;
            if (vrInput != null) vrInput.enabled = false;
            var body = Rig.Visuals.Rig.GetComponent<EmergencyVR.Patient.Presentation.ArticulatedPatient>();
            log.Add("info case " + id + " patient " + review.Selected.medical.patientIdentity?.id + " obstructed=" + choking.Obstructed + " body=" + (body != null));
            Vector3 Chest0() => Rig.Visuals.ChestRestPosition;
            Vector3 Flat(Vector3 v) { v = Vector3.ProjectOnPlane(v, Vector3.up); return v.sqrMagnitude < .001f ? Vector3.forward : v.normalized; }
            var ant = Flat(choking.Anterior); var side = Vector3.Cross(Vector3.up, ant); var chest = Chest0();
            // Obstructed: from the front, wide and close.
            View(chest + ant * 2.4f + side * .5f + Vector3.up * .45f, chest + Vector3.up * .25f);
            yield return Wait(1.6f); yield return Shot("01-obstructed-wide");
            View(chest + ant * 1.25f + side * .25f + Vector3.up * .45f, chest + Vector3.up * .3f);
            yield return Wait(.5f); yield return Shot("02-obstructed-close");
            View(chest + ant * 1.2f + side * 1.0f + Vector3.up * .35f, chest + Vector3.up * .3f);
            yield return Wait(.5f); yield return Shot("03-obstructed-profile");
            log.Add("info pose choking=" + (body != null && body.IsChokingPose) + " weight=" + (body != null ? body.GestureWeight.ToString("0.00") : "-"));
            review.Submit("CheckSceneSafety"); review.Submit("CheckResponsiveness"); review.Submit("CheckBreathing");
            yield return Wait(2f);
            if (!choking.CanAct) yield return WaitUntil(() => choking.CanAct, 40, "the back blows to become available");
            ant = Flat(choking.Anterior); side = Vector3.Cross(Vector3.up, ant); chest = Chest0();
            View(chest - ant * 1.05f + side * 1.35f + Vector3.up * .6f, chest - ant * .1f + Vector3.up * .05f);
            choking.SetWindowsEngaged(true);
            yield return Block(choking, ChokingInteractionController.BackBlows, "04-backblow");
            if (choking.PendingAction == ChokingInteractionController.AbdominalThrusts)
            {
                if (!choking.CanAct) yield return WaitUntil(() => choking.CanAct, 40, "the abdominal thrusts to become available");
                ant = Flat(choking.Anterior); side = Vector3.Cross(Vector3.up, ant); chest = Chest0();
                View(chest - ant * 1.05f + side * 1.35f + Vector3.up * .55f, chest + ant * .02f - Vector3.up * .02f);
                choking.SetWindowsEngaged(true);
                yield return Block(choking, ChokingInteractionController.AbdominalThrusts, "05-abdominal");
            }
            if (!choking.ObjectExpelled) yield return WaitUntil(() => choking.ObjectExpelled, 40, "the object to be expelled");
            log.Add("info expelled; cough weight=" + (body != null ? body.GestureWeight.ToString("0.00") : "-"));
            ant = Flat(choking.Anterior); side = Vector3.Cross(Vector3.up, ant); chest = Chest0();
            View(chest + ant * 1.35f + side * .35f + Vector3.up * .5f, chest + Vector3.up * .3f);
            for (int i = 0; i < 6; i++) { yield return Wait(.28f); yield return Shot("06-cough-" + (i + 1)); }
            View(chest + ant * 1.7f + side * .6f + Vector3.up * .45f, chest + Vector3.up * .25f);
            yield return Wait(3.2f); yield return Shot("07-relief");
            yield return Wait(4f); yield return Shot("08-recovered");
        }

        /// <summary>Regular compressions at 110/min on real time: shows the rhythm panel in range ("Bien") and then a pause.</summary>
        IEnumerator RunCpr(string id)
        {
            int index = Array.FindIndex(flow.Review.Catalog.entries, e => e.medical?.id == id);
            if (index < 0) throw new InvalidOperationException("Case not in the catalogue: " + id);
            Rig.TrainingMode = true;
            flow.Prepare(index); yield return null;
            flow.BeginTraining(); yield return Wait(2f);
            desktop.Body.enabled = false; flow.InterfaceCanvas.enabled = false;
            var cpr = Rig.CPR;
            var chest = Rig.Visuals.ChestRestPosition;
            var head = Vector3.ProjectOnPlane(Rig.Visuals.ChinAnchor.position - chest, Vector3.up).normalized;
            var side = Vector3.Cross(Vector3.up, head);
            View(chest + side * 1.3f + head * .2f + Vector3.up * 1.1f, chest + head * .3f + Vector3.up * .1f);
            if (!cpr.CanCompress) throw new InvalidOperationException("CPR is not available in " + id);
            float start = Time.realtimeSinceStartup; int shots = 0; float nextShot = 7f;
            while (Time.realtimeSinceStartup - start < 15f)
            {
                float t = Time.realtimeSinceStartup - start;
                float depth = .056f * Mathf.Max(0, Mathf.Sin(t * Mathf.PI * 2 * 110 / 60f));
                cpr.Feed(depth, .005f, 3f, true, "XR_CONTROLLERS");
                if (t > nextShot && shots < 4) { shots++; nextShot += .17f; yield return Shot("cpr-" + shots); log.Add("info live rate=" + cpr.LiveRate.ToString("0") + " count=" + cpr.CycleCount + " metronome=" + Rig.Audio.MetronomeOn); }
                yield return null;
            }
            cpr.ReleaseContact();
            yield return Wait(2.5f); yield return Shot("cpr-pause");
            log.Add("info metronome after release=" + Rig.Audio.MetronomeOn);
        }

        IEnumerator Block(ChokingInteractionController choking, string action, string shot)
        {
            const float strokeSeconds = .75f; bool shotTaken = false;
            float end = Time.realtimeSinceStartup + 40;
            while (choking.PendingAction == action && Time.realtimeSinceStartup < end)
            {
                float start = Time.realtimeSinceStartup;
                while (Time.realtimeSinceStartup - start < strokeSeconds && choking.PendingAction == action)
                {
                    float p = (Time.realtimeSinceStartup - start) / strokeSeconds;
                    float travel = p < .2f || p > .9f ? 0 : .055f * Mathf.Sin((p - .2f) / .7f * Mathf.PI);
                    Feed(choking, travel);
                    if (!shotTaken && choking.GesturesInBlock >= 2 && p > .35f && p < .5f) { shotTaken = true; yield return Shot(shot); }
                    yield return null;
                }
                for (float t = Time.realtimeSinceStartup + .15f; Time.realtimeSinceStartup < t && choking.PendingAction == action;) { Feed(choking, 0); yield return null; }
            }
            if (choking.PendingAction == action) throw new InvalidOperationException("The " + action + " block was not registered.");
            yield return Wait(.4f);
        }

        void Feed(ChokingInteractionController choking, float travel)
        {
            var hand = choking.RestPosition + choking.GestureDirection * travel;
            Vector3 left, right;
            if (choking.IsBackBlow) { left = hand; right = choking.SupportPosition; }
            else { var across = Vector3.Cross(choking.GestureDirection, choking.HeadDirection).normalized; left = hand - across * .04f; right = hand + across * .04f; }
            var learner = Rig.Visuals.ChestRestPosition - choking.Anterior * .65f + choking.HeadDirection * .2f;
            choking.FeedHands(left, right, learner, true);
        }

        void View(Vector3 eye, Vector3 target)
        {
            desktop.transform.position = new Vector3(eye.x, 0, eye.z);
            var direction = target - eye; var flat = new Vector3(direction.x, 0, direction.z);
            desktop.transform.rotation = Quaternion.LookRotation(flat.sqrMagnitude > .0001f ? flat : Vector3.forward);
            float pitch = -Mathf.Atan2(direction.y, flat.magnitude) * Mathf.Rad2Deg;
            desktop.View.transform.localRotation = Quaternion.Euler(pitch, 0, 0);
            desktop.View.transform.localPosition = Vector3.up * eye.y;
            Physics.SyncTransforms();
        }

        static IEnumerator Wait(float seconds) { float end = Time.realtimeSinceStartup + seconds; while (Time.realtimeSinceStartup < end) yield return null; }
        static IEnumerator WaitUntil(Func<bool> done, float timeout, string what)
        {
            float end = Time.realtimeSinceStartup + timeout;
            while (!done() && Time.realtimeSinceStartup < end) yield return null;
            if (!done()) throw new InvalidOperationException("Timed out waiting for " + what);
        }

        IEnumerator Shot(string name)
        {
            // The doctor's own hands are first-person props; the planes here are outside the doctor.
            var hands = Rig.Hands;
            if (hands != null) foreach (var r in hands.GetComponentsInChildren<Renderer>(true)) if (r.name != "Expelled training obstruction" && r.GetComponentInParent<CPRRhythmFeedback>() == null) r.enabled = false;
            yield return new WaitForEndOfFrame();
            int w = Screen.width, h = Screen.height;
            if (grab == null || grab.width != w || grab.height != h) grab = new Texture2D(w, h, TextureFormat.RGB24, false);
            grab.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
            File.WriteAllBytes(Path.Combine(output, name + ".jpg"), grab.EncodeToJPG(92));
            log.Add("info shot " + name);
        }
    }
}
