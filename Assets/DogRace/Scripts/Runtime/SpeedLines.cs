using UnityEngine;

namespace DogRace
{
    /// <summary>World-space wind streaks around the camera above ~72% top speed and while boosting (not UI).</summary>
    public class SpeedLines : MonoBehaviour
    {
        public DogRacerController target;
        public Material streakMaterial;
        public float threshold = 0.72f;
        public float maxRate = 70f;

        ParticleSystem _ps;
        float _acc;

        void Awake()
        {
            var go = new GameObject("SpeedLines");
            go.transform.SetParent(transform, false);
            _ps = go.AddComponent<ParticleSystem>();
            _ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var m = _ps.main;
            m.simulationSpace = ParticleSystemSimulationSpace.World;
            m.startLifetime = new ParticleSystem.MinMaxCurve(0.18f, 0.32f);
            m.startSpeed = 0;
            m.maxParticles = 300;
            m.playOnAwake = false;
            var em = _ps.emission; em.enabled = false;
            var sh = _ps.shape; sh.enabled = false;
            var col = _ps.colorOverLifetime; col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) },
                new[] { new GradientAlphaKey(0, 0), new GradientAlphaKey(0.5f, 0.3f), new GradientAlphaKey(0, 1) });
            col.color = g;
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Stretch;
            r.velocityScale = 0.06f;
            r.lengthScale = 2f;
            r.sharedMaterial = streakMaterial;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _ps.Play();
        }

        void LateUpdate()
        {
            if (!target) return;
            float k = Mathf.Clamp01((target.Speed01 - threshold) / (1 - threshold)) + (target.IsBoosting ? 0.8f : 0);
            if (k <= 0) return;
            _acc += Time.deltaTime * maxRate * k;
            Vector3 vel = target.Velocity;
            while (_acc >= 1)
            {
                _acc -= 1;
                Vector2 ring = Random.insideUnitCircle.normalized * Random.Range(1.2f, 2.6f);
                Vector3 local = new(ring.x, ring.y * 0.7f, Random.Range(3f, 8f));
                var ep = new ParticleSystem.EmitParams
                {
                    position = transform.TransformPoint(local),
                    velocity = vel - transform.forward * Random.Range(8f, 14f),
                    startSize = Random.Range(0.02f, 0.05f),
                    startColor = new Color(1, 1, 1, 0.6f)
                };
                _ps.Emit(ep, 1);
            }
        }
    }
}
