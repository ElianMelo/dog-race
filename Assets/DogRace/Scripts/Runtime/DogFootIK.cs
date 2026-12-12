using UnityEngine;

namespace DogRace
{
    /// <summary>
    /// Quadruped foot IK, run after the Animator and <see cref="DogBodyDynamics"/> (lean / pitch / bends), before
    /// <see cref="DogFX"/> reads the paws for footfalls.
    ///
    ///  1. Body follows the terrain: pitch to the slope between the front and hind paws (ramps, hump, jump pads),
    ///     so the front paws don't sink into an up-slope and the hind ones don't hang in the air.
    ///  2. Stance planting: a paw whose ANIMATED height (measured in the body frame, so lean/pitch don't count) is
    ///     inside the contact band is pinned onto the real ground; it releases smoothly as the stride lifts it
    ///     (clearance = h · (1 − w), w = 1 − smoothstep(band)). Swinging paws keep their animated clearance over
    ///     the real ground, so they never dip through it.
    ///  3. Pelvis drop: the body sinks a little towards paws that need to reach down (smoothed), so legs don't lock
    ///     straight - this also gives the natural stride bob.
    ///  4. Each leg (thigh → shin → foot → toe) is a two-bone solve on thigh + shin to the ankle, keeping the knee on
    ///     its animated side; the foot keeps its animated world orientation and the toe tilts to the ground normal.
    /// Blends out in the air, back in on touchdown.
    /// </summary>
    [DefaultExecutionOrder(55)]
    public class DogFootIK : MonoBehaviour
    {
        [System.Serializable]
        public class Leg
        {
            public string name;
            public Transform upper, lower, foot, toe;
            public bool front;
            [System.NonSerialized] public float delta, weightNow;
            [System.NonSerialized] public Quaternion inUpper, inLower, inToe, outUpper, outLower, outToe;
            [System.NonSerialized] public bool hasOut;
            [System.NonSerialized] public float ratioAnim, ratioOut, sinkNow;   // debug: hip-ankle / leg length, sink allowed
        }

        public DogRacerController racer;
        public Transform visual;
        public Leg[] legs = new Leg[4];   // FL, FR, HL, HR

        [Header("Planting")]
        [Tooltip("Animated paw height (m, body frame) below which the paw is fully planted.")] public float contactBand = 0.08f;
        [Tooltip("Animated paw height (m) at which planting has fully released.")] public float releaseBand = 0.17f;
        [Tooltip("Gap kept between the lowest paw point and the ground (m).")] public float skin = 0.012f;
        [Tooltip("How fast the per-paw correction follows (1/s).")] public float footSharpness = 40f;
        [Range(0, 1)] public float toeAlign = 0.7f;
        [Tooltip("A paw is only raised until its leg is folded to this fraction of full length (hip→ankle); past that it\n" +
                 "may sink into the ground instead (e.g. the inside paw in a drift), rather than folding into a V.")]
        [Range(0.3f, 1f)] public float minExtension = 0.85f;
        [Tooltip("How far (m) a paw may sink into the ground rather than fold its leg past minExtension.")] public float sinkAllowance = 0.12f;

        [Header("Body")]
        [Range(0, 1)] public float slopeFollow = 0.8f;
        public float maxSlope = 30f;
        [Tooltip("Share of the planted legs' reach shortfall taken up by lowering that end of the body.")] [Range(0, 1)] public float pelvisDrop = 1f;
        [Tooltip("Planted legs are kept within this fraction of full extension (no locked-straight legs).")] [Range(0.8f, 1f)] public float reachLimit = 0.97f;
        public float maxPelvisDrop = 0.12f;
        public float pelvisSharpness = 60f;
        public float bodySharpness = 14f;
        [Tooltip("Blend-in time after touchdown (s).")] public float blendIn = 0.12f;

        [Header("Debug (read only)")]
        public float slopeNow;
        public float pelvisNow;
        public float frontDrop, hindDrop;
        public float weight;

