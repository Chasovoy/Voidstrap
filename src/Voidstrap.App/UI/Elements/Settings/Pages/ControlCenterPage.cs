using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Voidstrap.Advisor;

namespace Voidstrap.UI.Elements.Settings.Pages;

public sealed class ControlCenterPage : Wpf.Ui.Controls.UiPage
{
    private readonly StackPanel _root = new() { Margin = new Thickness(4, 4, 18, 24) };
    private readonly TextBlock _score = new() { FontSize = 28, FontWeight = FontWeights.SemiBold };
    private readonly TextBlock _headline = new() { FontSize = 16, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _summary = new()
    {
        Margin = new Thickness(0, 8, 0, 12),
        TextWrapping = TextWrapping.Wrap,
        Opacity = 0.85,
    };
    private readonly WrapPanel _presets = new();
    private readonly StackPanel _findings = new() { Margin = new Thickness(0, 14, 0, 0) };
    private readonly StackPanel _knobs = new() { Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBlock _status = new() { Margin = new Thickness(0, 10, 0, 0), TextWrapping = TextWrapping.Wrap };

    private bool _russian;
    private string _report = "";

    public ControlCenterPage()
    {
        Title = "Control";
        Content = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = _root,
        };
        Loaded += (_, _) => Refresh();
    }

    private void Refresh()
    {
        try
        {
            _russian = ControlAdvisor.IsRussian(null);
            Title = _russian ? "Контроль" : "Control";
            ControlReport report = CreateReport();
            _report = ControlAdvisor.Format(report);
            Build(report);
            _status.Text = "";
        }
        catch (Exception exception)
        {
            _status.Text = exception.Message;
        }
    }

    private ControlReport CreateReport()
    {
        Dictionary<string, string?> settings = ControlCenterBridge.ReadSettings(App.Settings.Prop);
        Dictionary<string, string?> flags = ControlCenterBridge.ReadFlags(App.FastFlags.Prop);
        return ControlAdvisor.Analyze(settings, flags, Environment.ProcessorCount, _russian);
    }

    private void Build(ControlReport report)
    {
        _root.Children.Clear();
        _score.Text = report.Score.ToString(CultureInfo.InvariantCulture) + " / 100";
        _headline.Text = report.Headline;
        _summary.Text = report.Summary;
        _root.Children.Add(_score);
        _root.Children.Add(_headline);
        _root.Children.Add(_summary);

        StackPanel actions = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        actions.Children.Add(MakeButton(_russian ? "Обновить разбор" : "Refresh", (_, _) => Refresh()));
        actions.Children.Add(MakeButton(_russian ? "Копировать отчёт" : "Copy report", (_, _) => CopyReport()));
        int safeFixCount = ControlAdvisor.GetSafeFixes(report).Count;
        if (safeFixCount > 0)
        {
            string fixLabel = _russian
                ? "Исправить безопасные проблемы (" + safeFixCount.ToString(CultureInfo.InvariantCulture) + ")"
                : "Apply safe fixes (" + safeFixCount.ToString(CultureInfo.InvariantCulture) + ")";
            actions.Children.Add(MakeButton(fixLabel, (_, _) => ApplySafeFixes()));
        }
        _root.Children.Add(actions);

        _presets.Children.Clear();
        foreach (ControlPreset preset in report.Presets)
        {
            string id = preset.Id;
            Button button = MakeButton(preset.Title, (_, _) => ApplyPreset(id));
            button.ToolTip = preset.Summary;
            button.Margin = new Thickness(0, 0, 8, 8);
            _presets.Children.Add(button);
        }

        _root.Children.Add(Section(_russian ? "Пресеты" : "Presets"));
        _root.Children.Add(_presets);
        foreach (ControlPreset preset in report.Presets)
        {
            _root.Children.Add(
                new TextBlock
                {
                    Text = preset.Title + " — " + preset.Summary,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 0, 0, 6),
                    Opacity = 0.8,
                }
            );
        }

        _findings.Children.Clear();
        _root.Children.Add(Section(_russian ? "Разбор" : "Analysis"));
        if (report.Findings.Count == 0)
        {
            _findings.Children.Add(new TextBlock { Text = _russian ? "Замечаний нет." : "Nothing to flag.", Opacity = 0.8 });
        }

        foreach (ControlFinding finding in report.Findings)
        {
            _findings.Children.Add(Card(finding));
        }

        _root.Children.Add(_findings);
        _knobs.Children.Clear();
        _root.Children.Add(Section(_russian ? "Что означает каждая настройка" : "What each setting does"));
        foreach (ControlKnob knob in report.Knobs)
        {
            _knobs.Children.Add(
                new TextBlock
                {
                    Text = knob.Key + " = " + knob.Value,
                    FontWeight = FontWeights.SemiBold,
                    Margin = new Thickness(0, 8, 0, 0),
                    TextWrapping = TextWrapping.Wrap,
                }
            );
            _knobs.Children.Add(new TextBlock { Text = knob.Help, Opacity = 0.8, TextWrapping = TextWrapping.Wrap });
        }

        _root.Children.Add(_knobs);
        _root.Children.Add(_status);
    }

