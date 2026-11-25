import Darwin
import Foundation

/// Pure-Swift RFC 7693 BLAKE2b + RFC 9106 Argon2id memory-hard key derivation function.
/// Zero external dependencies; byte-for-byte identical to `Nook.Core.Security.Argon2id` on Windows.
/// Uses flat contiguous memory + unchecked pointers for fast unlocks and guaranteed `memset_s` RAM zeroization.
public enum Argon2id {
    public static let defaultMemoryKiB: Int = 16_384   // 16 MiB (OWASP interactive Argon2id)
    public static let defaultTimeCost: Int = 3
    public static let defaultParallelism: Int = 1

    public static func deriveKey(
        password: Data,
        salt: Data,
        memoryKiB: Int = defaultMemoryKiB,
        timeCost: Int = defaultTimeCost,
        parallelism: Int = defaultParallelism,
        secret: Data = Data(),
        associatedData: Data = Data(),
        tagLength: Int = 32
    ) -> Data {
        let p = max(1, parallelism)
        let t = max(1, timeCost)
        let m = max(8 * p, memoryKiB)
        let outLen = max(4, tagLength)

        // 1. Compute H0 = BLAKE2b-64(...)
        var h0Input = Data()
        h0Input.reserveCapacity(40 + password.count + salt.count + secret.count + associatedData.count)
        appendLE32(&h0Input, UInt32(p))
        appendLE32(&h0Input, UInt32(outLen))
        appendLE32(&h0Input, UInt32(m))
        appendLE32(&h0Input, UInt32(t))
        appendLE32(&h0Input, 0x13) // Argon2 version 1.3
        appendLE32(&h0Input, 2)    // Argon2id type = 2
        appendLE32(&h0Input, UInt32(password.count))
        h0Input.append(password)
        appendLE32(&h0Input, UInt32(salt.count))
        h0Input.append(salt)
        appendLE32(&h0Input, UInt32(secret.count))
        h0Input.append(secret)
        appendLE32(&h0Input, UInt32(associatedData.count))
        h0Input.append(associatedData)

        var h0 = blake2b(h0Input, outLen: 64)
        defer {
            secureZero(&h0)
            secureZero(&h0Input)
        }

        // 2. Allocate m' blocks in one flat ContiguousArray (each block = 128 UInt64 words = 1024 bytes)
        let segmentLength = m / (4 * p)
        let laneLength = segmentLength * 4
        let memoryBlocks = laneLength * p
        var mem = ContiguousArray<UInt64>(repeating: 0, count: memoryBlocks * 128)

        // Pre-allocated reusable scratch buffers (zero heap allocations inside the hot fill loop)
        var zeroBlock = ContiguousArray<UInt64>(repeating: 0, count: 128)
        var inputBlock = ContiguousArray<UInt64>(repeating: 0, count: 128)
        var addressBlock = ContiguousArray<UInt64>(repeating: 0, count: 128)
        var tempBlock = ContiguousArray<UInt64>(repeating: 0, count: 128)
        var outBlock = ContiguousArray<UInt64>(repeating: 0, count: 128)
        var rScratch = ContiguousArray<UInt64>(repeating: 0, count: 128)
        var zScratch = ContiguousArray<UInt64>(repeating: 0, count: 128)
        var finalBlock = ContiguousArray<UInt64>(repeating: 0, count: 128)
        var finalBytes = Data(count: 1024)
        var seedInput = Data(count: 72)

        defer {
            secureZero(&mem)
            secureZero(&zeroBlock)
            secureZero(&inputBlock)
            secureZero(&addressBlock)
            secureZero(&tempBlock)
            secureZero(&outBlock)
            secureZero(&rScratch)
            secureZero(&zScratch)
            secureZero(&finalBlock)
            secureZero(&finalBytes)
            secureZero(&seedInput)
        }

        // Initialize first two blocks of each lane
        seedInput.replaceSubrange(0..<64, with: h0)
        for lane in 0..<p {
            writeLE32(&seedInput, offset: 68, UInt32(lane))
            for idx in 0..<2 {
                writeLE32(&seedInput, offset: 64, UInt32(idx))
                var blockBytes = hashPrime(seedInput, outLen: 1024)
                writeBlock(bytes: blockBytes, into: &mem, blockOffset: (lane * laneLength + idx) * 128)
                secureZero(&blockBytes)
            }
        }
        secureZero(&seedInput)

        // 3. Fill memory across t passes x 4 slices x p lanes using direct pointers
        mem.withUnsafeMutableBufferPointer { memBuf in
            zeroBlock.withUnsafeBufferPointer { zeroBuf in
                inputBlock.withUnsafeMutableBufferPointer { inputBuf in
                    addressBlock.withUnsafeMutableBufferPointer { addrBuf in
                        tempBlock.withUnsafeMutableBufferPointer { tempBuf in
                            outBlock.withUnsafeMutableBufferPointer { outBuf in
                                rScratch.withUnsafeMutableBufferPointer { rBuf in
                                    zScratch.withUnsafeMutableBufferPointer { zBuf in
                                        let memPtr = memBuf.baseAddress!
                                        let zeroPtr = zeroBuf.baseAddress!
                                        let inputPtr = inputBuf.baseAddress!
                                        let addrPtr = addrBuf.baseAddress!
                                        let tempPtr = tempBuf.baseAddress!
                                        let outPtr = outBuf.baseAddress!
                                        let rPtr = rBuf.baseAddress!
                                        let zPtr = zBuf.baseAddress!

                                        for pass in 0..<t {
                                            for slice in 0..<4 {
                                                let dataIndependent = (pass == 0 && slice < 2)
                                                for lane in 0..<p {
                                                    var addressCounter: UInt64 = 0
                                                    if dataIndependent {
                                                        for k in 0..<128 { inputPtr[k] = 0 }
                                                        inputPtr[0] = UInt64(pass)
                                                        inputPtr[1] = UInt64(lane)
                                                        inputPtr[2] = UInt64(slice)
                                                        inputPtr[3] = UInt64(memoryBlocks)
                                                        inputPtr[4] = UInt64(t)
                                                        inputPtr[5] = 2 // Argon2id
                                                    }

                                                    let startIndex = (pass == 0 && slice == 0) ? 2 : 0
                                                    let laneBase = lane * laneLength
                                                    for index in startIndex..<segmentLength {
                                                        let currCol = slice * segmentLength + index
                                                        let prevCol = (currCol == 0) ? (laneLength - 1) : (currCol - 1)
                                                        let currPtr = memPtr.advanced(by: (laneBase + currCol) * 128)
                                                        let prevPtr = memPtr.advanced(by: (laneBase + prevCol) * 128)

                                                        let j1: UInt32
                                                        let j2: UInt32
                                                        if dataIndependent {
                                                            let posInAddr = index & 127
                                                            if posInAddr == 0 || (pass == 0 && slice == 0 && index == 2 && addressCounter == 0) {
                                                                addressCounter &+= 1
                                                                inputPtr[6] = addressCounter
                                                                compressPtr(x: zeroPtr, y: inputPtr, out: tempPtr, r: rPtr, z: zPtr)
                                                                compressPtr(x: zeroPtr, y: tempPtr, out: addrPtr, r: rPtr, z: zPtr)
                                                            }
                                                            let word = addrPtr[posInAddr]
                                                            j1 = UInt32(truncatingIfNeeded: word)
                                                            j2 = UInt32(truncatingIfNeeded: word >> 32)
                                                        } else {
                                                            let word = prevPtr[0]
                                                            j1 = UInt32(truncatingIfNeeded: word)
                                                            j2 = UInt32(truncatingIfNeeded: word >> 32)
                                                        }

                                                        let refLane: Int
                                                        if pass == 0 && slice == 0 {
                                                            refLane = lane
                                                        } else {
                                                            refLane = Int(j2) % p
                                                        }

                                                        let sameLane = (refLane == lane)
                                                        let refAreaSize: Int
                                                        if pass == 0 {
                                                            if slice == 0 {
                                                                refAreaSize = index - 1
                                                            } else if sameLane {
                                                                refAreaSize = slice * segmentLength + index - 1
                                                            } else {
                                                                refAreaSize = slice * segmentLength - (index == 0 ? 1 : 0)
                                                            }
                                                        } else {
                                                            if sameLane {
                                                                refAreaSize = laneLength - segmentLength + index - 1
                                                            } else {
                                                                refAreaSize = laneLength - segmentLength - (index == 0 ? 1 : 0)
                                                            }
                                                        }

                                                        let x = (UInt64(j1) &* UInt64(j1)) >> 32
                                                        let y = (UInt64(refAreaSize) &* x) >> 32
                                                        let relPos = UInt64(refAreaSize) &- 1 &- y

                                                        let startPos = (pass == 0) ? 0 : (((slice + 1) & 3) * segmentLength)
                                                        let refCol = (startPos + Int(relPos)) % laneLength
                                                        let refPtr = memPtr.advanced(by: (refLane * laneLength + refCol) * 128)

                                                        compressPtr(x: prevPtr, y: refPtr, out: outPtr, r: rPtr, z: zPtr)
                                                        if pass == 0 {
                                                            for k in 0..<128 {
                                                                currPtr[k] = outPtr[k]
                                                            }
                                                        } else {
                                                            for k in 0..<128 {
                                                                currPtr[k] ^= outPtr[k]
                                                            }
                                                        }
                                                    }
                                                }
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }

        // 4. Finalize: XOR last column of every lane
        for lane in 0..<p {
            let lastBase = (lane * laneLength + (laneLength - 1)) * 128
            for k in 0..<128 {
                finalBlock[k] ^= mem[lastBase + k]
            }
        }

        finalBytes.withUnsafeMutableBytes { rawBuf in
            let ptr = rawBuf.bindMemory(to: UInt8.self)
            for k in 0..<128 {
                var le = finalBlock[k].littleEndian
                withUnsafeBytes(of: &le) { src in
                    for b in 0..<8 { ptr[k * 8 + b] = src[b] }
                }
            }
        }

        return hashPrime(finalBytes, outLen: outLen)
    }

    // MARK: - Guaranteed Non-Eliminable RAM Zeroization

    internal static func secureZero(_ data: inout Data) {
        let count = data.count
        guard count > 0 else { return }
        data.withUnsafeMutableBytes { rawBuf in
            if let base = rawBuf.baseAddress {
                _ = memset_s(base, count, 0, count)
            }
        }
    }

    internal static func secureZero<T>(_ array: inout ContiguousArray<T>) {
        let byteCount = array.count * MemoryLayout<T>.stride
        guard byteCount > 0 else { return }
        array.withUnsafeMutableBytes { rawBuf in
            if let base = rawBuf.baseAddress {
                _ = memset_s(base, byteCount, 0, byteCount)
            }
        }
    }

    internal static func secureZeroBytes(_ array: inout [UInt8]) {
        let count = array.count
        guard count > 0 else { return }
        array.withUnsafeMutableBytes { rawBuf in
            if let base = rawBuf.baseAddress {
                _ = memset_s(base, count, 0, count)
            }
        }
    }

    // MARK: - Compression Function G (Pointer Hot Path)

    @inline(__always)
    private static func compressPtr(
        x: UnsafePointer<UInt64>,
        y: UnsafePointer<UInt64>,
        out: UnsafeMutablePointer<UInt64>,
        r: UnsafeMutablePointer<UInt64>,
        z: UnsafeMutablePointer<UInt64>
    ) {
        for i in 0..<128 {
            let v = x[i] ^ y[i]
            r[i] = v
            z[i] = v
        }
        applyPermutationPtr(z)
        for i in 0..<128 {
            out[i] = z[i] ^ r[i]
        }
    }

    @inline(__always)
    private static func applyPermutationPtr(_ z: UnsafeMutablePointer<UInt64>) {
        // Row-wise P (8 rows of 16 words)
        for row in 0..<8 {
            let b = row &* 16
            blake2RoundPtr(
                z,
                b &+ 0, b &+ 1, b &+ 2, b &+ 3,
                b &+ 4, b &+ 5, b &+ 6, b &+ 7,
                b &+ 8, b &+ 9, b &+ 10, b &+ 11,
                b &+ 12, b &+ 13, b &+ 14, b &+ 15
            )
        }
        // Column-wise P (8 columns of 16 words)
        for col in 0..<8 {
            let c = col &* 2
            blake2RoundPtr(
                z,
                c &+ 0, c &+ 1, c &+ 16, c &+ 17,
                c &+ 32, c &+ 33, c &+ 48, c &+ 49,
                c &+ 64, c &+ 65, c &+ 80, c &+ 81,
                c &+ 96, c &+ 97, c &+ 112, c &+ 113
            )
        }
    }

    @inline(__always)
    private static func blake2RoundPtr(
        _ z: UnsafeMutablePointer<UInt64>,
        _ i0: Int, _ i1: Int, _ i2: Int, _ i3: Int,
        _ i4: Int, _ i5: Int, _ i6: Int, _ i7: Int,
        _ i8: Int, _ i9: Int, _ i10: Int, _ i11: Int,
        _ i12: Int, _ i13: Int, _ i14: Int, _ i15: Int
    ) {
        var v0 = z[i0], v1 = z[i1], v2 = z[i2], v3 = z[i3]
        var v4 = z[i4], v5 = z[i5], v6 = z[i6], v7 = z[i7]
        var v8 = z[i8], v9 = z[i9], v10 = z[i10], v11 = z[i11]
        var v12 = z[i12], v13 = z[i13], v14 = z[i14], v15 = z[i15]

        gb(&v0, &v4, &v8, &v12)
        gb(&v1, &v5, &v9, &v13)
        gb(&v2, &v6, &v10, &v14)
        gb(&v3, &v7, &v11, &v15)

        gb(&v0, &v5, &v10, &v15)
        gb(&v1, &v6, &v11, &v12)
        gb(&v2, &v7, &v8, &v13)
        gb(&v3, &v4, &v9, &v14)

        z[i0] = v0; z[i1] = v1; z[i2] = v2; z[i3] = v3
        z[i4] = v4; z[i5] = v5; z[i6] = v6; z[i7] = v7
        z[i8] = v8; z[i9] = v9; z[i10] = v10; z[i11] = v11
        z[i12] = v12; z[i13] = v13; z[i14] = v14; z[i15] = v15
    }

    @inline(__always)
    private static func gb(_ a: inout UInt64, _ b: inout UInt64, _ c: inout UInt64, _ d: inout UInt64) {
        a = a &+ b &+ 2 &* (a & 0xFFFF_FFFF) &* (b & 0xFFFF_FFFF)
        d = rotr64(d ^ a, 32)
        c = c &+ d &+ 2 &* (c & 0xFFFF_FFFF) &* (d & 0xFFFF_FFFF)
        b = rotr64(b ^ c, 24)
        a = a &+ b &+ 2 &* (a & 0xFFFF_FFFF) &* (b & 0xFFFF_FFFF)
        d = rotr64(d ^ a, 16)
        c = c &+ d &+ 2 &* (c & 0xFFFF_FFFF) &* (d & 0xFFFF_FFFF)
        b = rotr64(b ^ c, 63)
    }

    @inline(__always)
    private static func rotr64(_ x: UInt64, _ n: UInt64) -> UInt64 {
        (x >> n) | (x << (64 &- n))
    }

    // MARK: - Variable-Length Hash H'

    private static func hashPrime(_ input: Data, outLen: Int) -> Data {
        var prefixed = Data(capacity: 4 + input.count)
        appendLE32(&prefixed, UInt32(outLen))
        prefixed.append(input)
        defer { secureZero(&prefixed) }

        if outLen <= 64 {
            return blake2b(prefixed, outLen: outLen)
        }

        let r = ((outLen + 31) / 32) - 2
        var result = Data(capacity: outLen)
        var v = blake2b(prefixed, outLen: 64)
        defer { secureZero(&v) }
        result.append(v.prefix(32))

        for _ in 2...r {
            var next = blake2b(v, outLen: 64)
            secureZero(&v)
            v = next
            secureZero(&next)
            result.append(v.prefix(32))
        }

        let remaining = outLen - 32 * r
        var last = blake2b(v, outLen: remaining)
        result.append(last)
        secureZero(&last)
        return result
    }

    // MARK: - RFC 7693 BLAKE2b (Unkeyed)

    private static let blake2bIV: [UInt64] = [
        0x6a09e667f3bcc908, 0xbb67ae8584caa73b, 0x3c6ef372fe94f82b, 0xa54ff53a5f1d36f1,
        0x510e527fade682d1, 0x9b05688c2b3e6c1f, 0x1f83d9abfb41bd6b, 0x5be0cd19137e2179
    ]

    private static let blake2bSigma: [[Int]] = [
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
    ]

    internal static func blake2b(_ data: Data, outLen: Int) -> Data {
        var h = ContiguousArray(blake2bIV)
        h[0] ^= 0x0101_0000 ^ UInt64(outLen)

        var bytes = Array(data)
        let total = bytes.count
        var offset = 0
        var t0: UInt64 = 0
        var t1: UInt64 = 0
        var m = ContiguousArray<UInt64>(repeating: 0, count: 16)
        var block = [UInt8](repeating: 0, count: 128)
        defer {
            secureZero(&h)
            secureZero(&m)
            secureZeroBytes(&bytes)
            secureZeroBytes(&block)
        }

        if total == 0 {
            blake2bCompress(&h, m: m, t0: 0, t1: 0, isLast: true)
        } else {
            while offset < total {
                let remaining = total - offset
                let chunkLen = min(128, remaining)
                let isLast = (offset + chunkLen >= total)

                let (newT0, overflow) = t0.addingReportingOverflow(UInt64(chunkLen))
                t0 = newT0
                if overflow { t1 &+= 1 }

                for i in 0..<128 { block[i] = 0 }
                for i in 0..<chunkLen { block[i] = bytes[offset + i] }
                for i in 0..<16 {
                    m[i] = loadLE64(block, offset: i * 8)
                }

                blake2bCompress(&h, m: m, t0: t0, t1: t1, isLast: isLast)
                offset += chunkLen
            }
        }

        var out = Data(count: outLen)
        for i in 0..<outLen {
            let word = h[i / 8]
            out[i] = UInt8(truncatingIfNeeded: word >> ((i % 8) * 8))
        }
        return out
    }

    private static func blake2bCompress(_ h: inout ContiguousArray<UInt64>, m: ContiguousArray<UInt64>, t0: UInt64, t1: UInt64, isLast: Bool) {
        var v = ContiguousArray<UInt64>(repeating: 0, count: 16)
        defer { secureZero(&v) }
        for i in 0..<8 {
            v[i] = h[i]
            v[i + 8] = blake2bIV[i]
        }
        v[12] ^= t0
        v[13] ^= t1
        if isLast { v[14] = ~v[14] }

        @inline(__always)
        func g(_ a: Int, _ b: Int, _ c: Int, _ d: Int, _ x: UInt64, _ y: UInt64) {
            v[a] = v[a] &+ v[b] &+ x
            v[d] = rotr64(v[d] ^ v[a], 32)
            v[c] = v[c] &+ v[d]
            v[b] = rotr64(v[b] ^ v[c], 24)
            v[a] = v[a] &+ v[b] &+ y
            v[d] = rotr64(v[d] ^ v[a], 16)
            v[c] = v[c] &+ v[d]
            v[b] = rotr64(v[b] ^ v[c], 63)
        }

        for round in 0..<12 {
            let s = blake2bSigma[round % 10]
            g(0, 4, 8, 12, m[s[0]], m[s[1]])
            g(1, 5, 9, 13, m[s[2]], m[s[3]])
            g(2, 6, 10, 14, m[s[4]], m[s[5]])
            g(3, 7, 11, 15, m[s[6]], m[s[7]])
            g(0, 5, 10, 15, m[s[8]], m[s[9]])
            g(1, 6, 11, 12, m[s[10]], m[s[11]])
            g(2, 7, 8, 13, m[s[12]], m[s[13]])
            g(3, 4, 9, 14, m[s[14]], m[s[15]])
        }

        for i in 0..<8 {
            h[i] ^= v[i] ^ v[i + 8]
        }
    }

    // MARK: - Little-Endian Helpers

    private static func appendLE32(_ data: inout Data, _ value: UInt32) {
        var le = value.littleEndian
        withUnsafeBytes(of: &le) { data.append(contentsOf: $0) }
    }

    private static func writeLE32(_ data: inout Data, offset: Int, _ value: UInt32) {
        data[offset] = UInt8(truncatingIfNeeded: value)
        data[offset + 1] = UInt8(truncatingIfNeeded: value >> 8)
        data[offset + 2] = UInt8(truncatingIfNeeded: value >> 16)
        data[offset + 3] = UInt8(truncatingIfNeeded: value >> 24)
    }

    @inline(__always)
    private static func loadLE64(_ bytes: [UInt8], offset b: Int) -> UInt64 {
        var v = UInt64(bytes[b])
        v |= UInt64(bytes[b + 1]) << 8
        v |= UInt64(bytes[b + 2]) << 16
        v |= UInt64(bytes[b + 3]) << 24
        v |= UInt64(bytes[b + 4]) << 32
        v |= UInt64(bytes[b + 5]) << 40
        v |= UInt64(bytes[b + 6]) << 48
        v |= UInt64(bytes[b + 7]) << 56
        return v
    }

    private static func writeBlock(bytes: Data, into mem: inout ContiguousArray<UInt64>, blockOffset: Int) {
        var arr = Array(bytes)
        defer { secureZeroBytes(&arr) }
        for k in 0..<128 {
            mem[blockOffset + k] = loadLE64(arr, offset: k * 8)
        }
    }
}
