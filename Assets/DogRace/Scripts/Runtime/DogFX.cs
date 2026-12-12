using UnityEngine;

namespace DogRace
{
    /// <summary>
    /// Game juice for one racer, all from existing art (Synty soft-circle / leaf textures):
    ///  footstep dust puffs on real paw contacts (scaled by speed & surface), drift dirt spray + scuff trails,
    ///  mini-turbo sparks per tier, boost burst + body trail, landing dust ring, hedge-bump leaves + hitstop,
    ///  camera trauma & gamepad rumble (player only).
    /// </summary>
    [DefaultExecutionOrder(60)]
    public class DogFX : MonoBehaviour
    {
        public DogRacerController racer;
        public Transform[] paws = new Transform[4];   // FL, FR, HL, HR (toe bones)
        public Transform trailAnchor;
        public bool isPlayer = true;

        [Header("Materials (existing art)")]
        public Material dustMaterial;    // soft circle, alpha blended
        public Material sparkMaterial;   // circle, additive
        public Material leafMaterial;
        public Material trailMaterial;

        [Header("Colours")]
        public Color dirtDust = new(0.62f, 0.52f, 0.38f, 0.55f);
        public Color grassDust = new(0.45f, 0.5f, 0.3f, 0.45f);
        public Color[] tierColors = { new(0.35f, 0.7f, 1f), new(1f, 0.55f, 0.1f), new(0.85f, 0.3f, 1f) };

        [Header("Tuning")]
        public float contactHeight = 0.07f;
        public float footTrauma = 0.035f;

        ParticleSystem _dust, _spark, _leaf;
        TrailRenderer _trail;
        readonly bool[] _down = new bool[4];
        readonly float[] _lastStep = new float[4];
        float _sparkAcc, _sprayAcc, _scrabAcc, _roostAcc;

        void Reset() => racer = GetComponentInParent<DogRacerController>();

        void Awake()
        {
            _dust = MakeSystem("Dust", dustMaterial, 0.45f, 0.75f, -0.15f, 0.35f);
            _spark = MakeSystem("Sparks", sparkMaterial, 0.18f, 0.35f, 0.8f, 0.06f);
            _leaf = MakeSystem("Leaves", leafMaterial, 1.2f, 2.0f, 0.6f, 0.12f);
            var rot = _leaf.rotationOverLifetime; rot.enabled = true; rot.z = new ParticleSystem.MinMaxCurve(-4, 4);
            if (trailAnchor)
            {
                _trail = trailAnchor.gameObject.AddComponent<TrailRenderer>();
                _trail.time = 0.35f;
                _trail.minVertexDistance = 0.1f;
                _trail.widthCurve = new AnimationCurve(new Keyframe(0, 0.32f), new Keyframe(1, 0));
                _trail.sharedMaterial = trailMaterial;
                _trail.emitting = false;
                _trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
        }

        ParticleSystem MakeSystem(string n, Material m, float lifeMin, float lifeMax, float gravity, float size)
        {
            var go = new GameObject(n);
            go.transform.SetParent(transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(lifeMin, lifeMax);
            main.startSpeed = 0;
            main.startSize = size;
            main.gravityModifier = gravity;
            main.maxParticles = 600;
            main.playOnAwake = false;
            var em = ps.emission; em.enabled = false;
            var shape = ps.shape; shape.enabled = false;
            var sol = ps.sizeOverLifetime; sol.enabled = true;
            sol.size = new ParticleSystem.MinMaxCurve(1, new AnimationCurve(new Keyframe(0, 0.5f), new Keyframe(0.3f, 1f), new Keyframe(1, 1.6f)));
            var col = ps.colorOverLifetime; col.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) },
                new[] { new GradientAlphaKey(1, 0), new GradientAlphaKey(0.8f, 0.4f), new GradientAlphaKey(0, 1) });
            col.color = grad;
            var lim = ps.limitVelocityOverLifetime; lim.enabled = true; lim.drag = 2.5f; lim.multiplyDragByParticleSize = false;
            var r = ps.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = m;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            ps.Play();
            return ps;
        }

        void OnEnable()
        {
            if (!racer) return;
            racer.OnLand += Land;
            racer.OnBoost += Boost;
            racer.OnBump += Bump;
            racer.OnHop += Hop;
            racer.OnDriftStart += DriftStart;
            racer.OnTakeoff += Takeoff;
            racer.OnPad += Pad;
        }

