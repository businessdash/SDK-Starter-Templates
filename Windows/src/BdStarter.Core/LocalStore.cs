using System.Text.Json;

namespace BdStarter;

/// <summary>Small things the app keeps on this computer.</summary>
public interface ILocalStore
{
    string? Get(string key);

    /// <summary>Null removes it.</summary>
    void Set(string key, string? value);
}

/// <summary>
/// One JSON file in the person's own app data folder. It's read once, when this is made
/// (do that off the UI thread), and written in the background.
/// </summary>
public sealed class FileStore(string path) : ILocalStore
{
    private readonly Lock _lock = new();
    private readonly Dictionary<string, string> _values =
        JsonFile.Read<Dictionary<string, string>>(path) ?? [];
    private bool _changed;
    private TaskCompletionSource? _writing;

    /// <summary>Done when everything set so far is on the disk.</summary>
    public Task Saved
    {
        get { lock (_lock) return _writing?.Task ?? Task.CompletedTask; }
    }

    public string? Get(string key)
    {
        lock (_lock) return _values.GetValueOrDefault(key);
    }

    public void Set(string key, string? value)
    {
        lock (_lock)
        {
            if (_values.GetValueOrDefault(key) == value) return;
            if (value is null) _values.Remove(key);
            else _values[key] = value;
            _changed = true;
            if (_writing is not null) return;
            _writing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        // Not a background thread: closing the app waits for the last write.
        new Thread(Write) { IsBackground = false, Name = "Saving settings" }.Start();
    }

    private void Write()
    {
        while (true)
        {
            Dictionary<string, string> values;
            lock (_lock)
            {
                if (!_changed)
                {
                    _writing!.SetResult();
                    _writing = null;
                    return;
                }

                _changed = false;
                values = new Dictionary<string, string>(_values);
            }

            JsonFile.Write(path, values);
        }
    }
}

/// <summary>Reads and writes one small JSON file.</summary>
public static class JsonFile
{
    /// <summary>Null when there's none, or it can't be read.</summary>
    public static T? Read<T>(string path) where T : class
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path)) : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>Written beside the file, then swapped in, so a crash half way can't
    /// leave half a file. False when the disk wouldn't take it.</summary>
    public static bool Write<T>(string path, T value)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var next = path + ".new";
            File.WriteAllText(next, JsonSerializer.Serialize(value));
            File.Move(next, path, overwrite: true);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}

/// <summary>Encrypts for this Windows user only. The app's is DPAPI; the tests have their own.</summary>
public interface ISecretBox
{
    byte[] Protect(byte[] plain);

    /// <summary>Null when it wasn't protected by this user on this computer.</summary>
    byte[]? Unprotect(byte[] sealedBytes);
}
