using System.Buffers.Binary;
using System.Text;
using XivSpanish.Translation;

namespace XivSpanish.GameData;

/// <summary>
/// A single approved string swap inside one row.
/// <para>
/// <paramref name="Fingerprint"/> is the <see cref="SourceFingerprint"/> of the source text the
/// target translates. The patcher never sees that text: it fingerprints the row's own columns and
/// writes the target only over a column whose WHOLE text matches, so a source that is a substring
/// of another column's string (the Singular-vs-Plural collision) cannot hijack the wrong offset.
/// </para>
/// <para>
/// <paramref name="Field"/> is the optional source-key field/column name (e.g. <c>Singular</c>,
/// <c>Plural</c>). When supplied AND the patcher is given the sheet's ordered string-column
/// field names, that column is tried first. When null/unknown the patcher matches across all
/// columns.
/// </para>
/// </summary>
public sealed record StringReplacement(ulong Fingerprint, string Target, string? Field = null)
{
    /// <summary>The replacement for <paramref name="source"/>, kept as its fingerprint.</summary>
    public StringReplacement(string source, string target, string? field = null)
        : this(SourceFingerprint.Of(source), target, field)
    {
    }

    /// <summary>True for a write into a column the game leaves blank.</summary>
    public bool HasEmptySource => Fingerprint == SourceFingerprint.Empty;
}

/// <summary>Outcome of patching one EXD page.</summary>
/// <param name="Bytes">The rewritten EXD bytes.</param>
/// <param name="Applied">Replacements that matched an existing string and were written.</param>
/// <param name="Missed">Replacements whose source string was not found in its row.</param>
public sealed record ExdPatchResult(byte[] Bytes, int Applied, IReadOnlyList<MissedReplacement> Missed);

public sealed record MissedReplacement(uint RowId, string? Field, string Reason);

/// <summary>
/// Rewrites the variable-length string area of EXD rows for the <c>Default</c> excel
/// variant. All EXD integers are big-endian. String columns hold a u32 offset into the
/// row's string blob; replacing a string of a different length shifts the blob, so the
/// blob is rebuilt and every string-column offset, the row <c>DataSize</c>, and the row
/// offset table are recomputed.
/// </summary>
public static class ExdPatcher
{
    private const int HeaderSize = ExdPage.HeaderSize;
    private const int RowHeaderSize = ExdPage.RowHeaderSize;
    private const int RowAlignment = ExdPage.RowAlignment;

