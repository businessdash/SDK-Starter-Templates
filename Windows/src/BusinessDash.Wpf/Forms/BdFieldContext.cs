using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using BusinessDash.Forms;

namespace BusinessDash.Wpf;

/// <summary>
/// What a control for one field gets: the field, its value and error, and how
/// to write to it.
/// </summary>
public sealed class BdFieldContext
{
    private Action? _draw;

    internal BdFieldContext(BdFormField field, BdFieldPath path, FormHost host)
    {
        Field = field;
        Path = path;
        Host = host;
    }

    public BdFormField Field { get; }
    public BdFieldPath Path { get; }
    public BdFormController Form => Host.Form;
    public BdFormStrings Strings => Host.Strings;
    public BdJson? Value => Form.Value(Path);
    public string? Error => Form.Error(Path);

    /// <summary>The value as text, for a field whose value is text.</summary>
    public string Text => Value?.StringValue ?? "";

    internal FormHost Host { get; }

    public void Set(BdJson? value) => Form.SetValue(Path, value);

    /// <summary>Call when the visitor leaves the control, to show a problem with the answer.</summary>
    public void Commit() => Form.Validate(Path);

    /// <summary>Runs now, and again whenever anything in the form changes.</summary>
    public void OnChange(Action draw)
    {
        draw();
        _draw += draw;
    }

    internal void Draw() => _draw?.Invoke();

    /// <summary>An answer that's final once given: a choice, a date.</summary>
    internal void Answer(BdJson? value)
    {
        Set(value);
        Commit();
    }

    internal string Part(string key) => Value?[key]?.StringValue ?? "";

    /// <summary>One key of a value that's an object: an address's city.</summary>
    internal void SetPart(string key, BdJson value)
    {
        var parts = Value?.ObjectValue is { } has ? new OrderedDictionary<string, BdJson>(has) : [];
        parts[key] = value;
        Set(new BdJson.Obj(parts));
    }

    /// <summary>Tells a screen reader what this is for: the field's label, or a part of it, with its help and error.</summary>
    internal T Describe<T>(T element, string? part = null) where T : FrameworkElement
    {
        var label = Field.Label.Length > 0 ? Field.Label : Field.Placeholder ?? "";
        element.Named(part is null ? label : label.Length > 0 ? $"{label}, {part}" : part);
        var required = BdFormView.MarkedRequired(Field);
        AutomationProperties.SetIsRequiredForForm(element, required);
        // A group can't be marked required, so it says so.
        if (required && element is FieldGroup) element.Named($"{label}, {Strings.RequiredHint}");
        OnChange(() => AutomationProperties.SetHelpText(element, string.Join(". ", new[] { Error, Field.HelpText }.Where(text => !string.IsNullOrEmpty(text)))));
        return element;
    }

    /// <summary>A red edge while there's an error. The words under the field say which.</summary>
    internal T MarkErrors<T>(T control) where T : Control
    {
        OnChange(() =>
        {
            if (Error is not null) control.SetResourceReference(Control.BorderBrushProperty, Theme.Bad);
            else control.ClearValue(Control.BorderBrushProperty);
        });
        return control;
    }

    internal FieldGroup Group(UIElement child) => Describe(new FieldGroup(child));
}

/// <summary>
/// Replace how an element type, or one field, is drawn. Its label, help and
/// error are still drawn around it.
/// </summary>
/// <example><code>
/// form.Renderers = new BdFieldRenderers().ForType("star_rating", field => new MyStars(field));
/// </code></example>
public sealed class BdFieldRenderers
{
    private readonly Dictionary<string, Func<BdFieldContext, FrameworkElement>> _byType = [];
    private readonly Dictionary<string, Func<BdFieldContext, FrameworkElement>> _byField = [];

    public BdFieldRenderers ForType(string type, Func<BdFieldContext, FrameworkElement> draw)
    {
        _byType[type] = draw;
        return this;
    }

    /// <param name="idOrKey">The field's id, or its output key.</param>
    public BdFieldRenderers ForField(string idOrKey, Func<BdFieldContext, FrameworkElement> draw)
    {
        _byField[idOrKey] = draw;
        return this;
    }

    internal Func<BdFieldContext, FrameworkElement>? For(BdFormField field) =>
        _byField.GetValueOrDefault(field.Id)
        ?? (field.Key is { } key ? _byField.GetValueOrDefault(key) : null)
        ?? _byType.GetValueOrDefault(field.Type);
}

/// <summary>What the parts of one form share.</summary>
internal sealed class FormHost(BdFormController form, BdForm view)
{
    internal BdFormController Form { get; } = form;
    internal BdFormStrings Strings { get; } = view.Strings;
    internal BdFieldRenderers? Renderers { get; } = view.Renderers;
    internal string RequiredMarker { get; } = view.RequiredMarker;
    internal string IconHost { get; } = view.IconHost.TrimEnd('/');
    internal bool Grouped { get; } = view.Grouped;

    /// <summary>Where each field is drawn, by its path, to go to the first with an error.</summary>
    internal Dictionary<string, FrameworkElement> Places { get; } = [];
}
