using UnityEngine;

namespace FourD
{
    /// <summary>
    /// A rotation "axis" in 4D. Rotations in 4D happen in planes, not around axes, so angular
    /// velocity has 6 components: one for each pair of coordinates.
    /// </summary>
    [System.Serializable]
    public struct Bivector4
    {
        public float xy, xz, xw, yz, yw, zw;

        public Bivector4(float xy, float xz, float xw, float yz, float yw, float zw)
        {
            this.xy = xy; this.xz = xz; this.xw = xw; this.yz = yz; this.yw = yw; this.zw = zw;
        }

        /// <summary>a ^ b, i.e. the antisymmetric matrix a b^T - b a^T.</summary>
        public static Bivector4 Wedge(Vector4 a, Vector4 b) => new Bivector4(
            a.x * b.y - a.y * b.x, a.x * b.z - a.z * b.x, a.x * b.w - a.w * b.x,
            a.y * b.z - a.z * b.y, a.y * b.w - a.w * b.y, a.z * b.w - a.w * b.z);

        /// <summary>Applies the antisymmetric matrix to a vector: the velocity of a point at offset v.</summary>
        public Vector4 Apply(Vector4 v) => new Vector4(
            xy * v.y + xz * v.z + xw * v.w,
            -xy * v.x + yz * v.z + yw * v.w,
            -xz * v.x - yz * v.y + zw * v.w,
            -xw * v.x - yw * v.y - zw * v.z);

        public float SqrMagnitude => xy * xy + xz * xz + xw * xw + yz * yz + yw * yw + zw * zw;

        public static Bivector4 operator +(Bivector4 a, Bivector4 b) => new Bivector4(
            a.xy + b.xy, a.xz + b.xz, a.xw + b.xw, a.yz + b.yz, a.yw + b.yw, a.zw + b.zw);

        public static Bivector4 operator *(Bivector4 a, float s) => new Bivector4(
            a.xy * s, a.xz * s, a.xw * s, a.yz * s, a.yw * s, a.zw * s);

        public static Bivector4 Random(float max)
        {
            float R() => UnityEngine.Random.Range(-max, max);
            return new Bivector4(R(), R(), R(), R(), R(), R());
        }
    }

    public static class Math4D
    {
        /// <summary>Advances a 4x4 rotation matrix by an angular velocity over dt.</summary>
        public static Matrix4x4 Integrate(Matrix4x4 r, Bivector4 omega, float dt)
        {
            for (int c = 0; c < 4; c++)
            {
                Vector4 v = r.GetColumn(c);
                Vector4 dv = omega.Apply(v) * dt;
                r.SetColumn(c, v + dv + omega.Apply(dv) * (0.5f * dt));
            }
            return Orthonormalize(r);
        }

        public static Matrix4x4 Orthonormalize(Matrix4x4 m)
        {
            for (int c = 0; c < 4; c++)
            {
                Vector4 v = m.GetColumn(c);
                for (int k = 0; k < c; k++)
                {
                    Vector4 u = m.GetColumn(k);
                    v -= u * Vector4.Dot(u, v);
                }
                m.SetColumn(c, v / v.magnitude);
            }
            return m;
        }

        /// <summary>Rotation by an angle, in radians, in each of the six planes in turn.</summary>
        public static Matrix4x4 FromPlanes(Bivector4 angles) =>
            Plane(0, 1, angles.xy) * Plane(0, 2, angles.xz) * Plane(1, 2, angles.yz)
            * Plane(0, 3, angles.xw) * Plane(1, 3, angles.yw) * Plane(2, 3, angles.zw);

        static Matrix4x4 Plane(int i, int j, float angle)
        {
            Matrix4x4 m = Matrix4x4.identity;
            m[i, i] = m[j, j] = Mathf.Cos(angle);
            m[i, j] = Mathf.Sin(angle);
            m[j, i] = -m[i, j];
            return m;
        }

