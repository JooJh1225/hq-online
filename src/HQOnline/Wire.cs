// Little-endian writer/reader over a byte[], for every message the mod sends or receives.
//
// No unsafe code and no pointers (up to 0.12.5 this used `fixed` pointer reads): numbers are put
// together from bytes. The game's stripped mscorlib has BitConverter.ToSingle,
// DoubleToInt64Bits and Int64BitsToDouble but not ToDouble, SingleToInt32Bits or StructLayout, so
// a float is written by taking its bits from the (exact) double of the same value (FloatBits,
// checked against the real bits in tests/fuzz).
//
// Reading never goes past the message: every read checks the bytes left first and a short or
// damaged message (or one from a modified game) throws WireException, which drops just that
// message (SteamLink.Handle). Strings are at most MaxString characters, and a count read from the
// message can never make a reader allocate more than the message itself holds.
//
// This file has no Unity or Steam code apart from Vector3/Quaternion, so tests/fuzz compiles it
// with small stand-ins and feeds it random and damaged messages.
using System;
using UnityEngine;

namespace HQOnline
{
    public sealed class WireException : Exception
    {
        public WireException(string message) : base(message) { }
    }

    public sealed class Wire
    {
        public const int MaxString = 4000;

        public byte[] Buf;
        public int Pos;
        public Wire(int cap) { Buf = new byte[cap]; }
        public Wire(byte[] data) { Buf = data; }
        public int Len = -1;   // bytes in Buf that are data (a reused receive buffer); -1 = all
        public Wire Reset() { Pos = 0; return this; }

        // ---------- writing ----------
        void Need(int n) { if (Pos + n > Buf.Length) Array.Resize(ref Buf, Math.Max(Buf.Length * 2, Pos + n)); }
        public void U8(byte v) { Need(1); Buf[Pos++] = v; }
        public void U16(ushort v) { Need(2); Buf[Pos++] = (byte)v; Buf[Pos++] = (byte)(v >> 8); }
        public void U32(uint v)
        {
            Need(4);
            Buf[Pos++] = (byte)v; Buf[Pos++] = (byte)(v >> 8); Buf[Pos++] = (byte)(v >> 16); Buf[Pos++] = (byte)(v >> 24);
        }
        public void U64(ulong v) { U32((uint)v); U32((uint)(v >> 32)); }
        public void I16(short v) { U16((ushort)v); }
        public void F32(float v) { U32(FloatBits(v)); }
        public void F64(double v) { U64((ulong)BitConverter.DoubleToInt64Bits(v)); }

        // The IEEE-754 bits of a float, without allocating (BitConverter.GetBytes would, every
        // physics step). A float converts to double exactly, so its bits are the double's
        // exponent re-biased and the top 23 bits of the double's mantissa.
        public static uint FloatBits(float f)
        {
            long d = BitConverter.DoubleToInt64Bits(f);
            uint sign = (uint)((ulong)d >> 63) << 31;
            int exp = (int)((d >> 52) & 0x7FF);
            ulong man = (ulong)d & 0xFFFFFFFFFFFFFUL;
            if (exp == 0x7FF) return sign | 0x7F800000u | (man != 0 ? 0x400000u | (uint)(man >> 29) : 0u);   // infinity, NaN
            if (exp == 0) return sign;   // zero (no float is a subnormal double)
            int e = exp - 1023 + 127;
            if (e >= 0xFF) return sign | 0x7F800000u;
            if (e <= 0)
            {
                // a subnormal float: the implicit leading 1 becomes part of the mantissa
                int shift = 30 - e;
                return shift > 63 ? sign : sign | (uint)((man | (1UL << 52)) >> shift);
            }
            return sign | ((uint)e << 23) | (uint)(man >> 29);
        }
        public void Str(string s)
        {
            s = s ?? "";
            int n = Math.Min(s.Length, MaxString);
            I16((short)n);
            for (int i = 0; i < n; i++) I16((short)s[i]);
        }
        public void V3(Vector3 v) { F32(v.x); F32(v.y); F32(v.z); }
        public void Q16(Quaternion q)
        {
            if (q.w < 0f) { q.x = -q.x; q.y = -q.y; q.z = -q.z; q.w = -q.w; }
            I16(Pack(q.x, 32767f)); I16(Pack(q.y, 32767f)); I16(Pack(q.z, 32767f)); I16(Pack(q.w, 32767f));
        }
        public void V16(Vector3 v, float scale) { I16(Pack(v.x, scale)); I16(Pack(v.y, scale)); I16(Pack(v.z, scale)); }
        static short Pack(float f, float scale)
        {
            float x = f * scale;
            if (!(x > -32767f)) return -32767;   // also NaN
            if (x > 32767f) return 32767;
            return (short)Mathf.RoundToInt(x);
        }

        // ---------- reading ----------
        public int End { get { return Len >= 0 ? Math.Min(Len, Buf.Length) : Buf.Length; } }
        public int Left { get { return End - Pos; } }
        void Take(int n) { if (Pos < 0 || n < 0 || Pos + n > End) throw new WireException("message too short"); }

        public byte RU8() { Take(1); return Buf[Pos++]; }
        public ushort RU16() { Take(2); ushort v = (ushort)(Buf[Pos] | (Buf[Pos + 1] << 8)); Pos += 2; return v; }
        public short RI16() { return (short)RU16(); }
        public uint RU32()
        {
            Take(4);
            uint v = (uint)Buf[Pos] | ((uint)Buf[Pos + 1] << 8) | ((uint)Buf[Pos + 2] << 16) | ((uint)Buf[Pos + 3] << 24);
            Pos += 4;
            return v;
        }
        public ulong RU64() { ulong lo = RU32(), hi = RU32(); return lo | (hi << 32); }
        public float RF32() { Take(4); float v = BitConverter.ToSingle(Buf, Pos); Pos += 4; return v; }   // x86: little-endian like the wire
        public double RF64() { return BitConverter.Int64BitsToDouble((long)RU64()); }

        // A float that must be a real number (positions, rotations, time scales): NaN or infinity
        // from a damaged or hostile message would poison the physics, so the message is dropped.
        public float RFinite()
        {
            float v = RF32();
            if (float.IsNaN(v) || float.IsInfinity(v)) throw new WireException("not a finite number");
            return v;
        }

        public string RStr()
        {
            int n = RI16();
            if (n < 0 || n > MaxString || n * 2 > Left) throw new WireException("bad string length");
            var c = new char[n];
            for (int i = 0; i < c.Length; i++) c[i] = (char)RU16();
            return new string(c);
        }

        // A count followed by `each` bytes per entry (at least): never more than the message holds.
        public int RCount(int each, int max)
        {
            int n = RU8();
            if (n > max || n * Math.Max(each, 1) > Left) throw new WireException("bad count");
            return n;
        }

        public Vector3 RV3() { float x = RFinite(), y = RFinite(), z = RFinite(); return new Vector3(x, y, z); }
        public Quaternion RQ16()
        {
            float x = RI16() / 32767f, y = RI16() / 32767f, z = RI16() / 32767f, w = RI16() / 32767f;
            float m = Mathf.Sqrt(x * x + y * y + z * z + w * w);
            return m > 1e-6f ? new Quaternion(x / m, y / m, z / m, w / m) : Quaternion.identity;
        }
        public Vector3 RV16(float scale) { float x = RI16() / scale, y = RI16() / scale, z = RI16() / scale; return new Vector3(x, y, z); }
    }
}
