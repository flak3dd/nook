using System.Numerics;
using System.Text;

namespace Nook.Core.Services;

/// <summary>
/// Self-contained ISO/IEC 18004 QR Code decoder (and byte-mode encoder for tests/verification)
/// supporting Versions 1–14, all EC levels (L/M/Q/H), all 8 masks, BCH format tolerance, and GF(256)
/// Reed-Solomon error correction — zero external dependencies.
/// </summary>
public static class QrCodeCodec
{
    public enum EcLevel
    {
        L = 0,
        M = 1,
        Q = 2,
        H = 3
    }

    private readonly record struct BlockSpec(int EcPerBlock, int G1Blocks, int G1Data, int G2Blocks, int G2Data)
    {
        public int TotalBlocks => G1Blocks + G2Blocks;
        public int TotalDataCodewords => G1Blocks * G1Data + G2Blocks * G2Data;
        public int TotalCodewords => TotalDataCodewords + TotalBlocks * EcPerBlock;
    }

    // ISO/IEC 18004 Table 9 for Versions 1..14, indexed [version - 1, (int)ecLevel]
    private static readonly BlockSpec[,] BlockTable =
    {
        // V1 (26)
        { new(7, 1, 19, 0, 0), new(10, 1, 16, 0, 0), new(13, 1, 13, 0, 0), new(17, 1, 9, 0, 0) },
        // V2 (44)
        { new(10, 1, 34, 0, 0), new(16, 1, 28, 0, 0), new(22, 1, 22, 0, 0), new(28, 1, 16, 0, 0) },
        // V3 (70)
        { new(15, 1, 55, 0, 0), new(26, 1, 44, 0, 0), new(18, 2, 17, 0, 0), new(22, 2, 13, 0, 0) },
        // V4 (100)
        { new(20, 1, 80, 0, 0), new(18, 2, 32, 0, 0), new(26, 2, 24, 0, 0), new(16, 4, 9, 0, 0) },
        // V5 (134)
        { new(26, 1, 108, 0, 0), new(24, 2, 43, 0, 0), new(18, 2, 15, 2, 16), new(22, 2, 11, 2, 12) },
        // V6 (172)
        { new(18, 2, 68, 0, 0), new(16, 4, 27, 0, 0), new(24, 4, 19, 0, 0), new(28, 4, 15, 0, 0) },
        // V7 (196)
        { new(20, 2, 78, 0, 0), new(18, 4, 31, 0, 0), new(18, 2, 14, 4, 15), new(26, 4, 13, 1, 14) },
        // V8 (242)
        { new(24, 2, 97, 0, 0), new(22, 2, 38, 2, 39), new(22, 4, 18, 2, 19), new(26, 4, 14, 2, 15) },
        // V9 (292)
        { new(30, 2, 116, 0, 0), new(22, 3, 36, 2, 37), new(20, 4, 16, 4, 17), new(24, 4, 12, 4, 13) },
        // V10 (346)
        { new(18, 2, 68, 2, 69), new(26, 4, 43, 1, 44), new(24, 6, 19, 2, 20), new(28, 6, 15, 2, 16) },
        // V11 (404)
        { new(20, 4, 81, 0, 0), new(30, 1, 50, 4, 51), new(28, 4, 22, 4, 23), new(24, 3, 12, 8, 13) },
        // V12 (466)
        { new(24, 2, 92, 2, 93), new(22, 6, 36, 2, 37), new(26, 4, 20, 6, 21), new(28, 7, 14, 4, 15) },
        // V13 (532)
        { new(26, 4, 107, 0, 0), new(22, 8, 37, 1, 38), new(24, 8, 20, 4, 21), new(22, 12, 11, 4, 12) },
        // V14 (581)
        { new(30, 3, 115, 1, 116), new(24, 4, 40, 5, 41), new(20, 11, 16, 5, 17), new(24, 11, 12, 5, 13) }
    };

    private static readonly int[][] AlignmentPositions =
    [
        [],
        [6, 18],
        [6, 22],
        [6, 26],
        [6, 30],
        [6, 34],
        [6, 22, 38],
        [6, 24, 42],
        [6, 26, 46],
        [6, 28, 50],
        [6, 30, 54],
        [6, 32, 58],
        [6, 34, 62],
        [6, 26, 46, 66]
    ];

    // Precomputed GF(256) log/exp tables with primitive polynomial 0x11D
    private static readonly byte[] GfExp = new byte[512];
    private static readonly byte[] GfLog = new byte[256];
    private static readonly (int FormatBits, EcLevel Ec, int Mask)[] ValidFormats = new (int, EcLevel, int)[32];

