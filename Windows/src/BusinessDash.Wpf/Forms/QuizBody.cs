using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using BusinessDash.Forms;

namespace BusinessDash.Wpf;

/// <summary>
/// A quiz being taken. A question is built when it comes up and then drawn
/// over, since the clock changes the screen twice a second.
/// </summary>
internal sealed class QuizBody
{
    private readonly BdQuiz _view;
    private readonly BdQuizController _quiz;
    private readonly FormRoot _root;
    private readonly StackPanel _main = new();
    private readonly TextBlock _error = Look.Live(Theme.Bad, urgent: true).Below(16);
    private readonly Columns _actions = new(140);
    private readonly QuizTimer _timer = new();
    private readonly ProgressBar _progress = new() { Height = 6, Maximum = 100 };
    private readonly TextBlock _position = Look.Text(null, weight: FontWeights.SemiBold);
    private readonly TextBlock _note = Look.Text(null, Theme.Quiet);
    private readonly TextBlock _notice = Look.Text(null, Theme.Quiet);
    private readonly StackPanel _progressView;
    private readonly List<(BdQuizActionId Id, Button Button, TextBlock Words)> _buttons = [];
    private readonly List<Action<BdQuizScreen>> _draws = [];
    private BdQuizScreen _screen;
    private (BdQuizConfig? Config, BdQuizPhase Phase, int Index) _shown;

    internal QuizBody(BdQuiz view, BdQuizController quiz, FormRoot root)
    {
        (_view, _quiz, _root, _screen) = (view, quiz, root, quiz.Screen);
        _progressView = new StackPanel { Margin = new Thickness(0, 0, 0, 16) }.With(
            new WrapPanel().With(Spaced(_position), _note), _progress.Below(6));
        _notice.Margin = new Thickness(0, 0, 0, 16);
        View = new StackPanel().With(_timer, _progressView, _notice, _main, _error, _actions.Below(20));

        static TextBlock Spaced(TextBlock text)
        {
            text.Margin = new Thickness(0, 0, 12, 0);
            return text;
        }
    }

    internal FrameworkElement View { get; }

    internal void Draw()
    {
        var screen = _screen = _quiz.Screen;
        // On the page with every question the place never changes.
        var place = (_quiz.Config, screen.Phase, screen.Phase == BdQuizPhase.All ? 0 : _quiz.State.Index);
        var moved = place != _shown;
        if (moved) Build(screen);
        _timer.Draw(screen.Timer);
        _progressView.ShowIf(screen.Progress is not null);
        if (screen.Progress is { } progress)
        {
            _position.Text = progress.Text;
            _note.Text = progress.Note ?? "";
            _progress.Value = progress.Percent;
            _progress.Named(progress.Text);
        }

        _notice.ShowIf(screen.Notice is not null);
        _notice.Text = screen.Notice ?? "";
        foreach (var draw in _draws) draw(screen);
        _error.Say(screen.Error);
        DrawActions(screen);
        if (!moved) return;
        var before = _shown;
        _shown = place;
        if (before.Config is not null) GoTo(screen, before.Phase);
    }

