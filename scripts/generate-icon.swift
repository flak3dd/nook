#!/usr/bin/env swift
import AppKit

guard CommandLine.arguments.count >= 2 else {
    fputs("Usage: generate-icon.swift <output.iconset> [branding-output-dir]\n", stderr)
    exit(1)
}

let iconsetURL = URL(fileURLWithPath: CommandLine.arguments[1], isDirectory: true)
try FileManager.default.createDirectory(at: iconsetURL, withIntermediateDirectories: true)

let brandingDirURL: URL? = CommandLine.arguments.count >= 3
    ? URL(fileURLWithPath: CommandLine.arguments[2], isDirectory: true)
    : nil
if let brandingDirURL {
    try FileManager.default.createDirectory(at: brandingDirURL, withIntermediateDirectories: true)
}

let specs: [(String, Int)] = [
    ("icon_16x16.png", 16),
    ("icon_16x16@2x.png", 32),
    ("icon_32x32.png", 32),
    ("icon_32x32@2x.png", 64),
    ("icon_128x128.png", 128),
    ("icon_128x128@2x.png", 256),
    ("icon_256x256.png", 256),
    ("icon_256x256@2x.png", 512),
    ("icon_512x512.png", 512),
    ("icon_512x512@2x.png", 1024)
]

struct ThemeSwatch {
    let name: String
    let bgTop: NSColor
    let bgBottom: NSColor
    let border: NSColor
    let flap: NSColor
    let pocketTop: NSColor
    let pocketBottom: NSColor
}

let defaultIconPalette = ThemeSwatch(
    name: "Sakura Aurora",
    bgTop: NSColor(srgbRed: 1.00, green: 0.88, blue: 0.93, alpha: 1.0),
    bgBottom: NSColor(srgbRed: 0.86, green: 0.84, blue: 0.99, alpha: 1.0),
    border: NSColor(srgbRed: 0.91, green: 0.72, blue: 0.84, alpha: 0.95),
    flap: NSColor(srgbRed: 0.98, green: 0.82, blue: 0.89, alpha: 1.0),
    pocketTop: NSColor(srgbRed: 0.91, green: 0.38, blue: 0.60, alpha: 1.0),
    pocketBottom: NSColor(srgbRed: 0.67, green: 0.22, blue: 0.50, alpha: 1.0)
)

let themeSwatches: [ThemeSwatch] = [
    ThemeSwatch(
        name: "Sakura Blush",
        bgTop: NSColor(srgbRed: 1.00, green: 0.90, blue: 0.94, alpha: 1.0),
        bgBottom: NSColor(srgbRed: 0.98, green: 0.82, blue: 0.88, alpha: 1.0),
        border: NSColor(srgbRed: 0.95, green: 0.77, blue: 0.84, alpha: 1.0),
        flap: NSColor(srgbRed: 0.98, green: 0.82, blue: 0.88, alpha: 1.0),
        pocketTop: NSColor(srgbRed: 0.84, green: 0.29, blue: 0.52, alpha: 1.0),
        pocketBottom: NSColor(srgbRed: 0.70, green: 0.20, blue: 0.42, alpha: 1.0)
    ),
    ThemeSwatch(
        name: "Matcha Mist",
        bgTop: NSColor(srgbRed: 0.91, green: 0.98, blue: 0.94, alpha: 1.0),
        bgBottom: NSColor(srgbRed: 0.79, green: 0.94, blue: 0.85, alpha: 1.0),
        border: NSColor(srgbRed: 0.73, green: 0.89, blue: 0.79, alpha: 1.0),
        flap: NSColor(srgbRed: 0.78, green: 0.93, blue: 0.84, alpha: 1.0),
        pocketTop: NSColor(srgbRed: 0.22, green: 0.62, blue: 0.41, alpha: 1.0),
        pocketBottom: NSColor(srgbRed: 0.15, green: 0.47, blue: 0.31, alpha: 1.0)
    ),
    ThemeSwatch(
        name: "Lavender Cloud",
        bgTop: NSColor(srgbRed: 0.94, green: 0.92, blue: 1.00, alpha: 1.0),
        bgBottom: NSColor(srgbRed: 0.85, green: 0.81, blue: 0.99, alpha: 1.0),
        border: NSColor(srgbRed: 0.81, green: 0.76, blue: 0.97, alpha: 1.0),
        flap: NSColor(srgbRed: 0.86, green: 0.82, blue: 0.99, alpha: 1.0),
        pocketTop: NSColor(srgbRed: 0.49, green: 0.35, blue: 0.84, alpha: 1.0),
        pocketBottom: NSColor(srgbRed: 0.36, green: 0.24, blue: 0.69, alpha: 1.0)
    ),
    ThemeSwatch(
        name: "Buttercream",
        bgTop: NSColor(srgbRed: 1.00, green: 0.97, blue: 0.88, alpha: 1.0),
        bgBottom: NSColor(srgbRed: 0.99, green: 0.90, blue: 0.73, alpha: 1.0),
        border: NSColor(srgbRed: 0.94, green: 0.83, blue: 0.62, alpha: 1.0),
        flap: NSColor(srgbRed: 0.99, green: 0.90, blue: 0.72, alpha: 1.0),
        pocketTop: NSColor(srgbRed: 0.82, green: 0.49, blue: 0.16, alpha: 1.0),
        pocketBottom: NSColor(srgbRed: 0.68, green: 0.37, blue: 0.10, alpha: 1.0)
    ),
    ThemeSwatch(
        name: "Sky Sorbet",
        bgTop: NSColor(srgbRed: 0.90, green: 0.96, blue: 1.00, alpha: 1.0),
        bgBottom: NSColor(srgbRed: 0.78, green: 0.90, blue: 0.99, alpha: 1.0),
        border: NSColor(srgbRed: 0.71, green: 0.85, blue: 0.96, alpha: 1.0),
        flap: NSColor(srgbRed: 0.79, green: 0.90, blue: 0.99, alpha: 1.0),
        pocketTop: NSColor(srgbRed: 0.19, green: 0.52, blue: 0.80, alpha: 1.0),
        pocketBottom: NSColor(srgbRed: 0.13, green: 0.39, blue: 0.66, alpha: 1.0)
    )
]

