using UnityEngine;

namespace BreakMyBones
{
    /// <summary>
    /// Synthesizes dark-fantasy retro SFX and subtle ambient wind at runtime with zero external audio asset dependencies.
    /// All volumes route through MusicGain / SfxGain so settings sliders control them cleanly.
    /// </summary>
    public class ProceduralSfx : MonoBehaviour
    {
        public static ProceduralSfx Instance { get; private set; }

        [Range(0f, 1f)] public float musicGain = 0.45f;
        [Range(0f, 1f)] public float sfxGain = 0.50f;

        private const float MaxSfxLinearVolume = 0.35f;
        private const float MaxAmbientLinearVolume = 0.12f;

        private float EffectiveSfxGain => (sfxGain * sfxGain) * MaxSfxLinearVolume;
        private float EffectiveAmbientGain => (musicGain * musicGain) * MaxAmbientLinearVolume;

        private AudioSource _sfxSource;
        private AudioSource _ambientSource;

        private AudioClip _summonClip;
        private AudioClip _hitClip;
        private AudioClip _heavyHitClip;
        private AudioClip _bowShootClip;
        private AudioClip _spellCastClip;
        private AudioClip _healChimeClip;
        private AudioClip _warHornClip;
        private AudioClip _bonePickupClip;
        private AudioClip _soulMilestoneClip;
        private AudioClip _uiClickClip;
        private AudioClip _upgradeClip;
        private AudioClip _victoryClip;
        private AudioClip _defeatClip;
        private AudioClip _ambientClip;

        private float _lastSummonSfxTime;
        private float _lastHitSfxTime;
        private float _lastBowSfxTime;
        private float _lastSpellSfxTime;
        private float _lastHealSfxTime;
        private float _lastBoneSfxTime;

        private const string MusicVolPrefKey = "bmb_music_vol";
        private const string SfxVolPrefKey = "bmb_sfx_vol";

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;

            musicGain = Mathf.Clamp01(PlayerPrefs.GetFloat(MusicVolPrefKey, musicGain));
            sfxGain = Mathf.Clamp01(PlayerPrefs.GetFloat(SfxVolPrefKey, sfxGain));

            _sfxSource = gameObject.AddComponent<AudioSource>();
            _sfxSource.playOnAwake = false;
            _sfxSource.spatialBlend = 0f;

            _ambientSource = gameObject.AddComponent<AudioSource>();
            _ambientSource.playOnAwake = false;
            _ambientSource.loop = true;
            _ambientSource.spatialBlend = 0f;

            BuildClips();

            if (MusicManager.Instance == null)
                gameObject.AddComponent<MusicManager>();

            _ambientSource.clip = _ambientClip;
            _ambientSource.volume = EffectiveAmbientGain;
            if (MusicManager.Instance == null || !MusicManager.Instance.HasMusicClips)
                _ambientSource.Play();
        }

        public void SetMusicGain(float value)
        {
            musicGain = Mathf.Clamp01(value);
            PlayerPrefs.SetFloat(MusicVolPrefKey, musicGain);
            MusicManager.Instance?.SetMusicVolume(musicGain);
            if (_ambientSource != null && _ambientSource.isPlaying)
                _ambientSource.volume = EffectiveAmbientGain;
        }

        public void SetSfxGain(float value)
        {
            sfxGain = Mathf.Clamp01(value);
            PlayerPrefs.SetFloat(SfxVolPrefKey, sfxGain);
        }

        public void PlaySummon()
        {
            if (Time.unscaledTime - _lastSummonSfxTime < 0.055f) return;
            _lastSummonSfxTime = Time.unscaledTime;
            PlayOneShotVaried(_summonClip, 0.48f, 0.92f, 1.12f);
        }

        public void PlayHit(bool heavy = false)
        {
            if (Time.unscaledTime - _lastHitSfxTime < 0.045f) return;
            _lastHitSfxTime = Time.unscaledTime;
            PlayOneShotVaried(heavy ? _heavyHitClip : _hitClip, heavy ? 0.55f : 0.30f, 0.88f, 1.14f);
        }

        public void PlayBowShoot()
        {
            if (Time.unscaledTime - _lastBowSfxTime < 0.05f) return;
            _lastBowSfxTime = Time.unscaledTime;
            PlayOneShotVaried(_bowShootClip, 0.26f, 0.90f, 1.16f);
        }