    /// <summary>After a step: the focus goes where the next thing is, so the keyboard alone gets through the quiz.</summary>
    private void GoTo(BdQuizScreen screen, BdQuizPhase from)
    {
        if (screen.Phase == BdQuizPhase.Feedback && from == BdQuizPhase.Question)
        {
            // The answer stays in view, with its verdict under it.
            _view.Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                if (_buttons.Count == 0) return;
                _buttons[^1].Button.BringIntoView();
                _buttons[^1].Button.Focus();
            });
            return;
        }

        _root.ToTop();
        (screen.Phase is BdQuizPhase.Question or BdQuizPhase.All ? (FrameworkElement)_main : _actions).FocusFirst();
    }

    private void Build(BdQuizScreen screen)
    {
        _main.Children.Clear();
        _draws.Clear();
        switch (screen.Phase)
        {
            case BdQuizPhase.Empty:
                _main.Children.Add(Look.Text(screen.Empty, Theme.Quiet));
                break;
            case BdQuizPhase.Ready:
                _main.With(
                    Pictures.Glyph(screen.Ready!.Icon == "hourglass" ? Pictures.Hourglass : Pictures.Clock, 40, Theme.AccentText),
                    Centered(Look.Heading(screen.Ready.Title, 1.4, AutomationHeadingLevel.Level2)).Below(12),
                    Centered(Look.Text(screen.Ready.Body, Theme.Quiet)).Below(8));
                break;
            case BdQuizPhase.Done:
                _main.Children.Add(Done(screen.Done!));
                break;
            default:
                foreach (var index in Enumerable.Range(0, screen.Questions.Count))
                {
                    _main.Children.Add(Question(screen.Questions[index], index, screen.Phase == BdQuizPhase.All).Below(index == 0 ? 0 : 28));
                }

                if (screen.Feedback is { } feedback) _main.Children.Add(Feedback(feedback, announce: true).Below(16));
                break;
        }
    }

    private static TextBlock Centered(TextBlock text)
    {
        text.TextAlignment = TextAlignment.Center;
        return text;
    }

    // Buttons

    private void DrawActions(BdQuizScreen screen)
    {
        if (!_buttons.Select(button => button.Id).SequenceEqual(screen.Actions.Select(action => action.Id)))
        {
            _actions.Children.Clear();
            _buttons.Clear();
            foreach (var action in screen.Actions)
            {
                var words = Look.Text(null);
                var id = action.Id;
                var button = action.Primary ? Look.MainButton(words, () => Do(id)) : Look.Button(words, () => Do(id));
                button.HorizontalAlignment = HorizontalAlignment.Stretch;
                _buttons.Add((id, button, words));
                _actions.Children.Add(button);
            }
        }

        foreach (var (action, (_, button, words)) in screen.Actions.Zip(_buttons))
        {
            words.Text = action.Label;
            button.Named(action.Label);
        }
    }

    private void Do(BdQuizActionId id)
    {
        // Pressed while BD is answering: it stays where it is, and does nothing.
        if (_quiz.Screen.Actions.FirstOrDefault(action => action.Id == id) is not { Enabled: true }) return;
        if (id == BdQuizActionId.SignIn) _view.RequestSignIn();
        else _ = _quiz.PerformAsync(id);
    }

    internal void DoMain()
    {
        if (_quiz.Screen.Actions.FirstOrDefault(action => action.Primary) is { } main) Do(main.Id);
    }

    // Questions

    private FrameworkElement Question(BdQuizQuestion question, int index, bool numbered)
    {
        var id = question.Field.Id;
        var words = numbered ? $"{question.Number}. {question.Label}" : question.Label;
        var heading = Look.Heading(words, 1.2, AutomationHeadingLevel.Level2);
        heading.Margin = new Thickness(0, 0, 0, 10);
        var parts = new StackPanel().With(heading);
        var group = Guid.NewGuid().ToString();
        BdQuizQuestion Now() => _screen.Questions[index];
        foreach (var at in Enumerable.Range(0, question.Choices?.Count ?? 0))
        {
            var choice = question.Choices![at];
            parts.Children.Add(Choice(
                choice.Letter, choice.Label, question.Multiple, group, () => (Now().Choices![at].Selected, Now().Choices![at].State),
                () => _quiz.Choose(id, choice.Label), () => Now().Locked));
        }

        if (question.Choices is null) parts.Children.Add(Typed(question, Now));
        if (question.DontKnow is { } unsure)
        {
            parts.Children.Add(Choice(
                "?", unsure.Label, false, question.Multiple ? group + "?" : group, () => (Now().DontKnow!.Selected, Now().DontKnow!.State),
                () => _quiz.ChooseDontKnow(id), () => Now().Locked));
        }

        var error = Look.Live(Theme.Bad, urgent: true).Below(6);
        _draws.Add(_ => error.Say(Now().Error));
        var all = new FieldGroup(parts.With(error)).Named(question.Field.Required ? $"{words}, required" : words);
        return all;
    }

    /// <summary>A lettered choice. A tick or a cross says how it went, not only its color.</summary>
    private Border Choice(string letter, string label, bool multiple, string group, Func<(bool Selected, BdQuizChoiceState State)> now, Action pick, Func<bool> locked)
    {
        var mark = Look.Text(null, weight: FontWeights.Bold);
        mark.Margin = new Thickness(8, 0, 0, 0);
        mark.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(mark, Dock.Right);
        var tag = Look.Text(letter, Theme.Quiet, weight: FontWeights.SemiBold);
        tag.Margin = new Thickness(0, 0, 10, 0);
        tag.VerticalAlignment = VerticalAlignment.Center;
        var words = Look.Text(label);
        words.VerticalAlignment = VerticalAlignment.Center;
        ToggleButton button = multiple ? new CheckBox() : new RadioButton { GroupName = group };
        button.Content = new DockPanel().With(tag, mark, words);
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        FieldControls.Choice(button, () => now().Selected, () =>
        {
            // Locked: put it back, and the one it turned off.
            if (locked()) Draw();
            else pick();
        });
        var card = Look.Card(button, 10);
        card.Margin = new Thickness(0, 0, 0, 8);
        _draws.Add(_ =>
        {
            var (selected, state) = now();
            var (color, sign, said) = state switch
            {
                BdQuizChoiceState.Correct => (Theme.Good, "✓", $", {_quiz.Config.Words.Correct}"),
                BdQuizChoiceState.Incorrect => (Theme.Bad, "✕", $", {_quiz.Config.Words.Incorrect}"),
                BdQuizChoiceState.Selected => (Theme.Accent, "", ""),
                _ => (Theme.Line, "", ""),
            };
            button.IsChecked = selected;
            // Not disabled: the keyboard still reaches it to have it read, and it doesn't turn gray.
            button.IsHitTestVisible = !locked();
            mark.Text = sign;
            mark.Paint(TextBlock.ForegroundProperty, color);
            words.Paint(TextBlock.ForegroundProperty, state == BdQuizChoiceState.Dimmed ? Theme.Quiet : Theme.Text);
            var thick = state is BdQuizChoiceState.Correct or BdQuizChoiceState.Incorrect or BdQuizChoiceState.Selected;
            card.Paint(Border.BorderBrushProperty, color);
            card.BorderThickness = new Thickness(thick ? 2 : 1);
            card.Padding = new Thickness(thick ? 9 : 10);
            button.Named($"{letter}, {label}{said}");
        });
        return card;
    }

    /// <summary>An answer that isn't lettered: words, a number, yes or no, a list.</summary>
    private FrameworkElement Typed(BdQuizQuestion question, Func<BdQuizQuestion> now)
    {
        var field = question.Field;
        string Text() => now().Value switch
        {
            BdJson.Str text => text.Value,
            BdJson.Num number => BdJS.String(number.Value),
            _ => "",
        };
        void Name(FrameworkElement element)
        {
            element.Named(question.Label);
            AutomationProperties.SetIsRequiredForForm(element, field.Required);
        }

        switch (field.Type)
        {
            case "boolean":
                var words = _quiz.Config.Words;
                var group = Guid.NewGuid().ToString();
                var row = new Columns(100, wanted: 2);
                foreach (var (value, label) in new[] { (true, words.Yes), (false, words.No) })
                {
                    var button = new RadioButton { GroupName = group, Content = Look.Text(label) }.AsToggle().Named(label);
                    button.HorizontalAlignment = HorizontalAlignment.Stretch;
                    bool On() => now().Value?.BoolValue == value;
                    FieldControls.Choice(button, On, () =>
                    {
                        if (now().Locked) Draw();
                        else _quiz.SetAnswer(field.Id, value);
                    });
                    _draws.Add(_ =>
                    {
                        button.IsChecked = On();
                        button.Content = Look.Text(On() ? $"✓ {label}" : label);
                        button.IsHitTestVisible = !now().Locked;
                    });
                    row.Children.Add(button);
                }

                return row;
            case "select":
                var options = BdOption.Of(field);
                var list = FieldControls.Drop(options, field.Placeholder ?? "—", Text, value => _quiz.SetAnswer(field.Id, value));
                Name(list);
                _draws.Add(_ => list.IsEnabled = !now().Locked);
                return list;
            default:
                var number = field.Type is "number" or "currency" or "slider";
                var tall = field.Type is "textarea" or "richtext" or "rich_text_input";
                var (view, box) = FieldControls.Box(field.Placeholder, number ? BdInputKind.Number : BdInputKind.Text, tall ? 4 : 1, tall ? 12 : 1);
                box.Text = Text();
                Name(box);
                box.TextChanged += (_, _) => _quiz.SetAnswer(field.Id, number ? BdNumeric.QuizAnswer(box.Text) : box.Text);
                if (tall)
                {
                    // Enter is a new line here, so Ctrl+Enter goes on.
                    box.PreviewKeyDown += (_, e) =>
                    {
                        if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.Control) return;
                        e.Handled = true;
                        DoMain();
                    };
                }

                _draws.Add(_ =>
                {
                    box.IsReadOnly = now().Locked;
                    if (now().Error is not null) box.SetResourceReference(Control.BorderBrushProperty, Theme.Bad);
                    else box.ClearValue(Control.BorderBrushProperty);
                });
                return view;
        }
    }

    // Verdicts and results

    private static string Color(BdQuizTone tone) => tone switch
    {
        BdQuizTone.Correct => Theme.Good,
        BdQuizTone.Partial => Theme.Partly,
        BdQuizTone.Incorrect => Theme.Bad,
        BdQuizTone.Pending => Theme.Waiting,
        _ => Theme.Quiet,
    };

    private static StackPanel Labelled(string label, string text) =>
        new StackPanel().With(Look.Text(label, Theme.Quiet), Look.Text(text)).Below(10);

    private static Border Feedback(BdQuizFeedback feedback, bool announce = false)
    {
        var color = Color(feedback.Badge.Tone);
        var badge = Look.Live(color, urgent: true, size: 1.1);
        badge.FontWeight = FontWeights.SemiBold;
        if (!announce) AutomationProperties.SetLiveSetting(badge, AutomationLiveSetting.Off);
        var parts = new StackPanel().With(
            badge,
            feedback.Accuracy is null ? null : Look.Text(feedback.Accuracy, Theme.Quiet),
            Labelled(feedback.AnswerLabel, feedback.Answer),
            feedback.Accepted is null ? null : Labelled(feedback.AcceptedLabel, feedback.Accepted),
            feedback.Why is null ? null : Labelled(feedback.WhyLabel, feedback.Why));
        foreach (var note in feedback.Selected) parts.Children.Add(Labelled(note.Option, note.Explanation));
        if (feedback.Others is { } others)
        {
            parts.Children.Add(Look.Text(others.Label, weight: FontWeights.SemiBold).Below(14));
            foreach (var note in others.Items) parts.Children.Add(Labelled(note.Option, note.Explanation));
        }

        // Once it's on screen: a screen reader can't hear about what isn't there.
        if (announce) badge.Loaded += (_, _) => badge.Say(feedback.Badge.Label);
        else badge.Say(feedback.Badge.Label);
        return Look.Card(parts).Paint(Border.BorderBrushProperty, color);
    }

    private static FrameworkElement Done(BdQuizDone done)
    {
        var parts = new StackPanel();
        if (done is not BdQuizDone.Results results)
        {
            var (title, body) = done switch
            {
                BdQuizDone.Submitted sent => (sent.Title, sent.Body),
                BdQuizDone.Locked locked => (locked.Title, locked.Body),
                _ => ("", ""),
            };
            var words = Centered(Look.Live(Theme.Text)).Below(8);
            words.Loaded += (_, _) => words.Say(body);
            return parts.With(
                Pictures.Glyph(done is BdQuizDone.Locked ? Pictures.Lock : Pictures.Check, 40, Theme.AccentText),
                Centered(Look.Text(done.Eyebrow, Theme.AccentText, weight: FontWeights.SemiBold)).Below(12),
                Centered(Look.Heading(title, 1.5, AutomationHeadingLevel.Level2)).Below(4),
                words);
        }

        var summary = Centered(Look.Live(results.Passed switch { true => Theme.Good, false => Theme.Bad, _ => Theme.Text }, size: 1.2)).Below(4);
        summary.FontWeight = FontWeights.SemiBold;
        summary.Loaded += (_, _) => summary.Say(results.Summary);
        parts.With(
            Centered(Look.Text(results.Eyebrow, Theme.AccentText, weight: FontWeights.SemiBold)),
            Centered(Look.Heading(results.Score, 3, AutomationHeadingLevel.Level2)),
            results.Tally is null ? null : Centered(Look.Text(results.Tally, Theme.Quiet)),
            summary,
            results.Message is null ? null : Centered(Look.Text(results.Message)).Below(4),
            results.Timing is null ? null : Centered(Look.Text(results.Timing, Theme.Quiet)).Below(4));
        foreach (var (index, item) in results.Items.Index())
        {
            var verdict = Look.Text(item.Feedback.Badge.Label, Color(item.Tone), weight: FontWeights.SemiBold);
            parts.Children.Add(new Expander
            {
                Header = new StackPanel().With(Look.Text($"{item.Number}. {item.Label}"), verdict),
                Content = Feedback(item.Feedback), MinHeight = BdColumns.Target,
            }.Named($"{item.Number}. {item.Label}, {item.Feedback.Badge.Label}").Below(index == 0 ? 20 : 8));
        }

        return parts;
    }
}

