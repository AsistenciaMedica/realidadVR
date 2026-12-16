using System;
using System.Collections;
using System.IO;
using System.Linq;
using EmergencyVR.Environment.Presentation;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace EmergencyVR.Environment
{
    /// <summary>
    /// Developer tool, never installed in a normal launch: <c>-vital-env-shots &lt;dir&gt; [seconds]</c> waits for a case to be running
    /// (for example with the autopilot), creates the ambulance, takes a few external views of the selected environment with an
    /// independent camera, saves them as PNG and quits.
    /// </summary>
    public sealed class EnvironmentPreviewShots : MonoBehaviour
    {
        const string Flag = "-vital-env-shots";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Install()
        {
            if (!System.Environment.GetCommandLineArgs().Contains(Flag)) return;
            SceneManager.sceneLoaded -= Loaded; SceneManager.sceneLoaded += Loaded;
        }
        static void Loaded(Scene scene, LoadSceneMode mode)
        {
            if (scene.name == "TrainingRoom" && FindFirstObjectByType<EnvironmentPreviewShots>() == null)
                new GameObject("VITAL environment shots").AddComponent<EnvironmentPreviewShots>();
        }

        IEnumerator Start()
        {
            Application.runInBackground = true;
            var args = System.Environment.GetCommandLineArgs(); int index = Array.IndexOf(args, Flag);
            string output = index + 1 < args.Length ? args[index + 1] : Path.Combine(Application.persistentDataPath, "EnvironmentShots");
            float seconds = index + 2 < args.Length && float.TryParse(args[index + 2], out var s) ? s : 70;
            Directory.CreateDirectory(output);
            yield return new WaitForSecondsRealtime(seconds);
            var presenter = FindFirstObjectByType<ScenarioEnvironmentPresenter>();
            string environment = presenter == null ? null : presenter.CurrentEnvironment;
            var ambulance = FindFirstObjectByType<AmbulanceVehicle>() ?? AmbulanceVehicle.Create(environment, null);
            yield return new WaitForSecondsRealtime(4.5f);
            var views = new (string name, Vector3 from, Vector3 to)[0];
            if (environment == "street")
                views = new[]
                {
                    ("ambulancia-desde-el-paciente", new Vector3(-.6f, 1.65f, .6f), new Vector3(5.4f, 1.3f, -4.5f)),
                    ("ambulancia-trasera", new Vector3(4.4f, 1.7f, -12f), new Vector3(5.35f, 1.4f, -5.5f)),
                    ("ambulancia-lateral", new Vector3(1.2f, 1.7f, -5f), new Vector3(5.35f, 1.3f, -5f)),
                    ("farmacia-dea", new Vector3(-1.4f, 1.65f, 5f), new Vector3(-6f, 1.4f, 5f)),
                    ("calle-general", new Vector3(-2.5f, 1.65f, -2.5f), new Vector3(3f, 1.2f, 8f)),
                };
            else if (environment == "football")
                views = new[]
                {
                    ("ambulancia-desde-el-campo", new Vector3(-2f, 1.7f, -6f), new Vector3(-2f, 1.4f, -19.8f)),
                    ("ambulancia-trasera", new Vector3(1.8f, 1.9f, -14f), new Vector3(-2f, 1.4f, -19.8f)),
                    ("ambulancia-exterior", new Vector3(-8f, 2.5f, -26f), new Vector3(-2f, 1.2f, -19.5f)),
                    ("vestuarios-dea", new Vector3(-12f, 1.7f, -2f), new Vector3(-19f, 1.5f, -2f)),
                    ("banquillo", new Vector3(-9f, 1.7f, 5f), new Vector3(-16.5f, 1f, 5f)),
                    ("campo-general", new Vector3(0f, 1.7f, 0f), new Vector3(0f, 1.2f, 12f)),
                    ("banda-general", new Vector3(-8f, 1.8f, 12f), new Vector3(-16.5f, .9f, 4f)),
                    ("banquillo-detalle", new Vector3(-13.6f, 1.5f, 5.1f), new Vector3(-16.5f, .6f, 5f)),
                };
            // Daniel's pitch case turns the football module: views are authored in module coordinates.
            for (int v = 0; v < views.Length && environment == "football"; v++) views[v] = (views[v].name, DugoutStaging.Point(views[v].from), DugoutStaging.Point(views[v].to));
            var go = new GameObject("env shot camera");
            var camera = go.AddComponent<Camera>();
            var main = Camera.main;
            camera.fieldOfView = 80; camera.nearClipPlane = .05f; camera.farClipPlane = 300;
            if (main != null) { camera.clearFlags = main.clearFlags; camera.backgroundColor = main.backgroundColor; }
            camera.enabled = false;
            var target = new RenderTexture(1600, 900, 24);
            foreach (var view in views)
            {
                go.transform.position = view.from; go.transform.LookAt(view.to);
                camera.targetTexture = target;
                camera.Render();
                RenderTexture.active = target;
                var texture = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
                texture.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0); texture.Apply();
                File.WriteAllBytes(Path.Combine(output, view.name + ".png"), texture.EncodeToPNG());
                Destroy(texture);
                yield return new WaitForSecondsRealtime(.26f);
            }
            RenderTexture.active = null;
            File.WriteAllText(Path.Combine(output, "result.txt"), "environment=" + environment + " ambulance=" + (ambulance != null));
            Application.Quit(0);
        }
    }
}