    private void ApplySafeFixes()
    {
        try
        {
            _russian = ControlAdvisor.IsRussian(null);
            ControlReport report = CreateReport();
            IReadOnlyList<ControlSettingChange> changes = ControlCenterBridge.PreviewSafeFixes(
                App.Settings.Prop,
                report
            );
            if (changes.Count == 0)
            {
                _status.Text = _russian ? "Безопасных изменений не требуется." : "No safe changes are needed.";
                return;
            }

            string details = string.Join(
                Environment.NewLine,
                changes.Select(change => change.Key + ": " + change.Current + " → " + change.Next)
            );
            string prompt = (_russian
                ? "Будут исправлены только безопасные настройки запуска и производительности:"
                : "Only safe launch and performance settings will be adjusted:")
                + Environment.NewLine + Environment.NewLine
                + details
                + Environment.NewLine + Environment.NewLine
                + (_russian
                    ? "FastFlags, графика, доступность, приватность, звук и канал Roblox не изменятся."
                    : "FastFlags, graphics, accessibility, privacy, audio, and the Roblox channel will not change.")
                + Environment.NewLine + Environment.NewLine
                + (_russian ? "Применить исправления?" : "Apply these fixes?");

            MessageBoxResult answer = MessageBox.Show(
                prompt,
                _russian ? "Безопасные исправления" : "Safe fixes",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question
            );
            if (answer != MessageBoxResult.Yes)
                return;

            IReadOnlyList<string> changed = ControlCenterBridge.ApplySafeFixes(App.Settings.Prop, report);
            if (changed.Count == 0)
            {
                _status.Text = _russian ? "Настройки уже исправлены." : "The settings are already fixed.";
                return;
            }

            App.Settings.Save();
            Refresh();
            _status.Text = (_russian ? "Исправлено: " : "Fixed: ") + string.Join(", ", changed);
        }
        catch (Exception exception)
        {
            _status.Text = exception.Message;
        }
    }

    private void ApplyPreset(string id)
    {
        try
        {
            IReadOnlyList<ControlSettingChange> changes = ControlCenterBridge.Preview(
                App.Settings.Prop,
                id
            );

            if (changes.Count == 0)
            {
                _status.Text = _russian ? "Этот пресет уже применён." : "This preset is already applied.";
                return;
            }

            string details = string.Join(
                Environment.NewLine,
                changes.Select(change => change.Key + ": " + change.Current + " → " + change.Next)
            );
            string warning = id.Equals(ControlAdvisor.Repair, StringComparison.OrdinalIgnoreCase)
                ? (_russian
                    ? "ВНИМАНИЕ: следующий запуск заново загрузит Roblox и вернёт канал по умолчанию."
                    : "NOTICE: the next launch will download Roblox again and return to the default channel.")
                    + Environment.NewLine + Environment.NewLine
                : "";
            string prompt = warning
                + (_russian ? "Будут изменены только эти настройки:" : "Only these settings will change:")
                + Environment.NewLine + Environment.NewLine
                + details
                + Environment.NewLine + Environment.NewLine
                + (_russian ? "Продолжить?" : "Continue?");
            MessageBoxResult answer = MessageBox.Show(
                prompt,
                _russian ? "Подтверждение пресета" : "Confirm preset",
                MessageBoxButton.YesNo,
                id.Equals(ControlAdvisor.Repair, StringComparison.OrdinalIgnoreCase)
                    ? MessageBoxImage.Warning
                    : MessageBoxImage.Question
            );
            if (answer != MessageBoxResult.Yes)
                return;

            IReadOnlyList<string> changed = ControlCenterBridge.Apply(App.Settings.Prop, id);
            App.Settings.Save();
            Refresh();
            _status.Text = (_russian ? "Сохранено: " : "Saved: ") + string.Join(", ", changed);
        }
        catch (Exception exception)
        {
            _status.Text = exception.Message;
        }
    }

    private void CopyReport()
    {
        try
        {
            Clipboard.SetText(_report);
            _status.Text = _russian ? "Отчёт в буфере обмена." : "Report copied.";
        }
        catch (Exception exception)
        {
            _status.Text = exception.Message;
        }
    }

    private static TextBlock Section(string text) =>
        new()
        {
            Text = text,
            FontSize = 18,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 16, 0, 8),
        };

    private static Button MakeButton(string text, RoutedEventHandler click)
    {
        Button button = new() { Content = text, Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 8, 0) };
        button.Click += click;
        return button;
    }

    private static Border Card(ControlFinding finding)
    {
        Color stripe = finding.Level switch
        {
            ControlLevel.Risk => Color.FromRgb(196, 72, 64),
            ControlLevel.Caution => Color.FromRgb(196, 132, 48),
            ControlLevel.Tip => Color.FromRgb(48, 120, 168),
            _ => Color.FromRgb(96, 112, 128),
        };
        StackPanel body = new();
        body.Children.Add(
            new TextBlock
            {
                Text = finding.Level + " · " + finding.Area,
                FontSize = 11,
                Opacity = 0.7,
            }
        );
        body.Children.Add(
            new TextBlock
            {
                Text = finding.Title,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 4),
            }
        );
        body.Children.Add(new TextBlock { Text = finding.Detail, TextWrapping = TextWrapping.Wrap });
        body.Children.Add(
            new TextBlock
            {
                Text = finding.Suggestion,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 0),
                Opacity = 0.85,
            }
        );
        return new Border
        {
            BorderThickness = new Thickness(3, 0, 0, 0),
            BorderBrush = new SolidColorBrush(stripe),
            Padding = new Thickness(12, 8, 8, 8),
            Margin = new Thickness(0, 0, 0, 8),
            Child = body,
        };
    }
}