        void OnDisable()
        {
            if (!racer) return;
            racer.OnLand -= Land;
            racer.OnBoost -= Boost;
            racer.OnBump -= Bump;
            racer.OnHop -= Hop;
            racer.OnDriftStart -= DriftStart;
            racer.OnTakeoff -= Takeoff;
            racer.OnPad -= Pad;
        }

        Color SurfaceDust => racer.OnTrack ? dirtDust : grassDust;

        void Emit(ParticleSystem ps, Vector3 pos, Vector3 vel, float size, Color c, float life = -1)
        {
            var ep = new ParticleSystem.EmitParams { position = pos, velocity = vel, startSize = size, startColor = c, applyShapeToPosition = false };
            if (life > 0) ep.startLifetime = life;
            ps.Emit(ep, 1);
        }

        void LateUpdate()
        {
            if (!racer) return;
            float dt = Time.deltaTime;
            float sp01 = racer.Speed01;
            Vector3 fwd = racer.transform.forward, right = racer.transform.right;
            float g = racer.GroundHeight;

            // ---- footfalls ----
            for (int i = 0; i < paws.Length; i++)
            {
                var p = paws[i];
                if (!p) continue;
                float h = p.position.y - g;
                bool down = h < contactHeight;
                if (down && !_down[i] && racer.Grounded && Mathf.Abs(racer.ForwardSpeed) > 1.5f && Time.time - _lastStep[i] > 0.12f)
                {
                    _lastStep[i] = Time.time;
                    Footfall(p.position, i, sp01);
                }
                _down[i] = down;
            }

            // ---- drift: spray, scuffs, sparks ----
            if (racer.IsSliding && racer.Grounded)
            {
                Vector3 outward = right * racer.SlideDir * -1f;
                _sprayAcc += dt * (55 + 50 * sp01);
                while (_sprayAcc >= 1)
                {
                    _sprayAcc -= 1;
                    var hp = paws[2 + Random.Range(0, 2)];
                    if (!hp) break;
                    Vector3 pos = new(hp.position.x, g + 0.05f, hp.position.z);
                    Vector3 v = (outward * Random.Range(1.5f, 3.5f) - fwd * Random.Range(0.5f, 2f) + Vector3.up * Random.Range(0.6f, 1.8f));
                    Emit(_dust, pos, v, Random.Range(0.18f, 0.42f), SurfaceDust);
                }
                Vector3 vdir = racer.Velocity; vdir.y = 0;
                for (int i = 0; i < 4; i++)
                {
                    if (!paws[i]) continue;
                    bool outside = (i % 2 == 1) == (racer.SlideDir < 0); // outside paws scrub hardest
                    if (i < 2 && !outside) continue;
                    var pp = paws[i].position;
                    SkidMarks.Instance?.Mark(GetInstanceID() * 8 + i, new Vector3(pp.x, g, pp.z), vdir, i < 2 ? 0.14f : 0.2f, racer.OnTrack ? 1f : 0.5f);
                }
                int tier = racer.SlideIntensity;
                if (tier > 0)
                {
                    _sparkAcc += dt * (35 + 20 * tier);
                    Color c = tierColors[tier - 1];
                    while (_sparkAcc >= 1)
                    {
                        _sparkAcc -= 1;
                        var hp = paws[2 + Random.Range(0, 2)];
                        if (!hp) break;
                        Vector3 v = outward * Random.Range(1f, 3f) - fwd * Random.Range(1f, 3f) + Vector3.up * Random.Range(1.5f, 3.5f);
                        Emit(_spark, new Vector3(hp.position.x, g + 0.08f, hp.position.z), v, Random.Range(0.04f, 0.09f) * (1 + 0.3f * tier), c);
                    }
                }
                if (isPlayer) GameFeel.Rumble(0.2f + 0.05f * racer.SlideIntensity, 0.1f, 0.05f);
            }
            else if (racer.Skidding)
            {
                Vector3 vdir = racer.Velocity; vdir.y = 0;
                for (int i = 0; i < 2; i++)
                {
                    if (!paws[i]) continue;
                    var pp = paws[i].position;
                    SkidMarks.Instance?.Mark(GetInstanceID() * 8 + 4 + i, new Vector3(pp.x, g, pp.z), vdir, 0.12f, 0.9f);
                    if (Random.value < 0.6f)
                        Emit(_dust, new Vector3(pp.x, g + 0.05f, pp.z), fwd * Random.Range(0.5f, 2f) + Vector3.up * Random.Range(0.3f, 1f) + right * Random.Range(-0.6f, 0.6f), Random.Range(0.15f, 0.3f), SurfaceDust);
                }
            }

            // understeer scrabble or braking while leaned: paws claw at the dirt, scuffs + dust
            if (racer.Grounded && !racer.IsSliding && (racer.Scrabbling || Mathf.Abs(racer.SlipAngle) > 6f))
            {
                Vector3 vdir = racer.Velocity; vdir.y = 0;
                for (int i = 0; i < 4; i++)
                {
                    if (!paws[i]) continue;
                    var pp = paws[i].position;
                    SkidMarks.Instance?.Mark(GetInstanceID() * 8 + i, new Vector3(pp.x, g, pp.z), vdir, 0.12f, 0.6f);
                }
                _scrabAcc += dt * 30f;
                while (_scrabAcc >= 1)
                {
                    _scrabAcc -= 1;
                    var hp = paws[Random.Range(0, 4)];
                    if (!hp) break;
                    Emit(_dust, new Vector3(hp.position.x, g + 0.04f, hp.position.z), -fwd * Random.Range(0.5f, 1.5f) + Vector3.up * Random.Range(0.3f, 0.9f) + right * Random.Range(-1f, 1f), Random.Range(0.14f, 0.3f), SurfaceDust);
                }
            }
            // launch wheelie: hind paws dig and roost dirt backwards like a spinning rear tyre
            if (racer.Grounded && racer.Wheelie > 0.15f && racer.ForwardSpeed > 0.5f)
            {
                _roostAcc += dt * 70f * racer.Wheelie;
                while (_roostAcc >= 1)
                {
                    _roostAcc -= 1;
                    var hp = paws[2 + Random.Range(0, 2)];
                    if (!hp) break;
                    Emit(_dust, new Vector3(hp.position.x, g + 0.05f, hp.position.z), -fwd * Random.Range(2f, 4.5f) + Vector3.up * Random.Range(0.8f, 2.2f) + right * Random.Range(-0.7f, 0.7f), Random.Range(0.12f, 0.3f), SurfaceDust);
                }
                Vector3 vd = racer.TravelForward;
                for (int i = 2; i < 4; i++)
                    if (paws[i]) { var pp = paws[i].position; SkidMarks.Instance?.Mark(GetInstanceID() * 8 + i, new Vector3(pp.x, g, pp.z), vd, 0.16f, 0.8f); }
            }

            if (_trail) _trail.emitting = racer.IsBoosting;
        }

