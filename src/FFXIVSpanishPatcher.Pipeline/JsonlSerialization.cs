using System.Text.Json;

namespace FFXIVSpanishPatcher.Pipeline;

/// <summary>
/// Single serializer for the JSON lines of the translation blob (one
/// <see cref="TranslationEntry"/> per line; see <see cref="TranslationBlob"/>). It also reads a
/// raw corpus line, whose <c>source</c> becomes the entry's fingerprint.
/// <see cref="TranslationEntry"/> and <see cref="TranslationSourceKey"/> carry explicit
/// <c>[JsonPropertyName]</c> attributes, so no naming policy is needed to produce camelCase keys.
/// </summary>
public static class JsonlSerialization
{
    /// <summary>Serialize one entry to its canonical single-line JSON form (no trailing newline).</summary>
    public static string Serialize(TranslationEntry entry)
        => JsonSerializer.Serialize(entry, TranslationJsonContext.JsonlWrite.TranslationEntry);

    public static TranslationEntry? Deserialize(string json)
        => JsonSerializer.Deserialize(json, TranslationJsonContext.Read.TranslationEntry);
}
