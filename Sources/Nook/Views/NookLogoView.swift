import AppKit
import NookCore
import SwiftUI

/// Bespoke vector brand mark for Nook: a folded pastel note tucked into a secret-keeping pocket with a keyhole medallion.
struct NookLogoView: View {
    let palette: PastelPalette
    var size: CGFloat = 28
    var showLockBadge: Bool = false

    var body: some View {
        ZStack(alignment: .bottomTrailing) {
            Canvas { context, canvasSize in
                let s = min(canvasSize.width, canvasSize.height)
                let rect = CGRect(x: 0, y: 0, width: s, height: s)

                // 1. Squircle background tinted by active PastelPalette
                let squircleRadius = s * 0.23
                let bgPath = Path(roundedRect: rect, cornerRadius: squircleRadius, style: .continuous)
                context.fill(
                    bgPath,
                    with: .linearGradient(
                        Gradient(colors: [
                            Color(pastel: palette.accentSoft),
                            Color(pastel: palette.selectedCard),
                            Color(pastel: palette.swatch)
                        ]),
                        startPoint: CGPoint(x: 0, y: 0),
                        endPoint: CGPoint(x: s, y: s)
                    )
                )
                context.stroke(
                    bgPath,
                    with: .color(Color(pastel: palette.border).opacity(0.95)),
                    lineWidth: max(0.9, s * 0.03)
                )

                // 2. Porcelain folded note card (Canvas origin is top-left)
                let noteX = s * 0.21
                let noteY = s * 0.15
                let noteW = s * 0.58
                let noteH = s * 0.68
                let fold = s * 0.14
                let r = s * 0.075

                var notePath = Path()
                notePath.move(to: CGPoint(x: noteX + r, y: noteY))
                notePath.addLine(to: CGPoint(x: noteX + noteW - fold, y: noteY))
                notePath.addLine(to: CGPoint(x: noteX + noteW, y: noteY + fold))
                notePath.addLine(to: CGPoint(x: noteX + noteW, y: noteY + noteH - r))
                notePath.addQuadCurve(
                    to: CGPoint(x: noteX + noteW - r, y: noteY + noteH),
                    control: CGPoint(x: noteX + noteW, y: noteY + noteH)
                )
                notePath.addLine(to: CGPoint(x: noteX + r, y: noteY + noteH))
                notePath.addQuadCurve(
                    to: CGPoint(x: noteX, y: noteY + noteH - r),
                    control: CGPoint(x: noteX, y: noteY + noteH)
                )
                notePath.addLine(to: CGPoint(x: noteX, y: noteY + r))
                notePath.addQuadCurve(
                    to: CGPoint(x: noteX + r, y: noteY),
                    control: CGPoint(x: noteX, y: noteY)
                )
                notePath.closeSubpath()

                context.fill(notePath, with: .color(Color.white.opacity(0.97)))

                // Dog-ear folded corner flap
                var flapPath = Path()
                flapPath.move(to: CGPoint(x: noteX + noteW - fold, y: noteY))
                flapPath.addLine(to: CGPoint(x: noteX + noteW, y: noteY + fold))
                flapPath.addLine(to: CGPoint(x: noteX + noteW - fold + r * 0.35, y: noteY + fold))
                flapPath.addQuadCurve(
                    to: CGPoint(x: noteX + noteW - fold, y: noteY + fold - r * 0.35),
                    control: CGPoint(x: noteX + noteW - fold, y: noteY + fold)
                )
                flapPath.closeSubpath()
                context.fill(flapPath, with: .color(Color(pastel: palette.swatch)))

                if s >= 30 {
                    let lineRect = CGRect(
                        x: noteX + noteW * 0.16,
                        y: noteY + noteH * 0.21,
                        width: noteW * 0.44,
                        height: max(1.6, s * 0.045)
                    )
                    context.fill(
                        Path(roundedRect: lineRect, cornerRadius: lineRect.height / 2),
                        with: .color(Color(pastel: palette.accent).opacity(0.6))
                    )
                }

                // 3. Lower "Nook" pocket band hugging the note
                let pocketX = s * 0.18
                let pocketW = s * 0.64
                let pocketTop = s * 0.47
                let pocketBottom = s * 0.85
                let pocketR = s * 0.095

                var pocketPath = Path()
                pocketPath.move(to: CGPoint(x: pocketX, y: pocketTop))
                pocketPath.addQuadCurve(
                    to: CGPoint(x: pocketX + pocketW, y: pocketTop),
                    control: CGPoint(x: s * 0.5, y: pocketTop + s * 0.085)
                )
                pocketPath.addLine(to: CGPoint(x: pocketX + pocketW, y: pocketBottom - pocketR))
                pocketPath.addQuadCurve(
                    to: CGPoint(x: pocketX + pocketW - pocketR, y: pocketBottom),
                    control: CGPoint(x: pocketX + pocketW, y: pocketBottom)
                )
                pocketPath.addLine(to: CGPoint(x: pocketX + pocketR, y: pocketBottom))
                pocketPath.addQuadCurve(
                    to: CGPoint(x: pocketX, y: pocketBottom - pocketR),
                    control: CGPoint(x: pocketX, y: pocketBottom)
                )
                pocketPath.closeSubpath()

                context.fill(
                    pocketPath,
                    with: .linearGradient(
                        Gradient(colors: [
                            Color(pastel: palette.accent).opacity(0.90),
                            Color(pastel: palette.accent)
                        ]),
                        startPoint: CGPoint(x: s * 0.5, y: pocketTop),
                        endPoint: CGPoint(x: s * 0.5, y: pocketBottom)
                    )
                )

                // 4. White clasp medallion + crisp dark keyhole matching AppIcon.icns
                let medallionCenter = CGPoint(x: s * 0.5, y: pocketTop + (pocketBottom - pocketTop) * 0.53)
                let medallionR = max(2.8, s * 0.118)
                let medallionPath = Path(
                    ellipseIn: CGRect(
                        x: medallionCenter.x - medallionR,
                        y: medallionCenter.y - medallionR,
                        width: medallionR * 2,
                        height: medallionR * 2
                    )
                )
                context.fill(medallionPath, with: .color(.white))

                let headR = medallionR * 0.35
                let headCenterY = medallionCenter.y - medallionR * 0.16
                let headPath = Path(
                    ellipseIn: CGRect(
                        x: medallionCenter.x - headR,
                        y: headCenterY - headR,
                        width: headR * 2,
                        height: headR * 2
                    )
                )
                let inkColor = Color(pastel: palette.primaryInk)
                context.fill(headPath, with: .color(inkColor))

                var slotPath = Path()
                slotPath.move(to: CGPoint(x: medallionCenter.x - headR * 0.56, y: headCenterY + headR * 0.30))
                slotPath.addLine(to: CGPoint(x: medallionCenter.x + headR * 0.56, y: headCenterY + headR * 0.30))
                slotPath.addLine(to: CGPoint(x: medallionCenter.x + headR * 0.86, y: medallionCenter.y + medallionR * 0.52))
                slotPath.addLine(to: CGPoint(x: medallionCenter.x - headR * 0.86, y: medallionCenter.y + medallionR * 0.52))
                slotPath.closeSubpath()
                context.fill(slotPath, with: .color(inkColor))
            }
            .frame(width: size, height: size)

            if showLockBadge {
                ZStack {
                    Circle()
                        .fill(Color(pastel: palette.secretRowBackground))
                        .frame(width: size * 0.36, height: size * 0.36)
                        .shadow(color: Color.black.opacity(0.12), radius: 2, y: 1)
                    Image(systemName: "lock.fill")
                        .font(.system(size: size * 0.18, weight: .bold))
                        .foregroundStyle(Color(pastel: palette.accent))
                }
                .offset(x: size * 0.05, y: size * 0.05)
            }
        }
    }
}

