# Lumenox

Lumenox is an open-source Windows desktop control center for local hardware monitoring, display controls, and reversible Windows personalization. The interface is available in Turkish and English and supports dark and light themes.

## Features

- **Overview:** live CPU load, memory use, GPU identification/load when exposed by the hardware, connected displays, and suggestions based on detected capabilities.
- **Hardware:** CPU, memory, drive capacity, and supported CPU/GPU temperatures, loads, clocks, and fan sensors. Sensor availability depends on the device, firmware, driver, and LibreHardwareMonitor support. Motherboard and some fan sensors can require the optional administrator restart; the normal launch stays unelevated.
- **Displays:** Windows-reported monitor model, current resolution and refresh rate, maximum refresh rate for that resolution, and connection type. External brightness/contrast uses DDC/CI; laptop brightness uses WMI when available. Windows DisplayConfig exposes HDR state and changes, and Windows display modes provide refresh-rate choices. Brightness sync and Game/Night/Standard brightness profiles apply only to displays that report writable brightness support.
- **Personalization:** five separate options for taskbar acrylic, taskbar search visibility, the Windows 11 classic context menu, File Explorer extension/hidden-file visibility, and Game Mode/power plans. Each change shows its effect and asks for confirmation; a JSON registry/power-plan backup is saved before the change and can be restored in one operation.
- **Window and tray:** standard minimize, maximize/restore, close, resizing, and Alt+F4 behavior. Minimize-to-tray can be enabled in Settings; the tray menu can restore or exit the app.
- **Updates:** checks the public GitHub Releases API. When the user starts an update, Lumenox downloads the setup package over HTTPS, checks its SHA-256, and launches the installer.

All hardware readings are processed locally. Windows changes are made only after the user confirms them. A JSON backup is kept under `%AppData%\Lumenox` so supported changes can be restored from the app.

## Supported behavior and limits

Hardware and display controls vary by computer and monitor. Lumenox reports unavailable sensors or controls rather than filling them with estimated values, and shows why a monitor control is unavailable. DDC/CI must be enabled and supported by the monitor for external brightness/contrast controls. HDR and refresh-rate choices depend on Windows, the graphics driver, and the display. Some motherboard/fan sensors need administrator access; only the optional sensor restart requests elevation.

Taskbar acrylic uses a Windows composition interface that may change between Windows builds. If it is unavailable or rejected by Explorer, Lumenox reports the failure and restores any taskbar windows it already changed. Performance plans can increase power use, temperature, and fan noise. The restore action uses the values Lumenox backed up before its changes.

## Screenshots

Lumenox displays live values from the computer it is running on. The repository does not use mock hardware values as screenshots; representative screenshots will be published after they are captured and checked on supported hardware. The main screenshot views are the Overview, Displays, Hardware, and Windows Tweaks pages.

## Download and install

