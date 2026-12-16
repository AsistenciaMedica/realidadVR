using System;
using System.Collections;
using System.IO;
using System.Linq;
using Unity.Collections;
using UnityEngine;

namespace EmergencyVR.Desktop
{
    /// <summary>
    /// Gameplay video capture for client demos (-vital-video &lt;dir&gt;). Records what the player sees, one JPG per frame at a
    /// fixed 30 fps, and the game's own sound in sync through AudioRenderer (frames/00001.jpg… and audio.wav), so the
    /// video is smooth whatever the PC can render in real time. With -vital-quest-look the headset view is re-framed to a
    /// 16:9 window with the headset's horizontal field of view. Nothing changes when the flag is absent.
    /// </summary>
    [DefaultExecutionOrder(1000)]
    public sealed class GameplayVideoRecorder : MonoBehaviour
    {
        public const string Flag = "-vital-video";
        const int Fps = 30;
        const float HeadsetHorizontalFov = 100f;

        string root, framesDir;
        int frame, width = 1920, height = 1080, channels, sampleRate;
        Texture2D grab;
        FileStream audio;
        long audioSamples;
        NativeArray<float> buffer;
        bool audioOn, finished;

        public static bool Active { get; private set; }
        /// <summary>Frames written so far (1-based file index of the last frame); lets other tools log cut points.</summary>
        public static int FramesWritten { get; private set; }
        static float clockOrigin;
        /// <summary>While recording, the clock of the video (frames / 30) instead of the wall clock. Scripted input (the
        /// autopilot) and timing-sensitive gameplay (CPR rate, hand gestures) then agree with what the video shows even when
        /// the machine renders well below 30 fps. Outside a recording it is exactly Time.unscaledTime.</summary>
        public static float Clock => Active ? clockOrigin + FramesWritten / (float)Fps : Time.unscaledTime;
        public static double ClockDouble => Active ? clockOrigin + FramesWritten / (double)Fps : Time.unscaledTimeAsDouble;
        public static float ClockDelta => Active ? 1f / Fps : Time.unscaledDeltaTime;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Install()
        {
            var args = System.Environment.GetCommandLineArgs();
            int index = Array.IndexOf(args, Flag);
            if (index < 0 || index + 1 >= args.Length || args[index + 1].StartsWith("-")) return;
            var go = new GameObject("VITAL gameplay video recorder");
            DontDestroyOnLoad(go);
            var recorder = go.AddComponent<GameplayVideoRecorder>();
            recorder.root = args[index + 1];
            int size = Array.IndexOf(args, "-vital-video-size");
            if (size >= 0 && size + 1 < args.Length)
            {
                var parts = args[size + 1].Split('x');
                if (parts.Length == 2 && int.TryParse(parts[0], out var w) && int.TryParse(parts[1], out var h)) { recorder.width = w; recorder.height = h; }
            }
        }

        void Start()
        {
            clockOrigin = Time.unscaledTime; FramesWritten = 0; Active = true;
            framesDir = Path.Combine(root, "frames");
            Directory.CreateDirectory(framesDir);
            Time.captureFramerate = Fps;
            QualitySettings.vSyncCount = 0;
            Application.runInBackground = true;
            Screen.SetResolution(width, height, FullScreenMode.Windowed);

            sampleRate = AudioSettings.outputSampleRate;
            channels = ChannelCount(AudioSettings.speakerMode);
            audio = new FileStream(Path.Combine(root, "audio.wav"), FileMode.Create, FileAccess.Write);
            WriteWavHeader(audio, 0);
            audioOn = AudioRenderer.Start();
            if (!audioOn) Debug.LogWarning("VITAL_VIDEO: AudioRenderer could not start; the video will be silent.");
            StartCoroutine(Capture());
            Debug.Log($"VITAL_VIDEO start {width}x{height} @{Fps}fps audio={(audioOn ? sampleRate + "Hz x" + channels : "off")} → {root}");
        }

