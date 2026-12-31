using System.IO;
using System.Reflection;
using System.Windows;
// [bd:devicestore]
using BdStarter.DeviceStore;
// [/bd:devicestore]

namespace BdStarter;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // This Windows user's own folder. Uninstalling or deleting it starts the app over.
        var folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Assembly.GetExecutingAssembly().GetName().Name!);
        // The splash picture stays up while the disk answers.
        var store = await Task.Run(() => new FileStore(Path.Combine(folder, "app.json")));
        var state = new AppState(AppSettings.Load(Embedded("bd.env")), store, new WindowsSecretBox())
        {
            // [bd:devicestore]
            DeviceStore = new OfflineStore(Path.Combine(folder, "offline")),
            // [/bd:devicestore]
#if DEBUG
            Development = true,
#endif
        };
        MainWindow = new MainWindow(state, store);
        MainWindow.Show();
        _ = state.StartAsync();
    }

    /// <summary>A file built into the program, or null without it.</summary>
    internal static string? Embedded(string name)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
        if (stream is null) return null;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
