using System.Text.Json;
using System.Text.Json.Serialization;

namespace FFXIVSpanishPatcher.Pipeline;

/// <summary>One published texture: where it goes in the game and how to verify it.</summary>
/// <param name="Path">Game path the texture replaces, e.g. <c>ui/icon/124000/en/124308_hr1.tex</c>.</param>
/// <param name="Sha256">Hash of the published <c>.tex.zst</c> file (lower-case hex).</param>
/// <param name="Size">Size in bytes of the published <c>.tex.zst</c> file.</param>
/// <param name="VanillaSha256">Hash of the game's own texture when this one was exported.</param>
/// <param name="SourceSha256">Hash of the <c>.psd</c> source; only the exporter reads it.</param>
/// <param name="Dictionary">Name of the dictionary the file was compressed with; null when it needs none.</param>
public sealed record TextureManifestEntry(string Path, string Sha256, long Size, string VanillaSha256, string SourceSha256, string? Dictionary = null);

/// <summary>
/// A shared compression dictionary, published as <c>dict/&lt;name&gt;.zst</c>: textures of one style
/// compressed against it stay one file each and still come out a quarter smaller. A dictionary
/// never changes once published; a new style gets a new one, and a texture may use none.
/// </summary>
/// <param name="Sha256">Hash of the published file (lower-case hex).</param>
/// <param name="Size">Size in bytes of the published file.</param>
public sealed record TextureDictionaryEntry(string Name, string Sha256, long Size);

/// <summary>
/// The list of textures the distribution repository publishes (<c>manifest.json</c> at its root).
/// </summary>
public sealed record TextureManifest(int Schema, IReadOnlyList<TextureManifestEntry> Textures, IReadOnlyList<TextureDictionaryEntry>? Dictionaries = null)
{
    /// <summary>The only schema this code reads and writes. 2 added compression dictionaries.</summary>
    public const int CurrentSchema = 2;

    /// <summary>The dictionary a texture needs, or null when it needs none or the manifest lacks it.</summary>
    public TextureDictionaryEntry? DictionaryOf(TextureManifestEntry texture) =>
        texture.Dictionary is null ? null : Dictionaries?.FirstOrDefault(d => d.Name == texture.Dictionary);

    /// <summary>
    /// The textures a game with its interface in high or standard resolution loads: of the two sizes
    /// of a picture it only ever asks for one. A picture published in a single size is always there.
    /// </summary>
    /// <param name="high">Null when the resolution is not known: every texture.</param>
    public IReadOnlyList<TextureManifestEntry> ForResolution(bool? high)
    {
        if (high is null)
        {
            return Textures;
        }

        var paths = Textures.Select(t => t.Path).ToHashSet(StringComparer.Ordinal);
        var unused = new HashSet<string>(StringComparer.Ordinal);
        foreach (var path in paths)
        {
            if (GamePath.LowResTwin(path) is { } low && paths.Contains(low))
            {
                unused.Add(high.Value ? low : path);
            }
        }

        return [.. Textures.Where(t => !unused.Contains(t.Path))];
    }

    public static TextureManifest Empty { get; } = new(CurrentSchema, []);

    /// <summary>
    /// True when this code understands the manifest; otherwise textures must be left out. Schema 1
    /// is schema 2 without dictionaries, so it is still read.
    /// </summary>
    public bool IsSupported => Schema is >= 1 and <= CurrentSchema;

    public static TextureManifest Parse(string json) =>
        JsonSerializer.Deserialize(json, TextureManifestJsonContext.Default.TextureManifest) is { Textures: not null } manifest
            ? manifest
            : throw new JsonException("The texture manifest has no list of textures.");

    /// <summary>Stable text form: entries sorted by path, indented, LF, trailing newline.</summary>
    public string ToJson()
    {
        var sorted = this with
        {
            Textures = [.. Textures.OrderBy(t => t.Path, StringComparer.Ordinal)],
            Dictionaries = Dictionaries is { Count: > 0 } ? [.. Dictionaries.OrderBy(d => d.Name, StringComparer.Ordinal)] : null,
        };
        return JsonSerializer.Serialize(sorted, TextureManifestJsonContext.Default.TextureManifest).ReplaceLineEndings("\n") + "\n";
    }
}

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(TextureManifest))]
internal sealed partial class TextureManifestJsonContext : JsonSerializerContext
{
}
