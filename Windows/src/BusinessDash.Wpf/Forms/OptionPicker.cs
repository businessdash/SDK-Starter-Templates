using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using BusinessDash.Forms;

namespace BusinessDash.Wpf;

/// <summary>
/// A list that opens under its button, with a search box: for long lists,
/// several answers, pictures, and an answer of the visitor's own.
/// </summary>
/// <remarks>
/// Down opens it and goes to the list, Space or Enter picks, Escape closes it.
/// </remarks>
internal sealed class OptionPicker : Grid
{
    private readonly BdFieldContext _field;
    private readonly IReadOnlyList<BdOption> _options;
    private readonly Func<IReadOnlyList<string>> _picked;
    private readonly Action<IReadOnlyList<string>> _write;
    private readonly bool _multi;
    private readonly bool _custom;
    private readonly string _hint;
    private readonly TextBlock _summary = Look.Text(null);
    private readonly Button _open;
    private readonly TextBox _search;
    private readonly ListBox _list;
    private readonly Button _addCustom;
    private readonly TextBlock _none;
    private readonly Popup _popup;
    private bool _filling;

    internal OptionPicker(
        BdFieldContext field, IReadOnlyList<BdOption> options, Func<IReadOnlyList<string>> picked, Action<IReadOnlyList<string>> write,
        bool multi, bool custom, string hint)
    {
        (_field, _options, _picked, _write, _multi, _custom, _hint) = (field, options, picked, write, multi, custom, hint);
        var strings = field.Strings;

        var arrow = Look.Text("▾", Theme.Quiet);
        arrow.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(arrow, Dock.Right);
        _open = field.MarkErrors(new Button
        {
            Content = new DockPanel().With(arrow, _summary), MinHeight = 36, Padding = new Thickness(10, 6, 10, 6),
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
        });
        AutomationProperties.SetIsRequiredForForm(_open, BdFormView.MarkedRequired(field.Field));

        var (searchView, search) = FieldControls.Box(strings.Search);
        _search = search.Named(strings.Search);
        _list = new ListBox
        {
            SelectionMode = multi ? SelectionMode.Multiple : SelectionMode.Single, MaxHeight = 280, BorderThickness = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
        }.Named(field.Field.Label);
        ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
        _addCustom = Look.Button("", AddCustom).Below(8);
        _none = Look.Live(Theme.Quiet).Below(8);
        var clear = Look.Button(strings.Clear, () => Write([]));
        var done = Look.Button(strings.Done, Close);
        var panel = new Border
        {
            Padding = new Thickness(12), CornerRadius = Look.Corner, BorderThickness = new Thickness(1),
            Child = new StackPanel().With(searchView, _addCustom, _none, _list.Below(8), new Flow().With(done, clear).Below(8)),
        }.Paint(Border.BackgroundProperty, Theme.Panel).Paint(Border.BorderBrushProperty, Theme.Line);
        panel.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, Theme.Text);
        _popup = new Popup { Child = panel, PlacementTarget = _open, Placement = PlacementMode.Bottom, StaysOpen = false };
        this.With(_open, _popup);

