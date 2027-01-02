# Lumenox 3.0 planı

Hedef: bilgisayarının durumunu dürüstçe söyleyen, ne yaptığını anlatan ve yaptığı ayarı geri alabilen, göze hoş gözüken bir Windows kontrol merkezi.

## Değişmeyecek kurallar

1. **Önce yedek, sonra değişiklik.** Eski değer diske yazılmadan hiçbir ayara dokunulmaz.
2. **Uydurma yok.** Kontrol edilemeyen şeye "güncel" denmez, "kontrol edilemedi" denir. Ölçülmemiş "+%30 FPS" gibi vaatler yazılmaz.
3. **Her ayarın bir kartı var.** Ne yapar, kime yarar, yan etkisi ne, risk seviyesi ne, yeniden başlatma ister mi.
4. **Güvenlik kapatılmaz.** Defender, Windows Update, SmartScreen ve çekirdek yalıtımına dokunan bir düğme olmaz.
5. **Gizli ayar yok.** Uygulanan her değer uygulamada görünür.

## Bugünkü durum (v2.1.0)

- C# / WPF, dört katmanlı temiz yapı. Derleme hatasız, 52 testin 52'si geçiyor.
- Ayar başına yedek, "Tümünü geri al", sağlık puanı, TR/EN dil, açık/koyu tema ve otomatik güncelleme var.
- Eksikler:
  - 22 ayarın hepsi yalnızca geçerli kullanıcıya ait. Yönetici isteyen ayarlar için altyapı yok.
  - BIOS ve anakart sadece yazı olarak görünüyor, güncellik kontrolü yok.
  - Geri alma var ama geçmiş listesi yok: neyi, ne zaman değiştirdiğin görünmüyor.
  - Donanım sayfasında diskler "Sürücüler" diye yazıyor. Gerçek sürücü kontrolü gelince karışır, "Diskler" olmalı.
  - .NET 8'in desteği 10 Kasım 2026'da bitti.

## Faz 0: Temel

- [x] Git deposu ve ayrı çalışma dalı
- [x] .NET 8 → .NET 10 (destek bitişi 14 Kasım 2028), CI dosyaları dahil
- [x] "Sürücüler" → "Diskler"
- [ ] Uygulama ayrı bir depodan yayınlanacaksa `UpdateRepository.json` değişmeli. Şu an `Mustafa852/Lumenox` yazıyor; böyle kalırsa senin sürümünün üstüne oradaki sürüm kurulur.

Bitti sayılması için: bütün testler ve sayfa görüntüsü testi .NET 10'da geçer.

## Faz 1: Geri alma merkezi

Diğer her şey buna yaslandığı için ilk sırada.

- [x] **Geçmiş sayfası:** tarih, ayar adı, eski değer → yeni değer, satır başına "Geri al"
- [x] Ayar değişince altta "Uygulandı · Geri al" bildirimi
- [x] Ekran Hz/çözünürlük gibi görüntüyü bozabilecek ayarlarda 15 saniyelik sayaç; onaylanmazsa kendiliğinden döner
- [x] Ayarı başka bir program değiştirmişse üstüne yazmadan önce sor
- [x] Yönetici isteyen ayarlar için **ayrı, kısa ömürlü yardımcı program**:
  - Ana uygulama yönetici olmadan çalışmaya devam eder.
  - Yardımcı yalnızca bilinen ayar kimliklerini kabul eder, serbest registry yolu kabul etmez.
  - Yönetici ayarlarının yedeği, normal programların değiştiremeyeceği bir klasörde durur.
- [x] Yönetici ayarlarından önce isteğe bağlı Windows geri yükleme noktası

Bitti sayılması için: her ayar için "uygula → geri al → ilk değerle aynı" testi vardır. İşlem yarıda kesilse bile geri alma çalışır.

## Faz 2: "Bilgisayarım" sayfası

Parça başına bir kart. Her kartta tek bir durum:
**Güncel · Güncelleme var · Kontrol edilemedi · Sorun var**

Uygulanırken üç durum daha eklendi: sürümü olmayan parçalar için **Sorun görülmedi**, arıza olmayan ama bakılması iyi olacak şeyler için **Göz at**, internet izni verilmeden önce **Kontrol edilmedi**.

