using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace FFXIVSpanishPatcher.Plugin.Engine;

/// <summary>
/// The dialogue window (Talk) splits a text that does not fit into pages and gives its node one at a
/// time: a page is no cell, so its counterpart is the same stretch of the whole text's.
/// </summary>
/// <param name="Whole">The text before the split, as the game gave it to the window.</param>
/// <param name="Pages">The pages in order, with the line breaks the window inserted.</param>
internal sealed unsafe record TalkPages(byte[] Whole, IReadOnlyList<byte[]> Pages)
{
    private const int MaxPages = 5;

    /// <summary>What the window holds now, or null when its text fits in one page or it is not shaped as expected.</summary>
    public static TalkPages? Read(AddonTalk* talk)
    {
        if (talk == null || GameCode.Fault("talk") || sizeof(AddonTalk) < GameCode.TalkPages + (MaxPages * sizeof(Utf8String))
            || SafeMemory.Text(((Utf8String*)((byte*)talk + GameCode.TalkText))->StringPtr) is not { Length: > 0 } whole)
        {
            return null;
        }

        var pages = new List<byte[]>();
        for (var i = 0; i < MaxPages; i++)
        {
            // The game empties the pages a text does not need.
            if (SafeMemory.Text(((Utf8String*)((byte*)talk + GameCode.TalkPages) + i)->StringPtr) is not { Length: > 0 } page)
            {
                break;
            }

            pages.Add(page);
        }

        return pages.Count > 1 ? new TalkPages(whole, pages) : null;
    }

    /// <summary>How to look <paramref name="shown"/> up through the whole text, or null when it is none of the pages.</summary>
    public Lookups.Page? Find(ReadOnlySpan<byte> shown)
    {
        for (var i = 0; i < Pages.Count; i++)
        {
            if (shown.SequenceEqual(Pages[i]))
            {
                var page = i;
                return new Lookups.Page(Whole, other => Wrapping.Page(other, Pages, page));
            }
        }

        return null;
    }
}