        void LateUpdate()
        {
            // The headset simulation renders a tall single-eye view; for the video keep the headset's horizontal field.
            var sim = QuestLookSimulation.Instance;
            if (sim != null && sim.View != null)
            {
                if (Screen.width != width || Screen.height != height) Screen.SetResolution(width, height, FullScreenMode.Windowed);
                float aspect = (float)width / height;
                sim.View.aspect = aspect;
                sim.View.fieldOfView = Camera.HorizontalToVerticalFieldOfView(HeadsetHorizontalFov, aspect);
            }
        }

        IEnumerator Capture()
        {
            var end = new WaitForEndOfFrame();
            while (!finished)
            {
                yield return end;
                int w = Screen.width, h = Screen.height;
                if (w != width || h != height) { DrainAudio(); continue; }   // the window is still resizing: no frame yet
                if (grab == null) grab = new Texture2D(w, h, TextureFormat.RGB24, false);
                grab.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
                File.WriteAllBytes(Path.Combine(framesDir, (++frame).ToString("00000") + ".jpg"), grab.EncodeToJPG(92)); FramesWritten = frame;
                DrainAudio();
            }
        }

        void DrainAudio()
        {
            if (!audioOn || audio == null) return;
            int count = AudioRenderer.GetSampleCountForCaptureFrame();
            if (count <= 0) return;
            int length = count * channels;
            if (!buffer.IsCreated || buffer.Length != length)
            {
                if (buffer.IsCreated) buffer.Dispose();
                buffer = new NativeArray<float>(length, Allocator.Persistent);
            }
            AudioRenderer.Render(buffer);
            var bytes = new byte[length * 4];
            Buffer.BlockCopy(buffer.ToArray(), 0, bytes, 0, bytes.Length);
            audio.Write(bytes, 0, bytes.Length);
            audioSamples += length;
        }

        void Finish()
        {
            if (finished) return;
            finished = true;
            if (audioOn) AudioRenderer.Stop();
            if (buffer.IsCreated) buffer.Dispose();
            if (audio != null)
            {
                audio.Seek(0, SeekOrigin.Begin);
                WriteWavHeader(audio, audioSamples);
                audio.Dispose(); audio = null;
            }
            File.WriteAllText(Path.Combine(root, "video.txt"),
                $"frames={frame}\nfps={Fps}\nsize={width}x{height}\naudio={(audioOn ? "on" : "off")}\nsampleRate={sampleRate}\nchannels={channels}\nseconds={frame / (float)Fps:0.0}\n");
            Debug.Log($"VITAL_VIDEO done frames={frame} audioSeconds={(channels > 0 && sampleRate > 0 ? audioSamples / (double)channels / sampleRate : 0):0.0}");
        }

        void OnApplicationQuit() => Finish();
        void OnDestroy() => Finish();

        static int ChannelCount(AudioSpeakerMode mode)
        {
            switch (mode)
            {
                case AudioSpeakerMode.Mono: return 1;
                case AudioSpeakerMode.Quad: return 4;
                case AudioSpeakerMode.Surround: return 5;
                case AudioSpeakerMode.Mode5point1: return 6;
                case AudioSpeakerMode.Mode7point1: return 8;
                default: return 2;
            }
        }

        // 32-bit float PCM (format 3), which ffmpeg reads directly.
        void WriteWavHeader(Stream stream, long samples)
        {
            long dataBytes = samples * 4;
            using (var w = new BinaryWriter(stream, System.Text.Encoding.ASCII, true))
            {
                w.Write("RIFF".ToCharArray()); w.Write((int)(36 + dataBytes)); w.Write("WAVE".ToCharArray());
                w.Write("fmt ".ToCharArray()); w.Write(16); w.Write((short)3); w.Write((short)channels);
                w.Write(sampleRate); w.Write(sampleRate * channels * 4); w.Write((short)(channels * 4)); w.Write((short)32);
                w.Write("data".ToCharArray()); w.Write((int)dataBytes);
            }
        }
    }
}