        public void PlaySpellCast()
        {
            if (Time.unscaledTime - _lastSpellSfxTime < 0.07f) return;
            _lastSpellSfxTime = Time.unscaledTime;
            PlayOneShotVaried(_spellCastClip, 0.34f, 0.88f, 1.14f);
        }

        public void PlayHealChime()
        {
            if (Time.unscaledTime - _lastHealSfxTime < 0.12f) return;
            _lastHealSfxTime = Time.unscaledTime;
            PlayOneShotVaried(_healChimeClip, 0.32f, 0.95f, 1.10f);
        }

        public void PlayBonePickup()
        {
            if (Time.unscaledTime - _lastBoneSfxTime < 0.04f) return;
            _lastBoneSfxTime = Time.unscaledTime;
            PlayOneShotVaried(_bonePickupClip, 0.40f, 0.94f, 1.10f);
        }

        public void PlaySoulMilestone()
        {
            if (_sfxSource == null || _soulMilestoneClip == null || sfxGain <= 0.001f) return;
            _sfxSource.PlayOneShot(_soulMilestoneClip, EffectiveSfxGain * 0.85f);
        }

        public void PlayWarHorn()
        {
            if (_sfxSource == null || _warHornClip == null || sfxGain <= 0.001f) return;
            _sfxSource.pitch = Random.Range(0.95f, 1.05f);
            _sfxSource.PlayOneShot(_warHornClip, EffectiveSfxGain * 0.62f);
        }

        public void PlayUiClick() => PlayOneShotVaried(_uiClickClip, 0.45f, 0.96f, 1.04f);
        public void PlayUpgrade() => PlayOneShotVaried(_upgradeClip, 0.65f, 0.97f, 1.05f);
        public void PlayVictory()
        {
            if (_sfxSource == null || _victoryClip == null || sfxGain <= 0.001f) return;
            _sfxSource.PlayOneShot(_victoryClip, EffectiveSfxGain * 0.9f);
        }
        public void PlayDefeat()
        {
            if (_sfxSource == null || _defeatClip == null || sfxGain <= 0.001f) return;
            _sfxSource.PlayOneShot(_defeatClip, EffectiveSfxGain * 0.75f);
        }

        private void PlayOneShotVaried(AudioClip clip, float baseVol, float minPitch, float maxPitch)
        {
            if (_sfxSource == null || clip == null || sfxGain <= 0.001f) return;
            _sfxSource.pitch = Random.Range(minPitch, maxPitch);
            _sfxSource.PlayOneShot(clip, baseVol * EffectiveSfxGain);
        }

        private void BuildClips()
        {
            const int sr = 44100;
            _summonClip = CreateSweep(sr, 0.11f, 190f, 420f, 0.35f, true);
            _hitClip = CreateImpact(sr, 0.065f, 160f, 0.55f);
            _heavyHitClip = CreateImpact(sr, 0.12f, 95f, 0.75f);
            _bowShootClip = CreateSweep(sr, 0.075f, 640f, 240f, 0.28f, true);
            _spellCastClip = CreateSweep(sr, 0.14f, 520f, 160f, 0.40f, false);
            _healChimeClip = CreateTriad(sr, new[] { 523.25f, 659.25f, 783.99f }, 0.07f);
            _warHornClip = CreateTriad(sr, new[] { 146.83f, 220.0f }, 0.22f);
            _bonePickupClip = CreateSweep(sr, 0.085f, 740f, 1220f, 0.08f, false);
            _uiClickClip = CreateImpact(sr, 0.028f, 520f, 0.25f);
            _upgradeClip = CreateTriad(sr, new[] { 440f, 554.37f, 659.25f }, 0.09f);
            _soulMilestoneClip = CreateTriad(sr, new[] { 293.66f, 440f, 587.33f, 880f }, 0.13f);
            _victoryClip = CreateTriad(sr, new[] { 523.25f, 659.25f, 783.99f, 1046.5f }, 0.16f);
            _defeatClip = CreateTriad(sr, new[] { 392f, 349.23f, 293.66f, 220f }, 0.16f);
            _ambientClip = CreateAmbientBed(sr, 5.0f);
        }

