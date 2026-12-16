using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using EmergencyVR.Medical.Interaction;
using EmergencyVR.Patient.Presentation;
using EmergencyVR.UI;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace EmergencyVR.Desktop
{
    /// <summary>
    /// Visual check of the recovery position in the real player: <c>-vital-probe-lateral &lt;dir&gt; [-vital-probe-case id[,id]]</c>.
    /// For each cardiac arrest patient it shows the body lying on its back, rolls it into the recovery position from the
    /// rescuer's kneeling place (a strip of frames during the roll) and saves stills from the front, the feet, above and at
    /// floor level, plus the lowest skin point of each body region against the floor (result.txt). Normal launches never install it.
    /// </summary>
    [DefaultExecutionOrder(1000)]
    public sealed class LateralPositionProbe : MonoBehaviour
    {
        const string Flag = "-vital-probe-lateral", CaseFlag = "-vital-probe-case";
        string output;
        TrainingExperience flow;
        DesktopDemoController desktop;
        readonly List<string> log = new List<string>();
        Texture2D grab;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Install()
        {
            if (!System.Environment.GetCommandLineArgs().Contains(Flag)) return;
            SceneManager.sceneLoaded -= Loaded; SceneManager.sceneLoaded += Loaded;
        }
        static void Loaded(Scene scene, LoadSceneMode mode)
        {
            if (scene.name == "TrainingRoom" && FindFirstObjectByType<LateralPositionProbe>() == null)
                new GameObject("VITAL lateral position probe").AddComponent<LateralPositionProbe>();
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
            var ids = (Argument(args, CaseFlag) ?? "street-arrest,gym-arrest,arrest-witnessed").Split(',');
            yield return null; yield return null; yield return null;
            flow = FindFirstObjectByType<TrainingExperience>(); desktop = FindFirstObjectByType<DesktopDemoController>();
            if (flow == null || desktop == null) log.Add("FAIL setup: the desktop experience was not found.");
            else foreach (var id in ids)
            {
                IEnumerator steps = id.Contains("dizziness") || id.Contains("hypotension") ? RunLie(id.Trim()) : Run(id.Trim());
                bool failed = false;
                while (true)
                {
                    object next = null; bool more;
                    try { more = steps.MoveNext(); if (more) next = steps.Current; }
                    catch (Exception error) { log.Add("FAIL " + id + ": " + error); Debug.LogException(error); failed = true; break; }
                    if (!more) break;
                    yield return next;
                }
                if (!failed) log.Add("ok " + id);
                if (flow.Review.Manager.IsRunning) { try { flow.FinishTraining(); } catch (Exception error) { log.Add("FAIL finish " + id + ": " + error.Message); } }
                yield return Wait(.5f);
            }
            bool bad = log.Any(line => line.StartsWith("FAIL"));
            File.WriteAllText(Path.Combine(output, "result.txt"), (bad ? "FAIL\n" : "PASS\n") + string.Join("\n", log));
            Debug.Log("VITAL_LATERAL_PROBE " + (bad ? "FAIL" : "PASS"));
            Application.Quit(bad ? 1 : 0);
        }

        IEnumerator Run(string id)
        {
            int index = Array.FindIndex(flow.Review.Catalog.entries, e => e.medical?.id == id);
            if (index < 0) throw new InvalidOperationException("Case not in the catalogue: " + id);
            Rig.TrainingMode = true;
            flow.Prepare(index); yield return null;
            flow.BeginTraining(); yield return Wait(2.5f);
            desktop.Body.enabled = false; flow.InterfaceCanvas.enabled = false;
            var visuals = Rig.Visuals; var body = visuals.Rig.GetComponent<ArticulatedPatient>();
            log.Add("info case " + id + " patient " + flow.Review.Selected.medical.patientIdentity?.id + " posture " + visuals.EffectivePosture + " body=" + (body != null));
            var fp = PatientFootprint.Of(visuals);
            Report(id + " supine", body);
            View(fp.Chest + fp.Lateral * 1.9f + Vector3.up * .55f, fp.Chest + Vector3.up * .1f);
            yield return Wait(.3f); yield return Shot(id + "-0-supine");
            // The rescuer kneels beside the patient and rolls them over towards himself.
            desktop.ReturnToPatient(); desktop.Body.enabled = false; desktop.SetKneeling(true, true);
            Physics.SyncTransforms(); yield return null;
            var rescuer = desktop.View.transform.position;
            float side = fp.SideOf(rescuer);
            log.Add("info " + id + " rescuer side " + side + " at " + rescuer.ToString("0.00"));
            // As in the protocol: the AED rests on the floor beside the chest, on the rescuer's side.
            var aed = Rig.GetComponentsInChildren<MedicalPhysicalTool>(true).FirstOrDefault(t => t.Kind == MedicalToolKind.AED);
            if (aed != null && Array.IndexOf(System.Environment.GetCommandLineArgs(), "-vital-probe-no-aed") < 0)
            {
                aed.transform.position = fp.Chest + fp.Lateral * side * .55f + fp.HeadAxis * .05f + Vector3.up * MedicalPhysicalTool.AEDSoleOffset;
                aed.transform.rotation = Quaternion.LookRotation(fp.HeadAxis, Vector3.up); Physics.SyncTransforms();
                log.Add("info " + id + " AED placed at " + aed.transform.position.ToString("0.00"));
            }
            visuals.SetStartingPose(PatientPosture.Recovery);
            // Strip of the roll from a fixed oblique plane on the rescuer's side (the head end in view).
            var eye = fp.Chest + fp.Lateral * side * 1.7f + fp.HeadAxis * .7f + Vector3.up * .75f;
            View(eye, fp.Chest + Vector3.up * .15f);
            float start = Time.realtimeSinceStartup; int frame = 0;
            while (Time.realtimeSinceStartup - start < 3.2f)
            {
                float t = Time.realtimeSinceStartup - start;
                if (t >= frame * .4f) { yield return Shot(id + "-1-roll-" + (frame * 4).ToString("00")); Report(id + " roll t=" + t.ToString("0.0") + " p=" + body.RecoveryProgress.ToString("0.00"), body, true); frame++; }
                else yield return null;
            }
            yield return Wait(1.5f);
            Report(id + " recovery", body);
            fp = PatientFootprint.Of(visuals);
            var anterior = Vector3.ProjectOnPlane(body.skeleton.forward, Vector3.up).normalized;
            var centre = fp.Chest - fp.HeadAxis * .25f;
            View(centre + anterior * 2.1f + Vector3.up * .55f, centre + Vector3.up * .15f);
            yield return Wait(.3f); yield return Shot(id + "-2-front");
            View(centre - fp.HeadAxis * 2.3f + anterior * .3f + Vector3.up * .6f, centre + Vector3.up * .15f);
            yield return Wait(.3f); yield return Shot(id + "-3-feet");
            View(centre + Vector3.up * 2.6f + anterior * .02f, centre);
            yield return Wait(.3f); yield return Shot(id + "-4-above");
            View(centre - anterior * 2.0f + Vector3.up * .12f, centre + Vector3.up * .12f);
            yield return Wait(.3f); yield return Shot(id + "-5-back-floor");
            View(fp.Chest + fp.HeadAxis * .55f + anterior * .9f + Vector3.up * .35f, fp.Chest + fp.HeadAxis * .45f + Vector3.up * .1f);
            yield return Wait(.3f); yield return Shot(id + "-6-face");
            View(centre + anterior * 1.8f + Vector3.up * .1f, centre + Vector3.up * .12f);
            yield return Wait(.3f); yield return Shot(id + "-7-front-floor");
            // Back to lying flat, as the tour's next case would.
            visuals.ClearStartingPose();
            yield return Wait(.5f);
        }

        /// <summary>The dizzy patient laid down from sitting: a strip of the change and the final pose against the floor.</summary>
        IEnumerator RunLie(string id)
        {
            int index = Array.FindIndex(flow.Review.Catalog.entries, e => e.medical?.id == id);
            if (index < 0) throw new InvalidOperationException("Case not in the catalogue: " + id);
            Rig.TrainingMode = true;
            flow.Prepare(index); yield return null;
            flow.BeginTraining(); yield return Wait(2.5f);
            desktop.Body.enabled = false; flow.InterfaceCanvas.enabled = false;
            var visuals = Rig.Visuals; var body = visuals.Rig.GetComponent<ArticulatedPatient>();
            log.Add("info case " + id + " patient " + flow.Review.Selected.medical.patientIdentity?.id + " posture " + visuals.EffectivePosture + " external=" + visuals.ExternalBodyPresentation);
            var chest = visuals.ChestRestPosition; var pelvis = body.pelvis.position;
            var across = Vector3.Cross(Vector3.up, PatientFootprint.Flat(chest - pelvis).sqrMagnitude > .0001f ? PatientFootprint.Flat(chest - pelvis).normalized : Vector3.forward);
            Report(id + " seated", body);
            var eye = pelvis + across * 2.0f + Vector3.up * .7f; var look = pelvis + Vector3.up * .25f;
            View(eye, look); yield return Wait(.3f); yield return Shot(id + "-0-seated");
            visuals.SetStartingPose(PatientPosture.Supine);
            float start = Time.realtimeSinceStartup; int frame = 0;
            while (Time.realtimeSinceStartup - start < 2.4f)
            {
                float t = Time.realtimeSinceStartup - start;
                if (t >= frame * .3f) { yield return Shot(id + "-1-lie-" + (frame * 3).ToString("00")); Report(id + " lie t=" + t.ToString("0.0"), body, true); frame++; }
                else yield return null;
            }
            yield return Wait(1.2f);
            Report(id + " supine", body);
            var fp = PatientFootprint.Of(visuals);
            View(fp.Chest + fp.Lateral * 2.0f - fp.HeadAxis * .3f + Vector3.up * .5f, fp.Chest - fp.HeadAxis * .3f + Vector3.up * .1f);
            yield return Wait(.3f); yield return Shot(id + "-2-side");
            View(fp.Chest - fp.Lateral * 2.0f - fp.HeadAxis * .3f + Vector3.up * .1f, fp.Chest - fp.HeadAxis * .3f + Vector3.up * .1f);
            yield return Wait(.3f); yield return Shot(id + "-3-floor");
            visuals.ClearStartingPose(); yield return Wait(.5f);
        }

        /// <summary>Lowest skin point of each body region (dominant bone of each vertex) against the floor under the pelvis.</summary>
        void Report(string when, ArticulatedPatient body, bool brief = false)
        {
            var rig = Rig.Visuals.Rig; var skin = rig.face;
            if (skin == null || body == null) { log.Add("info " + when + ": no skin"); return; }
            float floor = float.NegativeInfinity;
            foreach (var hit in Physics.RaycastAll(body.pelvis.position + Vector3.up * .6f, Vector3.down, 3f, ~0, QueryTriggerInteraction.Ignore))
                if (hit.normal.y > .95f && !hit.collider.transform.IsChildOf(Rig.Visuals.transform) && hit.point.y < body.pelvis.position.y)
                    floor = Mathf.Max(floor, hit.point.y);
            var mesh = new Mesh(); skin.BakeMesh(mesh, true);
            var vertices = mesh.vertices; var weights = skin.sharedMesh.boneWeights; var bones = skin.bones;
            var toWorld = Matrix4x4.TRS(skin.transform.position, skin.transform.rotation, Vector3.one);
            var low = new Dictionary<string, float>();
            for (int i = 0; i < vertices.Length && i < weights.Length; i++)
            {
                var bone = bones[weights[i].boneIndex0]; string region = Region(bone == null ? "" : bone.name);
                float y = toWorld.MultiplyPoint3x4(vertices[i]).y;
                if (!low.TryGetValue(region, out float v) || y < v) low[region] = y;
            }
            Destroy(mesh);
            var text = new StringBuilder("info " + when + ": floor " + floor.ToString("0.000"));
            if (brief) { float all = low.Values.Min(); text.Append(" | lowest " + (all - floor).ToString("+0.000;-0.000") + " trunk " + (low["trunk"] - floor).ToString("+0.000;-0.000") + " pelvis " + (low["pelvis"] - floor).ToString("+0.000;-0.000") + " head " + (low["head"] - floor).ToString("+0.000;-0.000")); log.Add(text.ToString()); return; }
            foreach (var pair in low.OrderBy(p => p.Key)) text.Append(" | " + pair.Key + " " + (pair.Value - floor).ToString("+0.000;-0.000"));
            var trunkAxis = body.neck.position - body.pelvis.position;
            text.Append(" | pelvisH " + (body.pelvis.position.y - floor).ToString("0.000") + " neckH " + (body.neck.position.y - floor).ToString("0.000") +
                " headH " + (rig.head.position.y - floor).ToString("0.000") + " trunkPitch " + (90 - Vector3.Angle(trunkAxis, Vector3.up)).ToString("0") +
                " anteriorDown " + (90 - Vector3.Angle(body.skeleton.forward, Vector3.down)).ToString("0"));
            log.Add(text.ToString());
        }

        static string Region(string name)
        {
            if (name.Contains("Head") || name.Contains("Neck") || name.Contains("Jaw") || name.Contains("Eye") || name.Contains("Lid")) return "head";
            string side = name.Contains(" L ") ? "L" : name.Contains(" R ") ? "R" : "";
            if (name.Contains("Thigh")) return "thigh" + side;
            if (name.Contains("Calf")) return "calf" + side;
            if (name.Contains("Foot") || name.Contains("Toe")) return "foot" + side;
            if (name.Contains("UpperArm")) return "arm" + side;
            if (name.Contains("Forearm")) return "forearm" + side;
            if (name.Contains("Hand") || name.Contains("Finger")) return "hand" + side;
            if (name.Contains("Clavicle")) return "shoulder" + side;
            if (name.Contains("Pelvis")) return "pelvis";
            return "trunk";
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

        IEnumerator Shot(string name)
        {
            var hands = Rig.Hands;
            if (hands != null) foreach (var r in hands.GetComponentsInChildren<Renderer>(true)) r.enabled = false;
            yield return new WaitForEndOfFrame();
            int w = Screen.width, h = Screen.height;
            if (grab == null || grab.width != w || grab.height != h) grab = new Texture2D(w, h, TextureFormat.RGB24, false);
            grab.ReadPixels(new Rect(0, 0, w, h), 0, 0, false); grab.Apply(false);
            File.WriteAllBytes(Path.Combine(output, name + ".png"), RuntimeCapture.EncodePng(grab));
        }
    }
}
