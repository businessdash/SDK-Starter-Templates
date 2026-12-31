using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;

namespace BdStarter;

public partial class MainWindow : Window
{
    private readonly AppState _state;
    private readonly ILocalStore? _store;
    private int _depth;

    /// <param name="store">Where the window's place is kept. Null keeps none.</param>
    public MainWindow(AppState state, ILocalStore? store = null)
    {
        _state = state;
        _store = store;
        DataContext = state;
        InitializeComponent();
        // Ctrl+1 to Ctrl+7 go to the sections.
        for (var index = 0; index < state.Sections.Count; index++)
        {
            InputBindings.Add(new KeyBinding(state.ShowTabCommand, Key.D1 + index, ModifierKeys.Control)
            {
                CommandParameter = state.Sections[index].Tab,
            });
        }

        TextScale = WindowsTextScale();
        Inside.SizeChanged += (_, _) => Arrange();
        state.PropertyChanged += OnStateChanged;
        SystemEvents.UserPreferenceChanged += OnPreferenceChanged;
    }

    /// <summary>Windows' text size setting: 1 to 2.25.</summary>
    public double TextScale { get; private set; }

    /// <summary>Draws at another text size. Windows' own setting calls it, and so do the screen tests.</summary>
    public void UseTextScale(double scale)
    {
        TextScale = scale;
        Arrange();
    }

    private void Arrange()
    {
        if (Inside.ActualWidth > 0) _state.Resize(Inside.ActualWidth, TextScale);
    }

    /// <summary>Settings, Accessibility, Text size. Windows keeps it as a percentage.</summary>
    private static double WindowsTextScale()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Accessibility");
        return key?.GetValue("TextScaleFactor") is int percent ? percent / 100.0 : 1;
    }

    private void OnPreferenceChanged(object sender, UserPreferenceChangedEventArgs e) =>
        Dispatcher.BeginInvoke(() =>
        {
            var scale = WindowsTextScale();
            if (scale != TextScale) UseTextScale(scale);
        });

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        if (_store is not null && WindowPlace.Load(_store) is { } place) WindowPlacement.Put(this, place);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_store is not null) WindowPlacement.Of(this)?.Save(_store);
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        // It holds on to the window otherwise.
        SystemEvents.UserPreferenceChanged -= OnPreferenceChanged;
        _state.PropertyChanged -= OnStateChanged;
    }

    /// <summary>The mouse's back button.</summary>
    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.ChangedButton == MouseButton.XButton1 && _state.Back()) e.Handled = true;
    }

    /// <summary>Opening a screen, or going back, takes the pressed button away and the keyboard
    /// with it. It goes to the new screen's title, which a screen reader then reads.</summary>
    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_depth == _state.Stack.Count) return;
        _depth = _state.Stack.Count;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => ScreenTitle.Focus());
    }
}