    /// <param name="original">Raw EXD page bytes.</param>
    /// <param name="fixedDataSize">EXH <c>DataOffset</c>: fixed row size in bytes.</param>
    /// <param name="stringColumnOffsets">Fixed-data offsets of String columns (from the EXH).</param>
    /// <param name="replacements">Replacements keyed by row id.</param>
    /// <param name="stringColumnFieldNames">
    /// Optional ordered string-column field names: the i-th name belongs to
    /// <paramref name="stringColumnOffsets"/>[i]. When supplied, a <see cref="StringReplacement"/>
    /// that carries a matching <see cref="StringReplacement.Field"/> is targeted at that column
    /// first. When null/empty, every replacement falls back to content matching.
    /// </param>
    public static ExdPatchResult Patch(
        byte[] original,
        int fixedDataSize,
        IReadOnlyList<int> stringColumnOffsets,
        IReadOnlyDictionary<uint, IReadOnlyList<StringReplacement>> replacements,
        IReadOnlyList<string>? stringColumnFieldNames = null)
    {
        if (!ExdPage.HasExdfMagic(original))
        {
            throw new InvalidDataException("Not an EXDF file.");
        }

        var rowCount = ExdPage.ReadRowCount(original);

        var entries = new List<(uint RowId, uint Offset)>(rowCount);
        for (var i = 0; i < rowCount; i++)
        {
            entries.Add(ExdPage.ReadIndexEntry(original, i));
        }

        // Map a replacement's Field to the string-column ordinal it targets. Only usable when
        // the caller supplied the ordered field names; the i-th name belongs to the i-th
        // string column (stringColumnOffsets[i]). This is the inverse of the extractor's
        // string-column → field-name mapping, so Field round-trips back to the same column.
        // Built once per page: it is the same for every row.
        var fieldToOrdinal = new Dictionary<string, int>(StringComparer.Ordinal);
        if (stringColumnFieldNames is not null)
        {
            for (var ordinal = 0; ordinal < stringColumnFieldNames.Count && ordinal < stringColumnOffsets.Count; ordinal++)
            {
                // First mapping wins so a duplicated field name cannot silently retarget; the
                // extractor emits distinct names per string column in practice.
                fieldToOrdinal.TryAdd(stringColumnFieldNames[ordinal], ordinal);
            }

            // Positional alias: Column{i} always targets ordinal i. Corpora extracted while the
            // resolver fell back to Column{i} labels (e.g. Fate before collection expansion) must
            // stay field-targeted when the resolver later learns the real member names; Column{i}
            // is positional by definition of the extractor fallback, so the alias is correct on
            // any sheet. TryAdd keeps a real member name that happens to spell Column{i} authoritative.
            for (var ordinal = 0; ordinal < stringColumnOffsets.Count; ordinal++)
            {
                fieldToOrdinal.TryAdd($"Column{ordinal}", ordinal);
            }
        }

        var missed = new List<MissedReplacement>();
        var applied = 0;
        var newOffsets = new uint[rowCount];

        // The stream is the whole output page: header and row index are reserved up front and
        // filled in at the end, so rows are written once and never copied again.
        var dataStart = HeaderSize + (rowCount * 8);
        using var body = new MemoryStream(original.Length + (original.Length / 4));
        body.SetLength(dataStart);
        body.Position = dataStart;
        var rowHeader = new byte[RowHeaderSize];

        for (var i = 0; i < rowCount; i++)
        {
            var (rowId, offset) = entries[i];

            // A row whose declared offset cannot even hold a row header is unrecoverable: the
            // page cannot be rebuilt safely, so fail loudly instead of shipping a corrupt file.
            if (ExdPage.TryReadRow(original, fixedDataSize, rowId, offset) is not { } row)
            {
                throw new InvalidDataException($"Row {rowId} offset {offset} is out of range.");
            }

            var rowCountField = original.AsSpan((int)offset + 4, 2);
            var fixedStart = row.FixedStart;
            var stringStart = row.StringStart;
            var stringLength = row.StringLength;
            var rowBlockEnd = (long)offset + RowHeaderSize + Math.Max(row.DataSize, 0);

            // Subrow variant (RowCount > 1) and malformed rows are NOT supported: copy the
            // original row block verbatim so the page stays valid, and report any pending
            // replacement as missed instead of silently corrupting the row.
            var unsupported = !row.IsSupported;

            ReadOnlySpan<byte> fixedData;
            ReadOnlySpan<byte> stringBlob;

            if (unsupported)
            {
                // Copy the original row block verbatim (the bytes that actually fit) so the
                // page stays structurally valid, and report any pending replacement as missed.
                var safeEnd = (int)Math.Min(rowBlockEnd, original.Length);
                var preservedDataSize = Math.Max(0, safeEnd - fixedStart);
                var preserved = original.AsSpan(fixedStart, preservedDataSize);

                if (replacements.TryGetValue(rowId, out var skippedReplacements))
                {
                    foreach (var replacement in skippedReplacements)
                    {
                        missed.Add(new MissedReplacement(rowId, replacement.Field,
                            row.SubRowCount != 1
                                ? "subrow variant row not supported"
                                : "malformed row block, skipped"));
                    }
                }

                newOffsets[i] = (uint)body.Length;
                BinaryPrimitives.WriteUInt32BigEndian(rowHeader, (uint)preservedDataSize);
                rowCountField.CopyTo(rowHeader.AsSpan(4));
                body.Write(rowHeader);
                body.Write(preserved);

                var skipPad = (RowAlignment - ((RowHeaderSize + preservedDataSize) % RowAlignment)) % RowAlignment;
                for (var p = 0; p < skipPad; p++)
                {
                    body.WriteByte(0);
                }

                continue;
            }

            if (replacements.TryGetValue(rowId, out var rowReplacements))
            {
                (var rebuiltFixed, var rebuiltStrings, var rowApplied) = RebuildRow(
                    original,
                    fixedStart,
                    fixedDataSize,
                    stringStart,
                    stringLength,
                    stringColumnOffsets,
                    fieldToOrdinal,
                    rowId,
                    rowReplacements,
                    missed);
                fixedData = rebuiltFixed;
                stringBlob = rebuiltStrings;
                applied += rowApplied;
            }
            else
            {
                fixedData = original.AsSpan(fixedStart, fixedDataSize);
                stringBlob = original.AsSpan(stringStart, Math.Max(0, stringLength));
            }

            newOffsets[i] = (uint)body.Length;
            var newDataSize = fixedData.Length + stringBlob.Length;

            BinaryPrimitives.WriteUInt32BigEndian(rowHeader, (uint)newDataSize);
            rowCountField.CopyTo(rowHeader.AsSpan(4));
            body.Write(rowHeader);
            body.Write(fixedData);
            body.Write(stringBlob);

            var padding = (RowAlignment - ((RowHeaderSize + newDataSize) % RowAlignment)) % RowAlignment;
            for (var p = 0; p < padding; p++)
            {
                body.WriteByte(0);
            }
        }

        // A replacement whose row is not in this page (removed or re-paged by a game update) was
        // never visited above. Report it, so a dropped translation is counted instead of vanishing.
        var pageRowIds = entries.Select(entry => entry.RowId).ToHashSet();
        foreach (var (rowId, absentReplacements) in replacements)
        {
            if (pageRowIds.Contains(rowId))
            {
                continue;
            }

            foreach (var replacement in absentReplacements)
            {
                missed.Add(new MissedReplacement(rowId, replacement.Field, AbsentRowMissReason));
            }
        }

        var output = body.ToArray();
        original.AsSpan(0, HeaderSize).CopyTo(output);

        // Update the data-section size field (u32 big-endian) to reflect the new body length.
        // The original header value is stale after patching; the game allocates a buffer of
        // DataSize bytes and then dereferences row offsets into it — if DataSize is smaller
        // than the actual body the game crashes on any row whose offset lands beyond the limit.
        BinaryPrimitives.WriteUInt32BigEndian(output.AsSpan(ExdPage.DataSectionSizeOffset, 4), (uint)(output.Length - dataStart));

        for (var i = 0; i < rowCount; i++)
        {
            var entryPos = HeaderSize + (i * 8);
            BinaryPrimitives.WriteUInt32BigEndian(output.AsSpan(entryPos, 4), entries[i].RowId);
            BinaryPrimitives.WriteUInt32BigEndian(output.AsSpan(entryPos + 4, 4), newOffsets[i]);
        }

        return new ExdPatchResult(output, applied, missed);
    }

