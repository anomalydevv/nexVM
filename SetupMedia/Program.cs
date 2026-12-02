using System;
using System.IO;
using System.Text;
using nexVM.Hardware;

// SetupMedia — HARİCİ kurulumcu. VM çalışmazken bir kez koşar:
//   asmbelly (.asmb) + nshader (.nsh) kaynaklarını floppy imajına gömer.
// Çıktı: Slots/SLOT3.os_setup_media.floppy (1.44MB, büyü NXF1, boot 0x55AA).
// Sistem açılırken bu floppy'nin İLK 512 baytını zorunlu okur (CPU.BootFloppy):
// bozuk büyü/imza = boot reddedilir. Hangi kod nereye: --load/--entry ile
// başlığa yazılır, VM aynen oraya yükler. Host ile iletişim yok —
// kurulumcu sadece dosya yazar, VM koşarken host klavye/mouse okumaz.
int load = 0x0200;
string? asmPath = null, vosPath = null, shaderPath = null, outPath = Path.Combine("Slots", "SLOT3.os_setup_media.floppy");
string? biosIn = null, biosOut = null, hddFormat = null, hddLabel = "NEXHD";
string floppyLabel = "";
string? dumpFont = null;
bool useAsmbelly = true;

for (int i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--asm": asmPath = args[++i]; break;
        case "--vos": vosPath = args[++i]; break; // VortexScript (.vos) -> asmbelly -> makine kodu
            case "--dump-vos": // Vortex -> ISA onizleme (derlemez, include cozumlu)
            {
                string dvp = args[++i];
                Console.WriteLine(Vortex.CompileFile(dvp));
                return 0;
            }
        case "--shader": shaderPath = args[++i]; break;
        case "--out": outPath = args[++i]; break;
        case "--load":
            string s = args[++i];
            load = s.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? Convert.ToInt32(s[2..], 16) : int.Parse(s);
            break;
        case "--raw-isa": useAsmbelly = false; break; // .asmb yerine düz ISA assembly
        case "--bios": biosIn = args[++i]; break;     // X_BIOS/bios_main.asmb
        case "--bios-out": biosOut = args[++i]; break; // X_BIOS/Bios.rom
        case "--hdd-format": hddFormat = args[++i]; break; // 8MB .hdd üret
        case "--hdd-label": hddLabel = args[++i]; break;   // HDD etiketi (11 harf)
        case "--label": floppyLabel = args[++i]; break;   // volume etiketi (11 harf, örn. TESTOS)
        case "--dump-font": dumpFont = args[++i]; break;  // GPU font ROM -> guest DB gömüsü (.inc)
        case "--dump-asm": // asmbelly -> duz asm onizleme (derlemez)
        {
            string dp = args[++i];
            Console.WriteLine(Asmbelly.Compile(System.IO.File.ReadAllText(dp)));
            return 0;
        }
        case "--help":
        case "-h":
            Console.WriteLine("Kullanım: SetupMedia --asm prog.asmb --shader fx.nsh [--out Slots/SLOT3.os_setup_media.floppy] [--load 0x0200] [--raw-isa]");
            return 0;
    }
}
if (biosIn != null)
{
    // BIOS derleme: INCLUDE'lar çözülür, asmbelly şekeri iner, ham .nxb ROM olur.
    // Anakart PowerOn'da bunu RAM'e gölgeler (NXB1+load+entry+len+imaj).
    if (!File.Exists(biosIn)) { Console.Error.WriteLine($"Bulunamadı: {biosIn}"); return 2; }
    AsmProgram bprog = Asmbelly.AssembleFile(biosIn, load);
    Console.WriteLine($"BIOS derlendi: {bprog.Image.Length} byte, load=0x{bprog.LoadAddress:X4}, entry=0x{bprog.EntryPoint:X4}");
    foreach (var kv in bprog.Labels.OrderBy(kv => kv.Value))
        Console.WriteLine($" LBL {kv.Value:X4} {kv.Key}");
    string bout = biosOut ?? Path.Combine("X_BIOS", "Bios.rom");
    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(bout)) ?? ".");
    File.WriteAllBytes(bout, ISA.SaveBinary(bprog));
    Console.WriteLine($"BIOS ROM yazıldı: {bout} ({new FileInfo(bout).Length} byte)");
    return 0;
}
if (dumpFont != null)
{
    // Donanım font ROM'unu (8x8, 64 glif) guest DB dizisi olarak döker:
    // kurulum bunu HDD'ye sistem dosyası olarak yazar, çekirdek diskten okur.
    byte[] f = GPU.GetFontRom();
    var sb = new StringBuilder();
    sb.AppendLine("// otomatik üretildi (--dump-font) — elle değiştirme");
    sb.Append($"byte fontbin[{f.Length}] = ");
    sb.AppendLine(string.Join(", ", f) + ";");
    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(dumpFont)) ?? ".");
    File.WriteAllText(dumpFont, sb.ToString());
    Console.WriteLine($"Font yazıldı: {dumpFont} ({f.Length} bayt)");
    return 0;
}
if (hddFormat != null)
{
    var hdd = HardDisk.Format(hddLabel, hddFormat);
    hdd.Flush();
    Console.WriteLine($"HDD yazıldı: {hddFormat} ({new FileInfo(hddFormat).Length} byte, 8MB, [{hdd.Label}])");
    return 0;
}
if (asmPath == null && vosPath == null) { Console.Error.WriteLine("Eksik: --asm prog.asmb | --vos prog.vos"); return 2; }
if (asmPath != null && !File.Exists(asmPath)) { Console.Error.WriteLine($"Bulunamadı: {asmPath}"); return 2; }
if (vosPath != null && !File.Exists(vosPath)) { Console.Error.WriteLine($"Bulunamadı: {vosPath}"); return 2; }

string asmSrc = asmPath != null ? File.ReadAllText(asmPath, Encoding.UTF8) : "";
string shaderSrc = shaderPath != null && File.Exists(shaderPath) ? File.ReadAllText(shaderPath, Encoding.UTF8) : "";

// Derle (Vortex/asmbelly C-şekerli veya düz ISA) — kurulumcunun işi bitince VM host'a değmez.
// AssembleFile: INCLUDE "uilib.asm" gibi çok dosyalı guest derleme (NexOS klasörü).
// Vortex: .vos -> ham ISA metni -> ISA.Assemble (asmbelly katmanı atlanır).
AsmProgram prog = vosPath != null ? ISA.Assemble(Vortex.CompileFile(vosPath), load)
    : useAsmbelly ? Asmbelly.AssembleFile(asmPath!, load) : ISA.Assemble(asmSrc, load);
Console.WriteLine($"Derlendi: {prog.Image.Length} byte, load=0x{prog.LoadAddress:X4}, entry=0x{prog.EntryPoint:X4}, shader={shaderSrc.Length} chr");

var floppy = FloppyDisk.Format((ushort)prog.LoadAddress, (ushort)prog.EntryPoint, prog.Image, shaderSrc, floppyLabel);
floppy.Name = Path.GetFileName(outPath);
floppy.SaveFile(outPath);
Console.WriteLine($"Yazıldı: {outPath} ({new FileInfo(outPath).Length} byte) load=0x{prog.LoadAddress:X4} entry=0x{prog.EntryPoint:X4}");
Console.WriteLine("Boot zorunlu: NXF1 + 0x55AA, ilk 512B. VM CPU.BootFloppy ile açar.");
return 0;
