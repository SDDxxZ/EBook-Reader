# EBook Reader

[English](README.en.md)

Десктопная читалка электронных книг для Windows на WinUI 3. Приложение запускается в unpackaged-режиме: MSIX и сертификат для сборки или запуска не требуются.

## Возможности

- Импорт и чтение книг в форматах EPUB и FB2.
- Библиотека с поиском, сортировкой и сохранением прогресса.
- Оглавление, закладки и поиск по тексту книги.
- Настройки оформления текста: шрифт, размер, интервал, поля, ширина, тема и выравнивание по ширине.
- Непрерывный и постраничный режимы; в постраничном режиме можно включить разворот из двух страниц.
- Локализация интерфейса на русском и английском языках.

## Требования

- Windows 10 версии 2004 (сборка 19041) или новее, включая Windows 11.
- .NET SDK 8.0.428 или более поздняя версия исправлений .NET 8. Версия SDK задаётся в `global.json`.
- Windows SDK 10.0.19041.0 или новее и инструменты сборки WinUI 3 / Windows App SDK 1.8.
- Microsoft Edge WebView2 Runtime.

Проект использует `Microsoft.WindowsAppSDK` версии `1.8.260921001` и нацелен на `net8.0-windows10.0.19041.0`. Windows App SDK включён в self-contained конфигурацию приложения; WebView2 Runtime должен быть установлен отдельно.

## Сборка и запуск

Откройте PowerShell в корне репозитория:

```powershell
dotnet restore .\BookReader.sln
dotnet build .\BookReader.sln --configuration Release
dotnet run --project .\src\BookReader.App\BookReader.App.csproj --configuration Debug
```

Для создания self-contained unpackaged-сборки x64:

```powershell
dotnet publish .\src\BookReader.App\BookReader.App.csproj `
  --configuration Release `
  --runtime win-x64 `
  --self-contained true `
  --property:Platform=x64
```

Каталог публикации задаётся проектом и заканчивается на `publish-current`. Чтобы собрать для другой архитектуры, укажите соответствующий Windows RID и платформу, например `win-arm64` и `ARM64`.

## Тесты

```powershell
dotnet test .\BookReader.sln --configuration Release
```

Тестовый проект проверяет парсинг книг и операции с базой данных. Интерфейс приложения предназначен для Windows; парсер и тестовый проект используют .NET 8.
