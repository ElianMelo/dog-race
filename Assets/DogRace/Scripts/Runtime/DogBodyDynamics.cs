using UnityEngine;

namespace DogRace
{
    /// <summary>
    /// Procedural layer applied after the Animator (LateUpdate). Turns the racer state into motorcycle-like body
    /// language on an animal:
    ///  * whole body rolls into turns from the paws (lean comes from the bike physics, so it already has inertia)
    ///  * pitch: launch wheelie pivots on the HIND paws (dog rears up), braking stoppie pivots on the FRONT paws,
    ///    throttle squat / brake dive in between, nose follows the trajectory in the air
    ///  * head stays level against lean and pitch (riders and quadrupeds both stabilise the head)
    ///  * spine C-bends into the turn and harder in a power slide, tail used as a counter-rudder
    ///  * squash on landing, stretch on boost, shudder on bumps
    /// </summary>
    [DefaultExecutionOrder(50)]
    public class DogBodyDynamics : MonoBehaviour
    {
        public DogRacerController racer;
        [Tooltip("Pivot at the paws; holds the dog model. Leaned/pitched here.")]
        public Transform visual;
        public Transform[] spineBones;     // hips -> chest
        public Transform[] neckBones;
        public Transform head;
        public Transform[] tailBones;

        [Header("Lean")]
        [Tooltip("A dog banks less than a bike: the physics lean is soft-clipped to this (tanh) for the body.")]
        public float maxVisualLean = 34f;
        [Header("Pitch")]
        public float pitchPerAccel = 0.5f;
        public float maxSquat = 5f, maxDive = 8f;
        public float wheelieAngle = 24f;
        public float hindPivot = 0.42f, frontPivot = 0.38f;
        [Range(0, 1)] public float airPitchFollow = 0.7f;
        [Header("Bends (degrees at full turn)")]
        public float spineBend = 4f;
        public float slideBend = 9f;
        public float neckLook = 8f;
        public float tailRudder = 16f;
        [Range(0, 1)] public float headStabilize = 0.8f;

        public float Lean => _lean.value;
        public float Pitch => _pitch.value;

        Spring _lean, _pitch, _jitter, _squash, _stretch, _turn, _slide;

        void Reset() => racer = GetComponentInParent<DogRacerController>();

        void OnEnable()
        {
            if (racer == null) return;
            racer.OnLand += HandleLand;
            racer.OnBoost += HandleBoost;
            racer.OnHop += HandleHop;
            racer.OnBump += HandleBump;
        }

        void OnDisable()
        {
            if (racer == null) return;
            racer.OnLand -= HandleLand;
            racer.OnBoost -= HandleBoost;
            racer.OnHop -= HandleHop;
            racer.OnBump -= HandleBump;
        }

        void HandleLand(float impact)
        {
            _squash.velocity -= Mathf.Clamp(impact, 0, 10f) * 0.32f;
            _pitch.velocity -= Mathf.Clamp(impact, 0, 10f) * 9f;   // nose dips on touchdown
        }
        void HandleBoost(int tier) => _stretch.velocity += 0.6f + 0.3f * tier;
        void HandleHop() => _squash.velocity += 0.9f;
        void HandleBump(Vector3 p, float s) { _squash.velocity -= s * 2f; _jitter.velocity += Random.Range(-1f, 1f) * 260f * s; }

        void LateUpdate()
        {
            if (racer == null || visual == null) return;
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            if (dt <= 0) return;

            // lean already has roll inertia in the physics; a fast spring only smooths frame steps
            float leanVis = maxVisualLean * (float)System.Math.Tanh(racer.Lean / maxVisualLean);
            _lean.Step(leanVis, 6f, 0.9f, dt);

            float pitchTarget;
            if (racer.AirborneVisual) pitchTarget = racer.AirPitch * airPitchFollow;
            else
            {
                pitchTarget = Mathf.Clamp(racer.ForwardAccel * pitchPerAccel, -maxDive, maxSquat);
                if (racer.Skidding) pitchTarget = -maxDive;
                pitchTarget += racer.Wheelie * wheelieAngle;
            }
            _pitch.Step(pitchTarget, 3.2f, 0.5f, dt);
            _jitter.Step(0, 4f, 0.35f, dt);
            _squash.Step(0, 5.5f, 0.32f, dt);
            _stretch.Step(0, 3f, 0.5f, dt);
            _turn.Step(racer.Turn01, 3f, 1f, dt);
            _slide.Step(Mathf.Clamp(racer.SlipAngle / 30f, -1.3f, 1.3f), 4f, 0.8f, dt);

            float s = 1 + Mathf.Clamp(_squash.value, -0.25f, 0.2f);
            float st = 1 + Mathf.Clamp(_stretch.value, 0, 0.25f);
            visual.localScale = new Vector3(1 / Mathf.Sqrt(s), s, st / Mathf.Sqrt(s));

            // pitch about the paws that stay planted: hind paws when nose-up, front paws when nose-down
            float p = _pitch.value;
            Vector3 pivot = p > 0 ? new Vector3(0, 0, -hindPivot) : new Vector3(0, 0, frontPivot);
            Quaternion pitchRot = Quaternion.AngleAxis(-p, Vector3.right);
            Quaternion leanRot = Quaternion.AngleAxis(_lean.value, Vector3.forward);
            Quaternion yawRot = Quaternion.Euler(0, _jitter.value, 0);
            visual.localRotation = yawRot * leanRot * pitchRot;
            visual.localPosition = yawRot * leanRot * (pivot - pitchRot * pivot);

            Vector3 up = visual.up;
            float t = _turn.value;
            float slide = _slide.value;
            if (spineBones != null)
                foreach (var b in spineBones) if (b) b.rotation = Quaternion.AngleAxis(spineBend * t + slideBend * slide, up) * b.rotation;
            if (neckBones != null)
                foreach (var b in neckBones) if (b) b.rotation = Quaternion.AngleAxis(neckLook * 0.5f * t + slideBend * 0.4f * slide, up) * b.rotation;
            if (tailBones != null)
                for (int i = 0; i < tailBones.Length; i++)
                    if (tailBones[i])
                    {
                        float k = 0.5f + 0.5f * i / Mathf.Max(1, tailBones.Length - 1);
                        // tail swings OUT of the turn as a counterweight, and whips during slides
                        tailBones[i].rotation = Quaternion.AngleAxis((tailRudder * t + tailRudder * 1.4f * slide) * k, up) * tailBones[i].rotation;
                    }
            if (head)
            {
                // keep eyes level and looking where the dog is going (travel direction), not where the body points
                Vector3 fwd = racer.transform.forward;
                Vector3 right = racer.transform.right;
                head.rotation = Quaternion.AngleAxis(-_lean.value * headStabilize, fwd)
                                * Quaternion.AngleAxis(p * headStabilize * 0.7f, right)
                                * Quaternion.AngleAxis(neckLook * 0.5f * t - racer.SlipAngle * 0.35f, up)
                                * head.rotation;
            }
        }
    }
}
