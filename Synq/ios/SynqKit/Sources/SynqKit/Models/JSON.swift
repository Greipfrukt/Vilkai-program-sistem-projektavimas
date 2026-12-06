import Foundation

/// JSON pagal Synq.yaml: laukai camelCase (sutampa su Swift savybėmis), datos ISO-8601 UTC su milisekundėmis
/// (`2026-11-06T09:15:30.123Z`), enum reikšmės UPPER_SNAKE_CASE.
public enum SynqJSON {
    public static func decoder() -> JSONDecoder {
        let decoder = JSONDecoder()
        decoder.dateDecodingStrategy = .custom { decoder in
            let container = try decoder.singleValueContainer()
            let text = try container.decode(String.self)
            guard let date = parseDate(text) else {
                throw DecodingError.dataCorruptedError(in: container, debugDescription: "Invalid ISO-8601 date: \(text)")
            }
            return date
        }
        return decoder
    }

    public static func encoder() -> JSONEncoder {
        let encoder = JSONEncoder()
        encoder.dateEncodingStrategy = .custom { date, encoder in
            var container = encoder.singleValueContainer()
            try container.encode(formatDate(date))
        }
        return encoder
    }

    /// Priima ir su milisekundėmis, ir be jų (užklausų parametrams, rašomiems ranka).
    public static func parseDate(_ text: String) -> Date? {
        if let date = try? withFraction.parse(text) { return date }
        return try? withoutFraction.parse(text)
    }

    /// Visada su milisekundėmis ir `Z` – kaip backend'as. Milisekundės apvalinamos: ISO8601FormatStyle jas nukerta,
    /// todėl `.123` (dvejetainėje 0.12299…) virstų `.122` ir nuskaityta data grįžtų pasikeitusi.
    public static func formatDate(_ date: Date) -> String {
        let totalMs = Int64((date.timeIntervalSince1970 * 1000).rounded())
        var seconds = totalMs / 1000
        var ms = totalMs % 1000
        if ms < 0 {
            seconds -= 1
            ms += 1000
        }
        let whole = withoutFraction.format(Date(timeIntervalSince1970: TimeInterval(seconds)))
        return whole.dropLast() + "." + String(format: "%03lld", ms) + "Z"
    }

    private static let withFraction = Date.ISO8601FormatStyle(includingFractionalSeconds: true, timeZone: TimeZone(identifier: "UTC")!)
    private static let withoutFraction = Date.ISO8601FormatStyle(timeZone: TimeZone(identifier: "UTC")!)
}
