using System.Collections.Generic;
using UnityEngine;

namespace DogRace
{
    /// <summary>
    /// Speed pad ("zoomies strip") or jump pad on the track. Racers are kinematic, so pads test racer positions
    /// against their own oriented box instead of using physics triggers. Visuals: the arrow/target pieces under
    /// <see cref="arrows"/> scroll and pulse; the pad flashes and squashes when someone uses it.
    /// </summary>
    public class TrackPad : MonoBehaviour
    {
        public enum Kind { Speed, Jump }

        public static readonly List<TrackPad> All = new();

        public Kind kind = Kind.Speed;
        [Tooltip("Local half extents of the activation box (pad centre at the transform, +Z = travel direction).")]
        public Vector3 halfExtents = new(1.6f, 1.2f, 2f);
        [Header("Speed")]
        public int boostTier = 2;
        [Header("Jump")]
        public float launchVelocity = 9f;
        public float minExitSpeed = 15f;

        [Header("Visuals")]
        public Transform[] arrows;
        public Renderer[] glow;
        public Color glowColor = new(0.2f, 0.85f, 1f);
        public float arrowTravel = 1.2f;

        readonly Dictionary<DogRacerController, float> _cooldown = new();
        Vector3[] _arrowBase;
        float _flash;
        MaterialPropertyBlock _mpb;
        static readonly int EmissionId = Shader.PropertyToID("_EmissionColor");
        static readonly int BaseId = Shader.PropertyToID("_BaseColor");

        void OnEnable() => All.Add(this);
        void OnDisable() => All.Remove(this);

        void Awake()
        {
            _mpb = new MaterialPropertyBlock();
            if (arrows != null)
            {
                _arrowBase = new Vector3[arrows.Length];
                for (int i = 0; i < arrows.Length; i++) if (arrows[i]) _arrowBase[i] = arrows[i].localPosition;
            }
        }

        public bool Contains(Vector3 world)
        {
            Vector3 l = transform.InverseTransformPoint(world);
            return Mathf.Abs(l.x) <= halfExtents.x && Mathf.Abs(l.z) <= halfExtents.z && l.y > -0.4f && l.y < halfExtents.y * 2f;
        }

        /// <summary>Called by each racer every frame.</summary>
        public static void Process(DogRacerController r)
        {
            Vector3 p = r.transform.position;
            for (int i = 0; i < All.Count; i++)
            {
                var pad = All[i];
                if (!pad.Contains(p)) continue;
                if (pad._cooldown.TryGetValue(r, out float until) && Time.time < until) continue;
                pad._cooldown[r] = Time.time + 0.6f;
                pad._flash = 1f;
                if (pad.kind == Kind.Speed) r.PadBoost(pad.boostTier, pad.transform.forward);
                else r.PadLaunch(pad.launchVelocity, pad.minExitSpeed, pad.transform.forward);
            }
        }

        void Update()
        {
            float t = Time.time;
            _flash = Mathf.MoveTowards(_flash, 0, Time.deltaTime * 2.5f);
            if (arrows != null && _arrowBase != null)
            {
                for (int i = 0; i < arrows.Length; i++)
                {
                    if (!arrows[i]) continue;
                    if (kind == Kind.Speed)
                    {
                        // conveyor scroll in the travel direction, wrapping
                        float ph = Mathf.Repeat(t * 1.6f + i / (float)arrows.Length, 1f);
                        arrows[i].localPosition = _arrowBase[i] + Vector3.forward * (ph - 0.5f) * arrowTravel;
                        float s = Mathf.Sin(ph * Mathf.PI);
                        arrows[i].localScale = Vector3.one * Mathf.Lerp(0.6f, 1f, s) * (1 + _flash * 0.4f);
                    }
                    else
                    {
                        // jump pad: bounce like a coiled spring
                        float b = Mathf.Abs(Mathf.Sin(t * 4f + i)) * 0.15f + _flash * 0.5f;
                        arrows[i].localPosition = _arrowBase[i] + Vector3.up * b;
                    }
                }
            }
            if (glow != null)
            {
                float pulse = 0.55f + 0.45f * Mathf.Sin(t * 6f);
                Color e = glowColor * (0.6f + pulse * 0.8f + _flash * 3f);
                foreach (var g in glow)
                {
                    if (!g) continue;
                    g.GetPropertyBlock(_mpb);
                    _mpb.SetColor(EmissionId, e);
                    _mpb.SetColor(BaseId, Color.Lerp(glowColor, Color.white, _flash * 0.6f));
                    g.SetPropertyBlock(_mpb);
                }
            }
        }

        void OnDrawGizmos()
        {
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.color = kind == Kind.Speed ? new Color(0.2f, 0.8f, 1f, 0.4f) : new Color(1f, 0.5f, 0.1f, 0.4f);
            Gizmos.DrawCube(Vector3.up * halfExtents.y, halfExtents * 2f);
        }
    }
}
