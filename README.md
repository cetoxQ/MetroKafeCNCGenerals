# MetroKafe CNC Generals Launcher

Metro İnternet Kafe için **Command & Conquer Generals: Zero Hour** başlatıcısı.
Eski AutoHotkey menüsü ve üç ayrı `.bat` launcher'ın (LAN / C&C:Online / Generals:Online) yaptığı her şeyi tek bir programda toplar; oyunun ve launcher'ın tüm ayarları program içinden yapılır.

![Ana ekran](screenshots/main.png)

## Özellikler

**Ana ekran**
- Üç oyun modu: **LAN**, **C&C:Online** (Radmin VPN ile), **Generals:Online**
- Hazırlık sırasında adım adım durum, geçen süre ve **İptal** düğmesi
- Oyun zaten açıksa ikinci kopyayı başlatmaz, açık olan pencereyi öne getirir
- Sağ üstte sürüm rozeti; yeni sürüm çıktığında "Güncelleme var" uyarısı
- Klavye: `1` `2` `3` mod başlat, `←` `→` kartlar arasında gez, `Enter` başlat, `F1` ayarlar, `F2` araçlar, `Esc` çıkış

**Her başlatmada (ayarlardan açılıp kapatılabilir)**
- Registry kayıtları (kurulum yolu + CD-Key) bulunduğu klasöre göre yazılır
- CD-Key Fixer çalıştırılır
- `Belgeler` içindeki kayıt/harita klasörleri oyun klasörüne bağlanır (gerçek klasör varsa silinmez, yedeklenir; en fazla 3 yedek tutulur)
- Generals:Online için eksik .NET Desktop Runtime (x86) ve Visual C++ (x86) kurulur
- C&C:Online için Radmin VPN kurulur ve başlatılır

**Ayarlar**

| Sekme | İçerik |
|---|---|
| Görüntü | Çözünürlük, pencere modu, parlaklık, detay seviyesi, doku kalitesi, kenar yumuşatma, parçacık sayısı, 10 grafik efekti, Generals'a da uygula |
| Ses & Oynanış | LAN oyuncu adı, ses seviyeleri, kamera hızı, oynanış seçenekleri, LAN / Online IP seçimi (Radmin 26.x adresi) |
| Başlatma | `-quickstart`, `-noshellmap`, ek parametreler, her başlatmada yapılacak adımlar |
| Sistem | Klasörler ve durum listesi (yönetici yetkisi, registry, bağlantılar, .NET, VC++, Radmin) |
| Araçlar | Kurulumu uygula, MD5 dosya kontrolü, GenPatcher, World Builder, masaüstü kısayolu, Defender istisnası, günlük |
| Güncelleme | Sürüm kontrolü, yenilikler, tek tıkla güncelleme, otomatik kontrol |

| | |
|---|---|
| ![Görüntü](screenshots/settings_Display.png) | ![Başlatma](screenshots/settings_Launch.png) |
| ![Araçlar](screenshots/settings_Tools.png) | ![Güncelleme](screenshots/settings_Update.png) |

## Kurulum

1. [Releases](../../releases/latest) sayfasından `MetroKafeGenerals.exe` dosyasını indirin.
2. Oyun klasörüne (içinde `Command and Conquer Generals Zero Hour` klasörü olan klasör) kopyalayın.
3. Çalıştırın. Program yönetici yetkisi ister (registry ve kurulumlar için).

Gereksinim: Windows 10/11 — .NET Framework 4.8 Windows ile birlikte gelir, ek kurulum gerekmez.

### Beklenen klasör yapısı

```
Command and Conquer - Generals\
├─ MetroKafeGenerals.exe          ← bu program
├─ MetroKafeReg.reg               ← registry şablonu (CD-Key'ler; repoda yok)
├─ MetroKafeHash.md5              ← MD5 kontrol listesi (isteğe bağlı)
├─ background.png                 ← varsa ana ekran olarak bu kullanılır
├─ Command and Conquer Generals\
├─ Command and Conquer Generals Zero Hour\generals.exe
├─ gamepath\Command and Conquer Generals Data\
├─ gamepath\Command and Conquer Generals Zero Hour Data\
├─ genonline\genonline_launcher.exe
├─ fix\CDKeyFixer.exe
├─ windowsdesktop-runtime-*-win-x86.exe, VC_redist.x86.exe, Radmin_VPN_*.exe
```

## Dosyalar

| Dosya | Açıklama |
|---|---|
| `MetroKafeLauncher.ini` | Launcher ayarları (otomatik oluşur) |
| `MetroKafeLauncher.log` | Yapılan işlemlerin günlüğü |
| `gamepath\...Zero Hour Data\Options.ini` | Oyunun grafik/ses ayarları |
| `gamepath\...Zero Hour Data\Network.ini` | LAN oyuncu adı |

## Güncelleme

Launcher açılışta bu deponun **Releases** bölümünü kontrol eder. Yeni sürüm varsa *Ayarlar → Güncelleme* sayfasından tek tıkla kurulur: yeni exe indirilir, SHA-256 özeti doğrulanır, eski exe `.old` olarak saklanır ve launcher yeniden başlar.

Kafedeki bilgisayarları arayüz açmadan güncellemek için:

```bat
MetroKafeGenerals.exe --update-now
```

## Derleme

```bat
dotnet build -c Release
```

Çıktı: `bin\Release\net48\MetroKafeGenerals.exe`

Arayüzü sistemi değiştirmeden görmek için pencereleri PNG olarak çizdirebilirsiniz:

```bat
MetroKafeGenerals.exe --root "D:\Oyunlar\Command and Conquer - Generals" --screenshot ekran
```

### Yeni sürüm yayınlama

1. `GeneralsLauncher.csproj` içindeki `<Version>` değerini artırın.
2. Derleyin, `MetroKafeGenerals.exe` ve SHA-256 özetini (`MetroKafeGenerals.exe.sha256`) sürüme ekleyin:

```bash
gh release create v1.2.0 bin/Release/net48/MetroKafeGenerals.exe MetroKafeGenerals.exe.sha256 --title "v1.2.0" --notes "Yenilikler..."
```

## Notlar

- Oyun dosyaları, CD-Key içeren `MetroKafeReg.reg` ve kurulum dosyaları bu depoda **yoktur**.
- Kenar yumuşatma ve LAN oyuncu adı biçimi oyunun yayımlanmış kaynak kodundan ([electronicarts/CnC_Generals_Zero_Hour](https://github.com/electronicarts/CnC_Generals_Zero_Hour)) doğrulanmıştır.