/// Renders Nook's monochrome macOS menu bar template icon (`18x18 pt`, `isTemplate = true`).
enum NookMenuBarIcon {
    static func makeImage(isLocked: Bool = false) -> NSImage {
        let pointSize = NSSize(width: 18, height: 18)
        let image = NSImage(size: pointSize, flipped: false) { _ in
            NSColor.black.setStroke()
            NSColor.black.setFill()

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
            outline.appendArc(
                withCenter: NSPoint(x: xMax - r, y: yMin + r),
                radius: r,
                startAngle: 0,
                endAngle: -90,
                clockwise: true
            )
            outline.line(to: NSPoint(x: xMin + r, y: yMin))
            outline.appendArc(
                withCenter: NSPoint(x: xMin + r, y: yMin + r),
                radius: r,
                startAngle: -90,
                endAngle: -180,
                clockwise: true
            )
            outline.line(to: NSPoint(x: xMin, y: yMax - r))
            outline.appendArc(
                withCenter: NSPoint(x: xMin + r, y: yMax - r),
                radius: r,
                startAngle: 180,
                endAngle: 90,
                clockwise: true
            )
            outline.close()
            outline.stroke()

            let crease = NSBezierPath()
            crease.lineWidth = 1.35
            crease.lineJoinStyle = .round
            crease.move(to: NSPoint(x: xMax - fold, y: yMax))
            crease.line(to: NSPoint(x: xMax - fold, y: yMax - fold))
            crease.line(to: NSPoint(x: xMax, y: yMax - fold))
            crease.stroke()

            // Filled lower pocket band with single-contour even-odd keyhole cutout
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
            pocket.appendArc(
                withCenter: NSPoint(x: xMax - r, y: yMin + r),
                radius: r,
                startAngle: 0,
                endAngle: -90,
                clockwise: true
            )
            pocket.line(to: NSPoint(x: xMin + r, y: yMin))
            pocket.appendArc(
                withCenter: NSPoint(x: xMin + r, y: yMin + r),
                radius: r,
                startAngle: -90,
                endAngle: -180,
                clockwise: true
            )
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
                shackle.appendArc(
                    withCenter: NSPoint(x: 8.2, y: 11.2),
                    radius: 1.7,
                    startAngle: 0,
                    endAngle: 180,
                    clockwise: false
                )
                shackle.stroke()
            } else {
                let noteLine = NSBezierPath()
                noteLine.lineWidth = 1.4
                noteLine.lineCapStyle = .round
                noteLine.move(to: NSPoint(x: 5.7, y: 12.1))
                noteLine.line(to: NSPoint(x: 9.6, y: 12.1))
                noteLine.stroke()
            }

            return true
        }
        image.isTemplate = true
        return image
    }
}
