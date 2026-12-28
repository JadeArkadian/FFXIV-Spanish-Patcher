using System.Buffers.Binary;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Graphics.Kernel;
using FFXIVClientStructs.FFXIV.Client.System.Resource.Handle;
using FFXIVSpanishPatcher.Pipeline;

namespace FFXIVSpanishPatcher.Plugin.Engine;

/// <summary>
/// Icons translated as the game loads them. The game reads its own file, creates the texture with
/// its own settings and fills it with pixels; while it loads a translated icon, the pixels it fills
/// it with are the Spanish ones. The original texture is made too, with the game's pixels, and the
/// key and the categories swap the two.
/// </summary>
internal sealed unsafe class TextureHooks : IDisposable
{
    private delegate byte LoadDelegate(TextureResourceHandle* handle, void* contents, byte lastResult);

    private delegate byte ReadDelegate(TextureResourceHandle* handle, void* file, byte failed);

    private delegate byte InitializeDelegate(Texture* texture, byte* contents);

    private delegate Texture* CreateDelegate(Device* device, int* size, byte mips, uint format, uint flags, uint unknown);

    private delegate void* DestroyDelegate(TextureResourceHandle* handle, uint free);

    /// <summary>How the game made the texture of a translated icon, to make the original's twin alike.</summary>
    private readonly record struct Made(byte[] Spanish, uint Format, uint Flags, uint Unknown);

    /// <summary>
    /// A translated icon's two textures. The handle owns the one it shows; the plugin owns
    /// the other, one reference each.
    /// </summary>
    private record struct Pair(string Path, nint Spanish, nint Original, bool ShowingOriginal)
    {
        public readonly nint Shown => ShowingOriginal ? Original : Spanish;

        public readonly nint Kept => ShowingOriginal ? Spanish : Original;
    }

    private readonly IPluginLog _log;
    private readonly SpanishTextures _textures;
    private readonly Hook<LoadDelegate> _loadHook;
    private readonly Hook<ReadDelegate> _readHook;

    /// <summary>Spanish .tex read when the game made the texture, for when it fills it.</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<nint, Made> _prepared = new();
    private readonly Hook<DestroyDelegate> _destroyHook;
    private readonly Dictionary<nint, Pair> _pairs = [];
    private readonly Lock _swap = new();
    private readonly Hook<InitializeDelegate> _initializeHook;
    private readonly Hook<CreateDelegate> _createHook;
    private volatile bool _original;

    /// <summary>How long the hooks wait, as they leave, for icons read and not loaded yet; the game loads a handful at once.</summary>
    private const int PreparedWaitMs = 100;

    private int _replaced;
    private int _skipped;

    /// <summary>The Spanish .tex of the icon whose texture this thread is making.</summary>
    [ThreadStatic]
    private static byte[]? _making;

    /// <summary>The Spanish .tex for the icon this thread is loading, between Load and its fill.</summary>
    [ThreadStatic]
    private static byte[]? _pending;

    [ThreadStatic]
    private static TextureResourceHandle* _handle;

    /// <summary>How the game made the texture this thread is filling, when the plugin saw it made.</summary>
    [ThreadStatic]
    private static Made? _made;

    [ThreadStatic]
    private static uint _madeFormat, _madeFlags, _madeUnknown;

    public TextureHooks(ISigScanner scanner, IGameInteropProvider interop, IPluginLog log, SpanishTextures textures)
    {
        _log = log;
        _textures = textures;
        var at = GameCode.Single(scanner, GameCode.TextureHandleTable, "TextureResourceHandle table") + GameCode.TextureHandleTableDisplacement;
        var table = (TextureResourceHandle.TextureResourceHandleVirtualTable*)(at + 4 + *(int*)at);
        _loadHook = interop.HookFromAddress<LoadDelegate>((nint)table->Load, Load);
        _readHook = interop.HookFromAddress<ReadDelegate>((nint)table->Read, Read);
        // The destructor is always the first virtual function.
        _destroyHook = interop.HookFromAddress<DestroyDelegate>(*(nint*)table, Destroy);
        _initializeHook = interop.HookFromAddress<InitializeDelegate>((nint)Texture.Addresses.InitializeContents.Value, Initialize);
        _createHook = interop.HookFromAddress<CreateDelegate>((nint)Device.Addresses.CreateTexture2D.Value, Create);
    }

    public int ReplacedCount => _replaced;

    /// <summary>Translated icons left as they were: another shape, unreadable, or not loaded as expected.</summary>
    public int SkippedCount => _skipped;

    public void Enable()
    {
        _initializeHook.Enable();
        _createHook.Enable();
        _loadHook.Enable();
        _readHook.Enable();
        _destroyHook.Enable();
    }

