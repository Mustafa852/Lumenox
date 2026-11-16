# Lumenox

Lumenox is a Windows control and hardware-monitoring desktop application. It is built with .NET 8, WPF, and WPF-UI.

> This initial release provides the desktop shell, navigation, language/theme controls, and GitHub update delivery. Live sensors, monitor controls, and Windows tweaks are not connected yet. No system settings are changed.

## Download and install

After a GitHub Release is published, open [Lumenox Releases](https://github.com/Mustafa852/Lumenox/releases/latest) and download:

- **`Lumenox-Setup-win-x64.exe`** — recommended. Installs Lumenox for the current Windows user, adds a Start menu shortcut, and optionally creates a desktop shortcut. The app can be removed through Windows Settings → Apps.
- **`Lumenox-Portable-win-x64.exe`** — one self-contained file you can run directly by double-clicking. It does not need a separate .NET installation.

The installed app checks GitHub Releases when it starts. If a newer version exists, the header shows an **Update** button. Clicking it downloads the installer, verifies its SHA-256 checksum, closes Lumenox, and opens setup. Setup replaces the installed version and starts the updated app when finished.

## Publishing a release

The GitHub Actions workflow builds both Windows executables whenever a commit reaches the `main` or `master` branch. It automatically assigns an increasing `v0.1.N` release number and publishes the installer, portable executable, generated release notes, and `SHA256SUMS.txt`. For a manually versioned release, pushing a tag such as `v1.0.0` publishes that version instead. No installer is built or uploaded by hand. The GitHub repository's **Settings → Actions → General → Workflow permissions** must allow read/write access so the workflow can publish Releases.

## Developer build

Requirements: Windows x64 and .NET 8 SDK. From the repository root:

```powershell
dotnet restore .\ControlCenter.sln
dotnet build .\ControlCenter.sln -c Release
dotnet publish .\src\ControlCenter.App\ControlCenter.App.csproj `
  -c Release -p:PublishProfile=WinX64SelfContained `
  -o .\artifacts\publish\win-x64
```

The click-to-run executable is written to `artifacts\publish\win-x64\Lumenox.exe`. To compile the setup locally, install Inno Setup 6 and compile `installer\Lumenox.iss` after publishing.

## Automatic updates

The app reads the public latest-release endpoint for `Mustafa852/Lumenox`. Published releases must use numeric version tags prefixed with `v` and include the setup asset and checksum manifest with the names shown above. The app downloads over HTTPS and checks the installer SHA-256 before launching it.

## Architecture

```text
ControlCenter.sln
└── src/
    ├── ControlCenter.App/            WPF shell, Fluent UI, localization, updates
    ├── ControlCenter.Core/           Platform-independent models and module contracts
    └── ControlCenter.Infrastructure/ Windows APIs and hardware-library adapters
```

`Core` stays independent from WPF and Windows APIs. `Infrastructure` implements Core contracts. System-changing operations must save a JSON backup before writing, show a clear preview, require explicit user action, and provide a restore path.

## Packages and licenses

| Package | Purpose | Version | License |
| --- | --- | --- | --- |
| [WPF-UI](https://www.nuget.org/packages/WPF-UI/) | Fluent WPF controls and appearance | 4.3.0 | MIT |
| [LibreHardwareMonitorLib](https://www.nuget.org/packages/LibreHardwareMonitorLib/) | CPU/GPU/mainboard sensor integration (adapter planned) | 0.9.6 | MPL-2.0 |
| Microsoft.Extensions.Hosting | App startup and dependency injection | 8.0.1 | MIT |

Third-party packages retain their own licenses. The application itself is provided under the repository's MIT License.

## Screenshots

Screenshots will be added as the hardware modules are implemented.

## Contributing

Read [CONTRIBUTING.md](CONTRIBUTING.md) before opening a pull request. Bug reports should include Windows version and hardware model when relevant, with identifying information removed.

## Türkçe

### İndir ve kur

İlk sürüm GitHub’da yayınlandıktan sonra [Lumenox Releases](https://github.com/Mustafa852/Lumenox/releases/latest) sayfasından **`Lumenox-Setup-win-x64.exe`** dosyasını indirip aç. Kurulum Başlat menüsüne Lumenox kısayolu ekler; masaüstü kısayolu isteğe bağlıdır. Kurulum gerektirmeyen tek dosyalık sürüm için **`Lumenox-Portable-win-x64.exe`** dosyasını indirip çift tıkla.

Lumenox açılırken GitHub’daki son sürümü kontrol eder. Yeni sürüm varsa üst bölümde **Güncelle** düğmesi görünür. Tıklayınca kurulum dosyası indirilir, SHA-256 özeti doğrulanır, uygulama kapatılır ve kurulum başlatılır. Kurulum tamamlanınca güncel uygulama açılır.

Dosyaları `Mustafa852/Lumenox` deposunun `main` dalına gönderdiğinde GitHub Actions her güncellemede `.exe` ve kurulum dosyasını otomatik üretip Release sayfasına ekler. Son kullanıcıların .NET SDK veya PowerShell komutlarına ihtiyacı yoktur.

Şu an arayüz, gezinme, tema/dil kontrolleri ve güncelleme altyapısı hazır. Donanım taraması, monitör kontrolü ve Windows özelleştirmeleri henüz etkin değil. Uygulama yönetici izni istemeden başlar ve sistem ayarlarını değiştirmez.
