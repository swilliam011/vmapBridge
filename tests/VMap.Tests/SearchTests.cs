using VMap.Map;

namespace VMap.Tests;

/// <summary>M10/M11: helper-page messages arrive as strings or objects (docs §6 C-43; cs:3689-3711).</summary>
public sealed class SearchTests
{
    [Theory]
    [InlineData("""{"action":"COPY","text":"a"}""", null, "COPY")]                        // postMessage(JSON.stringify(obj))
    [InlineData(null, """{"action":"READ_CLIPBOARD"}""", "READ_CLIPBOARD")]               // postMessage(obj)
    [InlineData(null, """ "{\"action\":\"COPY\",\"text\":\"x\"}" """, "COPY")]            // a string seen through WebMessageAsJson
    [InlineData("""  "{\"action\":\"MACRO_DATA_COPY\"}" """, null, "MACRO_DATA_COPY")]    // a string literal, unwrapped once
    [InlineData("", """{"action":"MACRO_PASTE_RUN","runX":1}""", "MACRO_PASTE_RUN")]      // empty string falls back to the JSON
    public void TryParse_AcceptsStringsAndObjects(string? asString, string? asJson, string expected)
    {
        Assert.True(PageMessage.TryParse(asString, asJson, out string action, out var root));
        Assert.Equal(expected, action);
        Assert.Equal(System.Text.Json.JsonValueKind.Object, root.ValueKind);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"noaction":1}""")]
    [InlineData("""[1,2]""")]
    [InlineData("""{"action":5}""")]
    [InlineData("""   """)]
    [InlineData(""" "just text" """)]
    public void TryParse_RejectsAnythingWithoutAnAction(string text)
    {
        Assert.False(PageMessage.TryParse(text, null, out _, out _));
        Assert.False(PageMessage.TryParse(null, text, out _, out _));
    }

    [Fact]
    public void TryParse_CopyTextSurvivesEscapes()
    {
        string posted = System.Text.Json.JsonSerializer.Serialize(new { action = "COPY", text = "a,\"b\"\né" });
        Assert.True(PageMessage.TryParse(posted, null, out _, out var root));
        Assert.Equal("a,\"b\"\né", root.GetProperty("text").GetString());
    }
}
