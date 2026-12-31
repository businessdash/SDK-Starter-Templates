using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using BusinessDash.Forms;

namespace BusinessDash.Wpf;

/// <summary>
/// A list of a form's elements, one below another. Containers apply their
/// conditions; everything else is a field with its label and error. It's built
/// once and then drawn over, so typing never loses its place.
/// </summary>
internal sealed class FormTree : StackPanel
{
    private const double Between = 20;

    private readonly List<(FrameworkElement View, Func<bool> Shows, Action Draw)> _parts = [];
    private readonly FormHost _host;
    private readonly IReadOnlyList<BdFieldPath.Entry> _entries;
    private readonly bool _inCard;

    internal FormTree(FormHost host, IReadOnlyList<BdFormField> nodes, IReadOnlyList<BdFieldPath.Entry> entries, bool inCard = false, Func<int>? reveals = null)
    {
        _host = host;
        _entries = entries;
        _inCard = inCard;
        foreach (var (index, node) in nodes.Index())
        {
            var (view, shows, draw) = Part(node);
            view.Margin = new Thickness(0, 0, 0, Between);
            _parts.Add((view, () => shows() && (reveals is null || index < reveals()), draw));
            Children.Add(view);
        }

        // The space under the last one belongs to whatever this is in.
        Margin = new Thickness(0, 0, 0, -Between);
    }

    private BdFormController Form => _host.Form;

    internal void Draw()
    {
        foreach (var (view, shows, draw) in _parts)
        {
            var visible = shows();
            view.ShowIf(visible);
            // What's hidden catches up when it shows.
            if (visible) draw();
        }
    }

    private (FrameworkElement View, Func<bool> Shows, Action Draw) Part(BdFormField node)
    {
        var children = node.Children ?? [];
        bool Visible() => Form.IsVisible(node, _entries);
        switch (node.Type)
        {
            case "condition_block":
                var block = new FormTree(_host, children, _entries, _inCard);
                return (new Border { Child = block }, Visible, block.Draw);
            case "flex_row":
                return Row(node, children, Visible);
            case "input_group":
                var group = new FormTree(_host, children, _entries, _inCard, () => Form.RevealCount(node, _entries));
                var titled = new StackPanel();
                if (node.ShowGroupLabel == true && node.Label.Length > 0)
                {
                    var title = Look.Heading(node.Label, 1.2, AutomationHeadingLevel.Level3);
                    title.Margin = new Thickness(0, 0, 0, 12);
                    titled.Children.Add(title);
                }

                return (titled.With(group), Visible, group.Draw);
            case "or_condition":
                var (sides, drawSides) = EitherOr(node, children);
                return (sides, Visible, drawSides);
            case "multi_populator":
                var repeater = new Repeater(_host, node, new BdFieldPath(node.Id, _entries), _inCard);
                return (repeater, () => true, repeater.Draw);
            case "reference_value":
            case "calculation" when node.CalculationConfig?.Display?.Show == false:
            case "separator" when _host.Grouped && !_inCard:
                return (new Border(), () => false, () => { });
            default:
                var (field, draw) = Field(node);
                return (field, () => true, draw);
        }
    }

    /// <summary>Side by side where each part gets room enough, else one below another.</summary>
    private (FrameworkElement, Func<bool>, Action) Row(BdFormField node, IReadOnlyList<BdFormField> children, Func<bool> visible)
    {
        var cells = children.Select(child => new FormTree(_host, [child], _entries, _inCard) { Margin = new Thickness(0, 0, 0, -Between + 4) }).ToList();
        var columns = new Columns(180).With([.. cells]);
        return (columns, visible, () =>
        {
            foreach (var cell in cells)
            {
                cell.Draw();
                // A hidden part leaves no hole in the row.
                cell.ShowIf(cell._parts[0].Shows());
            }
        });
    }

    internal static TextBlock Label(FormHost host, string text, bool required)
    {
        var label = Look.Text(null, weight: FontWeights.SemiBold);
        label.Inlines.Add(new Run(text));
        if (required && host.RequiredMarker.Length > 0)
        {
            var marker = new Run(host.RequiredMarker);
            marker.SetResourceReference(TextElement.ForegroundProperty, Theme.Bad);
            label.Inlines.Add(marker);
        }

        label.Margin = new Thickness(0, 0, 0, 6);
        return label;
    }

    private (FrameworkElement View, Action Draw) Field(BdFormField field)
    {
        var context = new BdFieldContext(field, new BdFieldPath(field.Id, _entries), _host);
        var control = _host.Renderers?.For(field) is { } own ? own(context) : FieldControls.For(context);
        FrameworkElement view = control;
        if (!BdFieldType.HasNoLabel(field.Type) && field.Type != "image")
        {
            var error = Look.Live(Theme.Bad).Below(6);
            context.OnChange(() => error.Say(context.Error));
            view = new StackPanel().With(
                field.Label.Length > 0 ? Label(_host, field.Label, BdFormView.MarkedRequired(field)) : null,
                control,
                error,
                string.IsNullOrEmpty(field.HelpText) ? null : Look.Text(field.HelpText, Theme.Quiet).Below(6));
        }

        if (_host.Grouped && !_inCard && field.Type is not ("title" or "subtitle")) view = Look.Card(view);
        else view = new Border { Child = view };
        _host.Places[context.Path.Key] = view;
        return (view, context.Draw);
    }

