using System;
using UnityEngine;

namespace EmergencyVR.UI
{
    /// <summary>
    /// Textos de la guia paso a paso en el visor (Resources/Guide/GuideSteps.json) y su manifiesto de voz
    /// (Resources/Audio/Guide/GuideVoices.json, generado por tools/Generate-GuideVoices.ps1).
    /// Los textos de PC siguen en GuidedPracticeDirector: aqui solo viven los de Meta Quest.
    /// </summary>
    public static class GuideTexts
    {
        [Serializable] sealed class StepText { public string id, title, vr; }
        [Serializable] sealed class StepFile { public StepText[] steps = Array.Empty<StepText>(); }
        [Serializable] sealed class VoiceLine { public string id, text, resource; }
        [Serializable] sealed class VoiceFile { public VoiceLine[] lines = Array.Empty<VoiceLine>(); }

        static StepFile steps;
        static VoiceFile voices;

        static StepText Find(string key)
        {
            if (steps == null)
            {
                var asset = Resources.Load<TextAsset>("Guide/GuideSteps");
                steps = asset == null ? new StepFile() : JsonUtility.FromJson<StepFile>(asset.text) ?? new StepFile();
            }
            return Array.Find(steps.steps, s => s.id == key);
        }

        static string Fill(string text, string patient) => (text ?? "").Replace("{p}", string.IsNullOrEmpty(patient) ? "el paciente" : patient);

        public static bool Has(string key) => Find(key) != null;
        public static string Title(string key, string patient) => Fill(Find(key)?.title, patient);
        public static string Vr(string key, string patient) => Fill(Find(key)?.vr, patient);
        /// <summary>Lo que se lee en voz alta: titulo y texto de visor (misma frase que el manifiesto).</summary>
        public static string Spoken(string key, string patient)
        {
            var step = Find(key);
            return step == null ? "" : (Fill(step.title, patient).TrimEnd('.') + ". " + Fill(step.vr, patient)).Trim();
        }

        /// <summary>El clip solo se devuelve si la transcripcion del manifiesto coincide exactamente con el texto actual.</summary>
        public static AudioClip Clip(string key, string patient)
        {
            if (voices == null)
            {
                var asset = Resources.Load<TextAsset>("Audio/Guide/GuideVoices");
                voices = asset == null ? new VoiceFile() : JsonUtility.FromJson<VoiceFile>(asset.text) ?? new VoiceFile();
            }
            var line = Array.Find(voices.lines, l => l.id == key);
            if (line == null || line.text != Spoken(key, patient)) return null;
            return Resources.Load<AudioClip>(line.resource);
        }
    }
}
