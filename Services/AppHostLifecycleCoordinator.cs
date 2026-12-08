namespace ApiCargo.Services;

public sealed record AppHostLifecycleEntry(
    string Name,
    Func<Task> StartAsync,
    Func<Task> StopAsync);

public sealed class AppHostLifecycleCoordinator
{
    private readonly IReadOnlyList<AppHostLifecycleEntry> _entries;
    private readonly Action<string, string, Exception?>? _logException;
    private readonly List<AppHostLifecycleEntry> _startedEntries = new();
    private bool _isStarted;

    public AppHostLifecycleCoordinator(
        IReadOnlyList<AppHostLifecycleEntry> entries,
        Action<string, string, Exception?>? logException = null)
    {
        _entries = entries;
        _logException = logException;
    }

    public async Task StartAllAsync()
    {
        if (_isStarted)
        {
            return;
        }

        foreach (var entry in _entries)
        {
            try
            {
                await entry.StartAsync();
                _startedEntries.Add(entry);
            }
            catch (Exception ex)
            {
                _logException?.Invoke(entry.Name, "start", ex);
            }
        }

        _isStarted = true;
    }

    public async Task StopAllAsync()
    {
        for (var i = _startedEntries.Count - 1; i >= 0; i--)
        {
            var entry = _startedEntries[i];
            try
            {
                await entry.StopAsync();
            }
            catch (Exception ex)
            {
                _logException?.Invoke(entry.Name, "stop", ex);
            }
        }

        _startedEntries.Clear();
        _isStarted = false;
    }
}
