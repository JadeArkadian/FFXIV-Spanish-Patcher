using FFXIVSpanishPatcher.Pipeline;
using FFXIVSpanishPatcher.Plugin.Engine;
using Xunit;

namespace FFXIVSpanishPatcher.Plugin.Tests;

public sealed class MilestonesMarkdownTests
{
    [Fact]
    public void ShippedDocument_IsPresentAndUsesSupportedMarkdown()
    {
        using var stream = typeof(TextCache).Assembly.GetManifestResourceStream("FFXIVSpanishTranslationManager.translation-milestones.md")!;
        using var reader = new StreamReader(stream);

        Assert.NotEmpty(new SafeMarkdownParser().Parse(reader.ReadToEnd()));
    }

    [Fact]
    public void Parse_AcceptsDocumentedSyntax()
    {
        const string markdown = """
            # Title

            Text with **bold**, _italics_, ~~strikethrough~~ and a [link](https://example.com).

            - One
            - Two

            > Quote

            ---

            | A | B |
            | - | - |
            | 1 | `two` |

            ```text
            code
            ```
            """;

        Assert.NotEmpty(new SafeMarkdownParser().Parse(markdown));
    }

    [Theory]
    [InlineData("<script>alert(1)</script>")]
    [InlineData("![remote](https://example.com/image.png)")]
    [InlineData("[danger](file:///etc/passwd)")]
    public void Parse_RejectsUnsafeContent(string markdown)
        => Assert.Throws<InvalidDataException>(() => new SafeMarkdownParser().Parse(markdown));
}
