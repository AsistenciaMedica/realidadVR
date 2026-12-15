using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EmergencyVR.Medical.Interaction;
using EmergencyVR.UI;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR;

namespace EmergencyVR.Desktop
{
    /// <summary>
    /// Visual QA of the three environments through the Quest look (-vital-quest-look -vital-quest-gallery &lt;dir&gt;):
    /// loads each case, puts the simulated headset at standing eye height at fixed points of interest and saves the
    /// image the single-eye Quest simulation renders (QuestURP, Medium). Normal launches never install it.
    /// </summary>
    public sealed class QuestLookGallery : MonoBehaviour
    {
        const string Flag = "-vital-quest-gallery";
        const float Eye = 1.62f;
        string output;
        TrainingExperience flow;
        QuestLookSimulation look;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Install()
        {
            var args = System.Environment.GetCommandLineArgs();
            if (!args.Contains(Flag) || !args.Contains(QuestLookSimulation.Argument)) return;
            SceneManager.sceneLoaded -= Loaded; SceneManager.sceneLoaded += Loaded;
        }
        static void Loaded(Scene scene, LoadSceneMode mode)
        {
            if (scene.name == "TrainingRoom" && FindFirstObjectByType<QuestLookGallery>() == null)
                new GameObject("VITAL quest-look gallery").AddComponent<QuestLookGallery>();
        }

        IEnumerator Start()
        {
            Application.runInBackground = true;
            var args = System.Environment.GetCommandLineArgs(); int index = Array.IndexOf(args, Flag);
            output = index + 1 < args.Length && !args[index + 1].StartsWith("-") ? args[index + 1] : Path.Combine(Application.persistentDataPath, "QuestLookGallery");
            Directory.CreateDirectory(output);
            string only = null; int o = Array.IndexOf(args, "-vital-quest-gallery-only");
            if (o >= 0 && o + 1 < args.Length) only = args[o + 1];
            for (int i = 0; i < 4; i++) yield return null;
            flow = FindFirstObjectByType<TrainingExperience>();
            look = QuestLookSimulation.Instance;
            string failure = null;
            if (flow == null || look == null) failure = "Quest look or the training experience was not found.";
            else
            {
                look.ManualControlsEnabled = false;
                foreach (var step in new (string key, Func<IEnumerator> run)[]
                {
                    ("street", Street), ("field", Field), ("gym", Gym), ("rcp", Rcp)
                })
                {
                    if (only != null && only != step.key) continue;
                    var run = step.run(); bool failed = false;
                    while (true)
                    {
                        object next = null; bool more = false;
                        try { more = run.MoveNext(); if (more) next = run.Current; }
                        catch (Exception error) { failure = (failure ?? "") + step.key + ": " + error + "\n"; Debug.LogException(error); failed = true; }
                        if (failed || !more) break;
                        yield return next;
                    }
                    if (flow.Review.Manager.IsRunning) { try { flow.FinishTraining(); } catch (Exception) { } }
                    yield return Wait(.3f);
                }
            }
            File.WriteAllText(Path.Combine(output, "result.txt"), failure == null ? "PASS" : "FAIL\n" + failure);
            Debug.Log("QUEST_LOOK_GALLERY " + (failure == null ? "PASS" : "FAIL " + failure));
            Application.Quit(failure == null ? 0 : 1);
        }

        IEnumerator Begin(string id)
        {
            int index = Array.FindIndex(flow.Review.Catalog.entries, e => e.medical?.id == id);
            if (index < 0) throw new InvalidOperationException("Case not in the catalogue: " + id);
            flow.Review.Procedures.TrainingMode = true;
            flow.Prepare(index); yield return null;
            flow.BeginTraining(); yield return Wait(2.5f);
            flow.InterfaceCanvas.enabled = false;
        }

        Vector3 Chest => flow.Review.Procedures.Visuals.ChestAnchor.position;

        IEnumerator Street()
        {
            yield return Begin("street-dizziness");
            yield return Shot("street-1-patient", look.transform.position + Vector3.up * Eye, Chest);
            yield return Shot("street-2-along-pavement", new Vector3(-2.5f, Eye, -3), new Vector3(-4.7f, 1.8f, 12));
            yield return Shot("street-3-road", new Vector3(-1, Eye, 2), new Vector3(12, 2, 6));
            yield return Shot("street-4-facade", new Vector3(-2.5f, Eye, 0), new Vector3(-7.5f, 3.2f, 3));
            yield return Shot("street-5-bench", new Vector3(-1.5f, Eye, 5.5f), new Vector3(-4.7f, .9f, 1.5f));
            yield return Shot("street-6-up", new Vector3(-3, Eye, -2), new Vector3(-7.5f, 7, 4));
        }

        IEnumerator Field()
        {
            yield return Begin("arrest-witnessed");
            yield return Shot("field-1-patient", look.transform.position + Vector3.up * Eye, Chest);
            yield return Shot("field-2-centre-circle", new Vector3(0, Eye, 2), new Vector3(0, 0, 10));
            yield return Shot("field-3-stand", new Vector3(3, Eye, 8), new Vector3(20.6f, 2, 10));
            yield return Shot("field-4-rail", new Vector3(-3, Eye, 2), new Vector3(-17, 1.2f, 14));
            yield return Shot("field-5-goal", new Vector3(0, Eye, 14), new Vector3(0, 1.5f, 34));
        }

