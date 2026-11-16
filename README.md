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

GitHub Actions prepares Release-mode packages for commits to `main`/`master` and publishes version tags. If SignPath Foundation has approved the project and all SignPath repository secrets/variables are configured, Actions submits both `Lumenox.exe` and the Inno Setup installer for signing. Otherwise, a configured Authenticode PFX is used. If neither signer is configured, the tagged release is still published as unsigned and clearly labeled; Windows SmartScreen may show an unknown-publisher warning. Do not treat an unsigned build as signed.

After SignPath approval, configure the repository secret `SIGNPATH_API_TOKEN` and variables `SIGNPATH_ORGANIZATION_ID`, `SIGNPATH_PROJECT_SLUG`, `SIGNPATH_SIGNING_POLICY_SLUG`, `SIGNPATH_APP_ARTIFACT_CONFIGURATION`, and `SIGNPATH_INSTALLER_ARTIFACT_CONFIGURATION`. The workflow fails clearly for a partial SignPath configuration and does not send unsigned files until all values are present. The alternative PFX path uses the `WINDOWS_SIGNING_CERT_BASE64` and `WINDOWS_SIGNING_CERT_PASSWORD` repository secrets.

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

## Ekran görüntüleri

Lumenox çalıştığı bilgisayardaki canlı değerleri gösterir. Depoda yapay donanım değerleriyle hazırlanmış ekran görüntüleri kullanılmaz; temsilî görüntüler desteklenen donanımda çekilip kontrol edildikten sonra eklenecektir. Temel görüntüler Genel Bakış, Ekranlar, Donanım ve Windows Özelleştirme sayfaları içindir.

## İndir ve derle

Yayınlanmış bir sürüm olduğunda [Lumenox Releases](https://github.com/Mustafa852/Lumenox/releases/latest) sayfasından **`Lumenox-Setup-win-x64.exe`** kurulum dosyasını veya **`Lumenox-Portable-win-x64.zip`** taşınabilir paketini indir. Taşınabilir pakette `Lumenox.exe` ile gerekli çalışma zamanı dosyaları birlikte bulunur; ayrıca .NET kurman gerekmez.

Kaynak koddan derlemek için Windows x64 ve .NET 8 SDK gerekir. Üstteki PowerShell komutları Release derlemesi ve self-contained yayın üretir. Kurulum paketini yerelde derlemek için Inno Setup 6 gerekir.

SignPath Foundation projeyi onaylayıp gerekli depo değerleri eklendiğinde GitHub Actions hem `Lumenox.exe` hem kurulum dosyasını imza isteğine gönderir. Bunun için `SIGNPATH_API_TOKEN` secret'ı ile `SIGNPATH_ORGANIZATION_ID`, `SIGNPATH_PROJECT_SLUG`, `SIGNPATH_SIGNING_POLICY_SLUG`, `SIGNPATH_APP_ARTIFACT_CONFIGURATION` ve `SIGNPATH_INSTALLER_ARTIFACT_CONFIGURATION` variable'larını ayarlayın. Ayarların bir kısmı girilmişse iş akışı anlaşılır bir hatayla durur. Bu ayarlar yoksa yapılandırılmış Authenticode PFX kullanılır; hiçbiri yoksa sürüm açıkça imzasız olarak yayımlanır ve SmartScreen uyarısı gösterebilir. İmza varmış gibi gösterilmez. Kod imzası SmartScreen veya antivirüs uyarısı olmayacağını garanti etmez.
