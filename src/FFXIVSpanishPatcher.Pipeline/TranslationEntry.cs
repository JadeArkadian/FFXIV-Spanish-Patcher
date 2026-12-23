using System.Text.Json.Serialization;
using XivSpanish.Translation;

namespace FFXIVSpanishPatcher.Pipeline;

/// <summary>
/// A translation row as the patcher consumes it. Only the fields the pipeline reads are modelled —
/// the source fingerprint, <c>target</c>, <c>status</c> and <c>sourceKey</c>. The upstream corpus
/// carries more provenance metadata (id, hash, category, translator, reviewer, notes, context), but
/// the XivSpanish.BlobBuilder tool projects it away, so it is intentionally not modelled here.
/// </summary>
public sealed class TranslationEntry
{
    /// <summary>
    /// The English text this row translates. Only the raw corpus brings it, and it is kept as its
    /// <see cref="Fingerprint"/> alone: the pipeline reads the text itself from the game, so the
    /// property cannot be read back and is never written to the blob.
    /// </summary>
    [JsonPropertyName("source")]
    public string? Source
    {
        set => Fingerprint = SourceFingerprint.Of(value ?? string.Empty);
    }

    /// <summary>Fingerprint of the source text; an empty source unless one was given.</summary>
    [JsonIgnore]
    public ulong Fingerprint { get; set; } = SourceFingerprint.Empty;

    [JsonPropertyName("target")]
    public string Target { get; set; } = string.Empty;

    [JsonPropertyName("sourceKey")]
    public TranslationSourceKey? SourceKey { get; set; }

    [JsonPropertyName("status")]
    public string? Status { get; set; }
}

/// <summary>
/// The single definition of a row that can be packaged. The blob builder uses it to decide what
/// ships and the pipeline to decide what is written, so the two can never disagree: a row needs a
/// packageable status, a target with visible text and a source key that names its sheet and row.
/// </summary>
public static class PackageableEntry
{
    /// <summary>The statuses that ship: <c>approved</c> and <c>gold</c> (case-insensitive).</summary>
    public static bool HasStatus(TranslationEntry entry)
        => string.Equals(entry.Status, TranslationEntryStatus.Approved, StringComparison.OrdinalIgnoreCase)
           || string.Equals(entry.Status, TranslationEntryStatus.Gold, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A non-blank target and a complete source key. An empty <em>source</em> is fine: with a
    /// target it is a valid write-at-offset entry.
    /// </summary>
    public static bool HasContent(TranslationEntry entry)
        => !string.IsNullOrWhiteSpace(entry.Target)
           && entry.SourceKey is { } key
           && !string.IsNullOrWhiteSpace(key.Sheet)
           && key.RowId.HasValue;

    public static bool IsPackageable(TranslationEntry entry)
        => HasStatus(entry) && HasContent(entry);
}

public static class TranslationEntryStatus
{
    public const string Approved = "approved";

    /// <summary>Gold-standard tier: a manually verified, highest-confidence translation. Packaged
    /// alongside <see cref="Approved"/>.</summary>
    public const string Gold = "gold";
}
