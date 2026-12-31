using FFXIVSpanishPatcher.Pipeline;
using XivSpanish.GameData;
using XivSpanish.Translation;
using Xunit;

namespace FFXIVSpanishPatcher.Tests;

public sealed class BroadcastPlannerTests
{
    // Run-aware corpus tokenization of Addon row 111 ("Return to ...Aetheryte...?").
    private const string PayloadSource =
        "Return to <EnNoun><Run>PlaceName<RunEnd><Run#2><Sheet><Run#3>Aetheryte<RunEnd#2><Raw><Raw#2>\t<MacroEnd><RunEnd#3><Raw#3><MacroEnd#2>?";

    private const string PayloadTarget =
        "¿Volver a <EnNoun><Run>PlaceName<RunEnd><Run#2><Sheet><Run#3>Aetheryte<RunEnd#2><Raw><Raw#2>\t<MacroEnd><RunEnd#3><Raw#3><MacroEnd#2>?";

    [Fact]
    public void PlanPayloadSiblings_BroadcastsToByteIdenticalDuplicate()
    {
        // Row 111 is the translated representative; row 196 is its byte-identical twin (same
        // RawHash) that the corpus dedup collapsed away, so it is absent from the manifest and
        // would otherwise ship in vanilla English.
        var columns = new[]
        {
            new BroadcastColumn(111, "Text", PayloadSource, HasPayload: true, RawHash: "RAW-A"),
            new BroadcastColumn(196, "Text", PayloadSource, HasPayload: true, RawHash: "RAW-A"),
        };

        var decisions = BroadcastPlanner.PlanPayloadSiblings(
            columns,
            new Dictionary<uint, IReadOnlyList<StringReplacement>>
            {
                [111] = [new StringReplacement(PayloadSource, PayloadTarget, "Text")],
            });

        var decision = Assert.Single(decisions);
        Assert.Equal(196u, decision.RowId);
        // The representative's reviewed replacement is reused as it is.
        Assert.Equal(SourceFingerprint.Of(PayloadSource), decision.Replacement.Fingerprint);
        Assert.Equal(PayloadTarget, decision.Replacement.Target);
        Assert.Equal("Text", decision.Replacement.Field);
    }

    [Fact]
    public void PlanPayloadSiblings_PermutedLabels_FindTheSourceInAnotherColumnOfTheRow()
    {
        // The row's text sits under another label than the corpus gave it: the labelled column
        // still identifies the duplicate, and the target is validated against the real source.
        var columns = new[]
        {
            new BroadcastColumn(111, "Text", "Other<NewLine>text", HasPayload: true, RawHash: "RAW-A"),
            new BroadcastColumn(111, "Help", PayloadSource, HasPayload: true, RawHash: "RAW-H"),
            new BroadcastColumn(196, "Text", "Other<NewLine>text", HasPayload: true, RawHash: "RAW-A"),
        };

        var decisions = BroadcastPlanner.PlanPayloadSiblings(
            columns,
            new Dictionary<uint, IReadOnlyList<StringReplacement>>
            {
                [111] = [new StringReplacement(PayloadSource, PayloadTarget, "Text")],
            });

        Assert.Equal(196u, Assert.Single(decisions).RowId);
    }

    [Fact]
    public void PlanPayloadSiblings_ALabelThePageDoesNotKnow_IsFoundByItsText()
    {
        // The corpus calls the column "Column2"; the game data calls it "Objective" (Fate 1538).
        var columns = new[]
        {
            new BroadcastColumn(1538, "Objective", PayloadSource, HasPayload: true, RawHash: "RAW-A"),
            new BroadcastColumn(1538, "Description", "Other<NewLine>text", HasPayload: true, RawHash: "RAW-D"),
            new BroadcastColumn(1539, "Objective", PayloadSource, HasPayload: true, RawHash: "RAW-A"),
            new BroadcastColumn(1539, "Description", "Other<NewLine>text", HasPayload: true, RawHash: "RAW-D"),
        };

        var decisions = BroadcastPlanner.PlanPayloadSiblings(
            columns,
            new Dictionary<uint, IReadOnlyList<StringReplacement>>
            {
                [1538] = [new StringReplacement(PayloadSource, PayloadTarget, "Column2")],
            });

        // Only the twin, and only its column with that text: not row 1538 again, nor Description.
        var decision = Assert.Single(decisions);
        Assert.Equal(1539u, decision.RowId);
        Assert.Equal(PayloadTarget, decision.Replacement.Target);
    }

