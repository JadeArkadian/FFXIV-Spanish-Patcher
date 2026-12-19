using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using XivSpanish.Translation;
using ZstdSharp;

namespace XivSpanish.BlobBuilder;

/// <summary>
/// One line of an overlay file (<c>data/translations/overlay/*.jsonl</c>): a reviewed translation
/// that adds a row to the shipped blob or replaces the row with the same sheet, row and field.
/// Like the blob, it carries the fingerprint of the English text, never the text itself, so no game
/// text is versioned; the fingerprint is taken from the game when the translation is written, and a
/// later patch that changes the text leaves the row in English instead of mistranslating it.
/// </summary>
public sealed class TranslationOverlayLine
{
    [JsonPropertyName("sourceKey")]
    public TranslationSourceKey? SourceKey { get; set; }

    /// <summary><see cref="SourceFingerprint"/> of the source, as 12 hexadecimal digits.</summary>
    [JsonPropertyName("sourceFingerprint")]
    public string? SourceFingerprint { get; set; }

    [JsonPropertyName("target")]
    public string? Target { get; set; }

    [JsonPropertyName("status")]
    public string? Status { get; set; }

    /// <summary>Why the row is here; read by people only.</summary>
    [JsonPropertyName("note")]
    public string? Note { get; set; }
}

/// <param name="Added">Rows the blob did not have.</param>
/// <param name="Replaced">Rows whose target, status or fingerprint the overlay changed.</param>
/// <param name="Unchanged">Rows the blob already held exactly as the overlay says.</param>
/// <param name="Warnings">Replacements of a row whose source fingerprint differs from the overlay's.</param>
public sealed record TranslationOverlayReport(int Added, int Replaced, int Unchanged, IReadOnlyList<string> Warnings);

/// <summary>
/// Applies a fork's own reviewed translations on top of the corpus blob. Applying the same overlay
/// twice changes nothing, so it can be re-run after every blob that comes from upstream.
/// </summary>
public static class TranslationOverlay
{
    private static readonly JsonSerializerOptions ReadOptions = new() { PropertyNameCaseInsensitive = true };

    /// <summary>Reads every <c>*.jsonl</c> under <paramref name="directory"/>, in path order.</summary>
    public static IReadOnlyList<TranslationEntry> ReadDirectory(string directory)
    {
        var entries = new List<TranslationEntry>();
        var keys = new Dictionary<(string, uint, string), string>();
        foreach (var file in Directory.EnumerateFiles(directory, "*.jsonl", SearchOption.AllDirectories)
                     .Order(StringComparer.Ordinal))
        {
            var number = 0;
            foreach (var line in File.ReadLines(file))
            {
                number++;
                if (line.Trim().Length == 0)
                {
                    continue;
                }

                var origin = $"{Path.GetRelativePath(directory, file)}:{number}";
                var entry = ParseLine(line, origin);
                var key = Key(entry);
                if (keys.TryGetValue(key, out var first))
                {
                    throw new InvalidDataException($"{origin}: {Describe(entry)} ya aparece en {first}.");
                }

                keys[key] = origin;
                entries.Add(entry);
            }
        }

        return entries;
    }

    /// <summary>
    /// Parses and validates one overlay line. Only rows the patcher would ship are accepted: a
    /// packageable status, visible text and a key naming sheet, row and field.
    /// </summary>
    public static TranslationEntry ParseLine(string json, string origin)
    {
        TranslationOverlayLine? line;
        try
        {
            line = JsonSerializer.Deserialize<TranslationOverlayLine>(json, ReadOptions);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"{origin}: JSON no válido ({exception.Message}).");
        }

        if (line?.SourceKey is not { IsComplete: true } key)
        {
            throw new InvalidDataException($"{origin}: falta sourceKey con sheet, rowId y field.");
        }