func makeFoldedNotePath(rect: NSRect, radius r: CGFloat, fold f: CGFloat) -> NSBezierPath {
    let path = NSBezierPath()
    path.move(to: NSPoint(x: rect.minX + r, y: rect.maxY))
    path.line(to: NSPoint(x: rect.maxX - f, y: rect.maxY))
    path.line(to: NSPoint(x: rect.maxX, y: rect.maxY - f))
    path.line(to: NSPoint(x: rect.maxX, y: rect.minY + r))
    path.appendArc(
        withCenter: NSPoint(x: rect.maxX - r, y: rect.minY + r),
        radius: r,
        startAngle: 0,
        endAngle: -90,
        clockwise: true
    )
    path.line(to: NSPoint(x: rect.minX + r, y: rect.minY))
    path.appendArc(
        withCenter: NSPoint(x: rect.minX + r, y: rect.minY + r),
        radius: r,
        startAngle: -90,
        endAngle: -180,
        clockwise: true
    )
    path.line(to: NSPoint(x: rect.minX, y: rect.maxY - r))
    path.appendArc(
        withCenter: NSPoint(x: rect.minX + r, y: rect.maxY - r),
        radius: r,
        startAngle: 180,
        endAngle: 90,
        clockwise: true
    )
    path.close()
    return path
}

