using EmergencyVR.Medical.Interaction;
using UnityEngine;

namespace EmergencyVR.UI
{
    /// <summary>
    /// Voz y sonido de la guia en el visor: lee cada paso en voz alta (clips de Resources/Audio/Guide generados con la
    /// sintesis de Windows), suena un tono corto y vibran los mandos cuando el alumno acierta, y repite el paso si
    /// pasa mucho rato sin avanzar. Espera a que acabe de hablar el paciente, el testigo o el DEA, o baja su volumen.
    /// </summary>
    public sealed class GuideNarrator : MonoBehaviour
    {
        const float SettleSeconds = .45f, ReminderSeconds = 45f, MaxWaitSeconds = 9f, SpeechVolume = .9f, DuckedVolume = .18f;
        GuidedPracticeDirector director;
        AudioSource voice, chime;
        AudioClip success;
        string shownKey, pendingKey;
        int shownNumber;
        float changedAt, spokeAt, scanAt;
        bool reminded, othersSpeaking;
        AudioSource[] sources = System.Array.Empty<AudioSource>();

        public string LastSpokenKey { get; private set; } = "";
        public string LastSpokenText { get; private set; } = "";
        public bool Speaking => voice != null && voice.isPlaying;
        public int Successes { get; private set; }
        public int SpokenCount { get; private set; }
        public bool Waiting => pendingKey != null;

        /// <summary>Repite la instruccion del paso actual (boton "Repetir" de la muñeca).</summary>
        public void Repeat()
        {
            if (shownKey == null) return;
            pendingKey = shownKey; changedAt = Time.unscaledTime - SettleSeconds; reminded = false;
        }

        public void Initialize(GuidedPracticeDirector owner)
        {
            director = owner;
            voice = Make("VITAL guide narrator", SpeechVolume);
            chime = Make("VITAL guide chime", .55f);
            success = SuccessClip();
        }

        AudioSource Make(string name, float volume)
        {
            var go = new GameObject(name, typeof(AudioSource)); go.transform.SetParent(transform, false);
            var source = go.GetComponent<AudioSource>();
            source.playOnAwake = false; source.spatialBlend = 0; source.volume = volume; source.priority = 20;
            return source;
        }

        void Update()
        {
            var step = director == null ? null : director.Current;
            if (step == null || string.IsNullOrEmpty(step.Key))
            {
                shownKey = null; pendingKey = null;
                if (voice != null && voice.isPlaying) voice.Stop();
                return;
            }
            float now = Time.unscaledTime;
            if (step.Key != shownKey)
            {
                bool forward = shownKey != null && (director.StepNumber > shownNumber || director.StepNumber == shownNumber && step.SubStep);
                if (forward) Succeed();
                shownKey = step.Key; shownNumber = director.StepNumber; changedAt = now; pendingKey = step.Key; reminded = false;
            }
            bool needScan = pendingKey != null || voice.isPlaying;
            if (needScan && now >= scanAt) { scanAt = now + .4f; othersSpeaking = OthersSpeaking(); }
            if (!needScan) othersSpeaking = false;

            if (pendingKey != null && now - changedAt > SettleSeconds && (!othersSpeaking || now - changedAt > MaxWaitSeconds))
            { Speak(pendingKey); pendingKey = null; }
            else if (pendingKey == null && !reminded && now - spokeAt > ReminderSeconds && !voice.isPlaying && !othersSpeaking)
            { reminded = true; Speak(shownKey); }
            // Duck the guide while anyone else is talking (their line is never covered by this one).
            float volume = voice.isPlaying && othersSpeaking ? DuckedVolume : SpeechVolume;
            voice.volume = Mathf.MoveTowards(voice.volume, volume, Time.unscaledDeltaTime * 3f);
        }

        void Speak(string key)
        {
            string patient = director.Rig?.Review?.Selected?.medical?.patientIdentity?.displayName ?? "";
            var clip = GuideTexts.Clip(key, patient);
            spokeAt = Time.unscaledTime;
            LastSpokenKey = key; LastSpokenText = GuideTexts.Spoken(key, patient);
            if (clip == null) return;
            voice.Stop(); voice.clip = clip; voice.Play();
            SpokenCount++;
        }

        void Succeed()
        {
            Successes++;
            if (chime != null && success != null) chime.PlayOneShot(success);
            MedicalHaptics.Pulse(.4f, .1f, "GuideStep");
        }

        bool OthersSpeaking()
        {
            sources = FindObjectsByType<AudioSource>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            foreach (var source in sources)
            {
                if (source == null || source == voice || source == chime || !source.isPlaying) continue;
                string name = source.gameObject.name;
                if (name.IndexOf("guide", System.StringComparison.OrdinalIgnoreCase) >= 0) continue;
                if (name.IndexOf("speech", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("voice", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("witness", System.StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return false;
        }

        /// <summary>Dos notas cortas ascendentes, generadas: no hace falta ningun recurso de audio.</summary>
        static AudioClip SuccessClip()
        {
            const int rate = 22050;
            int length = Mathf.RoundToInt(rate * .26f);
            var data = new float[length];
            void Note(float start, float frequency, float duration, float gain)
            {
                int first = Mathf.RoundToInt(start * rate), count = Mathf.RoundToInt(duration * rate);
                for (int i = 0; i < count && first + i < length; i++)
                {
                    float envelope = Mathf.Sin(Mathf.PI * i / count);
                    data[first + i] += Mathf.Sin(2 * Mathf.PI * frequency * i / rate) * envelope * envelope * gain;
                }
            }
            Note(0f, 784f, .13f, .5f);
            Note(.1f, 1175f, .16f, .45f);
            var clip = AudioClip.Create("Guide success chime", length, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        void OnDestroy()
        {
            if (success != null) Destroy(success);
        }
    }
}
