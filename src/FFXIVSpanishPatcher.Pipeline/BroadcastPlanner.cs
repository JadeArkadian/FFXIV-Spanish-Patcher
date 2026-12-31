using XivSpanish.GameData;
using XivSpanish.Translation;

namespace FFXIVSpanishPatcher.Pipeline;

/// <summary>
/// One non-empty string column of a base EXD page. <paramref name="Source"/> is its text as the
/// corpus knows it (tokenized run-aware), which is what <see cref="Fingerprint"/> stands for.
/// </summary>
public sealed record BroadcastColumn(
    uint RowId,
    string Field,
    string Source,
    bool HasPayload,
    string RawHash)
{
    public ulong Fingerprint { get; } = SourceFingerprint.Of(Source);
}

public sealed record BroadcastDecision(
    string Target,
    string? ReplacementField);

public sealed class BroadcastCatalog
{
    // sheet -> field -> source fingerprint -> its targets.
    private readonly Dictionary<string, Dictionary<string, FieldTargets>> _targets =
        new(StringComparer.OrdinalIgnoreCase);

    // (sheet, field, source) of entries the corpus lists but does not package (rejected...).
    private readonly HashSet<(string Sheet, string Field, ulong Source)> _notPackaged = [];

    /// <summary>
    /// Records an entry that is not packaged, so the cross-field fallback of <see cref="Resolve"/>
    /// never translates a column the corpus lists but did not approve (MKDSupportJob.NameEnglish
    /// is rejected on purpose while Name, with the same text, is approved).
    /// </summary>
    public void AddNotPackaged(TranslationEntry entry)
    {
        if (entry.SourceKey is { } key && !string.IsNullOrWhiteSpace(key.Sheet) && !string.IsNullOrWhiteSpace(key.Field))
        {
            _notPackaged.Add((key.Sheet.ToUpperInvariant(), key.Field, entry.Fingerprint));
        }
    }

    public void Add(TranslationEntry entry)
    {
        var key = entry.SourceKey ?? throw new ArgumentException("Entry has no source key.", nameof(entry));
        Add(
            key.Sheet,
            string.IsNullOrWhiteSpace(key.Field) ? string.Empty : key.Field,
            entry.Fingerprint,
            entry.Target);
    }

    public void Add(string sheet, string field, string source, string target)
        => Add(sheet, field, SourceFingerprint.Of(source), target);

    public void Add(string sheet, string field, ulong source, string target)
    {
        if (!_targets.TryGetValue(sheet, out var byField))
        {
            byField = new Dictionary<string, FieldTargets>(StringComparer.Ordinal);
            _targets[sheet] = byField;
        }

        if (!byField.TryGetValue(field, out var targets))
        {
            targets = new FieldTargets();
            byField[field] = targets;
        }

        if (!targets.First.TryGetValue(source, out var first))
        {
            targets.First[source] = target;
        }
        else if (first != target)
        {
            if (!targets.Others.TryGetValue(source, out var others))
            {
                others = [];
                targets.Others[source] = others;
            }

            if (!others.Contains(target))
            {
                others.Add(target);
            }
        }
    }

    /// <summary>
    /// The one target for <paramref name="source"/>, or null when it has none or several.
    /// <paramref name="plainText"/> is the payload-free text the target would be written over:
    /// when given, a target the SeString gate rejects for it counts as if its row had never been
    /// listed.
    /// </summary>
    public BroadcastTarget? Resolve(
        string sheet,
        string field,
        ulong source,
        bool allowAnyField,
        string? plainText = null)
    {
        if (!_targets.TryGetValue(sheet, out var byField))
        {
            return null;
        }

        if (TryResolveField(byField, field, source, plainText, out var exact))
        {
            return exact;
        }

        if (!allowAnyField || field.Length == 0)
        {
            return null;
        }

        if (TryResolveField(byField, string.Empty, source, plainText, out var anyField))
        {
            return anyField;
        }

        // The corpus stores each source once, so a column of another field holding the same text
        // (Mount 26: Singular and Plural are both "cavalry elbst") has no entry of its own. Use the
        // source's target when it is the ONLY one across all fields of the sheet, aimed at this column.
        if (_notPackaged.Contains((sheet.ToUpperInvariant(), field, source)))
        {
            return null;
        }

        string? single = null;
        foreach (var other in byField.Keys)
        {
            if (!TryResolveField(byField, other, source, plainText, out var resolved))
            {
                continue;
            }

            if (resolved is null || (single is not null && single != resolved.Target))
            {
                return null;
            }

            single = resolved.Target;
        }

        return single is null ? null : new BroadcastTarget(single, field);
    }

