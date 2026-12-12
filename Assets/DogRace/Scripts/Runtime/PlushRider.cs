using UnityEngine;

namespace DogRace
{
    /// <summary>
    /// The plush "jockey" strapped to the dog's back, riding it like a motorbike.
    ///
    /// Anti-flicker: the saddle socket lives on a spine bone that pitches ~+-18 deg every stride (3.5 Hz). Riding
    /// that bone 1:1 made the plush strobe, and differentiating the bone position twice gave ~60 m/s^2 spikes that
    /// slammed the springs. So now:
    ///  * position follows the saddle (it must sit on the back), but ROTATION is the smooth body frame
    ///    (lean/pitch from DogBodyDynamics) with only a fraction of the bone's stride motion mixed in;
    ///  * inertia comes from the racer's physics (forward accel, lateral accel = v * yawRate), not from the bone;
    ///  * vertical "squish" uses a low-passed saddle velocity, so it bounces once per stride instead of jittering.
    ///
    /// Rider behaviour (motorcycle): hangs off into turns beyond the dog's lean, tucks behind the "fairing" (head)
    /// on boosts and at top speed, sits back on launch wheelies, braces on skids/landings, fins flail in the air.
    /// </summary>
    [DefaultExecutionOrder(100)]
    public class PlushRider : MonoBehaviour
    {
        public DogRacerController racer;
        public DogBodyDynamics body;
        public Transform saddle;
        public Transform root, spine, head, finL, finR, tail, dorsal;
        public Transform reinAnchor;          // dog's neck bone
        public LineRenderer reins;
        public Animator animator;

        [Header("Mount")]
        [Range(0, 1)] public float boneFollow = 0.2f;
        public float baseScale = 1f;

        [Header("Tuning")]
        public float bodyFrequency = 3.2f, bodyZeta = 0.62f;
        public float headFrequency = 2.6f, headZeta = 0.45f;
        public float accelTilt = 1.3f;        // deg per m/s^2 forward accel
        public float lateralSway = 0.9f;      // deg per m/s^2 lateral accel (outward)
        public float hangOff = 0.45f;         // fraction of dog lean the rider adds into the turn
        public float squishPerVel = 0.05f;

        Spring3 _body, _head;
        Spring _squish, _fins, _tuck, _brace;
        Vector3 _lastSaddle;
        float _vertVel, _lastVertVel;
        bool _init;
        readonly Vector3[] _reinPts = new Vector3[18];

        static readonly int GroundedId = Animator.StringToHash("Grounded");
        static readonly int BraceId = Animator.StringToHash("Brace");

        void OnEnable()
        {
            if (racer == null) return;
            racer.OnHop += Hop;
            racer.OnLand += Land;
            racer.OnBump += Bump;
            racer.OnBoost += Boost;
            racer.OnTakeoff += Hop;
        }

        void OnDisable()
        {
            if (racer == null) return;
            racer.OnHop -= Hop;
            racer.OnLand -= Land;
            racer.OnBump -= Bump;
            racer.OnBoost -= Boost;
            racer.OnTakeoff -= Hop;
        }

        void Hop() { _fins.velocity += 6f; _head.Kick(new Vector3(-60, 0, 0)); }
        void Land(float impact) { float k = Mathf.Clamp01(impact / 8f); _squish.velocity -= k * 0.9f; _head.Kick(new Vector3(k * 160, 0, 0)); _brace.velocity += 4f * k; }
        void Bump(Vector3 p, float s) { _head.Kick(new Vector3(Random.Range(-1f, 1f), Random.Range(-1f, 1f), Random.Range(-1f, 1f)) * 420f * s); _body.Kick(new Vector3(-180 * s, 0, Random.Range(-1f, 1f) * 150 * s)); }
        void Boost(int tier) { _tuck.velocity += 2.5f + tier; _body.Kick(new Vector3(-90, 0, 0)); }

