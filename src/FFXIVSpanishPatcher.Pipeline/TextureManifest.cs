using System.Text.Json;
using System.Text.Json.Serialization;

namespace FFXIVSpanishPatcher.Pipeline;

/// <summary>One published texture: where it goes in the game and how to verify it.</summary>
/// <param name="Path">Game path the texture replaces, e.g. <c>ui/icon/124000/en/124308_hr1.tex</c>.</param>
/// <param name="Sha256">Hash of the published <c>.tex.zst</c> file (lower-case hex).</param>
/// <param name="Size">Size in bytes of the published <c>.tex.zst</c> file.</param>
/// <param name="VanillaSha256">Hash of the game's own texture when this one was exported.</param>
/// <param name="SourceSha256">Hash of the <c>.psd</c> source; only the exporter reads it.</param>
public sealed record TextureManifestEntry(string Path, string Sha256, long Size, string VanillaSha256, string SourceSha256);

/// <summary>
/// The list of textures the distribution repository publishes (<c>manifest.json</c> at its root).
/// </summary>
public sealed record TextureManifest(int Schema, IReadOnlyList<TextureManifestEntry> Textures)
{
    /// <summary>The only schema this code reads and writes.</summary>
    public const int CurrentSchema = 1;

    public static TextureManifest Empty { get; } = new(CurrentSchema, []);

    /// <summary>True when this code understands the manifest; otherwise textures must be left out.</summary>
    public bool IsSupported => Schema == CurrentSchema;

    public static TextureManifest Parse(string json) =>
        JsonSerializer.Deserialize(json, TextureManifestJsonContext.Default.TextureManifest)
        ?? throw new JsonException("The texture manifest is empty.");

    /// <summary>Stable text form: entries sorted by path, indented, LF, trailing newline.</summary>
    public string ToJson()
    {
        var sorted = this with { Textures = [.. Textures.OrderBy(t => t.Path, StringComparer.Ordinal)] };
        return JsonSerializer.Serialize(sorted, TextureManifestJsonContext.Default.TextureManifest).ReplaceLineEndings("\n") + "\n";
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(TextureManifest))]
internal sealed partial class TextureManifestJsonContext : JsonSerializerContext
{
}