        IEnumerator Gym()
        {
            yield return Begin("gym-arrest");
            yield return Shot("gym-1-patient", look.transform.position + Vector3.up * Eye, Chest);
            yield return Shot("gym-2-sign", new Vector3(.2f, Eye, 1.2f), new Vector3(.2f, 2.3f, 4.9f));
            yield return Shot("gym-3-sign-close", new Vector3(.2f, Eye, 3.4f), new Vector3(.2f, 2.3f, 4.9f));
            yield return Shot("gym-4-machines", new Vector3(-1, Eye, -2), new Vector3(1.5f, .9f, 3));
            yield return Shot("gym-5-window", new Vector3(-2.5f, Eye, 1), new Vector3(3.5f, 1.6f, 1));
        }

        // The responder kneels beside the patient and both simulated controllers press the sternum.
        IEnumerator Rcp()
        {
            yield return Begin("gym-arrest");
            var rig = flow.Review.Procedures; var chest = Chest;
            var across = Vector3.ProjectOnPlane(look.View.transform.position - chest, Vector3.up);
            across = across.sqrMagnitude < .01f ? Vector3.back : across.normalized;
            var eye = chest + across * .45f + Vector3.up * .78f;
            var lateral = Vector3.Cross(Vector3.up, across);
            float phase = 0;
            foreach (var shot in new[] { ("rcp-1-hands-down", .0f), ("rcp-2-hands-low", .035f) })
            {
                for (int frame = 0; frame < 12; frame++)
                {
                    phase += Time.deltaTime;
                    rig.CPR.Feed(shot.Item2, .005f, 3f, true, "GALLERY");
                    var forward = -across;
                    var rotation = Quaternion.LookRotation(forward, Vector3.up);
                    look.SetHeadPose(eye, Quaternion.LookRotation(chest - eye, Vector3.up));
                    look.SetControllerPose(XRNode.LeftHand, chest + Vector3.up * (.03f - shot.Item2) - lateral * .035f - forward * .07f, rotation);
                    look.SetControllerPose(XRNode.RightHand, chest + Vector3.up * (.055f - shot.Item2) + lateral * .02f - forward * .07f, rotation * Quaternion.Euler(0, 20, 0));
                    yield return null;
                }
                yield return Save(shot.Item1);
            }
            // The same hands seen by a bystander, from the patient's other side.
            var side = chest - across * 1.1f - lateral * .5f + Vector3.up * 1.0f;
            for (int frame = 0; frame < 12; frame++)
            {
                rig.CPR.Feed(.02f, .005f, 3f, true, "GALLERY");
                look.SetHeadPose(side, Quaternion.LookRotation(chest - side, Vector3.up));
                yield return null;
            }
            yield return Save("rcp-3-hands-side");
            rig.CPR.ReleaseContact();
        }

        IEnumerator Shot(string name, Vector3 eye, Vector3 target)
        {
            look.SetHeadPose(eye, Quaternion.LookRotation(target - eye, Vector3.up));
            for (int frame = 0; frame < 6; frame++) yield return null;
            yield return Save(name);
        }

        IEnumerator Save(string name)
        {
            yield return new WaitForEndOfFrame();
            RuntimeCapture.Save(look.View, Path.Combine(output, name + ".png"), 1032, 1104);
            Measure(name);
        }

        // Scene-side estimate of what the shot draws (no profiler in release players): triangles of every renderer inside the
        // view frustum, one draw per renderer sub-mesh before SRP batching/static combining, and distinct materials.
        void Measure(string name)
        {
            var planes = GeometryUtility.CalculateFrustumPlanes(look.View);
            long triangles = 0; int draws = 0; var materials = new HashSet<Material>();
            foreach (var renderer in FindObjectsByType<Renderer>(FindObjectsSortMode.None))
            {
                if (!renderer.enabled || renderer.forceRenderingOff || !renderer.gameObject.activeInHierarchy) continue;
                if (!GeometryUtility.TestPlanesAABB(planes, renderer.bounds)) continue;
                Mesh mesh = renderer is SkinnedMeshRenderer skinned ? skinned.sharedMesh : renderer.GetComponent<MeshFilter>()?.sharedMesh;
                if (mesh == null) continue;
                var shared = renderer.sharedMaterials;
                for (int i = 0; i < mesh.subMeshCount && i < shared.Length; i++)
                {
                    triangles += mesh.GetIndexCount(i) / 3; draws++;
                    if (shared[i] != null) materials.Add(shared[i]);
                }
            }
            File.AppendAllText(Path.Combine(output, "budget.txt"), name + "\ttriangles=" + triangles + "\tdraws=" + draws + "\tmaterials=" + materials.Count + "\n");
        }

        static IEnumerator Wait(float seconds) { float end = Time.realtimeSinceStartup + seconds; while (Time.realtimeSinceStartup < end) yield return null; }
    }
}
