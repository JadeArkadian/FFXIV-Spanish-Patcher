using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace FFXIVSpanishPatcher.Plugin.Engine;

/// <summary>What one press or release cost and how much of the screen it changed.</summary>
internal sealed record ToggleReport(
    bool ToOriginal, double TotalMs, int Labels, int Exact, int Composed, int Ambiguous, int Unknown, int Names);

/// <summary>Changes the language of the texts already drawn. It only works on a press, a release and while held.</summary>
internal sealed unsafe class ScreenRefresher(GameHooks hooks, INamePlateGui namePlates, IObjectTable objects)
{
    private const int TextInput = 7;
    private const string Talk = "Talk";

    private readonly record struct Node(nint Address, string Addon, byte[] Text, nint Pointer, bool Visible, bool Label, Lookups.Plan Plan);

    private sealed class Counterparts(GameHooks hooks, TextQuery query, bool toOriginal) : ICounterparts
    {
        public byte[]? Find(byte[] text, nint pointer, out bool ambiguous) => query.Find(text, pointer, out ambiguous);

        public byte[]? Paired(byte[] text) => hooks.Paired(text, toOriginal);

        public byte[]? Shaped(byte[] text) => hooks.Composed.FindByShape(text, toOriginal);

        public byte[]? StartingWith(byte[] prefix) => hooks.Game.OriginalStartingWith(prefix);

        public byte[]? FindInCapitals(byte[] text) => query.FindInCapitals(text);
    }

    // What each node whose original is known said before, to put back exactly that on release.
    private readonly Dictionary<nint, (uint Shown, byte[] Before)> _changed = [];
    // Nodes written in this pass: of the name plates, only these need measuring and baking again.
    private readonly HashSet<nint> _written = [];
    private TextQuery? _held;

    /// <summary>
    /// Nodes the press left as they were, such as a gear set the player named «Dark Knight»: the
    /// release leaves them too. shortcut: a window opened while held is not covered.
    /// </summary>
    private readonly Dictionary<nint, uint> _kept = [];

