using UnityEngine;

namespace EmergencyVR.Medical.Interaction
{
    public sealed class MedicalProcedureAudio : MonoBehaviour
    {
        AudioSource cues,breath,metro;AudioClip tone,noise,tick;
        // CPR metronome: a soft wooden click at a fixed rate while the learner compresses.
        bool metronomeOn;float metronomeInterval=60f/110,nextTick,metronomeStartedAt,lastTickAt;int ticks;
        public bool MetronomeOn => metronomeOn;
        public int MetronomeTicks => ticks;
        public void Initialize(Transform patient)
        {
            cues=Source(transform,.24f);breath=Source(patient,.09f);
            metro=Source(patient,.20f);tick=MakeTick();
            tone=MakeTone();noise=MakeNoise("Vital procedural breath",1);
            breath.clip=noise;breath.loop=true;
        }
        AudioSource Source(Transform parent,float volume){var go=new GameObject("Vital audio",typeof(AudioSource));go.transform.SetParent(parent,false);var source=go.GetComponent<AudioSource>();source.spatialBlend=1;source.rolloffMode=AudioRolloffMode.Linear;source.minDistance=.7f;source.maxDistance=10;source.volume=volume;source.playOnAwake=false;return source;}
        static AudioClip MakeTone(){int rate=22050;var samples=new float[rate/5];for(int i=0;i<samples.Length;i++){float t=(float)i/samples.Length;samples[i]=Mathf.Sin(2*Mathf.PI*800*i/rate)*Mathf.Sin(t*Mathf.PI)*.3f;}var clip=AudioClip.Create("Vital generated device cue",samples.Length,1,rate,false);clip.SetData(samples,0);return clip;}
        // Short, dry click (damped 1.4 + 2.9 kHz partials, 45 ms): audible over the room without sounding like an alarm.
        static AudioClip MakeTick(){int rate=22050;var samples=new float[rate*45/1000];for(int i=0;i<samples.Length;i++){float t=(float)i/rate;float env=Mathf.Exp(-t*95);samples[i]=(Mathf.Sin(2*Mathf.PI*1400*t)*.7f+Mathf.Sin(2*Mathf.PI*2900*t)*.3f)*env*.6f;}var clip=AudioClip.Create("Vital CPR metronome tick",samples.Length,1,rate,false);clip.SetData(samples,0);return clip;}
        /// <summary>Starts or stops the compression metronome. It begins with a click at once and then keeps its own steady clock.</summary>
        public void SetMetronome(bool on,float perMinute=110)
        {
            if(metro==null||on==metronomeOn)return;
            metronomeOn=on;
            if(on)
            {
                metronomeInterval=60f/Mathf.Clamp(perMinute,40,200);nextTick=Time.unscaledTime;metronomeStartedAt=Time.unscaledTime;ticks=0;lastTickAt=0;
                Debug.Log("[CPR-METRONOME] START "+perMinute.ToString("0")+"/min (interval "+metronomeInterval.ToString("0.000")+" s) t="+Time.unscaledTime.ToString("0.00"));
            }
            else
            {
                float span=lastTickAt-metronomeStartedAt;
                Debug.Log("[CPR-METRONOME] STOP t="+Time.unscaledTime.ToString("0.00")+" ticks="+ticks+(ticks>1&&span>0?" measured="+((ticks-1)*60f/span).ToString("0.0")+"/min":""));
            }
        }
        void Update()
        {
            if(!metronomeOn||metro==null||AudioListener.pause||Time.timeScale<=0)return;
            float now=Time.unscaledTime;
            if(now<nextTick)return;
            float previous=lastTickAt;
            metro.PlayOneShot(tick,1);ticks++;lastTickAt=now;
            // Never queue a burst after a long frame: skip the missed ticks.
            nextTick=Mathf.Max(nextTick+metronomeInterval,now-metronomeInterval*.5f+.001f);
            if(ticks<=3||ticks%10==0)Debug.Log("[CPR-METRONOME] tick "+ticks+" t="+now.ToString("0.000")+(ticks>1?" dt="+(now-previous).ToString("0.000")+" ("+(60f/(now-previous)).ToString("0.0")+"/min)":""));
        }
        static AudioClip MakeNoise(string name,int seed){int rate=22050;var random=new System.Random(seed);var samples=new float[rate*3];float filtered=0;for(int i=0;i<samples.Length;i++){filtered=Mathf.Lerp(filtered,(float)random.NextDouble()*2-1,.08f);float phase=(float)i/samples.Length;samples[i]=filtered*.3f*Mathf.Pow(Mathf.Sin(phase*Mathf.PI),2);}var clip=AudioClip.Create(name,samples.Length,1,rate,false);clip.SetData(samples,0);return clip;}
        public void SetPatient(PatientSnapshot p,bool runtimeRespiratoryPhase=false)
        {
            // Stage B exposes the shared phase; voiced/phase-driven breathing is integrated in G.
            // Do not play the legacy independent loop over a v2 runtime-owned respiratory cycle.
            if(runtimeRespiratoryPhase){breath.Stop();return;}
            if(p==null||p.respiration=="absent"||p.respiratoryRate<=0){breath.Stop();return;}
            breath.pitch=Mathf.Clamp((float)p.respiratoryRate/20,.5f,2);breath.volume=p.respiration=="fast"?.12f:.05f;if(!breath.isPlaying)breath.Play();
        }
        public void Pulse(float duration,float frequency){if(cues==null)return;cues.pitch=frequency/800;cues.PlayOneShot(tone,Mathf.Clamp(duration/.12f,.2f,1));}
        void OnDestroy(){if(tone!=null)Destroy(tone);if(tick!=null)Destroy(tick);if(metro!=null)Destroy(metro.gameObject);if(noise!=null)Destroy(noise);if(breath!=null)Destroy(breath.gameObject);}
    }
}
