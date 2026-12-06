using System;
using System.Collections.Generic;
using MuckAscendant.Core;
using UnityEngine;

namespace MuckAscendant.Systems
{
    /// <summary>Plays the game's own sound clips, looked up once by name, through a fixed pool of audio sources.</summary>
    public sealed class Sfx : MonoBehaviour
    {
        public const string FireImpact = "FireHit", FireLaunch = "Fireball_Start", FireExplosion = "Fireball_hit", Electric = "ElectroHitFx",
            Water = "WaterHitFx", Wind = "WindHitFx", Whoosh = "WindFlyby", Spin = "SwordSpin", Charge = "SwordCharge", Slam = "SwordHitGround",
            Roar = "Dragon_roar", Titan = "TitanSpawn", Rock = "RockImpactLoud", Magic = "MagicLaunch", Spawn = "EnemySpawn",
            Shatter = "ShrineDestruction", Armor = "Armor", Reward = "pickup_orange", LaserCharge = "ChargeLaser", LaserHit = "LaserHit",
            SpikeCharge = "SpikeCharge", Spikes = "SpikesStart", Snipe = "Snipe", Swing = "Swing2", Crit = "Hit_crit";

        private const int PoolSize = 20;

        private static Sfx instance;

        private readonly AudioSource[] pool = new AudioSource[PoolSize];
        private readonly Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>(StringComparer.Ordinal);
        private int next;
        private bool indexed;

        private void Awake()
        {
            instance = this;
            for (int i = 0; i < PoolSize; i++)
            {
                var go = new GameObject("Sfx" + i);
                go.transform.SetParent(transform, false);
                AudioSource source = go.AddComponent<AudioSource>();
                source.playOnAwake = false;
                source.rolloffMode = AudioRolloffMode.Linear;
                source.minDistance = 6f;
                source.dopplerLevel = 0f;
                pool[i] = source;
            }
            Session.Starting += () => indexed = false;
        }

        /// <param name="reach">Distance at which the sound has faded to nothing.</param>
        public static void Play(string clip, Vector3 position, float volume = 1f, float pitch = 1f, float reach = 70f)
        {
            if (instance != null) instance.PlayInternal(clip, position, volume, pitch, reach, 1f);
        }

        /// <summary>Same loudness everywhere: announcements and feedback for the local player.</summary>
        public static void PlayFlat(string clip, float volume = 1f, float pitch = 1f)
        {
            if (instance != null) instance.PlayInternal(clip, Vector3.zero, volume, pitch, 100f, 0f);
        }

        private void PlayInternal(string name, Vector3 position, float volume, float pitch, float reach, float spatial)
        {
            volume *= ModConfig.EffectVolume.Value;
            if (volume <= 0.001f) return;
            if (!indexed) Index();
            AudioClip clip;
            if (!clips.TryGetValue(name, out clip) || clip == null) return;

            AudioSource source = pool[next];
            next = (next + 1) % PoolSize;
            source.Stop();
            source.transform.position = position;
            source.clip = clip;
            source.volume = volume;
            source.pitch = pitch * UnityEngine.Random.Range(0.96f, 1.04f);
            source.maxDistance = reach;
            source.spatialBlend = spatial;
            source.Play();
        }

        private void Index()
        {
            indexed = true;
            clips.Clear();
            foreach (AudioClip clip in Resources.FindObjectsOfTypeAll<AudioClip>())
                if (clip != null && !clips.ContainsKey(clip.name)) clips.Add(clip.name, clip);
        }
    }
}