    /// <summary>Alternatives where at least one must be filled.</summary>
    private (FrameworkElement View, Action Draw) EitherOr(BdFormField node, IReadOnlyList<BdFormField> children)
    {
        var strings = _host.Strings;
        var path = new BdFieldPath(node.Id, _entries);
        var sides = new StackPanel();
        var trees = new List<FormTree>();
        foreach (var (index, child) in children.Index())
        {
            if (index > 0)
            {
                sides.Children.Add(new DockPanel { Margin = new Thickness(0, 16, 0, 16) }.With(
                    Docked(Look.Text(strings.Or, Theme.Quiet), new Thickness(0, 0, 12, 0)), Rule()));
            }

            if (BdFormView.SideLabel(node, index, strings) is { } side)
            {
                var label = Look.Text(side, weight: FontWeights.SemiBold);
                label.Margin = new Thickness(0, 0, 0, 8);
                sides.Children.Add(label);
            }

            var tree = new FormTree(_host, [child], _entries, inCard: true);
            trees.Add(tree);
            sides.Children.Add(tree);
        }

        var error = Look.Live(Theme.Bad).Below(6);
        var card = Look.Card(sides).Below(8);
        var view = new StackPanel().With(
            node.Label.Length > 0 ? Label(_host, node.Label, required: false) : null,
            Look.Text(strings.FillOneSide, Theme.Quiet), card, error);
        var group = new FieldGroup(view).Named(node.Label.Length > 0 ? node.Label : strings.FillOneSide);
        _host.Places[path.Key] = group;
        return (group, () =>
        {
            error.Say(Form.Error(path));
            card.Paint(Border.BorderBrushProperty, Form.Error(path) is null ? Theme.Line : Theme.Bad);
            foreach (var tree in trees) tree.Draw();
        });

        static TextBlock Docked(TextBlock text, Thickness margin)
        {
            DockPanel.SetDock(text, Dock.Left);
            text.Margin = margin;
            return text;
        }
    }

    internal static Border Rule() => new Border { Height = 1, VerticalAlignment = VerticalAlignment.Center }.Paint(Border.BackgroundProperty, Theme.Line);
}

/// <summary>A <c>multi_populator</c>: the same fields once per entry, with add and remove.</summary>
internal sealed class Repeater : ContentControl
{
    private readonly FormHost _host;
    private readonly BdFormField _node;
    private readonly BdFieldPath _path;
    private readonly StackPanel _list = new();
    private readonly List<(FormTree Tree, Button Remove)> _entries = [];
    private readonly TextBlock _error = Look.Live(Theme.Bad).Below(6);
    private readonly Button _add;

    internal Repeater(FormHost host, BdFormField node, BdFieldPath path, bool inCard)
    {
        _host = host;
        _node = node;
        _path = path;
        Focusable = false;
        var label = node.PopulatorConfig?.AddButtonLabel is { Length: > 0 } own ? own : host.Strings.AddAnother;
        _add = Look.Button($"+ {label}", Add).Named(label);
        var parts = new StackPanel().With(
            node.Label.Length > 0 ? FormTree.Label(host, node.Label, node.Required) : null, _list, _add, _error);
        Content = new FieldGroup(host.Grouped && !inCard ? Look.Card(parts) : parts).Named(BdFormView.ItemLabel(node, host.Strings));
        host.Places[path.Key] = this;
    }

    internal void Draw()
    {
        var count = _host.Form.Entries(_path).Count;
        while (_entries.Count < count) Grow(_entries.Count);
        while (_entries.Count > count)
        {
            // Answers shift up when one in the middle goes, so it's always the last box that does.
            _list.Children.RemoveAt(_entries.Count - 1);
            _entries.RemoveAt(_entries.Count - 1);
            var gone = $"{_path.Key}[{_entries.Count}].";
            foreach (var key in _host.Places.Keys.Where(key => key.StartsWith(gone, StringComparison.Ordinal)).ToList()) _host.Places.Remove(key);
        }

        foreach (var (tree, remove) in _entries)
        {
            remove.ShowIf(count > 1);
            tree.Draw();
        }

        _add.ShowIf(_host.Form.CanAddEntry(_path));
        _error.Say(_host.Form.Error(_path));
    }

    private void Grow(int index)
    {
        var title = $"{BdFormView.ItemLabel(_node, _host.Strings)} {index + 1}";
        var tree = new FormTree(_host, _node.Children ?? [], _path.In(index), inCard: true);
        var remove = Look.Button(Pictures.Glyph(Pictures.Cross, 14), () => Remove(index)).Named($"{_host.Strings.RemoveEntry} {index + 1}");
        remove.ToolTip = _host.Strings.RemoveEntry;
        remove.Padding = new Thickness(8);
        DockPanel.SetDock(remove, Dock.Right);
        var heading = Look.Text(title, weight: FontWeights.SemiBold);
        heading.VerticalAlignment = VerticalAlignment.Center;
        var card = Look.Card(new StackPanel().With(
            new DockPanel { Margin = new Thickness(0, 0, 0, 8), MinHeight = 36 }.With(remove, heading), tree));
        card.Margin = new Thickness(0, 0, 0, 12);
        _entries.Add((tree, remove));
        _list.Children.Add(new FieldGroup(card).Named(title));
    }

    private void Add()
    {
        _host.Form.AddEntry(_path);
        _entries[^1].Tree.FocusFirst();
    }

    private void Remove(int index)
    {
        _host.Form.RemoveEntry(_path, index);
        // The button that was pressed is gone: go to the entry now in its place.
        _entries[Math.Min(index, _entries.Count - 1)].Tree.FocusFirst();
    }
}
