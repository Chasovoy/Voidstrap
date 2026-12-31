using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Voidstrap.Advisor;
using Voidstrap.Utility;

namespace Voidstrap.UI.Elements.Dialogs;

public sealed class SelectiveProfilesWindow : Window
{
    private readonly TextBox _name = new() { MinWidth = 220, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly CheckBox[] _categories;
    private readonly StackPanel _profileList = new();
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
    private readonly bool _russian;

    private static readonly (string Key, string Russian, string English)[] CategoryLabels =
    [
        ("Performance", "Производительность", "Performance"),
        ("Downloads", "Загрузки", "Downloads"),
        ("Privacy", "Приватность и диагностика", "Privacy and diagnostics"),
        ("Appearance", "Внешний вид", "Appearance"),
    ];

    public event EventHandler? Applied;

    public SelectiveProfilesWindow()
    {
        _russian = ControlAdvisor.IsRussian(null);
        Title = _russian ? "Выборочные профили настроек" : "Selective settings profiles";
        Width = 650;
        Height = 680;
        MinWidth = 520;
        MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.CanResize;

        StackPanel root = new() { Margin = new Thickness(18) };
        root.Children.Add(new TextBlock
        {
            Text = _russian
                ? "Сохраняйте только выбранные категории. При применении остальные настройки и FastFlags останутся без изменений."
                : "Save only the selected categories. Applying a profile leaves all other settings and FastFlags unchanged.",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 6),
        });

        root.Children.Add(new TextBlock
        {
            Text = _russian
                ? "Локальные файлы тем и шрифтов, пути установки и другие файлы компьютера в профиль не копируются."
                : "Local theme and font files, installation paths, and other computer-specific files are not included in the profile.",
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.75,
            Margin = new Thickness(0, 0, 0, 12),
        });

        root.Children.Add(new TextBlock
        {
            Text = _russian ? "Категории для нового профиля" : "Categories for the new profile",
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 6),
        });

        _categories = CategoryLabels.Select(category => new CheckBox
        {
            Content = _russian ? category.Russian : category.English,
            Tag = category.Key,
            IsChecked = category.Key is "Performance" or "Downloads",
            Margin = new Thickness(0, 3, 0, 3),
        }).ToArray();

        foreach (CheckBox category in _categories)
            root.Children.Add(category);