    static QrCodeCodec()
    {
        var x = 1;
        for (var i = 0; i < 255; i++)
        {
            GfExp[i] = (byte)x;
            GfLog[x] = (byte)i;
            x <<= 1;
            if ((x & 0x100) != 0) x ^= 0x11D;
        }
        for (var i = 255; i < 512; i++) GfExp[i] = GfExp[i - 255];

        var idx = 0;
        for (var ecBits = 0; ecBits < 4; ecBits++)
        {
            var ec = ecBits switch { 1 => EcLevel.L, 0 => EcLevel.M, 3 => EcLevel.Q, _ => EcLevel.H };
            for (var mask = 0; mask < 8; mask++)
            {
                var data = (ecBits << 3) | mask;
                var rem = data << 10;
                for (var bit = 14; bit >= 10; bit--)
                {
                    if (((rem >> bit) & 1) != 0) rem ^= 0x537 << (bit - 10);
                }
                var fmt = ((data << 10) | rem) ^ 0x5412;
                ValidFormats[idx++] = (fmt, ec, mask);
            }
        }
    }

    /// <summary>
    /// Decodes a QR code from a grayscale luminance buffer (0 = black, 255 = white, row-major width*height).
    /// </summary>
    public static string? DecodeFromGrayscale(byte[] luminance, int width, int height)
    {
        if (width < 21 || height < 21 || luminance.Length < width * height) return null;

        // Try global Otsu threshold first, then mid-threshold fallback
        var otsu = ComputeOtsuThreshold(luminance, width * height);
        foreach (var threshold in new[] { otsu, (byte)128, (byte)160, (byte)96 })
        {
            var binary = new bool[width * height];
            for (var i = 0; i < width * height; i++) binary[i] = luminance[i] < threshold;

            var finders = LocateFinderPatterns(binary, width, height);
            if (finders.Count < 3) continue;

            // Try top candidate triples
            var candidates = finders.OrderByDescending(f => f.Score).Take(8).ToList();
            for (var a = 0; a < candidates.Count; a++)
            for (var b = a + 1; b < candidates.Count; b++)
            for (var c = b + 1; c < candidates.Count; c++)
            {
                if (TryDecodeFromTriple(binary, width, height, candidates[a], candidates[b], candidates[c]) is { } text)
                {
                    return text;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Decodes a QR code directly from a boolean module matrix (true = dark module, N x N where N = 17 + 4*V).
    /// </summary>
    public static string? DecodeMatrix(bool[,] modules)
    {
        var n = modules.GetLength(0);
        if (n != modules.GetLength(1) || n < 21 || (n - 17) % 4 != 0) return null;
        var version = (n - 17) / 4;
        if (version is < 1 or > 14) return null;

        // Try original and 90/180/270 rotations in case finder ordering was rotated
        var current = modules;
        for (var rot = 0; rot < 4; rot++)
        {
            if (TryDecodeOrientedMatrix(current, version) is { } text) return text;
            current = Rotate90(current);
        }
        return null;
    }

    /// <summary>
    /// Encodes a UTF-8 string into a Version 1–14 QR code boolean matrix (true = dark module) using Byte mode.
    /// Useful for self-tests and QR display/verification.
    /// </summary>
    public static bool[,] EncodeByteMode(string text, EcLevel ec = EcLevel.M)
    {
        var payload = Encoding.UTF8.GetBytes(text);
        var version = 0;
        for (var v = 1; v <= 14; v++)
        {
            var spec = BlockTable[v - 1, (int)ec];
            var charCountBits = v <= 9 ? 8 : 16;
            var neededBits = 4 + charCountBits + payload.Length * 8;
            if ((neededBits + 7) / 8 <= spec.TotalDataCodewords)
            {
                version = v;
                break;
            }
        }
        if (version == 0) throw new ArgumentException("Payload exceeds Version 14 QR capacity.");

        var bSpec = BlockTable[version - 1, (int)ec];
        var n = 17 + 4 * version;

        // Build data bitstream
        var bits = new List<int>();
        void AppendBits(int value, int count)
        {
            for (var i = count - 1; i >= 0; i--) bits.Add((value >> i) & 1);
        }
        AppendBits(0b0100, 4); // Byte mode
        AppendBits(payload.Length, version <= 9 ? 8 : 16);
        foreach (var b in payload) AppendBits(b, 8);

        var maxDataBits = bSpec.TotalDataCodewords * 8;
        var term = Math.Min(4, maxDataBits - bits.Count);
        for (var i = 0; i < term; i++) bits.Add(0);
        while (bits.Count % 8 != 0) bits.Add(0);

        var dataBytes = new List<byte>(bSpec.TotalDataCodewords);
        for (var i = 0; i < bits.Count; i += 8)
        {
            byte val = 0;
            for (var j = 0; j < 8; j++) val = (byte)((val << 1) | bits[i + j]);
            dataBytes.Add(val);
        }
        byte[] padBytes = [0xEC, 0x11];
        var padIdx = 0;
        while (dataBytes.Count < bSpec.TotalDataCodewords)
        {
            dataBytes.Add(padBytes[padIdx++ & 1]);
        }

        // Split into RS blocks & compute EC codewords
        var dataBlocks = new List<byte[]>();
        var ecBlocks = new List<byte[]>();
        var cursor = 0;
        for (var i = 0; i < bSpec.G1Blocks; i++)
        {
            var blk = dataBytes.GetRange(cursor, bSpec.G1Data).ToArray();
            cursor += bSpec.G1Data;
            dataBlocks.Add(blk);
            ecBlocks.Add(RsComputeRemainder(blk, bSpec.EcPerBlock));
        }
        for (var i = 0; i < bSpec.G2Blocks; i++)
        {
            var blk = dataBytes.GetRange(cursor, bSpec.G2Data).ToArray();
            cursor += bSpec.G2Data;
            dataBlocks.Add(blk);
            ecBlocks.Add(RsComputeRemainder(blk, bSpec.EcPerBlock));
        }

        // Interleave codewords
        var interleaved = new List<byte>(bSpec.TotalCodewords);
        var maxDataLen = Math.Max(bSpec.G1Data, bSpec.G2Data);
        for (var i = 0; i < maxDataLen; i++)
        {
            foreach (var blk in dataBlocks)
            {
                if (i < blk.Length) interleaved.Add(blk[i]);
            }
        }
        for (var i = 0; i < bSpec.EcPerBlock; i++)
        {
            foreach (var ecBlk in ecBlocks) interleaved.Add(ecBlk[i]);
        }

        // Place function patterns + data with mask 0
        var matrix = new bool[n, n];
        var isFunction = BuildFunctionMask(version);
        DrawFunctionPatterns(matrix, version);

        const int mask = 0;
        var bitIdx = 0;
        var totalBits = interleaved.Count * 8;
        var upward = true;
        for (var right = n - 1; right >= 1; right -= 2)
        {
            if (right == 6) right = 5;
            for (var step = 0; step < n; step++)
            {
                var r = upward ? (n - 1 - step) : step;
                for (var dx = 0; dx < 2; dx++)
                {
                    var c = right - dx;
                    if (isFunction[r, c]) continue;
                    var bit = bitIdx < totalBits && ((interleaved[bitIdx >> 3] >> (7 - (bitIdx & 7))) & 1) != 0;
                    bitIdx++;
                    matrix[r, c] = bit ^ MaskBit(mask, r, c);
                }
            }
            upward = !upward;
        }

        WriteFormatBits(matrix, ec, mask);
        if (version >= 7) WriteVersionBits(matrix, version);
        return matrix;
    }

    // MARK: - Matrix Decoding Core

    private static string? TryDecodeOrientedMatrix(bool[,] modules, int version)
    {
        var n = modules.GetLength(0);
        // Verify top-left, top-right, bottom-left finder centers are dark
        if (!modules[3, 3] || !modules[3, n - 4] || !modules[n - 4, 3]) return null;

        // Read both copies of 15-bit format info and pick closest valid BCH(15,5) format
        var fmt1 = ReadFormat1(modules);
        var fmt2 = ReadFormat2(modules, n);
        var bestFormat = MatchBestFormat(fmt1, fmt2);
        if (bestFormat is null) return null;

        var (ec, mask) = bestFormat.Value;
        var spec = BlockTable[version - 1, (int)ec];
        var isFunction = BuildFunctionMask(version);

        // Extract codewords in zigzag order
        var rawCodewords = new byte[spec.TotalCodewords];
        var cwIdx = 0;
        var curByte = 0;
        var bitCount = 0;
        var upward = true;

        for (var right = n - 1; right >= 1; right -= 2)
        {
            if (right == 6) right = 5;
            for (var step = 0; step < n; step++)
            {
                var r = upward ? (n - 1 - step) : step;
                for (var dx = 0; dx < 2; dx++)
                {
                    var c = right - dx;
                    if (isFunction[r, c]) continue;
                    var bit = modules[r, c] ^ MaskBit(mask, r, c);
                    curByte = (curByte << 1) | (bit ? 1 : 0);
                    bitCount++;
                    if (bitCount == 8)
                    {
                        if (cwIdx < rawCodewords.Length) rawCodewords[cwIdx++] = (byte)curByte;
                        curByte = 0;
                        bitCount = 0;
                    }
                }
            }
            upward = !upward;
        }

        if (cwIdx < rawCodewords.Length) return null;

        // De-interleave blocks
        var totalBlocks = spec.TotalBlocks;
        var blocks = new byte[totalBlocks][];
        var dataLens = new int[totalBlocks];
        for (var i = 0; i < spec.G1Blocks; i++)
        {
            dataLens[i] = spec.G1Data;
            blocks[i] = new byte[spec.G1Data + spec.EcPerBlock];
        }
        for (var i = 0; i < spec.G2Blocks; i++)
        {
            dataLens[spec.G1Blocks + i] = spec.G2Data;
            blocks[spec.G1Blocks + i] = new byte[spec.G2Data + spec.EcPerBlock];
        }

        var pos = 0;
        var maxDataLen = Math.Max(spec.G1Data, spec.G2Data);
        for (var i = 0; i < maxDataLen; i++)
        {
            for (var b = 0; b < totalBlocks; b++)
            {
                if (i < dataLens[b]) blocks[b][i] = rawCodewords[pos++];
            }
        }
        for (var i = 0; i < spec.EcPerBlock; i++)
        {
            for (var b = 0; b < totalBlocks; b++)
            {
                blocks[b][dataLens[b] + i] = rawCodewords[pos++];
            }
        }

        // Reed-Solomon error correction per block
        var allData = new List<byte>(spec.TotalDataCodewords);
        for (var b = 0; b < totalBlocks; b++)
        {
            if (!RsCorrect(blocks[b], spec.EcPerBlock)) return null;
            for (var i = 0; i < dataLens[b]; i++) allData.Add(blocks[b][i]);
        }

        return ParseDataBitstream(allData, version);
    }

    private static string? ParseDataBitstream(List<byte> data, int version)
    {
        var reader = new BitReader(data);
        var sb = new StringBuilder();
        var rawBytes = new List<byte>();

        void FlushBytes()
        {
            if (rawBytes.Count > 0)
            {
                sb.Append(Encoding.UTF8.GetString(rawBytes.ToArray()));
                rawBytes.Clear();
            }
        }

        const string alnum = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ $%*+-./:";

        while (reader.Remaining >= 4)
        {
            var mode = reader.Read(4);
            if (mode == 0) break; // Terminator

            if (mode == 0b0111) // ECI
            {
                if (reader.Remaining < 8) return null;
                var first = reader.Read(8);
                if ((first & 0x80) != 0)
                {
                    if ((first & 0x40) == 0) _ = reader.Read(8);
                    else _ = reader.Read(16);
                }
                continue;
            }

            if (mode == 0b0100) // Byte mode
            {
                var countBits = version <= 9 ? 8 : 16;
                if (reader.Remaining < countBits) return null;
                var count = reader.Read(countBits);
                if (reader.Remaining < count * 8) return null;
                for (var i = 0; i < count; i++) rawBytes.Add((byte)reader.Read(8));
                continue;
            }

            FlushBytes();
            if (mode == 0b0010) // Alphanumeric
            {
                var countBits = version <= 9 ? 9 : 11;
                if (reader.Remaining < countBits) return null;
                var count = reader.Read(countBits);
                while (count >= 2)
                {
                    if (reader.Remaining < 11) return null;
                    var v = reader.Read(11);
                    if (v / 45 >= alnum.Length || v % 45 >= alnum.Length) return null;
                    sb.Append(alnum[v / 45]);
                    sb.Append(alnum[v % 45]);
                    count -= 2;
                }
                if (count == 1)
                {
                    if (reader.Remaining < 6) return null;
                    var v = reader.Read(6);
                    if (v >= alnum.Length) return null;
                    sb.Append(alnum[v]);
                }
            }
            else if (mode == 0b0001) // Numeric
            {
                var countBits = version <= 9 ? 10 : 12;
                if (reader.Remaining < countBits) return null;
                var count = reader.Read(countBits);
                while (count >= 3)
                {
                    if (reader.Remaining < 10) return null;
                    sb.Append(reader.Read(10).ToString("D3"));
                    count -= 3;
                }
                if (count == 2)
                {
                    if (reader.Remaining < 7) return null;
                    sb.Append(reader.Read(7).ToString("D2"));
                }
                else if (count == 1)
                {
                    if (reader.Remaining < 4) return null;
                    sb.Append(reader.Read(4).ToString("D1"));
                }
            }
            else
            {
                return null;
            }
        }

        FlushBytes();
        var text = sb.ToString();
        return text.Length > 0 ? text : null;
    }

    // MARK: - Finder Pattern Localization & Affine Grid Sampling

    private sealed class FinderCandidate(double x, double y, double moduleSize)
    {
        public double X { get; set; } = x;
        public double Y { get; set; } = y;
        public double ModuleSize { get; set; } = moduleSize;
        public int Score { get; set; } = 1;
    }

    private static byte ComputeOtsuThreshold(byte[] lum, int count)
    {
        Span<int> hist = stackalloc int[256];
        for (var i = 0; i < count; i++) hist[lum[i]]++;

        double sum = 0;
        for (var i = 0; i < 256; i++) sum += i * hist[i];

        double sumB = 0, maxVar = -1;
        int wB = 0;
        byte best = 128;

        for (var t = 0; t < 256; t++)
        {
            wB += hist[t];
            if (wB == 0) continue;
            var wF = count - wB;
            if (wF == 0) break;
            sumB += t * hist[t];
            var mB = sumB / wB;
            var mF = (sum - sumB) / wF;
            var between = (double)wB * wF * (mB - mF) * (mB - mF);
            if (between > maxVar)
            {
                maxVar = between;
                best = (byte)t;
            }
        }
        return best;
    }

    private static List<FinderCandidate> LocateFinderPatterns(bool[] binary, int width, int height)
    {
        var found = new List<FinderCandidate>();
        var step = Math.Max(1, height / 220);
        Span<int> runs = stackalloc int[5];

        for (var y = 0; y < height; y += step)
        {
            runs.Clear();
            var state = 0;
            for (var x = 0; x < width; x++)
            {
                var dark = binary[y * width + x];
                if (dark)
                {
                    if ((state & 1) == 1) state++;
                    runs[state]++;
                }
                else
                {
                    if ((state & 1) == 0)
                    {
                        if (state == 4)
                        {
                            if (MatchesFinderRatio(runs))
                            {
                                var total = runs[0] + runs[1] + runs[2] + runs[3] + runs[4];
                                var modSize = total / 7.0;
                                var cx = x - runs[4] - runs[3] - runs[2] / 2.0;
                                if (VerifyVertical(binary, width, height, (int)Math.Round(cx), y, modSize, out var cy))
                                {
                                    AddOrMergeFinder(found, cx, cy, modSize);
                                }
                            }
                            runs[0] = runs[2]; runs[1] = runs[3]; runs[2] = runs[4];
                            runs[3] = 1; runs[4] = 0;
                            state = 3;
                        }
                        else
                        {
                            state++;
                            runs[state]++;
                        }
                    }
                    else
                    {
                        runs[state]++;
                    }
                }
            }
            if (state == 4 && MatchesFinderRatio(runs))
            {
                var total = runs[0] + runs[1] + runs[2] + runs[3] + runs[4];
                var modSize = total / 7.0;
                var cx = width - runs[4] - runs[3] - runs[2] / 2.0;
                if (VerifyVertical(binary, width, height, (int)Math.Round(cx), y, modSize, out var cy))
                {
                    AddOrMergeFinder(found, cx, cy, modSize);
                }
            }
        }
        return found;
    }

    private static bool MatchesFinderRatio(ReadOnlySpan<int> r)
    {
        var total = r[0] + r[1] + r[2] + r[3] + r[4];
        if (total < 7) return false;
        var mod = total / 7.0;
        var tol = mod * 0.55;
        return Math.Abs(r[0] - mod) < tol &&
               Math.Abs(r[1] - mod) < tol &&
               Math.Abs(r[2] - 3 * mod) < 3 * tol &&
               Math.Abs(r[3] - mod) < tol &&
               Math.Abs(r[4] - mod) < tol;
    }

    private static bool VerifyVertical(bool[] bin, int w, int h, int cx, int startY, double expectedMod, out double cy)
    {
        cy = startY;
        if (cx < 0 || cx >= w) return false;
        var maxRun = (int)Math.Ceiling(expectedMod * 5);

        int y = startY, r2Up = 0, r1 = 0, r0 = 0;
        while (y >= 0 && bin[y * w + cx] && r2Up <= maxRun) { r2Up++; y--; }
        if (y < 0 || r2Up > maxRun) return false;
        while (y >= 0 && !bin[y * w + cx] && r1 <= maxRun) { r1++; y--; }
        if (y < 0 || r1 > maxRun) return false;
        while (y >= 0 && bin[y * w + cx] && r0 <= maxRun) { r0++; y--; }
        if (r0 == 0 || r0 > maxRun) return false;

        y = startY + 1;
        int r2Down = 0, r3 = 0, r4 = 0;
        while (y < h && bin[y * w + cx] && r2Down <= maxRun) { r2Down++; y++; }
        if (y >= h || r2Down > maxRun) return false;
        while (y < h && !bin[y * w + cx] && r3 <= maxRun) { r3++; y++; }
        if (y >= h || r3 > maxRun) return false;
        while (y < h && bin[y * w + cx] && r4 <= maxRun) { r4++; y++; }
        if (r4 == 0 || r4 > maxRun) return false;

        Span<int> vr = [r0, r1, r2Up + r2Down, r3, r4];
        if (!MatchesFinderRatio(vr)) return false;

        cy = y - r4 - r3 - (r2Up + r2Down) / 2.0;
        return true;
    }

    private static void AddOrMergeFinder(List<FinderCandidate> list, double cx, double cy, double modSize)
    {
        foreach (var existing in list)
        {
            if (Math.Abs(existing.X - cx) <= modSize * 1.5 && Math.Abs(existing.Y - cy) <= modSize * 1.5)
            {
                var n = existing.Score + 1;
                existing.X = (existing.X * existing.Score + cx) / n;
                existing.Y = (existing.Y * existing.Score + cy) / n;
                existing.ModuleSize = (existing.ModuleSize * existing.Score + modSize) / n;
                existing.Score = n;
                return;
            }
        }
        list.Add(new FinderCandidate(cx, cy, modSize));
    }

    private static string? TryDecodeFromTriple(bool[] bin, int w, int h, FinderCandidate p0, FinderCandidate p1, FinderCandidate p2)
    {
        // Identify Top-Left (corner opposite longest hypotenuse), Top-Right, Bottom-Left
        var d01 = DistSq(p0, p1);
        var d12 = DistSq(p1, p2);
        var d02 = DistSq(p0, p2);

        FinderCandidate tl, a, b;
        if (d12 >= d01 && d12 >= d02) { tl = p0; a = p1; b = p2; }
        else if (d02 >= d01 && d02 >= d12) { tl = p1; a = p0; b = p2; }
        else { tl = p2; a = p0; b = p1; }

        // Cross product determines TR vs BL (in screen coords Y down: (TR - TL) x (BL - TL) > 0)
        var cross = (a.X - tl.X) * (b.Y - tl.Y) - (a.Y - tl.Y) * (b.X - tl.X);
        var (tr, bl) = cross > 0 ? (a, b) : (b, a);

        var modAvg = (tl.ModuleSize + tr.ModuleSize + bl.ModuleSize) / 3.0;
        if (modAvg < 1.0) return null;

        var distTop = Math.Sqrt(DistSq(tl, tr));
        var distLeft = Math.Sqrt(DistSq(tl, bl));
        var avgDist = (distTop + distLeft) / 2.0;
        var estDim = (int)Math.Round(avgDist / modAvg) + 7;
        var estVer = Math.Clamp((int)Math.Round((estDim - 17) / 4.0), 1, 14);

        foreach (var v in new[] { estVer, estVer - 1, estVer + 1 })
        {
            if (v is < 1 or > 14) continue;
            var dim = 17 + 4 * v;
            var span = dim - 7.0;
            var ux = (tr.X - tl.X) / span;
            var uy = (tr.Y - tl.Y) / span;
            var vx = (bl.X - tl.X) / span;
            var vy = (bl.Y - tl.Y) / span;

            var grid = new bool[dim, dim];
            for (var r = 0; r < dim; r++)
            {
                for (var c = 0; c < dim; c++)
                {
                    var sx = (int)Math.Round(tl.X + (c - 3) * ux + (r - 3) * vx);
                    var sy = (int)Math.Round(tl.Y + (c - 3) * uy + (r - 3) * vy);
                    if (sx >= 0 && sx < w && sy >= 0 && sy < h)
                    {
                        grid[r, c] = bin[sy * w + sx];
                    }
                }
            }

            if (TryDecodeOrientedMatrix(grid, v) is { } text) return text;
        }
        return null;
    }

    private static double DistSq(FinderCandidate a, FinderCandidate b)
    {
        var dx = a.X - b.X;
        var dy = a.Y - b.Y;
        return dx * dx + dy * dy;
    }

    // MARK: - Reed-Solomon GF(256)

    private static byte GfMul(byte a, byte b) => (a == 0 || b == 0) ? (byte)0 : GfExp[GfLog[a] + GfLog[b]];
    private static byte GfDiv(byte a, byte b) => a == 0 ? (byte)0 : GfExp[(GfLog[a] - GfLog[b] + 255) % 255];

    private static byte[] RsGenerator(int ecCount)
    {
        var poly = new byte[] { 1 };
        for (var i = 0; i < ecCount; i++)
        {
            var next = new byte[poly.Length + 1];
            var root = GfExp[i];
            for (var j = 0; j < poly.Length; j++)
            {
                next[j] ^= poly[j];
                next[j + 1] ^= GfMul(poly[j], root);
            }
            poly = next;
        }
        return poly;
    }

    private static byte[] RsComputeRemainder(byte[] data, int ecCount)
    {
        var gen = RsGenerator(ecCount);
        var rem = new byte[ecCount];
        foreach (var b in data)
        {
            var factor = (byte)(b ^ rem[0]);
            Array.Copy(rem, 1, rem, 0, ecCount - 1);
            rem[ecCount - 1] = 0;
            if (factor != 0)
            {
                for (var j = 0; j < ecCount; j++)
                {
                    rem[j] ^= GfMul(gen[j + 1], factor);
                }
            }
        }
        return rem;
    }

    private static bool RsCorrect(byte[] codeword, int ecCount)
    {
        // Compute syndromes S_i = eval(codeword, alpha^i)
        var synd = new byte[ecCount];
        var anyNonZero = false;
        for (var i = 0; i < ecCount; i++)
        {
            byte s = 0;
            var alphaI = GfExp[i];
            foreach (var c in codeword) s = (byte)(GfMul(s, alphaI) ^ c);
            synd[i] = s;
            if (s != 0) anyNonZero = true;
        }
        if (!anyNonZero) return true;

        // Berlekamp-Massey to find error locator polynomial sigma
        var sigma = new byte[ecCount + 1];
        var prev = new byte[ecCount + 1];
        sigma[0] = 1;
        prev[0] = 1;
        var l = 0;
        var m = 1;
        byte bVal = 1;

        for (var n = 0; n < ecCount; n++)
        {
            var d = synd[n];
            for (var i = 1; i <= l; i++) d ^= GfMul(sigma[i], synd[n - i]);

            if (d == 0)
            {
                m++;
            }
            else
            {
                var tmp = (byte[])sigma.Clone();
                var coef = GfDiv(d, bVal);
                for (var i = 0; i + m <= ecCount; i++)
                {
                    sigma[i + m] ^= GfMul(coef, prev[i]);
                }
                if (2 * l <= n)
                {
                    l = n + 1 - l;
                    prev = tmp;
                    bVal = d;
                    m = 1;
                }
                else
                {
                    m++;
                }
            }
        }

        if (l > ecCount / 2) return false;

        // Chien search for error positions
        var errPos = new List<int>(l);
        for (var i = 0; i < codeword.Length; i++)
        {
            var xInv = GfExp[(255 - i) % 255];
            byte eval = sigma[0];
            byte xPow = 1;
            for (var j = 1; j <= l; j++)
            {
                xPow = GfMul(xPow, xInv);
                eval ^= GfMul(sigma[j], xPow);
            }
            if (eval == 0) errPos.Add(i);
        }
        if (errPos.Count != l) return false;

        // Compute error evaluator Omega(x) = S(x) * sigma(x) mod x^ecCount
        var omega = new byte[ecCount];
        for (var i = 0; i < ecCount; i++)
        {
            byte sum = 0;
            for (var j = 0; j <= Math.Min(i, l); j++)
            {
                sum ^= GfMul(sigma[j], synd[i - j]);
            }
            omega[i] = sum;
        }

        // Forney algorithm to apply magnitudes
        foreach (var p in errPos)
        {
            var xInv = GfExp[(255 - p) % 255];
            byte num = 0;
            byte xp = 1;
            for (var i = 0; i < l; i++)
            {
                num ^= GfMul(omega[i], xp);
                xp = GfMul(xp, xInv);
            }
            byte den = 0;
            for (var i = 1; i <= l; i += 2)
            {
                var xpOdd = GfExp[((i - 1) * (255 - p)) % 255];
                den ^= GfMul(sigma[i], xpOdd);
            }
            if (den == 0) return false;
            var mag = GfDiv(num, den);
            codeword[codeword.Length - 1 - p] ^= mag;
        }

        // Verify corrected syndromes are all zero
        for (var i = 0; i < ecCount; i++)
        {
            byte s = 0;
            var alphaI = GfExp[i];
            foreach (var c in codeword) s = (byte)(GfMul(s, alphaI) ^ c);
            if (s != 0) return false;
        }
        return true;
    }

    // MARK: - QR Structural Helpers

    private static bool[,] BuildFunctionMask(int version)
    {
        var n = 17 + 4 * version;
        var fn = new bool[n, n];
        void MarkRect(int r0, int c0, int h, int w)
        {
            for (var r = Math.Max(0, r0); r < Math.Min(n, r0 + h); r++)
            for (var c = Math.Max(0, c0); c < Math.Min(n, c0 + w); c++)
                fn[r, c] = true;
        }
        // Finders + separators + format strips
        MarkRect(0, 0, 9, 9);
        MarkRect(0, n - 8, 9, 8);
        MarkRect(n - 8, 0, 8, 9);
        // Timing patterns
        for (var i = 0; i < n; i++) { fn[6, i] = true; fn[i, 6] = true; }
        // Alignment patterns
        var align = AlignmentPositions[version - 1];
        foreach (var r in align)
        foreach (var c in align)
        {
            if ((r <= 8 && c <= 8) || (r <= 8 && c >= n - 9) || (r >= n - 9 && c <= 8)) continue;
            MarkRect(r - 2, c - 2, 5, 5);
        }
        // Version info blocks for V >= 7
        if (version >= 7)
        {
            MarkRect(0, n - 11, 6, 3);
            MarkRect(n - 11, 0, 3, 6);
        }
        return fn;
    }

    private static void DrawFunctionPatterns(bool[,] m, int version)
    {
        var n = 17 + 4 * version;
        void DrawFinder(int r0, int c0)
        {
            for (var dr = -1; dr <= 7; dr++)
            for (var dc = -1; dc <= 7; dc++)
            {
                var r = r0 + dr; var c = c0 + dc;
                if (r < 0 || r >= n || c < 0 || c >= n) continue;
                var d = Math.Max(Math.Abs(dr - 3), Math.Abs(dc - 3));
                m[r, c] = d is 0 or 1 or 3;
            }
        }
        DrawFinder(0, 0);
        DrawFinder(0, n - 7);
        DrawFinder(n - 7, 0);
        for (var i = 8; i < n - 8; i++)
        {
            m[6, i] = (i % 2 == 0);
            m[i, 6] = (i % 2 == 0);
        }
        m[n - 8, 8] = true; // Dark module
        var align = AlignmentPositions[version - 1];
        foreach (var r in align)
        foreach (var c in align)
        {
            if ((r <= 8 && c <= 8) || (r <= 8 && c >= n - 9) || (r >= n - 9 && c <= 8)) continue;
            for (var dr = -2; dr <= 2; dr++)
            for (var dc = -2; dc <= 2; dc++)
            {
                m[r + dr, c + dc] = Math.Max(Math.Abs(dr), Math.Abs(dc)) != 1;
            }
        }
    }

    private static void WriteFormatBits(bool[,] m, EcLevel ec, int mask)
    {
        var n = m.GetLength(0);
        var entry = ValidFormats.First(f => f.Ec == ec && f.Mask == mask);
        var bits = entry.FormatBits;

        for (var i = 0; i <= 5; i++) m[8, i] = ((bits >> (14 - i)) & 1) != 0;
        m[8, 7] = ((bits >> 8) & 1) != 0;
        m[8, 8] = ((bits >> 7) & 1) != 0;
        m[7, 8] = ((bits >> 6) & 1) != 0;
        for (var i = 9; i < 15; i++) m[14 - i, 8] = ((bits >> (14 - i)) & 1) != 0;

        for (var i = 0; i < 8; i++) m[8, n - 1 - i] = ((bits >> i) & 1) != 0;
        for (var i = 8; i < 15; i++) m[n - 15 + i, 8] = ((bits >> i) & 1) != 0;
    }

    private static void WriteVersionBits(bool[,] m, int version)
    {
        var n = m.GetLength(0);
        var rem = version << 12;
        for (var bit = 17; bit >= 12; bit--)
        {
            if (((rem >> bit) & 1) != 0) rem ^= 0x1F25 << (bit - 12);
        }
        var bits = (version << 12) | rem;
        for (var i = 0; i < 18; i++)
        {
            var dark = ((bits >> i) & 1) != 0;
            var a = n - 11 + (i % 3);
            var b = i / 3;
            m[b, a] = dark;
            m[a, b] = dark;
        }
    }

    private static int ReadFormat1(bool[,] m)
    {
        var bits = 0;
        for (var i = 0; i <= 5; i++) bits = (bits << 1) | (m[8, i] ? 1 : 0);
        bits = (bits << 1) | (m[8, 7] ? 1 : 0);
        bits = (bits << 1) | (m[8, 8] ? 1 : 0);
        bits = (bits << 1) | (m[7, 8] ? 1 : 0);
        for (var i = 5; i >= 0; i--) bits = (bits << 1) | (m[i, 8] ? 1 : 0);
        return bits;
    }

    private static int ReadFormat2(bool[,] m, int n)
    {
        var bits = 0;
        for (var i = 0; i < 7; i++) bits = (bits << 1) | (m[n - 1 - i, 8] ? 1 : 0);
        for (var i = 7; i >= 0; i--) bits = (bits << 1) | (m[8, n - 1 - i] ? 1 : 0);
        return bits;
    }

    private static (EcLevel Ec, int Mask)? MatchBestFormat(int f1, int f2)
    {
        var bestDist = int.MaxValue;
        (EcLevel Ec, int Mask)? best = null;
        foreach (var (fmt, ec, mask) in ValidFormats)
        {
            var d1 = BitOperations.PopCount((uint)(fmt ^ f1));
            var d2 = BitOperations.PopCount((uint)(fmt ^ f2));
            var d = Math.Min(d1, d2);
            if (d < bestDist)
            {
                bestDist = d;
                best = (ec, mask);
            }
        }
        return bestDist <= 3 ? best : null;
    }

    private static bool MaskBit(int mask, int r, int c) => mask switch
    {
        0 => (r + c) % 2 == 0,
        1 => r % 2 == 0,
        2 => c % 3 == 0,
        3 => (r + c) % 3 == 0,
        4 => ((r / 2) + (c / 3)) % 2 == 0,
        5 => ((r * c) % 2) + ((r * c) % 3) == 0,
        6 => (((r * c) % 2) + ((r * c) % 3)) % 2 == 0,
        _ => (((r + c) % 2) + ((r * c) % 3)) % 2 == 0
    };

    /// <summary>Renders a crisp standalone SVG QR code for offline printable Emergency Recovery Sheets.</summary>
    public static string RenderSvg(string payload, int pixelSize = 132, EcLevel ec = EcLevel.M)
    {
        var matrix = EncodeByteMode(payload, ec);
        var n = matrix.GetLength(0);
        const int quiet = 2;
        var total = n + quiet * 2;
        var sb = new StringBuilder();
        sb.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{pixelSize}\" height=\"{pixelSize}\" viewBox=\"0 0 {total} {total}\" shape-rendering=\"crispEdges\">");
        sb.Append($"<rect width=\"{total}\" height=\"{total}\" fill=\"#ffffff\"/>");
        sb.Append("<path fill=\"#111111\" d=\"");
        for (var r = 0; r < n; r++)
        for (var c = 0; c < n; c++)
        {
            if (matrix[r, c]) sb.Append($"M{c + quiet},{r + quiet}h1v1h-1z");
        }
        sb.Append("\"/></svg>");
        return sb.ToString();
    }

    private static bool[,] Rotate90(bool[,] src)
    {
        var n = src.GetLength(0);
        var dst = new bool[n, n];
        for (var r = 0; r < n; r++)
        for (var c = 0; c < n; c++)
            dst[c, n - 1 - r] = src[r, c];
        return dst;
    }

    private sealed class BitReader(List<byte> bytes)
    {
        private int _bitPos;
        public int Remaining => bytes.Count * 8 - _bitPos;

        public int Read(int count)
        {
            var v = 0;
            for (var i = 0; i < count; i++)
            {
                var b = bytes[_bitPos >> 3];
                var bit = (b >> (7 - (_bitPos & 7))) & 1;
                v = (v << 1) | bit;
                _bitPos++;
            }
            return v;
        }
    }
}
