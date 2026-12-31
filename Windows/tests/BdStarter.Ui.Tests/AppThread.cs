using System.Windows;
using System.Windows.Threading;

namespace BdStarter.Ui.Tests;

/// <summary>The app's own thread. Windows allows one Application in a program, on one thread
/// of the kind (STA) that windows need, so every test shares it.</summary>
public sealed class AppThread : IDisposable
{
    private readonly TaskCompletionSource<Dispatcher> _started = new();

    public AppThread()
    {
        var thread = new Thread(() =>
        {
            try
            {
                // Its styles, without its OnStartup: the tests make their own windows.
                var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.InitializeComponent();
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
                _started.SetResult(Dispatcher.CurrentDispatcher);
            }
            catch (Exception error)
            {
                _started.SetException(error);
                return;
            }

            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    public async Task Run(Func<Task> test) => await await (await _started.Task).InvokeAsync(test);

    public void Dispose()
    {
        if (_started.Task.IsCompletedSuccessfully) _started.Task.Result.InvokeShutdown();
    }
}
