namespace Notifications.Sending;

/// <summary>
/// Wakes the loop that sends, so a notification accepted for now is sent at once rather than at
/// the loop's next look. Waking it when it is awake already is waking it once.
/// </summary>
public sealed class SendSignal : IDisposable
{
    private readonly SemaphoreSlim _woken = new(0, 1);

    public void Wake()
    {
        try
        {
            _woken.Release();
        }
        catch (SemaphoreFullException)
        {
            // Woken already.
        }
    }

    /// <summary>Waits until woken or until <paramref name="cancellationToken"/> ends, and says
    /// which.</summary>
    public async Task<bool> Wait(CancellationToken cancellationToken)
    {
        try
        {
            await _woken.WaitAsync(cancellationToken);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    public void Dispose() => _woken.Dispose();
}