/// <summary>The time left, or the time taken. It speaks up at the last minute, and not every half second.</summary>
internal sealed class QuizTimer : ContentControl
{
    private readonly TextBlock _label = Look.Text(null);
    private readonly TextBlock _value = Look.Text(null, size: 1.2, weight: FontWeights.SemiBold);
    private readonly TextBlock _paused = Look.Text(null, Theme.Quiet);
    private readonly ProgressBar _left = new() { Height = 4, Maximum = 100 };
    private readonly TextBlock _warning = Look.Live(Theme.Bad, urgent: true);
    private readonly Border _card;
    private bool _warned;

    internal QuizTimer()
    {
        Focusable = false;
        _value.Margin = new Thickness(12, 0, 0, 0);
        _paused.Margin = new Thickness(12, 0, 0, 0);
        _label.VerticalAlignment = _paused.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(_value, Dock.Right);
        DockPanel.SetDock(_paused, Dock.Right);
        _card = Look.Card(new StackPanel().With(new DockPanel().With(_value, _paused, _label), _left.Below(8), _warning.Below(6)), 12);
        _card.Margin = new Thickness(0, 0, 0, 16);
        Content = _card;
    }

    internal void Draw(BdQuizTimer? timer)
    {
        this.ShowIf(timer is not null);
        if (timer is null) return;
        _label.Text = timer.Label;
        _value.Text = timer.Value;
        _paused.Text = timer.PausedLabel;
        _paused.ShowIf(timer.Paused);
        _left.ShowIf(timer.Progress is not null);
        _left.Value = timer.Progress ?? 0;
        _left.Named($"{timer.Label}, {timer.Value}");
        if (timer.Warning != _warned)
        {
            _warned = timer.Warning;
            _card.Paint(Border.BorderBrushProperty, _warned ? Theme.Bad : Theme.Line);
            _value.Paint(TextBlock.ForegroundProperty, _warned ? Theme.Bad : Theme.Text);
            // Said once: the seconds after it would never stop.
            _warning.Say(_warned ? $"{timer.Label}: {timer.Value}" : null);
        }
    }
}