/// Draws the Nook icon inside `bounds` (AppKit bottom-left coordinate system).
func drawNookAppIcon(in bounds: NSRect, swatch: ThemeSwatch = defaultIconPalette, includeOuterMargin: Bool = true) {
    let s = min(bounds.width, bounds.height)
    let ox = bounds.minX
    let oy = bounds.minY
    let isTiny = s <= 32

    let inset = includeOuterMargin ? (isTiny ? s * 0.0625 : s * 0.09765625) : 0
    let bodyRect = NSRect(
        x: ox + inset,
        y: oy + inset,
        width: s - inset * 2,
        height: s - inset * 2
    )
    let bodyRadius = bodyRect.width * 0.225
    let squircle = NSBezierPath(roundedRect: bodyRect, xRadius: bodyRadius, yRadius: bodyRadius)

    // 1. Outer ambient shadow (for >= 32px)
    if s >= 32 && includeOuterMargin {
        NSGraphicsContext.saveGraphicsState()
        let shadow = NSShadow()
        shadow.shadowOffset = NSSize(width: 0, height: -s * 0.018)
        shadow.shadowBlurRadius = s * 0.036
        shadow.shadowColor = NSColor(srgbRed: 0.24, green: 0.14, blue: 0.28, alpha: 0.20)
        shadow.set()
        NSColor.white.setFill()
        squircle.fill()
        NSGraphicsContext.restoreGraphicsState()
    }

    // 2. Multi-stop pastel aurora squircle fill
    NSGraphicsContext.saveGraphicsState()
    squircle.addClip()

    let baseGradient = NSGradient(colors: [
        swatch.bgTop,
        NSColor(srgbRed: 0.95, green: 0.90, blue: 1.00, alpha: 1.0),
        swatch.bgBottom
    ])!
    baseGradient.draw(in: bodyRect, angle: -52)

    // Soft warm glow top-left + sky glow bottom-right
    if !isTiny {
        let warmGlow = NSGradient(
            starting: NSColor(srgbRed: 1.0, green: 0.98, blue: 0.86, alpha: 0.55),
            ending: NSColor(srgbRed: 1.0, green: 0.98, blue: 0.86, alpha: 0.0)
        )!
        warmGlow.draw(
            fromCenter: NSPoint(x: bodyRect.minX + bodyRect.width * 0.24, y: bodyRect.minY + bodyRect.height * 0.80),
            radius: 0,
            toCenter: NSPoint(x: bodyRect.minX + bodyRect.width * 0.24, y: bodyRect.minY + bodyRect.height * 0.80),
            radius: bodyRect.width * 0.55,
            options: []
        )

        let mintGlow = NSGradient(
            starting: NSColor(srgbRed: 0.80, green: 0.95, blue: 0.98, alpha: 0.45),
            ending: NSColor(srgbRed: 0.80, green: 0.95, blue: 0.98, alpha: 0.0)
        )!
        mintGlow.draw(
            fromCenter: NSPoint(x: bodyRect.minX + bodyRect.width * 0.78, y: bodyRect.minY + bodyRect.height * 0.18),
            radius: 0,
            toCenter: NSPoint(x: bodyRect.minX + bodyRect.width * 0.78, y: bodyRect.minY + bodyRect.height * 0.18),
            radius: bodyRect.width * 0.52,
            options: []
        )
    }

    // 3. Tilted pastel Matcha folder card peeking behind top-left (for >= 48px)
    if s >= 48 {
        NSGraphicsContext.saveGraphicsState()
        let cx = bodyRect.midX
        let cy = bodyRect.midY
        let xform = NSAffineTransform()
        xform.translateX(by: cx, yBy: cy)
        xform.rotate(byDegrees: 7.5)
        xform.translateX(by: -cx, yBy: -cy)
        xform.concat()

        let backRect = NSRect(
            x: bodyRect.minX + bodyRect.width * 0.20,
            y: bodyRect.minY + bodyRect.height * 0.24,
            width: bodyRect.width * 0.54,
            height: bodyRect.height * 0.58
        )
        let backPath = NSBezierPath(roundedRect: backRect, xRadius: bodyRect.width * 0.075, yRadius: bodyRect.width * 0.075)
        NSColor(srgbRed: 0.83, green: 0.96, blue: 0.89, alpha: 0.95).setFill()
        backPath.fill()
        NSColor(srgbRed: 0.65, green: 0.88, blue: 0.76, alpha: 0.85).setStroke()
        backPath.lineWidth = max(1, s * 0.008)
        backPath.stroke()
        NSGraphicsContext.restoreGraphicsState()
    }

    // 4. Main Porcelain Note Sheet with folded top-right corner
    let noteW = bodyRect.width * (isTiny ? 0.62 : 0.56)
    let noteH = bodyRect.height * (isTiny ? 0.70 : 0.66)
    let noteRect = NSRect(
        x: bodyRect.midX - noteW / 2,
        y: bodyRect.minY + bodyRect.height * (isTiny ? 0.16 : 0.175),
        width: noteW,
        height: noteH
    )
    let noteR = bodyRect.width * 0.075
    let foldSize = bodyRect.width * 0.135
    let notePath = makeFoldedNotePath(rect: noteRect, radius: noteR, fold: foldSize)

    if !isTiny {
        NSGraphicsContext.saveGraphicsState()
        let cardShadow = NSShadow()
        cardShadow.shadowOffset = NSSize(width: 0, height: -s * 0.012)
        cardShadow.shadowBlurRadius = s * 0.028
        cardShadow.shadowColor = NSColor(srgbRed: 0.25, green: 0.14, blue: 0.30, alpha: 0.16)
        cardShadow.set()
        NSColor.white.setFill()
        notePath.fill()
        NSGraphicsContext.restoreGraphicsState()
    }

    let paperGradient = NSGradient(
        starting: NSColor(srgbRed: 1.00, green: 1.00, blue: 1.00, alpha: 0.99),
        ending: NSColor(srgbRed: 1.00, green: 0.97, blue: 0.99, alpha: 0.98)
    )!
    paperGradient.draw(in: notePath, angle: -90)

    NSColor(srgbRed: 0.92, green: 0.82, blue: 0.88, alpha: 0.7).setStroke()
    notePath.lineWidth = max(0.8, s * 0.006)
    notePath.stroke()

    // Dog-ear folded corner triangle
    let flap = NSBezierPath()
    let flapInnerR = noteR * 0.42
    flap.move(to: NSPoint(x: noteRect.maxX - foldSize, y: noteRect.maxY))
    flap.line(to: NSPoint(x: noteRect.maxX, y: noteRect.maxY - foldSize))
    flap.line(to: NSPoint(x: noteRect.maxX - foldSize + flapInnerR, y: noteRect.maxY - foldSize))
    flap.appendArc(
        withCenter: NSPoint(x: noteRect.maxX - foldSize + flapInnerR, y: noteRect.maxY - foldSize + flapInnerR),
        radius: flapInnerR,
        startAngle: -90,
        endAngle: 180,
        clockwise: true
    )
    flap.close()
    swatch.flap.setFill()
    flap.fill()

    // Note header pill + 3 pastel secret dots above pocket (hidden at 16px for clarity)
    if s >= 32 {
        let padX = noteRect.width * 0.15
        let headerH = max(2.0, bodyRect.height * 0.042)
        let headerY = noteRect.maxY - noteRect.height * 0.22
        let headerPill = NSBezierPath(
            roundedRect: NSRect(x: noteRect.minX + padX, y: headerY, width: noteRect.width * 0.44, height: headerH),
            xRadius: headerH / 2,
            yRadius: headerH / 2
        )
        swatch.pocketTop.withAlphaComponent(0.65).setFill()
        headerPill.fill()

        if s >= 64 {
            let dotSize = bodyRect.width * 0.036
            let dotY = headerY - bodyRect.height * 0.072
            let dotColors: [NSColor] = [
                NSColor(srgbRed: 0.30, green: 0.73, blue: 0.53, alpha: 0.90),
                NSColor(srgbRed: 0.60, green: 0.48, blue: 0.90, alpha: 0.90),
                NSColor(srgbRed: 0.95, green: 0.71, blue: 0.28, alpha: 0.95)
            ]
            for (idx, color) in dotColors.enumerated() {
                color.setFill()
                let dx = noteRect.minX + padX + CGFloat(idx) * (dotSize * 1.65)
                NSBezierPath(ovalIn: NSRect(x: dx, y: dotY, width: dotSize, height: dotSize)).fill()
            }
        }
    }

    // 5. Sculpted lower "Nook" pocket sleeve hugging the note card
    let pocketW = bodyRect.width * (isTiny ? 0.68 : 0.62)
    let pocketMinX = bodyRect.midX - pocketW / 2
    let pocketMaxX = bodyRect.midX + pocketW / 2
    let pocketMinY = noteRect.minY - bodyRect.height * 0.02
    let pocketTopY = noteRect.minY + noteRect.height * 0.52
    let pocketDipY = pocketTopY - bodyRect.height * 0.055
    let pocketR = bodyRect.width * 0.095

    let pocketPath = NSBezierPath()
    pocketPath.move(to: NSPoint(x: pocketMinX, y: pocketTopY))
    pocketPath.curve(
        to: NSPoint(x: pocketMaxX, y: pocketTopY),
        controlPoint1: NSPoint(x: bodyRect.midX - pocketW * 0.18, y: pocketDipY),
        controlPoint2: NSPoint(x: bodyRect.midX + pocketW * 0.18, y: pocketDipY)
    )
    pocketPath.line(to: NSPoint(x: pocketMaxX, y: pocketMinY + pocketR))
    pocketPath.appendArc(
        withCenter: NSPoint(x: pocketMaxX - pocketR, y: pocketMinY + pocketR),
        radius: pocketR,
        startAngle: 0,
        endAngle: -90,
        clockwise: true
    )
    pocketPath.line(to: NSPoint(x: pocketMinX + pocketR, y: pocketMinY))
    pocketPath.appendArc(
        withCenter: NSPoint(x: pocketMinX + pocketR, y: pocketMinY + pocketR),
        radius: pocketR,
        startAngle: -90,
        endAngle: -180,
        clockwise: true
    )
    pocketPath.close()

    if !isTiny {
        NSGraphicsContext.saveGraphicsState()
        let pocketShadow = NSShadow()
        pocketShadow.shadowOffset = NSSize(width: 0, height: -s * 0.012)
        pocketShadow.shadowBlurRadius = s * 0.024
        pocketShadow.shadowColor = swatch.pocketBottom.withAlphaComponent(0.32)
        pocketShadow.set()
        swatch.pocketBottom.setFill()
        pocketPath.fill()
        NSGraphicsContext.restoreGraphicsState()
    }

    let pocketGradient = NSGradient(starting: swatch.pocketTop, ending: swatch.pocketBottom)!
    pocketGradient.draw(in: pocketPath, angle: -90)

    // Subtle specular lip along top curve of pocket
    if !isTiny {
        let lip = NSBezierPath()
        lip.move(to: NSPoint(x: pocketMinX + pocketW * 0.04, y: pocketTopY - s * 0.004))
        lip.curve(
            to: NSPoint(x: pocketMaxX - pocketW * 0.04, y: pocketTopY - s * 0.004),
            controlPoint1: NSPoint(x: bodyRect.midX - pocketW * 0.18, y: pocketDipY - s * 0.004),
            controlPoint2: NSPoint(x: bodyRect.midX + pocketW * 0.18, y: pocketDipY - s * 0.004)
        )
        NSColor.white.withAlphaComponent(0.45).setStroke()
        lip.lineWidth = max(1, s * 0.009)
        lip.lineCapStyle = .round
        lip.stroke()
    }

    // 6. Centerpiece Keyhole Clasp Medallion
    let claspCenter = NSPoint(x: bodyRect.midX, y: pocketMinY + (pocketTopY - pocketMinY) * 0.47)
    let medallionR = bodyRect.width * (isTiny ? 0.132 : 0.112)
    let medallionRect = NSRect(
        x: claspCenter.x - medallionR,
        y: claspCenter.y - medallionR,
        width: medallionR * 2,
        height: medallionR * 2
    )
    let medallion = NSBezierPath(ovalIn: medallionRect)
    NSColor(srgbRed: 1.0, green: 0.99, blue: 1.0, alpha: 1.0).setFill()
    medallion.fill()

    // Unified single-contour keyhole inside medallion (zero overlap seam)
    let keyDark = NSColor(srgbRed: 0.21, green: 0.14, blue: 0.28, alpha: 1.0)
    keyDark.setFill()
    let headR = medallionR * 0.34
    let headCenter = NSPoint(x: claspCenter.x, y: claspCenter.y + medallionR * 0.17)
    let keyhole = NSBezierPath()
    keyhole.appendArc(
        withCenter: headCenter,
        radius: headR,
        startAngle: -52,
        endAngle: 232,
        clockwise: false
    )
    keyhole.line(to: NSPoint(x: claspCenter.x - headR * 0.84, y: claspCenter.y - medallionR * 0.52))
    keyhole.line(to: NSPoint(x: claspCenter.x + headR * 0.84, y: claspCenter.y - medallionR * 0.52))
    keyhole.close()
    keyhole.fill()

    NSGraphicsContext.restoreGraphicsState()

    // 7. Outer squircle border & inner specular rim
    swatch.border.setStroke()
    squircle.lineWidth = max(1.0, s * 0.011)
    squircle.stroke()

    if !isTiny {
        let innerRect = bodyRect.insetBy(dx: s * 0.008, dy: s * 0.008)
        let innerPath = NSBezierPath(roundedRect: innerRect, xRadius: bodyRadius * 0.96, yRadius: bodyRadius * 0.96)
        NSColor.white.withAlphaComponent(0.55).setStroke()
        innerPath.lineWidth = max(0.8, s * 0.006)
        innerPath.stroke()
    }
}

