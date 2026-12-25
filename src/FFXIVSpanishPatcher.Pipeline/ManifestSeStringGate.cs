using XivSpanish.GameData;

namespace FFXIVSpanishPatcher.Pipeline;

/// <summary>
/// The SeString gate: a target is only written over a source whose payload machinery it
/// preserves. A row is checked when its source carries payloads or its target carries an
/// allow-listed standard macro; plain-text rows without a reserved target macro pass trivially.
/// The source is the game's own column text, so the gate runs while a page is patched, on every
/// row whose text was found. FFXIV-Spanish applies the same rule when it edits the corpus.
/// </summary>
public static class ManifestSeStringGate
{
    /// <summary>
    /// The validator's report when <paramref name="target"/> is not safe to write over
    /// <paramref name="source"/>; null when it passes. A target that only drops soft hyphens passes.
    /// </summary>
    public static SeStringCompatibilityReport? Check(string source, string target)
    {
        if (string.IsNullOrEmpty(target)
            || !(SeStringStandardMacros.HasReservedDelimiter(target) || SeStringCompatibilityValidator.HasPayloads(source)))
        {
            return null;
        }

        var report = SeStringCompatibilityValidator.Validate(source, target);
        return report.IsCompatible || report.IsDroppedHyphenOnly ? null : report;
    }

    /// <summary>Multi-line block describing one rejected row, <paramref name="label"/> being its
    /// sheet/row(.field).</summary>
    public static string Describe(string label, SeStringCompatibilityReport report)
        => $"SESTRING GATE: {label} — target is not payload-compatible with source:"
           + Environment.NewLine
           + string.Join(Environment.NewLine, report.Violations.Select(v => $"    {v}"));
}