    /// <summary>Translated icons with their original made too, ready to swap.</summary>
    public int PairCount
    {
        get
        {
            lock (_swap)
            {
                return _pairs.Count;
            }
        }
    }

    /// <summary>
    /// Shows the original or the Spanish texture of every translated icon loaded, and of those that
    /// load later; returns how many changed. The categories that are off always show the original. An icon whose handle shows a texture the plugin did not put there is dropped.
    /// </summary>
    public int Show(bool original)
    {
        var changed = 0;
        lock (_swap)
        {
            _original = original;
            foreach (var (at, pair) in _pairs.ToArray())
            {
                var handle = (TextureResourceHandle*)at;
                if ((nint)handle->Texture != pair.Shown)
                {
                    // The game made the icon again: what the plugin keeps is no longer of use.
                    ((Texture*)pair.Kept)->DecRef();
                    _pairs.Remove(at);
                    continue;
                }

                if (Settle(handle, pair))
                {
                    changed++;
                }
            }
        }

        return changed;
    }

    internal static bool ShowsOriginal(bool original, string path, IReadOnlySet<string> inactive)
        => original || inactive.Contains(TextureCategoryCatalog.Of(path));

    private bool ShowsOriginal(string path) => ShowsOriginal(_original, path, _textures.InactiveCategories);

    /// <summary>Under the lock: gives the handle the texture its icon should show now; true when it changed.</summary>
    private bool Settle(TextureResourceHandle* handle, Pair pair)
    {
        var original = ShowsOriginal(pair.Path);
        if (pair.ShowingOriginal == original)
        {
            return false;
        }

        handle->Texture = (Texture*)pair.Kept;
        _pairs[(nint)handle] = pair with { ShowingOriginal = original };
        return true;
    }

    /// <summary>Leaves every translated icon in the original at once and lets go of the rest.</summary>
    public void Dispose()
    {
        // An icon read and not loaded yet has its texture in the Spanish format: filled without the
        // hooks, with the game's pixels, it would look garbled.
        _readHook.Disable();
        SpinWait.SpinUntil(() => _prepared.IsEmpty, PreparedWaitMs);

        // Under the lock while the destructor hook still runs: a handle the game frees meanwhile waits
        // here, and after the clear it finds nothing of the plugin's.
        lock (_swap)
        {
            Show(true);
            foreach (var pair in _pairs.Values)
            {
                ((Texture*)pair.Kept)->DecRef();
            }

            _pairs.Clear();
        }

        _destroyHook.Dispose();
        _readHook.Dispose();
        _loadHook.Dispose();
        _createHook.Dispose();
        _initializeHook.Dispose();
    }

    private byte Load(TextureResourceHandle* handle, void* contents, byte lastResult)
    {
        try
        {
            // A path Penumbra redirected is not the game's own («|collection|path»): its mod wins.
            var path = handle->FileName.ToString();
            if (_textures.Has(path))
            {
                _made = _prepared.TryRemove((nint)handle, out var prepared) ? prepared : null;
                if (_made is null && ShowsOriginal(path))
                {
                    // Without its twin it could never be swapped: it stays the game's.
                }
                else if ((_made?.Spanish ?? _textures.Read(path)) is { } spanish)
                {
                    _pending = spanish;
                    _handle = handle;
                }
                else
                {
                    Interlocked.Increment(ref _skipped);
                }
            }
        }
        catch (Exception exception)
        {
            _log.Error(exception, "Loading an icon failed.");
        }

        try
        {
            var result = _loadHook.OriginalDisposeSafe(handle, contents, lastResult);
            SettleLoaded(handle);
            return result;
        }
        finally
        {
            _made = null;
            if (_pending is not null)
            {
                // Loaded without filling a texture: nothing was replaced.
                _pending = null;
                Interlocked.Increment(ref _skipped);
            }
        }
    }

    /// <summary>Loaded with the key held or its category off: it starts in the original.</summary>
    private void SettleLoaded(TextureResourceHandle* handle)
    {
        try
        {
            lock (_swap)
            {
                if (_pairs.TryGetValue((nint)handle, out var pair) && (nint)handle->Texture == pair.Shown)
                {
                    Settle(handle, pair);
                }
            }
        }
        catch (Exception exception)
        {
            _log.Error(exception, "Choosing the texture of an icon failed.");
        }
    }

