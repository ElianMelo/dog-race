using System.Collections.Generic;
using UnityEngine;

namespace DogRace
{
    /// <summary>
    /// Closed Catmull-Rom racing line with an arc-length table. Points are local to this transform (XZ shape);
    /// height comes from <see cref="heights"/> (distance in metres -> height, smoothstep between keys) so the
    /// track can climb, crest and drop off cliffs independently of its plan shape.
    /// </summary>
    public class TrackPath : MonoBehaviour
    {
        [System.Serializable]
        public struct Obstacle
        {
            public float distance;   // along track (m)
            public float lateral;    // + = right of the line (m)
            public float radius;     // half-width of the blocked span (m)
            public bool hurdle;      // low enough to leap over
        }

        public List<Vector3> points = new();
        [Tooltip("Full drivable width in metres.")] public float width = 7f;
        [Tooltip("x = distance along track (m), y = road height (m). Sorted by x. Smoothstep between keys.")]
        public List<Vector2> heights = new();
        [Tooltip("Spans (x = start distance, y = end distance) with no road surface (jump gaps).")]
        public List<Vector2> gaps = new();
        public List<Obstacle> obstacles = new();
        [SerializeField, HideInInspector] int samplesPerSegment = 24;

        public float HeightAt(float d)
        {
            if (heights == null || heights.Count == 0) return transform.position.y;
            d = Wrap(d);
            if (d <= heights[0].x) return transform.position.y + heights[0].y;
            for (int i = 0; i < heights.Count - 1; i++)
            {
                var a = heights[i]; var b = heights[i + 1];
                if (d <= b.x)
                {
                    float t = b.x - a.x > 1e-4f ? (d - a.x) / (b.x - a.x) : 1f;
                    t = t * t * (3 - 2 * t);
                    return transform.position.y + Mathf.Lerp(a.y, b.y, t);
                }
            }
            return transform.position.y + heights[^1].y;
        }

        public bool InGap(float d)
        {
            if (gaps == null) return false;
            d = Wrap(d);
            foreach (var g in gaps) if (d >= g.x && d <= g.y) return true;
            return false;
        }

        /// <summary>Slope (rise / run) of the road at d.</summary>
        public float SlopeAt(float d) => (HeightAt(d + 0.5f) - HeightAt(d - 0.5f));

        Vector3[] _pos;
        Vector3[] _tan;
        float[] _dist;
        public float Length { get; private set; }
        public float HalfWidth => width * 0.5f;

        void Awake() => Rebuild();
        void OnValidate() => Rebuild();

        public void Rebuild()
        {
            int n = points.Count;
            if (n < 4) return;
            int total = n * samplesPerSegment;
            _pos = new Vector3[total + 1];
            _tan = new Vector3[total + 1];
            _dist = new float[total + 1];
            float acc = 0;
            for (int i = 0; i <= total; i++)
            {
                float u = (float)i / samplesPerSegment;
                _pos[i] = transform.TransformPoint(CatmullPoint(u));
                if (i > 0) acc += Vector3.Distance(_pos[i], _pos[i - 1]);
                _dist[i] = acc;
            }
            for (int i = 0; i <= total; i++)
            {
                var a = _pos[(i - 1 + total) % total];
                var b = _pos[(i + 1) % total];
                _tan[i] = (b - a).normalized;
            }
            Length = acc;
        }

        Vector3 CatmullPoint(float u)
        {
            int n = points.Count;
            int i = Mathf.FloorToInt(u);
            float t = u - i;
            Vector3 p0 = points[((i - 1) % n + n) % n], p1 = points[(i % n + n) % n],
                    p2 = points[((i + 1) % n + n) % n], p3 = points[((i + 2) % n + n) % n];
            return 0.5f * (2f * p1 + (-p0 + p2) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t * t +
                           (-p0 + 3f * p1 - 3f * p2 + p3) * t * t * t);
        }

        public float Wrap(float d) => Length > 0 ? Mathf.Repeat(d, Length) : 0;

