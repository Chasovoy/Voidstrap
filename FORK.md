# Форк Chasovoy

Это личный форк [KloBraticc/Voidstrap](https://github.com/KloBraticc/Voidstrap), лицензия исходного проекта сохранена (GPL-3.0). Официальные сборки Voidstrap публикует только upstream. Файлы из этого репозитория — отдельная сборка.

## Что добавлено

Страница **Control** в боковой панели и команды:

```text
Voidstrap cli settings advise
Voidstrap cli settings presets
Voidstrap cli settings apply balanced
```

Пресеты: `balanced`, `competitive`, `cinematic`, `laptop`, `quiet`, `repair`.

Разбор смотрит настройки лаунчера и уже сохранённые FastFlags. Он объясняет, что включено, считает оценку и может применить пресет. Пресет меняет только настройки лаунчера и сразу сохраняет их. Чужие FastFlags он не удаляет и не скачивает списки флагов.

Язык текста — русский, если язык Windows русский. Для команд можно передать `ru` или `en` последним аргументом: `settings advise en`.

## Сборка Windows и релиз

В репозитории есть workflow **Extended desktop release**. Он по кнопке собирает `Voidstrap.exe` и кладёт zip в GitHub Releases.

1. Откройте Actions и разрешите workflows, если GitHub спросит.
2. Запустите **Extended desktop release**. Тег по умолчанию: `extended-1`.
3. Скачайте `Voidstrap-Windows-x64.zip` из Releases. Нужен [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0).

Либо из корня репозитория, если установлен GitHub CLI:

```powershell
gh workflow run "Extended desktop release" --ref main -f tag=extended-1 -f prerelease=true
```
