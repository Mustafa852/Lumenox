# Lumenox

Lumenox is an open-source Windows desktop control center for local hardware monitoring, display controls, and reversible Windows personalization. The interface is available in Turkish and English and supports dark and light themes.

## Features

- **Overview:** live CPU load, memory use, GPU identification/load when exposed by the hardware, connected displays, and suggestions based on detected capabilities.
- **Hardware:** CPU, memory, drive capacity, and supported CPU/GPU temperatures, loads, clocks, and fan sensors. Sensor availability depends on the device, firmware, driver, and LibreHardwareMonitor support. Motherboard and some fan sensors can require the optional administrator restart; the normal launch stays unelevated.
- **Displays:** connected display names, current resolution and refresh rate, supported refresh choices, connection type, HDR state, and brightness/contrast controls when Windows or the display exposes them. DDC/CI is used for external monitor controls; laptop brightness uses Windows WMI when available.
- **Personalization:** taskbar acrylic, taskbar search visibility, the Windows 11 classic context menu, File Explorer extension/hidden-file visibility, Game Mode, and Windows performance plans. Each change has an explicit confirmation and a saved restore point.
- **Window and tray:** standard minimize, maximize/restore, close, resizing, and Alt+F4 behavior. Minimize-to-tray can be enabled in Settings; the tray menu can restore or exit the app.
- **Updates:** checks the public GitHub Releases API. When the user starts an update, Lumenox downloads the setup package over HTTPS, checks its SHA-256, and launches the installer.

All hardware readings are processed locally. Windows changes are made only after the user confirms them. A JSON backup is kept under `%AppData%\Lumenox` so supported changes can be restored from the app.

## Supported behavior and limits

Hardware and display controls vary by computer and monitor. Lumenox reports unavailable sensors or controls rather than filling them with estimated values. DDC/CI must be enabled and supported by the monitor for external brightness/contrast controls. HDR and refresh-rate choices depend on Windows, the graphics driver, and the display. Some motherboard/fan sensors need administrator access; only the optional sensor restart requests elevation.

Taskbar acrylic uses a Windows composition interface that may change between Windows builds. If it is unavailable or rejected by Explorer, Lumenox reports the failure and restores any taskbar windows it already changed. Performance plans can increase power use, temperature, and fan noise. The restore action uses the values Lumenox backed up before its changes.

## Download and install

Open [Lumenox Releases](https://github.com/Mustafa852/Lumenox/releases/latest) and download one of these assets when a release is available:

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

GitHub Actions prepares Release-mode packages for commits to `main`/`master` and version tags. Signed releases require configured Authenticode credentials. Alpha tags are published as pre-releases so they can be tested before code signing is available; an unsigned alpha is clearly labeled and may trigger SmartScreen. The current PFX signing path uses repository secrets; the SignPath Foundation action templates are present but inactive until the project is approved and SignPath identifiers/secrets are configured. Do not treat an unsigned build as signed.

Free code signing provided by [SignPath.io](https://signpath.io/), certificate by [SignPath Foundation](https://signpath.org/).

- **Committers and reviewers:** Mustafa852 (repository owner and current maintainer).
- **Signing approver:** Mustafa852 (current maintainer; release requests will be reviewed before approval).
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

## İndir ve derle

Yayınlanmış bir sürüm olduğunda [Lumenox Releases](https://github.com/Mustafa852/Lumenox/releases/latest) sayfasından **`Lumenox-Setup-win-x64.exe`** kurulum dosyasını veya **`Lumenox-Portable-win-x64.zip`** taşınabilir paketini indir. Taşınabilir pakette `Lumenox.exe` ile gerekli çalışma zamanı dosyaları birlikte bulunur; ayrıca .NET kurman gerekmez.

Kaynak koddan derlemek için Windows x64 ve .NET 8 SDK gerekir. Üstteki PowerShell komutları Release derlemesi ve self-contained yayın üretir. Kurulum paketini yerelde derlemek için Inno Setup 6 gerekir.

SignPath Foundation başvurusu/onayı ve entegrasyonu tamamlanana kadar SignPath imzalama adımları pasiftir. İmzasız `-alpha` etiketleri test için ön sürüm olarak yayımlanabilir ve SmartScreen uyarısı gösterebilir; kararlı Release'ler imzalama yapılandırması gerektirir. Kod imzası SmartScreen veya antivirüs uyarısı olmayacağını garanti etmez.
