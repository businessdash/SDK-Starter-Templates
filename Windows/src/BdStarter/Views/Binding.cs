using System.Collections;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;

namespace BdStarter.Views;

/// <summary>Visible for true, some text, some items, or something there. With the
/// parameter <c>not</c>, the other way round.</summary>
public sealed class ShowIfConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var there = value switch
        {
            null => false,
            bool yes => yes,
            string text => text.Length > 0,
            ICollection items => items.Count > 0,
            _ => true,
        };
        return there != (parameter as string == "not") ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>
/// <c>v:Say.Text="{Binding Problem}"</c> on a <see cref="TextBlock"/>: shows the text, hides
/// the line when there's none, and has a screen reader say it when it changes.
/// </summary>
public static class Say
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached(
        "Text", typeof(string), typeof(Say), new PropertyMetadata("", OnTextChanged));

    public static string? GetText(TextBlock line) => (string?)line.GetValue(TextProperty);

    public static void SetText(TextBlock line, string? value) => line.SetValue(TextProperty, value);

    private static void OnTextChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        var line = (TextBlock)target;
        line.Text = e.NewValue as string ?? "";
        line.Visibility = line.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetLiveSetting(line, AutomationLiveSetting.Polite);
        if (line.Text.Length > 0)
        {
            UIElementAutomationPeer.CreatePeerForElement(line)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
    }
}

/// <summary><c>v:Scrolling.KeepsEnd="True"</c>: a chat that follows its newest message, unless
/// the person has scrolled up to read.</summary>
public static class Scrolling
{
    public static readonly DependencyProperty KeepsEndProperty = DependencyProperty.RegisterAttached(
        "KeepsEnd", typeof(bool), typeof(Scrolling), new PropertyMetadata(false, OnChanged));

    public static bool GetKeepsEnd(ScrollViewer viewer) => (bool)viewer.GetValue(KeepsEndProperty);

    public static void SetKeepsEnd(ScrollViewer viewer, bool value) => viewer.SetValue(KeepsEndProperty, value);

    private static void OnChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        var viewer = (ScrollViewer)target;
        viewer.ScrollChanged -= OnScrolled;
        if (e.NewValue is true) viewer.ScrollChanged += OnScrolled;
    }

    private static void OnScrolled(object sender, ScrollChangedEventArgs e)
    {
        var viewer = (ScrollViewer)sender;
        var wasAtEnd = e.VerticalOffset - e.VerticalChange
            >= e.ExtentHeight - e.ExtentHeightChange - (e.ViewportHeight - e.ViewportHeightChange) - 8;
        if ((e.ExtentHeightChange != 0 || e.ViewportHeightChange != 0) && wasAtEnd) viewer.ScrollToEnd();
    }
}

/// <summary><c>v:Sheet.TakesFocus="True"</c>: a sheet over a screen takes the keyboard when it
/// opens, and gives it back when it closes.</summary>
public static class Sheet
{
    public static readonly DependencyProperty TakesFocusProperty = DependencyProperty.RegisterAttached(
        "TakesFocus", typeof(bool), typeof(Sheet), new PropertyMetadata(false, OnChanged));

    public static bool GetTakesFocus(FrameworkElement sheet) => (bool)sheet.GetValue(TakesFocusProperty);

    public static void SetTakesFocus(FrameworkElement sheet, bool value) => sheet.SetValue(TakesFocusProperty, value);

    private static void OnChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        var sheet = (FrameworkElement)target;
        IInputElement? before = null;
        sheet.IsVisibleChanged += (_, _) =>
        {
            if (sheet.IsVisible)
            {
                before = Keyboard.FocusedElement;
                sheet.Dispatcher.BeginInvoke(
                    DispatcherPriority.Input, () => sheet.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)));
            }
            else
            {
                before?.Focus();
                before = null;
            }
        };
    }
}
