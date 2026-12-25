# LoadBar

Windows 11 görev çubuğunda CPU, RAM ve GPU yükünü gösterir.

## Kurulum

1. Zip'i kalıcı bir klasöre çıkarın (ör. `C:\Tools\LoadBar`).
2. `build.bat` dosyasına çift tıklayın. Windows'la gelen .NET Framework derleyicisi `LoadBar.exe` dosyasını üretir ve program açılır.
3. Şeride sağ tıklayıp **Start with Windows** seçin.

Yönetici yetkisi gerekmez. Kaldırmak için önce **Start with Windows** seçeneğini kapatın, **Exit LoadBar** deyin, sonra klasörü ve `%AppData%\LoadBar` klasörünü silin.

**Güncelleme:** Yeni dosyaları eskilerinin üzerine çıkarın ve `build.bat` dosyasını yeniden çalıştırın. Açık olan kopyayı kendisi kapatır; ayarlarınız korunur.

## Kullanım

| İşlem | Sonuç |
|---|---|
| Şeride tıklama | Ayrıntı paneli açılır; liste tıkladığınız değere göre sıralanır |
| Şeridi sürükleme | Yeri değişir ve hatırlanır |
| Listede bir uygulamanın üstünde bekleme | Ne olduğu, yayıncısı, konumu, onu başlatan program |
| Listede bir uygulamaya tıklama | Dosya konumunu açma, web'de arama, ayrıntıları kopyalama |
| Şeride sağ tıklama | Ayarlar |

- %80 ve üzeri: turuncu.
- 30 saniye boyunca %92 ve üzeri: zemin dolar, bir kez bildirim gelir (yalnızca CPU ve RAM).

## İşlem adları

- `svchost.exe`, içinde çalışan Windows servisinin adıyla görünür. Servis adları Windows'un dilindedir.
- Bilinen Windows işlemlerinin altında kısa bir açıklama yazar. Yeni açıklama eklemek için `src\Identify.cs` içindeki `Known` listesine satır ekleyin.
- Uygulamaların içindeki web görünümleri (`msedgewebview2.exe`) o uygulamaya eklenir.
- "No publisher listed" tek başına virüs demek değildir; dosyanın yayıncı bilgisi taşımadığını gösterir. Yayıncı adı dosyanın kendi beyanıdır, imza denetimi yapılmaz.

## Sorun olursa

- **Şerit görünmüyor:** Saatin yanındaki gizli simgelerden LoadBar simgesine sağ tıklayın, **Show as floating strip** seçin.
- **Simgelerin üstüne biniyor:** Şeridi sürükleyin. **Reset position** ilk yerine döndürür.
- **Windows programı engelliyor:** Program imzasızdır. Smart App Control veya şirket politikası imzasız programları durdurabilir.
- **GPU "–" gösteriyor:** Ekran kartı sürücüsü değer vermiyor. **Show GPU** ile gizleyin.

## Bilinen sınırlar

- Yalnızca ana ekranın görev çubuğunda durur.
- Sıcaklık göstermez; bunun için yönetici yetkili bir sürücü gerekir.
- Yüzdeler "meşgul geçen zaman" üzerinden hesaplanır; Task Manager ile birkaç puan fark olabilir.
- Disk ve ağ kullanımı ölçülmez.
