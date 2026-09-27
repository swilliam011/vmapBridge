using System.Text.Json;
using VMap.Bridge;

namespace VMap.Tests;

public sealed class BridgeTests
{
    private static BridgeCall Call(object args, string tool = "vmap_create_pin") => new(tool, JsonSerializer.SerializeToElement(args, Wire.Json));

    [Fact]
    public void ValidPinFieldsPreserveStringIdsAndYears()
    {
        Validation.Check(Call(new { projectToken = "p", expectedRevision = "r", requestId = Guid.NewGuid().ToString(), fields = new { title = "Pin", latitude = 51.5, longitude = -0.1, year = "1850s", score = "5" } }));
        Validation.Check(Call(new { projectToken = "p", kind = "pin", id = "001" }, "vmap_get"));
    }

    [Theory]
    [InlineData("{\"title\":\"Pin\",\"latitude\":91,\"longitude\":0}")]
    [InlineData("{\"title\":\"Pin\",\"latitude\":0,\"longitude\":181}")]
    [InlineData("{\"title\":\"Pin\",\"latitude\":0,\"longitude\":0,\"id\":\"3\"}")]
    [InlineData("{\"title\":\"Pin\",\"latitude\":0}")]
    [InlineData("{\"title\":null,\"latitude\":0,\"longitude\":0}")]
    public void RejectsInvalidFieldsBeforeMutation(string fields)
    {
        var call = Call(new { projectToken = "p", expectedRevision = "r", requestId = Guid.NewGuid().ToString(), fields = JsonSerializer.Deserialize<JsonElement>(fields) });
        Assert.Throws<ArgumentException>(() => Validation.Check(call));
    }

    [Fact]
    public void RejectsNonUuidAndUnknownOperation()
    {
        Assert.Throws<ArgumentException>(() => Validation.Check(Call(new { projectToken = "p", expectedRevision = "r", requestId = "retry", path = "a.xlsx" }, "vmap_open_project")));
        Assert.Throws<ArgumentException>(() => Validation.Check(Call(new { }, "execute_script")));
    }

    [Fact]
    public void CanonicalRetrySignatureIgnoresObjectOrder()
    {
        Assert.Equal(Validation.Canonical(JsonSerializer.Deserialize<JsonElement>("{\"a\":1,\"b\":{\"x\":2,\"y\":3}}")),
            Validation.Canonical(JsonSerializer.Deserialize<JsonElement>("{\"b\":{\"y\":3,\"x\":2},\"a\":1}")));
    }

    [Fact]
    public async Task WireRefusesOversizedAllocation()
    {
        using var stream = new MemoryStream(BitConverter.GetBytes(Wire.MaxBytes + 1));
        await Assert.ThrowsAsync<IOException>(() => Wire.ReadAsync<BridgeCall>(stream, CancellationToken.None));
    }
}