        if (line.SourceFingerprint is not { Length: SourceFingerprint.Size * 2 } hex
            || !ulong.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var fingerprint))
        {
            throw new InvalidDataException($"{origin}: sourceFingerprint debe tener {SourceFingerprint.Size * 2} dígitos hexadecimales.");
        }

        var entry = new TranslationEntry
        {
            SourceKey = new TranslationSourceKey { Sheet = key.Sheet, RowId = key.RowId, Field = key.Field },
            Fingerprint = fingerprint,
            Target = line.Target ?? string.Empty,
            Status = line.Status,
        };

        if (!PackageableEntry.HasStatus(entry, PackageableEntry.DefaultStatuses))
        {
            throw new InvalidDataException($"{origin}: status debe ser approved o gold; una fila sin revisar no va en la capa.");
        }

        if (!PackageableEntry.HasContent(entry))
        {
            throw new InvalidDataException($"{origin}: target sin texto visible.");
        }

        // Written as text, a NUL ends the string early and a 0x02 starts a macro.
        if (entry.Target.AsSpan().IndexOfAny('\0', '\x02') >= 0)
        {
            throw new InvalidDataException($"{origin}: target contiene un carácter de control prohibido.");
        }

        return entry;
    }

    /// <summary>
    /// The corpus with the overlay applied. A replaced row keeps its place; new rows go at the end
    /// in overlay order. Every corpus row with the same key as an overlay row is replaced by it.
    /// </summary>
    public static (List<TranslationEntry> Entries, TranslationOverlayReport Report) Apply(
        IReadOnlyList<TranslationEntry> corpus,
        IReadOnlyList<TranslationEntry> overlay)
    {
        var byKey = overlay.ToDictionary(Key);
        var placed = new HashSet<(string, uint, string)>();
        var result = new List<TranslationEntry>(corpus.Count + overlay.Count);
        var warnings = new List<string>();
        int replaced = 0, unchanged = 0;

        foreach (var entry in corpus)
        {
            if (entry.SourceKey is not { RowId: not null } || !byKey.TryGetValue(Key(entry), out var replacement))
            {
                result.Add(entry);
                continue;
            }

            var key = Key(entry);
            if (!placed.Add(key))
            {
                // A second corpus row with the same key: the overlay row already stands for both.
                replaced++;
                continue;
            }

            if (entry.Fingerprint == replacement.Fingerprint
                && entry.Target == replacement.Target
                && string.Equals(entry.Status, replacement.Status, StringComparison.OrdinalIgnoreCase))
            {
                unchanged++;
                result.Add(entry);
                continue;
            }

            if (entry.Fingerprint != replacement.Fingerprint)
            {
                warnings.Add(
                    $"{Describe(replacement)}: el corpus traduce otra fuente ({entry.Fingerprint:X12}) y la capa la {replacement.Fingerprint:X12}. " +
                    "Si el juego cambió el texto, revisa la traducción y su huella.");
            }

            replaced++;
            result.Add(replacement);
        }

        var added = 0;
        foreach (var entry in overlay)
        {
            if (!placed.Contains(Key(entry)))
            {
                added++;
                result.Add(entry);
            }
        }

        return (result, new TranslationOverlayReport(added, replaced, unchanged, warnings));
    }

    private static (string Sheet, uint Row, string Field) Key(TranslationEntry entry)
        => (entry.SourceKey!.Sheet.ToUpperInvariant(), entry.SourceKey.RowId!.Value, entry.SourceKey.Field);

    private static string Describe(TranslationEntry entry)
        => $"{entry.SourceKey!.Sheet}#{entry.SourceKey.RowId}.{entry.SourceKey.Field}";
}

/// <summary>Reads and writes <c>translations.dat</c>: a Zstandard-compressed <see cref="TranslationBlob"/>.</summary>
public static class TranslationBlobFile
{
    public static List<TranslationEntry> Read(string path)
    {
        using var compressed = File.OpenRead(path);
        using var zstandard = new DecompressionStream(compressed);
        var fingerprints = TranslationBlob.ReadFingerprints(zstandard);
        using var reader = new StreamReader(zstandard, Encoding.UTF8);
        var entries = new List<TranslationEntry>(fingerprints.Length);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            if (line.Length == 0)
            {
                continue;
            }

            var entry = JsonlSerialization.Deserialize(line)
                ?? throw new InvalidDataException("El blob contiene una línea vacía de JSON.");
            if (entries.Count == fingerprints.Length)
            {
                throw new InvalidDataException("El blob tiene más filas que huellas.");
            }

            entry.Fingerprint = fingerprints[entries.Count];
            entries.Add(entry);
        }

        if (entries.Count != fingerprints.Length)
        {
            throw new InvalidDataException("El blob tiene menos filas que huellas.");
        }

        return entries;
    }

    /// <summary>Writes through a temporary sibling, so a failed write never leaves half a blob.</summary>
    public static void Write(string path, IReadOnlyList<TranslationEntry> entries)
    {
        using var payload = new MemoryStream();
        TranslationBlob.Write(payload, entries);
        using var compressor = new Compressor(level: 19);
        var full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        var temporary = full + ".tmp";
        File.WriteAllBytes(temporary, compressor.Wrap(payload.GetBuffer().AsSpan(0, (int)payload.Length)).ToArray());
        File.Move(temporary, full, overwrite: true);
    }
}