    [Fact]
    public void PlanPayloadSiblings_DoesNotBroadcast_WhenTheSourceIsNotInTheRow()
    {
        // The game no longer has the text this target translates: nothing to vouch for it.
        var columns = new[]
        {
            new BroadcastColumn(111, "Text", "Changed<NewLine>text", HasPayload: true, RawHash: "RAW-A"),
            new BroadcastColumn(196, "Text", "Changed<NewLine>text", HasPayload: true, RawHash: "RAW-A"),
        };

        var decisions = BroadcastPlanner.PlanPayloadSiblings(
            columns,
            new Dictionary<uint, IReadOnlyList<StringReplacement>>
            {
                [111] = [new StringReplacement(PayloadSource, PayloadTarget, "Text")],
            });

        Assert.Empty(decisions);
    }

    [Fact]
    public void PlanPayloadSiblings_DoesNotBroadcast_WhenRawBytesDiffer()
    {
        var columns = new[]
        {
            new BroadcastColumn(111, "Text", PayloadSource, HasPayload: true, RawHash: "RAW-A"),
            new BroadcastColumn(196, "Text", PayloadSource, HasPayload: true, RawHash: "RAW-B"),
        };

        var decisions = BroadcastPlanner.PlanPayloadSiblings(
            columns,
            new Dictionary<uint, IReadOnlyList<StringReplacement>>
            {
                [111] = [new StringReplacement(PayloadSource, PayloadTarget, "Text")],
            });

        Assert.Empty(decisions);
    }

    [Fact]
    public void PlanPayloadSiblings_SkipsRepresentativeRowItself()
    {
        var columns = new[]
        {
            new BroadcastColumn(111, "Text", PayloadSource, HasPayload: true, RawHash: "RAW-A"),
        };

        var decisions = BroadcastPlanner.PlanPayloadSiblings(
            columns,
            new Dictionary<uint, IReadOnlyList<StringReplacement>>
            {
                [111] = [new StringReplacement(PayloadSource, PayloadTarget, "Text")],
            });

        Assert.Empty(decisions);
    }

    [Fact]
    public void PlanPayloadSiblings_SkipsWhenTargetNotSeStringCompatible()
    {
        // A target that drops the payload structure must never be broadcast onto a duplicate.
        const string brokenTarget = "Volver al aeterito?";
        var columns = new[]
        {
            new BroadcastColumn(111, "Text", PayloadSource, HasPayload: true, RawHash: "RAW-A"),
            new BroadcastColumn(196, "Text", PayloadSource, HasPayload: true, RawHash: "RAW-A"),
        };

        var decisions = BroadcastPlanner.PlanPayloadSiblings(
            columns,
            new Dictionary<uint, IReadOnlyList<StringReplacement>>
            {
                [111] = [new StringReplacement(PayloadSource, brokenTarget, "Text")],
            });

        Assert.Empty(decisions);
    }

    [Fact]
    public void PlanPayloadSiblings_DisablesBroadcast_WhenByteIdenticalRowsDisagreeOnTarget()
    {
        // Two explicitly-translated rows share field + raw bytes but map to different targets:
        // the broadcast for that signature is ambiguous and must be disabled entirely.
        var columns = new[]
        {
            new BroadcastColumn(111, "Text", PayloadSource, HasPayload: true, RawHash: "RAW-A"),
            new BroadcastColumn(120, "Text", PayloadSource, HasPayload: true, RawHash: "RAW-A"),
            new BroadcastColumn(196, "Text", PayloadSource, HasPayload: true, RawHash: "RAW-A"),
        };

        var decisions = BroadcastPlanner.PlanPayloadSiblings(
            columns,
            new Dictionary<uint, IReadOnlyList<StringReplacement>>
            {
                [111] = [new StringReplacement(PayloadSource, PayloadTarget, "Text")],
                [120] = [new StringReplacement(PayloadSource, PayloadTarget + " ", "Text")],
            });

        Assert.Empty(decisions);
    }

