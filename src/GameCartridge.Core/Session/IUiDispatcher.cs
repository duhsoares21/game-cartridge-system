using System.Threading.Channels;

namespace GameCartridge.Core.Session;

/// <summary>Marshals notifications onto the UI thread. Core never references a UI framework.</summary>
public interface IUiDispatcher
{
    void Post(Action action);
}

/// <summary>Runs actions inline. For tests and console hosts.</summary>
public sealed class InlineDispatcher : IUiDispatcher
{
    public static InlineDispatcher Instance { get; } = new();

    public void Post(Action action) => action();
}

/// <summary>
/// Executes queued actions one at a time, in order, on a background task. Gives a component
/// single-threaded state handling without locks, independent of the UI thread.
/// </summary>
internal sealed class SerialQueue : IDisposable
{
    private readonly Channel<Action> _channel = Channel.CreateUnbounded<Action>(new UnboundedChannelOptions { SingleReader = true });
    private readonly Action<Exception> _onError;
    private readonly Task _worker;

    public SerialQueue(Action<Exception> onError)
    {
        _onError = onError;
        _worker = Task.Run(ProcessAsync);
    }

    public void Enqueue(Action action) => _channel.Writer.TryWrite(action);

    /// <summary>Completes after every action queued before this call has run.</summary>
    public Task FlushAsync()
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_channel.Writer.TryWrite(() => completion.TrySetResult()))
            completion.TrySetResult();
        return completion.Task;
    }

    public void Dispose()
    {
        _channel.Writer.TryComplete();
        _worker.Wait(TimeSpan.FromSeconds(2));
    }

    private async Task ProcessAsync()
    {
        await foreach (var action in _channel.Reader.ReadAllAsync())
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                _onError(ex);
            }
        }
    }
}