    public ToggleReport Toggle(bool toOriginal)
    {
        // Before any write: on release, the hook must not turn the restored texts back to the original.
        hooks.Held = null;
        var started = Stopwatch.GetTimestamp();
        // Null while the game starts or closes: there are no windows either.
        var stage = AtkStage.Instance();
        var module = stage == null ? 0 : (nint)stage->RaptureTextModule;
        var nodes = new List<Node>();
        var query = new TextQuery();
        var pages = Pages();
        ForEachText((node, addon, visible) =>
        {
            var text = Bytes(((AtkTextNode*)node)->NodeText.StringPtr);
            if (!HasLetters(text))
            {
                return;
            }

            var pointer = (nint)((AtkTextNode*)node)->OriginalTextPointer.Value;
            // A window may have replaced its label since it opened; the id counts only if it still shows it.
            var label = IsLabel((AtkTextNode*)node) && text.SequenceEqual(LabelOf(module, (AtkTextNode*)node));
            // What the node was given before wrapping or shortening it: for a cell, the cell itself.
            // Nodes set before the plugin loaded still have it at OriginalTextPointer, if not freed.
            var given = hooks.Given.For(node, text);
            var source = given?.Text;
            var sourcePointer = given?.Pointer ?? pointer;
            if (given is null && (Wrapping.Unwrap(text) is not null || text.EndsWith("..."u8)))
            {
                source = SafeMemory.Text((byte*)pointer);
            }

            if (source is not null && source.AsSpan().SequenceEqual(text))
            {
                source = null;
            }

            var shown = text.ToArray();
            var full = toOriginal && source is null && text.EndsWith("..."u8) ? FullText(addon, text[..^3]) : null;
            var plan = Lookups.For(shown, pointer, source, sourcePointer, toOriginal, addon == Talk ? pages?.Find(shown) : null, full);
            foreach (var (asked, at) in Lookups.Asked(plan))
            {
                query.Ask(asked, at, keep: toOriginal && hooks.UsuallyUnchanged(asked));
            }

            nodes.Add(new Node(node, addon, shown, pointer, visible, label, plan));
        });
        var named = NamesFromRows();
        hooks.Rows.Show(toOriginal, query);

        // Which sheets each window shows cells of, from its texts that only one sheet has: a node the
        // plugin wrote to points at its own copy, not at the cell. Labels do not count: every window
        // has them, all from the Addon sheet.
        var sheetsByWindow = new Dictionary<string, Dictionary<nint, int>>();
        foreach (var node in nodes)
        {
            if (!node.Label && query.OnlySheet(node.Text) is var sheet && sheet != 0)
            {
                var hits = sheetsByWindow.TryGetValue(node.Addon, out var found) ? found : sheetsByWindow[node.Addon] = [];
                hits[sheet] = hits.GetValueOrDefault(sheet) + 1;
            }
        }

        var names = Rename(named, toOriginal);
        var counterparts = new Counterparts(hooks, query, toOriginal);
        int labels = 0, exact = 0, composed = 0, ambiguous = 0, unknown = 0;
        if (toOriginal)
        {
            _kept.Clear();
        }

        foreach (var node in nodes)
        {
            if (!toOriginal && _kept.TryGetValue(node.Address, out var kept) && kept == RowStore.Hash(node.Text))
            {
                continue;
            }

            var target = (AtkTextNode*)node.Address;
            var isAmbiguous = false;
            var isComposed = false;
            byte[]? other = null;
            byte[]? restore = null;
            if (!toOriginal && ShowsOriginal(node.Address, node.Text, out var before))
            {
                other = before;
            }
            else if (node.Label)
            {
                other = [.. LabelOf(module, target), 0];
            }
            else if (query.SheetAt(node.Text, node.Pointer) == 0 && sheetsByWindow.TryGetValue(node.Addon, out var sheetHits)
                && query.FindBySheet(node.Text, sheetHits) is { } bySheet)
            {
                // A text several sheets share («Subida de nivel»: Leveling, Level Up), shown from a copy:
                // the sheet the window's other texts come from tells which.
                other = bySheet;
            }
            else if (Lookups.Choose(node.Plan, counterparts, out isAmbiguous) is { } choice)
            {
                (other, restore, isComposed) = (choice.Other, choice.Restore, choice.Composed);
                if (choice.Remember)
                {
                    hooks.Composed.Add(node.Text, other.AsSpan(0, other.Length - 1), composedIsOriginal: !toOriginal);
                }
            }

            if (other is not null)
            {
                if (node.Visible)
                {
                    _ = node.Label ? labels++ : isComposed ? composed++ : exact++;
                }

                Write(target, node.Text, other, remember: toOriginal, restore);
            }
            else if (toOriginal)
            {
                _kept[node.Address] = RowStore.Hash(node.Text);
            }

            if (other is null && node.Visible)
            {
                _ = isAmbiguous ? ambiguous++ : unknown++;
            }
        }

        _held = toOriginal ? query : null;
        hooks.Held = _held;
        if (!toOriginal)
        {
            _changed.Clear();
            _kept.Clear();
        }

        RefreshTooltips();
        RefreshTitles();
        MeasurePlates();
        _written.Clear();
        namePlates.RequestRedraw();
        return new ToggleReport(
            toOriginal, Stopwatch.GetElapsedTime(started).TotalMilliseconds, labels, exact, composed, ambiguous, unknown, names);
    }

    /// <summary>
    /// Objects whose name is the one the game builds from the rows. Taken before switching, so a name
    /// a player chose, or one another plugin set, is never touched.
    /// </summary>
    private List<(nint Object, uint NameId, uint Kind, byte[] Name)> NamesFromRows()
    {
        var found = new List<(nint, uint, uint, byte[])>();
        foreach (var item in objects)
        {
            var target = (GameObject*)item.Address;
            if (target == null || target->ObjectKind == FFXIVClientStructs.FFXIV.Client.Game.Object.ObjectKind.Pc)
            {
                continue;
            }

            // shortcut: falls back to BaseId when the object reports no name id; right for event NPCs, unverified for others.
            var nameId = target->GetNameId() is var id and not 0 ? id : target->BaseId;
            if (nameId == 0)
            {
                continue;
            }

            var kind = (uint)target->ObjectKind;
            var name = hooks.ObjectNameOf(nameId, kind);
            var current = MemoryMarshal.CreateReadOnlySpanFromNullTerminated(target->GetName().Value);
            if (name.Length > 0 && SameName(name, current))
            {
                found.Add(((nint)target, nameId, kind, name));
            }
        }

        return found;
    }

