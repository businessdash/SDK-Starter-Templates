using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;

namespace BdStarter;

/// <summary>Something a screen watches.</summary>
public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Everything on it may have changed. A binding that reads the same value does nothing.</summary>
    protected void Changed() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(""));

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string name = "")
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        return true;
    }
}

/// <summary>What a button does. The view turns the button off by binding <c>IsEnabled</c>.</summary>
public sealed class Command(Func<object?, Task> run) : ICommand
{
    public Command(Func<Task> run) : this(_ => run()) { }

    public Command(Action run) : this(_ =>
    {
        run();
        return Task.CompletedTask;
    }) { }

    // Always runnable, so this never fires.
    public event EventHandler? CanExecuteChanged { add { } remove { } }

    public bool CanExecute(object? parameter) => true;

    public async void Execute(object? parameter)
    {
        try
        {
            await run(parameter);
        }
        catch (OperationCanceledException)
        {
            // The screen closed first.
        }
    }
}

/// <summary>One of a row of choices: a category, a size, a star rating.</summary>
public sealed class Choice(string? id, string label, bool available = true) : Observable
{
    private bool _selected;
    private string _label = label;

    /// <summary>Null is "All".</summary>
    public string? Id { get; } = id;
    public string Label { get => _label; internal set { if (Set(ref _label, value)) Changed(); } }
    public bool Available { get; } = available;

    /// <summary>What a screen reader says.</summary>
    public string Spoken => Available ? Label : $"{Label}, sold out";

    internal ChoiceGroup? Group { get; set; }

    public bool Selected { get => _selected; set => Group?.Pick(this, value); }

    internal void Mark(bool selected)
    {
        _selected = selected;
        Changed();
    }
}

/// <summary>A row of choices with one picked. The rows stay the same objects while
/// the pick moves, so the keyboard keeps its place.</summary>
public sealed class ChoiceGroup : Observable
{
    private readonly Action<string?> _picked;
    private readonly bool _clearable;

    /// <param name="clearable">Picking the picked one again clears it.</param>
    public ChoiceGroup(
        string title, IEnumerable<Choice> items, string? selected, Action<string?> picked, bool clearable = false)
    {
        Title = title;
        Items = items.ToList();
        _picked = picked;
        _clearable = clearable;
        foreach (var item in Items) item.Group = this;
        Select(selected);
    }

    public string Title { get; }
    public IReadOnlyList<Choice> Items { get; }
    public string? SelectedId { get; private set; }

    /// <summary>"Size: M", or "Size" until one is picked.</summary>
    public string Heading =>
        Items.FirstOrDefault(item => item.Id is not null && item.Id == SelectedId) is { } item
            ? $"{Title}: {item.Label}"
            : Title;

    /// <summary>Moves the pick without telling the screen.</summary>
    public void Select(string? id)
    {
        SelectedId = id;
        foreach (var item in Items) item.Mark(item.Id == id);
        Changed();
    }

    internal void Pick(Choice choice, bool on)
    {
        var before = SelectedId;
        var next = on ? choice.Id : _clearable && choice.Id == before ? null : before;
        Select(next);
        if (next != before) _picked(next);
    }
}