        void Footfall(Vector3 pos, int paw, float sp01)
        {
            Vector3 fwd = racer.transform.forward, right = racer.transform.right;
            float g = racer.GroundHeight;
            int n = Mathf.RoundToInt(Mathf.Lerp(2, 7, sp01) * (racer.OnTrack ? 1f : 1.4f));
            bool hind = paw >= 2;
            for (int k = 0; k < n; k++)
            {
                Vector3 v = -fwd * racer.ForwardSpeed * Random.Range(0.05f, 0.16f) * (hind ? 1.4f : 0.8f)
                            + right * Random.Range(-0.8f, 0.8f) + Vector3.up * Random.Range(0.3f, 1.1f);
                Emit(_dust, new Vector3(pos.x, g + 0.04f, pos.z), v, Random.Range(0.12f, 0.28f) * (0.7f + sp01), SurfaceDust);
            }
            if (isPlayer)
            {
                ChaseCamera.Instance?.AddTrauma(footTrauma * sp01 * sp01 * (hind ? 1.3f : 0.7f));
                if (hind) GameFeel.Rumble(0.12f * sp01, 0.04f, 0.03f);
            }
        }

        void Land(float impact)
        {
            float k = Mathf.Clamp01(impact / 5f);
            float g = racer.GroundHeight;
            int n = Mathf.RoundToInt(8 + 14 * k);
            for (int i = 0; i < n; i++)
            {
                float a = i / (float)n * Mathf.PI * 2;
                Vector3 d = new(Mathf.Cos(a), 0, Mathf.Sin(a));
                Emit(_dust, racer.transform.position + d * 0.3f + Vector3.up * (g - racer.transform.position.y + 0.05f),
                    d * Random.Range(1.5f, 3f) + Vector3.up * Random.Range(0.2f, 0.8f), Random.Range(0.2f, 0.4f), SurfaceDust);
            }
            if (isPlayer)
            {
                ChaseCamera.Instance?.AddTrauma(0.12f + 0.25f * k);
                GameFeel.Rumble(0.3f + 0.3f * k, 0.1f, 0.08f);
            }
        }