    /// <summary>Equal, or equal but for a lowercase ASCII first letter the object keeps.</summary>
    private static bool SameName(ReadOnlySpan<byte> built, ReadOnlySpan<byte> current)
        => built.Length == current.Length && built.Length > 0
            && (built[0] == current[0] || (IsLower(current[0]) && char.ToLowerInvariant((char)built[0]) == current[0]))
            && built[1..].SequenceEqual(current[1..]);

    private static bool IsLower(byte value) => value is >= (byte)'a' and <= (byte)'z';

    /// <summary>Gives each object the name the game now builds from the switched rows.</summary>
    private int Rename(List<(nint Object, uint NameId, uint Kind, byte[] Name)> named, bool toOriginal)
    {
        var renamed = 0;
        foreach (var (address, nameId, kind, _) in named)
        {
            var current = MemoryMarshal.CreateReadOnlySpanFromNullTerminated(((GameObject*)address)->GetName().Value).ToArray();
            var name = hooks.ObjectNameOf(nameId, kind);
            if (current.Length > 0 && name.Length > 0 && IsLower(current[0]))
            {
                name[0] = (byte)char.ToLowerInvariant((char)name[0]);
            }

            // The object keeps its name in a fixed 64-byte field.
            if (name.Length is > 0 and < 64 && !name.AsSpan().SequenceEqual(current))
            {
                // Talk and the target bar keep copies of the name: let them find the other one.
                hooks.Composed.Add(current, name, composedIsOriginal: !toOriginal);
                fixed (byte* text = (byte[])[.. name, 0])
                {
                    ((GameObject*)address)->SetName(text);
                }

                renamed++;
            }
        }

        return renamed;
    }

    /// <summary>
    /// A name plate builds a player's title from the Title row only when the cached title id changes.
    /// Forgetting the id makes the game build it again from the switched row.
    /// </summary>
    private void RefreshTitles()
    {
        var module = RaptureAtkModule.Instance();
        if (TitlesFailure is not null || module == null)
        {
            return;
        }

        if (GameCode.Fault("titles") || sizeof(RaptureAtkModule.NamePlateInfo) < GameCode.NamePlateTitleId + sizeof(ushort))
        {
            TitlesFailure = LayoutChanged("name plate size", "Titles");
            return;
        }

        // All of them before writing to any. A title id is a Title row, or already forgotten.
        foreach (ref var info in module->NamePlateInfoEntries)
        {
            if (TitleId(ref info) is var id and > GameCode.MaxTitleId and not GameCode.NoTitle)
            {
                TitlesFailure = LayoutChanged($"name plate title {id:X}", "Titles");
                return;
            }
        }

        foreach (ref var info in module->NamePlateInfoEntries)
        {
            TitleId(ref info) = GameCode.NoTitle;
            info.IsDirty = true;
        }
    }

    private static ref ushort TitleId(ref RaptureAtkModule.NamePlateInfo info)
        => ref Unsafe.As<byte, ushort>(ref Unsafe.AddByteOffset(ref Unsafe.As<RaptureAtkModule.NamePlateInfo, byte>(ref info), GameCode.NamePlateTitleId));

    private void MeasurePlates()
    {
        // A plate measures its text only when the game hands it a different one. This plugin already
        // wrote the new text into the node, so the game skips the plate and a longer name is cut to the
        // size measured for the old one. Measure and bake again as the game would, only the plates
        // written to: baking one again makes it flicker.
        var manager = RaptureAtkUnitManager.Instance();
        var plates = manager == null ? null : (AddonNamePlate*)manager->GetAddonByName("NamePlate");
        if (plates != null && plates->NamePlateObjectArray != null)
        {
            for (var i = 0; i < AddonNamePlate.NumNamePlateObjects; i++)
            {
                ref var plate = ref plates->NamePlateObjectArray[i];
                if (plate.NameText == null || !_written.Contains((nint)plate.NameText))
                {
                    continue;
                }

                ushort width, height;
                plate.NameText->GetTextDrawSize(&width, &height);
                plate.TextW = (short)(width / 2);
                plate.TextH = (short)(height / 2);
                plate.BakeData.IsBaked = false;
                plate.NeedsToBeBaked = true;
            }
        }
    }

