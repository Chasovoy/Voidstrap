using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Voidstrap.Control;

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
            Dictionary<string, string?> settings = ControlCenterBridge.ReadSettings(App.Settings.Prop);
            Dictionary<string, string?> flags = ControlCenterBridge.ReadFlags(App.FastFlags.Prop);
            ControlReport report = ControlAdvisor.Analyze(settings, flags, Environment.ProcessorCount, _russian);
            _report = ControlAdvisor.Format(report);
            Build(report);
            _status.Text = "";
        }
        catch (Exception exception)
        {
            _status.Text = exception.Message;
        }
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

    private void ApplyPreset(string id)
    {
        try
        {
            IReadOnlyList<string> changed = ControlCenterBridge.Apply(App.Settings.Prop, id, Environment.ProcessorCount);
            App.Settings.Save();
            Refresh();
            _status.Text = changed.Count == 0
                ? (_russian ? "Уже так настроено." : "Already set this way.")
                : (_russian ? "Сохранено: " : "Saved: ") + string.Join(", ", changed);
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
