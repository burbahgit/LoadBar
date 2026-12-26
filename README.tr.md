# LoadBar

Windows 11 görev çubuğunda CPU, RAM ve GPU yükünü gösterir.

## Kurulum

64 bit Windows 11 gerekir. Başka bir şey kurmanız ve yönetici yetkisi gerekmez.

1. [Son sürümün](https://github.com/burbahgit/LoadBar/releases/latest) zip dosyasını indirip kalıcı bir klasöre çıkarın (ör. `C:\Tools\LoadBar`).
2. `LoadBar.exe` dosyasına çift tıklayın. Program imzasız olduğu için Windows ilk açılışta uyarabilir: **Ek bilgi > Yine de çalıştır** seçin.
3. Şeride sağ tıklayıp **Start with Windows** seçin.

Kaldırmak için önce **Start with Windows** seçeneğini kapatın, **Exit LoadBar** deyin, sonra klasörü ve `%AppData%\LoadBar` klasörünü silin.

**Güncelleme:** **Exit LoadBar** deyin, yeni dosyaları eskilerinin üzerine çıkarın ve programı yeniden açın. Ayarlarınız korunur.

**Kendiniz derlemek isterseniz:** Kodu indirin (**Code > Download ZIP**), çıkarın ve `build.bat` dosyasına çift tıklayın. Windows'la gelen .NET Framework derleyicisi `LoadBar.exe` dosyasını üretir ve program açılır.

## Kullanım

| İşlem | Sonuç |
|---|---|
| Şeride tıklama | Ayrıntı paneli açılır; liste tıkladığınız değere göre sıralanır |
| Yük uyarısına tıklama | Panel açılır; liste CPU veya RAM değerine göre sıralanır |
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
- Yardımcı programların başında ait oldukları yüklü uygulama yazar: `Adobe Creative Cloud: Helper`. Taşınabilir programlarda ve Windows'un yüklü uygulamalar listesine klasörünü yazmayan kurulumlarda bu bilgi çıkmaz.
- Python, Node.js ve Java'da çalışan dosya veya modül görünür: `Python: backup.py`. Komut satırında şifre bulunabileceği için yalnızca bu ad tutulur. Yönetici yetkisiyle çalışanlarda okunamaz.
- Aynı adlı ama farklı klasörlerdeki programlar ayrı satırlarda durur.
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