    [Fact]
    public void Decide_ReturnsNull_ForPayloadColumns()
    {
        // Payload columns are owned by PlanPayloadSiblings; the sheet-wide catalog never
        // broadcasts them.
        var catalog = new BroadcastCatalog();
        catalog.Add("Item", "Description", PayloadSource, PayloadTarget);
        var column = new BroadcastColumn(5730, "Description", PayloadSource, HasPayload: true, RawHash: "RAW-A");

        var decision = BroadcastPlanner.Decide(catalog, "Item", column);

        Assert.Null(decision);
    }

    [Fact]
    public void Decide_KeepsAnyFieldFallbackForPlainTextRows()
    {
        var catalog = new BroadcastCatalog();
        catalog.Add("Addon", string.Empty, "Healing Magic Potency", "Potencia de magia curativa");
        var column = new BroadcastColumn(3256, "Text", "Healing Magic Potency", HasPayload: false, RawHash: "RAW-A");

        var decision = BroadcastPlanner.Decide(catalog, "Addon", column);

        Assert.NotNull(decision);
        Assert.Null(decision!.ReplacementField);
        Assert.Equal("Potencia de magia curativa", decision.Target);
    }

    [Fact]
    public void Decide_IgnoresATargetTheGateRejects()
    {
        // A row the gate leaves out must not make its source ambiguous nor hide the fallback.
        const string unsafeTarget = "<Gender>Guerrera<GenderElse>Guerrero";
        Assert.NotNull(ManifestSeStringGate.Check("Warrior of Light", unsafeTarget));
        var column = new BroadcastColumn(100, "Title", "Warrior of Light", HasPayload: false, RawHash: string.Empty);

        var twoTargets = new BroadcastCatalog();
        twoTargets.Add("ENpcResident", "Title", "Warrior of Light", unsafeTarget);
        twoTargets.Add("ENpcResident", "Title", "Warrior of Light", "Guerrero de la Luz");
        Assert.Equal("Guerrero de la Luz", BroadcastPlanner.Decide(twoTargets, "ENpcResident", column)?.Target);

        var fallback = new BroadcastCatalog();
        fallback.Add("ENpcResident", "Title", "Warrior of Light", unsafeTarget);
        fallback.Add("ENpcResident", string.Empty, "Warrior of Light", "Guerrero de la Luz");
        Assert.Equal("Guerrero de la Luz", BroadcastPlanner.Decide(fallback, "ENpcResident", column)?.Target);

        var onlyUnsafe = new BroadcastCatalog();
        onlyUnsafe.Add("ENpcResident", "Title", "Warrior of Light", unsafeTarget);
        Assert.Null(BroadcastPlanner.Decide(onlyUnsafe, "ENpcResident", column));
    }

    [Fact]
    public void Decide_BlocksAmbiguousSources()
    {
        var catalog = new BroadcastCatalog();
        catalog.Add("ENpcResident", "Title", "Gatekeep", "Guarda");
        catalog.Add("ENpcResident", "Title", "Gatekeep", "Portero");
        var column = new BroadcastColumn(100, "Title", "Gatekeep", HasPayload: false, RawHash: "RAW-A");

        var decision = BroadcastPlanner.Decide(catalog, "ENpcResident", column);

        Assert.Null(decision);
    }

    [Fact]
    public void FieldAlias_AddsItemNameFromSameRowSingular_WhenVanillaTextMatches()
    {
        var decisions = FieldAliasPlanner.Decide(
            "Item",
            [
                new BroadcastColumn(9553, "Singular", "Shiva's Diamond Bow", HasPayload: false, RawHash: "RAW-A"),
                new BroadcastColumn(9553, "Name", "Shiva's Diamond Bow", HasPayload: false, RawHash: "RAW-A"),
            ],
            new Dictionary<uint, IReadOnlyList<StringReplacement>>
            {
                [9553] = [new StringReplacement("Shiva's Diamond Bow", "Arco de diamante de Shiva", "Singular")],
            });

        var decision = Assert.Single(decisions);
        Assert.Equal(9553u, decision.RowId);
        Assert.Equal(SourceFingerprint.Of("Shiva's Diamond Bow"), decision.Fingerprint);
        Assert.Equal("Arco de diamante de Shiva", decision.Target);
        Assert.Equal("Name", decision.ReplacementField);
    }

