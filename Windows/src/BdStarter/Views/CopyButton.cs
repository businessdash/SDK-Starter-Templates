using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;

namespace BdStarter.Views;

/// <summary>Copies some text and says so. Hidden while there's no text.</summary>
public sealed class CopyButton : Button
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(CopyButton),
        new PropertyMetadata(null, (button, _) => ((CopyButton)button).ShowOrHide()));

    public CopyButton()
    {
        // The theme styles Button. A class of its own would get no style at all.
        SetResourceReference(StyleProperty, typeof(Button));
        ShowOrHide();
    }

    public string? Text
    {
        get => (string?)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <summary>What it says once copied.</summary>
    public string Done { get; set; } = "Copied";

    protected override void OnClick()
    {
        base.OnClick();
        try
        {
            Clipboard.SetText(Text ?? "");
            Content = Done;
        }
        catch (COMException)
        {
            // Another program is holding the clipboard. Clicking again works.
        }
    }

    private void ShowOrHide() => Visibility = string.IsNullOrEmpty(Text) ? Visibility.Collapsed : Visibility.Visible;
}
