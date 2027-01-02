# Lumenox

Lumenox is a free, open-source Windows control center: live hardware monitoring, monitor controls, a cleaner, a startup manager and reversible Windows tweaks in one window. Turkish and English, dark and light.

[Türkçe açıklama aşağıda](#türkçe)

<picture>
  <source media="(prefers-color-scheme: light)" srcset="docs/images/dashboard-light-en.webp">
  <img src="docs/images/dashboard-dark-en.webp" alt="The overview: a drawing of the computer with the load of each part" width="100%">
</picture>

| | |
| --- | --- |
| <img src="docs/images/cleaner-dark-en.webp" alt="The cleaner with a size and a file count for every line"><br>**Cleaner:** see what would be deleted first | <img src="docs/images/network-dark-en.webp" alt="The network check with modem, provider and internet"><br>**Network:** find out where the trouble is |
| <img src="docs/images/repair-dark-en.webp" alt="The repair tools, each with the trouble it helps with"><br>**Repair:** pick what is not working | <img src="docs/images/tweaks-dark-en.webp" alt="Windows settings with a switch each"><br>**Tweaks:** change Windows, undo any line |

The part names and loads on the first picture are examples.

## What it does

| Page | What you get |
| --- | --- |
| **Overview** | A drawing of the computer with live processor, memory, graphics and disk figures on the parts they belong to, and one sentence on how it is doing. |
| **My PC** | One card per part: graphics card, chipset, BIOS, processor, memory, drives, network and sound drivers, security, devices with problems, and programs. Looks up newer versions once you allow it, and says so when something could not be checked. |
| **Updates** | Installs newer versions of the programs and drivers you tick, through winget and Windows Update, with one permission prompt and a restore point first. Several download at once, and they are installed one by one. Big version jumps, open programs and drivers start unticked. Firmware is never installed. |
| **Gaming** | Finds what really holds games back (memory profile, single memory module, refresh rate, Windows on a hard disk, core limit, full disk). Three packages of settings that list every change first. Closes the programs you pick before a game and opens them again. Measures ping, packet loss, mouse rate and start-up time before and after. |
| **Crashes** | On the Gaming page. Reads the crash records of Windows and of Unreal Engine games, names the likely reason and what it is based on, and offers fixes: let Steam check the files, clear prepared graphics data, update the Visual C++ runtime, or put the game's settings aside (they can come back). Nothing is fixed before you agree, and the records never leave your PC. |
| **Alt+Tab** | On the Gaming page. For a game that closes when you go to another window: pick it, and Lumenox looks at how it uses the screen, at programs that draw over games and at the crash records. It can switch an Unreal game to a borderless window or give a game back the full screen optimizations of Windows, and both can be undone. |
| **Graphics card** | On the Gaming page. For a graphics card that keeps crashing: looks at the errors of the last 90 days, when the driver was installed, in which games it happens, hardware errors and how hot the card was. Then it takes you through what to try one step at a time and says whether it happened again after each step. Everything found can be saved as a text file for somebody who helps you; the user name is taken out and nothing is sent by itself. |
| **Displays** | Brightness, contrast, sharpness, volume, colour preset, input source, refresh rate and HDR. Game, Night, Standard and your own profile, and brightness matching across screens. |
| **Hardware** | Temperatures, loads, clocks, power and fan speeds, drive usage and a saveable text report. Optional manual fan control that returns to automatic when the PC gets hot. |
| **Processes** | The apps using the most memory or CPU, with a way to end them. System processes are protected. |
| **Startup** | Switch start-up programs off and on using the same flags as Task Manager. Nothing is deleted. |
| **Cleaner** | Temporary files, browser and shader caches, thumbnails, crash dumps and the Recycle Bin. Every line opens to show which program left the files, how many and where, and each can be left out. Afterwards it says what was deleted and what stayed because it was in use. Memory relief. |
| **Network** | A connection check that says where a problem sits: at the modem, at the provider or further out. Speed test with the delay under load, a comparison of DNS servers that can be changed and undone, and the programs that use the connection. |
| **Repair** | A read-only check of twelve things, and sixteen repairs for Windows, devices, drives and games: system files, Windows Update, search, sound, printing, icons, the clock and more. Each one says when it helps, what it does and how long it takes. |
| **Tweaks** | More than 30 Windows settings (appearance, taskbar, Explorer, privacy, gaming, input, system) and power plans. |
| **History** | Every tweak and power plan change with its date, old and new value, and an undo button for each. |
| **Settings** | Theme, accent colour, motion, language, start with Windows, tray behaviour and update mode. |
| **Search** | Ctrl+K finds every page, setting and repair. |
| **Tell us what you think** | Report a bug, wish for a feature or say what you like. Goes straight to the developer, without any account and not in public. You see exactly what will be sent. |
| **Simple or expert** | The simple view shows what helps most people, names what it leaves out and opens it there. Search finds everything in both. |
| **For everyone** | Works with the keyboard alone, names everything for a screen reader and follows the high contrast colours of Windows. |

The first start takes three steps: pick language and look, let Lumenox scan the PC (read-only and offline), and see the three most important things it found. It can be skipped, and opened again from Settings.

## Automatic updates

Lumenox asks GitHub for the newest release when it starts and every four hours.

- **Install automatically** (default): the new version is downloaded, checked against its SHA-256 and installed. At start-up you get a short countdown you can postpone; if Lumenox is in the tray it updates quietly and returns there.
- **Tell me**: a banner appears and nothing is downloaded until you press the button.
- **Don't check**: no update requests at all.

Both the installed and the portable version update themselves. Pre-releases are never installed. Upgrading from 1.x shows the setup wizard one last time; updates after 2.0 are silent.

## Download and install

Open [Lumenox Releases](https://github.com/Mustafa852/Lumenox/releases/latest) and download one of these:

- **`Lumenox-Setup-win-x64.exe`** — installs for the current Windows user. Remove it through Windows Settings → Apps.
- **`Lumenox-Portable-win-x64.zip`** — extract the whole folder and run `Lumenox.exe`. No separate .NET installation is needed.

## Safety and limits

- Every tweak and power plan change backs up the previous value under `%AppData%\Lumenox` first. Undo it from the message that appears, from its line on the History page, or all at once with **Undo everything**. If something else changed the setting since, Lumenox asks before overwriting it. Startup switches can be flipped back. A package can be taken back in one step. Actions that cannot be undone (deleting files, ending a process, repairing Windows, resetting the network) always ask first.
- Lumenox never offers to switch off Defender, Windows Update, SmartScreen or core isolation, and it does not promise frame rates. The one setting that makes Windows delete something (Recall snapshots) says so and is never preselected.
- A new refresh rate or HDR setting goes back after 15 seconds unless you confirm that you can see the picture.
- Lumenox runs without administrator rights. A setting that applies to the whole PC asks Windows for permission each time, and can create a restore point first (Settings). Fan control and some sensors need the optional **Open as administrator** button; processor temperature and motherboard sensors may also need the free [PawnIO](https://pawnio.eu) driver.
- Sensors, DDC/CI controls, HDR and refresh rates depend on the computer, monitor, driver and Windows version. Unsupported values are not estimated.
- The acrylic taskbar uses a Windows composition interface that can change between builds.

## Build from source

Requirements: Windows x64, .NET 10 SDK and, for the installer, Inno Setup 6.

```powershell
dotnet run --project .\tests\ControlCenter.Tests
dotnet publish .\src\ControlCenter.App\ControlCenter.App.csproj `
  -c Release -p:PublishProfile=WinX64SelfContained `
  -o .\artifacts\publish\win-x64
```

`Lumenox.exe --smoke-test <folder>` opens every page and saves a picture of each, which CI uses to catch interface mistakes.

## Publishing a new version

1. Merge your changes into `main`.
2. On GitHub open **Actions → Build and publish Windows release → Run workflow**, type the version (for example `2.0.0`) and run it. Pushing a `v2.0.0` tag does the same.
3. The workflow tests, builds, writes `SHA256SUMS.txt` and publishes the release. Installed copies pick it up on their own.

The version must be higher than the previous one. Keep the three asset names unchanged; the updater looks for them.

## winget

`packaging/winget/New-Manifest.ps1` writes the package description of a published version, and **Actions → Check the winget package** installs and removes it on a clean Windows. Lumenox is not in the winget catalogue yet.

## Release and code signing

`CI` builds and checks every branch on Windows. `Build and publish Windows release` runs only for a version tag or when started by hand. SignPath is disabled by default. After SignPath Foundation approves the project, set the repository variable `SIGNPATH_ENABLED` to `true` and configure the SignPath secret/variables below; only then will Actions submit both `Lumenox.exe` and the Inno Setup installer for signing. Until then, any SignPath values that happen to be present are ignored. A configured Authenticode PFX remains an independent alternative. If no signer is configured, the tagged release is still published as unsigned and clearly labeled; Windows SmartScreen may show an unknown-publisher warning. Do not treat an unsigned build as signed.

Releases are currently unsigned. SignPath Foundation did not approve the initial application because the project is new, and no Authenticode PFX is configured. SmartScreen may show an unknown-publisher warning. The project may reapply after its community visibility grows.

After SignPath approval, set repository variable `SIGNPATH_ENABLED` to `true`, configure secret `SIGNPATH_API_TOKEN`, and set variables `SIGNPATH_ORGANIZATION_ID`, `SIGNPATH_PROJECT_SLUG`, `SIGNPATH_SIGNING_POLICY_SLUG`, `SIGNPATH_APP_ARTIFACT_CONFIGURATION`, and `SIGNPATH_INSTALLER_ARTIFACT_CONFIGURATION`. Until approval, leave `SIGNPATH_ENABLED` unset or set to `false`; the workflow will not submit signing requests. When enabled, it fails clearly if required SignPath values are missing. The alternative PFX path uses `WINDOWS_SIGNING_CERT_BASE64` and `WINDOWS_SIGNING_CERT_PASSWORD` repository secrets.

- **Committers and reviewers:** Mustafa852 (repository owner and current maintainer).
- **Privacy policy:** [PRIVACY.md](PRIVACY.md).

Code signing identifies the publisher and can help reputation build over time. It does not guarantee that SmartScreen or antivirus software will never show a warning. Published assets and their checksums are listed on the [Releases page](https://github.com/Mustafa852/Lumenox/releases).

## Privacy

Lumenox has no ads. Anonymous statistics are off until you allow them; the start page asks once. It contacts GitHub to check for and download updates, looks up driver and program versions only after you allow it, and measures the connection only when you ask for it. Details: [privacy policy](PRIVACY.md).

## Project structure

```text
ControlCenter.sln
├── src/
│   ├── ControlCenter.App/            WPF screens, themes, tray and start-up
│   ├── ControlCenter.Presentation/   View models, without WPF
│   ├── ControlCenter.Core/           Updates, backups, tweaks, cleaner, text in two languages
│   └── ControlCenter.Infrastructure/ Windows APIs and hardware monitoring
└── tests/ControlCenter.Tests/        Package-free tests that run on any OS
```

The application is licensed under MIT; third-party packages keep their own licenses.

## Türkçe

Lumenox; canlı donanım takibi, ekran kontrolleri, temizlik, başlangıç yöneticisi ve geri alınabilir Windows ayarlarını tek pencerede toplayan ücretsiz, açık kaynaklı bir Windows kontrol merkezidir. Türkçe ve İngilizce, koyu ve açık tema.

<picture>
  <source media="(prefers-color-scheme: light)" srcset="docs/images/dashboard-light-tr.webp">
  <img src="docs/images/dashboard-dark-tr.webp" alt="Genel bakış: bilgisayarın çizimi ve parçaların yükü" width="100%">
</picture>

| | |
| --- | --- |
| <img src="docs/images/cleaner-dark-tr.webp" alt="Temizlik: her satırın boyutu ve dosya sayısı"><br>**Temizlik:** önce neyin silineceğini gör | <img src="docs/images/network-dark-tr.webp" alt="Ağ kontrolü: modem, sağlayıcı ve internet"><br>**Ağ:** sorunun nerede olduğunu bul |
| <img src="docs/images/repair-dark-tr.webp" alt="Onarım araçları ve hangi dertte işe yaradıkları"><br>**Onarım:** çalışmayanı seç | <img src="docs/images/tweaks-dark-tr.webp" alt="Windows ayarları ve anahtarları"><br>**Özelleştirme:** Windows’u değiştir, istediğini geri al |

İlk resimdeki parça adları ve değerler örnektir.

- **Karşılama:** ilk açılışta dil ve görünümü seçersin, Lumenox bilgisayarı tarar (yalnızca okur, internete çıkmaz) ve en önemli üç şeyi gösterir. Geçilebilir, Ayarlar'dan yeniden açılır.
- **Genel bakış:** bilgisayarın çizimi üzerinde canlı işlemci, bellek, ekran kartı ve disk değerleri; durumu tek cümleyle söyler.
- **Bilgisayarım:** her parça için bir kart; ekran kartı ve yonga seti sürücüsü, BIOS, bellek hızı, disk sağlığı, sorunlu aygıtlar ve güncellenecek programlar. İnternetten bakmak için önce izin ister.
- **Güncellemeler:** seçtiğin programları ve sürücüleri tek izinle günceller; birkaçı aynı anda iner, kurulum tek tek yapılır. Önce geri yükleme noktası oluşturur. Büyük sürüm değişiklikleri, açık programlar ve sürücüler işaretsiz gelir. BIOS'a dokunmaz, bilgisayarı kendiliğinden yeniden başlatmaz.
- **Oyun:** oyunları gerçekten yavaşlatan şeyleri bulur, değişecek her satırı önceden gösteren üç ayar paketi sunar, oyundan önce seçtiğin programları kapatıp sonra yeniden açar, ping, paket kaybı, fare hızı ve açılış süresini önce/sonra karşılaştırır.
- **Alt+Tab:** başka pencereye geçince kapanan oyunu seçersin; oyunun ekranı nasıl kullandığına, üstüne çizim yapan programlara ve kayıtlara bakar. Unreal oyunlarını kenarlıksız pencereye geçirebilir, geri alınabilir.
- **Ekran kartı:** sürekli çöküyorsa son 90 günün hatalarına, sürücünün ne zaman kurulduğuna, hangi oyunlarda olduğuna ve kartın sıcaklığına bakar. Sonra denenecekleri tek tek yaptırır ve her adımdan sonra yine olup olmadığını söyler. Bulunanlar, yardım eden birine göndermek için metin dosyası olarak kaydedilebilir; kullanıcı adı çıkarılır, kendiliğinden hiçbir şey gönderilmez.
- **Ekranlar:** parlaklık, kontrast, keskinlik, ses, renk ön ayarı, giriş kaynağı, yenileme hızı ve HDR; Oyun, Gece, Standart ve Özel profiller.
- **Donanım:** sıcaklık, yük, saat hızı, güç ve fan değerleri, rapor kaydetme ve sıcaklık yükselince otomatiğe dönen elle fan kontrolü.
- **Süreçler ve başlangıç:** bilgisayarı hangi programın yorduğunu, ne işe yaradığını ve kapatılıp kapatılamayacağını gör; açılış programlarını Görev Yöneticisi'ndeki gibi kapatıp aç.
- **Temizlik:** her satır açılır; hangi programın dosyaları, kaç tane ve nerede olduğunu gösterir, istemediğini çıkarırsın. Sonunda neyin silindiğini ve neyin kullanımda olduğu için kaldığını söyler.
- **Ağ:** sorunun modemde mi, sağlayıcıda mı, daha ötede mi olduğunu söyleyen kontrol, hız testi, geri alınabilen DNS değişikliği ve interneti kullanan programlar.
- **Onarım:** hiçbir şeyi değiştirmeyen genel kontrol ve on altı onarım aracı. Her biri ne zaman işe yaradığını, ne yaptığını ve ne kadar sürdüğünü yazar. Geri alınamayanlar her seferinde sorulur.
- **Arama:** Ctrl+K her sayfayı, ayarı ve aracı bulur.
- **Fikrini söyle:** hata bildir, özellik iste ya da görüşünü yaz. Hesap gerekmez, doğrudan geliştiriciye gider ve herkese açık olmaz. Ne gideceğini harfi harfine görürsün.
- **Basit ya da Uzman:** Basit görünüm en çok işe yarayanları gösterir, dışarıda kalanı yerinde söyler ve oradan açar. Arama ikisinde de her şeyi bulur.
- **Herkes için:** Yalnız klavyeyle kullanılır, her şeyin ekran okuyucu için bir adı vardır ve Windows’un yüksek kontrast renklerine uyar.
- **Özelleştirme:** 30’dan fazla Windows ayarı ve güç planları. Her değişiklikten önce eski değer yedeklenir.
- **Geçmiş:** yapılan her ayar ve güç planı değişikliği tarihi, eski ve yeni değeriyle listelenir; satır satır ya da topluca geri alınır.
- **Otomatik güncelleme:** yeni sürüm yayınlanınca uygulama indirir, SHA-256 ile doğrular ve kendini günceller. Ayarlardan "Haber ver" veya "Denetleme" seçilebilir.

### Yeni sürüm nasıl yayınlanır?

1. Değişiklikleri `main` dalına al.
2. GitHub'da **Actions → Build and publish Windows release → Run workflow** de, sürüm numarasını yaz (ör. `2.0.0`). `v2.0.0` etiketi göndermek de aynı işi yapar.
3. İş akışı test eder, derler ve sürümü yayınlar. Kurulu uygulamalar kendiliğinden güncellenir.

### Kod imzalama

SignPath Foundation projeyi onaylayana kadar SignPath devre dışı kalır; `SIGNPATH_ENABLED` variable'ını eklemeyin veya `false` bırakın. Onaydan sonra bunu `true` yapın ve `SIGNPATH_API_TOKEN` secret'ı ile `SIGNPATH_ORGANIZATION_ID`, `SIGNPATH_PROJECT_SLUG`, `SIGNPATH_SIGNING_POLICY_SLUG`, `SIGNPATH_APP_ARTIFACT_CONFIGURATION` ve `SIGNPATH_INSTALLER_ARTIFACT_CONFIGURATION` variable'larını ekleyin. SignPath açıkken gerekli değerlerden biri eksikse iş akışı anlaşılır bir hatayla durur. Yapılandırılmış Authenticode PFX bağımsız bir alternatif olarak kullanılabilir; hiçbiri ayarlı değilse sürüm açıkça imzasız yayımlanır ve SmartScreen uyarısı gösterebilir. İmza varmış gibi gösterilmez. Kod imzası SmartScreen veya antivirüs uyarısı olmayacağını garanti etmez.

Yayınlanan sürümler imzasızdır. SignPath Foundation ilk başvuruyu projenin yeni olması nedeniyle onaylamadı ve Authenticode PFX yapılandırılmadı. SmartScreen bilinmeyen yayıncı uyarısı gösterebilir. Topluluk görünürlüğü arttıktan sonra tekrar başvurulabilir.