    [Fact]
    public void FieldAlias_LeavesExplicitItemNameReplacementAlone()
    {
        var decisions = FieldAliasPlanner.Decide(
            "Item",
            [
                new BroadcastColumn(9553, "Singular", "Shiva's Diamond Bow", HasPayload: false, RawHash: "RAW-A"),
                new BroadcastColumn(9553, "Name", "Shiva's Diamond Bow", HasPayload: false, RawHash: "RAW-A"),
            ],
            new Dictionary<uint, IReadOnlyList<StringReplacement>>
            {
                [9553] =
                [
                    new StringReplacement("Shiva's Diamond Bow", "Arco de diamante de Shiva", "Singular"),
                    new StringReplacement("Shiva's Diamond Bow", "Arco diamantino de Shiva", "Name"),
                ],
            });

        Assert.Empty(decisions);
    }

    [Fact]
    public void FieldAlias_DoesNotCrossWhenItemNameDiffers()
    {
        var decisions = FieldAliasPlanner.Decide(
            "Item",
            [
                new BroadcastColumn(9553, "Singular", "Shiva's Diamond Bow", HasPayload: false, RawHash: "RAW-A"),
                new BroadcastColumn(9553, "Name", "Different Display Name", HasPayload: false, RawHash: "RAW-B"),
            ],
            new Dictionary<uint, IReadOnlyList<StringReplacement>>
            {
                [9553] = [new StringReplacement("Shiva's Diamond Bow", "Arco de diamante de Shiva", "Singular")],
            });

        Assert.Empty(decisions);
    }

    [Fact]
    public void FieldAlias_IsCaseSensitive()
    {
        var decisions = FieldAliasPlanner.Decide(
            "Item",
            [
                new BroadcastColumn(3418, "Singular", "Thormoen's subligar", HasPayload: false, RawHash: "RAW-A"),
                new BroadcastColumn(3418, "Name", "Thormoen's Subligar", HasPayload: false, RawHash: "RAW-B"),
            ],
            new Dictionary<uint, IReadOnlyList<StringReplacement>>
            {
                [3418] = [new StringReplacement("Thormoen's subligar", "subligáculo de Thormoen", "Singular")],
            });

        Assert.Empty(decisions);
    }

    [Fact]
    public void FieldAlias_DoesNotApplyToPayloadColumns()
    {
        var decisions = FieldAliasPlanner.Decide(
            "Item",
            [
                new BroadcastColumn(5729, "Singular", "Plain<NewLine>Payload", HasPayload: true, RawHash: "RAW-A"),
                new BroadcastColumn(5729, "Name", "Plain<NewLine>Payload", HasPayload: true, RawHash: "RAW-A"),
            ],
            new Dictionary<uint, IReadOnlyList<StringReplacement>>
            {
                [5729] = [new StringReplacement("Plain<NewLine>Payload", "Plano<NewLine>Payload", "Singular")],
            });

        Assert.Empty(decisions);
    }

    [Fact]
    public void PlanPayloadSiblings_TakesATwinFromAnotherPageOfTheSheet()
    {
        // Row 111 is translated on another page; this page only has its twin, row 3196.
        var sheet = new PayloadSignatureCatalog();
        sheet.Record(
            [new BroadcastColumn(111, "Text", PayloadSource, HasPayload: true, RawHash: "RAW-A")],
            new Dictionary<uint, IReadOnlyList<StringReplacement>>
            {
                [111] = [new StringReplacement(PayloadSource, PayloadTarget, "Text")],
            });

        var decisions = BroadcastPlanner.PlanPayloadSiblings(
            [new BroadcastColumn(3196, "Text", PayloadSource, HasPayload: true, RawHash: "RAW-A")],
            new Dictionary<uint, IReadOnlyList<StringReplacement>>(),
            sheet);

        var decision = Assert.Single(decisions);
        Assert.Equal(3196u, decision.RowId);
        Assert.Equal(PayloadTarget, decision.Replacement.Target);
    }

