using System;

namespace nexVM.Hardware
{
    // MotherBoard — sanal anakart. Host ile iletişim KURMAZ: dosya okumaz,
    // konsola dokunmaz, pencere açmaz. Sadece sanal aygıtları birbirine bağlar:
    // CPU <-> RAM (bus) <-> GPU <-> IO slotları <-> ROM (BIOS).
    //
    // Açılış (gerçek makine gibi): BIOS ROM çipi takılı gelir, PowerOn()
    // ROM içeriğini RAM'e gölgeler (shadow), RESET vektörünü kurar, CPU
    // ilk komutu RAM'den okur. BIOS'un kendisi guest asmbelly'dir (X_BIOS/).
    public sealed class MotherBoard
    {
        public readonly CPU Cpu;
        public readonly GPU Gpu;
        public RAM Ram => Cpu.Ram;
        public IO Slots => Cpu.Io;

        public ROM? Bios { get; private set; }
        public HardDisk? Hdd => Cpu.Io.Hdd;
        public string CpuName = "NEX-1";

        public MotherBoard(int width = 600, int height = 400, int hz = 1000000)
        {
            Gpu = new GPU(width, height);
            Cpu = new CPU(hz, traceR1: false);
            Cpu.Gpu = Gpu;
            Cpu.RebootHandler = PowerOn;
        }

        // BIOS ROM çipini tak (SLOT2'den de okunabilir, gerçek ROM haritası gibi).
        public void InsertBios(ROM bios)
        {
            Bios = bios ?? throw new Exception("BIOS yok");
            Cpu.Io.Attach(2, bios);
        }

        public void AttachDevice(int slot, ROM dev) => Cpu.Io.Attach(slot, dev);
        public void DetachDevice(int slot) => Cpu.Io.Detach(slot);
        public void AttachHdd(HardDisk hdd) => Cpu.Io.AttachHdd(hdd);
        public void DetachHdd() => Cpu.Io.DetachHdd();

        // Güç açma: ROM -> RAM gölgeleme + RESET. Dönünce CPU çalışmaya hazırdır.
        public void PowerOn()
        {
            if (Bios == null) throw new Exception("BIOS takılı değil");
            byte[] img = Bios.Image;
            var (prog, load, entry) = ISA.ParseBinary(img);
            if (load < 0 || load + prog.Length > 0xFE00)
                throw new Exception("BIOS RAM'e sığmıyor (MMIO çakışması)");
            Array.Clear(Cpu.Mem, 0, Cpu.Mem.Length);
            Array.Clear(Cpu.Registers, 0, Cpu.Registers.Length);
            Cpu.Ram.Clear();
            Gpu.TextClear();
            for (int i = 0; i < prog.Length; i++) Cpu.Wb(load + i, prog[i]);
            Cpu.Mem[0xFFFC] = (byte)entry;
            Cpu.Mem[0xFFFD] = (byte)(entry >> 8);
            Cpu.Mem[0xFFFE] = 0;
            Cpu.Mem[0xFFFF] = 0;
            Cpu.IrqPending = false;
            Cpu.Io.RebootRequested = false;
            Cpu.Reset();
        }

        public int Step() => Cpu.Step();
        public void Run(long maxSteps = long.MaxValue) => Cpu.Run(maxSteps, traceR1: false);
    }
}
