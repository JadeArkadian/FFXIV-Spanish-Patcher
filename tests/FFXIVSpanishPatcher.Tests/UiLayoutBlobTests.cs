using System.Text;
using System.Text.Json;
using FFXIVSpanishPatcher.Pipeline;
using Xunit;

namespace FFXIVSpanishPatcher.Tests;

public sealed class UiLayoutBlobTests
{
    [Fact]
    public void The_blob_carries_the_moves_of_the_json()
    {
        var read = UiLayoutBlob.Read(new MemoryStream(UiLayoutBlob.Write(UiLayoutBlob.ReadJson(Json(
            """
            [{ "path": "ui/uld/A.uld", "notes": "n", "moves": [
              { "node": 5, "from": [252, -3, 70, 22], "to": [252, 22, 70, 22], "notes": "n" },
              { "component": 1002, "node": 7, "from": [1, 2, 3, 4], "to": [5, 6, 7, 8] }] }]
            """)))));

        Assert.Equal(
            [new(5, new(252, -3, 70, 22), new(252, 22, 70, 22)), new(7, new(1, 2, 3, 4), new(5, 6, 7, 8), Component: 1002)],
            Assert.Single(read, layout => layout.Key == "ui/uld/A.uld").Value);
    }

    [Theory]
    [InlineData("""[{ "path": "a", "moves": [{ "node": 1, "from": [1, 2, 3], "to": [1, 2, 3, 4] }] }]""")]
    [InlineData("""[{ "path": "a", "moves": [{ "node": 1, "from": [1, 2, 3, 4] }] }]""")]
    [InlineData("""[{ "path": "a" }]""")]
    public void Rejects_json_with_something_missing(string json)
        => Assert.Throws<JsonException>(() => UiLayoutBlob.ReadJson(Json(json)));

    private static MemoryStream Json(string text) => new(Encoding.UTF8.GetBytes(text));
}
