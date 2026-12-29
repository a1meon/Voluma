import Foundation

public struct Release: Decodable, Sendable {
    public let tag_name: String
    private let assets: [Asset]
    private struct Asset: Decodable { let name: String }

    public func newerDMG(than current: String) -> URL? {
        guard tag_name.range(of: #"^v[0-9]+\.[0-9]+\.[0-9]+$"#, options: .regularExpression) != nil,
              String(tag_name.dropFirst()).compare(current, options: .numeric) == .orderedDescending,
              assets.contains(where: { $0.name == "Voluma.dmg" }) else { return nil }
        return URL(string: "https://github.com/a1meon/Voluma/releases/download/" + tag_name + "/Voluma.dmg")
    }

    public static func latest() async throws -> Release {
        let url = URL(string: "https://api.github.com/repos/a1meon/Voluma/releases/latest")!
        var request = URLRequest(url: url, timeoutInterval: 15)
        request.setValue("Voluma-macOS", forHTTPHeaderField: "User-Agent")
        let (data, response) = try await URLSession.shared.data(for: request)
        guard (response as? HTTPURLResponse)?.statusCode == 200 else { throw URLError(.badServerResponse) }
        return try JSONDecoder().decode(Release.self, from: data)
    }
}