func drawMenuBarGlyph(in bounds: NSRect, color: NSColor, isLocked: Bool) {
    let scale = min(bounds.width, bounds.height) / 18.0
    NSGraphicsContext.saveGraphicsState()
    let xform = NSAffineTransform()
    xform.translateX(by: bounds.minX, yBy: bounds.minY)
    xform.scale(by: scale)
    xform.concat()

    color.setStroke()
    color.setFill()

    let xMin: CGFloat = 3.2
    let xMax: CGFloat = 14.8
    let yMin: CGFloat = 2.0
    let yMax: CGFloat = 16.0
    let r: CGFloat = 2.4
    let fold: CGFloat = 3.6

    let outline = NSBezierPath()
    outline.lineWidth = 1.5
    outline.lineJoinStyle = .round
    outline.lineCapStyle = .round
    outline.move(to: NSPoint(x: xMin + r, y: yMax))
    outline.line(to: NSPoint(x: xMax - fold, y: yMax))
    outline.line(to: NSPoint(x: xMax, y: yMax - fold))
    outline.line(to: NSPoint(x: xMax, y: yMin + r))
    outline.appendArc(withCenter: NSPoint(x: xMax - r, y: yMin + r), radius: r, startAngle: 0, endAngle: -90, clockwise: true)
    outline.line(to: NSPoint(x: xMin + r, y: yMin))
    outline.appendArc(withCenter: NSPoint(x: xMin + r, y: yMin + r), radius: r, startAngle: -90, endAngle: -180, clockwise: true)
    outline.line(to: NSPoint(x: xMin, y: yMax - r))
    outline.appendArc(withCenter: NSPoint(x: xMin + r, y: yMax - r), radius: r, startAngle: 180, endAngle: 90, clockwise: true)
    outline.close()
    outline.stroke()

    let crease = NSBezierPath()
    crease.lineWidth = 1.35
    crease.lineJoinStyle = .round
    crease.move(to: NSPoint(x: xMax - fold, y: yMax))
    crease.line(to: NSPoint(x: xMax - fold, y: yMax - fold))
    crease.line(to: NSPoint(x: xMax, y: yMax - fold))
    crease.stroke()

    let pocket = NSBezierPath()
    pocket.windingRule = .evenOdd
    let pocketTop: CGFloat = 9.2
    pocket.move(to: NSPoint(x: xMin, y: pocketTop))
    pocket.curve(
        to: NSPoint(x: xMax, y: pocketTop),
        controlPoint1: NSPoint(x: 6.5, y: pocketTop - 1.1),
        controlPoint2: NSPoint(x: 11.5, y: pocketTop - 1.1)
    )
    pocket.line(to: NSPoint(x: xMax, y: yMin + r))
    pocket.appendArc(withCenter: NSPoint(x: xMax - r, y: yMin + r), radius: r, startAngle: 0, endAngle: -90, clockwise: true)
    pocket.line(to: NSPoint(x: xMin + r, y: yMin))
    pocket.appendArc(withCenter: NSPoint(x: xMin + r, y: yMin + r), radius: r, startAngle: -90, endAngle: -180, clockwise: true)
    pocket.close()

    let cx: CGFloat = 9.0
    let keyR: CGFloat = 1.45
    let keyY: CGFloat = 6.15
    let cutout = NSBezierPath()
    cutout.appendArc(
        withCenter: NSPoint(x: cx, y: keyY),
        radius: keyR,
        startAngle: -52,
        endAngle: 232,
        clockwise: false
    )
    cutout.line(to: NSPoint(x: cx - 1.15, y: 3.35))
    cutout.line(to: NSPoint(x: cx + 1.15, y: 3.35))
    cutout.close()
    pocket.append(cutout)
    pocket.fill()

    if isLocked {
        let shackle = NSBezierPath()
        shackle.lineWidth = 1.45
        shackle.lineCapStyle = .round
        shackle.appendArc(withCenter: NSPoint(x: 8.2, y: 11.2), radius: 1.7, startAngle: 0, endAngle: 180, clockwise: false)
        shackle.stroke()
    } else {
        let noteLine = NSBezierPath()
        noteLine.lineWidth = 1.4
        noteLine.lineCapStyle = .round
        noteLine.move(to: NSPoint(x: 5.7, y: 12.1))
        noteLine.line(to: NSPoint(x: 9.6, y: 12.1))
        noteLine.stroke()
    }

    NSGraphicsContext.restoreGraphicsState()
}

