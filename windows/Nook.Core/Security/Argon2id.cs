using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Nook.Core.Security;

/// <summary>
/// Pure-C# RFC 7693 BLAKE2b + RFC 9106 Argon2id memory-hard key derivation function.
/// Zero external dependencies; byte-for-byte identical to macOS Swift `NookCore.Argon2id`.
/// </summary>
public static class Argon2id
{
    public const int DefaultMemoryKiB = 16_384; // 16 MiB (OWASP interactive Argon2id)
    public const int DefaultTimeCost = 3;
    public const int DefaultParallelism = 1;

    private static readonly ulong[] Blake2bIV =
    [
        0x6a09e667f3bcc908UL, 0xbb67ae8584caa73bUL, 0x3c6ef372fe94f82bUL, 0xa54ff53a5f1d36f1UL,
        0x510e527fade682d1UL, 0x9b05688c2b3e6c1fUL, 0x1f83d9abfb41bd6bUL, 0x5be0cd19137e2179UL
    ];

    private static readonly int[][] Blake2bSigma =
    [
        [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15],
        [14, 10, 4, 8, 9, 15, 13, 6, 1, 12, 0, 2, 11, 7, 5, 3],
        [11, 8, 12, 0, 5, 2, 15, 13, 10, 14, 3, 6, 7, 1, 9, 4],
        [7, 9, 3, 1, 13, 12, 11, 14, 2, 6, 5, 10, 4, 0, 15, 8],
        [9, 0, 5, 7, 2, 4, 10, 15, 14, 1, 11, 12, 6, 8, 3, 13],
        [2, 12, 6, 10, 0, 11, 8, 3, 4, 13, 7, 5, 15, 14, 1, 9],
        [12, 5, 1, 15, 14, 13, 4, 10, 0, 7, 6, 3, 9, 2, 8, 11],
        [13, 11, 7, 14, 12, 1, 3, 9, 5, 0, 15, 4, 8, 6, 2, 10],
        [6, 15, 14, 9, 11, 3, 0, 8, 12, 2, 13, 7, 1, 4, 10, 5],
        [10, 2, 8, 4, 7, 6, 1, 5, 15, 11, 9, 14, 3, 12, 13, 0]
    ];

