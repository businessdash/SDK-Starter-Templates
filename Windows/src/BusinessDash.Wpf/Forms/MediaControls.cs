using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BusinessDash.Forms;
using Microsoft.Win32;

namespace BusinessDash.Wpf;

internal static partial class FieldControls
{
    /// <summary>
    /// A button that opens the file dialog, and takes files dropped on it.
    /// Files are read away from the UI thread, after the field has agreed to
    /// their type and size.
    /// </summary>
    private static FrameworkElement Chooser(BdFieldContext field, string words, IReadOnlyList<string>? allowed, Func<int> room, Action<IReadOnlyList<BdPickedFile>> take)
    {
        var strings = field.Strings;
        var place = new Border
        {
            AllowDrop = true, Background = Brushes.Transparent, CornerRadius = Look.Corner, BorderThickness = new Thickness(1), Padding = new Thickness(12),
        }.Paint(Border.BorderBrushProperty, Theme.Line);
        Button button = null!;
        button = Look.Button(new DockPanel().With(Pictures.Glyph(Pictures.File), Padded(Look.Text(words))), Choose);
        field.Describe(button, words);
        var hint = Padded(Look.Text(strings.DropFiles, Theme.Quiet));
        hint.VerticalAlignment = VerticalAlignment.Center;
        place.Child = new WrapPanel().With(button, hint);
        place.DragOver += (_, e) =>
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) && button.IsEnabled ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        };
        place.Drop += (_, e) =>
        {
            e.Handled = true;
            if (e.Data.GetData(DataFormats.FileDrop) is string[] paths && button.IsEnabled) _ = AddAsync(paths);
        };
        return place;

        void Choose()
        {
            var dialog = new OpenFileDialog { Filter = BdFileTypes.DialogFilter(allowed), Multiselect = room() > 1, Title = field.Field.Label };
            if (dialog.ShowDialog(Window.GetWindow(place)) == true) _ = AddAsync(dialog.FileNames);
        }

        async Task AddAsync(string[] paths)
        {
            button.IsEnabled = false;
            var files = new List<BdPickedFile>();
            Action? complain = null;
            try
            {
                await ReadAsync();
            }
            finally
            {
                button.IsEnabled = true;
            }

            if (files.Count > 0) take(files);
            // Taking the good ones clears the field's error, so the bad one's comes last.
            complain?.Invoke();

            async Task ReadAsync()
            {
                // One more than fits is enough for the field to say there are too many.
                foreach (var path in paths.Take(room() + 1))
                {
                    var name = Path.GetFileName(path);
                    try
                    {
                        var type = BdFileTypes.Mime(name);
                        var size = await Task.Run(() => new FileInfo(path).Length);
                        if (field.Form.Refusal(field.Path, name, type, size) is not null)
                        {
                            complain = () => field.Form.Refusal(field.Path, name, type, size);
                            continue;
                        }

                        files.Add(new BdPickedFile(await Task.Run(() => File.ReadAllBytesAsync(path)), name, type));
                    }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                    {
                        complain = () => field.Form.Problem(field.Path, $"Couldn't read \"{name}\".");
                    }
                }
            }
        }
    }

    private static T Padded<T>(T element) where T : FrameworkElement
    {
        element.Margin = new Thickness(8, 0, 0, 0);
        return element;
    }

    private static FrameworkElement Files(BdFieldContext field)
    {
        var config = field.Field.FileConfig;
        IReadOnlyList<BdJson> Now() => field.Value?.ArrayValue ?? [];
        int Room() => Math.Max(Math.Max(config?.MaxFiles ?? 1, 1) - Now().Count, 0);
        var list = new StackPanel();
        var chooser = Chooser(field, field.Strings.ChooseFiles, config?.AllowedTypes, Room, files => field.Form.AddFiles(field.Path, files));
        IReadOnlyList<BdJson>? shown = null;
        field.OnChange(() =>
        {
            chooser.ShowIf(Room() > 0);
            if (shown is not null && Now().SequenceEqual(shown)) return;
            shown = Now();
            list.Children.Clear();
            foreach (var (index, file) in shown.Index()) list.Children.Add(FileRow(field, file, index));
        });
        return field.Group(new StackPanel().With(list, chooser));
    }

    private static FrameworkElement FileRow(BdFieldContext field, BdJson file, int index)
    {
        var strings = field.Strings;
        var name = file["name"]?.StringValue ?? "File";
        var remove = Look.Button(Pictures.Glyph(Pictures.Cross, 14), () => field.Form.RemoveFile(field.Path, index)).Named($"{strings.RemoveFile} {name}");
        remove.ToolTip = strings.RemoveFile;
        remove.Padding = new Thickness(8);
        DockPanel.SetDock(remove, Dock.Right);
        var picture = field.Form.PendingFile(file) is { } local && local.MimeType.StartsWith("image/", StringComparison.Ordinal)
            ? Pictures.Local(local, 40, 40)
            : Pictures.Glyph(Pictures.File, 24, Theme.Quiet);
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 8, 0) }.With(
            Look.Text(name),
            Look.Text(string.Join(" · ", new[]
            {
                file["size"]?.DoubleValue is { } size ? BdFileTypes.SizeText(size) : null,
                BdFormRules.IsPendingUpload(file) ? strings.UploadsOnSubmit : null,
            }.OfType<string>()), Theme.Quiet));
        var row = Look.Card(new DockPanel().With(remove, picture, words), 8);
        row.Margin = new Thickness(0, 0, 0, 8);
        return row;
    }

    private static FrameworkElement ImageInput(BdFieldContext field)
    {
        var strings = field.Strings;
        var config = field.Field.ImageInputConfig;
        BdPickedFile? Pending() => BdFormRules.IsPendingUpload(field.Value) ? field.Form.PendingFile(field.Value) : null;
        var chooser = Chooser(
            field, strings.ChooseImage, config?.AllowedTypes ?? ["image/*"], () => 1, files => field.Form.SetImage(field.Path, files[0]));
        var address = Box(
            field, () => field.Text, text => field.Set(text), Filled(field.Field.Placeholder) ?? "https://example.com/image.png",
            strings.PasteURL, BdInputKind.Url,
            // A picked file isn't an address: the box stays empty beside it.
            same: text => text == field.Text || (Pending() is not null && text.Length == 0)).View;

        var parts = new StackPanel();
        if (config?.Sources is null or "both")
        {
            var url = false;
            var group = Guid.NewGuid().ToString();
            void Switch(bool toUrl)
            {
                url = toUrl;
                chooser.ShowIf(!url);
                address.ShowIf(url);
            }

            var upload = Choice(new RadioButton { GroupName = group, Content = Look.Text(strings.Upload) }.AsToggle(), () => !url, () => Switch(false)).Named(strings.Upload);
            var paste = Choice(new RadioButton { GroupName = group, Content = Look.Text(strings.PasteURL) }.AsToggle(), () => url, () => Switch(true)).Named(strings.PasteURL);
            Switch(false);
            parts.With(new Flow().With(upload, paste), chooser.Below(Look.Gap), address.Below(Look.Gap));
        }
        else
        {
            parts.Children.Add(config.Sources == "url" ? address : chooser);
        }

        var note = Look.Text(null, Theme.Quiet);
        var preview = new Border { MaxHeight = 220, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 8) };
        var clear = Look.Button(strings.Clear, () => field.Answer(BdJson.Of("")));
        var chosen = new StackPanel().With(preview, note, clear).Below(12);
        parts.Children.Add(chosen);
        object? drawn = null;
        field.OnChange(() =>
        {
            var pending = Pending();
            object? now = (object?)pending ?? (field.Value?.StringValue is { } text ? BdFormRules.SafeHttpUrl(text) : null);
            chosen.ShowIf(now is not null);
            note.ShowIf(pending is not null);
            if (pending is not null) note.Text = $"{pending.Name} · {strings.UploadsOnSubmit}";
            if (Equals(now, drawn)) return;
            drawn = now;
            preview.Child = config?.ShowPreview == false ? null : now switch
            {
                BdPickedFile file => Pictures.Local(file, stretch: Stretch.Uniform),
                string url => Pictures.Web(url, stretch: Stretch.Uniform),
                _ => null,
            };
        });
        return field.Group(parts);
    }

    /// <summary>
    /// A card on file, or a deposit. The app's payment handler shows Stripe's
    /// own page: card numbers never pass through this control.
    /// </summary>
    private static FrameworkElement Card(BdFieldContext field)
    {
        var strings = field.Strings;
        var config = field.Field.PaymentConfig;
        var amount = BdFormView.DepositText(config);
        var title = Padded(Look.Text(config?.Mode != "deposit" ? strings.CardOnFile : amount is null ? strings.Deposit : $"{strings.Deposit} · {amount}", weight: FontWeights.SemiBold));
        var saved = Look.Live(Theme.Good).Below(8);
        var words = Filled(config?.ButtonLabel) ?? strings.AddCard;
        Button button = null!;
        button = field.Describe(Look.Button(words, () => _ = CollectAsync()), words).Below(12);
        field.OnChange(() => saved.Say(field.Text.Length > 0 ? $"✓ {strings.CardSaved}" : null));
        return new StackPanel().With(
            new DockPanel().With(Pictures.Glyph(Pictures.Card, 22, Theme.AccentText), title),
            string.IsNullOrEmpty(config?.Description) ? null : Look.Text(config.Description, Theme.Quiet).Below(8),
            saved, button);

        async Task CollectAsync()
        {
            button.IsEnabled = false;
            // It never throws: a problem shows on the field.
            await field.Form.CollectPaymentAsync(field.Path);
            button.IsEnabled = true;
        }
    }
}