Open [Lumenox Releases](https://github.com/Mustafa852/Lumenox/releases/latest) and download one of these assets:

- **`Lumenox-Setup-win-x64.exe`** — installs for the current Windows user, adds a Start menu shortcut, and optionally creates a desktop shortcut. Remove it through Windows Settings → Apps.
- **`Lumenox-Portable-win-x64.zip`** — extract the complete folder and run `Lumenox.exe`. The application is self-contained and does not need a separate .NET installation. The executable and its runtime files remain separate inside the folder.

The app checks for updates at startup. If a newer release is available, select **Update** to download and verify the installer, close Lumenox, and launch setup. Setup installs the update and starts the app when it finishes.

## Build from source

Requirements: Windows x64, .NET 8 SDK, and (for the installer) Inno Setup 6.

```powershell
dotnet restore .\ControlCenter.sln
dotnet build .\ControlCenter.sln -c Release
dotnet publish .\src\ControlCenter.App\ControlCenter.App.csproj `
  -c Release -p:PublishProfile=WinX64SelfContained `
  -o .\artifacts\publish\win-x64
```

The publish directory contains `Lumenox.exe` and the required supporting runtime files. Compile `installer\Lumenox.iss` with Inno Setup 6 to create the setup package. The release workflow creates a portable ZIP and a `SHA256SUMS.txt` manifest from the generated files.

## Release and code signing

GitHub Actions prepares Release-mode packages for commits to `main`/`master` and publishes version tags. SignPath is disabled by default. After SignPath Foundation approves the project, set the repository variable `SIGNPATH_ENABLED` to `true` and configure the SignPath secret/variables below; only then will Actions submit both `Lumenox.exe` and the Inno Setup installer for signing. Until then, any SignPath values that happen to be present are ignored. A configured Authenticode PFX remains an independent alternative. If no signer is configured, the tagged release is still published as unsigned and clearly labeled; Windows SmartScreen may show an unknown-publisher warning. Do not treat an unsigned build as signed.

The current `v1.0.0` release is unsigned. SignPath Foundation did not approve the initial application because the project is new, and no Authenticode PFX is configured. SmartScreen may show an unknown-publisher warning. The project may reapply after its community visibility grows.

After SignPath approval, set repository variable `SIGNPATH_ENABLED` to `true`, configure secret `SIGNPATH_API_TOKEN`, and set variables `SIGNPATH_ORGANIZATION_ID`, `SIGNPATH_PROJECT_SLUG`, `SIGNPATH_SIGNING_POLICY_SLUG`, `SIGNPATH_APP_ARTIFACT_CONFIGURATION`, and `SIGNPATH_INSTALLER_ARTIFACT_CONFIGURATION`. Until approval, leave `SIGNPATH_ENABLED` unset or set to `false`; the workflow will not submit signing requests. When enabled, it fails clearly if required SignPath values are missing. The alternative PFX path uses `WINDOWS_SIGNING_CERT_BASE64` and `WINDOWS_SIGNING_CERT_PASSWORD` repository secrets.

- **Committers and reviewers:** Mustafa852 (repository owner and current maintainer).
- **Privacy policy:** [PRIVACY.md](PRIVACY.md).

Code signing identifies the publisher and can help reputation build over time. It does not guarantee that SmartScreen or antivirus software will never show a warning. Published assets and their checksums are listed on the [Releases page](https://github.com/Mustafa852/Lumenox/releases).

## Privacy

Lumenox does not collect analytics or transmit personal user data. It reads hardware data locally and contacts GitHub Releases for update checks and, when an update is selected, to download the release assets. Read the [privacy policy](PRIVACY.md) for details.

## Project structure

```text
ControlCenter.sln
└── src/
    ├── ControlCenter.App/            WPF UI, settings, updates, and user workflows
    ├── ControlCenter.Core/           Platform-independent models and contracts
    └── ControlCenter.Infrastructure/ Windows APIs and hardware monitoring
```

`Core` stays independent from WPF and Windows APIs. `Infrastructure` implements the platform-facing contracts. The application is licensed under MIT; third-party packages keep their own licenses.

## Türkçe

Lumenox; donanım değerlerini yerel olarak gösteren, ekran kontrolleri sunan ve Windows kişiselleştirmelerini geri alınabilir biçimde uygulayan açık kaynaklı bir Windows kontrol merkezidir. Arayüz Türkçe ve İngilizce çalışır; açık ve koyu tema destekler.

- **Genel Bakış:** CPU kullanımı, bellek, destekleniyorsa GPU yükü, bağlı ekranlar ve algılanan özelliklere göre öneriler.
- **Donanım:** CPU, bellek, disk kapasitesi ve donanım/sürücü tarafından sağlanan sıcaklık, yük, saat hızı ve fan sensörleri. Bazı anakart/fan sensörleri için kullanıcı isterse yönetici yetkisiyle yeniden başlatabilir; normal açılış yönetici yetkisi istemez.
- **Ekranlar:** ekran adı, çözünürlük, yenileme hızı, bağlantı türü, HDR durumu ve Windows/monitör desteklediğinde parlaklık/kontrast kontrolleri. Harici ekranlarda DDC/CI, dizüstülerde destekleniyorsa Windows WMI kullanılır.
- **Windows özelleştirme:** görev çubuğu akriliği, arama görünümü, klasik sağ tık menüsü, Dosya Gezgini görünürlüğü, Oyun Modu ve güç planları. Her işlem için açık onay alınır ve önceki değerler yedeklenir.
- **Pencere ve sistem tepsisi:** küçült, büyüt/geri yükle, kapat, yeniden boyutlandırma ve Alt+F4. Ayarlardan sistem tepsisine küçültme açılabilir.
- **Güncelleme:** GitHub Releases kontrol edilir. Güncelleme kullanıcı tarafından başlatıldığında kurulum dosyasının SHA-256 özeti doğrulanır.

Sensör ve ekran kontrolleri bilgisayara, monitöre, sürücüye ve Windows sürümüne bağlıdır. Desteklenmeyen değerler tahmin edilmez. Harici monitörlerde DDC/CI açık olmalıdır. HDR ve yenileme hızı seçenekleri Windows/ekran kartı sürücüsü/monitör desteğine bağlıdır. Windows değişiklikleri yalnızca onayınızdan sonra yapılır ve `%AppData%\Lumenox` altındaki yedekten geri yüklenebilir.

## Ekran görüntüleri

Lumenox çalıştığı bilgisayardaki canlı değerleri gösterir. Depoda yapay donanım değerleriyle hazırlanmış ekran görüntüleri kullanılmaz; temsilî görüntüler desteklenen donanımda çekilip kontrol edildikten sonra eklenecektir. Temel görüntüler Genel Bakış, Ekranlar, Donanım ve Windows Özelleştirme sayfaları içindir.

## İndir ve derle

Yayınlanmış bir sürüm olduğunda [Lumenox Releases](https://github.com/Mustafa852/Lumenox/releases/latest) sayfasından **`Lumenox-Setup-win-x64.exe`** kurulum dosyasını veya **`Lumenox-Portable-win-x64.zip`** taşınabilir paketini indir. Taşınabilir pakette `Lumenox.exe` ile gerekli çalışma zamanı dosyaları birlikte bulunur; ayrıca .NET kurman gerekmez.

Kaynak koddan derlemek için Windows x64 ve .NET 8 SDK gerekir. Üstteki PowerShell komutları Release derlemesi ve self-contained yayın üretir. Kurulum paketini yerelde derlemek için Inno Setup 6 gerekir.

SignPath Foundation projeyi onaylayana kadar SignPath devre dışı kalır; `SIGNPATH_ENABLED` variable'ını eklemeyin veya `false` bırakın. Onaydan sonra bunu `true` yapın ve `SIGNPATH_API_TOKEN` secret'ı ile `SIGNPATH_ORGANIZATION_ID`, `SIGNPATH_PROJECT_SLUG`, `SIGNPATH_SIGNING_POLICY_SLUG`, `SIGNPATH_APP_ARTIFACT_CONFIGURATION` ve `SIGNPATH_INSTALLER_ARTIFACT_CONFIGURATION` variable'larını ekleyin. SignPath açıkken gerekli değerlerden biri eksikse iş akışı anlaşılır bir hatayla durur. Yapılandırılmış Authenticode PFX bağımsız bir alternatif olarak kullanılabilir; hiçbiri ayarlı değilse sürüm açıkça imzasız yayımlanır ve SmartScreen uyarısı gösterebilir. İmza varmış gibi gösterilmez. Kod imzası SmartScreen veya antivirüs uyarısı olmayacağını garanti etmez.

Mevcut `v1.0.0` sürümü imzasızdır. SignPath Foundation ilk başvuruyu projenin yeni olması nedeniyle onaylamadı ve Authenticode PFX yapılandırılmadı. SmartScreen bilinmeyen yayıncı uyarısı gösterebilir. Topluluk görünürlüğü arttıktan sonra tekrar başvurulabilir.