    private static bool TryResolveField(
        Dictionary<string, FieldTargets> byField,
        string field,
        ulong source,
        string? plainText,
        out BroadcastTarget? target)
    {
        target = null;
        if (!byField.TryGetValue(field, out var targets)
            || !targets.First.TryGetValue(source, out var first))
        {
            return false;
        }

        string? only = null;
        var accepted = 0;
        if (Accepts(plainText, first))
        {
            only = first;
            accepted++;
        }

        if (targets.Others.TryGetValue(source, out var others))
        {
            foreach (var other in others)
            {
                if (Accepts(plainText, other))
                {
                    only = other;
                    accepted++;
                }
            }
        }

        if (accepted == 0)
        {
            return false;
        }

        // Same source, different targets: ambiguous, so nothing is broadcast for it.
        target = accepted == 1 ? new BroadcastTarget(only!, field) : null;
        return true;
    }

    // The text is plain, so only a target-authored macro can make the gate matter.
    private static bool Accepts(string? plainText, string target)
        => plainText is null
           || !SeStringStandardMacros.HasReservedDelimiter(target)
           || ManifestSeStringGate.Check(plainText, target) is null;

    private sealed class FieldTargets
    {
        public Dictionary<ulong, string> First { get; } = new();

        // Only the few sources translated in more than one way: their other distinct targets.
        public Dictionary<ulong, List<string>> Others { get; } = new();
    }
}

public sealed record BroadcastTarget(string Target, string Field);

/// <summary>
/// The reviewed payload replacements of a whole sheet, keyed like the page-local signatures of
/// <see cref="BroadcastPlanner.PlanPayloadSiblings"/>: field and raw byte hash. The pipeline fills
/// it from every page of a sheet before patching any, so a duplicate on one page can take the
/// translation of its byte-identical twin on another page (Item: grade 4 skybuilders' materials
/// whose twins sit on another page stayed in English). A signature whose explicit rows disagree on
/// the target is disabled for other pages; a page's own twin still wins.
/// </summary>
public sealed class PayloadSignatureCatalog
{
    private readonly Dictionary<(string Field, string RawHash), StringReplacement?> _signatures = new();

    /// <summary>Signatures recorded so far, ambiguous ones included.</summary>
    public int Count => _signatures.Count;

    /// <summary>
    /// Records one page's explicit replacements, keeping only targets payload-compatible with their
    /// source. Not thread-safe: the pipeline records pages one at a time.
    /// </summary>
    public void Record(
        IEnumerable<BroadcastColumn> columns,
        IReadOnlyDictionary<uint, IReadOnlyList<StringReplacement>> explicitReplacements)
        => BroadcastPlanner.RecordPayloadSignatures(
            columns as IReadOnlyList<BroadcastColumn> ?? columns.ToList(),
            explicitReplacements,
            _signatures);

    internal bool TryGet((string Field, string RawHash) key, out StringReplacement? replacement)
        => _signatures.TryGetValue(key, out replacement);
}

public static class BroadcastPlanner
{
    /// <summary>
    /// Broadcast decision for a payload-bearing duplicate row: apply the representative row's
    /// reviewed <see cref="Replacement"/> (its source fingerprint and target) to <see cref="RowId"/>.
    /// </summary>
    public sealed record PayloadSiblingDecision(uint RowId, StringReplacement Replacement);

    /// <summary>
    /// Plans payload broadcast for byte-identical duplicate rows the manifest does not list.
    /// <para>
    /// Payload-bearing (run/macro) strings are not broadcast through the sheet-wide catalog the
    /// way plain rows are (see <see cref="Decide"/>). The identity used here is the raw byte hash:
    /// the corpus dedup collapses BYTE-IDENTICAL rows onto the lowest row id, so a duplicate row
    /// shares the representative's exact bytes. This method keys on <c>(Field, RawHash)</c>: for
    /// every base row that carries a payload column and IS explicitly translated, it records the
    /// reviewed replacement; then, for every base row with the same field and identical raw bytes
    /// that is NOT explicitly listed, it emits that same reviewed replacement. Reusing the
    /// representative's own replacement (which already patches the representative's identical
    /// bytes) is safe by construction.
    /// </para>
    /// <para>
    /// A replacement is only recorded once the text it translates is found in its own row (its
    /// labelled column, or another one when the labels are permuted) and the target is
    /// payload-compatible with that text.
    /// </para>
    /// <para>
    /// The <c>(Field, RawHash)</c> gate preserves the invariant that payload is broadcast only to
    /// rows whose bytes match an approved row exactly; if two explicitly-translated rows share the
    /// same field and raw bytes but disagree on the target, the signature is disabled (null) so no
    /// ambiguous payload is broadcast.
    /// </para>
    /// <para>
    /// <paramref name="sheetSignatures"/>, when given, holds the same signatures for every page of
    /// the sheet. It is consulted only for a signature this page does not have, so a decision the
    /// page can make on its own never changes; it only reaches duplicates whose twin is elsewhere.
    /// </para>
    /// </summary>
    public static IReadOnlyList<PayloadSiblingDecision> PlanPayloadSiblings(
        IEnumerable<BroadcastColumn> columns,
        IReadOnlyDictionary<uint, IReadOnlyList<StringReplacement>> explicitReplacements,
        PayloadSignatureCatalog? sheetSignatures = null)
    {
        var columnList = columns as IReadOnlyList<BroadcastColumn> ?? columns.ToList();

        // (Field, RawHash) -> reviewed replacement to broadcast; null once the target is ambiguous.
        var bySignature = new Dictionary<(string Field, string RawHash), StringReplacement?>();
        RecordPayloadSignatures(columnList, explicitReplacements, bySignature);

        if (bySignature.Count == 0 && (sheetSignatures is null || sheetSignatures.Count == 0))
        {
            return [];
        }

        var labels = Labels(columnList);
        var decisions = new List<PayloadSiblingDecision>();
        foreach (var column in columnList)
        {
            // Skip only a row that already has a replacement for THIS field (or a field-less one,
            // which matches any column); a replacement for another field must not block it, unless
            // its label is no column of the page and it translates this very text.
            if (!column.HasPayload
                || column.Field.Length == 0
                || (explicitReplacements.TryGetValue(column.RowId, out var existing)
                    && existing.Any(item => item.Field is null || Targets(item, column, labels))))
            {
                continue;
            }

            var key = (column.Field, column.RawHash);
            if (bySignature.TryGetValue(key, out var replacement))
            {
                if (replacement is not null)
                {
                    decisions.Add(new PayloadSiblingDecision(column.RowId, replacement));
                }
            }
            else if (sheetSignatures is not null
                     && sheetSignatures.TryGet(key, out var shared)
                     && shared is not null)
            {
                decisions.Add(new PayloadSiblingDecision(column.RowId, shared));
            }
        }

        return decisions;
    }