    private static (byte[] Fixed, byte[] Strings, int Applied) RebuildRow(
        byte[] original,
        int fixedStart,
        int fixedDataSize,
        int stringStart,
        int stringLength,
        IReadOnlyList<int> stringColumnOffsets,
        Dictionary<string, int> fieldToOrdinal,
        uint rowId,
        IReadOnlyList<StringReplacement> rowReplacements,
        List<MissedReplacement> missed)
    {
        var fixedData = original.AsSpan(fixedStart, fixedDataSize).ToArray();
        var stringArea = original.AsSpan(stringStart, stringLength);

        // Full current source of each string column (tokenized run-aware, the exact form the
        // manifest carries for a whole column). Used to VERIFY that a replacement's Field label
        // actually points at the column that holds its source, and to recover the right column
        // when it does not (field-name drift, see below). Null entries are out-of-range columns.
        // Tokenized on first use: the common replacement only ever looks at its own labelled column.
        // Read from the untouched page bytes, so the answer does not depend on when it is asked.
        var columnSource = new string?[stringColumnOffsets.Count];
        var columnSourceRead = new bool[stringColumnOffsets.Count];
        string? ColumnSource(int ordinal)
        {
            if (!columnSourceRead[ordinal])
            {
                columnSourceRead[ordinal] = true;
                var columnOffset = stringColumnOffsets[ordinal];
                if (columnOffset + 4 <= fixedDataSize)
                {
                    var strOffset = BinaryPrimitives.ReadUInt32BigEndian(original.AsSpan(fixedStart + columnOffset, 4));
                    columnSource[ordinal] = SeStringTreeTokenizer.TokenizeRawText(
                        ReadNulTerminatedBytes(original.AsSpan(stringStart, stringLength), (int)strOffset));
                }
            }

            return columnSource[ordinal];
        }

        // Whether the column's whole source is the one <paramref name="fingerprint"/> stands for.
        // Fingerprinted on first use and from the untouched page bytes, like ColumnSource.
        var columnFingerprint = new ulong[stringColumnOffsets.Count];
        var columnFingerprintRead = new bool[stringColumnOffsets.Count];
        bool ColumnHolds(int ordinal, ulong fingerprint)
        {
            var columnOffset = stringColumnOffsets[ordinal];
            if (columnOffset + 4 > fixedDataSize)
            {
                return false;
            }

            if (!columnFingerprintRead[ordinal])
            {
                columnFingerprintRead[ordinal] = true;
                var strOffset = BinaryPrimitives.ReadUInt32BigEndian(original.AsSpan(fixedStart + columnOffset, 4));
                var raw = ExdPage.NulTerminatedSpan(original.AsSpan(stringStart, stringLength), (int)strOffset);
                columnFingerprint[ordinal] = IsOwnSource(raw)
                    ? SourceFingerprint.Of(raw)
                    : SourceFingerprint.Of(ColumnSource(ordinal)!);
            }

            return columnFingerprint[ordinal] == fingerprint;
        }

        // Resolves the string-column ordinal a non-empty field-targeted replacement should write.
        // The label resolves to <paramref name="labeled"/>, but a corpus extracted before the
        // offset-correct field resolver can carry field labels PERMUTED relative to the on-disk
        // column offsets (e.g. MYCWarResultNotebook, whose "Description"/"NameJP" labels point at
        // the wrong ordinal). When the labeled column does not actually hold the source, retarget
        // to the unique OTHER column whose FULL content is the source — an exact whole-column
        // match, never a substring, so this cannot reintroduce the substring collision (a short
        // name that appears verbatim inside its own long biography stays out of the bio column).
        // Falls back to the labeled ordinal when the source is genuinely absent or the match is
        // ambiguous, so Phase A still reports a precise miss instead of guessing.
        int ResolveFieldOrdinal(int labeled, ulong source)
        {
            if (ColumnHolds(labeled, source))
            {
                return labeled;
            }

            var found = -1;
            for (var ordinal = 0; ordinal < columnSource.Length; ordinal++)
            {
                if (!ColumnHolds(ordinal, source))
                {
                    continue;
                }

                if (found >= 0)
                {
                    return labeled; // Ambiguous: two columns hold the source. Keep the label.
                }

                found = ordinal;
            }

            return found >= 0 ? found : labeled;
        }

        // Partition replacements. Keep the field-labelled candidates together first: a generated
        // sheet may have two physical String columns swapped relative to its member declaration.
        // A non-empty source identifies its real column exactly, while an explicitly empty source
        // identifies the blank partner left behind by that swap (Snipe ActionText/VFXAdditional).
        // Resolving the pair as a unit prevents the empty write from consuming ActionText's column.
        var fieldCandidates = new List<(int LabeledOrdinal, StringReplacement Replacement)>();
        var contentMatched = new List<StringReplacement>();
        var emptyWrites = new Queue<StringReplacement>();
        foreach (var rep in rowReplacements)
        {
            if (rep.Field is not null && fieldToOrdinal.TryGetValue(rep.Field, out var ordinal)
                && stringColumnOffsets[ordinal] + 4 <= fixedData.Length)
            {
                fieldCandidates.Add((ordinal, rep));
                continue;
            }

            if (rep.HasEmptySource)
            {
                emptyWrites.Enqueue(rep);
            }
            else
            {
                contentMatched.Add(rep);
            }
        }

        var fieldTargets = new int[fieldCandidates.Count];
        for (var candidateIndex = 0; candidateIndex < fieldCandidates.Count; candidateIndex++)
        {
            var candidate = fieldCandidates[candidateIndex];
            fieldTargets[candidateIndex] = candidate.Replacement.HasEmptySource
                ? candidate.LabeledOrdinal
                : ResolveFieldOrdinal(candidate.LabeledOrdinal, candidate.Replacement.Fingerprint);
        }

        // An empty-source field normally keeps its literal label. If that label was claimed by a
        // non-empty source which self-corrected from a different EMPTY labelled column, these two
        // fields form a proven permutation: move the empty write to the vacated blank column.
        // Do not guess beyond this exact pair; a source-less replacement alone has no evidence to
        // choose among multiple empty columns.
        for (var emptyIndex = 0; emptyIndex < fieldCandidates.Count; emptyIndex++)
        {
            var emptyCandidate = fieldCandidates[emptyIndex];
            if (!emptyCandidate.Replacement.HasEmptySource)
            {
                continue;
            }

            for (var sourceIndex = 0; sourceIndex < fieldCandidates.Count; sourceIndex++)
            {
                var sourceCandidate = fieldCandidates[sourceIndex];
                if (sourceCandidate.Replacement.HasEmptySource
                    || fieldTargets[sourceIndex] != emptyCandidate.LabeledOrdinal
                    || sourceCandidate.LabeledOrdinal == emptyCandidate.LabeledOrdinal
                    || !ColumnHolds(sourceCandidate.LabeledOrdinal, SourceFingerprint.Empty))
                {
                    continue;
                }

                fieldTargets[emptyIndex] = sourceCandidate.LabeledOrdinal;
                break;
            }
        }

        var fieldTargeted = new Dictionary<int, StringReplacement>();
        for (var candidateIndex = 0; candidateIndex < fieldCandidates.Count; candidateIndex++)
        {
            var replacement = fieldCandidates[candidateIndex].Replacement;
            if (fieldTargeted.TryAdd(fieldTargets[candidateIndex], replacement))
            {
                continue;
            }

            // Preserve the legacy fallback for two manifest rows that genuinely target the same
            // column. The first field-targeted replacement remains authoritative.
            if (replacement.HasEmptySource)
            {
                emptyWrites.Enqueue(replacement);
            }
            else
            {
                contentMatched.Add(replacement);
            }
        }

        // Columns whose field-targeted replacement was actually APPLIED are excluded from the
        // legacy content/empty rebuild below (they already got a fresh blob offset in Phase A).
        // A field-targeted column whose replacement MISSES must NOT be excluded: it has to fall
        // through to Phase B so its original string is copied into the rebuilt blob and the column
        // is remapped. Otherwise the column keeps a stale offset into the discarded blob and reads
        // as empty/garbage (observed: rows became blank when a field target missed).
        var fieldTargetedOffsets = new HashSet<int>();

        var matchedSources = new HashSet<ulong>();
        var rejectedSources = new Dictionary<ulong, string>();
        // Sized for the common case so the blob does not regrow as each string is appended.
        using var newBlob = new MemoryStream(Math.Max(0, stringLength) + 64);
        var appliedFieldTargets = 0;

        // Phase A — field-targeted columns. Each gets its OWN fresh blob offset (sharing is split
        // when targets differ; if a previously-shared vanilla offset feeds two columns with the
        // same target, they each get an independent copy here, which is correct and harmless).
        // CRITICAL: blobs hold SeString payloads (bytes ≥0x80 that are not valid UTF-8); we go
        // through SeStringParser so payload bytes are preserved exactly and only literals change.
        foreach (var (ordinal, rep) in fieldTargeted)
        {
            var columnOffset = stringColumnOffsets[ordinal];
            var oldOffset = BinaryPrimitives.ReadUInt32BigEndian(fixedData.AsSpan(columnOffset, 4));
            var currentRaw = ReadNulTerminatedBytes(stringArea, (int)oldOffset);

            byte[]? newBytes = null;
            if (currentRaw.Length == 0)
            {
                // Empty column: write-at-offset. A non-empty source against an empty column has
                // nothing to match, so only an empty (or matching-empty) source may write here.
                if (rep.HasEmptySource)
                {
                    newBytes = Encoding.UTF8.GetBytes(rep.Target);
                }
            }
            else if (!rep.HasEmptySource && ColumnHolds(ordinal, rep.Fingerprint))
            {
                // The column is the text this target translates: from here on it IS the source.
                var source = ColumnSource(ordinal)!;
                var segments = SeStringParser.Parse(currentRaw);
                if (SeStringParser.TryReplace(segments, source, rep.Target, out var newSegments, out var reason))
                {
                    newBytes = GuardRunIntegrity(currentRaw, SeStringParser.Serialize(newSegments, terminate: false), rep, rejectedSources);
                }
                else if (SeStringParser.TryReplaceTokenized(segments, source, rep.Target, out var tokenSegments, out _))
                {
                    newBytes = GuardRunIntegrity(currentRaw, SeStringParser.Serialize(tokenSegments, terminate: false), rep, rejectedSources);
                }
                else if (SeStringTree.TryTranslate(currentRaw, source, rep.Target, out var runBytes, out _))
                {
                    // Run-aware path: matches a corpus source tokenized with run brackets and
                    // recomputes every 0xFF run length on serialize (translating text inside a run
                    // is structurally safe). Used for the Addon rows that carry length-prefixed runs.
                    newBytes = runBytes;
                }
                else if (reason is "target token references do not match source"
                    or "target control references do not match source")
                {
                    rejectedSources.TryAdd(rep.Fingerprint, reason);
                }
            }

            if (newBytes is null)
            {
                // The field column could not receive the target (empty source vs non-empty
                // column, non-empty source absent from the column, or a rejected target). Leave
                // the column pointing where it did and report a precise miss below.
                missed.Add(new MissedReplacement(rowId, rep.Field,
                    rejectedSources.GetValueOrDefault(rep.Fingerprint)
                        ?? (currentRaw.Length == 0
                            ? "field column is empty; only an empty-source write-at-offset can fill it"
                            // Same wording as the legacy content-match miss so the packager's
                            // contamination guard counts a genuinely-absent source identically.
                            : "source string not present in row string columns")));
                continue;
            }

            var freshOffset = (uint)newBlob.Length;
            newBlob.Write(newBytes);
            newBlob.WriteByte(0);
            BinaryPrimitives.WriteUInt32BigEndian(fixedData.AsSpan(columnOffset, 4), freshOffset);
            matchedSources.Add(rep.Fingerprint);
            appliedFieldTargets++;

            // Only an APPLIED field target owns its column; missed ones fall through to Phase B.
            fieldTargetedOffsets.Add(columnOffset);
        }

        // Distinct blob offsets referenced by the columns NOT owned by a field target, ascending.
        var referenced = new SortedSet<uint>();
        foreach (var columnOffset in stringColumnOffsets)
        {
            if (columnOffset + 4 <= fixedData.Length && !fieldTargetedOffsets.Contains(columnOffset))
            {
                referenced.Add(BinaryPrimitives.ReadUInt32BigEndian(fixedData.AsSpan(columnOffset, 4)));
            }
        }

        // Phase B (legacy) — content-matched replacements over the remaining shared offsets.
        var remap = new Dictionary<uint, uint>();
        foreach (var oldOffset in referenced)
        {
            var currentRaw = ReadNulTerminatedBytes(stringArea, (int)oldOffset);
            byte[] newBytes;

            // With nothing to match, a plain ASCII string would be parsed into one literal and
            // serialized back to the very same bytes: keep them as they are.
            if (currentRaw.Length > 0 && (contentMatched.Count > 0 || !IsPlainAscii(currentRaw)))
            {
                var segments = SeStringParser.Parse(currentRaw);
                ulong? appliedSource = null;
                byte[]? appliedBytes = null;

                // Only a replacement made for this very string can apply: its text is the source.
                string? source = null;
                var fingerprint = contentMatched.Count > 0 ? FingerprintOf(currentRaw) : 0;
                foreach (var rep in contentMatched)
                {
                    if (rep.Fingerprint != fingerprint)
                    {
                        continue;
                    }

                    source ??= SeStringTreeTokenizer.TokenizeRawText(currentRaw);
                    if (SeStringParser.TryReplace(segments, source, rep.Target, out var newSegments, out var replaceReason))
                    {
                        segments = newSegments;
                        appliedSource = rep.Fingerprint;
                        break; // Only apply the first matching replacement per string.
                    }

                    if (replaceReason is "target token references do not match source"
                        or "target control references do not match source")
                    {
                        rejectedSources.TryAdd(rep.Fingerprint, replaceReason);
                    }

                    if (SeStringParser.TryReplaceTokenized(segments, source, rep.Target, out var tokenSegments, out _))
                    {
                        segments = tokenSegments;
                        appliedSource = rep.Fingerprint;
                        break;
                    }

                    if (SeStringTree.TryTranslate(currentRaw, source, rep.Target, out var runBytes, out _))
                    {
                        appliedBytes = runBytes;
                        appliedSource = rep.Fingerprint;
                        break;
                    }
                }

                newBytes = appliedBytes ?? SeStringParser.Serialize(segments, terminate: false);

                if (appliedSource is { } applied)
                {
                    if (RunPatchIsCoherent(currentRaw, newBytes))
                    {
                        matchedSources.Add(applied);
                    }
                    else
                    {
                        // Defense in depth (Duty Finder crash class): the flat-path patch desynced
                        // a 0xFF run; revert this string to its vanilla bytes and report a miss.
                        newBytes = currentRaw;
                        rejectedSources.TryAdd(applied, StaleRunLengthMissReason);
                    }
                }
            }
            else
            {
                newBytes = currentRaw;
            }

            remap[oldOffset] = (uint)newBlob.Length;
            newBlob.Write(newBytes);
            newBlob.WriteByte(0);
        }

        // Apply the Phase B remap to every non-field-targeted column, then write-at-offset for any
        // remaining empty column. Columns are visited in fixed-data offset order (deterministic).
        var appliedEmptyWrites = 0;
        foreach (var columnOffset in stringColumnOffsets)
        {
            if (columnOffset + 4 > fixedData.Length || fieldTargetedOffsets.Contains(columnOffset))
            {
                continue;
            }

            var oldOffset = BinaryPrimitives.ReadUInt32BigEndian(fixedData.AsSpan(columnOffset, 4));
            if (remap.TryGetValue(oldOffset, out var mapped))
            {
                BinaryPrimitives.WriteUInt32BigEndian(fixedData.AsSpan(columnOffset, 4), mapped);
            }

            if (emptyWrites.Count > 0 && ExdPage.NulTerminatedSpan(stringArea, (int)oldOffset).Length == 0)
            {
                var write = emptyWrites.Dequeue();
                var freshOffset = (uint)newBlob.Length;
                newBlob.Write(Encoding.UTF8.GetBytes(write.Target));
                newBlob.WriteByte(0);
                BinaryPrimitives.WriteUInt32BigEndian(fixedData.AsSpan(columnOffset, 4), freshOffset);
                appliedEmptyWrites++;
            }
        }

        var rowApplied = appliedFieldTargets + appliedEmptyWrites;
        foreach (var replacement in contentMatched)
        {
            if (matchedSources.Contains(replacement.Fingerprint))
            {
                rowApplied++;
            }
            else
            {
                missed.Add(new MissedReplacement(rowId, replacement.Field,
                    rejectedSources.GetValueOrDefault(replacement.Fingerprint)
                        ?? "source string not present in row string columns"));
            }
        }

        // Any empty-source replacements left unconsumed had no empty string column to write
        // into; report them as missed rather than silently dropping them.
        foreach (var leftover in emptyWrites)
        {
            missed.Add(new MissedReplacement(rowId, leftover.Field,
                "no empty string column available for write-at-offset"));
        }

        return (fixedData, newBlob.ToArray(), rowApplied);
    }

