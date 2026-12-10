namespace FFXIVSpanishPatcher.Pipeline;

/// <summary>Zstandard as the texture repository uses it, with or without a shared dictionary.</summary>
public static class TextureCodec
{
    /// <summary>
    /// A dictionary is plain texture data the compressor may point back into, so it has to fit in
    /// the window together with the texture being read: 32 MiB, well under what a reader accepts
    /// by default (128 MiB).
    /// </summary>
    public const int WindowLog = 25;

    /// <summary>Largest dictionary, decompressed, that still leaves room in the window for a texture.</summary>
    public const int MaxDictionaryBytes = 24 * 1024 * 1024;

    /// <summary>
    /// Most a published file may decompress to. The files come from the network and a frame can
    /// declare any size, which the reader would allocate up front; the largest real texture is
    /// about a third of this.
    /// </summary>
    public const int MaxDecompressedBytes = 64 * 1024 * 1024;

    /// <summary>
    /// Most bytes one HTTP response may buffer. Published files are compressed and the largest is
    /// under 4 MiB; several download at once, so this stays well below the decompressed cap.
    /// </summary>
    public const int MaxDownloadBytes = 16 * 1024 * 1024;

    /// <summary>Slow to write, as fast as any level to read back.</summary>
    private const int Level = 19;

    public static byte[] Compress(byte[] data, byte[]? dictionary)
    {
        using var compressor = CreateCompressor(dictionary);
        return compressor.Wrap(data).ToArray();
    }

    /// <summary>A compressor to reuse across many textures: loading a dictionary into one is the slow part.</summary>
    public static ZstdSharp.Compressor CreateCompressor(byte[]? dictionary)
    {
        var compressor = new ZstdSharp.Compressor(Level);
        if (dictionary is not null)
        {
            compressor.SetParameter(ZstdSharp.Unsafe.ZSTD_cParameter.ZSTD_c_windowLog, WindowLog);
            compressor.SetParameter(ZstdSharp.Unsafe.ZSTD_cParameter.ZSTD_c_enableLongDistanceMatching, 1);
            compressor.LoadDictionary(dictionary);
        }

        return compressor;
    }

    public static byte[] Decompress(byte[] data, byte[]? dictionary)
    {
        using var decompressor = new ZstdSharp.Decompressor();
        if (dictionary is not null)
        {
            decompressor.LoadDictionary(dictionary);
        }

        return decompressor.Unwrap(data, MaxDecompressedBytes).ToArray();
    }
}