        /// <summary>The small rotation leading from one orientation to a nearby one.</summary>
        public static Bivector4 Difference(Matrix4x4 from, Matrix4x4 to)
        {
            Matrix4x4 m = to * from.transpose;
            return new Bivector4(m.m01 - m.m10, m.m02 - m.m20, m.m03 - m.m30,
                m.m12 - m.m21, m.m13 - m.m31, m.m23 - m.m32) * 0.5f;
        }

        public static Matrix4x4 RandomRotation()
        {
            Matrix4x4 m = Matrix4x4.identity;
            for (int i = 0; i < 8; i++) m = Integrate(m, Bivector4.Random(1f), 0.6f);
            return m;
        }
    }

    /// <summary>
    /// The observer: a 3D hyperplane ("slice") through 4D space. Y is always the world's up, while the
    /// other three axes can be rotated into each other, W being the direction we cannot see.
    /// </summary>
    public class View4D
    {
        public Vector4 eye;
        public Vector4 right = new Vector4(1, 0, 0, 0);
        public Vector4 forward = new Vector4(0, 0, 1, 0);
        public Vector4 ana = new Vector4(0, 0, 0, 1);

        /// <summary>4D point to Unity scene position (drops the distance along the hidden axis).</summary>
        public Vector3 Project(Vector4 p)
        {
            Vector4 d = p - eye;
            return new Vector3(Vector4.Dot(right, d), p.y, Vector4.Dot(forward, d));
        }

        /// <summary>Signed distance from the visible slice, along the hidden axis.</summary>
        public float Depth(Vector4 p) => Vector4.Dot(ana, p - eye);

        public Vector3 ProjectDirection(Vector4 v) =>
            new Vector3(Vector4.Dot(right, v), v.y, Vector4.Dot(forward, v));

        /// <summary>Unity direction to 4D direction lying inside the slice.</summary>
        public Vector4 Lift(Vector3 v) => right * v.x + new Vector4(0, v.y, 0, 0) + forward * v.z;

        /// <summary>Turns the slice, swapping the given horizontal direction with the hidden axis.</summary>
        public void RotateIntoAna(Vector3 flatDirection, float radians)
        {
            flatDirection.y = 0;
            if (flatDirection.sqrMagnitude < 1e-8f) return;
            flatDirection.Normalize();
            Vector4 f = Lift(flatDirection);
            Vector4 turned = f * Mathf.Cos(radians) + ana * Mathf.Sin(radians);
            ana = ana * Mathf.Cos(radians) - f * Mathf.Sin(radians);
            right += (turned - f) * flatDirection.x;
            forward += (turned - f) * flatDirection.z;

            right.Normalize();
            forward = (forward - right * Vector4.Dot(right, forward)).normalized;
            ana = (ana - right * Vector4.Dot(right, ana) - forward * Vector4.Dot(forward, ana)).normalized;
        }

        /// <summary>Turns part of the way back to the starting orientation. True once it is there.</summary>
        public bool EaseToStart(float fraction)
        {
            // Y never moves, so the other three axes turn like an ordinary 3D rotation.
            var q = Quaternion.LookRotation(new Vector3(ana.x, ana.z, ana.w), new Vector3(forward.x, forward.z, forward.w));
            if (Quaternion.Angle(q, Quaternion.identity) < 0.1f) { ResetOrientation(); return true; }
            q = Quaternion.Slerp(q, Quaternion.identity, fraction);
            Vector4 Axis(Vector3 v) { v = q * v; return new Vector4(v.x, 0, v.y, v.z); }
            right = Axis(Vector3.right);
            forward = Axis(Vector3.up);
            ana = Axis(Vector3.forward);
            return false;
        }

        public void ResetOrientation()
        {
            right = new Vector4(1, 0, 0, 0);
            forward = new Vector4(0, 0, 1, 0);
            ana = new Vector4(0, 0, 0, 1);
        }
    }
}