    /// <summary>Miss reason reported when a replacement targets a row id this page does not contain.
    /// It is a version difference, not a contaminated base, so the contamination guard ignores it.</summary>
    public const string AbsentRowMissReason = "row not present in this EXD page";

    /// <summary>Miss reason reported when the post-patch run-aware verification rejects a flat-path patch.</summary>
    public const string StaleRunLengthMissReason =
        "patched bytes failed run-aware verification (stale 0xFF run-length prefix risk); row reverted to vanilla";

    // Phase A wrapper: returns the patched bytes when the run-aware verification accepts them,
    // null (→ precise miss) otherwise, recording the stale-run-length reason for the miss report.
    private static byte[]? GuardRunIntegrity(
        byte[] vanilla,
        byte[] patched,
        StringReplacement rep,
        Dictionary<ulong, string> rejectedSources)
    {
        if (RunPatchIsCoherent(vanilla, patched))
        {
            return patched;
        }

        rejectedSources.TryAdd(rep.Fingerprint, StaleRunLengthMissReason);
        return null;
    }

    // Defense in depth for the stale run-length crash class (Duty Finder, Addon row 2513): the
    // flat SeStringParser paths replay opaque payload bytes verbatim, INCLUDING any embedded 0xFF
    // run-length prefix, so a literal change can desync the client's length-prefixed reader. After
    // patching a 0xFF-bearing string via a flat path, re-parse the patched bytes with the
    // run-aware tree and require that the result is structurally identical to the vanilla parse
    // (same payload tokens, order, run brackets and control bytes; only literals may differ) —
    // i.e. every run's declared length still delimits exactly its body. Fails safe: any parse
    // error or divergence rejects the patch and the row ships its vanilla bytes as a miss.
    private static bool RunPatchIsCoherent(byte[] vanilla, byte[] patched)
    {
        if (Array.IndexOf(vanilla, (byte)0xFF) < 0 || patched.AsSpan().SequenceEqual(vanilla))
        {
            return true;
        }

        try
        {
            var vanillaTokens = SeStringTreeTokenizer.TokenizeRawText(vanilla);
            var patchedTokens = SeStringTreeTokenizer.TokenizeRawText(patched);
            return SeStringCompatibilityValidator.Validate(vanillaTokens, patchedTokens).IsCompatible;
        }
        catch
        {
            return false;
        }
    }

