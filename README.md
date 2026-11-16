# Lumenox

Lumenox is a Windows control and hardware-monitoring desktop application. It is built with .NET 8, WPF, and WPF-UI.

> This initial release provides the desktop shell, navigation, language/theme controls, and GitHub update delivery. Live sensors, monitor controls, and Windows tweaks are not connected yet. No system settings are changed.

## Download and install

After a GitHub Release is published, open [Lumenox Releases](https://github.com/Mustafa852/Lumenox/releases/latest) and download:

- **`Lumenox-Setup-win-x64.exe`** — recommended. Installs Lumenox for the current Windows user, adds a Start menu shortcut, and optionally creates a desktop shortcut. The app can be removed through Windows Settings → Apps.
- **`Lumenox-Portable-win-x64.zip`** — a self-contained portable folder. Extract it, then run `Lumenox.exe`; it does not need a separate .NET installation.

The installed app checks GitHub Releases when it starts. If a newer version exists, the header shows an **Update** button. Clicking it downloads the installer, verifies its SHA-256 checksum, closes Lumenox, and opens setup. Setup replaces the installed version and starts the updated app when finished.

## Publishing a release

The GitHub Actions workflow builds the Windows installer and portable archive whenever a commit reaches the `main` or `master` branch. It automatically assigns an increasing `v0.1.N` release number. A GitHub Release is published only when code signing is configured and completed; without signing credentials, CI builds the packages for validation and skips publishing. For a manually versioned release, pushing a tag such as `v1.0.0` selects that version. The GitHub repository's **Settings → Actions → General → Workflow permissions** must allow read/write access so the workflow can publish Releases.

### Code signing

## Code signing policy

SignPath Foundation signing is pending approval and configuration. Until then, GitHub releases are not published by this workflow unless the existing Authenticode certificate secrets are configured.

Free code signing provided by [SignPath.io](https://signpath.io/), certificate by [SignPath Foundation](https://signpath.org/).

- **Committers and reviewers:** Mustafa852 (repository owner and current maintainer).
- **Signing approver:** Mustafa852 (current maintainer; each release signing request will be reviewed before approval).
- **Privacy policy:** [PRIVACY.md](PRIVACY.md).

The release workflow can sign `Lumenox.exe`, the installer, and the Inno Setup uninstaller with a configured Authenticode certificate. Code signing identifies the publisher and helps reputation build over time, but does not guarantee that a new release will never show a SmartScreen warning or antivirus detection. The [latest downloads](https://github.com/Mustafa852/Lumenox/releases/latest) are published releases.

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

İlk sürüm GitHub’da yayınlandıktan sonra [Lumenox Releases](https://github.com/Mustafa852/Lumenox/releases/latest) sayfasından **`Lumenox-Setup-win-x64.exe`** dosyasını indirip aç. Kurulum Başlat menüsüne Lumenox kısayolu ekler; masaüstü kısayolu isteğe bağlıdır. Kurulum gerektirmeyen taşınabilir sürüm için **`Lumenox-Portable-win-x64.zip`** dosyasını çıkar ve klasör içindeki `Lumenox.exe` dosyasını çalıştır. İki seçenek de ayrı .NET kurulumu gerektirmez.

Lumenox açılırken GitHub’daki son sürümü kontrol eder. Yeni sürüm varsa üst bölümde **Güncelle** düğmesi görünür. Tıklayınca kurulum dosyası indirilir, SHA-256 özeti doğrulanır, uygulama kapatılır ve kurulum başlatılır. Kurulum tamamlanınca güncel uygulama açılır.

Dosyaları `Mustafa852/Lumenox` deposunun `main` dalına gönderdiğinde GitHub Actions kurulum dosyasını ve taşınabilir ZIP arşivini otomatik üretip Release sayfasına ekler. Son kullanıcıların .NET SDK veya PowerShell komutlarına ihtiyacı yoktur.

### Kod imzalama

SignPath Foundation başvurusu ve SignPath entegrasyonu henüz onay/bekleme aşamasındadır. Mevcut iş akışı, imzalama kimlik bilgisi yoksa paketleri doğrulama için derler ancak GitHub Release yayımlamaz. Kod imzası yayıncıyı doğrular ve zamanla itibara katkı sağlar; yeni sürümlerde SmartScreen veya antivirüs uyarısı olmayacağını garanti etmez.

Şu an arayüz, gezinme, tema/dil kontrolleri ve güncelleme altyapısı hazır. Donanım taraması, monitör kontrolü ve Windows özelleştirmeleri henüz etkin değil. Uygulama yönetici izni istemeden başlar ve sistem ayarlarını değiştirmez.
