using UnityEngine;

namespace DogRace
{
    /// <summary>Semi-implicit damped spring (frequency in Hz, zeta = damping ratio). Unconditionally stable at any dt.</summary>
    public struct Spring
    {
        public float value, velocity;

        public float Step(float target, float frequency, float zeta, float dt)
        {
            float w = 2f * Mathf.PI * frequency;
            float f = 1f + 2f * dt * zeta * w;
            float oo = w * w, hoo = dt * oo, hhoo = dt * hoo;
            float detInv = 1f / (f + hhoo);
            float detX = f * value + dt * velocity + hhoo * target;
            float detV = velocity + hoo * (target - value);
            value = detX * detInv;
            velocity = detV * detInv;
            return value;
        }
    }

    public struct Spring3
    {
        public Spring x, y, z;
        public Vector3 Value => new(x.value, y.value, z.value);

        public Vector3 Step(Vector3 target, float frequency, float zeta, float dt) =>
            new(x.Step(target.x, frequency, zeta, dt), y.Step(target.y, frequency, zeta, dt), z.Step(target.z, frequency, zeta, dt));

        public void Kick(Vector3 v) { x.velocity += v.x; y.velocity += v.y; z.velocity += v.z; }
    }
}