| Parça | Gösterilecek | Güncellik nasıl anlaşılır |
| --- | --- | --- |
| Ekran kartı (NVIDIA) | Model, sürücü sürümü, tarih | NVIDIA'nın sürüm sorgusu. Denendi, çalışıyor; belgelenmemiş olduğu için bozulabilir |
| Ekran kartı (AMD/Intel) | Aynı | Windows Update + üreticinin sayfası. Kesin sürüm kaynağı henüz doğrulanmadı |
| Anakart yonga seti | Yonga seti, kurulu sürücü | AMD'nin sayfasında sürüm okunabiliyor (B550 ile denendi). Intel'de kendi aracına yönlendirme |
| BIOS | Sürüm, tarih, yaş | **Otomatik kesin cevap çoğu kartta yok** (aşağıya bak) |
| İşlemci | Model, çekirdek, yapay çekirdek sınırı | Sürücüsü yonga setiyle gelir |
| Bellek | Hız, modül sayısı, XMP/EXPO açık mı | Modülün hızı ile çalışan hız karşılaştırılır |
| Disk | Tür, sağlık, doluluk | Windows'un disk sağlık bilgisi; ayrıntı yönetici ister |
| Ağ, ses, Bluetooth | Sürücü sürümü ve tarihi | Windows Update'in sürücü listesi. Yönetici gerekmeden çalıştı, yaklaşık 16 sn sürdü |
| Güvenlik | Secure Boot, TPM, çekirdek yalıtımı | Sadece gösterilir, kapatma düğmesi yok |
| Sorunlu aygıtlar | Ad, hata kodunun Türkçe açıklaması | Windows aygıt durumu |
| Programlar | Güncellemesi olanlar | winget |

**BIOS:** MSI, Gigabyte ve ASRock siteleri otomatik sorguyu engelledi; ASUS'ta denenen sorgu sonuç vermedi. Bu engeller aşılmaya çalışılmayacak. Kart sürümü, tarihi ve yaşı gösterir, tek tıkla modelin resmî destek sayfasını açar. Lumenox hiçbir zaman BIOS yazmaz: yarıda kalan bir BIOS güncellemesi anakartı bozabilir.

- [x] Sonuçlar 24 saat saklanır, "Şimdi kontrol et" düğmesi olur
- [x] Sürücü indirme yalnızca üreticinin resmî adresinden ve senin onayınla (Lumenox indirmez, üreticinin sayfasını açar)
- [x] `PRIVACY.md` yeni bağlantılarla güncellenir; ilk kontrolden önce izin istenir

Bitti sayılması için: internet yokken veya bir site bozulduğunda sayfa çökmez, "kontrol edilemedi" der.

## Faz 3: Oyun ve performans

- [x] **Darboğaz taraması:** XMP/EXPO kapalı, tek RAM modülü, ekran düşük Hz'de, Windows HDD'de, çekirdek sınırı açık, disk dolu. Gerçek kazanç çoğunlukla burada.
- [x] **Oyun öncesi hazırlık:** kapatılabilecek programları listele, sadece seçilenleri kapat
- [x] **Üç paket:** Dengeli, Oyun, Gizlilik. Uygulamadan önce değişecek her şey listelenir, tek tek çıkarılabilir.
- [x] **Yeni ayarlar:** donanım hızlandırmalı GPU zamanlaması, arka plan uygulamaları, güç kısıtlama, hızlı başlatma, Copilot, Recall, telemetri, etkinlik geçmişi, Widgets
- [x] **Önce/sonra ölçümü:** ping, paket kaybı, fare Hz'i, açılış süresi
- [x] **Onarım:** DISM + SFC, ağ sıfırlama (geri alınamadığı için onaylı)

Yaparken alınan kararlar:

