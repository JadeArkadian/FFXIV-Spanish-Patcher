using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using FFXIVSpanishPatcher.Pipeline;

namespace FFXIVSpanishPatcher.Plugin.Engine;

/// <summary>
/// The translated textures in the plugin's cache, read only: each one decompressed
/// when the game asks for it, never kept decompressed.
/// </summary>
internal sealed class SpanishTextures
{
    /// <summary>Bytes of a .tex header: format, width and height live in its first 16.</summary>
    private const int HeaderSize = 80;

    private readonly string _cacheDirectory;
    private readonly TextureCache _cache;
    private readonly ConcurrentDictionary<string, TextureManifestEntry> _entries;
    private readonly ConcurrentDictionary<string, Lazy<byte[]?>> _dictionaries = new(StringComparer.Ordinal);
    private readonly Func<string, byte[]?> _vanilla;
    private readonly ConcurrentDictionary<string, Lazy<bool>> _current = new(StringComparer.Ordinal);

    private volatile IReadOnlySet<string> _inactive = new HashSet<string>();

    /// <param name="vanilla">The game's own file at a path, or null when it has none.</param>
    /// <param name="emptied">The cache is being emptied: start with nothing instead of reading it.</param>
    public SpanishTextures(string cacheDirectory, Func<string, byte[]?> vanilla, bool emptied = false)
    {
        _vanilla = vanilla;
        _cacheDirectory = cacheDirectory;
        _cache = new TextureCache(cacheDirectory);
        _entries = new(StringComparer.Ordinal);
        if (emptied)
        {
            return;
        }

        try
        {
            foreach (var entry in _cache.Entries())
            {
                _entries[entry.Path] = entry;
            }
        }
        catch (Exception)
        {
            // Unreadable or half written: as if there were none.
        }
    }

    /// <summary>A texture a download just stored: used from now on, a changed one in place of the old.</summary>
    public void Add(TextureManifestEntry entry) => _entries[entry.Path] = entry;

    public int Count => _entries.Count;

    public bool Has(string gamePath) => _entries.ContainsKey(gamePath);

    /// <summary>Categories left in the original language.</summary>
    public IReadOnlySet<string> InactiveCategories => _inactive;

    public void SetInactiveCategories(IReadOnlySet<string> inactive) => _inactive = inactive;

    /// <summary>
    /// The .tex in Spanish; null when missing, unreadable, not a texture, or made for an original
    /// a patch has changed since.
    /// </summary>
    public byte[]? Read(string gamePath)
    {
        if (!_entries.TryGetValue(gamePath, out var entry) || !IsCurrent(entry))
        {
            return null;
        }

        try
        {
            byte[]? dictionary = null;
            if (entry.Dictionary is { } name)
            {
                // A cache opened now: a download may have stored the dictionary after this one was.
                // A failed read is not remembered: the next texture tries again.
                dictionary = _dictionaries.GetOrAdd(name, _ => new Lazy<byte[]?>(
                    () => new TextureCache(_cacheDirectory).ReadDictionary(entry), LazyThreadSafetyMode.PublicationOnly)).Value;
            }

            var tex = _cache.Read(entry, dictionary);
            if (HasAllPixels(tex))
            {
                return tex;
            }

            _entries.TryRemove(gamePath, out _);
            return null;
        }
        catch (Exception)
        {
            _entries.TryRemove(gamePath, out _);
            return null;
        }
    }

    /// <summary>Checks every original ahead, so loading an icon rarely has to read one.</summary>
    public void CheckAll(CancellationToken cancellation)
    {
        foreach (var entry in _entries.Values)
        {
            if (cancellation.IsCancellationRequested)
            {
                return;
            }

            IsCurrent(entry);
        }
    }

    /// <summary>Translations whose original a patch has changed: they stay in English.</summary>
    public int Outdated => _current.Count(c => c.Value.IsValueCreated && !c.Value.Value);

    /// <summary>True when the game's texture is still the one the translation was made for; checked once per path.</summary>
    public bool IsCurrent(TextureManifestEntry entry) => _current.GetOrAdd(entry.Path + "|" + entry.VanillaSha256, _ => new Lazy<bool>(() =>
    {
        try
        {
            return _vanilla(entry.Path) is { } original && Convert.ToHexStringLower(SHA256.HashData(original)) == entry.VanillaSha256;
        }
        catch (Exception)
        {
            return false;
        }
    })).Value;

    /// <summary>
    /// Same width, height, depth, mip count and array size in two .tex headers, and pixel data of
    /// the same size: the same format, or two block formats with blocks of the same size (a texture
    /// exported as BC7 over a BC3 original).
    /// </summary>
    public static bool SameShape(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b)
    {
        if (a.Length < 16 || b.Length < 16 || !a[8..16].SequenceEqual(b[8..16]))
        {
            return false;
        }

        return SameBlocks(Format(a), Format(b));
    }

    /// <summary>The same format, or two block formats whose blocks have the same size.</summary>
    public static bool SameBlocks(uint a, uint b) => a == b || BlockBytes(a) is > 0 and var size && size == BlockBytes(b);

    public static uint Format(ReadOnlySpan<byte> tex) => BinaryPrimitives.ReadUInt32LittleEndian(tex[4..]);

    /// <summary>Bytes per 4×4 block of a block-compressed .tex format; 0 for any other.</summary>
    private static int BlockBytes(uint format) => format switch
    {
        0x3420 or 0x6120 => 8,                    // BC1, BC4
        0x3430 or 0x3431 or 0x6230 or 0x6432 => 16, // BC2, BC3, BC5, BC7
        _ => 0,
    };

    /// <summary>True when a .tex header uses a known FFXIV format and holds every pixel its header promises.</summary>
    internal static bool HasAllPixels(ReadOnlySpan<byte> tex)
    {
        if (tex.Length < HeaderSize)
        {
            return false;
        }

        var format = Format(tex);
        var block = BlockBytes(format);
        var uncompressedBpp = block > 0 ? 0 : format switch
        {
            0x1130 or 0x1131 => 8,  // L8, A8
            0x1440 or 0x1441 => 16, // B4G4R4A4, B5G5R5A1
            0x1450 or 0x1451 => 32, // B8G8R8A8, B8G8R8X8
            _ => 0,
        };
        if (block == 0 && uncompressedBpp == 0)
        {
            return false;
        }

        long width = BinaryPrimitives.ReadUInt16LittleEndian(tex[8..]);
        long height = BinaryPrimitives.ReadUInt16LittleEndian(tex[10..]);
        var mipCount = (int)tex[14];
        if (width is <= 0 or > 16384 || height is <= 0 or > 16384 || mipCount > 14)
        {
            return false;
        }

        long pixels = 0;
        for (var mip = 0; mip < Math.Max(mipCount, 1); mip++)
        {
            pixels += block > 0
                ? (width + 3) / 4 * ((height + 3) / 4) * block
                : width * height * uncompressedBpp / 8;
            (width, height) = (Math.Max(width / 2, 1), Math.Max(height / 2, 1));
        }

        var start = BinaryPrimitives.ReadUInt32LittleEndian(tex[0x1C..]);
        return start >= HeaderSize && start + pixels <= tex.Length;
    }

    /// <summary>Where the pixels start in a .tex: the first of its surface offsets.</summary>
    public static int DataOffset(ReadOnlySpan<byte> tex) => (int)BinaryPrimitives.ReadUInt32LittleEndian(tex[0x1C..]);
}
