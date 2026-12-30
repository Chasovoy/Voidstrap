# Форк Chasovoy

Это личный форк [KloBraticc/Voidstrap](https://github.com/KloBraticc/Voidstrap). Исходная лицензия GPL-3.0 и уведомления об авторских правах сохранены. Этот репозиторий и его сборки не являются официальным выпуском Voidstrap.

## Control

В боковой панели добавлена страница **Control**. Она анализирует настройки лаунчера и сохранённые FastFlags, показывает потенциальные конфликты, объясняет выбранные параметры и предлагает шесть профилей:

- `balanced` — сбалансированные настройки запуска и графики;
- `competitive` — настройки с приоритетом на отзывчивость и низкую задержку;
- `cinematic` — визуальные эффекты без включения генерации кадров;
- `laptop` — менее агрессивные загрузки и снижение ресурсов игры, когда она не в фокусе;
- `quiet` — меньше уведомлений и аналитики лаунчера;
- `repair` — повторная загрузка клиента Roblox и возврат канала по умолчанию.

Перед применением профиль показывает точный список изменений и запрашивает подтверждение. Профили меняют только перечисленные настройки лаунчера. Они не удаляют и не импортируют FastFlags.

## Команды

```text
Voidstrap cli settings advise
Voidstrap cli settings presets
Voidstrap cli settings preview balanced
Voidstrap cli settings apply balanced
Voidstrap cli settings preview repair
Voidstrap cli settings apply repair --confirm
Voidstrap cli settings fix
Voidstrap cli settings fix --confirm
```

Команда `preview` ничего не меняет. Команда `apply` сохраняет выбранные значения. Для `repair` обязательно явное подтверждение `--confirm`, потому что следующий запуск заново загрузит Roblox.

Команда `settings fix` сначала только показывает безопасные исправления. Для применения повторите её с `--confirm`. Она не изменяет FastFlags, графические и accessibility-настройки, приватность, звук или канал Roblox.

Язык отчёта выбирается автоматически по языку Windows. Для CLI можно передать `ru` или `en` после команды, например `settings advise en`.

## Сборка Windows и релиз

Workflow **Extended desktop release** запускается вручную из вкладки Actions. Он использует штатный `publish-all.ps1` и его Windows launcher packaging, затем проверяет архив и прикрепляет его вместе с SHA-256 контрольной суммой к GitHub Release.

1. Откройте Actions и выберите **Extended desktop release**.
2. Запустите workflow. По умолчанию используется тег `extended-1` и статус prerelease.
3. Скачайте `Voidstrap-Windows-x64.zip` и файл `Voidstrap-Windows-x64.zip.sha256` из Releases.
4. Проверьте архив в PowerShell: `$actual = (Get-FileHash .\\Voidstrap-Windows-x64.zip -Algorithm SHA256).Hash.ToLowerInvariant(); $expected = (Get-Content .\\Voidstrap-Windows-x64.zip.sha256).Split(' ')[0]; $actual -eq $expected` должно вернуть `True`.

Для запуска требуется [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0). Установщик не публикуется: workflow выпускает проверенный ZIP с итоговым `Voidstrap.exe`, лицензиями и уведомлениями о сторонних компонентах.

Из корня репозитория workflow можно запустить через GitHub CLI:

```powershell
gh workflow run "Extended desktop release" --ref main -f tag=extended-1 -f prerelease=true
```
