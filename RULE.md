# RULE.md — nexVM değişmez kuralı

## Kural
Guest'in içinde çalışan her yazılım — BIOS, işletim sistemi, kurulum medyası,
sürücüler, araçlar ve guest içinde koşan diğer her şey — **ne olursa olsun
guest'in kendi diliyle, asmbelly ile yazılır.**

## Sınır
- Guest tarafı (X_BIOS/, NexOS/ ve guestte koşacak her yeni yazılım): SADECE asmbelly.
  C# ile guest kodu yazılmaz, C# derleyip guest'e gömülmez, istisnası yoktur.
- Host tarafı (C#): SADECE sanal donanım ve araçlar — CPU/GPU/IO/RAM/Monitor
  benzetimi ile derleyici/kurulumcu (ISA/Asmbelly/SetupMedia) burada yaşar.
  Host, guest'in yerine iş yapmaz; sadece donanım gibi davranır
  (port, kesme, imaj takma/yazma).

## Klasör ayrımı (karıştırma yok)
- Asmbelly ile makine/host kodları asla aynı klasöre karışmaz.
- `nexVM/` — SADECE sanal makine çekirdeği (motor): floppy diske kodlanan
  şeyleri çalıştıran motor budur. İçinde guest dili (.asmb/.asm) bulunmaz.
- `X_BIOS/`, `NexOS/` (ve gelecekteki her OS) — motora yazılan işletim
  sistemleri gibi guest yazılımları, her biri kendi klasöründe.
  İçlerinde host dili (.cs) bulunmaz.
- `Slots/` — disket/HDD imajları: motor ile OS'ler SADECE buradan
  buluşur (imaj takma + port G/Ç). Başka köprü yoktur.
- `SetupMedia/` — host tarafı araçtır (asmbelly -> makine kodu -> floppy);
  ürettiği imajı `Slots/`'a bırakır, koşan sisteme dokunmaz.

## Neden
Gerçek makine kuralı: BIOS ve OS, makinenin kendi dilinde yazılır.
Bu sınır delinirse emülatör kendini kandırır; o yüzden pazarlık yok.
