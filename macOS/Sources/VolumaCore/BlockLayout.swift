import CoreGraphics

public enum BlockLayout {
    // The same short-side / worst aspect ratio rule as Windows Treemap.Squarify.
    // Input sizes are nonzero and ordered from largest to smallest.
    public static func rectangles(weights: [Int64], size: CGSize) -> [CGRect] {
        let total = weights.reduce(0.0) { $0 + Double($1) }
        guard total > 0, size.width > 0, size.height > 0 else { return [] }
        let scale = size.width * size.height / total
        let areas = weights.map { Double($0) * scale }
        var bounds = CGRect(origin: .zero, size: size)
        var result = [CGRect]()
        var first = 0
        while first < areas.count {
            let side = min(bounds.width, bounds.height)
            if side <= 0 { break }
            var end = first, sum = 0.0, best = Double.infinity
            while end < areas.count {
                let area = areas[end], combined = sum + area
                let score = max(side * side * areas[first] / (combined * combined),
                                combined * combined / (side * side * area))
                if end > first && score > best { break }
                best = score
                sum = combined
                end += 1
            }
            let wide = bounds.width >= bounds.height
            let thick = sum / side
            var offset = 0.0
            for i in first..<end {
                let length = areas[i] / thick
                let rect = CGRect(x: bounds.minX + (wide ? 0 : offset), y: bounds.minY + (wide ? offset : 0),
                                  width: wide ? thick : length, height: wide ? length : thick)
                result.append(rect)
                offset += length
            }
            bounds = bounds.divided(atDistance: thick, from: wide ? .minXEdge : .minYEdge).remainder
            first = end
        }
        return result
    }
}
