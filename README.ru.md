# Voidstrap — форк Chasovoy

[![Upstream](https://img.shields.io/badge/upstream-KloBraticc%2FVoidstrap-blue)](https://github.com/KloBraticc/Voidstrap)
[![License](https://img.shields.io/badge/license-GPL--3.0-green)](LICENSE)

**Независимый неофициальный форк [KloBraticc/Voidstrap](https://github.com/KloBraticc/Voidstrap), который поддерживает [Chasovoy](https://github.com/Chasovoy).** Он сохраняет исходный Voidstrap в качестве основы и добавляет собственный Центр управления настройками, профили, диагностику, команды CLI и безопасные исправления с предварительным просмотром и подтверждением.

Это не официальный выпуск Voidstrap. Проект не связан с Roblox и не одобрен командой upstream.

[English README](README.md) · [Подробно об изменениях форка](FORK.md) · [План перехода на Rust](RUST-MIGRATION.md) · [Исходный проект](https://github.com/KloBraticc/Voidstrap)

## Чем отличается форк

- **Control Center:** анализирует настройки лаунчера и сохранённые FastFlags, показывает потенциальные конфликты и объясняет найденные параметры.
- **Шесть профилей:** Balanced, Competitive, Cinematic, Laptop, Quiet и Repair. Каждый профиль меняет только явно перечисленные параметры лаунчера.
- **Предварительный просмотр:** до применения пользователь видит текущие и новые значения и подтверждает изменения.
- **Safe Fixes:** предлагает ограниченный набор исправлений известных проблем конфигурации. Не переписывает FastFlags и не меняет графику, специальные возможности, звук, приватность или канал Roblox.
- **CLI:** позволяет получать отчёты, просматривать профили, предварительно оценивать изменения и применять выбранные действия из командной строки.
- **Отдельная сборка Windows:** собственный workflow упаковывает штатный Windows launcher, проверяет юридические уведомления и формирует SHA-256.

Центр управления — это уже не только отчёт: в нём есть интерактивные переключатели поведения лаунчера, настройка загрузок, приоритета процесса и CPU affinity, управление аналитикой и логами, встроенный менеджер профилей, а также быстрые переходы к редактору FastFlags, модам, генератору модов, пакам модов, расширениям, эффектам и темам. Это использует существующие механизмы Voidstrap; детали и ограничения описаны в [FORK.md](FORK.md).

## Загрузка

**Релизы форка публикуются отдельно от upstream.** Не следует считать, что загрузка с официальной страницы релизов Voidstrap содержит изменения Chasovoy.

- [Скачать Windows x64 ZIP — extended-2](https://github.com/Chasovoy/Voidstrap/releases/download/extended-2/Voidstrap-Windows-x64.zip)
- [Контрольная сумма SHA-256](https://github.com/Chasovoy/Voidstrap/releases/download/extended-2/Voidstrap-Windows-x64.zip.sha256)
- [Все релизы форка](https://github.com/Chasovoy/Voidstrap/releases)
- [Workflow сборки и публикации](https://github.com/Chasovoy/Voidstrap/actions/workflows/extended-release.yml)

Собственный workflow пока рассчитан на **Windows x64**. Текущий опубликованный предварительный релиз — [extended-2](https://github.com/Chasovoy/Voidstrap/releases/tag/extended-2), опубликованный 31 декабря 2026 года из коммита `631d8eee3a35bc2fb07207416d89f9119b6e2dc1`. В нём находятся `Voidstrap-Windows-x64.zip` и файл контрольной суммы `.sha256`. Эта сборка содержит состояние ветки `main` на указанном коммите: интерактивный Центр управления, выборочные профили настроек, усиленную защиту распаковки ZIP-архивов управляемых модов и безопасную обработку тайм-аута блокировки хранилища модов. Открытые PR не входят в выпуск, пока не слиты в коммит релиза. Обычный push создаёт временный Actions artifact. Для создания или обновления публичного GitHub Release сопровождающий вручную запускает **Extended desktop release** во вкладке Actions.

Пакет представляет собой ZIP с готовым `Voidstrap.exe`, лицензиями и уведомлениями о сторонних компонентах. Это **не установщик**. Текущая сборка не подписана цифровой подписью и требует [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0). Проверяйте ZIP по приложенному файлу SHA-256.

Официальные сборки и способы установки оригинального проекта доступны в [KloBraticc/Voidstrap](https://github.com/KloBraticc/Voidstrap). Они поддерживаются отдельно и не содержат дополнений этого форка.

## Сборка из исходников

Клонируйте именно этот репозиторий, а не upstream:

```powershell
git clone --recurse-submodules https://github.com/Chasovoy/Voidstrap.git
cd Voidstrap
powershell -NoProfile -ExecutionPolicy Bypass -File .\\publish-all.ps1 -Only windows -NoPause
```

Нужен [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0) версии 11.0.100 или новее, а также нативные инструменты сборки Windows из [инструкции upstream](https://github.com/KloBraticc/Voidstrap#building). Для уже существующей копии репозитория:

```powershell
git submodule update --init --recursive
```

Готовый файл появится в `PublishedBuilds\\Windows\\Voidstrap.exe`. Для запуска нужен [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0).

В исходном проекте есть проекты для Windows, Linux, macOS и Android. Однако собственный workflow этого форка в данный момент выпускает только Windows x64. Наличие унаследованной поддержки платформ не означает, что форк уже публикует и проверяет релизы для каждой из них.

## Ссылки и поддержка

- Исходный код, Issues и предложения для этого форка: [Chasovoy/Voidstrap](https://github.com/Chasovoy/Voidstrap).
- Документация отличий: [FORK.md](FORK.md).
- Релизы форка: [GitHub Releases](https://github.com/Chasovoy/Voidstrap/releases).
- Автоматизация сборки: [GitHub Actions](https://github.com/Chasovoy/Voidstrap/actions).
- Оригинальный Voidstrap: [KloBraticc/Voidstrap](https://github.com/KloBraticc/Voidstrap).
- Документация и сообщество оригинального проекта: [Wiki](https://wiki.voidstrapp.pages.dev/) · [Discord](https://discord.gg/5tJBqBH8ck).

Проблемы Control Center, профилей, Safe Fixes и упаковки форка отправляйте в [Issues этого репозитория](https://github.com/Chasovoy/Voidstrap/issues). Если ошибка воспроизводится и в неизменённой версии upstream, можно обратиться в [трекер оригинального проекта](https://github.com/KloBraticc/Voidstrap/issues). Уязвимости безопасности не публикуйте в открытых Issues — используйте [SECURITY.md](SECURITY.md).

## Что такое Voidstrap

Voidstrap — лаунчер и инструмент настройки Roblox. Это не эксплойт: проект не внедряет читы и не предназначен для обхода механизмов безопасности Roblox. Используйте возможности модификации клиента и файлов только с учётом правил Roblox и применимых правил платформы.

## Лицензии и авторство

Форк сохраняет применимые лицензии и уведомления исходного проекта. Код Voidstrap распространяется под [GNU GPL версии 3](LICENSE); уведомления Corestrap и Fishstrap находятся в [LICENSE.CORESTRAP](LICENSE.CORESTRAP) и [LICENSE.FISHSTRAP](LICENSE.FISHSTRAP). Сторонние компоненты сохраняют собственные лицензии. Перед распространением изменений изучите [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt) и полные тексты лицензий.

Это независимый форк. Исходные уведомления об авторских правах и атрибуция сохранены. Изменения Chasovoy отражены в [FORK.md](FORK.md) и истории Git.