- **Copilot:** Microsoft eski kapatma ilkesini kaldırmaya ayırdı ve yeni Copilot uygulamasında çalışmıyor. Bu yüzden ayar yalnızca görev çubuğu düğmesini, yalnızca o düğmenin olduğu sürümlerde (22H2, 23H2) gizler. Daha yenilerde “Yüklü uygulamalar”a yönlendirilir.
- **Recall:** kapatılınca Windows kayıtlı görüntüleri siler ve bu geri gelmez. Hiçbir pakette hazır işaretli değildir, seçilirse ayrıca uyarılır.
- **Telemetri:** Home ve Pro'da en az düzey “zorunlu” veridir; “kapalı” denmez.
- **GPU zamanlaması:** sürücü kendiliğinden açtıysa ayar gösterilmez, tarama “açık” der.
- **Onarım ve ağ sıfırlama** geçmişe yazılmaz çünkü geri alınamaz. Ağ sıfırlamadan önce eski adresler bir metin dosyasına kaydedilir.

## Faz 4: Görünüm ve kullanım

- [x] İlk açılışta 3 adımlık karşılama: dil/tema → tarama → bulunan en önemli 3 şey. Yalnızca yeni kullanıcıya çıkar, geçilebilir, Ayarlar'dan yeniden açılır.
- [x] Menü gruplandı: Durum · Performans · Bakım · Kişiselleştirme. Küçük pencerede açık sayfa kendiliğinden görünür yere kayar.
- [x] Bilgisayarım sayfasından güncelleme (kullanıcı istedi): program ve sürücüler seçmeli listeden, tek izinle ve geri yükleme noktasıyla kurulur. Riskli olanlar işaretsiz gelir, BIOS'a dokunulmaz.
- [x] Yan etkiler ayrı satırda ve açık yazılır. Ayarlar ve paketler bu bilgisayarın parçalarına göre "öneriliyor / şart değil / önerilmiyor" der; okunamayan parça için bir şey söylemez.
- [x] Oyun çökmeleri (kullanıcı istedi): Windows'un ve Unreal oyunların kayıtlarından olası neden bulunur, dayanağı yazılır, düzeltme yalnızca onayla yapılır. Lumenox tepsideyken çökme olursa haber verir. Kayıt hizmeti kapalıysa "çökme yok" demez.
- [x] Tepside hafif çalışma: pencere gizlenince ölçüm durur, bellek geri verilir, işlemci ve bellek önceliği oyuna bırakılır. Bedeli her CI çalışmasında ölçülür.
- [x] Ctrl+K ile her ayarı, sayfayı ve onarım aracını arama
- [x] Göstergelerde anlamlı renk: normal, dikkat, kritik
- [x] 2.8.0 (kullanıcı istedi): arayüz ve ikon baştan, hareketli bilgisayar çizimi. Hareketler gerçek işe bağlıdır; Windows'ta animasyon kapalıysa sorulmadan oynamaz, pencere öndeyken dışında durur.
- [x] Temizlik ne sildiğini satır satır gösterir. Süreçler programların ne işe yaradığını söyler. Ağ sorunun yerini bulur, DNS değişikliği geri alınır. Onarımda 16 araç ve salt okuyan genel kontrol var.
- [x] Güncellemeler birkaçı aynı anda iner, tek tek kurulur. Hız farkı CI'da ölçülür.
- [x] Basit / Uzman görünümü (2.9.0): dışarıda kalan yerinde yazar ve oradan açılır, arama her şeyi bulur, eski kullanıcılar Uzman görünümde kalır
- [x] Klavye, ekran okuyucu ve yüksek kontrast kontrolü (2.9.0): her derlemede otomatik denetlenir
- [x] Alt+Tab yapınca kapanan oyunlar (2.10.0, kullanıcı istedi): oyun seçilir, ekran kipine, üstüne çizim yapan programlara ve kayıtlara bakılır. Unreal oyunları kenarlıksız pencereye geçirilir, geri alınır. MPO kapatma eklenmedi: yeni Windows sürümlerinde işe yaradığı doğrulanamadı.
- [x] Sürekli çöken ekran kartı (2.11.0, kullanıcı istedi): 90 günlük hatalara, sürücünün kurulduğu güne, oyunlara, donanım hatalarına ve sıcaklığa bakar; ilk şüpheliyi söyler, adımları tek tek denetir ve sonucunu sayar. TdrDelay ayarı eklenmedi: Microsoft bunun kullanıcılar için olmadığını söylüyor, hatayı çözmez, gizler.
- [x] Çökme raporu (2.12.0): bulunanlar metin dosyası olarak kaydedilir, yardım eden birine gönderilebilir. Kullanıcı adı çıkarılır, kendiliğinden bir şey gönderilmez.
- [x] Donanımı doğru tanıma (2.13.0, kullanıcı bildirdi: RTX 5060 yerine işlemcideki Radeon 780M yazıyordu): oyun kartı işlemcideki karttan ayrılır, dizüstü kasa türünden de anlaşılır, doldurulmamış model adları atlanır, Lenovo'da gerçek ad yazılır, NVMe disk türü bilinir. Radeon sürümleri AMD'nin sayfasından okunur, Windows'un önerdiği sürücü doğru karta yazılır, eskisi önerilmez.
- [x] "Fikrini söyle" (2.14.0, kullanıcı istedi): menüde, Ayarlar'da ve aramada. Hata, istek ya da görüş yazılır; gidecek metin harfi harfine gösterilir, kullanıcı adı çıkarılır. Lumenox göndermez, dolu GitHub sayfasını açar ya da metni kopyalar.
- [x] İzinli anonim istatistik (2.15.0, kullanıcı istedi): kapalı gelir, açılmadan önce gidecek metin gösterilir, haftada bir gönderir. Sunucu yalnızca sayaç artırır (`server/statistics`, Cloudflare, veritabanı AB'de), kişi başına satır ve adres tutmaz, beşten az kişide olan değeri göstermez.
- [x] "Gönder" düğmesi (2.16.0, kullanıcı istedi): GitHub hesabı gerekmez, mesaj sunucu üzerinden geliştiricinin Discord kanalına düşer. Discord adresi yalnızca sunucunun gizli değeridir; bağlantı başına günde 5, toplam 100 mesaj sınırı var, IP yerine her gün değişen parmak izi tutulur, mesajlar 90 gün sonra silinir.
- [x] İstatistik izni açıkça soruluyor (2.17.0, kullanıcı istedi): ana sayfada bir kez, "İzin ver" ve "Hayır" eşit görünür, cevapsız soru hayır sayılır, hayır diyene bir daha sorulmaz.
- [x] Sol menüde kategori isimleri geri geldi (2.17.1, kullanıcı istedi): Durum, Performans, Bakım, Kişiselleştirme.

## Faz 5: Yayın

- [ ] Kod imzası. İmzasız sürüm SmartScreen uyarısı gösterebilir.
- [x] Ekran görüntülü README (örnek değerlerle, kişisel bilgi yok), sürüm notları
- [ ] winget paketi: tanım dosyaları hazır ve GitHub’da kurup kaldırarak deneniyor. 2.9.0 başvurusu gönderildi (microsoft/winget-pkgs 525109); kullanıcının sözleşmeyi (CLA) kabulünü ve Microsoft’un incelemesini bekliyor.
- [ ] Windows 10 ve 11'de; AMD, Intel, NVIDIA ve dizüstünde deneme

## licanyfps-optimizer'dan ne alınır

Depoda **lisans dosyası yok**, bu yüzden kodu, metinleri ve görselleri kopyalanmaz. Aşağıdaki fikirler Lumenox için sıfırdan yazılır.

**Alınacak fikirler:** darboğaz taraması, AMD yonga setini anakart adından bulma, sorunlu aygıt listesi, oyun öncesi hazırlık, ping grafiği, fare Hz testi, oyun ve gizlilik ayarları.

**Alınmayacaklar:**

| Özellik | Neden |
| --- | --- |
| Şifreli ayar paketi | İçeriği görünmüyor, 5. kurala aykırı |
| `irm ... \| iex` ile çalıştırma | Her açılışta internetten gelen kod yönetici yetkisiyle çalışır |
| Windows Update'i kapatma | Güvenlik yamaları gelmez |
| Toplu servis kapatma | Yazıcı, arama, akıllı kart ve sorun giderme gibi şeyler bozulabilir |
| Açılış (BCD) ayarları | Kazancı belirsiz, sisteme göre ters etki yapabilir |
| Zorla MSI modu | Yanlış aygıtta açılış sorunu çıkarabilir |
| OneDrive'ı kaldırma | Tam geri alınamaz |