        readonly RaycastHit[] _hits = new RaycastHit[16];
        readonly float[] _h = new float[4];
        readonly Vector3[] _before = new Vector3[4];

        void Reset()
        {
            racer = GetComponentInParent<DogRacerController>();
        }

        bool Ground(Vector3 from, float up, float down, out Vector3 point, out Vector3 normal)
        {
            point = from; normal = Vector3.up;
            int n = Physics.RaycastNonAlloc(from + Vector3.up * up, Vector3.down, _hits, up + down, ~0, QueryTriggerInteraction.Ignore);
            float best = float.MinValue;
            for (int i = 0; i < n; i++)
            {
                var hit = _hits[i];
                if (hit.normal.y < 0.5f || hit.transform.IsChildOf(racer.transform)) continue;
                if (hit.point.y > best) { best = hit.point.y; point = hit.point; normal = hit.normal; }
            }
            return best > float.MinValue;
        }

        static float Sole(Leg leg)
        {
            float low = leg.toe.position.y;
            foreach (Transform c in leg.toe) low = Mathf.Min(low, c.position.y);
            return low;
        }

        static Vector3 SolePoint(Leg leg)
        {
            Vector3 p = leg.toe.position;
            foreach (Transform c in leg.toe) if (c.position.y < p.y) p = c.position;
            return p;
        }

        void LateUpdate()
        {
            if (racer == null || visual == null || legs == null) return;
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            if (dt <= 0) return;

            // undo our own write from last frame on any bone the Animator didn't overwrite (prevents accumulation)
            foreach (var leg in legs)
            {
                if (leg == null || !leg.upper) continue;
                if (leg.hasOut)
                {
                    if (leg.upper.localRotation == leg.outUpper) leg.upper.localRotation = leg.inUpper;
                    if (leg.lower.localRotation == leg.outLower) leg.lower.localRotation = leg.inLower;
                    if (leg.toe.localRotation == leg.outToe) leg.toe.localRotation = leg.inToe;
                }
                leg.inUpper = leg.upper.localRotation; leg.inLower = leg.lower.localRotation; leg.inToe = leg.toe.localRotation;
            }

            // global weight: out in the air, eased back in after landing
            float wTarget = racer.AirborneVisual ? 0f : 1f;
            weight = Mathf.MoveTowards(weight, wTarget, dt / (wTarget > weight ? blendIn : 0.06f));
            float scale = visual.lossyScale.y;
            Vector3 up = Vector3.up;

            // animated paw heights in the body frame (before we move anything)
            for (int i = 0; i < legs.Length; i++)
                _h[i] = Vector3.Dot(SolePoint(legs[i]) - visual.position, visual.up);

            // ---- 1. body follows the slope between front and hind paws ----
            Vector3 fwd = racer.transform.forward;
            Vector3 frontMid = (legs[0].foot.position + legs[1].foot.position) * 0.5f;
            Vector3 hindMid = (legs[2].foot.position + legs[3].foot.position) * 0.5f;
            float slopeTarget = 0f;
            float probe = 0.6f * scale;
            if (weight > 0f && Ground(frontMid, probe, probe * 2f, out var gf, out _) && Ground(hindMid, probe, probe * 2f, out var gh, out _))
            {
                float run = Mathf.Max(0.05f * scale, Vector3.Dot(gf - gh, fwd));
                slopeTarget = Mathf.Clamp(Mathf.Atan2(gf.y - gh.y, run) * Mathf.Rad2Deg, -maxSlope, maxSlope) * slopeFollow;
            }
            slopeNow = Mathf.Lerp(slopeNow, slopeTarget * weight, 1f - Mathf.Exp(-bodySharpness * dt));
            Vector3 pivot = racer.transform.position;
            if (Mathf.Abs(slopeNow) > 0.01f) visual.RotateAround(pivot, racer.transform.right, -slopeNow);

            // ---- 2. per-paw desired correction ----
            float needF = 0f, needH = 0f;
            for (int i = 0; i < legs.Length; i++)
            {
                var leg = legs[i];
                float h = _h[i];
                float plant = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(contactBand * scale, releaseBand * scale, h));
                float clearance = Mathf.Max(0f, h) * (1f - plant);
                Vector3 sole = SolePoint(leg);
                float want = 0f;
                if (Ground(sole, probe, probe * 1.5f, out var gp, out _))
                    want = (gp.y + skin * scale + clearance) - sole.y;
                want *= weight;
                leg.weightNow = plant;
                // planted paws track the ground exactly (a stance lasts ~0.1 s at a gallop - any lag shows as a float);
                // swinging paws are smoothed so raycast steps (kerbs, ramp edges) don't pop
                leg.delta = Mathf.Lerp(Mathf.Lerp(leg.delta, want, 1f - Mathf.Exp(-footSharpness * dt)), want, plant);
                // reach check: how far this end of the body must come down for the planted paw to be reachable
                if (plant > 0.05f)
                {
                    float reach = (Vector3.Distance(leg.upper.position, leg.lower.position) + Vector3.Distance(leg.lower.position, leg.foot.position)) * reachLimit;
                    Vector3 toAnkle = leg.foot.position + up * want - leg.upper.position;
                    float dist = toAnkle.magnitude;
                    if (dist > reach)
                    {
                        float down = Mathf.Max(0.4f, -toAnkle.y / Mathf.Max(1e-4f, dist));
                        float need = -(dist - reach) / down * plant;
                        if (leg.front) needF = Mathf.Min(needF, need); else needH = Mathf.Min(needH, need);
                    }
                }
            }

