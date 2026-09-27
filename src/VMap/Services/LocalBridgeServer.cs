using System.IO.Pipes;
using System.Windows.Threading;
using VMap.Bridge;
using VMap.ViewModels;

namespace VMap.Services;

/// <summary>Opt-in, same-user local IPC. One named endpoint belongs to exactly one app instance.</summary>
public sealed class LocalBridgeServer : IDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private readonly NamedPipeServerStream _pipe;

    public LocalBridgeServer(string endpoint, MainViewModel vm, Dispatcher dispatcher, LogService log)
    {
        // Reserve the sole instance synchronously: a second app cannot silently steal this endpoint.
        _pipe = new NamedPipeServerStream(Wire.PipeName(endpoint), PipeDirection.InOut, 1,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        _ = RunAsync(vm, dispatcher, log);
    }

    private async Task RunAsync(MainViewModel vm, Dispatcher dispatcher, LogService log)
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                await _pipe.WaitForConnectionAsync(_stop.Token).ConfigureAwait(false);
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                deadline.CancelAfter(TimeSpan.FromSeconds(30));
                var call = await Wire.ReadAsync<BridgeCall>(_pipe, deadline.Token).ConfigureAwait(false);
                // Dispatcher work is never abandoned after acceptance. A lost reply is safely replayable.
                var result = await dispatcher.InvokeAsync(() => vm.BridgeExecuteAsync(call)).Task.Unwrap().ConfigureAwait(false);
                if (System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(result, Wire.Json).Length > Wire.MaxBytes)
                    result = new(false, "response_too_large", "Response exceeds 1 MiB. Reduce list page size. If this was a write, inspect current state; do not issue a new create request.");
                await Wire.WriteAsync(_pipe, result, deadline.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                if (!_stop.IsCancellationRequested) log.Log("Local bridge: " + ex.Message);
            }
            finally
            {
                if (!_stop.IsCancellationRequested && _pipe.IsConnected) _pipe.Disconnect();
            }
        }
    }

    public void Dispose() { _stop.Cancel(); _pipe.Dispose(); }
}
