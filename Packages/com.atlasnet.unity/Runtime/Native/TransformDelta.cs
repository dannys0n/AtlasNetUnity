using UnityEngine;

namespace AtlasNet.Native
{
    internal static class TransformDelta
    {
        internal const byte Snap = 8, Compact = 16, Half = 32, PackedRotation = 64;
        private static bool Fits(Vector3 v) =>
            Mathf.Abs(v.x) <= 65504 && Mathf.Abs(v.y) <= 65504 && Mathf.Abs(v.z) <= 65504;

        internal static void Write(NetWriter w, NetworkTransform transform, byte flags, Vector3 p, Quaternion q, Vector3 s)
        {
            if (transform.CompactDeltas || transform.UseHalfFloatPrecision || transform.UseQuaternionCompression)
                flags |= Compact;
            if (transform.UseHalfFloatPrecision && Fits(p) && Fits(s)) flags |= Half;
            if (transform.UseQuaternionCompression) flags |= PackedRotation;
            w.Write(flags);
            if ((flags & Compact) == 0 || (flags & 1) != 0) WriteVector(w, p, flags);
            if ((flags & Compact) == 0 || (flags & 2) != 0)
            {
                if ((flags & PackedRotation) == 0) w.Write(q);
                else
                {
                    q = q.normalized;
                    for (int i = 0; i < 4; i++)
                        w.Write(unchecked((ushort)(short)Mathf.RoundToInt(q[i] * 32767f)));
                }
            }
            if ((flags & 4) != 0) WriteVector(w, s, flags);
        }

        private static void WriteVector(NetWriter w, Vector3 v, byte flags)
        {
            if ((flags & Half) == 0) { w.Write(v); return; }
            w.Write(Mathf.FloatToHalf(v.x));
            w.Write(Mathf.FloatToHalf(v.y));
            w.Write(Mathf.FloatToHalf(v.z));
        }

        internal static Vector3 ReadVector(NetReader r, byte flags) =>
            (flags & Half) == 0 ? r.ReadVector3() :
                new Vector3(Mathf.HalfToFloat(r.ReadUShort()), Mathf.HalfToFloat(r.ReadUShort()), Mathf.HalfToFloat(r.ReadUShort()));

        internal static Quaternion ReadRotation(NetReader r, byte flags)
        {
            if ((flags & PackedRotation) == 0) return r.ReadQuaternion();
            Quaternion q = default;
            for (int i = 0; i < 4; i++) q[i] = unchecked((short)r.ReadUShort()) / 32767f;
            return q.normalized;
        }
    }
}