        private static AudioClip CreateSweep(int sr, float duration, float fStart, float fEnd, float noiseMix, bool softSquare)
        {
            int count = Mathf.Max(64, Mathf.RoundToInt(sr * duration));
            float[] data = new float[count];
            float phase = 0f;
            var rng = new System.Random(1337);
            for (int i = 0; i < count; i++)
            {
                float t = i / (float)count;
                float freq = Mathf.Lerp(fStart, fEnd, t * t);
                phase += freq / sr;
                float tone = Mathf.Sin(phase * Mathf.PI * 2f);
                if (softSquare) tone = Mathf.Clamp(tone * 1.8f, -1f, 1f);
                float noise = ((float)rng.NextDouble() * 2f - 1f);
                float env = (1f - t) * Envelope5ms(i, count, sr);
                data[i] = Mathf.Lerp(tone, noise, noiseMix) * env * 0.6f;
            }
            var clip = AudioClip.Create("Sweep", count, 1, sr, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip CreateImpact(int sr, float duration, float freq, float noiseMix)
        {
            int count = Mathf.Max(64, Mathf.RoundToInt(sr * duration));
            float[] data = new float[count];
            float phase = 0f;
            var rng = new System.Random((int)(freq * 10));
            for (int i = 0; i < count; i++)
            {
                float t = i / (float)count;
                float f = Mathf.Lerp(freq, freq * 0.35f, t);
                phase += f / sr;
                float tone = Mathf.Sin(phase * Mathf.PI * 2f);
                float noise = ((float)rng.NextDouble() * 2f - 1f);
                float decay = Mathf.Pow(1f - t, 2.2f) * Envelope5ms(i, count, sr);
                data[i] = Mathf.Lerp(tone, noise, noiseMix) * decay * 0.7f;
            }
            var clip = AudioClip.Create("Impact", count, 1, sr, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip CreateTriad(int sr, float[] notes, float noteDuration)
        {
            float totalDur = notes.Length * noteDuration + 0.08f;
            int count = Mathf.RoundToInt(sr * totalDur);
            float[] data = new float[count];
            for (int n = 0; n < notes.Length; n++)
            {
                int start = Mathf.RoundToInt(n * noteDuration * 0.85f * sr);
                int len = Mathf.RoundToInt(noteDuration * 1.35f * sr);
                float phase = 0f;
                for (int i = 0; i < len && (start + i) < count; i++)
                {
                    float t = i / (float)len;
                    phase += notes[n] / sr;
                    float sample = (Mathf.Sin(phase * Mathf.PI * 2f) * 0.75f + Mathf.Sin(phase * Mathf.PI * 4f) * 0.25f);
                    float env = (1f - t) * Envelope5ms(i, len, sr);
                    data[start + i] = Mathf.Clamp(data[start + i] + sample * env * 0.42f, -1f, 1f);
                }
            }
            for (int i = 0; i < count; i++)
                data[i] *= Envelope5ms(i, count, sr);

            var clip = AudioClip.Create("Triad", count, 1, sr, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip CreateAmbientBed(int sr, float duration)
        {
            int count = Mathf.RoundToInt(sr * duration);
            float[] data = new float[count];
            var rng = new System.Random(42);
            float brown = 0f;
            for (int i = 0; i < count; i++)
            {
                float t = i / (float)count;
                float white = (float)rng.NextDouble() * 2f - 1f;
                brown = Mathf.Clamp(brown + white * 0.018f, -1f, 1f) * 0.996f;
                float drone = Mathf.Sin(t * Mathf.PI * 2f * 55f * duration) * 0.18f
                            + Mathf.Sin(t * Mathf.PI * 2f * 82.41f * duration) * 0.10f;
                float loopFade = Mathf.Sin(t * Mathf.PI);
                loopFade = Mathf.Clamp01(loopFade * 6f);
                data[i] = (brown * 0.35f + drone * 0.25f) * loopFade * 0.45f;
            }
            var clip = AudioClip.Create("AmbientBed", count, 1, sr, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static float Envelope5ms(int index, int total, int sr)
        {
            int fadeSamples = Mathf.Max(16, sr / 200);
            if (index < fadeSamples) return index / (float)fadeSamples;
            if (index > total - fadeSamples) return Mathf.Max(0f, (total - index) / (float)fadeSamples);
            return 1f;
        }
    }
}
