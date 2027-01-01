using System.Globalization;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Voidstrap.Advisor;
using Voidstrap.UI.Elements.Controls;
using Voidstrap.UI.Elements.Dialogs;
using Voidstrap.UI.Elements.Settings;
using Voidstrap.Utility;

namespace Voidstrap.UI.Elements.Settings.Pages;

public sealed class ControlCenterPage : Wpf.Ui.Controls.UiPage
{
    private sealed record FpsModeChoice(bool? Value, string Label);

    private sealed record TextChoice(string Value, string Label);

    private readonly StackPanel _root = new() { Margin = new Thickness(4, 4, 18, 24) };
    private readonly TabControl _tabs = new();
    private readonly TextBlock _score = new() { FontSize = 28, FontWeight = FontWeights.SemiBold };
    private readonly TextBlock _headline = new()
    {
        FontSize = 16,
        Margin = new Thickness(0, 4, 0, 0),
        TextWrapping = TextWrapping.Wrap,
    };
    private readonly TextBlock _summary = new()
    {
        Margin = new Thickness(0, 8, 0, 12),
        TextWrapping = TextWrapping.Wrap,
        Opacity = 0.85,
    };
    private readonly TextBlock _status = new() { Margin = new Thickness(0, 12, 0, 0), TextWrapping = TextWrapping.Wrap };

    private bool _russian;
    private bool _updatingControls;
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

    private void Refresh(int? selectedTab = null)
    {
        int previousTab = selectedTab ?? Math.Max(0, _tabs.SelectedIndex);
        try
        {
            _russian = ControlAdvisor.IsRussian(null);
            Title = _russian ? "Контроль" : "Control";
            ControlReport report = CreateReport();
            _report = ControlAdvisor.Format(report);
            Build(report, previousTab);
            _status.Text = "";
        }
        catch (Exception exception)
        {
            if (!_root.Children.Contains(_status))
                _root.Children.Add(_status);
            _status.Text = exception.Message;
        }
    }

    private ControlReport CreateReport()
    {
        Dictionary<string, string?> settings = ControlCenterBridge.ReadSettings(App.Settings.Prop);
        Dictionary<string, string?> flags = ControlCenterBridge.ReadFlags(App.FastFlags.Prop);
        return ControlAdvisor.Analyze(settings, flags, Environment.ProcessorCount, _russian);
    }