            // ---- 3. body drop per end (front / hind): the body rocks with the stride like a real gallop ----
            float k = 1f - Mathf.Exp(-pelvisSharpness * dt);
            frontDrop = Mathf.Lerp(frontDrop, Mathf.Clamp(needF * pelvisDrop, -maxPelvisDrop * scale, 0f) * weight, k);
            hindDrop = Mathf.Lerp(hindDrop, Mathf.Clamp(needH * pelvisDrop, -maxPelvisDrop * scale, 0f) * weight, k);
            pelvisNow = (frontDrop + hindDrop) * 0.5f;
            for (int i = 0; i < legs.Length; i++) _before[i] = legs[i].foot.position;
            Vector3 hipF = (legs[0].upper.position + legs[1].upper.position) * 0.5f;
            Vector3 hipH = (legs[2].upper.position + legs[3].upper.position) * 0.5f;
            float span = Mathf.Max(0.05f * scale, Vector3.Dot(hipF - hipH, fwd));
            float rock = Mathf.Atan2(hindDrop - frontDrop, span) * Mathf.Rad2Deg;   // + = nose down
            if (Mathf.Abs(rock) > 0.01f) visual.RotateAround((hipF + hipH) * 0.5f, racer.transform.right, rock);
            visual.position += up * pelvisNow;

