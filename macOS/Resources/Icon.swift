// Native iconset version of src/icon.ps1. All dimensions are in 1024 pt coordinates.
import CoreGraphics
import Foundation
import ImageIO
import UniformTypeIdentifiers

let target = URL(fileURLWithPath: CommandLine.arguments[1], isDirectory: true)
let rgb = CGColorSpaceCreateDeviceRGB()
func color(_ hex: Int) -> CGColor {
    CGColor(red: CGFloat(hex >> 16) / 255, green: CGFloat(hex >> 8 & 255) / 255,
            blue: CGFloat(hex & 255) / 255, alpha: 1)
}

for pt in [16, 32, 128, 256, 512] {
    for scale in [1, 2] {
        let n = pt * scale
        let context = CGContext(data: nil, width: n, height: n, bitsPerComponent: 8, bytesPerRow: 0, space: rgb,
                                bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
        context.scaleBy(x: CGFloat(n) / 1024, y: CGFloat(n) / 1024)
        func box(_ x: CGFloat, _ y: CGFloat, _ w: CGFloat, _ h: CGFloat, _ r: CGFloat,
                 _ top: Int, _ bottom: Int) {
            context.saveGState()
            let path = CGPath(roundedRect: CGRect(x: x, y: y, width: w, height: h),
                              cornerWidth: r, cornerHeight: r, transform: nil)
            context.addPath(path)
            context.clip()
            let gradient = CGGradient(colorsSpace: rgb, colors: [color(top),color(bottom)] as CFArray, locations: nil)!
            context.drawLinearGradient(gradient, start: CGPoint(x: x, y: y+h), end: CGPoint(x: x, y: y), options: [])
            context.addPath(path)
            context.setStrokeColor(CGColor(gray: 1, alpha: 0.17))
            context.setLineWidth(6)
            context.strokePath()
            context.restoreGState()
        }
        box(100, 100, 824, 824, 189, 0x2C3545, 0x11151D)
        box(230, 230, 319, 564, 70, 0x59ACFF, 0x256BE5)
        box(601, 526, 193, 268, 58, 0xBADAFF, 0x86BBFF)
        box(601, 230, 193, 244, 58, 0x80BDFF, 0x4B8EEF)
        let file = "icon_\(pt)x\(pt)" + (scale == 2 ? "@2x" : "") + ".png"
        let destination = CGImageDestinationCreateWithURL(target.appendingPathComponent(file) as CFURL, UTType.png.identifier as CFString, 1, nil)!
        CGImageDestinationAddImage(destination, context.makeImage()!, nil)
        precondition(CGImageDestinationFinalize(destination))
    }
}
