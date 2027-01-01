namespace Voidstrap.Advisor;

public enum ControlLevel
{
    Ok,
    Info,
    Tip,
    Caution,
    Risk,
}

public sealed record ControlFinding(
    string Id,
    ControlLevel Level,
    string Area,
    string Title,
    string Detail,
    string Suggestion
);

public sealed record ControlPreset(string Id, string Title, string Summary);

public sealed record ControlKnob(string Key, string Value, string Help);

public sealed record ControlSettingChange(string Key, string Current, string Next);

public sealed record ControlReport(
    int Score,
    string Headline,
    string Summary,
    IReadOnlyList<ControlPreset> Presets,
    IReadOnlyList<ControlFinding> Findings,
    IReadOnlyList<ControlKnob> Knobs
);

/// <summary>
/// Reads a snapshot of launcher settings and FastFlags and explains what to change.
/// It does not touch the disk and does not invent client exploits.
/// </summary>
public static class ControlAdvisor
{
    public const string Balanced = "balanced";
    public const string Competitive = "competitive";
    public const string Cinematic = "cinematic";
    public const string Laptop = "laptop";
    public const string Quiet = "quiet";
    public const string Repair = "repair";

    private static readonly string[] GraphicsApis =
    [
        "FFlagDebugGraphicsPreferD3D11",
        "FFlagDebugGraphicsPreferVulkan",
        "FFlagDebugGraphicsPreferOpenGL",
    ];

    public static IReadOnlyList<string> PresetIds { get; } =
        [Balanced, Competitive, Cinematic, Laptop, Quiet, Repair];

