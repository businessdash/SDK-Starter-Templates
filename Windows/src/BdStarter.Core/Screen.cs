using BusinessDash;

namespace BdStarter;

/// <summary>What one screen shows and does. The view is picked by its type.</summary>
public abstract class Screen(AppState app) : Observable
{
    private readonly CancellationTokenSource _closed = new();

    public AppState App { get; } = app;
    public abstract string Title { get; }

    /// <summary>Stops when the screen closes, so nothing it started outlives it.</summary>
    protected CancellationToken Closed => _closed.Token;

    /// <summary>On screen: the first time, and each time the person comes back to it.</summary>
    public virtual Task ShowAsync() => Task.CompletedTask;

    /// <summary>Another screen took its place. It may come back.</summary>
    public virtual void Hide() { }

    public virtual void Close()
    {
        Hide();
        _closed.Cancel();
    }

    /// <summary>Runs a call. Null when it went well, else why it didn't.</summary>
    protected static async Task<BdException?> Try(Func<Task> call)
    {
        try
        {
            await call();
            return null;
        }
        catch (BdException error)
        {
            return error;
        }
    }
}
