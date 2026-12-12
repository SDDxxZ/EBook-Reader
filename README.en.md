# EBook Reader

[Русская версия](README.md)

A WinUI 3 desktop e-book reader for Windows. The app runs unpackaged; building or launching it does not require MSIX packaging or a signing certificate.

## Features

- Import and read EPUB and FB2 books.
- A library with search, sorting, and saved reading progress.
- Table of contents, bookmarks, and in-book text search.
- Reading appearance settings for font, size, line spacing, margins, content width, theme, and justified text.
- Continuous and paginated reading modes; an optional two-page spread is available in paginated mode.
- Russian and English UI localization.

## Requirements

- Windows 10 version 2004 (build 19041) or later, including Windows 11.
- .NET SDK 8.0.428 or a later .NET 8 servicing release. The SDK version is specified in `global.json`.
- Windows SDK 10.0.19041.0 or later and the WinUI 3 / Windows App SDK 1.8 build tools.
- Microsoft Edge WebView2 Runtime.

The project targets `net8.0-windows10.0.19041.0` and references `Microsoft.WindowsAppSDK` version `1.8.260921001`. The Windows App SDK is configured for self-contained deployment; the WebView2 Runtime must be installed separately.

## Build and run

Open PowerShell in the repository root:

```powershell
dotnet restore .\BookReader.sln
dotnet build .\BookReader.sln --configuration Release
dotnet run --project .\src\BookReader.App\BookReader.App.csproj --configuration Debug
```

To create a self-contained unpackaged x64 build:

```powershell
dotnet publish .\src\BookReader.App\BookReader.App.csproj `
  --configuration Release `
  --runtime win-x64 `
  --self-contained true `
  --property:Platform=x64
```

The project sets the publish directory, which ends in `publish-current`. To publish for another architecture, select the matching Windows RID and platform, such as `win-arm64` and `ARM64`.

## Tests

```powershell
dotnet test .\BookReader.sln --configuration Release
```

The test project covers book parsing and database operations. The application UI is Windows-only; the parser and test project target .NET 8.
