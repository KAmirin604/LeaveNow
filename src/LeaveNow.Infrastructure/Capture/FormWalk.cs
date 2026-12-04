using System.Threading.Channels;

namespace LeaveNow.Infrastructure.Capture;

/// <summary>
/// Connects the dashboard's Capture this step button to the browser job holding an apply form open. Chrome belongs to
/// that job's scope and the single browser worker is busy running it, so a capture can't be a job of its own: the
/// request is handed over in memory and the open walk serves it.
/// </summary>
public sealed class FormWalk
{
    private readonly Lock _gate = new();
    private Channel<CaptureRequest>? _requests;

    /// <summary>Saves the walked page as it is now. Null when no form walk is open.</summary>
    /// <exception cref="CaptureScrubException">Personal data survived scrubbing; only the raw copy was saved.</exception>
    public async Task<CaptureFiles?> RequestCaptureAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        var request = new CaptureRequest();
        lock (_gate)
        {
            if (_requests is null || !_requests.Writer.TryWrite(request))
            {
                return null;
            }
        }

        return await request.Result.Task.WaitAsync(timeout, cancellationToken);
    }

    /// <summary>Opens a walk. Requests made while it is open arrive on <see cref="Walk.NextAsync"/>; disposing it fails any left unserved.</summary>
    public Walk Begin()
    {
        var requests = Channel.CreateUnbounded<CaptureRequest>();
        lock (_gate)
        {
            _requests?.Writer.TryComplete();
            _requests = requests;
        }

        return new Walk(this, requests);
    }

    private void End(Channel<CaptureRequest> requests)
    {
        lock (_gate)
        {
            if (_requests == requests)
            {
                _requests = null;
            }
        }

        requests.Writer.TryComplete();
        while (requests.Reader.TryRead(out var left))
        {
            left.Result.TrySetException(new InvalidOperationException("The form walk ended before this step was captured."));
        }
    }

    public sealed class CaptureRequest
    {
        public TaskCompletionSource<CaptureFiles> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    public sealed class Walk(FormWalk owner, Channel<CaptureRequest> requests) : IDisposable
    {
        public Task<CaptureRequest> NextAsync(CancellationToken cancellationToken) => requests.Reader.ReadAsync(cancellationToken).AsTask();

        public void Dispose() => owner.End(requests);
    }
}
