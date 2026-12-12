using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace DogRace.EditorTools
{
    /// <summary>
    /// Semantic gait (see Assets/DogRace/Animation/Source/gallop.json). Mirrors Tools/Blender/preview_gait.py exactly.
    /// Overlay files may declare "base" (another gait file), extra "curves", "add" (terms appended per channel)
    /// and "replace" (channels replaced).
    /// </summary>
    public class GaitDefinition
    {
        public struct Term { public string curve; public float offset; public float scale; }

        public class Channels
        {
            public bool abs;
            public List<Term> pitch = new(), roll = new(), yaw = new(), up = new(), fwd = new();

            public List<Term> Get(string n) => n switch
            {
                "pitch" => pitch, "roll" => roll, "yaw" => yaw, "up" => up, "fwd" => fwd, _ => null
            };
        }

        public float period = 0.2857f;
        public readonly Dictionary<string, List<Vector2>> curves = new();
        public readonly Dictionary<string, Channels> channels = new();

        static readonly string[] ChannelNames = { "pitch", "roll", "yaw", "up", "fwd" };

        public static GaitDefinition Load(string path)
        {
            var root = (Dictionary<string, object>)MiniJson.Parse(File.ReadAllText(path));
            GaitDefinition def;
            if (root.TryGetValue("base", out var b))
                def = Load(Path.Combine(Path.GetDirectoryName(path)!, (string)b));
            else
                def = new GaitDefinition();
            if (root.TryGetValue("period", out var p)) def.period = Convert.ToSingle(p);
            if (root.TryGetValue("curves", out var c))
                foreach (var kv in (Dictionary<string, object>)c)
                {
                    var pts = new List<Vector2>();
                    foreach (List<object> pt in (List<object>)kv.Value)
                        pts.Add(new Vector2(Convert.ToSingle(pt[0]), Convert.ToSingle(pt[1])));
                    def.curves[kv.Key] = pts;
                }
            if (root.TryGetValue("channels", out var ch)) def.Merge((Dictionary<string, object>)ch, true);
            if (root.TryGetValue("replace", out var rep)) def.Merge((Dictionary<string, object>)rep, true);
            if (root.TryGetValue("add", out var add)) def.Merge((Dictionary<string, object>)add, false);
            return def;
        }

        void Merge(Dictionary<string, object> src, bool replace)
        {
            foreach (var kv in src)
            {
                if (!channels.TryGetValue(kv.Key, out var dst)) channels[kv.Key] = dst = new Channels();
                var o = (Dictionary<string, object>)kv.Value;
                if (o.TryGetValue("abs", out var a)) dst.abs = (bool)a;
                foreach (var n in ChannelNames)
                {
                    if (!o.TryGetValue(n, out var terms)) continue;
                    var list = dst.Get(n);
                    if (replace) list.Clear();
                    foreach (List<object> t in (List<object>)terms)
                        list.Add(new Term { curve = (string)t[0], offset = Convert.ToSingle(t[1]), scale = Convert.ToSingle(t[2]) });
                }
            }
        }

        /// <summary>Cyclic non-uniform Catmull-Rom over phase [0,1). Same as preview_gait.catmull.</summary>
        public static float Catmull(List<Vector2> pts, float t)
        {
            int n = pts.Count;
            if (n == 1) return pts[0].y;
            t -= Mathf.Floor(t);
            int i = n - 1;
            if (t >= pts[0].x)
                for (int k = 0; k < n; k++) if (pts[k].x <= t) i = k;
            Vector2 P(int k)
            {
                int k2 = ((k % n) + n) % n;
                int wrap = (int)Math.Floor((k - k2) / (double)n);
                return new Vector2(pts[k2].x + wrap, pts[k2].y);
            }
            Vector2 a = P(i - 1), b0 = P(i), c0 = P(i + 1), d = P(i + 2);
            float tt = t >= b0.x ? t : t + 1;
            float u = c0.x != b0.x ? (tt - b0.x) / (c0.x - b0.x) : 0;
            float m1 = (c0.y - a.y) / (c0.x - a.x) * (c0.x - b0.x);
            float m2 = (d.y - b0.y) / (d.x - b0.x) * (c0.x - b0.x);
            float u2 = u * u, u3 = u2 * u;
            return (2 * u3 - 3 * u2 + 1) * b0.y + (u3 - 2 * u2 + u) * m1 + (-2 * u3 + 3 * u2) * c0.y + (u3 - u2) * m2;
        }

        public float Eval(List<Term> terms, float phase)
        {
            float s = 0;
            if (terms == null) return 0;
            foreach (var t in terms)
            {
                if (!curves.TryGetValue(t.curve, out var c))
                    throw new Exception($"Gait curve '{t.curve}' not defined");
                s += t.scale * Catmull(c, phase - t.offset);
            }
            return s;
        }

        public static string MirrorName(string n)
        {
            if (n.EndsWith(".L")) return n.Substring(0, n.Length - 2) + ".R";
            if (n.EndsWith(".R")) return n.Substring(0, n.Length - 2) + ".L";
            return n;
        }
    }
}
