using System.Collections.Generic;
using UnityEngine;

namespace DogRace
{
    /// <summary>
    /// Ground-projected trail ribbons (drift scuffs / brake marks) in one dynamic mesh ring buffer.
    /// Marks persist then fade ("permanence" - Vlambeer). Shared by every racer.
    /// </summary>
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public class SkidMarks : MonoBehaviour
    {
        public static SkidMarks Instance { get; private set; }
        public int maxQuads = 3000;
        public float lifetime = 9f;
        public float minSegment = 0.14f;
        public Color color = new(0.25f, 0.17f, 0.1f, 0.85f);

        struct Emitter { public Vector3 pos, left; public float alpha; public int frame; }
        readonly Dictionary<int, Emitter> _emitters = new();

        Mesh _mesh;
        Vector3[] _v;
        Color[] _c;
        Vector2[] _uv;
        float[] _born;
        float[] _alpha;
        int _next;
        bool _dirty;

        void Awake()
        {
            Instance = this;
            _mesh = new Mesh { name = "SkidMarks" };
            _mesh.MarkDynamic();
            _v = new Vector3[maxQuads * 4];
            _c = new Color[maxQuads * 4];
            _uv = new Vector2[maxQuads * 4];
            _born = new float[maxQuads];
            _alpha = new float[maxQuads];
            var tris = new int[maxQuads * 6];
            for (int q = 0; q < maxQuads; q++)
            {
                int v = q * 4, t = q * 6;
                tris[t] = v; tris[t + 1] = v + 2; tris[t + 2] = v + 1;
                tris[t + 3] = v + 1; tris[t + 4] = v + 2; tris[t + 5] = v + 3;
                _born[q] = -999;
            }
            _mesh.vertices = _v;
            _mesh.colors = _c;
            _mesh.uv = _uv;
            _mesh.triangles = tris;
            _mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 5000);
            GetComponent<MeshFilter>().sharedMesh = _mesh;
            transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        }

        /// <summary>Add a point to emitter <paramref name="id"/>'s ribbon. Call every frame while marking.</summary>
        public void Mark(int id, Vector3 groundPos, Vector3 travelDir, float width, float alpha)
        {
            Vector3 left = Vector3.Cross(travelDir.sqrMagnitude > 1e-4f ? travelDir.normalized : Vector3.forward, Vector3.up) * (width * 0.5f);
            Vector3 p = groundPos + Vector3.up * 0.025f;
            if (!_emitters.TryGetValue(id, out var e) || Time.frameCount - e.frame > 2)
            {
                _emitters[id] = new Emitter { pos = p, left = left, alpha = alpha, frame = Time.frameCount };
                return;
            }
            if ((p - e.pos).sqrMagnitude < minSegment * minSegment) { e.frame = Time.frameCount; _emitters[id] = e; return; }
            int q = _next; _next = (_next + 1) % maxQuads;
            int v = q * 4;
            _v[v] = e.pos + e.left; _v[v + 1] = e.pos - e.left;
            _v[v + 2] = p + left; _v[v + 3] = p - left;
            _uv[v] = new Vector2(0, 0); _uv[v + 1] = new Vector2(1, 0); _uv[v + 2] = new Vector2(0, 1); _uv[v + 3] = new Vector2(1, 1);
            _born[q] = Time.time;
            _alpha[q] = alpha;
            _emitters[id] = new Emitter { pos = p, left = left, alpha = alpha, frame = Time.frameCount };
            _dirty = true;
        }

        void LateUpdate()
        {
            float now = Time.time;
            bool any = _dirty;
            for (int q = 0; q < maxQuads; q++)
            {
                float age = now - _born[q];
                if (age > lifetime + 1) { if (_c[q * 4].a != 0) { SetQuadAlpha(q, 0); any = true; } continue; }
                float fade = 1 - Mathf.Clamp01((age - lifetime * 0.55f) / (lifetime * 0.45f));
                SetQuadAlpha(q, color.a * _alpha[q] * fade);
                any = true;
            }
            if (!any) return;
            _mesh.vertices = _v;
            _mesh.uv = _uv;
            _mesh.colors = _c;
            _dirty = false;
        }

        void SetQuadAlpha(int q, float a)
        {
            var c = new Color(color.r, color.g, color.b, a);
            int v = q * 4;
            _c[v] = c; _c[v + 1] = c; _c[v + 2] = c; _c[v + 3] = c;
        }
    }
}