        void LateUpdate()
        {
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            if (dt <= 0 || saddle == null || racer == null) return;

            // ---- stabilised mount ----
            Quaternion bodyFrame = body && body.visual ? body.visual.rotation : racer.transform.rotation;
            transform.SetPositionAndRotation(saddle.position, Quaternion.Slerp(bodyFrame, saddle.rotation, boneFollow));

            // ---- inertia from the physics, not the bone ----
            Vector3 p = saddle.position;
            if (!_init) { _lastSaddle = p; _init = true; }
            float vv = (p.y - _lastSaddle.y) / dt;
            _lastSaddle = p;
            _vertVel = Mathf.Lerp(_vertVel, vv, 1 - Mathf.Exp(-12f * dt));      // low-pass
            float vertAcc = Mathf.Clamp((_vertVel - _lastVertVel) / dt, -25f, 25f);
            _lastVertVel = _vertVel;

            float fwdAcc = Mathf.Clamp(racer.ForwardAccel, -25f, 25f);
            float latAcc = racer.Grounded ? racer.ForwardSpeed * racer.YawRate * Mathf.Deg2Rad : 0f; // + = towards the right
            float dogLeanR = -racer.Lean;                                                              // + = right

            bool brace = racer.IsSliding || racer.Skidding || racer.Scrabbling;
            _brace.Step(brace ? 1 : 0, 3f, 0.7f, dt);
            float tuckTarget = (racer.IsBoosting ? 1f : 0f) + Mathf.Clamp01((racer.Speed01 - 0.8f) * 3f) * 0.5f;
            _tuck.Step(Mathf.Clamp01(tuckTarget), 2.2f, 0.7f, dt);

            Vector3 bodyTarget = new(
                Mathf.Clamp(fwdAcc * accelTilt - racer.Wheelie * 12f, -25, 25),                          // + pitch = lean back
                0,
                Mathf.Clamp(-latAcc * lateralSway + dogLeanR * hangOff, -30, 30));                        // + roll = right
            _body.Step(bodyTarget, bodyFrequency, bodyZeta, dt);
            _head.Step(new Vector3(Mathf.Clamp(vertAcc * 0.5f, -14, 14), 0, Mathf.Clamp(-latAcc * 0.8f, -14, 14)), headFrequency, headZeta, dt);
            _squish.Step(Mathf.Clamp(_vertVel * -squishPerVel, -0.08f, 0.08f), 5f, 0.45f, dt);
            _fins.Step(racer.AirborneVisual ? 1 : 0, 3.5f, 0.45f, dt);

            if (animator)
            {
                animator.SetBool(GroundedId, !racer.AirborneVisual);
                animator.SetBool(BraceId, brace || racer.IsBoosting);
            }

            Vector3 rf = transform.forward, rr = transform.right, up = transform.up;
            if (root)
            {
                float pitch = _body.Value.x - _tuck.value * 16f - _brace.value * 8f;
                root.rotation = Quaternion.AngleAxis(-pitch, rr) * Quaternion.AngleAxis(-_body.Value.z, rf) * root.rotation;
                float s = 1 + _squish.value - _brace.value * 0.06f;
                root.localScale = new Vector3(1 / Mathf.Sqrt(s), s, 1 / Mathf.Sqrt(s)) * baseScale;
            }
            if (head) head.rotation = Quaternion.AngleAxis(_head.Value.x + _tuck.value * 10f, rr) * Quaternion.AngleAxis(-_head.Value.z, rf) * head.rotation;
            if (spine) spine.rotation = Quaternion.AngleAxis(_tuck.value * 8f, rr) * spine.rotation;
            float fin = _fins.value * 55f;
            if (finL) finL.rotation = Quaternion.AngleAxis(fin, rf) * Quaternion.AngleAxis(-fin * 0.4f, rr) * finL.rotation;
            if (finR) finR.rotation = Quaternion.AngleAxis(-fin, rf) * Quaternion.AngleAxis(-fin * 0.4f, rr) * finR.rotation;
            if (tail) tail.rotation = Quaternion.AngleAxis(-_body.Value.z * 0.8f + racer.SlipAngle * 0.4f, up) * tail.rotation;
            if (dorsal) dorsal.rotation = Quaternion.AngleAxis(_head.Value.z * 0.6f, rf) * dorsal.rotation;
            UpdateReins();
        }

        void UpdateReins()
        {
            if (!reins || !reinAnchor || !finL || !finR) return;
            int half = _reinPts.Length / 2;
            Vector3 a = reinAnchor.position + reinAnchor.up * 0.02f;
            Vector3 l = FinTip(finL), r = FinTip(finR);
            for (int i = 0; i < half; i++)
            {
                float t = i / (float)(half - 1);
                _reinPts[i] = Sag(l, a, t);
                _reinPts[half + i] = Sag(a, r, t);
            }
            reins.positionCount = _reinPts.Length;
            reins.SetPositions(_reinPts);
        }

        static Vector3 FinTip(Transform fin) => fin.childCount > 0 ? fin.GetChild(0).position : fin.position + fin.up * 0.04f;

        static Vector3 Sag(Vector3 a, Vector3 b, float t)
        {
            float sag = Vector3.Distance(a, b) * 0.12f;
            return Vector3.Lerp(a, b, t) + Vector3.down * (4 * t * (1 - t) * sag);
        }
    }
}