        void Hop()
        {
            for (int i = 2; i < 4; i++)
                if (paws[i]) Footfall(paws[i].position, i, racer.Speed01);
        }

        void DriftStart(int dir)
        {
            if (isPlayer) ChaseCamera.Instance?.AddTrauma(0.1f);
        }

        void Takeoff()
        {
            for (int i = 2; i < 4; i++)
                if (paws[i]) Footfall(paws[i].position, i, Mathf.Max(0.6f, racer.Speed01));
            if (isPlayer) ChaseCamera.Instance?.AddTrauma(0.06f);
        }

        void Pad(TrackPad.Kind kind)
        {
            Vector3 c = racer.transform.position + Vector3.up * 0.2f;
            Color col = kind == TrackPad.Kind.Speed ? new Color(0.3f, 0.9f, 1f) : new Color(1f, 0.6f, 0.15f);
            int n = kind == TrackPad.Kind.Speed ? 24 : 34;
            for (int i = 0; i < n; i++)
            {
                float a = i / (float)n * Mathf.PI * 2;
                Vector3 d = new(Mathf.Cos(a), 0, Mathf.Sin(a));
                Vector3 vel = kind == TrackPad.Kind.Speed
                    ? -racer.TravelForward * Random.Range(3f, 7f) + d * 1.5f + Vector3.up * Random.Range(0.5f, 2f)
                    : d * Random.Range(2f, 4f) + Vector3.up * Random.Range(2f, 5f);
                Emit(_spark, c, vel, Random.Range(0.06f, 0.13f), col);
            }
            if (kind == TrackPad.Kind.Jump) Land(6f);
            if (isPlayer)
            {
                ChaseCamera.Instance?.KickFov(kind == TrackPad.Kind.Speed ? 7f : 4f);
                ChaseCamera.Instance?.AddTrauma(0.18f);
                GameFeel.Rumble(0.6f, 0.5f, 0.18f);
            }
        }

        void Boost(int tier)
        {
            Color c = tierColors[Mathf.Clamp(tier - 1, 0, 2)];
            Vector3 center = racer.transform.position + Vector3.up * 0.3f;
            int n = 14 + 8 * tier;
            for (int i = 0; i < n; i++)
            {
                float a = i / (float)n * Mathf.PI * 2;
                Vector3 d = racer.transform.TransformDirection(new Vector3(Mathf.Cos(a), Mathf.Sin(a) * 0.5f + 0.3f, -0.6f)).normalized;
                Emit(_spark, center, d * Random.Range(3f, 6f), Random.Range(0.06f, 0.12f), c);
            }
            if (_trail)
            {
                var gr = new Gradient();
                gr.SetKeys(new[] { new GradientColorKey(c, 0), new GradientColorKey(c, 1) },
                    new[] { new GradientAlphaKey(0.55f, 0), new GradientAlphaKey(0, 1) });
                _trail.colorGradient = gr;
            }
            if (isPlayer)
            {
                ChaseCamera.Instance?.KickFov(4f + 3f * tier);
                ChaseCamera.Instance?.AddTrauma(0.15f + 0.08f * tier);
                GameFeel.Rumble(0.5f + 0.15f * tier, 0.4f, 0.15f + 0.08f * tier);
                if (tier >= 3) GameFeel.TimeDip(0.35f, 0.08f, 0.18f);
            }
        }

        void Bump(Vector3 point, float strength)
        {
            int n = Mathf.RoundToInt(10 + 20 * strength);
            for (int i = 0; i < n; i++)
            {
                Vector3 v = Random.onUnitSphere * Random.Range(1.5f, 4f); v.y = Mathf.Abs(v.y) + 1f;
                Emit(_leaf, point + Vector3.up * 0.5f, v, Random.Range(0.08f, 0.16f), new Color(0.5f, 0.75f, 0.3f));
            }
            if (isPlayer)
            {
                GameFeel.Hitstop(0.05f + 0.06f * strength);
                ChaseCamera.Instance?.AddTrauma(0.35f + 0.4f * strength);
                GameFeel.Rumble(0.8f, 0.6f, 0.2f);
            }
        }
    }
}