    /// <summary>Where the game makes the texture of an icon it reads: in the Spanish format, for a translated one.</summary>
    private byte Read(TextureResourceHandle* handle, void* file, byte failed)
    {
        try
        {
            var path = handle->FileName.ToString();
            if (_textures.Has(path) && _textures.Read(path) is { } spanish)
            {
                _making = spanish;
                _madeFormat = 0;
            }
        }
        catch (Exception exception)
        {
            _log.Error(exception, "Reading an icon failed.");
        }

        try
        {
            return _readHook.OriginalDisposeSafe(handle, file, failed);
        }
        finally
        {
            if (_making is { } spanish && _madeFormat != 0)
            {
                _prepared[(nint)handle] = new Made(spanish, _madeFormat, _madeFlags, _madeUnknown);
            }

            _making = null;
        }
    }

    /// <summary>
    /// A translated icon may be in another block format than the original (BC7 over BC3): the game
    /// makes its texture in the Spanish one, or it would read the Spanish blocks wrong.
    /// </summary>
    private Texture* Create(Device* device, int* size, byte mips, uint format, uint flags, uint unknown)
    {
        // What the game is about to make must be the original of the Spanish texture: same size and
        // mip count, blocks of the same size.
        if (_making is { } spanish
            && size[0] == BinaryPrimitives.ReadUInt16LittleEndian(spanish.AsSpan(8))
            && size[1] == BinaryPrimitives.ReadUInt16LittleEndian(spanish.AsSpan(10))
            && mips == spanish[14]
            && SpanishTextures.SameBlocks(format, SpanishTextures.Format(spanish)))
        {
            (_madeFormat, _madeFlags, _madeUnknown) = (format, flags, unknown);
            format = SpanishTextures.Format(spanish);
        }

        return _createHook.OriginalDisposeSafe(device, size, mips, format, flags, unknown);
    }

    private byte Initialize(Texture* texture, byte* contents)
    {
        if (_pending is not { } spanish)
        {
            return _initializeHook.OriginalDisposeSafe(texture, contents);
        }

        // The header the game read from its own file, and the texture it made from it: the Spanish
        // pixels must have the very same layout, or they would be read wrong.
        _pending = null;
        var original = new ReadOnlySpan<byte>(&_handle->Header, sizeof(TextureResourceHandle.TexFileHeader));
        if (!SpanishTextures.SameShape(original, spanish)
            || (uint)texture->TextureFormat != SpanishTextures.Format(spanish)
            || texture->ActualWidth != BinaryPrimitives.ReadUInt16LittleEndian(spanish.AsSpan(8))
            || texture->ActualHeight != BinaryPrimitives.ReadUInt16LittleEndian(spanish.AsSpan(10)))
        {
            Interlocked.Increment(ref _skipped);
            return _initializeHook.OriginalDisposeSafe(texture, contents);
        }

        byte result;
        fixed (byte* pixels = spanish)
        {
            Interlocked.Increment(ref _replaced);
            result = _initializeHook.OriginalDisposeSafe(texture, pixels + SpanishTextures.DataOffset(spanish));
        }

        try
        {
            if (result != 0 && _made is { } made)
            {
                MakeOriginal(_handle, texture, made, contents);
            }
        }
        catch (Exception exception)
        {
            // Without its twin the icon stays in Spanish.
            _log.Error(exception, "Making the original of an icon failed.");
        }

        return result;
    }

    /// <summary>
    /// The original texture of a translated icon, made as the game made the Spanish one and
    /// filled with the game's own pixels, which are at hand now.
    /// </summary>
    private void MakeOriginal(TextureResourceHandle* handle, Texture* spanish, Made made, byte* contents)
    {
        var size = stackalloc int[] { (int)spanish->ActualWidth, (int)spanish->ActualHeight };
        var original = _createHook.OriginalDisposeSafe(Device.Instance(), size, spanish->MipLevel, made.Format, made.Flags, made.Unknown);
        if (original == null)
        {
            return;
        }

        if (_initializeHook.OriginalDisposeSafe(original, contents) == 0)
        {
            original->DecRef();
            return;
        }

        lock (_swap)
        {
            if (_pairs.Remove((nint)handle, out var old))
            {
                ((Texture*)old.Kept)->DecRef();
            }

            _pairs[(nint)handle] = new Pair(handle->FileName.ToString(), (nint)spanish, (nint)original, false);
        }
    }

    /// <summary>The game lets go of an icon: the plugin lets go of the texture it kept for it.</summary>
    private void* Destroy(TextureResourceHandle* handle, uint free)
    {
        try
        {
            _prepared.TryRemove((nint)handle, out _);
            lock (_swap)
            {
                if (_pairs.Remove((nint)handle, out var pair))
                {
                    ((Texture*)pair.Kept)->DecRef();
                }
            }
        }
        catch (Exception exception)
        {
            _log.Error(exception, "Letting go of an icon failed.");
        }

        return _destroyHook.OriginalDisposeSafe(handle, free);
    }
}