func makeBitmap(width: Int, height: Int, draw: () -> Void) -> Data {
    let rep = NSBitmapImageRep(
        bitmapDataPlanes: nil,
        pixelsWide: width,
        pixelsHigh: height,
        bitsPerSample: 8,
        samplesPerPixel: 4,
        hasAlpha: true,
        isPlanar: false,
        colorSpaceName: .deviceRGB,
        bytesPerRow: 0,
        bitsPerPixel: 0
    )!
    NSGraphicsContext.saveGraphicsState()
    NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: rep)
    draw()
    NSGraphicsContext.restoreGraphicsState()
    return rep.representation(using: .png, properties: [:])!
}

func renderIcon(pixels: Int) -> Data {
    makeBitmap(width: pixels, height: pixels) {
        drawNookAppIcon(in: NSRect(x: 0, y: 0, width: pixels, height: pixels))
    }
}

for (filename, pixels) in specs {
    let data = renderIcon(pixels: pixels)
    try data.write(to: iconsetURL.appendingPathComponent(filename))
}

// Optional Brand & Icon Asset Kit + Presentation Sheet
if let brandingDirURL {
    for px in [1024, 512, 256, 128] {
        let png = renderIcon(pixels: px)
        try png.write(to: brandingDirURL.appendingPathComponent("nook-icon-\(px).png"))
    }

    let menuUnlocked = makeBitmap(width: 36, height: 36) {
        drawMenuBarGlyph(in: NSRect(x: 0, y: 0, width: 36, height: 36), color: .black, isLocked: false)
    }
    try menuUnlocked.write(to: brandingDirURL.appendingPathComponent("menubar-unlocked@2x.png"))

    let menuLocked = makeBitmap(width: 36, height: 36) {
        drawMenuBarGlyph(in: NSRect(x: 0, y: 0, width: 36, height: 36), color: .black, isLocked: true)
    }
    try menuLocked.write(to: brandingDirURL.appendingPathComponent("menubar-locked@2x.png"))

    // Render 1520x980 Brand & Icon System Presentation Sheet
    let sheetW = 1520
    let sheetH = 980
    let sheetData = makeBitmap(width: sheetW, height: sheetH) {
        let bgRect = NSRect(x: 0, y: 0, width: sheetW, height: sheetH)
        let bgGrad = NSGradient(
            starting: NSColor(srgbRed: 0.995, green: 0.965, blue: 0.980, alpha: 1.0),
            ending: NSColor(srgbRed: 0.955, green: 0.945, blue: 0.995, alpha: 1.0)
        )!
        bgGrad.draw(in: bgRect, angle: -35)

        let titleFont = NSFont.systemFont(ofSize: 34, weight: .bold)
        let subtitleFont = NSFont.systemFont(ofSize: 16, weight: .medium)
        let sectionFont = NSFont.systemFont(ofSize: 13, weight: .bold)
        let captionFont = NSFont.monospacedSystemFont(ofSize: 12, weight: .medium)
        let inkPrimary = NSColor(srgbRed: 0.15, green: 0.12, blue: 0.22, alpha: 1.0)
        let inkSecondary = NSColor(srgbRed: 0.42, green: 0.38, blue: 0.50, alpha: 1.0)

        // Header
        drawNookAppIcon(in: NSRect(x: 64, y: sheetH - 118, width: 58, height: 58), includeOuterMargin: false)
        ("Nook — Brand Identity & macOS Icon Suite" as NSString).draw(
            at: NSPoint(x: 138, y: sheetH - 96),
            withAttributes: [.font: titleFont, .foregroundColor: inkPrimary]
        )
        ("Folded pastel note + velvet secret pocket + keyhole clasp · Scaled optically from 1024px to 16px menu bar" as NSString).draw(
            at: NSPoint(x: 140, y: sheetH - 122),
            withAttributes: [.font: subtitleFont, .foregroundColor: inkSecondary]
        )

        // Left Card: Hero 1024px App Icon
        let heroCard = NSRect(x: 64, y: 340, width: 520, height: 500)
        let heroCardPath = NSBezierPath(roundedRect: heroCard, xRadius: 28, yRadius: 28)
        NSColor.white.withAlphaComponent(0.78).setFill()
        heroCardPath.fill()
        NSColor(srgbRed: 0.91, green: 0.78, blue: 0.86, alpha: 0.8).setStroke()
        heroCardPath.lineWidth = 1.5
        heroCardPath.stroke()

        ("PRIMARY MACOS APP ICON (1024×1024 SQUIRCLE)" as NSString).draw(
            at: NSPoint(x: heroCard.minX + 28, y: heroCard.maxY - 42),
            withAttributes: [.font: sectionFont, .foregroundColor: inkSecondary]
        )
        drawNookAppIcon(in: NSRect(x: heroCard.midX - 195, y: heroCard.minY + 46, width: 390, height: 390))

        // Top-Right Card: Optical Size Ramp
        let rampCard = NSRect(x: 616, y: 598, width: 840, height: 242)
        let rampPath = NSBezierPath(roundedRect: rampCard, xRadius: 28, yRadius: 28)
        NSColor.white.withAlphaComponent(0.78).setFill()
        rampPath.fill()
        NSColor(srgbRed: 0.84, green: 0.80, blue: 0.95, alpha: 0.8).setStroke()
        rampPath.lineWidth = 1.5
        rampPath.stroke()

        ("OPTICAL SCALING RAMP (.ICNS)" as NSString).draw(
            at: NSPoint(x: rampCard.minX + 28, y: rampCard.maxY - 42),
            withAttributes: [.font: sectionFont, .foregroundColor: inkSecondary]
        )

        let rampSizes: [(Int, CGFloat)] = [(256, 136), (128, 96), (64, 64), (32, 36), (16, 20)]
        var cursorX = rampCard.minX + 36
        for (labelPx, drawSz) in rampSizes {
            let iconY = rampCard.minY + 58
            drawNookAppIcon(in: NSRect(x: cursorX, y: iconY, width: drawSz, height: drawSz), includeOuterMargin: false)
            ("\(labelPx)px" as NSString).draw(
                at: NSPoint(x: cursorX, y: rampCard.minY + 26),
                withAttributes: [.font: captionFont, .foregroundColor: inkSecondary]
            )
            cursorX += drawSz + 58
        }

        // Middle-Right Card: Menu Bar Template Icons (Light & Dark Mode)
        let menuCard = NSRect(x: 616, y: 340, width: 840, height: 232)
        let menuPath = NSBezierPath(roundedRect: menuCard, xRadius: 28, yRadius: 28)
        NSColor.white.withAlphaComponent(0.78).setFill()
        menuPath.fill()
        NSColor(srgbRed: 0.84, green: 0.80, blue: 0.95, alpha: 0.8).setStroke()
        menuPath.lineWidth = 1.5
        menuPath.stroke()

        ("MACOS MENU BAR TEMPLATE ICONS (18×18 PT · LIGHT & DARK MODE)" as NSString).draw(
            at: NSPoint(x: menuCard.minX + 28, y: menuCard.maxY - 42),
            withAttributes: [.font: sectionFont, .foregroundColor: inkSecondary]
        )

        // Light menu bar mockup
        let lightBar = NSRect(x: menuCard.minX + 28, y: menuCard.minY + 42, width: 376, height: 120)
        let lightPath = NSBezierPath(roundedRect: lightBar, xRadius: 18, yRadius: 18)
        NSColor(srgbRed: 0.95, green: 0.94, blue: 0.97, alpha: 1.0).setFill()
        lightPath.fill()
        drawMenuBarGlyph(in: NSRect(x: lightBar.minX + 36, y: lightBar.minY + 42, width: 44, height: 44), color: inkPrimary, isLocked: false)
        ("Unlocked" as NSString).draw(at: NSPoint(x: lightBar.minX + 90, y: lightBar.minY + 56), withAttributes: [.font: subtitleFont, .foregroundColor: inkPrimary])
        drawMenuBarGlyph(in: NSRect(x: lightBar.minX + 210, y: lightBar.minY + 42, width: 44, height: 44), color: inkPrimary, isLocked: true)
        ("Locked" as NSString).draw(at: NSPoint(x: lightBar.minX + 264, y: lightBar.minY + 56), withAttributes: [.font: subtitleFont, .foregroundColor: inkPrimary])

        // Dark menu bar mockup
        let darkBar = NSRect(x: menuCard.minX + 432, y: menuCard.minY + 42, width: 380, height: 120)
        let darkPath = NSBezierPath(roundedRect: darkBar, xRadius: 18, yRadius: 18)
        NSColor(srgbRed: 0.13, green: 0.12, blue: 0.18, alpha: 1.0).setFill()
        darkPath.fill()
        drawMenuBarGlyph(in: NSRect(x: darkBar.minX + 36, y: darkBar.minY + 42, width: 44, height: 44), color: .white, isLocked: false)
        ("Unlocked" as NSString).draw(at: NSPoint(x: darkBar.minX + 90, y: darkBar.minY + 56), withAttributes: [.font: subtitleFont, .foregroundColor: NSColor.white])
        drawMenuBarGlyph(in: NSRect(x: darkBar.minX + 210, y: darkBar.minY + 42, width: 44, height: 44), color: .white, isLocked: true)
        ("Locked" as NSString).draw(at: NSPoint(x: darkBar.minX + 264, y: darkBar.minY + 56), withAttributes: [.font: subtitleFont, .foregroundColor: NSColor.white])

        // Bottom Card: 5 Adaptive In-App Pastel Theme Variants
        let themeCard = NSRect(x: 64, y: 56, width: 1392, height: 254)
        let themePath = NSBezierPath(roundedRect: themeCard, xRadius: 28, yRadius: 28)
        NSColor.white.withAlphaComponent(0.78).setFill()
        themePath.fill()
        NSColor(srgbRed: 0.91, green: 0.78, blue: 0.86, alpha: 0.8).setStroke()
        themePath.lineWidth = 1.5
        themePath.stroke()

        ("ADAPTIVE IN-APP BRAND MARKS ACROSS ALL 5 PASTEL THEMES" as NSString).draw(
            at: NSPoint(x: themeCard.minX + 28, y: themeCard.maxY - 42),
            withAttributes: [.font: sectionFont, .foregroundColor: inkSecondary]
        )

        for (idx, sw) in themeSwatches.enumerated() {
            let slotX = themeCard.minX + 54 + CGFloat(idx) * 268
            drawNookAppIcon(in: NSRect(x: slotX, y: themeCard.minY + 58, width: 124, height: 124), swatch: sw, includeOuterMargin: false)
            (sw.name as NSString).draw(
                at: NSPoint(x: slotX + 8, y: themeCard.minY + 24),
                withAttributes: [.font: subtitleFont, .foregroundColor: inkPrimary]
            )
        }
    }
    try sheetData.write(to: brandingDirURL.appendingPathComponent("nook-brand-sheet.png"))
}