    /// <summary>While the key is held, a window may write again a text it had cached: change it as on the press.</summary>
    public void KeepOriginal()
    {
        if (_held is not { } held)
        {
            return;
        }

        ForEachText((node, addon, visible) =>
        {
            var target = (AtkTextNode*)node;
            var text = Bytes(target->NodeText.StringPtr);

            // Its original may also be the Spanish of another cell: looked up again it would change twice.
            if (text.Length == 0 || ShowsOriginal(node, text, out _))
            {
                return;
            }

            var other = held.MayContain(RowStore.Hash(text)) ? held.Find(text, (nint)target->OriginalTextPointer.Value, out _) : null;
            other ??= hooks.Paired(text, toOriginal: true);

            // A wrapped text that came in while held: go by what the node was given.
            byte[]? restore = null;
            if (other is null && hooks.Given.For(node, text) is { } given && !given.Text.AsSpan().SequenceEqual(text)
                && (held.Find(given.Text, given.Pointer, out _) ?? hooks.Paired(given.Text, toOriginal: true)) is { } givenOther)
            {
                (other, restore) = (givenOther, given.Text);
            }

            // The dialogue went on to its next page.
            // shortcut: a dialogue that began while held has its pages in the original, and those after the release stay so.
            if (other is null && addon == Talk && Pages()?.Find(text) is { } page
                && (held.Find(page.Whole, 0, out _) ?? hooks.Paired(page.Whole, toOriginal: true)) is { } whole)
            {
                other = page.Back(whole);
            }

            if (other is not null)
            {
                Write(target, text.ToArray(), other, remember: true, restore);
            }
        });
    }

    /// <summary>
    /// The one text among a window's values that starts so. A list shortens a name before giving it to
    /// its node, and only the values keep it whole. Null when several differ.
    /// </summary>
    private static byte[]? FullText(string addon, ReadOnlySpan<byte> prefix)
    {
        var unit = RaptureAtkUnitManager.Instance()->GetAddonByName(addon);
        if (unit == null || unit->AtkValues == null)
        {
            return null;
        }

        byte[]? full = null;
        for (var i = 0; i < unit->AtkValuesCount; i++)
        {
            ref var value = ref unit->AtkValues[i];
            if (value.Type is not (AtkValueType.String or AtkValueType.ConstString or AtkValueType.ManagedString)
                || SafeMemory.Text((byte*)value.String.Value) is not { } text || !text.AsSpan().StartsWith(prefix))
            {
                continue;
            }

            if (full is not null && !full.AsSpan().SequenceEqual(text))
            {
                return null;
            }

            full = text;
        }

        return full;
    }

    private static TalkPages? Pages()
    {
        var manager = RaptureAtkUnitManager.Instance();
        return manager == null ? null : TalkPages.Read((AddonTalk*)manager->GetAddonByName(Talk));
    }

    /// <summary>Whether the node still shows the original this press gave it, and what it said before.</summary>
    private bool ShowsOriginal(nint node, ReadOnlySpan<byte> text, [NotNullWhen(true)] out byte[]? before)
    {
        before = _changed.TryGetValue(node, out var saved) && saved.Shown == RowStore.Hash(text) ? saved.Before : null;
        return before is not null;
    }

    private void Write(AtkTextNode* node, byte[] before, byte[] text, bool remember, byte[]? restore = null)
    {
        if (node->TextFlags.HasFlag(TextFlags.WordWrap))
        {
            text = Wrapping.WithoutSoftBreaks(text);
        }

        if (!before.AsSpan().SequenceEqual(text.AsSpan(0, text.Length - 1)))
        {
            // This overload leaves the node pointing at its own copy, so nothing dangles if the row goes away.
            GameHooks.OwnWrite = true;
            try
            {
                node->SetText((ReadOnlySpan<byte>)text);
            }
            finally
            {
                GameHooks.OwnWrite = false;
            }

            _written.Add((nint)node);
        }

        // Also when it already showed it, such as the label «Error»: nothing is left to look up.
        if (remember)
        {
            _changed[(nint)node] = (RowStore.Hash(Bytes(node->NodeText.StringPtr)), [.. restore ?? before, 0]);
        }
    }