        int IndexAt(float d, out float frac)
        {
            d = Wrap(d);
            int lo = 0, hi = _dist.Length - 1;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) >> 1;
                if (_dist[mid] <= d) lo = mid; else hi = mid;
            }
            float span = _dist[hi] - _dist[lo];
            frac = span > 1e-5f ? (d - _dist[lo]) / span : 0;
            return lo;
        }

        public Vector3 PointAt(float d)
        {
            if (_pos == null) Rebuild();
            int i = IndexAt(d, out float f);
            var p = Vector3.Lerp(_pos[i], _pos[i + 1], f);
            p.y = HeightAt(d);
            return p;
        }

        /// <summary>3D tangent including the slope of the height profile.</summary>
        public Vector3 Tangent3At(float d)
        {
            Vector3 t = TangentAt(d);
            t.y = SlopeAt(d);
            return t.normalized;
        }

        /// <summary>Signed curvature in 1/m (+ = turning right) measured over a short window.</summary>
        public float CurvatureAt(float d, float window = 4f)
        {
            float ang = TurnAngle(d - window * 0.5f, window) * Mathf.Deg2Rad;
            return ang / window;
        }

        public Vector3 TangentAt(float d)
        {
            if (_pos == null) Rebuild();
            int i = IndexAt(d, out float f);
            return Vector3.Slerp(_tan[i], _tan[i + 1], f).normalized;
        }

        /// <summary>Distance along the track closest to p. Searches near <paramref name="hint"/> when given.</summary>
        public float ClosestDistance(Vector3 p, float hint = -1, float window = 25f)
        {
            if (_pos == null) Rebuild();
            int best = 0;
            float bestD = float.MaxValue;
            int count = _pos.Length - 1;
            if (hint >= 0)
            {
                int c = IndexAt(hint, out _);
                int w = Mathf.CeilToInt(window / Mathf.Max(0.01f, Length / count));
                for (int k = -w; k <= w; k++)
                {
                    int i = ((c + k) % count + count) % count;
                    float dd = (Flat(_pos[i]) - Flat(p)).sqrMagnitude;
                    if (dd < bestD) { bestD = dd; best = i; }
                }
            }
            else
            {
                for (int i = 0; i < count; i++)
                {
                    float dd = (Flat(_pos[i]) - Flat(p)).sqrMagnitude;
                    if (dd < bestD) { bestD = dd; best = i; }
                }
            }
            // refine on the neighbouring segment
            int nb = (best + 1) % count, pb = (best - 1 + count) % count;
            float tA = Project(p, _pos[pb], _pos[best], out float dA);
            float tB = Project(p, _pos[best], _pos[nb], out float dB);
            return dA < dB ? Mathf.Lerp(_dist[pb], _dist[pb] + (_dist[best] - _dist[pb] + (pb > best ? Length : 0)), tA)
                           : Mathf.Lerp(_dist[best], _dist[best] + (_dist[nb] - _dist[best] + (best > nb ? Length : 0)), tB);
        }

        static Vector3 Flat(Vector3 v) => new(v.x, 0, v.z);

        static float Project(Vector3 p, Vector3 a, Vector3 b, out float dist2)
        {
            Vector3 ab = Flat(b - a), ap = Flat(p - a);
            float t = Mathf.Clamp01(Vector3.Dot(ap, ab) / Mathf.Max(1e-5f, ab.sqrMagnitude));
            dist2 = (ap - ab * t).sqrMagnitude;
            return t;
        }

        /// <summary>Signed lateral offset of p from the racing line (+ = right of travel direction).</summary>
        public float LateralOffset(Vector3 p, float d)
        {
            Vector3 t = TangentAt(d);
            Vector3 right = Vector3.Cross(Vector3.up, t).normalized;
            return Vector3.Dot(Flat(p - PointAt(d)), right);
        }

        /// <summary>Heading change (degrees, signed: + = right) between d and d+ahead.</summary>
        public float TurnAngle(float d, float ahead)
        {
            Vector3 a = TangentAt(d), b = TangentAt(d + ahead);
            return Vector3.SignedAngle(Flat(a), Flat(b), Vector3.up);
        }

        void OnDrawGizmos()
        {
            if (_pos == null || _pos.Length < 2) Rebuild();
            if (_pos == null) return;
            Gizmos.color = new Color(1f, 0.6f, 0.1f);
            for (int i = 0; i < _pos.Length - 1; i++)
            {
                Vector3 a = _pos[i], b = _pos[i + 1];
                a.y = HeightAt(_dist[i]) + 0.2f; b.y = HeightAt(_dist[i + 1]) + 0.2f;
                Gizmos.DrawLine(a, b);
            }
            Gizmos.color = Color.green;
            Gizmos.DrawSphere(PointAt(0), 0.6f);
        }
    }
}