    private void Build(ControlReport report, int selectedTab)
    {
        _root.Children.Clear();
        _score.Text = report.Score.ToString(CultureInfo.InvariantCulture) + " / 100";
        _headline.Text = report.Headline;
        _summary.Text = report.Summary;

        _root.Children.Add(_score);
        _root.Children.Add(_headline);
        _root.Children.Add(_summary);

        StackPanel actions = new()
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 0, 0, 12),
        };
        actions.Children.Add(MakeButton(_russian ? "Обновить" : "Refresh", (_, _) => Refresh()));
        actions.Children.Add(MakeButton(_russian ? "Копировать отчёт" : "Copy report", (_, _) => CopyReport()));
        int safeFixCount = ControlAdvisor.GetSafeFixes(report).Count;
        if (safeFixCount > 0)
        {
            string fixLabel = _russian
                ? "Безопасные исправления (" + safeFixCount.ToString(CultureInfo.InvariantCulture) + ")"
                : "Safe fixes (" + safeFixCount.ToString(CultureInfo.InvariantCulture) + ")";
            actions.Children.Add(MakeButton(fixLabel, (_, _) => ApplySafeFixes()));
        }
        _root.Children.Add(actions);

        _tabs.Items.Clear();
        _tabs.Items.Add(new TabItem
        {
            Header = _russian ? "Обзор" : "Overview",
            Content = BuildOverview(report),
        });
        _tabs.Items.Add(new TabItem
        {
            Header = _russian ? "Быстрые настройки" : "Quick controls",
            Content = BuildQuickControls(),
        });
        _tabs.Items.Add(new TabItem
        {
            Header = _russian ? "Настройка и инструменты" : "Customization & tools",
            Content = BuildCustomization(),
        });
        _tabs.SelectedIndex = Math.Clamp(selectedTab, 0, _tabs.Items.Count - 1);
        _root.Children.Add(_tabs);
        _root.Children.Add(_status);
    }

    private UIElement BuildOverview(ControlReport report)
    {
        StackPanel content = new();

        content.Children.Add(Section(_russian ? "Профили" : "Presets"));
        WrapPanel presets = new();
        foreach (ControlPreset preset in report.Presets)
        {
            string id = preset.Id;
            Button button = MakeButton(preset.Title, (_, _) => ApplyPreset(id));
            button.ToolTip = preset.Summary;
            button.Margin = new Thickness(0, 0, 8, 8);
            presets.Children.Add(button);
        }
        content.Children.Add(presets);

        content.Children.Add(Section(_russian ? "Что найдено" : "Findings"));
        StackPanel findings = new();
        if (report.Findings.Count == 0)
        {
            findings.Children.Add(new TextBlock
            {
                Text = _russian ? "Замечаний нет." : "Nothing to flag.",
                Opacity = 0.8,
            });
        }
        foreach (ControlFinding finding in report.Findings)
            findings.Children.Add(Card(finding));
        content.Children.Add(findings);

        StackPanel knobs = new();
        foreach (ControlKnob knob in report.Knobs)
        {
            knobs.Children.Add(new TextBlock
            {
                Text = knob.Key + " = " + knob.Value,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 8, 0, 0),
                TextWrapping = TextWrapping.Wrap,
            });
            knobs.Children.Add(new TextBlock
            {
                Text = knob.Help,
                Opacity = 0.8,
                TextWrapping = TextWrapping.Wrap,
            });
        }
        content.Children.Add(new System.Windows.Controls.Expander
        {
            Header = _russian ? "Подробности параметров" : "Setting details",
            Content = knobs,
            IsExpanded = false,
            Margin = new Thickness(0, 12, 0, 0),
        });
        return content;
    }

    private UIElement BuildQuickControls()
    {
        StackPanel content = new();
        content.Children.Add(Section(_russian ? "Запуск и поведение" : "Launch and behavior"));
        AddToggle(
            content,
            _russian ? "Менеджер FastFlags" : "FastFlag manager",
            _russian
                ? "Применяет сохранённый ClientAppSettings.json при запуске. Включение может снова активировать ранее сохранённые флаги."
                : "Applies the saved ClientAppSettings.json on launch. Turning this on can reactivate previously saved flags.",
            () => App.Settings.Prop.UseFastFlagManager,
            value => App.Settings.Prop.UseFastFlagManager = value,
            warnWhenEnabling: true
        );
        AddToggle(
            content,
            _russian ? "Оптимизация Roblox на переднем плане" : "Foreground Roblox optimization",
            _russian
                ? "Включает штатное поведение повышения приоритета, пока игра активна. Это не гарантирует прирост FPS."
                : "Enables the launcher's foreground priority-boost behavior. It does not guarantee an FPS increase.",
            () => App.Settings.Prop.OptimizeRoblox,
            value => App.Settings.Prop.OptimizeRoblox = value
        );
        AddToggle(
            content,
            _russian ? "Снижение ресурсов в фоне" : "Reduce resources while unfocused",
            _russian
                ? "Разрешает Voidstrap снижать использование ресурсов Roblox, когда окно игры неактивно."
                : "Allows Voidstrap to reduce Roblox resource use while the game window is unfocused.",
            () => App.Settings.Prop.ReduceMemoryOutOfFocus,
            value => App.Settings.Prop.ReduceMemoryOutOfFocus = value
        );

        string currentPriority = App.Settings.Prop.PriorityLimit ?? "Normal";
        List<TextChoice> priorityChoices =
        [
            new("Normal", _russian ? "Обычный" : "Normal"),
            new("Above Normal", _russian ? "Выше обычного" : "Above Normal"),
            new("Below Normal", _russian ? "Ниже обычного" : "Below Normal"),
        ];
        if (!priorityChoices.Any(choice => choice.Value.Equals(currentPriority, StringComparison.OrdinalIgnoreCase)))
        {
            string currentLabel = currentPriority.Equals("Realtime", StringComparison.OrdinalIgnoreCase)
                ? (_russian ? "Realtime (устаревшее значение, фактически High)" : "Realtime (legacy value, maps to High)")
                : currentPriority.Equals("High", StringComparison.OrdinalIgnoreCase)
                    ? (_russian ? "High (агрессивный приоритет)" : "High (aggressive priority)")
                    : (currentPriority.Equals("Low", StringComparison.OrdinalIgnoreCase)
                        || currentPriority.Equals("Idle", StringComparison.OrdinalIgnoreCase))
                        ? (_russian ? "Low / Idle (очень низкий приоритет)" : "Low / Idle (very low priority)")
                        : currentPriority;
            priorityChoices.Add(new TextChoice(currentPriority, currentLabel));
        }
        AddTextChoice(
            content,
            _russian ? "Приоритет процесса Roblox" : "Roblox process priority",
            _russian
                ? "Влияет на распределение процессорного времени между Roblox и другими программами. Высокий приоритет не гарантирует больше FPS; для обычной игры безопаснее Above Normal или Normal."
                : "Controls CPU scheduling priority between Roblox and other apps. Higher priority does not guarantee more FPS; Normal or Above Normal is the safer everyday choice.",
            currentPriority,
            priorityChoices,
            () => App.Settings.Prop.PriorityLimit,
            value => App.Settings.Prop.PriorityLimit = value
        );

        if (Voidstrap.Utility.Platform.IsWindows || Voidstrap.Utility.Platform.UsesLinuxHost)
        {
            int availableProcessors = Voidstrap.Utility.Platform.UsesLinuxHost
                ? Voidstrap.Core.CpuTopology.OnlineCpus.Count
                : Environment.ProcessorCount;
            string currentCpuChoice = App.Settings.Prop.SelectedCpuPriority ?? "Automatic";
            List<TextChoice> cpuChoices =
            [
                new("Automatic", _russian ? "Автоматически (все доступные)" : "Automatic (all available)"),
            ];
            if (availableProcessors > 0
                && (Voidstrap.Utility.Platform.UsesLinuxHost || availableProcessors <= IntPtr.Size * 8))
            {
                for (int count = 1; count <= availableProcessors; count++)
                {
                    cpuChoices.Add(new TextChoice(
                        $"{count} Core{(count == 1 ? "" : "s")}",
                        $"{count} {(_russian ? (count == 1 ? "ядро" : "ядра") : (count == 1 ? "core" : "cores"))}"
                    ));
                }
            }
            if (!cpuChoices.Any(choice => choice.Value.Equals(currentCpuChoice, StringComparison.OrdinalIgnoreCase)))
                cpuChoices.Add(new TextChoice(currentCpuChoice, currentCpuChoice));
            AddTextChoice(
                content,
                _russian ? "Доступные процессоры Roblox" : "Roblox CPU affinity",
                _russian
                    ? "Ограничивает количество логических процессоров, доступных игре. Это может снизить FPS и вызвать рывки. Обычно лучше оставить Automatic."
                    : "Limits how many logical processors the game can use. This can reduce FPS and cause stutter. Automatic is usually best.",
                currentCpuChoice,
                cpuChoices,
                () => App.Settings.Prop.SelectedCpuPriority,
                value => App.Settings.Prop.SelectedCpuPriority = value
            );
        }
        AddToggle(
            content,
            _russian ? "Приглушать звук в фоне" : "Duck audio while unfocused",
            _russian
                ? "Уменьшает громкость Roblox, когда игра не находится в фокусе."
                : "Lowers Roblox audio while the game is not focused.",
            () => App.Settings.Prop.DuckRobloxAudioOnUnfocus,
            value => App.Settings.Prop.DuckRobloxAudioOnUnfocus = value
        );

        if (Voidstrap.Utility.Platform.IsWindows)
        {
            AddFpsUnlockerChoice(content);

            content.Children.Add(Section(_russian ? "Оптимизация Windows" : "Windows system optimizations"));
            content.Children.Add(new TextBlock
            {
                Text = _russian
                    ? "Большинство параметров действуют только для текущего пользователя; HAGS меняет системную настройку Windows и требует подтверждения администратора. Некоторые изменения применяются после перезапуска Windows или Roblox. Они могут уменьшить фоновую нагрузку в отдельных конфигурациях, но не гарантируют прирост FPS. При выключении Voidstrap возвращает сохранённые исходные значения."
                    : "Most settings apply only to the current user; HAGS changes a system-wide Windows setting and requires administrator approval. Some changes take effect after restarting Windows or Roblox. They may reduce background overhead in some configurations, but do not guarantee higher FPS. Turning a switch off restores the saved original value.",
                TextWrapping = TextWrapping.Wrap,
                Opacity = 0.8,
                Margin = new Thickness(0, 0, 0, 8),
            });
            AddWindowsSystemToggle(
                content,
                _russian ? "Принудительно включить игровой режим Windows" : "Force Windows Game Mode on",
                _russian
                    ? "Принудительно включает штатный Game Mode. Windows может оптимизировать распределение ресурсов и фоновые задачи во время игры; результат зависит от системы и версии Windows. Прирост FPS не гарантируется."
                    : "Forces the built-in Game Mode on. Windows may optimize resource scheduling and background activity while gaming; results depend on the system and Windows version. No FPS gain is guaranteed.",
                () => WindowsGamingOptimizations.IsGameModeOverrideActive,
                WindowsGamingOptimizations.SetGameModeOverride
            );
            AddWindowsSystemToggle(
                content,
                _russian ? "Отключить фоновую запись Game DVR" : "Disable Game DVR background recording",
                _russian
                    ? "Отключает только сохранение последних секунд игры, а не всю Game Bar и не ручную запись. Может снизить фоновую нагрузку на видеокодер и диск, если запись была активна; функция сохранения прошлого момента станет недоступна."
                    : "Disables only recording of the previous moments, not the entire Game Bar or manual recording. It may reduce background video-encoder and disk activity when capture was active; saving the previous moments will no longer be available.",
                () => WindowsGamingOptimizations.IsGameDvrOverrideActive,
                WindowsGamingOptimizations.SetBackgroundRecordingDisabled
            );
            AddWindowsSystemChoice(
                content,
                _russian ? "Аппаратное планирование GPU (HAGS)" : "Hardware-accelerated GPU scheduling (HAGS)",
                _russian
                    ? "Системная настройка для совместимых видеокарт и драйверов: часть планирования GPU переносится на выделенный механизм видеокарты. Результат зависит от GPU/драйвера и может ухудшить производительность. Нужны права администратора и перезагрузка Windows. Текущее значение не подтверждает поддержку HAGS. Настраивайте его только из одной учётной записи Windows: исходное значение хранится в профиле Voidstrap, поэтому параллельное управление из разных аккаунтов может конфликтовать."
                    : "System-wide option for compatible GPUs and drivers: some GPU scheduling work is offloaded to a dedicated GPU scheduling processor. Results depend on the GPU and driver and performance can regress. Administrator approval and a Windows restart are required. The configured value does not prove HAGS support. Manage it from one Windows account only: the original value is stored in that account's Voidstrap profile, so simultaneous changes from multiple accounts can conflict.",
                () => WindowsGamingOptimizations.HagsSelection,
                [
                    new TextChoice("Default", _russian ? "Исходное значение Windows (без переопределения)" : "Original Windows setting (no override)"),
                    new TextChoice("Enabled", _russian ? "Включено" : "Enabled"),
                    new TextChoice("Disabled", _russian ? "Выключено" : "Disabled"),
                ],
                WindowsGamingOptimizations.SetHagsModeAsync
            );

            AddWindowsSystemToggle(
                content,
                _russian ? "Принудительно использовать план питания «Высокая производительность»" : "Force High performance power plan",
                _russian
                    ? "Переключает Windows на встроенный план высокой производительности, если он доступен. Может уменьшить энергосберегающие ограничения, но повышает расход энергии, нагрев и шум вентиляторов; FPS не гарантирован. Исходный план сохраняется и восстанавливается при выключении."
                    : "Switches Windows to its built-in High performance plan when available. It may relax power-saving limits, but increases power use, heat and fan noise; FPS is not guaranteed. The original plan is saved and restored when disabled.",
                () => WindowsGamingOptimizations.IsHighPerformancePowerPlanActive,
                WindowsGamingOptimizations.SetHighPerformancePowerPlan
            );

            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621))
            {
                AddWindowsSystemChoice(
                    content,
                    _russian ? "Оптимизация оконных игр" : "Optimizations for windowed games",
                    _russian
                        ? "Для совместимых игр DirectX 10/11 в оконном или безрамочном режиме переключает путь вывода кадров между современным Flip Model и прежним blt-путём. Flip Model может уменьшить задержку кадра, но эффект зависит от игры и драйвера. Выберите исходное значение Windows, включение или отключение. Auto HDR может автоматически включать эту функцию. После изменения перезапустите Roblox."
                        : "For compatible DirectX 10/11 games in windowed or borderless mode, selects the newer Flip Model or the legacy blt presentation path. Flip Model may reduce frame latency, but results depend on the game and driver. Choose the original Windows value, force on, or force off. Auto HDR may automatically enable this feature. Restart Roblox after changing it.",
                    () => WindowsGamingOptimizations.WindowedGameOptimizationSelection,
                    [
                        new TextChoice("Default", _russian ? "Исходное значение Windows (без переопределения)" : "Original Windows setting (no override)"),
                        new TextChoice("Enabled", _russian ? "Включено" : "Enabled"),
                        new TextChoice("Disabled", _russian ? "Выключено" : "Disabled"),
                    ],
                    value =>
                    {
                        WindowsGamingOptimizations.SetWindowedGameOptimizations(value switch
                        {
                            "Enabled" => 1,
                            "Disabled" => 2,
                            _ => 0
                        });
                        return Task.CompletedTask;
                    }
                );
            }
        }

        content.Children.Add(Section(_russian ? "Загрузки" : "Downloads"));
        content.Children.Add(new TextBlock
        {
            Text = _russian
                ? "Эти параметры влияют на загрузку и обновление файлов лаунчера, а не на FPS внутри игры."
                : "These options tune launcher downloads and updates, not in-game FPS.",
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.8,
            Margin = new Thickness(0, 0, 0, 4),
        });
        AddIntChoice(
            content,
            _russian ? "Параллельные загрузки" : "Concurrent downloads",
            _russian ? "Число файлов, загружаемых одновременно." : "How many files can be downloaded at once.",
            App.Settings.Prop.MaxConcurrentDownloads,
            [1, 2, 3, 4, 6, 8, 12, 16, 20, 24, 32],
            value => App.Settings.Prop.MaxConcurrentDownloads = value
        );
        AddIntChoice(
            content,
            _russian ? "Сегменты файла" : "Download segments",
            _russian ? "На сколько частей делится крупный файл." : "How many pieces a large file is split into.",
            App.Settings.Prop.MaxDownloadSegments,
            [1, 2, 4, 6, 8, 12, 16],
            value => App.Settings.Prop.MaxDownloadSegments = value
        );
        AddIntChoice(
            content,
            _russian ? "Буфер записи (КБ)" : "Write buffer (KB)",
            _russian ? "Размер буфера при сохранении загруженных данных." : "Buffer size used when writing downloaded data.",
            App.Settings.Prop.DownloadBufferKb,
            [64, 128, 256, 512, 1024, 2048, 4096, 8192],
            value => App.Settings.Prop.DownloadBufferKb = value
        );

        content.Children.Add(Section(_russian ? "Приватность и диагностика" : "Privacy and diagnostics"));
        AddToggle(
            content,
            _russian ? "Аналитика Voidstrap" : "Voidstrap analytics",
            _russian
                ? "Разрешает сбор аналитики использования самого Voidstrap. Не связана с FastFlags или читами Roblox."
                : "Allows usage analytics for Voidstrap itself. This is unrelated to Roblox FastFlags or cheats.",
            () => App.Settings.Prop.EnableAnalytics,
            value => App.Settings.Prop.EnableAnalytics = value
        );
        AddToggle(
            content,
            _russian ? "Экспорт логов" : "Export logs",
            _russian
                ? "Сохраняет журналы, которые могут помочь при разборе проблем запуска."
                : "Keeps logs that can help diagnose launch problems.",
            () => App.Settings.Prop.ShouldExportLogs,
            value => App.Settings.Prop.ShouldExportLogs = value
        );

        return content;
    }

    private UIElement BuildCustomization()
    {
        StackPanel content = new();
        content.Children.Add(Section(_russian ? "Выборочные профили" : "Selective profiles"));
        content.Children.Add(new TextBlock
        {
            Text = _russian
                ? "Сохраняйте только нужные категории настроек. При применении остальные параметры и FastFlags не затрагиваются; перед сохранением изменений показывается точный список."
                : "Save only the settings categories you need. Applying a profile leaves all other settings and FastFlags untouched and shows the exact changes before applying.",
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.85,
            Margin = new Thickness(0, 0, 0, 8),
        });
        Button selectiveProfiles = MakeButton(
            _russian ? "Управление выборочными профилями" : "Manage selective profiles",
            (_, _) => OpenSelectiveProfiles()
        );
        selectiveProfiles.Margin = new Thickness(0, 0, 0, 10);
        content.Children.Add(selectiveProfiles);

        content.Children.Add(Section(_russian ? "Полные профили настроек" : "Full settings profiles"));
        content.Children.Add(new TextBlock
        {
            Text = _russian
                ? "Полный профиль сохраняет все настройки Voidstrap и текущие FastFlags. При применении он заменяет ими текущие значения и перезапускает приложение."
                : "A full profile stores all Voidstrap settings and current FastFlags. Applying it replaces the current values and restarts the app.",
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.85,
            Margin = new Thickness(0, 0, 0, 8),
        });
        content.Children.Add(new ProfilesExpander { Kind = ProfileKind.Settings });

        content.Children.Add(Section(_russian ? "Редакторы и дополнения" : "Editors and add-ons"));
        content.Children.Add(new TextBlock
        {
            Text = _russian
                ? "Открывайте существующие редакторы и менеджеры напрямую из Центра управления."
                : "Open the existing editors and managers directly from Control Center.",
            Opacity = 0.8,
            TextWrapping = TextWrapping.Wrap,
        });

        WrapPanel tools = new();
        AddToolButton(tools, _russian ? "Редактор FastFlags" : "FastFlag editor", typeof(FastFlagEditorPage));
        AddToolButton(tools, _russian ? "Настройки FastFlags" : "FastFlag settings", typeof(FastFlagsPage));
        AddToolButton(tools, _russian ? "Моды" : "Mods", typeof(ModsPage));
        AddToolButton(tools, _russian ? "Генератор модов" : "Mod generator", typeof(ModGeneratorPage));
        AddToolButton(tools, _russian ? "Паки модов" : "Mod packs", typeof(ModPacksPage));
        AddToolButton(tools, _russian ? "Расширения" : "Extensions", typeof(ExtensionPage));
        AddToolButton(tools, _russian ? "Эффекты" : "Effects", typeof(EffectsPage));
        AddToolButton(tools, _russian ? "Редактор тем" : "Theme editor", typeof(ThemeEditorPage));
        AddToolButton(tools, _russian ? "Внешний вид" : "Appearance", typeof(AppearancePage));
        content.Children.Add(tools);

        return content;
    }

    private void AddToggle(
        Panel parent,
        string header,
        string description,
        Func<bool> read,
        Action<bool> write,
        bool warnWhenEnabling = false
    )
    {
        bool initialValue = read();
        CheckBox check = new()
        {
            Content = ToggleStateLabel(initialValue),
            IsChecked = initialValue,
            MinWidth = 120,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0),
        };
        check.Checked += (_, _) => ChangeToggle(check, true, read, write, warnWhenEnabling);
        check.Unchecked += (_, _) => ChangeToggle(check, false, read, write, warnWhenEnabling);
        parent.Children.Add(new OptionControl
        {
            Header = header,
            Description = description,
            InnerContent = check,
        });
    }

    private void ChangeToggle(
        CheckBox check,
        bool value,
        Func<bool> read,
        Action<bool> write,
        bool warnWhenEnabling
    )
    {
        if (_updatingControls || read() == value)
            return;

        if (value && warnWhenEnabling)
        {
            MessageBoxResult answer = MessageBox.Show(
                _russian
                    ? "При включении менеджера сохранённые FastFlags могут снова начать применяться. Вы проверили ClientAppSettings.json и хотите продолжить?"
                    : "Turning the FastFlag manager on can apply saved FastFlags again. Have you reviewed ClientAppSettings.json and do you want to continue?",
                _russian ? "Проверка FastFlags" : "Review FastFlags",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning
            );
            if (answer != MessageBoxResult.Yes)
            {
                _updatingControls = true;
                bool currentValue = read();
                check.IsChecked = currentValue;
                check.Content = ToggleStateLabel(currentValue);
                _updatingControls = false;
                return;
            }
        }

        write(value);
        check.Content = ToggleStateLabel(value);
        App.Settings.SaveDeferred();
        Refresh();
    }

    private string ToggleStateLabel(bool value) =>
        value
            ? (_russian ? "Включено" : "On")
            : (_russian ? "Выключено" : "Off");

    private void AddWindowsSystemChoice(
        Panel parent,
        string header,
        string description,
        Func<string> read,
        IEnumerable<TextChoice> values,
        Func<string, Task> write
    )
    {
        List<TextChoice> options = values.ToList();
        string current = read();
        TextChoice selected = options.First(choice => choice.Value.Equals(current, StringComparison.OrdinalIgnoreCase));
        ComboBox combo = new()
        {
            ItemsSource = options,
            DisplayMemberPath = nameof(TextChoice.Label),
            SelectedItem = selected,
            MinWidth = 210,
            VerticalAlignment = VerticalAlignment.Center,
        };

        async Task ChangeAsync()
        {
            if (_updatingControls || combo.SelectedItem is not TextChoice choice
                || choice.Value.Equals(read(), StringComparison.OrdinalIgnoreCase))
                return;

            combo.IsEnabled = false;
            try
            {
                await write(choice.Value);
                Refresh();
            }
            catch (Exception exception)
            {
                _status.Text = (_russian ? "Не удалось изменить настройку Windows: " : "Could not change the Windows setting: ")
                    + exception.Message;
                _updatingControls = true;
                try
                {
                    string currentValue = read();
                    combo.SelectedItem = options.First(option => option.Value.Equals(currentValue, StringComparison.OrdinalIgnoreCase));
                }
                catch
                {
                    combo.SelectedIndex = 0;
                }
                finally
                {
                    _updatingControls = false;
                    combo.IsEnabled = true;
                }
            }
        }

        combo.SelectionChanged += async (_, _) => await ChangeAsync();
        parent.Children.Add(new OptionControl
        {
            Header = header,
            Description = description,
            InnerContent = combo,
        });
    }

    private void AddWindowsSystemToggle(
        Panel parent,
        string header,
        string description,
        Func<bool> read,
        Action<bool> write
    ) =>
        AddWindowsSystemToggle(
            parent,
            header,
            description,
            read,
            value =>
            {
                write(value);
                return Task.CompletedTask;
            }
        );

    private void AddWindowsSystemToggle(
        Panel parent,
        string header,
        string description,
        Func<bool> read,
        Func<bool, Task> write
    )
    {
        bool initialValue = read();
        CheckBox check = new()
        {
            Content = ToggleStateLabel(initialValue),
            IsChecked = initialValue,
            MinWidth = 120,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0),
        };

        async Task ChangeAsync(bool value)
        {
            if (_updatingControls)
                return;
            check.IsEnabled = false;
            try
            {
                await write(value);
                Refresh();
            }
            catch (Exception exception)
            {
                _status.Text = (_russian ? "Не удалось изменить настройку Windows: " : "Could not change the Windows setting: ")
                    + exception.Message;
                _updatingControls = true;
                try
                {
                    bool currentValue = read();
                    check.IsChecked = currentValue;
                    check.Content = ToggleStateLabel(currentValue);
                }
                catch
                {
                    check.IsChecked = false;
                    check.Content = ToggleStateLabel(false);
                }
                finally
                {
                    _updatingControls = false;
                    check.IsEnabled = true;
                }
                return;
            }
            check.IsEnabled = true;
        }

        check.Checked += async (_, _) => await ChangeAsync(true);
        check.Unchecked += async (_, _) => await ChangeAsync(false);
        parent.Children.Add(new OptionControl
        {
            Header = header,
            Description = description,
            InnerContent = check,
        });
    }

    private void AddFpsUnlockerChoice(Panel parent)
    {
        List<FpsModeChoice> choices =
        [
            new(null, _russian ? "По умолчанию" : "Use default"),
            new(true, _russian ? "Включено" : "Enabled"),
            new(false, _russian ? "Выключено" : "Disabled"),
        ];
        bool? current = App.Settings.Prop.FpsUnlockerEnabled;
        ComboBox combo = new()
        {
            ItemsSource = choices,
            DisplayMemberPath = nameof(FpsModeChoice.Label),
            SelectedItem = choices.First(choice => choice.Value == current),
            MinWidth = 160,
            VerticalAlignment = VerticalAlignment.Center,
        };
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is not FpsModeChoice choice || App.Settings.Prop.FpsUnlockerEnabled == choice.Value)
                return;
            App.Settings.Prop.FpsUnlockerEnabled = choice.Value;
            App.Settings.SaveDeferred();
            Refresh();
        };
        parent.Children.Add(new OptionControl
        {
            Header = _russian ? "Разблокировка FPS" : "FPS unlocker",
            Description = _russian
                ? "Переопределяет штатное поведение ограничения кадров Voidstrap. Не гарантирует конкретный FPS."
                : "Overrides Voidstrap's built-in frame-cap behavior. It does not guarantee a specific FPS.",
            InnerContent = combo,
        });
    }

    private void AddIntChoice(
        Panel parent,
        string header,
        string description,
        int current,
        IEnumerable<int> values,
        Action<int> write
    )
    {
        List<int> options = values.Append(current).Distinct().Order().ToList();
        ComboBox combo = new()
        {
            ItemsSource = options,
            SelectedItem = current,
            MinWidth = 140,
            VerticalAlignment = VerticalAlignment.Center,
        };
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is not int value || value == current)
                return;
            write(value);
            App.Settings.SaveDeferred();
            Refresh();
        };
        parent.Children.Add(new OptionControl
        {
            Header = header,
            Description = description,
            InnerContent = combo,
        });
    }

    private void AddTextChoice(
        Panel parent,
        string header,
        string description,
        string current,
        IEnumerable<TextChoice> values,
        Func<string?> read,
        Action<string> write
    )
    {
        List<TextChoice> options = values
            .GroupBy(choice => choice.Value, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .ToList();
        TextChoice selected = options.First(choice => choice.Value.Equals(current, StringComparison.OrdinalIgnoreCase));
        ComboBox combo = new()
        {
            ItemsSource = options,
            DisplayMemberPath = nameof(TextChoice.Label),
            SelectedItem = selected,
            MinWidth = 180,
            VerticalAlignment = VerticalAlignment.Center,
        };
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is not TextChoice choice
                || choice.Value.Equals(read(), StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            write(choice.Value);
            App.Settings.SaveDeferred();
            Refresh();
        };
        parent.Children.Add(new OptionControl
        {
            Header = header,
            Description = description,
            InnerContent = combo,
        });
    }

    private void AddToolButton(Panel parent, string title, Type pageType)
    {
        Button button = MakeButton(title, (_, _) => OpenTool(pageType));
        button.Margin = new Thickness(0, 0, 8, 8);
        button.MinWidth = 150;
        parent.Children.Add(button);
    }

    private void OpenSelectiveProfiles()
    {
        SelectiveProfilesWindow window = new();
        if (Window.GetWindow(this) is Window owner)
            window.Owner = owner;
        window.Applied += (_, _) => Refresh(2);
        window.ShowDialog();
    }

    private void OpenTool(Type pageType)
    {
        if (Window.GetWindow(this) is not MainWindow window || !window.OpenControlTool(pageType))
        {
            _status.Text = _russian ? "Этот инструмент недоступен на данной платформе." : "This tool is not available on this platform.";
        }
    }

    private void ApplySafeFixes()
    {
        try
        {
            _russian = ControlAdvisor.IsRussian(null);
            ControlReport report = CreateReport();
            IReadOnlyList<ControlSettingChange> changes = ControlCenterBridge.PreviewSafeFixes(App.Settings.Prop, report);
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
                ? "Будут исправлены только безопасные настройки запуска и загрузки:"
                : "Only the allowlisted launch and download settings will be adjusted:")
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
            IReadOnlyList<ControlSettingChange> changes = ControlCenterBridge.Preview(App.Settings.Prop, id);
            if (changes.Count == 0)
            {
                _status.Text = _russian ? "Этот пресет уже применён." : "This preset is already applied.";
                return;
            }

            string details = string.Join(
                Environment.NewLine,
                changes.Select(change => change.Key + ": " + change.Current + " → " + change.Next)
            );
            List<string> warnings = [];
            if (id.Equals(ControlAdvisor.Repair, StringComparison.OrdinalIgnoreCase))
            {
                warnings.Add(_russian
                    ? "ВНИМАНИЕ: следующий запуск заново загрузит Roblox и вернёт канал по умолчанию."
                    : "NOTICE: the next launch will download Roblox again and return to the default channel.");
            }
            if (changes.Any(change =>
                change.Key.Equals("UseFastFlagManager", StringComparison.Ordinal)
                && change.Current.Equals("false", StringComparison.OrdinalIgnoreCase)
                && change.Next.Equals("true", StringComparison.OrdinalIgnoreCase)))
            {
                warnings.Add(_russian
                    ? "Этот пресет включает менеджер FastFlags. Ранее сохранённые флаги могут снова начать применяться."
                    : "This preset enables the FastFlag manager. Previously saved flags may start applying again.");
            }

            string prompt = (warnings.Count == 0
                ? ""
                : string.Join(Environment.NewLine + Environment.NewLine, warnings) + Environment.NewLine + Environment.NewLine)
                + (_russian ? "Будут изменены только эти настройки:" : "Only these settings will change:")
                + Environment.NewLine + Environment.NewLine
                + details
                + Environment.NewLine + Environment.NewLine
                + (_russian ? "Продолжить?" : "Continue?");
            MessageBoxResult answer = MessageBox.Show(
                prompt,
                _russian ? "Подтверждение пресета" : "Confirm preset",
                MessageBoxButton.YesNo,
                warnings.Count > 0 ? MessageBoxImage.Warning : MessageBoxImage.Question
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
        Button button = new()
        {
            Content = text,
            Padding = new Thickness(12, 6, 12, 6),
            Margin = new Thickness(0, 0, 8, 0),
        };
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
        body.Children.Add(new TextBlock
        {
            Text = finding.Level + " · " + finding.Area,
            FontSize = 11,
            Opacity = 0.7,
        });
        body.Children.Add(new TextBlock
        {
            Text = finding.Title,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 4),
        });
        body.Children.Add(new TextBlock { Text = finding.Detail, TextWrapping = TextWrapping.Wrap });
        body.Children.Add(new TextBlock
        {
            Text = finding.Suggestion,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 0),
            Opacity = 0.85,
        });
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