    // Why the plugin no longer writes to each hand-written offset, or null.
    public string? TitlesFailure { get; private set; }

    public string? TooltipsFailure { get; private set; }

    private static string LayoutChanged(string what, string lost)
        => $"Window memory is not shaped as expected ({what}), probably after a patch. {lost} are not refreshed.";

    private void RefreshTooltips()
    {
        if (TooltipsFailure is not null)
        {
            return;
        }

        var agents = AgentModule.Instance();
        if (agents == null)
        {
            return;
        }

        var item = (AgentItemDetail*)agents->GetAgentByInternalId(AgentId.ItemDetail);
        if (item != null && item->IsAgentActive())
        {
            // A flag the agent clears once it has refreshed: 0 or 1, or the field moved.
            if (item->Flag2 > 1 || GameCode.Fault("tooltips"))
            {
                TooltipsFailure = LayoutChanged($"ItemDetail refresh {item->Flag2:X}", "Tooltips");
                return;
            }

            item->Flag2 = 1;
        }

        var action = agents->GetAgentByInternalId(AgentId.ActionDetail);
        if (action != null && action->IsAgentActive())
        {
            var refresh = (byte*)action + GameCode.ActionDetailRefresh;
            if (*refresh > 1 || GameCode.Fault("tooltips"))
            {
                TooltipsFailure = LayoutChanged($"ActionDetail refresh {*refresh:X}", "Tooltips");
                return;
            }

            *refresh = 1;
        }
    }

    private bool IsLabel(AtkTextNode* node) => node->TextId != 0 && node->SheetType < 2;

    private ReadOnlySpan<byte> LabelOf(nint module, AtkTextNode* node)
        => MemoryMarshal.CreateReadOnlySpanFromNullTerminated(hooks.Label(module, node->TextId, node->SheetType));

    private static void ForEachText(Action<nint, string, bool> visit)
    {
        var manager = RaptureAtkUnitManager.Instance();
        if (manager == null)
        {
            return;
        }

        ref var units = ref manager->AtkUnitManager.AllLoadedUnitsList;
        for (var i = 0; i < units.Count; i++)
        {
            var unit = units.Entries[i].Value;
            // The chat log is one huge composed text per tab: it does not switch.
            if (unit == null || !unit->IsVisible || !unit->IsReady || unit->NameString is var name && name.StartsWith("ChatLog", StringComparison.Ordinal))
            {
                continue;
            }

            Visit(&unit->UldManager, unit->NameString, visible: true, visit, depth: 0);
        }
    }

    private static void Visit(AtkUldManager* uld, string addon, bool visible, Action<nint, string, bool> visit, int depth)
    {
        if (depth > 12 || uld->NodeList == null)
        {
            return;
        }

        for (var i = 0; i < uld->NodeListCount; i++)
        {
            var node = uld->NodeList[i];
            if (node == null)
            {
                continue;
            }

            if (node->Type == NodeType.Text)
            {
                visit((nint)node, addon, visible && IsShown(node));
            }
            else if ((int)node->Type >= 1000)
            {
                var component = ((AtkComponentNode*)node)->Component;
                // Never touch what the player is typing.
                if (component != null && (int)component->GetComponentType() != TextInput)
                {
                    Visit(&component->UldManager, addon, visible && IsShown(node), visit, depth + 1);
                }
            }
        }
    }

    private static bool IsShown(AtkResNode* node)
    {
        for (; node != null; node = node->ParentNode)
        {
            if (!node->IsVisible())
            {
                return false;
            }
        }

        return true;
    }

    private static ReadOnlySpan<byte> Bytes(byte* text)
        => text == null ? default : MemoryMarshal.CreateReadOnlySpanFromNullTerminated(text);

    /// <summary>Letters of any script: a Japanese text has no a-z, and was skipped on release.</summary>
    internal static bool HasLetters(ReadOnlySpan<byte> text)
    {
        var other = false;
        foreach (var value in text)
        {
            if (value is (>= (byte)'a' and <= (byte)'z') or (>= (byte)'A' and <= (byte)'Z'))
            {
                return true;
            }

            other |= value >= 0x80;
        }

        // Payload bytes decode to replacement characters, which are no letters.
        return other && Encoding.UTF8.GetString(text).Any(char.IsLetter);
    }
}