            // ---- 4. leg solves ----
            if (weight > 0.001f)
                foreach (var leg in legs)
                {
                    // the body drop / rock already moved this paw part of the way
                    float d = leg.delta - (leg.foot.position.y - _before[System.Array.IndexOf(legs, leg)].y);
                    float L = Vector3.Distance(leg.upper.position, leg.lower.position) + Vector3.Distance(leg.lower.position, leg.foot.position);
                    Vector3 hipToAnkle = leg.foot.position - leg.upper.position;
                    leg.ratioAnim = hipToAnkle.magnitude / Mathf.Max(1e-5f, L);
                    leg.sinkNow = 0f;
                    if (d > 0f)
                    {
                        // Raising a paw folds its leg. Past minExtension the leg would collapse into a V (the inside
                        // paw in a hard lean / drift), so stop raising and let the paw sink into the ground a little
                        // instead; only beyond sinkAllowance does the leg fold further.
                        float raise = MaxRaise(hipToAnkle, Mathf.Min(hipToAnkle.magnitude, minExtension * L));
                        float applied = Mathf.Min(d, Mathf.Max(raise, d - sinkAllowance * scale));
                        leg.sinkNow = d - applied;
                        d = applied;
                    }
                    if (Mathf.Abs(d) < 1e-4f) { leg.ratioOut = leg.ratioAnim; continue; }
                    Quaternion footRot = leg.foot.rotation;
                    Vector3 ankleTarget = leg.foot.position + up * d;
                    SolveTwoBone(leg.upper, leg.lower, leg.foot, ankleTarget, leg.front ? -visual.forward : visual.forward);
                    leg.foot.rotation = footRot;
                    leg.ratioOut = Vector3.Distance(leg.upper.position, leg.foot.position) / Mathf.Max(1e-5f, L);

                    if (toeAlign > 0f && leg.weightNow > 0.01f && Ground(SolePoint(leg), probe, probe, out _, out var n))
                    {
                        Quaternion tilt = Quaternion.FromToRotation(visual.up, n);
                        leg.toe.rotation = Quaternion.Slerp(Quaternion.identity, tilt, toeAlign * leg.weightNow * weight) * leg.toe.rotation;
                    }
                }

            foreach (var leg in legs)
            {
                if (leg == null || !leg.upper) continue;
                leg.outUpper = leg.upper.localRotation; leg.outLower = leg.lower.localRotation; leg.outToe = leg.toe.localRotation;
                leg.hasOut = true;
            }
        }

        /// <summary>Largest upward shift of the ankle that keeps it at least <paramref name="minDist"/> from the hip
        /// (solves |v + up·r| = minDist for the first positive root; unlimited if the distance never gets that small).</summary>
        static float MaxRaise(Vector3 hipToAnkle, float minDist)
        {
            float b = hipToAnkle.y;                                   // v·up (negative: ankle below hip)
            float c = hipToAnkle.sqrMagnitude - minDist * minDist;    // ≥ 0
            float disc = b * b - c;
            if (disc < 0f || b >= 0f) return float.MaxValue;
            return Mathf.Max(0f, -b - Mathf.Sqrt(disc));
        }

        /// <summary>Two-bone IK: rotate upper and lower so <paramref name="end"/> reaches <paramref name="target"/>,
        /// keeping the middle joint on its current side (falls back to <paramref name="hint"/> when straight).</summary>
        static void SolveTwoBone(Transform upper, Transform lower, Transform end, Vector3 target, Vector3 hint)
        {
            Vector3 a = upper.position, b = lower.position, c = end.position;
            float lab = Vector3.Distance(a, b), lbc = Vector3.Distance(b, c);
            if (lab < 1e-5f || lbc < 1e-5f) return;
            Vector3 toT = target - a;
            float dist = Mathf.Clamp(toT.magnitude, Mathf.Abs(lab - lbc) + 1e-4f, (lab + lbc) * 0.999f);
            Vector3 dir = toT.sqrMagnitude > 1e-10f ? toT.normalized : (c - a).normalized;

            // bend direction: current knee offset from the hip→target line
            Vector3 bend = Vector3.ProjectOnPlane(b - a, dir);
            if (bend.sqrMagnitude < 1e-8f) bend = Vector3.ProjectOnPlane(hint, dir);
            bend.Normalize();

            float x = (lab * lab - lbc * lbc + dist * dist) / (2f * dist);
            float y = Mathf.Sqrt(Mathf.Max(0f, lab * lab - x * x));
            Vector3 knee = a + dir * x + bend * y;
            Vector3 endPos = a + dir * dist;

            upper.rotation = Quaternion.FromToRotation(b - a, knee - a) * upper.rotation;
            Vector3 c1 = end.position, b1 = lower.position;
            lower.rotation = Quaternion.FromToRotation(c1 - b1, endPos - b1) * lower.rotation;
        }
    }
}
