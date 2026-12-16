using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EmergencyVR.UI;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace EmergencyVR.Desktop
{
    /// <summary>
    /// Pre-recording render audit (-vital-render-audit &lt;dir&gt;, best with -vital-quest-look). Opens each of the nine release
    /// cases and lists everything that would render pink, invisible or broken: missing or unsupported materials and shaders,
    /// built-in shaders that URP cannot draw, empty meshes, active renderers on layers the camera skips, fully transparent
    /// materials, invalid bounds, plus the share of error-magenta pixels in a capture from the learner's eyes.
    /// result.txt starts with PASS only when no case has a problem.
    /// </summary>
    public sealed class RenderAudit : MonoBehaviour
    {
        const string Flag = "-vital-render-audit";
        string output;
        TrainingExperience flow;
        readonly List<string> report = new List<string>();
        int problems;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Install()
        {
            if (!System.Environment.GetCommandLineArgs().Contains(Flag)) return;
            SceneManager.sceneLoaded += (scene, mode) =>
            {
                if (scene.name == "TrainingRoom" && FindFirstObjectByType<RenderAudit>() == null)
                    new GameObject("VITAL render audit").AddComponent<RenderAudit>();
            };
        }

        IEnumerator Start()
        {
            Application.runInBackground = true;
            var args = System.Environment.GetCommandLineArgs(); int index = Array.IndexOf(args, Flag);
            output = index + 1 < args.Length && !args[index + 1].StartsWith("-") ? args[index + 1] : Path.Combine(Application.persistentDataPath, "RenderAudit");
            Directory.CreateDirectory(output);
            for (int i = 0; i < 10; i++) yield return null;
            flow = FindFirstObjectByType<TrainingExperience>();
            if (flow == null) { Write("FAIL\nTrainingExperience not found"); Application.Quit(1); yield break; }

            yield return Audit("welcome");
            var ids = flow.Review.Scope.environments.SelectMany(e => e.scenarioIds).ToArray();
            foreach (var id in ids)
            {
                int entry = Array.FindIndex(flow.Review.Catalog.entries, e => e.medical?.id == id);
                if (entry < 0) { Problem(id, "case not in the catalogue"); continue; }
                bool started = false;
                try { flow.Review.Procedures.TrainingMode = true; flow.Prepare(entry); started = true; }
                catch (Exception error) { Problem(id, "Prepare failed: " + error.Message); }
                if (!started) continue;
                yield return null;
                try { flow.BeginTraining(); } catch (Exception error) { Problem(id, "BeginTraining failed: " + error.Message); continue; }
                yield return new WaitForSeconds(3f);   // environment, cast and patient settle
                yield return Audit(id);
                try { if (flow.Review.Manager.IsRunning) flow.FinishTraining(); } catch (Exception error) { Problem(id, "FinishTraining failed: " + error.Message); }
                yield return new WaitForSeconds(.5f);
            }
            Write((problems == 0 ? "PASS" : "FAIL") + "\nproblems=" + problems + "\n" + string.Join("\n", report));
            Debug.Log("VITAL_RENDER_AUDIT " + (problems == 0 ? "PASS" : "FAIL problems=" + problems));
            Application.Quit(problems == 0 ? 0 : 1);
        }

        Camera View => QuestLookSimulation.Instance != null && QuestLookSimulation.Instance.View != null ? QuestLookSimulation.Instance.View : Camera.main;

        IEnumerator Audit(string label)
        {
            report.Add("== " + label);
            var camera = View;
            int checkedRenderers = 0;
            foreach (var renderer in FindObjectsByType<Renderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (!renderer.enabled || renderer.forceRenderingOff) continue;
                checkedRenderers++;
                string path = PathOf(renderer.transform);
                if (camera != null && (camera.cullingMask & (1 << renderer.gameObject.layer)) == 0 && !(renderer is LineRenderer) && renderer.GetComponentInParent<Canvas>() == null)
                    Problem(label, "layer " + LayerMask.LayerToName(renderer.gameObject.layer) + " not drawn by the camera: " + path);
                var materials = renderer.sharedMaterials;
                if (materials == null || materials.Length == 0) Problem(label, "no material: " + path);
                else for (int m = 0; m < materials.Length; m++)
                {
                    var material = materials[m];
                    if (material == null) { Problem(label, "missing material #" + m + ": " + path); continue; }
                    var shader = material.shader;
                    if (shader == null || !shader.isSupported || shader.name.Contains("InternalErrorShader"))
                        Problem(label, "unsupported shader " + (shader == null ? "null" : shader.name) + " (" + material.name + "): " + path);
                    else if (shader.name.StartsWith("Legacy Shaders/Particles/"))
                        report.Add("AVISO " + label + ": legacy particle shader (URP draws its untagged pass; checked visually) " + shader.name + ": " + path);
                    else if (shader.name == "Standard" || shader.name.StartsWith("Legacy Shaders/") || shader.name == "Standard (Specular setup)")
                        Problem(label, "built-in shader " + shader.name + " renders pink in URP (" + material.name + "): " + path);
                    if (material.HasProperty("_BaseColor") && material.HasProperty("_Surface") && material.GetFloat("_Surface") > .5f && material.GetColor("_BaseColor").a < .02f && !(renderer is LineRenderer))
                        Problem(label, "transparent material with zero alpha (" + material.name + "): " + path);
                }
                if (renderer is MeshRenderer)
                {
                    var filter = renderer.GetComponent<MeshFilter>();
                    var text = renderer.GetComponent<TextMesh>();
                    if (text == null && (filter == null || filter.sharedMesh == null)) Problem(label, "mesh renderer without mesh: " + path);
                    else if (text == null && filter.sharedMesh.vertexCount == 0) Problem(label, "empty mesh: " + path);
                }
                else if (renderer is SkinnedMeshRenderer skinned && (skinned.sharedMesh == null || skinned.sharedMesh.vertexCount == 0))
                    Problem(label, "skinned renderer without mesh: " + path);
                var size = renderer.bounds.size;
                if (float.IsNaN(size.x) || float.IsInfinity(size.x)) Problem(label, "invalid bounds: " + path);
            }
            if (camera != null) AuditCanvases(label, camera);
            yield return new WaitForEndOfFrame();
            float magenta = MagentaShare(out var shot);
            if (shot != null) { File.WriteAllBytes(Path.Combine(output, Safe(label) + ".jpg"), shot.EncodeToJPG(85)); Destroy(shot); }
            if (magenta > .0005f) Problem(label, "error-magenta pixels: " + (magenta * 100).ToString("0.00") + "% of the view");
            report.Add("renderers checked=" + checkedRenderers + " magenta=" + (magenta * 100).ToString("0.000") + "%");
        }

        float MagentaShare(out Texture2D shot)
        {
            int w = Screen.width, h = Screen.height;
            shot = new Texture2D(w, h, TextureFormat.RGB24, false);
            shot.ReadPixels(new Rect(0, 0, w, h), 0, 0, false); shot.Apply(false);
            var pixels = shot.GetPixels32(); int hits = 0;
            for (int i = 0; i < pixels.Length; i += 3)
            {
                var p = pixels[i];
                if (p.r > 200 && p.b > 200 && p.g < 60) hits++;
            }
            return hits / (pixels.Length / 3f);
        }

        /// <summary>World-space panels glued to the eyes fill the headset view (Juan saw answer bubbles covering half the screen).</summary>
        void AuditCanvases(string label, Camera camera)
        {
            var eye = camera.transform.position;
            var corners = new Vector3[4];
            foreach (var canvas in FindObjectsByType<Canvas>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (!canvas.isRootCanvas || canvas.renderMode != RenderMode.WorldSpace || !canvas.enabled) continue;
                var group = canvas.GetComponent<CanvasGroup>(); if (group != null && group.alpha < .05f) continue; // oculto
                var rect = canvas.transform as RectTransform;
                if (rect == null || rect.rect.width <= 0) continue;
                rect.GetWorldCorners(corners);
                var centre = (corners[0] + corners[2]) * .5f;
                var toCentre = centre - eye;
                if (Vector3.Dot(camera.transform.forward, toCentre) <= 0) continue; // behind the viewer
                float near = corners.Min(c => Vector3.Distance(c, eye));
                float width = Vector3.Angle(corners[0] - eye, corners[3] - eye);
                string path = PathOf(canvas.transform);
                if (near < .40f) Problem(label, "panel too close to the eyes (" + near.ToString("0.00") + " m): " + path);
                else if (width > 50f) Problem(label, "panel covers " + width.ToString("0") + "° of the view: " + path);
                report.Add("panel " + path + " near=" + near.ToString("0.00") + "m width=" + width.ToString("0") + "°");
            }
        }

        void Problem(string label, string text) { problems++; report.Add("PROBLEM " + label + ": " + text); }
        void Write(string text) => File.WriteAllText(Path.Combine(output, "result.txt"), text);
        static string Safe(string name) => string.Concat(name.Select(c => char.IsLetterOrDigit(c) || c == '-' ? c : '_'));
        static string PathOf(Transform t)
        {
            var parts = new List<string>();
            for (int i = 0; t != null && i < 6; i++, t = t.parent) parts.Insert(0, t.name);
            return string.Join("/", parts);
        }
    }
}