        _open.Click += (_, _) => Open();
        _popup.Closed += (_, _) =>
        {
            // After the click that closed it, so that click doesn't open it again.
            _open.Dispatcher.BeginInvoke(DispatcherPriority.Input, () => _open.IsHitTestVisible = true);
            _field.Commit();
        };
        _open.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Down) return;
            e.Handled = true;
            Open();
        };
        _search.TextChanged += (_, _) => Fill();
        _search.PreviewKeyDown += OnSearchKey;
        _list.SelectionChanged += OnPicked;
        _list.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (!_multi && ItemsControl.ContainerFromElement(_list, (DependencyObject)e.OriginalSource) is ListBoxItem) Close();
        };
        panel.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape && !(e.Key == Key.Enter && _list.IsKeyboardFocusWithin)) return;
            e.Handled = true;
            Close();
        };
        field.OnChange(Draw);
    }

    private void Draw()
    {
        var picked = _picked();
        var words = string.Join(", ", picked.Select(value => _options.FirstOrDefault(option => option.Value == value)?.Label ?? value));
        _summary.Text = words.Length > 0 ? words : _hint;
        _summary.Paint(TextBlock.ForegroundProperty, words.Length > 0 ? Theme.Text : Theme.Quiet);
        _open.Named($"{_field.Field.Label}, {_summary.Text}");
        AutomationProperties.SetHelpText(_open, _field.Error ?? _field.Field.HelpText ?? "");
        if (_popup.IsOpen) Mark(picked);
    }

    private void Open()
    {
        _search.Text = "";
        Fill();
        // As wide as its button, and never too narrow to read.
        ((FrameworkElement)_popup.Child).Width = Math.Max(_open.ActualWidth, 240);
        _open.IsHitTestVisible = false;
        _popup.IsOpen = true;
        _list.Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            _search.Focus();
            if (_list.SelectedItem is { } item) _list.ScrollIntoView(item);
        });
    }

    private void Close()
    {
        _popup.IsOpen = false;
        _open.Focus();
    }

    private void Fill()
    {
        var found = BdOption.Search(_options, _search.Text);
        var typed = BdJS.Trim(_search.Text);
        _filling = true;
        _list.Items.Clear();
        foreach (var option in found)
        {
            _list.Items.Add(new ListBoxItem
            {
                Tag = option.Value, Content = FieldControls.OptionLabel(option, _field.Host.IconHost), MinHeight = BdColumns.Target,
                VerticalContentAlignment = VerticalAlignment.Center,
            }.Named(option.Label));
        }

        _filling = false;
        Mark(_picked());
        var offers = _custom && typed.Length > 0 && !_options.Any(option => option.Label.Equals(typed, StringComparison.CurrentCultureIgnoreCase));
        _addCustom.ShowIf(offers);
        _addCustom.Content = Look.Text(string.Format(null, _field.Strings.UseCustom, typed));
        _addCustom.Named(string.Format(null, _field.Strings.UseCustom, typed));
        _list.ShowIf(found.Count > 0);
        _none.Say(found.Count == 0 && !offers ? _field.Strings.NoResults : null);
    }

    private void Mark(IReadOnlyList<string> picked)
    {
        var wanted = _list.Items.Cast<ListBoxItem>().Where(item => picked.Contains((string)item.Tag)).ToList();
        if (wanted.ToHashSet().SetEquals(_list.SelectedItems.Cast<ListBoxItem>())) return;
        _filling = true;
        if (_multi)
        {
            _list.SelectedItems.Clear();
            foreach (var item in wanted) _list.SelectedItems.Add(item);
        }
        else
        {
            _list.SelectedItem = wanted.FirstOrDefault();
        }

        _filling = false;
    }

    private void OnPicked(object sender, SelectionChangedEventArgs e)
    {
        if (_filling) return;
        var now = _list.SelectedItems.Cast<ListBoxItem>().Select(item => (string)item.Tag).ToList();
        if (!_multi)
        {
            Write(now);
            return;
        }

        // Picks the search hides, and answers of the visitor's own, stay.
        var listed = _list.Items.Cast<ListBoxItem>().Select(item => (string)item.Tag).ToHashSet();
        var picked = _picked();
        Write([.. picked.Where(value => !listed.Contains(value) || now.Contains(value)), .. now.Where(value => !picked.Contains(value))]);
    }

    private void Write(IReadOnlyList<string> picked)
    {
        if (picked.SequenceEqual(_picked())) return;
        _write(picked);
        _field.Commit();
    }

    private void AddCustom()
    {
        var typed = BdJS.Trim(_search.Text);
        Write(_multi ? [.. _picked().Where(value => value != typed), typed] : [typed]);
        if (_multi) _search.Text = "";
        else Close();
    }

    private void OnSearchKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Down && _list.Items.Count > 0)
        {
            e.Handled = true;
            ((ListBoxItem)(_list.SelectedItem ?? _list.Items[0])).Focus();
        }
        else if (e.Key == Key.Enter)
        {
            e.Handled = true;
            if (_addCustom.IsVisible)
            {
                AddCustom();
            }
            else if (_list.Items.Count == 1)
            {
                // Searched down to one: Enter means it.
                ((ListBoxItem)_list.Items[0]).IsSelected = true;
                if (!_multi) Close();
            }
        }
    }
}