        StackPanel saveRow = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 8) };
        _name.Text = _russian ? "Мой профиль" : "My profile";
        saveRow.Children.Add(_name);
        Button save = MakeButton(_russian ? "Сохранить выбранное" : "Save selected", SaveProfile);
        save.Margin = new Thickness(8, 0, 0, 0);
        saveRow.Children.Add(save);
        root.Children.Add(saveRow);

        StackPanel importRow = new() { Orientation = Orientation.Horizontal };
        importRow.Children.Add(MakeButton(_russian ? "Импорт JSON" : "Import JSON", ImportProfile));
        Button folder = MakeButton(_russian ? "Открыть папку" : "Open folder", (_, _) =>
        {
            try
            {
                Directory.CreateDirectory(SelectiveSettingsProfiles.DirectoryPath);
                if (!PlatformShell.TryOpenFolder(SelectiveSettingsProfiles.DirectoryPath))
                    ShowError(new IOException("The profile folder could not be opened."));
            }
            catch (Exception ex)
            {
                ShowError(ex);
            }
        });
        folder.Margin = new Thickness(8, 0, 0, 0);
        importRow.Children.Add(folder);
        root.Children.Add(importRow);

        root.Children.Add(new TextBlock
        {
            Text = _russian ? "Сохранённые профили" : "Saved profiles",
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 18, 0, 6),
        });

        ScrollViewer scroll = new()
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = _profileList,
        };
        root.Children.Add(scroll);
        root.Children.Add(_status);
        Content = root;

        try
        {
            RefreshProfiles();
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private void SaveProfile(object sender, RoutedEventArgs e)
    {
        try
        {
            string[] selected = _categories
                .Where(category => category.IsChecked == true)
                .Select(category => (string)category.Tag)
                .ToArray();

            if (selected.Length == 0)
            {
                ShowStatus(_russian ? "Выберите хотя бы одну категорию." : "Select at least one category.");
                return;
            }

            string profileName = _name.Text.Trim();
            if (SelectiveSettingsProfiles.List().Contains(profileName, StringComparer.OrdinalIgnoreCase)
                && MessageBox.Show(
                    this,
                    string.Format(_russian ? "Профиль «{0}» уже существует. Перезаписать его?" : "Profile “{0}” already exists. Overwrite it?", profileName),
                    Title,
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question
                ) != MessageBoxResult.Yes)
                return;

            SelectiveSettingsProfiles.Save(profileName, selected);
            RefreshProfiles(_russian ? "Профиль сохранён." : "Profile saved.");
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private void ImportProfile(object sender, RoutedEventArgs e)
    {
        OpenFileDialog dialog = new()
        {
            Title = _russian ? "Импорт выборочного профиля" : "Import selective profile",
            Filter = "JSON (*.json)|*.json",
            CheckFileExists = true,
            Multiselect = false,
        };

        if (dialog.ShowDialog(this) != true)
            return;

        try
        {
            string name = Path.GetFileNameWithoutExtension(dialog.FileName);
            if (SelectiveSettingsProfiles.List().Contains(name, StringComparer.OrdinalIgnoreCase)
                && MessageBox.Show(
                    this,
                    string.Format(_russian ? "Профиль «{0}» уже существует. Перезаписать его?" : "Profile “{0}” already exists. Overwrite it?", name),
                    Title,
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question
                ) != MessageBoxResult.Yes)
                return;

            name = SelectiveSettingsProfiles.Import(dialog.FileName);
            RefreshProfiles(string.Format(
                _russian ? "Импортирован профиль «{0}»." : "Imported profile “{0}”.",
                name
            ));
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private void ExportProfile(string name)
    {
        SaveFileDialog dialog = new()
        {
            Title = _russian ? "Экспорт выборочного профиля" : "Export selective profile",
            FileName = name + ".json",
            DefaultExt = ".json",
            AddExtension = true,
            Filter = "JSON (*.json)|*.json",
        };

        if (dialog.ShowDialog(this) != true)
            return;

        try
        {
            SelectiveSettingsProfiles.Export(name, dialog.FileName);
            ShowStatus(_russian ? "Профиль экспортирован." : "Profile exported.");
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private void ApplyProfile(string name)
    {
        try
        {
            SelectiveSettingsProfiles.Profile profile = SelectiveSettingsProfiles.Read(name);
            SelectiveSettingsProfiles.PreviewResult preview = SelectiveSettingsProfiles.Preview(profile);
            IReadOnlyList<SelectiveSettingsProfiles.SettingChange> changes = preview.Changes;

            if (changes.Count == 0)
            {
                ShowStatus(_russian ? "Все параметры профиля уже установлены." : "The profile is already applied.");
                return;
            }

            string details = string.Join(
                Environment.NewLine,
                changes.Select(change => change.Name + ": " + change.Current + " → " + change.Next)
            );
            string prompt = (_russian
                ? "Будут изменены только параметры из выбранных категорий:"
                : "Only settings from the profile's selected categories will change:")
                + Environment.NewLine + Environment.NewLine
                + details
                + Environment.NewLine + Environment.NewLine
                + (_russian
                    ? "Остальные настройки и FastFlags не изменятся. Применить?"
                    : "All other settings and FastFlags will remain unchanged. Apply?");

            if (MessageBox.Show(this, prompt, Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;

            SelectiveSettingsProfiles.Apply(profile, preview.SettingsSnapshot);
            Applied?.Invoke(this, EventArgs.Empty);
            MessageBoxResult restart = MessageBox.Show(
                this,
                _russian
                    ? "Профиль применён и сохранён. Перезапустить Voidstrap сейчас, чтобы настройки, требующие перезапуска, вступили в силу?"
                    : "The profile was applied and saved. Restart Voidstrap now so settings that require a restart can take effect?",
                Title,
                MessageBoxButton.YesNo,
                MessageBoxImage.Information
            );

            if (restart == MessageBoxResult.Yes
                && !App.RestartApplication(["-settings", "-elevatedwait", Environment.ProcessId.ToString()], closeRuntime: false))
            {
                ShowStatus(_russian ? "Настройки сохранены, но перезапуск не удалось запустить." : "Settings were saved, but the restart could not be started.");
            }
            else
            {
                ShowStatus(_russian ? "Профиль применён." : "Profile applied.");
            }
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private void DeleteProfile(string name)
    {
        if (MessageBox.Show(
            this,
            string.Format(_russian ? "Удалить профиль «{0}»?" : "Delete profile “{0}”?", name),
            Title,
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning
        ) != MessageBoxResult.Yes)
            return;

        try
        {
            SelectiveSettingsProfiles.Delete(name);
            RefreshProfiles(_russian ? "Профиль удалён." : "Profile deleted.");
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private void RefreshProfiles(string status = "")
    {
        _profileList.Children.Clear();
        foreach (string name in SelectiveSettingsProfiles.List())
        {
            Grid row = new() { Margin = new Thickness(0, 4, 0, 4) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            TextBlock label = new()
            {
                Text = name,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                ToolTip = name,
            };
            row.Children.Add(label);

            Button apply = MakeButton(_russian ? "Просмотр и применение" : "Preview & apply", (_, _) => ApplyProfile(name));
            Grid.SetColumn(apply, 1);
            row.Children.Add(apply);

            Button export = MakeButton(_russian ? "Экспорт" : "Export", (_, _) => ExportProfile(name));
            export.Margin = new Thickness(6, 0, 0, 0);
            Grid.SetColumn(export, 2);
            row.Children.Add(export);

            Button delete = MakeButton(_russian ? "Удалить" : "Delete", (_, _) => DeleteProfile(name));
            delete.Margin = new Thickness(6, 0, 0, 0);
            Grid.SetColumn(delete, 3);
            row.Children.Add(delete);

            _profileList.Children.Add(row);
        }

        ShowStatus(status);
    }

    private void ShowStatus(string status) => _status.Text = status;

    private void ShowError(Exception exception)
    {
        App.Logger.WriteException("SelectiveSettingsProfiles", exception);
        MessageBox.Show(this, exception.Message, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private static Button MakeButton(string label, RoutedEventHandler handler)
    {
        Button button = new() { Content = label, Padding = new Thickness(10, 5, 10, 5) };
        button.Click += handler;
        return button;
    }
}