    public static byte[] DeriveKey(
        ReadOnlySpan<byte> password,
        ReadOnlySpan<byte> salt,
        int memoryKiB = DefaultMemoryKiB,
        int timeCost = DefaultTimeCost,
        int parallelism = DefaultParallelism,
        ReadOnlySpan<byte> secret = default,
        ReadOnlySpan<byte> associatedData = default,
        int tagLength = 32)
    {
        var p = Math.Max(1, parallelism);
        var t = Math.Max(1, timeCost);
        var m = Math.Max(8 * p, memoryKiB);
        var outLen = Math.Max(4, tagLength);

        var h0Input = new byte[40 + password.Length + salt.Length + secret.Length + associatedData.Length];
        var pos = 0;
        WriteLe32(h0Input, ref pos, (uint)p);
        WriteLe32(h0Input, ref pos, (uint)outLen);
        WriteLe32(h0Input, ref pos, (uint)m);
        WriteLe32(h0Input, ref pos, (uint)t);
        WriteLe32(h0Input, ref pos, 0x13u);
        WriteLe32(h0Input, ref pos, 2u); // Argon2id
        WriteLe32(h0Input, ref pos, (uint)password.Length);
        password.CopyTo(h0Input.AsSpan(pos)); pos += password.Length;
        WriteLe32(h0Input, ref pos, (uint)salt.Length);
        salt.CopyTo(h0Input.AsSpan(pos)); pos += salt.Length;
        WriteLe32(h0Input, ref pos, (uint)secret.Length);
        secret.CopyTo(h0Input.AsSpan(pos)); pos += secret.Length;
        WriteLe32(h0Input, ref pos, (uint)associatedData.Length);
        associatedData.CopyTo(h0Input.AsSpan(pos));

        var h0 = Blake2b(h0Input, 64);
        CryptographicOperations.ZeroMemory(h0Input);

        var segmentLength = m / (4 * p);
        var laneLength = segmentLength * 4;
        var memoryBlocks = laneLength * p;
        var mem = new ulong[memoryBlocks * 128];

        var zeroBlock = new ulong[128];
        var inputBlock = new ulong[128];
        var addressBlock = new ulong[128];
        var tempBlock = new ulong[128];
        var outBlock = new ulong[128];
        var rScratch = new ulong[128];
        var zScratch = new ulong[128];
        var finalBlock = new ulong[128];
        var finalBytes = new byte[1024];

        try
        {
            var seedInput = new byte[72];
            Buffer.BlockCopy(h0, 0, seedInput, 0, 64);
            for (var lane = 0; lane < p; lane++)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(seedInput.AsSpan(68, 4), (uint)lane);
                for (var idx = 0; idx < 2; idx++)
                {
                    BinaryPrimitives.WriteUInt32LittleEndian(seedInput.AsSpan(64, 4), (uint)idx);
                    var blockBytes = HashPrime(seedInput, 1024);
                    var baseOff = (lane * laneLength + idx) * 128;
                    for (var k = 0; k < 128; k++)
                    {
                        mem[baseOff + k] = BinaryPrimitives.ReadUInt64LittleEndian(blockBytes.AsSpan(k * 8, 8));
                    }
                    CryptographicOperations.ZeroMemory(blockBytes);
                }
            }
            CryptographicOperations.ZeroMemory(seedInput);

            for (var pass = 0; pass < t; pass++)
            {
                for (var slice = 0; slice < 4; slice++)
                {
                    var dataIndependent = pass == 0 && slice < 2;
                    for (var lane = 0; lane < p; lane++)
                    {
                        ulong addressCounter = 0;
                        if (dataIndependent)
                        {
                            Array.Clear(inputBlock);
                            inputBlock[0] = (ulong)pass;
                            inputBlock[1] = (ulong)lane;
                            inputBlock[2] = (ulong)slice;
                            inputBlock[3] = (ulong)memoryBlocks;
                            inputBlock[4] = (ulong)t;
                            inputBlock[5] = 2UL;
                        }

                        var startIndex = (pass == 0 && slice == 0) ? 2 : 0;
                        for (var index = startIndex; index < segmentLength; index++)
                        {
                            var currCol = slice * segmentLength + index;
                            var prevCol = currCol == 0 ? laneLength - 1 : currCol - 1;
                            var currBase = (lane * laneLength + currCol) * 128;
                            var prevBase = (lane * laneLength + prevCol) * 128;

                            uint j1, j2;
                            if (dataIndependent)
                            {
                                var posInAddr = index % 128;
                                if (posInAddr == 0 || (pass == 0 && slice == 0 && index == 2 && addressCounter == 0))
                                {
                                    addressCounter++;
                                    inputBlock[6] = addressCounter;
                                    Compress(zeroBlock, inputBlock, tempBlock, rScratch, zScratch);
                                    Compress(zeroBlock, tempBlock, addressBlock, rScratch, zScratch);
                                }
                                var word = addressBlock[posInAddr];
                                j1 = (uint)word;
                                j2 = (uint)(word >> 32);
                            }
                            else
                            {
                                var word = mem[prevBase];
                                j1 = (uint)word;
                                j2 = (uint)(word >> 32);
                            }

                            var refLane = (pass == 0 && slice == 0) ? lane : (int)(j2 % (uint)p);
                            var sameLane = refLane == lane;

                            int refAreaSize;
                            if (pass == 0)
                            {
                                if (slice == 0) refAreaSize = index - 1;
                                else if (sameLane) refAreaSize = slice * segmentLength + index - 1;
                                else refAreaSize = slice * segmentLength - (index == 0 ? 1 : 0);
                            }
                            else
                            {
                                if (sameLane) refAreaSize = laneLength - segmentLength + index - 1;
                                else refAreaSize = laneLength - segmentLength - (index == 0 ? 1 : 0);
                            }

                            var x = ((ulong)j1 * j1) >> 32;
                            var y = ((ulong)refAreaSize * x) >> 32;
                            var relPos = (ulong)refAreaSize - 1 - y;

                            var startPos = pass == 0 ? 0 : (((slice + 1) % 4) * segmentLength);
                            var refCol = (startPos + (int)relPos) % laneLength;
                            var refBase = (refLane * laneLength + refCol) * 128;

                            CompressFromMem(mem, prevBase, refBase, outBlock, rScratch, zScratch);
                            if (pass == 0)
                            {
                                Array.Copy(outBlock, 0, mem, currBase, 128);
                            }
                            else
                            {
                                for (var k = 0; k < 128; k++) mem[currBase + k] ^= outBlock[k];
                            }
                        }
                    }
                }
            }

            for (var lane = 0; lane < p; lane++)
            {
                var lastBase = (lane * laneLength + (laneLength - 1)) * 128;
                for (var k = 0; k < 128; k++) finalBlock[k] ^= mem[lastBase + k];
            }

            for (var k = 0; k < 128; k++)
            {
                BinaryPrimitives.WriteUInt64LittleEndian(finalBytes.AsSpan(k * 8, 8), finalBlock[k]);
            }

            return HashPrime(finalBytes, outLen);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(h0);
            CryptographicOperations.ZeroMemory(finalBytes);
            CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(mem.AsSpan()));
            CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(finalBlock.AsSpan()));
            CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(outBlock.AsSpan()));
            CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(tempBlock.AsSpan()));
            CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(addressBlock.AsSpan()));
            CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(inputBlock.AsSpan()));
            CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(zeroBlock.AsSpan()));
            CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(rScratch.AsSpan()));
            CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(zScratch.AsSpan()));
        }
    }

    private static void Compress(ulong[] x, ulong[] y, ulong[] output, ulong[] r, ulong[] z)
    {
        for (var i = 0; i < 128; i++)
        {
            var v = x[i] ^ y[i];
            r[i] = v;
            z[i] = v;
        }
        ApplyPermutation(z);
        for (var i = 0; i < 128; i++) output[i] = z[i] ^ r[i];
    }

    private static void CompressFromMem(ulong[] mem, int xBase, int yBase, ulong[] output, ulong[] r, ulong[] z)
    {
        for (var i = 0; i < 128; i++)
        {
            var v = mem[xBase + i] ^ mem[yBase + i];
            r[i] = v;
            z[i] = v;
        }
        ApplyPermutation(z);
        for (var i = 0; i < 128; i++) output[i] = z[i] ^ r[i];
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void ApplyPermutation(ulong[] z)
    {
        for (var row = 0; row < 8; row++)
        {
            var b = row * 16;
            Blake2Round(
                ref z[b + 0], ref z[b + 1], ref z[b + 2], ref z[b + 3],
                ref z[b + 4], ref z[b + 5], ref z[b + 6], ref z[b + 7],
                ref z[b + 8], ref z[b + 9], ref z[b + 10], ref z[b + 11],
                ref z[b + 12], ref z[b + 13], ref z[b + 14], ref z[b + 15]);
        }
        for (var col = 0; col < 8; col++)
        {
            var c = col * 2;
            Blake2Round(
                ref z[c + 0], ref z[c + 1], ref z[c + 16], ref z[c + 17],
                ref z[c + 32], ref z[c + 33], ref z[c + 48], ref z[c + 49],
                ref z[c + 64], ref z[c + 65], ref z[c + 80], ref z[c + 81],
                ref z[c + 96], ref z[c + 97], ref z[c + 112], ref z[c + 113]);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Blake2Round(
        ref ulong v0, ref ulong v1, ref ulong v2, ref ulong v3,
        ref ulong v4, ref ulong v5, ref ulong v6, ref ulong v7,
        ref ulong v8, ref ulong v9, ref ulong v10, ref ulong v11,
        ref ulong v12, ref ulong v13, ref ulong v14, ref ulong v15)
    {
        Gb(ref v0, ref v4, ref v8, ref v12);
        Gb(ref v1, ref v5, ref v9, ref v13);
        Gb(ref v2, ref v6, ref v10, ref v14);
        Gb(ref v3, ref v7, ref v11, ref v15);

        Gb(ref v0, ref v5, ref v10, ref v15);
        Gb(ref v1, ref v6, ref v11, ref v12);
        Gb(ref v2, ref v7, ref v8, ref v13);
        Gb(ref v3, ref v4, ref v9, ref v14);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Gb(ref ulong a, ref ulong b, ref ulong c, ref ulong d)
    {
        a = a + b + 2UL * (uint)a * (uint)b;
        d = BitOperations.RotateRight(d ^ a, 32);
        c = c + d + 2UL * (uint)c * (uint)d;
        b = BitOperations.RotateRight(b ^ c, 24);
        a = a + b + 2UL * (uint)a * (uint)b;
        d = BitOperations.RotateRight(d ^ a, 16);
        c = c + d + 2UL * (uint)c * (uint)d;
        b = BitOperations.RotateRight(b ^ c, 63);
    }

    private static byte[] HashPrime(ReadOnlySpan<byte> input, int outLen)
    {
        var prefixed = new byte[4 + input.Length];
        try
        {
            BinaryPrimitives.WriteUInt32LittleEndian(prefixed, (uint)outLen);
            input.CopyTo(prefixed.AsSpan(4));

            if (outLen <= 64) return Blake2b(prefixed, outLen);

            var r = ((outLen + 31) / 32) - 2;
            var result = new byte[outLen];
            var v = Blake2b(prefixed, 64);
            try
            {
                Buffer.BlockCopy(v, 0, result, 0, 32);

                var writePos = 32;
                for (var i = 2; i <= r; i++)
                {
                    var next = Blake2b(v, 64);
                    CryptographicOperations.ZeroMemory(v);
                    v = next;
                    Buffer.BlockCopy(v, 0, result, writePos, 32);
                    writePos += 32;
                }

                var remaining = outLen - 32 * r;
                var last = Blake2b(v, remaining);
                try
                {
                    Buffer.BlockCopy(last, 0, result, writePos, remaining);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(last);
                }
                return result;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(v);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(prefixed);
        }
    }

    internal static byte[] Blake2b(ReadOnlySpan<byte> data, int outLen)
    {
        Span<ulong> h = stackalloc ulong[8];
        Blake2bIV.CopyTo(h);
        h[0] ^= 0x0101_0000UL ^ (uint)outLen;

        Span<ulong> m = stackalloc ulong[16];
        Span<byte> block = stackalloc byte[128];
        ulong t0 = 0, t1 = 0;

        if (data.Length == 0)
        {
            m.Clear();
            Blake2bCompress(h, m, 0, 0, isLast: true);
        }
        else
        {
            var offset = 0;
            while (offset < data.Length)
            {
                var chunkLen = Math.Min(128, data.Length - offset);
                var isLast = offset + chunkLen >= data.Length;

                var prevT0 = t0;
                t0 += (ulong)chunkLen;
                if (t0 < prevT0) t1++;

                block.Clear();
                data.Slice(offset, chunkLen).CopyTo(block);
                for (var i = 0; i < 16; i++)
                {
                    m[i] = BinaryPrimitives.ReadUInt64LittleEndian(block.Slice(i * 8, 8));
                }

                Blake2bCompress(h, m, t0, t1, isLast);
                offset += chunkLen;
            }
        }

        var output = new byte[outLen];
        for (var i = 0; i < outLen; i++)
        {
            output[i] = (byte)(h[i / 8] >> ((i % 8) * 8));
        }
        CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(h));
        CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(m));
        CryptographicOperations.ZeroMemory(block);
        return output;
    }

    private static void Blake2bCompress(Span<ulong> h, ReadOnlySpan<ulong> m, ulong t0, ulong t1, bool isLast)
    {
        Span<ulong> v = stackalloc ulong[16];
        for (var i = 0; i < 8; i++)
        {
            v[i] = h[i];
            v[i + 8] = Blake2bIV[i];
        }
        v[12] ^= t0;
        v[13] ^= t1;
        if (isLast) v[14] = ~v[14];

        for (var round = 0; round < 12; round++)
        {
            var s = Blake2bSigma[round % 10];
            G(v, 0, 4, 8, 12, m[s[0]], m[s[1]]);
            G(v, 1, 5, 9, 13, m[s[2]], m[s[3]]);
            G(v, 2, 6, 10, 14, m[s[4]], m[s[5]]);
            G(v, 3, 7, 11, 15, m[s[6]], m[s[7]]);
            G(v, 0, 5, 10, 15, m[s[8]], m[s[9]]);
            G(v, 1, 6, 11, 12, m[s[10]], m[s[11]]);
            G(v, 2, 7, 8, 13, m[s[12]], m[s[13]]);
            G(v, 3, 4, 9, 14, m[s[14]], m[s[15]]);
        }

        for (var i = 0; i < 8; i++) h[i] ^= v[i] ^ v[i + 8];
        CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(v));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void G(Span<ulong> v, int a, int b, int c, int d, ulong x, ulong y)
    {
        v[a] = v[a] + v[b] + x;
        v[d] = BitOperations.RotateRight(v[d] ^ v[a], 32);
        v[c] = v[c] + v[d];
        v[b] = BitOperations.RotateRight(v[b] ^ v[c], 24);
        v[a] = v[a] + v[b] + y;
        v[d] = BitOperations.RotateRight(v[d] ^ v[a], 16);
        v[c] = v[c] + v[d];
        v[b] = BitOperations.RotateRight(v[b] ^ v[c], 63);
    }

    private static void WriteLe32(byte[] buffer, ref int pos, uint value)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(pos, 4), value);
        pos += 4;
    }
}