    /// <summary>
    /// Records into <paramref name="bySignature"/> the reviewed replacement of every explicitly
    /// translated payload column, keyed by field and raw hash; a key whose replacements disagree
    /// on the target becomes null. Shared by the page-local and the sheet-wide signatures, so the
    /// two can never apply different rules.
    /// </summary>
    internal static void RecordPayloadSignatures(
        IReadOnlyList<BroadcastColumn> columnList,
        IReadOnlyDictionary<uint, IReadOnlyList<StringReplacement>> explicitReplacements,
        Dictionary<(string Field, string RawHash), StringReplacement?> bySignature)
    {
        var labels = Labels(columnList);
        foreach (var column in columnList)
        {
            if (!column.HasPayload
                || column.Field.Length == 0
                || !explicitReplacements.TryGetValue(column.RowId, out var replacements))
            {
                continue;
            }

            foreach (var replacement in replacements)
            {
                if (replacement.Field is null || !Targets(replacement, column, labels))
                {
                    continue;
                }

                // The labelled column almost always holds the source; the scan only runs for the
                // few rows whose labels are permuted.
                var source = column.Fingerprint == replacement.Fingerprint
                    ? column.Source
                    : columnList.FirstOrDefault(other =>
                        other.RowId == column.RowId && other.Fingerprint == replacement.Fingerprint)?.Source;
                if (source is null
                    || !SeStringCompatibilityValidator.Validate(source, replacement.Target).IsCompatible)
                {
                    continue;
                }

                var key = (column.Field, column.RawHash);
                if (!bySignature.TryGetValue(key, out var existing))
                {
                    bySignature[key] = replacement;
                }
                else if (existing is not null && existing.Target != replacement.Target)
                {
                    bySignature[key] = null;
                }
            }
        }
    }

    private static HashSet<string> Labels(IReadOnlyList<BroadcastColumn> columns)
        => columns.Select(column => column.Field).ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// Whether <paramref name="replacement"/> is for <paramref name="column"/>. A label the page does
    /// not know (the corpus says Fate.Column2, the game data Fate.Objective) is found by its text, as
    /// <see cref="ExdPatcher"/> does.
    /// </summary>
    private static bool Targets(StringReplacement replacement, BroadcastColumn column, HashSet<string> labels)
        => replacement.Field == column.Field
           || (replacement.Fingerprint == column.Fingerprint
               && replacement.Field is not null
               && !labels.Contains(replacement.Field));

    /// <summary>
    /// Plans plain-text broadcast for a base-EXD column. Payload-bearing columns are never
    /// broadcast here: they are handled by <see cref="PlanPayloadSiblings"/> (byte-identity
    /// broadcast) instead. A target the SeString gate rejects for this text is not broadcast.
    /// </summary>
    public static BroadcastDecision? Decide(
        BroadcastCatalog catalog,
        string sheet,
        BroadcastColumn column)
    {
        if (column.HasPayload)
        {
            return null;
        }

        var resolved = catalog.Resolve(sheet, column.Field, column.Fingerprint, allowAnyField: true, column.Source);
        if (resolved is null)
        {
            return null;
        }

        return new BroadcastDecision(
            resolved.Target,
            string.IsNullOrEmpty(resolved.Field) ? null : resolved.Field);
    }
}
