# Schedule I Türkçe Yerelleştirme (v0.4.8 beta)

Schedule I (Steam v0.4.8 beta) için istemci taraflı Türkçe yerelleştirme modu. Oyun dosyalarını değiştirmeden MelonLoader ve `ScheduleITR.dll` ile çalışır; oyun içi metinleri `tr_strings.json` üzerinden Türkçeleştirir. Yalnızca sizin istemcinizdeki metinleri değiştirdiği için multiplayer oyunlarda güvenle kullanılabilir.

## Depo Yapısı

- `mod/`: MelonLoader modunun C# kaynakları (`Core.cs`, `ScheduleITR.csproj`).
- `tables/`: Koleksiyon bazlı Türkçe çeviri tabloları (`id`, `key`, `en`, `tr`).
- `pack.js`: `tables/*.json` dosyalarını doğrular; `dist/tr_strings.json`, ham metinler için `dist/tr_fallback.json` ve çalışma zamanı değişkeni içeren mesaj şablonları için `dist/tr_fallback_patterns.json` dosyalarını üretir.
- `extract.js`, `en_master.json`, `hooks.txt`: Metin çıkarma/inceleme araçları ve teknik notlar.
- `installer/`: Windows kurulum uygulamasının kaynakları (`MainForm.cs`, `Program.cs`, `.csproj`).
- `dist/tr_strings.json`: Modun oyunda kullandığı paketlenmiş çeviri dosyası.
- `dist/tr_fallback.json`: Yerelleştirme sistemini atlayan ham metinler için birebir İngilizce → Türkçe yedek sözlük.
- `dist/tr_fallback_patterns.json`: `{Time}`, `{LocationDescription}` gibi çalışma zamanı değişkenleri içeren dinamik mesaj şablonları için yakalanan değerleri Türkçe şablona taşıyan çapalı regex yedekleri.

Kaynak kodlar, çeviri tabloları ve hafif çeviri dosyası Git deposunda tutulur. MelonLoader arşivi, .NET runtime kurucusu, derlenmiş `ScheduleITR.dll` ve kurulum `.exe` dosyası gibi ağır/binary dosyalar depoya eklenmez; bunlar GitHub Releases üzerinden dağıtılır.

## Kurulum

1. Steam'de Schedule I'e sağ tıklayıp **Özellikler > Betalar** bölümünden `v0.4.8` beta dalını seçin.
2. `ScheduleI_TR_Kurulum.exe` dosyasını çalıştırmadan önce oyunu bir kez başlatıp tamamen kapatın.
3. Releases sayfasından `ScheduleI_TR_Kurulum.exe` dosyasını indirip çalıştırın; oyun klasörünü seçin ve **Kur**'a basın.
4. Oyunu başlatın. İlk açılışta siyah MelonLoader konsolu 1-2 dakika sürebilir; kapatmayın. Gerekirse **Settings > Language > Türkçe** seçin.

### Smart App Control / Defender Uyarısı

Kurucu imzasız olduğu için Windows Smart App Control veya Defender `ScheduleI_TR_Kurulum.exe` dosyasını engelleyebilir ya da uyarı gösterebilir. Kurucuya izin vermek istemiyorsanız manuel kurulumu kullanabilirsiniz:

- [MelonLoader](https://github.com/LavaGang/MelonLoader/releases)'ı resmi GitHub sayfasından indirip kurun (kurucu ile `Schedule I.exe` seçerek veya `MelonLoader.x64.zip` dosyasını oyun klasörüne çıkararak).
- `ScheduleITR.dll` dosyasını oyun klasöründeki `Mods\` altına kopyalayın.
- `tr_strings.json`, `tr_fallback.json` ve `tr_fallback_patterns.json` dosyalarını `UserData\ScheduleITR\` altına kopyalayın.
- `.NET 6.0 Desktop Runtime (x64)` kurulu değilse kurun, oyunu başlatın ve gerekirse **Settings > Language > Türkçe** seçin.

## Bilinen Sorunlar

- Mevcut kayıtlarda sohbet balonları İngilizce kalabilir.
- Yeni oyunda Uncle Nelson'ın giriş mesajı bazen çevrilmemiş görünebilir.
- `F9` tuşu oyun açıkken `UserData\ScheduleITR\tr_strings.json`, `tr_fallback.json` ve `tr_fallback_patterns.json` dosyalarını yeniden yükler (hot-reload); böylece oyunu yeniden başlatmadan çeviri güncellemelerini uygulayabilirsiniz.

## Geliştirme

- Çeviri paketini doğrulayıp üretmek için: `node pack.js`
- Modu kaynaktan derlemek için: `dotnet build mod\ScheduleITR.csproj -c Release` (gerekirse `-p:GameRoot="...\Schedule I"` ve `-p:Net6Shared="...\Microsoft.NETCore.App\6.0.11"` ile yolları geçersiz kılabilirsiniz).