    [Fact]
    public void PlanPayloadSiblings_ATwinOnThePageWins_OverTheSheet()
    {
        // The page decides on its own exactly as before: the sheet is only asked for a signature
        // the page lacks, even when another page translated the same bytes another way.
        // Another reviewed translation of the same bytes; the trailing space is enough to differ.
        const string otherTarget = PayloadTarget + " ";
        var sheet = new PayloadSignatureCatalog();
        sheet.Record(
            [new BroadcastColumn(5111, "Text", PayloadSource, HasPayload: true, RawHash: "RAW-A")],
            new Dictionary<uint, IReadOnlyList<StringReplacement>>
            {
                [5111] = [new StringReplacement(PayloadSource, otherTarget, "Text")],
            });

        var decisions = BroadcastPlanner.PlanPayloadSiblings(
            [
                new BroadcastColumn(111, "Text", PayloadSource, HasPayload: true, RawHash: "RAW-A"),
                new BroadcastColumn(196, "Text", PayloadSource, HasPayload: true, RawHash: "RAW-A"),
            ],
            new Dictionary<uint, IReadOnlyList<StringReplacement>>
            {
                [111] = [new StringReplacement(PayloadSource, PayloadTarget, "Text")],
            },
            sheet);

        var decision = Assert.Single(decisions);
        Assert.Equal(196u, decision.RowId);
        Assert.Equal(PayloadTarget, decision.Replacement.Target);
    }

    [Fact]
    public void PayloadSignatureCatalog_DisablesASignatureThePagesTranslateDifferently()
    {
        // Another reviewed translation of the same bytes; the trailing space is enough to differ.
        const string otherTarget = PayloadTarget + " ";
        var sheet = new PayloadSignatureCatalog();
        foreach (var (row, target) in new[] { (111u, PayloadTarget), (5111u, otherTarget) })
        {
            sheet.Record(
                [new BroadcastColumn(row, "Text", PayloadSource, HasPayload: true, RawHash: "RAW-A")],
                new Dictionary<uint, IReadOnlyList<StringReplacement>>
                {
                    [row] = [new StringReplacement(PayloadSource, target, "Text")],
                });
        }

        var decisions = BroadcastPlanner.PlanPayloadSiblings(
            [new BroadcastColumn(3196, "Text", PayloadSource, HasPayload: true, RawHash: "RAW-A")],
            new Dictionary<uint, IReadOnlyList<StringReplacement>>(),
            sheet);

        Assert.Empty(decisions);
    }

    [Fact]
    public void PayloadSignatureCatalog_NeverRecordsATargetThatBreaksThePayload()
    {
        var sheet = new PayloadSignatureCatalog();
        sheet.Record(
            [new BroadcastColumn(111, "Text", PayloadSource, HasPayload: true, RawHash: "RAW-A")],
            new Dictionary<uint, IReadOnlyList<StringReplacement>>
            {
                [111] = [new StringReplacement(PayloadSource, "Volver al aeterito?", "Text")],
            });

        var decisions = BroadcastPlanner.PlanPayloadSiblings(
            [new BroadcastColumn(3196, "Text", PayloadSource, HasPayload: true, RawHash: "RAW-A")],
            new Dictionary<uint, IReadOnlyList<StringReplacement>>(),
            sheet);

        Assert.Empty(decisions);
    }

