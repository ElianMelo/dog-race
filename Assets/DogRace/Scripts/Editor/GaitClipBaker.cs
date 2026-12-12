using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace DogRace.EditorTools
{
    /// <summary>
    /// Bakes a <see cref="GaitDefinition"/> into a looping generic AnimationClip for a skeleton.
    /// Math (identical to Tools/Blender/preview_gait.py):
    ///   model axes: forward (hips->head, horizontal), up, left = forward x up
    ///   R = Yaw * Roll * Pitch with pitch about (forward x up), roll about (up x left), yaw about (forward x left)
    ///   localRotation = restLocal * (W^-1 * R * W),   W = rest world rotation of the bone
    ///   abs pitch: relative = abs - sum(ancestor effective pitch)
    /// </summary>
    public static class GaitClipBaker
    {
        public class Skeleton
        {
            public Transform animRoot;
            public List<Transform> bones = new();               // DFS order
            public Dictionary<Transform, Quaternion> restLocalRot = new();
            public Dictionary<Transform, Vector3> restLocalPos = new();
            public Dictionary<Transform, Quaternion> restWorldRot = new();
            public Vector3 forward, up, left;
            public Transform rootBone;
        }

        public static Skeleton Capture(Transform animRoot, string rootBoneName = "DEF-spine.004", string headBoneName = "DEF-spine.011")
        {
            var sk = new Skeleton { animRoot = animRoot };
            sk.rootBone = animRoot.GetComponentsInChildren<Transform>(true).First(t => t.name == rootBoneName);
            var head = animRoot.GetComponentsInChildren<Transform>(true).First(t => t.name == headBoneName);
            void Visit(Transform t)
            {
                sk.bones.Add(t);
                sk.restLocalRot[t] = t.localRotation;
                sk.restLocalPos[t] = t.localPosition;
                sk.restWorldRot[t] = t.rotation;
                foreach (Transform c in t) Visit(c);
            }
            Visit(sk.rootBone);
            sk.up = animRoot.up;
            sk.forward = Vector3.ProjectOnPlane(head.position - sk.rootBone.position, sk.up).normalized;
            sk.left = Vector3.Cross(sk.forward, sk.up);
            return sk;
        }

        public struct Pose
        {
            public Dictionary<Transform, Quaternion> rot;
            public Vector3 rootPos;
        }

        public static Pose Evaluate(Skeleton sk, GaitDefinition def, float phase, bool mirror)
        {
            var pose = new Pose { rot = new Dictionary<Transform, Quaternion>() };
            var eff = new Dictionary<Transform, float>();
            Vector3 axP = Vector3.Cross(sk.forward, sk.up);
            Vector3 axR = Vector3.Cross(sk.up, sk.left);
            Vector3 axY = Vector3.Cross(sk.forward, sk.left);
            foreach (var b in sk.bones)
            {
                string src = mirror ? GaitDefinition.MirrorName(b.name) : b.name;
                def.channels.TryGetValue(src, out var ch);
                float sgn = mirror ? -1f : 1f;
                float pitch = ch != null ? def.Eval(ch.pitch, phase) : 0;
                float roll = ch != null ? sgn * def.Eval(ch.roll, phase) : 0;
                float yaw = ch != null ? sgn * def.Eval(ch.yaw, phase) : 0;
                float anc = b != sk.rootBone && eff.TryGetValue(b.parent, out var e) ? e : 0;
                if (ch != null && ch.abs) pitch -= anc;
                eff[b] = anc + pitch;
                var R = Quaternion.AngleAxis(yaw, axY) * Quaternion.AngleAxis(roll, axR) * Quaternion.AngleAxis(pitch, axP);
                var W = sk.restWorldRot[b];
                var L = Quaternion.Inverse(W) * R * W;
                pose.rot[b] = sk.restLocalRot[b] * L;
                if (b == sk.rootBone)
                {
                    Vector3 off = sk.up * (ch != null ? def.Eval(ch.up, phase) : 0) + sk.forward * (ch != null ? def.Eval(ch.fwd, phase) : 0);
                    pose.rootPos = sk.restLocalPos[b] + b.parent.InverseTransformVector(off);
                }
            }
            return pose;
        }

        public static AnimationClip Bake(Skeleton sk, GaitDefinition def, bool mirror, string clipName, float sampleRate = 60f)
        {
            var clip = new AnimationClip { name = clipName, frameRate = sampleRate };
            int n = Mathf.Max(8, Mathf.RoundToInt(def.period * sampleRate));
            var keys = new Dictionary<Transform, Keyframe[][]>();
            var rootKeys = new Keyframe[3][];
            for (int c = 0; c < 3; c++) rootKeys[c] = new Keyframe[n + 1];
            var prev = new Dictionary<Transform, Quaternion>();
            foreach (var b in sk.bones)
            {
                var arr = new Keyframe[4][];
                for (int c = 0; c < 4; c++) arr[c] = new Keyframe[n + 1];
                keys[b] = arr;
            }
            for (int i = 0; i <= n; i++)
            {
                float t = def.period * i / n;
                var pose = Evaluate(sk, def, (float)i / n, mirror);
                foreach (var b in sk.bones)
                {
                    var q = pose.rot[b];
                    if (prev.TryGetValue(b, out var pq) && Quaternion.Dot(pq, q) < 0) q = new Quaternion(-q.x, -q.y, -q.z, -q.w);
                    prev[b] = q;
                    keys[b][0][i] = new Keyframe(t, q.x);
                    keys[b][1][i] = new Keyframe(t, q.y);
                    keys[b][2][i] = new Keyframe(t, q.z);
                    keys[b][3][i] = new Keyframe(t, q.w);
                }
                rootKeys[0][i] = new Keyframe(t, pose.rootPos.x);
                rootKeys[1][i] = new Keyframe(t, pose.rootPos.y);
                rootKeys[2][i] = new Keyframe(t, pose.rootPos.z);
            }
            string[] qp = { "localRotation.x", "localRotation.y", "localRotation.z", "localRotation.w" };
            foreach (var b in sk.bones)
            {
                string path = AnimationUtility.CalculateTransformPath(b, sk.animRoot);
                for (int c = 0; c < 4; c++)
                    clip.SetCurve(path, typeof(Transform), qp[c], Smooth(keys[b][c]));
            }
            string rp = AnimationUtility.CalculateTransformPath(sk.rootBone, sk.animRoot);
            clip.SetCurve(rp, typeof(Transform), "localPosition.x", Smooth(rootKeys[0]));
            clip.SetCurve(rp, typeof(Transform), "localPosition.y", Smooth(rootKeys[1]));
            clip.SetCurve(rp, typeof(Transform), "localPosition.z", Smooth(rootKeys[2]));
            clip.EnsureQuaternionContinuity();
            var settings = AnimationUtility.GetAnimationClipSettings(clip);
            settings.loopTime = true;
            AnimationUtility.SetAnimationClipSettings(clip, settings);
            return clip;
        }

        static AnimationCurve Smooth(Keyframe[] k)
        {
            var c = new AnimationCurve(k);
            for (int i = 0; i < k.Length; i++) c.SmoothTangents(i, 0f);
            return c;
        }

        /// <summary>Apply an evaluated pose directly to the live skeleton (for previews / screenshots).</summary>
        public static void Apply(Skeleton sk, Pose pose)
        {
            foreach (var kv in pose.rot) kv.Key.localRotation = kv.Value;
            sk.rootBone.localPosition = pose.rootPos;
        }

        public static void Restore(Skeleton sk)
        {
            foreach (var b in sk.bones)
            {
                b.localRotation = sk.restLocalRot[b];
                b.localPosition = sk.restLocalPos[b];
            }
        }
    }
}
