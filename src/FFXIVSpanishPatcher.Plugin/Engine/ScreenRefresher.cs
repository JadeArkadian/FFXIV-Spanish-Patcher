using System.Diagnostics;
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
    bool ToOriginal, double ReadMs, double SwitchMs, double WriteMs,
    int Labels, int Exact, int Composed, int Ambiguous, int Unknown, int Names)
{
    public double TotalMs => ReadMs + SwitchMs + WriteMs;
}

/// <summary>Changes the language of the texts already drawn. It only works on a press, a release and while held.</summary>
// shortcut: object names, name plates, titles and the action tooltip are not refreshed; stage 4 adds them.
internal sealed unsafe class ScreenRefresher(GameHooks hooks)
{
    private const int TextInput = 7;

    private readonly record struct Node(nint Address, string Addon, byte[] Text, nint Pointer, bool Visible, bool Label, Lookups.Plan Plan);

    private sealed class Counterparts(GameHooks hooks, TextQuery query, bool toOriginal) : ICounterparts
    {
        public byte[]? Find(byte[] text, nint pointer, out bool ambiguous) => query.Find(text, pointer, out ambiguous);

        public byte[]? Paired(byte[] text) => hooks.Paired(text, toOriginal);

        public byte[]? Shaped(byte[] text) => hooks.Composed.FindByShape(text, toOriginal);

        public byte[]? StartingWith(byte[] prefix) => hooks.Game.OriginalStartingWith(prefix);

        public byte[]? FindInCapitals(byte[] text) => query.FindInCapitals(text);
    }

    // What each changed node said before, to put back exactly that on release.
    private readonly Dictionary<nint, (uint Shown, byte[] Before)> _changed = [];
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
        var module = (nint)AtkStage.Instance()->RaptureTextModule;
        var nodes = new List<Node>();
        var query = new TextQuery();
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
            var plan = Lookups.For(shown, pointer, source, sourcePointer, toOriginal);
            foreach (var (asked, at) in Lookups.Asked(plan))
            {
                query.Ask(asked, at);
            }

            nodes.Add(new Node(node, addon, shown, pointer, visible, label, plan));
        });
        var read = Stopwatch.GetTimestamp();

        hooks.Rows.Show(toOriginal, query);
        var switched = Stopwatch.GetTimestamp();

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

        const int names = 0;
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
            if (!toOriginal && _changed.TryGetValue(node.Address, out var saved) && saved.Shown == RowStore.Hash(node.Text))
            {
                other = saved.Before;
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
        return new ToggleReport(
            toOriginal, Ms(started, read), Ms(read, switched), Ms(switched, Stopwatch.GetTimestamp()),
            labels, exact, composed, ambiguous, unknown, names);
    }

    /// <summary>While the key is held, a window may write again a text it had cached: change it as on the press.</summary>
    public double KeepOriginal()
    {
        var started = Stopwatch.GetTimestamp();
        if (_held is { } held)
        {
            ForEachText((node, _, _) =>
            {
                var target = (AtkTextNode*)node;
                var text = Bytes(target->NodeText.StringPtr);
                if (text.Length == 0)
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

                if (other is not null)
                {
                    Write(target, text.ToArray(), other, remember: true, restore);
                }
            });
        }

        return Ms(started, Stopwatch.GetTimestamp());
    }

    private void Write(AtkTextNode* node, byte[] before, byte[] text, bool remember, byte[]? restore = null)
    {
        if (node->TextFlags.HasFlag(TextFlags.WordWrap))
        {
            text = Wrapping.WithoutSoftBreaks(text);
        }

        if (before.AsSpan().SequenceEqual(text.AsSpan(0, text.Length - 1)))
        {
            return;
        }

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


        if (remember)
        {
            _changed[(nint)node] = (RowStore.Hash(Bytes(node->NodeText.StringPtr)), [.. restore ?? before, 0]);
        }
    }

    /// <summary>Why the plugin no longer writes to a hand-written offset, or null.</summary>
    public string? LayoutFailure { get; private set; }

    private void LayoutChanged(string what)
        => LayoutFailure ??= $"Window memory is not shaped as expected ({what}), probably after a patch. Titles and tooltips are not refreshed.";

    private void RefreshTooltips()
    {
        if (LayoutFailure is not null)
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
            if (item->Flag2 > 1)
            {
                LayoutChanged($"ItemDetail refresh {item->Flag2:X}");
                return;
            }

            item->Flag2 = 1;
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
            // The chat log is one huge composed text per tab: out of this prototype's reach.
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

    private static double Ms(long from, long to) => Stopwatch.GetElapsedTime(from, to).TotalMilliseconds;
}
