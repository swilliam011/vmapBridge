using System.IO.Pipes;
using System.Text;
using System.Text.Json;

namespace VMap.Bridge;

public sealed record BridgeCall(string Tool, JsonElement Arguments);
public sealed record BridgeResult(bool Ok, string Code, string? Message = null, object? Data = null);

public static class Wire
{
    public const int MaxBytes = 1024 * 1024;
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public static string PipeName(string endpoint)
    {
        if (endpoint.Length is < 1 or > 64 || endpoint.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-'))
            throw new ArgumentException("Endpoint must be 1–64 ASCII letters, digits or hyphens.");
        return "VMap-" + endpoint;
    }

    // Length framing bounds allocations before accepting data from another process.
    public static async Task WriteAsync<T>(Stream stream, T value, CancellationToken ct)
    {
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(value, Json);
        if (bytes.Length > MaxBytes) throw new IOException("Response exceeds 1 MiB; reduce the page size.");
        await stream.WriteAsync(BitConverter.GetBytes(bytes.Length), ct);
        await stream.WriteAsync(bytes, ct);
        await stream.FlushAsync(ct);
    }

    public static async Task<T> ReadAsync<T>(Stream stream, CancellationToken ct)
    {
        byte[] header = new byte[4];
        await stream.ReadExactlyAsync(header, ct);
        int length = BitConverter.ToInt32(header);
        if (length is < 1 or > MaxBytes) throw new IOException("Invalid bridge message length.");
        byte[] bytes = new byte[length];
        await stream.ReadExactlyAsync(bytes, ct);
        return JsonSerializer.Deserialize<T>(bytes, Json) ?? throw new JsonException("Empty message.");
    }

    public static async Task<BridgeResult> CallAsync(string endpoint, BridgeCall call, CancellationToken ct)
    {
        using var pipe = new NamedPipeClientStream(".", PipeName(endpoint), PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await pipe.ConnectAsync(3000, ct);
        await WriteAsync(pipe, call, ct);
        return await ReadAsync<BridgeResult>(pipe, ct);
    }
}