    // ASCII text with no macro start byte: the parsers read it as a single literal and decode and
    // encode it without changing a byte. (0xFF runs and NUL are not ASCII or never reach here.)
    private static bool IsPlainAscii(ReadOnlySpan<byte> bytes)
        => Ascii.IsValid(bytes) && bytes.IndexOf((byte)0x02) < 0;

    // Plain ASCII with no '<' (which the tokenizer escapes) tokenizes to itself: its bytes are
    // already the UTF-8 of its source, so they are fingerprinted in place, without the tokenizer.
    private static bool IsOwnSource(ReadOnlySpan<byte> bytes)
        => IsPlainAscii(bytes) && bytes.IndexOf((byte)'<') < 0;

    /// <summary>
    /// Fingerprint of a raw string column as the corpus knows it: of its run-aware tokenized text.
    /// </summary>
    public static ulong FingerprintOf(byte[] raw)
        => IsOwnSource(raw)
            ? SourceFingerprint.Of(raw)
            : SourceFingerprint.Of(SeStringTreeTokenizer.TokenizeRawText(raw));

    // Shared raw NUL-terminated read: see ExdPage.ReadNulTerminatedBytes for the rationale.
    private static byte[] ReadNulTerminatedBytes(ReadOnlySpan<byte> area, int start)
        => ExdPage.ReadNulTerminatedBytes(area, start);
}
