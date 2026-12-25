// Draws the app icon: a glass window with a dock, flat, no text. swift ios/icon.swift <folder>
import AppKit
let to = URL(fileURLWithPath: CommandLine.arguments[1])
func color(_ rgb: Int, _ a: CGFloat = 1) -> NSColor { NSColor(srgbRed: CGFloat(rgb >> 16 & 255) / 255, green: CGFloat(rgb >> 8 & 255) / 255, blue: CGFloat(rgb & 255) / 255, alpha: a) }
for (name, px) in [("Icon60@2x", 120), ("Icon60@3x", 180), ("Icon40@2x", 80), ("Icon40@3x", 120), ("Icon29@2x", 58), ("Icon29@3x", 87)] {
    let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: px, pixelsHigh: px, bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
    NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: rep)
    let s = CGFloat(px) / 120
    func box(_ x: CGFloat, _ y: CGFloat, _ w: CGFloat, _ h: CGFloat, _ r: CGFloat, _ c: NSColor) { c.setFill(); NSBezierPath(roundedRect: NSRect(x: x * s, y: y * s, width: w * s, height: h * s), xRadius: r * s, yRadius: r * s).fill() }
    box(0, 0, 120, 120, 0, color(0x1E3A47))
    box(20, 44, 80, 50, 9, color(0xDCE9EC))
    box(20, 82, 80, 12, 6, color(0x6FB9C6))
    box(32, 24, 56, 13, 6.5, color(0xDCE9EC))
    for i in 0..<3 { box(39 + CGFloat(i) * 16, 27, 10, 7, 2.5, color(0x1E3A47)) }
    try rep.representation(using: .png, properties: [:])!.write(to: to.appendingPathComponent(name + ".png"))
}
