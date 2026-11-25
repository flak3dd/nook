#!/usr/bin/env swift
import AppKit
import Foundation

// Packs PNG icon frames (16, 32, 48, 64, 128, 256) into a standard Windows .ico file.
guard CommandLine.arguments.count >= 3 else {
    fputs("Usage: generate-win-ico.swift <generate-icon-script> <output.ico>\n", stderr)
    exit(1)
}

let generatorScript = CommandLine.arguments[1]
let outputICO = URL(fileURLWithPath: CommandLine.arguments[2])
try FileManager.default.createDirectory(
    at: outputICO.deletingLastPathComponent(),
    withIntermediateDirectories: true
)

let tempIconset = FileManager.default.temporaryDirectory
    .appendingPathComponent("nook-win-ico-\(UUID().uuidString).iconset", isDirectory: true)
defer { try? FileManager.default.removeItem(at: tempIconset) }

let proc = Process()
proc.executableURL = URL(fileURLWithPath: "/usr/bin/swift")
proc.arguments = [generatorScript, tempIconset.path]
try proc.run()
proc.waitUntilExit()
guard proc.terminationStatus == 0 else {
    fputs("Failed to render source PNGs\n", stderr)
    exit(1)
}

let frameSources: [(size: Int, file: String)] = [
    (16, "icon_16x16.png"),
    (32, "icon_32x32.png"),
    (64, "icon_32x32@2x.png"),
    (128, "icon_128x128.png"),
    (256, "icon_256x256.png")
]

var pngPayloads: [(size: Int, data: Data)] = []
for frame in frameSources {
    let data = try Data(contentsOf: tempIconset.appendingPathComponent(frame.file))
    pngPayloads.append((size: frame.size, data: data))
}

func appendUInt16LE(_ value: UInt16, to data: inout Data) {
    var le = value.littleEndian
    withUnsafeBytes(of: &le) { data.append(contentsOf: $0) }
}

func appendUInt32LE(_ value: UInt32, to data: inout Data) {
    var le = value.littleEndian
    withUnsafeBytes(of: &le) { data.append(contentsOf: $0) }
}

var ico = Data()
// ICONDIR header (6 bytes)
appendUInt16LE(0, to: &ico)                           // Reserved = 0
appendUInt16LE(1, to: &ico)                           // Type = 1 (ICO)
appendUInt16LE(UInt16(pngPayloads.count), to: &ico)   // Image count

var currentOffset = UInt32(6 + 16 * pngPayloads.count)

// ICONDIRENTRY array (16 bytes each)
for item in pngPayloads {
    let dimByte: UInt8 = item.size >= 256 ? 0 : UInt8(item.size)
    ico.append(dimByte)                               // Width (0 means 256)
    ico.append(dimByte)                               // Height (0 means 256)
    ico.append(0)                                     // Palette colors = 0
    ico.append(0)                                     // Reserved = 0
    appendUInt16LE(1, to: &ico)                       // Color planes = 1
    appendUInt16LE(32, to: &ico)                      // Bits per pixel = 32
    appendUInt32LE(UInt32(item.data.count), to: &ico) // Byte size of PNG data
    appendUInt32LE(currentOffset, to: &ico)           // Offset from start of file
    currentOffset += UInt32(item.data.count)
}

for item in pngPayloads {
    ico.append(item.data)
}

try ico.write(to: outputICO, options: [.atomic])
print("Generated Windows icon: \(outputICO.path) (\(ico.count) bytes, \(pngPayloads.count) frames)")
