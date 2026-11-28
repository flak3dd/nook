import Foundation

/// EFF large wordlist (7,776 words). Six words is about 77 bits.
public enum PassphraseGenerator {
    public static let minimumWordCount = 6

    public static let words: [String] = {
        let url = Bundle.module.url(forResource: "eff-large-wordlist", withExtension: "txt", subdirectory: "Resources")
            ?? Bundle.module.url(forResource: "eff-large-wordlist", withExtension: "txt")
        guard let url, let text = try? String(contentsOf: url, encoding: .utf8) else {
            return []
        }
        return text.split(whereSeparator: \.isNewline).map(String.init).filter { !$0.isEmpty }
    }()

    public static func memorable(
        wordCount: Int = minimumWordCount,
        separator: String = "-",
        includeNumber: Bool = false
    ) -> String {
        let list = words
        precondition(list.count == 7776, "EFF large wordlist must contain 7776 words.")
        var rng = SystemRandomNumberGenerator()
        let count = max(minimumWordCount, wordCount)
        var picked = (0..<count).map { _ in list.randomElement(using: &rng)! }
        if includeNumber {
            picked.append(String(Int.random(in: 10...99, using: &rng)))
        }
        return picked.joined(separator: separator)
    }
}
