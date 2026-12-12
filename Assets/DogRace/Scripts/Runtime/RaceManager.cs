using System.Collections.Generic;
using UnityEngine;

namespace DogRace
{
    /// <summary>Spawns the player + rivals on a grid, counts laps from track progress (logged; no new UI).</summary>
    public class RaceManager : MonoBehaviour
    {
        public TrackPath track;
        public GameObject racerPrefab;
        public ChaseCamera chaseCamera;
        public SpeedLines speedLines;
        public int rivals = 3;
        public int laps = 3;
        public float countdown = 2.5f;
        public AudioClip music;
        [Range(0, 1)] public float musicVolume = 0.3f;

        class Entry { public DogRacerController racer; public int lap; public float lastD; public bool finished; public string name; }
        readonly List<Entry> _entries = new();
        float _startTime;

        void Start()
        {
            if (!track || !racerPrefab) return;
            track.Rebuild();
            for (int i = 0; i <= rivals; i++)
            {
                float d = track.Wrap(-4f - i * 3.2f);
                float side = (i % 2 == 0 ? -1 : 1) * 1.6f;
                Vector3 tan = track.TangentAt(d);
                Vector3 pos = track.PointAt(d) + Vector3.Cross(Vector3.up, tan).normalized * side;
                var go = Instantiate(racerPrefab, pos, Quaternion.LookRotation(tan));
                go.name = i == 0 ? "Player Dog" : $"Rival Dog {i}";
                var r = go.GetComponent<DogRacerController>();
                r.track = track;
                var fx = go.GetComponentInChildren<DogFX>();
                if (i == 0)
                {
                    var pi = go.GetComponent<PlayerDogInput>();
                    if (!pi) pi = go.AddComponent<PlayerDogInput>();
                    r.InputSource = pi;
                    if (chaseCamera) { chaseCamera.target = r; chaseCamera.body = go.GetComponentInChildren<DogBodyDynamics>(); chaseCamera.Snap(); }
                    if (speedLines) speedLines.target = r;
                }
                else
                {
                    var p = go.GetComponent<PlayerDogInput>();
                    if (p) Destroy(p);
                    var ai = go.AddComponent<AIDogInput>();
                    ai.track = track;
                    ai.lane = side * 0.6f;
                    ai.skill = Random.Range(0.75f, 0.95f);
                    r.InputSource = ai;
                    r.speedMultiplier = Random.Range(0.9f, 0.97f);
                    if (fx) fx.isPlayer = false;
                }
                r.Teleport(pos, Quaternion.LookRotation(tan).eulerAngles.y);
                r.Frozen = true;
                _entries.Add(new Entry { racer = r, lastD = d, name = go.name, lap = 0 });
            }
            _startTime = Time.time + countdown;
            if (music)
            {
                var a = gameObject.AddComponent<AudioSource>();
                a.clip = music; a.loop = true; a.volume = musicVolume; a.Play();
            }
            Debug.Log($"[DogRace] {laps} laps, {rivals} rivals. Go in {countdown:0.0}s! W/RT run, S/LT brake, A/D steer, Space/A hop + hold to drift, C side-cam.");
        }

        void Update()
        {
            if (_startTime > 0 && Time.time >= _startTime)
            {
                _startTime = -1;
                foreach (var e in _entries) e.racer.Frozen = false;
                ChaseCamera.Instance?.AddTrauma(0.2f);
                Debug.Log("[DogRace] GO!");
            }
            SeparateRacers();
            foreach (var e in _entries)
            {
                if (e.finished || e.racer.TrackDistance < 0) continue;
                float d = e.racer.TrackDistance;
                float L = track.Length;
                if (e.lastD > L * 0.8f && d < L * 0.2f)
                {
                    e.lap++;
                    if (e.lap >= laps) { e.finished = true; Debug.Log($"[DogRace] {e.name} finished!"); }
                    else Debug.Log($"[DogRace] {e.name} lap {e.lap + 1}/{laps}");
                }
                else if (e.lastD < L * 0.2f && d > L * 0.8f) e.lap--;
                e.lastD = d;
            }
        }

        /// <summary>Cheap racer-vs-racer shoulder bumps.</summary>
        void SeparateRacers()
        {
            for (int i = 0; i < _entries.Count; i++)
                for (int j = i + 1; j < _entries.Count; j++)
                {
                    var a = _entries[i].racer; var b = _entries[j].racer;
                    Vector3 d = b.transform.position - a.transform.position; d.y = 0;
                    float m = d.magnitude;
                    if (m < 0.9f && m > 1e-3f)
                    {
                        Vector3 n = d / m;
                        float push = (0.9f - m) * 4f;
                        a.ApplyImpulse(-n * push);
                        b.ApplyImpulse(n * push);
                    }
                }
        }
    }
}