    [Fact]
    public void PlanPayloadSiblings_FromTheSheet_StillSkipsARowListedForThatField()
    {
        var sheet = new PayloadSignatureCatalog();
        sheet.Record(
            [new BroadcastColumn(111, "Text", PayloadSource, HasPayload: true, RawHash: "RAW-A")],
            new Dictionary<uint, IReadOnlyList<StringReplacement>>
            {
                [111] = [new StringReplacement(PayloadSource, PayloadTarget, "Text")],
            });

        var decisions = BroadcastPlanner.PlanPayloadSiblings(
            [new BroadcastColumn(3196, "Text", PayloadSource, HasPayload: true, RawHash: "RAW-A")],
            new Dictionary<uint, IReadOnlyList<StringReplacement>>
            {
                [3196] = [new StringReplacement("something else", "otra cosa", "Text")],
            },
            sheet);

        Assert.Empty(decisions);
    }

    private static BroadcastColumn Plain(uint row, string field, string text)
        => new(row, field, text, HasPayload: false, RawHash: "RAW-" + text);

    [Fact]
    public void Decide_FillsAnotherFieldOfTheSheet_WhenTheSourceHasOneTarget()
    {
        // Mount 26: Singular is translated; Plural holds the same text and has no entry of its own.
        var catalog = new BroadcastCatalog();
        catalog.Add("Mount", "Singular", "cavalry elbst", "elbst de caballería");

        var decision = BroadcastPlanner.Decide(catalog, "Mount", Plain(26, "Plural", "cavalry elbst"));

        Assert.Equal("elbst de caballería", decision?.Target);
        Assert.Equal("Plural", decision?.ReplacementField);
    }

    [Fact]
    public void Decide_FillsEventItemName_WhenItHoldsTheSameTextAsSingular()
    {
        // EventItem 2000102: Name (what the game shows) equals Singular, so the corpus lists only
        // Singular and Plural. Up to v0.6.5 Name stayed in English ("Stone of Courage").
        var catalog = new BroadcastCatalog();
        catalog.Add("EventItem", "Singular", "Stone of Courage", "Piedra del Valor");
        catalog.Add("EventItem", "Plural", "Stones of Courage", "Piedras del Valor");

        var decision = BroadcastPlanner.Decide(catalog, "EventItem", Plain(2000102, "Name", "Stone of Courage"));

        Assert.Equal("Piedra del Valor", decision?.Target);
        Assert.Equal("Name", decision?.ReplacementField);
    }

    [Fact]
    public void Decide_DoesNotFillAnotherField_WhenFieldsDisagree()
    {
        var catalog = new BroadcastCatalog();
        catalog.Add("Mount", "Singular", "elbst", "elbst");
        catalog.Add("Mount", "Name", "elbst", "Elbst");

        Assert.Null(BroadcastPlanner.Decide(catalog, "Mount", Plain(26, "Plural", "elbst")));
    }

    [Fact]
    public void Decide_DoesNotFillAColumnTheCorpusListsWithoutApproving()
    {
        var catalog = new BroadcastCatalog();
        catalog.Add("MKDSupportJob", "Name", "Knight", "Caballero");
        catalog.AddNotPackaged(new TranslationEntry
        {
            Source = "Knight",
            Status = "rejected",
            SourceKey = new TranslationSourceKey { Sheet = "MKDSupportJob", RowId = 1, Field = "NameEnglish" },
        });

        Assert.Null(BroadcastPlanner.Decide(catalog, "MKDSupportJob", Plain(1, "NameEnglish", "Knight")));
        Assert.Equal("Caballero", BroadcastPlanner.Decide(catalog, "MKDSupportJob", Plain(1, "Other", "Knight"))?.Target);
    }

    [Fact]
    public void PlanPayloadSiblings_AReplacementForAnotherFieldDoesNotBlockTheRow()
    {
        var columns = new[]
        {
            new BroadcastColumn(111, "Text", PayloadSource, HasPayload: true, RawHash: "RAW-A"),
            new BroadcastColumn(196, "Text", PayloadSource, HasPayload: true, RawHash: "RAW-A"),
        };

        var decisions = BroadcastPlanner.PlanPayloadSiblings(
            columns,
            new Dictionary<uint, IReadOnlyList<StringReplacement>>
            {
                [111] = [new StringReplacement(PayloadSource, PayloadTarget, "Text")],
                [196] = [new StringReplacement("Name", "Nombre", "Name")],
            });

        Assert.Equal(196u, Assert.Single(decisions).RowId);
    }
}