    public static bool IsRussian(string? language)
    {
        if (string.IsNullOrWhiteSpace(language))
        {
            return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals(
                "ru",
                StringComparison.OrdinalIgnoreCase
            );
        }

        return language.Trim().StartsWith("ru", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsPreset(string? id) =>
        id != null && PresetIds.Any(preset => preset.Equals(id.Trim(), StringComparison.OrdinalIgnoreCase));

    public static IReadOnlyDictionary<string, string> GetSafeFixes(ControlReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        return NativeControlSafeFixAnalyzer.TryAnalyze(report, out IReadOnlyDictionary<string, string> nativeFixes)
            ? nativeFixes
            : GetSafeFixesManaged(report);
    }

    private static IReadOnlyDictionary<string, string> GetSafeFixesManaged(ControlReport report)
    {
        Dictionary<string, string> fixes = new(StringComparer.Ordinal);
        foreach (ControlFinding finding in report.Findings)
        {
            switch (finding.Id)
            {
                case "bypass-launcher":
                    fixes["LaunchWithoutVoidstrap"] = "false";
                    break;
                case "priority-realtime-legacy":
                case "priority-high":
                    fixes["PriorityLimit"] = "Above Normal";
                    break;
                case "cpu-pinned":
                case "cpu-over":
                    fixes["SelectedCpuPriority"] = "Automatic";
                    break;
                case "downloads-hot":
                    fixes["MaxConcurrentDownloads"] = "20";
                    break;
                case "segments-hot":
                    fixes["MaxDownloadSegments"] = "12";
                    break;
                case "buffer-tiny":
                    fixes["DownloadBufferKb"] = "2048";
                    break;
            }
        }

        return fixes;
    }

    public static ControlReport Analyze(
        IReadOnlyDictionary<string, string?> settings,
        IReadOnlyDictionary<string, string?> flags,
        int processorCount,
        bool russian
    )
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(flags);
        int cpus = Math.Max(1, processorCount);
        List<ControlFinding> findings = [];
        CollectSettingFindings(settings, cpus, russian, findings);
        CollectFlagFindings(flags, russian, findings);
        findings.Sort(static (left, right) =>
        {
            int byLevel = Rank(right.Level).CompareTo(Rank(left.Level));
            return byLevel != 0 ? byLevel : string.Compare(left.Title, right.Title, StringComparison.Ordinal);
        });

        int score = 100;
        foreach (ControlFinding finding in findings)
        {
            score -= finding.Level switch
            {
                ControlLevel.Risk => 16,
                ControlLevel.Caution => 8,
                ControlLevel.Tip => 3,
                _ => 0,
            };
        }

        score = Math.Clamp(score, 0, 100);
        return new ControlReport(
            score,
            Headline(score, russian),
            Intro(russian),
            DescribePresets(russian),
            findings,
            DescribeKnobs(settings, russian)
        );
    }

    public static IReadOnlyDictionary<string, string> GetPreset(string id)
    {
        if (!IsPreset(id))
        {
            throw new ArgumentException("Unknown preset '" + id + "'.", nameof(id));
        }

        if (NativeControlPresets.TryGetPreset(id, out IReadOnlyDictionary<string, string> nativeValues))
        {
            return nativeValues;
        }

        // Compatibility fallback for platforms or builds without voidcontrol.
        string name = id.Trim().ToLowerInvariant();
        Dictionary<string, string> values = new(StringComparer.Ordinal);
        switch (name)
        {
            case Balanced:
                values["CheckForUpdates"] = "true";
                values["NotifyUpdates"] = "true";
                values["UseFastFlagManager"] = "true";
                values["LaunchWithoutVoidstrap"] = "false";
                values["OptimizeRoblox"] = "false";
                values["PriorityLimit"] = "Normal";
                values["SelectedCpuPriority"] = "Automatic";
                values["MotionBlurStrengthIndex"] = "0";
                values["FrameGenModeIndex"] = "0";
                values["FrameGenOverlayShow"] = "false";
                break;
            case Competitive:
                values["OptimizeRoblox"] = "true";
                values["PriorityLimit"] = "Above Normal";
                values["MotionBlurStrengthIndex"] = "0";
                values["MotionBlurCustomAmount"] = "0";
                values["FrameGenModeIndex"] = "0";
                values["FrameGenOverlayShow"] = "false";
                values["DisableSplashScreen"] = "true";
                values["FpsUnlockerEnabled"] = "true";
                values["DuckRobloxAudioOnUnfocus"] = "false";
                break;
            case Cinematic:
                values["OptimizeRoblox"] = "false";
                values["PriorityLimit"] = "Normal";
                values["MotionBlurStrengthIndex"] = "2";
                values["FrameGenModeIndex"] = "0";
                values["DisableSplashScreen"] = "false";
                values["FpsUnlockerEnabled"] = "false";
                break;
            case Laptop:
                values["OptimizeRoblox"] = "false";
                values["PriorityLimit"] = "Normal";
                values["MaxConcurrentDownloads"] = "8";
                values["MaxDownloadSegments"] = "6";
                values["DownloadBufferKb"] = "1024";
                values["MotionBlurStrengthIndex"] = "0";
                values["FrameGenModeIndex"] = "0";
                values["FrameGenOverlayShow"] = "false";
                values["FpsUnlockerEnabled"] = "false";
                values["ReduceMemoryOutOfFocus"] = "true";
                break;
            case Quiet:
                values["EnableAnalytics"] = "false";
                values["NotificationWindowShow"] = "false";
                values["EnableHeadsetLoudness"] = "false";
                values["DuckRobloxAudioOnUnfocus"] = "true";
                break;
            case Repair:
                values["ForceRobloxReinstall"] = "true";
                values["IsChannelEnabled"] = "false";
                values["UseFastFlagManager"] = "true";
                values["LaunchWithoutVoidstrap"] = "false";
                values["DisableCrash"] = "false";
                values["WPFSoftwareRender"] = "false";
                values["ShouldExportLogs"] = "true";
                break;
        }

        return values;
    }

    public static string Format(ControlReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        StringBuilder text = new();
        text.Append("Score: ").Append(report.Score).Append("/100").AppendLine();
        text.AppendLine(report.Headline);
        text.AppendLine(report.Summary);
        text.AppendLine();
        text.AppendLine("Presets:");
        foreach (ControlPreset preset in report.Presets)
        {
            text.Append("- ").Append(preset.Id).Append(" — ").Append(preset.Title).Append(": ").AppendLine(preset.Summary);
        }

        text.AppendLine();
        text.AppendLine("Findings:");
        if (report.Findings.Count == 0)
        {
            text.AppendLine("- none");
        }

        foreach (ControlFinding finding in report.Findings)
        {
            text.Append("- [").Append(finding.Level).Append(" / ").Append(finding.Area).Append("] ");
            text.AppendLine(finding.Title);
            text.Append("  ").AppendLine(finding.Detail);
            text.Append("  ").AppendLine(finding.Suggestion);
        }

        text.AppendLine();
        text.AppendLine("Settings:");
        foreach (ControlKnob knob in report.Knobs)
        {
            text.Append("- ").Append(knob.Key).Append(" = ").Append(knob.Value).Append(" — ").AppendLine(knob.Help);
        }

        return text.ToString();
    }

    private const uint SettingFindingBypass = 1 << 0;
    private const uint SettingFindingFlagsDisabled = 1 << 1;
    private const uint SettingFindingUpdatesOff = 1 << 2;
    private const uint SettingFindingCrashOff = 1 << 3;
    private const uint SettingFindingSoftwareUi = 1 << 4;
    private const uint SettingFindingColorSimulation = 1 << 5;
    private const uint SettingFindingAnalytics = 1 << 6;
    private const uint SettingFindingLogsOff = 1 << 7;
    private const uint SettingFindingChannel = 1 << 8;
    private const uint SettingFindingReinstall = 1 << 9;
    private const uint SettingFindingSilent = 1 << 10;
    private static uint AnalyzeSettingsManaged(IReadOnlyDictionary<string, string?> settings)
    {
        uint result = 0;
        if (Bool(Get(settings, "LaunchWithoutVoidstrap"), false)) result |= SettingFindingBypass;
        if (!Bool(Get(settings, "UseFastFlagManager"), true)) result |= SettingFindingFlagsDisabled;
        if (!Bool(Get(settings, "CheckForUpdates"), true)) result |= SettingFindingUpdatesOff;
        if (Bool(Get(settings, "DisableCrash"), false)) result |= SettingFindingCrashOff;
        if (Bool(Get(settings, "WPFSoftwareRender"), false)) result |= SettingFindingSoftwareUi;
        if (Bool(Get(settings, "ColorBlindnessSimulate"), false)) result |= SettingFindingColorSimulation;
        if (Bool(Get(settings, "EnableAnalytics"), true)) result |= SettingFindingAnalytics;
        if (!Bool(Get(settings, "ShouldExportLogs"), true)) result |= SettingFindingLogsOff;
        if (Bool(Get(settings, "IsChannelEnabled"), false)) result |= SettingFindingChannel;
        if (Bool(Get(settings, "ForceRobloxReinstall"), false)) result |= SettingFindingReinstall;
        if (!Bool(Get(settings, "NotificationWindowShow"), true) && !Bool(Get(settings, "NotifyUpdates"), true)) result |= SettingFindingSilent;
        return result;
    }

    private static void CollectSettingFindings(
        IReadOnlyDictionary<string, string?> settings,
        int cpus,
        bool russian,
        List<ControlFinding> findings
    )
    {
        uint result = NativeControlSettingAnalyzer.TryAnalyze(settings, out uint nativeResult)
            ? nativeResult
            : AnalyzeSettingsManaged(settings);

        uint numericResult = NativeControlNumericAnalyzer.Analyze(
            settings,
            cpus,
            out NativeControlNumericSnapshot numericSnapshot
        );

        if ((result & SettingFindingBypass) != 0)
        {
            findings.Add(
                Finding(
                    "bypass-launcher",
                    ControlLevel.Risk,
                    "Launch",
                    russian,
                    "Roblox может запуститься в обход Voidstrap",
                    "Roblox can start without Voidstrap",
                    "Флаги, моды и приоритет тогда не применятся. Браузерный запуск тоже обойдёт лаунчер.",
                    "FastFlags, mods, and priority will not apply. A browser join can skip the launcher too.",
                    "Выключите Launch without Voidstrap или примените пресет balanced.",
                    "Turn off Launch without Voidstrap, or apply the balanced preset."
                )
            );
        }

        if ((result & SettingFindingFlagsDisabled) != 0)
        {
            findings.Add(
                Finding(
                    "flags-disabled",
                    ControlLevel.Caution,
                    "Launch",
                    russian,
                    "Менеджер FastFlags выключен",
                    "The FastFlag manager is off",
                    "Сохранённые флаги не попадут в клиент.",
                    "Saved flags will not be handed to the client.",
                    "Включите менеджер флагов, если хотите, чтобы настройки графики работали.",
                    "Turn the flag manager back on if you want graphics settings to apply."
                )
            );
        }

        if ((result & SettingFindingUpdatesOff) != 0)
        {
            findings.Add(
                Finding(
                    "updates-off",
                    ControlLevel.Caution,
                    "Stability",
                    russian,
                    "Проверка обновлений выключена",
                    "Update checks are off",
                    "Лаунчер останется на этой сборке, даже если Roblox или сам Voidstrap изменятся.",
                    "The launcher will stay on this build even when Roblox or Voidstrap changes.",
                    "Включите проверку обновлений в настройках лаунчера. Профиль repair эту настройку не меняет.",
                    "Turn update checks on in the launcher settings. The repair preset does not change this option."
                )
            );
        }

        string priority = Get(settings, "PriorityLimit") ?? "Normal";
        if (priority.Equals("Realtime", StringComparison.OrdinalIgnoreCase))
        {
            findings.Add(
                Finding(
                    "priority-realtime-legacy",
                    ControlLevel.Info,
                    "Stability",
                    russian,
                    "Найдено старое значение Realtime",
                    "A legacy Realtime value was found",
                    "Текущий оптимизатор Voidstrap преобразует это значение в High. Это не настоящий режим реального времени.",
                    "Voidstrap's current process optimizer maps this legacy value to High. It is not true real-time scheduling.",
                    "Замените значение на High или Above Normal в настройках приоритета.",
                    "Replace it with High or Above Normal in the priority settings."
                )
            );
        }
        else if (priority.Equals("High", StringComparison.OrdinalIgnoreCase))
        {
            findings.Add(
                Finding(
                    "priority-high",
                    ControlLevel.Caution,
                    "Stability",
                    russian,
                    "Приоритет High слишком высокий",
                    "High priority is aggressive",
                    "На загруженной системе другие программы начнут подвисать. Выигрыш в кадрах обычно маленький.",
                    "Other programs stall on a busy PC. The frame-rate gain is usually small.",
                    "Above Normal даёт почти то же самое и меньше мешает системе.",
                    "Above Normal is the safer competitive choice."
                )
            );
        }

        string cpu = Get(settings, "SelectedCpuPriority") ?? "Automatic";
        if ((numericResult & NativeControlNumericAnalyzer.FindingCpuPinned) != 0)
        {
            findings.Add(
                Finding(
                    "cpu-pinned",
                    ControlLevel.Caution,
                    "Performance",
                    russian,
                    "Roblox сидит на одном ядре",
                    "Roblox is pinned to one core",
                    "Сейчас выбрано «" + cpu + "» при " + cpus.ToString(CultureInfo.InvariantCulture) + " логических процессорах.",
                    "The current choice is \"" + cpu + "\" on " + cpus.ToString(CultureInfo.InvariantCulture) + " logical processors.",
                    "Верните Automatic, если игра не просила иначе.",
                    "Put this back on Automatic unless a specific game needs the limit."
                )
            );
        }
        else if ((numericResult & NativeControlNumericAnalyzer.FindingCpuOver) != 0)
        {
            int pinned = numericSnapshot.CpuLimit;
            findings.Add(
                Finding(
                    "cpu-over",
                    ControlLevel.Caution,
                    "Performance",
                    russian,
                    "Лимит ядер больше, чем есть в системе",
                    "The CPU limit is higher than this PC has",
                    "Указано " + pinned.ToString(CultureInfo.InvariantCulture) + ", доступно " + cpus.ToString(CultureInfo.InvariantCulture) + ".",
                    "The setting says " + pinned.ToString(CultureInfo.InvariantCulture) + ", but only " + cpus.ToString(CultureInfo.InvariantCulture) + " are online.",
                    "Пресет balanced возвращает Automatic.",
                    "The balanced preset restores Automatic."
                )
            );
        }

        if ((numericResult & NativeControlNumericAnalyzer.FindingDownloadsSlow) != 0)
        {
            int downloads = numericSnapshot.MaxConcurrentDownloads;
            findings.Add(
                Finding(
                    "downloads-slow",
                    ControlLevel.Tip,
                    "Launch",
                    russian,
                    "Мало параллельных загрузок",
                    "Very few parallel downloads",
                    "Сейчас " + downloads.ToString(CultureInfo.InvariantCulture) + ". Обновление Roblox будет дольше.",
                    "It is " + downloads.ToString(CultureInfo.InvariantCulture) + ". Roblox updates will take longer.",
                    "Обычное значение — 20. На ноутбуке хватает 8.",
                    "20 is the normal value. 8 is enough on a laptop."
                )
            );
        }
        else if ((numericResult & NativeControlNumericAnalyzer.FindingDownloadsHot) != 0)
        {
            int downloads = numericSnapshot.MaxConcurrentDownloads;
            findings.Add(
                Finding(
                    "downloads-hot",
                    ControlLevel.Caution,
                    "Launch",
                    russian,
                    "Слишком много параллельных загрузок",
                    "Too many parallel downloads",
                    "Значение " + downloads.ToString(CultureInfo.InvariantCulture) + " может упереться в диск или роутер и замедлить установку.",
                    downloads.ToString(CultureInfo.InvariantCulture) + " can saturate the disk or router and make the install slower.",
                    "Верните 20, либо 8 если канал слабый.",
                    "Use 20, or 8 on a weak connection."
                )
            );
        }

        if ((numericResult & NativeControlNumericAnalyzer.FindingSegmentsHot) != 0)
        {
            int segments = numericSnapshot.MaxDownloadSegments;
            findings.Add(
                Finding(
                    "segments-hot",
                    ControlLevel.Caution,
                    "Launch",
                    russian,
                    "Слишком много сегментов загрузки",
                    "Too many download segments",
                    "Сейчас " + segments.ToString(CultureInfo.InvariantCulture) + ". Лишние соединения редко ускоряют CDN Roblox.",
                    "It is " + segments.ToString(CultureInfo.InvariantCulture) + ". Extra connections rarely make the Roblox CDN faster.",
                    "12 — рабочий потолок для обычной сети.",
                    "12 is the practical ceiling on a normal network."
                )
            );
        }

        if ((numericResult & NativeControlNumericAnalyzer.FindingBufferTiny) != 0)
        {
            int buffer = numericSnapshot.DownloadBufferKb;
            findings.Add(
                Finding(
                    "buffer-tiny",
                    ControlLevel.Caution,
                    "Launch",
                    russian,
                    "Буфер загрузки слишком маленький",
                    "The download buffer is tiny",
                    buffer.ToString(CultureInfo.InvariantCulture) + " КБ заставят диск делать много мелких записей.",
                    buffer.ToString(CultureInfo.InvariantCulture) + " KB forces the disk to do lots of tiny writes.",
                    "Поставьте 2048 КБ.",
                    "Use 2048 KB."
                )
            );
        }

        if ((result & SettingFindingCrashOff) != 0)
        {
            findings.Add(
                Finding(
                    "crash-off",
                    ControlLevel.Caution,
                    "Stability",
                    russian,
                    "Отчёты о сбоях лаунчера выключены",
                    "Launcher crash reports are disabled",
                    "Если окно настроек или запуск упадут, причину будет трудно найти.",
                    "If settings or launch crash, the reason will be harder to find.",
                    "Выключайте это только если отчёт сам мешает запуску.",
                    "Leave this off unless the report itself blocks startup."
                )
            );
        }

        if ((result & SettingFindingSoftwareUi) != 0)
        {
            findings.Add(
                Finding(
                    "software-ui",
                    ControlLevel.Caution,
                    "Performance",
                    russian,
                    "Окно Voidstrap рисуется без видеокарты",
                    "The Voidstrap window is software-rendered",
                    "Сами настройки будут тяжёлыми. На Roblox это не влияет, но лаунчером пользоваться трудно.",
                    "Settings will feel heavy. Roblox is unaffected, but the launcher becomes hard to use.",
                    "Выключите software rendering, если экран не мигал из-за драйвера.",
                    "Turn software rendering off unless a driver bug was flashing the window."
                )
            );
        }

        if ((result & SettingFindingColorSimulation) != 0)
        {
            findings.Add(
                Finding(
                    "color-sim",
                    ControlLevel.Caution,
                    "Comfort",
                    russian,
                    "Включена симуляция дальтонизма",
                    "Color-blindness simulation is on",
                    "Это предпросмотр нарушения, а не коррекция. Картинка специально искажается.",
                    "This previews a deficiency. It distorts color on purpose and is not a correction.",
                    "Оставьте коррекцию, если она нужна, и выключите именно Simulate.",
                    "Keep a correction filter if you need it, and turn off Simulate."
                )
            );
        }

        if ((numericResult & NativeControlNumericAnalyzer.FindingFontScale) != 0)
        {
            double font = numericSnapshot.CustomFontScale;
            string fontText = font.ToString("0.##", CultureInfo.InvariantCulture);
            findings.Add(
                Finding(
                    "font-scale",
                    ControlLevel.Caution,
                    "Comfort",
                    russian,
                    "Масштаб шрифта клиента необычный",
                    "The client font scale is extreme",
                    "Сейчас " + fontText + ". Интерфейс Roblox может обрезаться.",
                    "It is " + fontText + ". Roblox UI can clip.",
                    "Верните значение около 1.0.",
                    "Put it back near 1.0."
                )
            );
        }

        if ((numericResult & NativeControlNumericAnalyzer.FindingLatencyStack) != 0)
        {
            findings.Add(
                Finding(
                    "latency-stack",
                    ControlLevel.Caution,
                    "Performance",
                    russian,
                    "Генерация кадров и размытие движения вместе",
                    "Frame generation and motion blur are both on",
                    "Оба добавляют задержку и смаз. В шутерах прицел начинает врать.",
                    "Both add latency and smear. In shooters the crosshair stops matching what you see.",
                    "Пресет competitive выключает оба. Для кино оставьте только размытие.",
                    "The competitive preset turns both off. For a cinematic look, keep only the blur."
                )
            );
        }

        if (string.IsNullOrWhiteSpace(Get(settings, "FpsUnlockerEnabled")))
        {
            findings.Add(
                Finding(
                    "fps-unset",
                    ControlLevel.Tip,
                    "Performance",
                    russian,
                    "Разблокировка FPS не выбрана",
                    "The FPS unlocker has no choice yet",
                    "Пока значение пустое, действует стандартный предел Roblox.",
                    "While this is empty, Roblox keeps its default frame cap.",
                    "Включите его в competitive, если нужен предел выше стандартного. Это штатная опция лаунчера, не чит.",
                    "Turn it on with the competitive preset if you want a higher cap. It is a built-in launcher option, not a cheat."
                )
            );
        }

        if ((result & SettingFindingAnalytics) != 0)
        {
            findings.Add(
                Finding(
                    "analytics",
                    ControlLevel.Tip,
                    "Privacy",
                    russian,
                    "Аналитика лаунчера включена",
                    "Launcher analytics are on",
                    "Это переключатель самого Voidstrap, не телеметрия читов. Если не хотите отправлять данные об использовании, выключите его.",
                    "This is Voidstrap's own switch, not a cheat telemetry hook. Turn it off if you do not want usage data sent.",
                    "Пресет quiet выключает аналитику и лишние уведомления.",
                    "The quiet preset turns analytics and extra notifications off."
                )
            );
        }

        if ((result & SettingFindingLogsOff) != 0)
        {
            findings.Add(
                Finding(
                    "logs-off",
                    ControlLevel.Tip,
                    "Stability",
                    russian,
                    "Экспорт логов выключен",
                    "Log export is off",
                    "При ошибке запуска будет меньше материала, чтобы понять причину.",
                    "A failed launch will leave less to diagnose.",
                    "Включите экспорт логов, пока настраиваете клиент.",
                    "Keep log export on while you are tuning the client."
                )
            );
        }

        if ((result & SettingFindingChannel) != 0)
        {
            findings.Add(
                Finding(
                    "channel",
                    ControlLevel.Info,
                    "Stability",
                    russian,
                    "Включён отдельный канал Roblox",
                    "A custom Roblox channel is enabled",
                    "Тестовый канал может не совпасть с модами и флагами этой сборки.",
                    "A test channel can disagree with the mods and flags in this build.",
                    "Для обычной игры вернитесь на канал по умолчанию. Пресет repair это делает.",
                    "Use the default channel for normal play. The repair preset does that."
                )
            );
        }

        if ((result & SettingFindingReinstall) != 0)
        {
            findings.Add(
                Finding(
                    "reinstall",
                    ControlLevel.Info,
                    "Launch",
                    russian,
                    "Следующий запуск заново скачает Roblox",
                    "The next launch will download Roblox again",
                    "Флаг принудительной переустановки ещё включён.",
                    "The force-reinstall flag is still set.",
                    "Это одноразовый запрос на переустановку. После успешной загрузки клиента Voidstrap сбрасывает флаг автоматически.",
                    "This is a one-time reinstall request. Voidstrap clears the flag automatically after the client downloads successfully."
                )
            );
        }

        if ((result & SettingFindingSilent) != 0)
        {
            findings.Add(
                Finding(
                    "silent",
                    ControlLevel.Tip,
                    "Comfort",
                    russian,
                    "Лаунчер совсем молчит об обновлениях",
                    "The launcher will not mention updates",
                    "И окно уведомлений, и оповещения об обновлениях выключены.",
                    "Both the notification window and update notices are off.",
                    "Оставьте хотя бы Notify updates, чтобы не пропустить сборку.",
                    "Keep update notices on so a new build is not missed."
                )
            );
        }
    }

    private const uint FlagFindingGraphicsApi = 1 << 0;
    private const uint FlagFindingGraySky = 1 << 1;
    private const uint FlagFindingTexturesLow = 1 << 2;
    private const uint FlagFindingPile = 1 << 3;
    private const uint FlagFindingMany = 1 << 4;

    private static void CollectFlagFindings(
        IReadOnlyDictionary<string, string?> flags,
        bool russian,
        List<ControlFinding> findings
    )
    {
        uint result = NativeControlFlagAnalyzer.TryAnalyze(flags, out uint nativeResult)
            ? nativeResult
            : AnalyzeFlagsManaged(flags);

        AddFlagFindings(flags, russian, result, findings);
    }

    // Compatibility implementation for platforms/builds without the native library.
    private static uint AnalyzeFlagsManaged(IReadOnlyDictionary<string, string?> flags)
    {
        uint result = 0;
        int forcedApis = GraphicsApis.Count(name => IsOn(flags, name));
        if (forcedApis > 1)
            result |= FlagFindingGraphicsApi;
        if (IsOn(flags, "FFlagDebugSkyGray"))
            result |= FlagFindingGraySky;

        if (
            IsOn(flags, "DFFlagTextureQualityOverrideEnabled")
            && Int(Flag(flags, "DFIntTextureQualityOverride"), -1) is >= 0 and <= 1
        )
        {
            result |= FlagFindingTexturesLow;
        }

        if (flags.Count > 250)
            result |= FlagFindingPile;
        else if (flags.Count > 80)
            result |= FlagFindingMany;

        return result;
    }

    // Rule evaluation is native; localized wording and report construction stay here.
    private static void AddFlagFindings(
        IReadOnlyDictionary<string, string?> flags,
        bool russian,
        uint result,
        List<ControlFinding> findings
    )
    {
        if ((result & FlagFindingGraphicsApi) != 0)
        {
            findings.Add(
                Finding(
                    "graphics-api",
                    ControlLevel.Risk,
                    "Stability",
                    russian,
                    "Сразу несколько графических API",
                    "More than one graphics API is forced",
                    "В FastFlags одновременно включены D3D11, Vulkan или OpenGL. Клиент может не запуститься.",
                    "D3D11, Vulkan, or OpenGL preference flags are on together. The client can fail to start.",
                    "В редакторе флагов оставьте один API. Этот разбор флаги сам не удаляет.",
                    "In the FastFlag editor, keep a single API. This advisor does not delete flags for you."
                )
            );
        }

        if ((result & FlagFindingGraySky) != 0)
        {
            findings.Add(
                Finding(
                    "gray-sky",
                    ControlLevel.Caution,
                    "Comfort",
                    russian,
                    "Включён серое небо отладки",
                    "The debug gray sky flag is on",
                    "FFlagDebugSkyGray красит небо в серый. Это не настройка погоды.",
                    "FFlagDebugSkyGray paints the sky gray. It is not a weather setting.",
                    "Удалите флаг, если серое небо не было целью.",
                    "Remove the flag unless the gray sky was intentional."
                )
            );
        }

        if ((result & FlagFindingTexturesLow) != 0)
        {
            int level = Int(Flag(flags, "DFIntTextureQualityOverride"), -1);
            findings.Add(
                Finding(
                    "textures-low",
                    ControlLevel.Tip,
                    "Performance",
                    russian,
                    "Текстуры принудительно очень низкие",
                    "Textures are forced very low",
                    "Override качества текстур равен " + level.ToString(CultureInfo.InvariantCulture) + ".",
                    "The texture quality override is " + level.ToString(CultureInfo.InvariantCulture) + ".",
                    "Поднимите уровень, если мир мыльный не специально.",
                    "Raise it if the blurry world was not intentional."
                )
            );
        }

        int flagCount = flags.Count;
        if ((result & FlagFindingPile) != 0)
        {
            findings.Add(
                Finding(
                    "flag-pile",
                    ControlLevel.Caution,
                    "Stability",
                    russian,
                    "Очень много FastFlags: " + flagCount.ToString(CultureInfo.InvariantCulture),
                    "A very large FastFlag set: " + flagCount.ToString(CultureInfo.InvariantCulture),
                    "Чем больше чужих флагов, тем труднее понять, какой из них ломает запуск.",
                    "The more unrelated flags you keep, the harder it is to see which one breaks launch.",
                    "Оставьте флаги, которые сами включали в редакторе, и уберите пачки из случайных списков.",
                    "Keep flags you set yourself and drop bulk lists you did not review."
                )
            );
        }
        else if ((result & FlagFindingMany) != 0)
        {
            findings.Add(
                Finding(
                    "flag-many",
                    ControlLevel.Info,
                    "Stability",
                    russian,
                    "FastFlags уже много: " + flagCount.ToString(CultureInfo.InvariantCulture),
                    "There are already " + flagCount.ToString(CultureInfo.InvariantCulture) + " FastFlags",
                    "Имеет смысл помнить, откуда взялась каждая группа.",
                    "It is worth knowing where each group came from.",
                    "Перед новым списком экспортируйте текущие флаги командой cli flags export.",
                    "Export the current set with cli flags export before importing another list."
                )
            );
        }
    }

    private static IReadOnlyList<ControlKnob> DescribeKnobs(IReadOnlyDictionary<string, string?> settings, bool russian)
    {
        (string Key, string En, string Ru)[] rows =
        [
            ("CheckForUpdates", "Look for a newer Voidstrap build.", "Искать новую сборку Voidstrap."),
            ("NotifyUpdates", "Tell you when that build exists.", "Сообщать, когда такая сборка есть."),
            ("UseFastFlagManager", "Apply ClientAppSettings.json on launch.", "Подставлять ClientAppSettings.json при запуске."),
            ("LaunchWithoutVoidstrap", "Let Roblox start even if this launcher is skipped.", "Разрешить Roblox стартовать мимо этого лаунчера."),
            ("OptimizeRoblox", "Enable foreground priority-boost behavior. PriorityLimit still controls the selected process priority class.", "Включать priority-boost для игры на переднем плане. PriorityLimit отдельно задаёт класс приоритета процесса."),
            ("ReduceMemoryOutOfFocus", "Lower Roblox CPU priority and trim its working set while it is unfocused.", "Снижать приоритет CPU и рабочий набор Roblox, когда игра не в фокусе."),
            ("PriorityLimit", "Select the process scheduling priority. Legacy Realtime values are mapped to High.", "Задать класс приоритета процесса. Старое значение Realtime преобразуется в High."),
            ("SelectedCpuPriority", "Automatic leaves all available processors available. A number limits CPU affinity.", "Automatic оставляет все доступные процессоры. Число ограничивает набор ядер для процесса."),
            ("FpsUnlockerEnabled", "Built-in frame-cap switch. Empty means untouched.", "Штатный переключатель предела кадров. Пусто значит «не трогали»."),
            ("FrameGenModeIndex", "0 is off. Higher modes add latency.", "0 выключает. Более высокие режимы добавляют задержку."),
            ("MotionBlurStrengthIndex", "0 is off. Do not stack this with frame generation.", "0 выключает. Не складывайте это с генерацией кадров."),
            ("MaxConcurrentDownloads", "Parallel file downloads. 20 is normal, 8 is light.", "Параллельные загрузки. 20 обычно, 8 щадяще."),
            ("MaxDownloadSegments", "Pieces per large file. 12 is enough.", "Куски большого файла. 12 достаточно."),
            ("DownloadBufferKb", "Write buffer in KB. 2048 avoids tiny disk writes.", "Буфер записи в КБ. 2048 не дробит диск."),
            ("EnableAnalytics", "Voidstrap usage analytics, not a Roblox exploit switch.", "Аналитика использования Voidstrap, не переключатель эксплойта."),
            ("ShouldExportLogs", "Keep logs you can read after a bad launch.", "Хранить логи, которые можно прочитать после плохого запуска."),
            ("DisableCrash", "Hide launcher crash reporting.", "Скрыть отчёты о падении лаунчера."),
            ("WPFSoftwareRender", "Draw this app without the GPU.", "Рисовать это приложение без видеокарты."),
            ("IsChannelEnabled", "Follow a Roblox channel other than the default.", "Идти на канал Roblox, отличный от обычного."),
            ("ForceRobloxReinstall", "Download the Roblox client again next launch.", "Скачать клиент Roblox заново в следующий запуск."),
            ("ColorBlindnessSimulate", "Preview a deficiency instead of correcting it.", "Показать нарушение вместо коррекции."),
            ("CustomFontScale", "Roblox font scale. Keep it near 1.", "Масштаб шрифта Roblox. Держите около 1."),

            ("NotificationWindowShow", "Show the small notification window.", "Показывать маленькое окно уведомлений."),
        ];

        List<ControlKnob> knobs = new(rows.Length);
        foreach ((string key, string en, string ru) in rows)
        {
            string? raw = Get(settings, key);
            knobs.Add(new ControlKnob(key, string.IsNullOrWhiteSpace(raw) ? "—" : raw, russian ? ru : en));
        }

        return knobs;
    }

    private static IReadOnlyList<ControlPreset> DescribePresets(bool russian) =>
        [
            new(
                Balanced,
                russian ? "Сбалансированный" : "Balanced",
                russian
                    ? "Включает проверку обновлений и менеджер FastFlags, отключает обход лаунчера, возвращает приоритет Normal и выключает размытие с генерацией кадров. FastFlags и параметры загрузки не меняет."
                    : "Enables update checks and the FastFlag manager, disables launcher bypass, restores Normal priority, and turns off blur and frame generation. It leaves FastFlags and download tuning untouched."
            ),
            new(
                Competitive,
                russian ? "Соревновательный" : "Competitive",
                russian
                    ? "Меньше задержки: без размытия и генерации кадров, приоритет Above Normal, штатная разблокировка FPS."
                    : "Less latency: no blur or frame generation, Above Normal priority, and the built-in FPS unlocker."
            ),
            new(
                Cinematic,
                russian ? "Кино" : "Cinematic",
                russian
                    ? "Обычный приоритет и умеренное размытие движения. Генерацию кадров не включает."
                    : "Normal priority and moderate motion blur. Does not turn frame generation on."
            ),
            new(
                Laptop,
                russian ? "Ноутбук" : "Laptop",
                russian
                    ? "Меньше параллельных загрузок, без размытия и генерации кадров. Снижение ресурсов включается только когда Roblox не в фокусе."
                    : "Fewer parallel downloads, no blur or frame generation, and lower resource use only while Roblox is unfocused."
            ),
            new(
                Quiet,
                russian ? "Тихий" : "Quiet",
                russian
                    ? "Без аналитики лаунчера, без лишних окон и с приглушением Roblox, когда он не в фокусе."
                    : "No launcher analytics, fewer popups, and Roblox audio ducks when it is unfocused."
            ),
            new(
                Repair,
                russian ? "Починка" : "Repair",
                russian
                    ? "Следующий запуск скачает Roblox заново, вернёт канал по умолчанию и включит логи."
                    : "The next launch downloads Roblox again, returns to the default channel, and keeps logs."
            ),
        ];

    private static string Intro(bool russian) =>
        russian
            ? "Пресет меняет только перечисленные настройки лаунчера и сразу сохраняет их. Чужие FastFlags он не удаляет и не подменяет списками из интернета."
            : "A preset changes only the listed launcher settings and saves them immediately. It does not delete your FastFlags or import a flag list from the internet.";

    private static string Headline(int score, bool russian) =>
        score switch
        {
            >= 90 => russian ? "Конфиг спокойный, можно запускать." : "The config looks calm enough to launch.",
            >= 75 => russian ? "В целом хорошо, ниже есть замечания." : "Mostly fine. The notes below are worth a look.",
            >= 55 => russian ? "Есть настройки, которые мешают запуску или картинке." : "Some settings are getting in the way of launch or the picture.",
            _ => russian ? "Сначала поправьте красные пункты, потом запускайте." : "Fix the high-severity items before you launch.",
        };

    private static ControlFinding Finding(
        string id,
        ControlLevel level,
        string area,
        bool russian,
        string titleRu,
        string titleEn,
        string detailRu,
        string detailEn,
        string suggestionRu,
        string suggestionEn
    ) =>
        new(
            id,
            level,
            area,
            russian ? titleRu : titleEn,
            russian ? detailRu : detailEn,
            russian ? suggestionRu : suggestionEn
        );

    private static int Rank(ControlLevel level) =>
        level switch
        {
            ControlLevel.Risk => 4,
            ControlLevel.Caution => 3,
            ControlLevel.Tip => 2,
            ControlLevel.Info => 1,
            _ => 0,
        };

    private static string? Get(IReadOnlyDictionary<string, string?> settings, string key) =>
        settings.TryGetValue(key, out string? value) ? value : null;

    private static string? Flag(IReadOnlyDictionary<string, string?> flags, string key)
    {
        if (flags.TryGetValue(key, out string? direct))
        {
            return direct;
        }

        foreach (KeyValuePair<string, string?> pair in flags)
        {
            if (pair.Key.Equals(key, StringComparison.OrdinalIgnoreCase))
            {
                return pair.Value;
            }
        }

        return null;
    }

    private static bool IsOn(IReadOnlyDictionary<string, string?> flags, string key)
    {
        string? value = Flag(flags, key);
        return value != null
            && (
                value.Equals("true", StringComparison.OrdinalIgnoreCase)
                || value.Equals("1", StringComparison.Ordinal)
            );
    }

    private static bool Bool(string? value, bool fallback)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return fallback;
        }

        if (bool.TryParse(value, out bool parsed))
        {
            return parsed;
        }

        return value == "1" ? true : value == "0" ? false : fallback;
    }

    private static int Int(string? value, int fallback) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) ? parsed : fallback;

}
