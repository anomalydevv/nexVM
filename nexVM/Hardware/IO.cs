using System;
using System.Collections.Generic;

namespace nexVM.Hardware
{
    // IO.cs — 6 slotlu sanal giriş/çıkış birimi. TAMAMEN SANAL, host ile iletişim yok.
    // Console.ReadKey / PInvoke / host klavye yok. Veri sadece VM içinden beslenir:
    //   test, asmbelly programı veya SetupMedia ile gömülen script PushKey/PushMouse ile verir.
    //
    // Slot haritası (sabit, C benzeri okuma: IN R0, 0x30):
    //   SLOT0 (0x30 DATA / 0x31 STAT): klavyeden gelen BINARY data (FIFO, 8-bit).
    //   SLOT1 (0x32 DATA / 0x33 STAT): mouse (son paket: BTN + X + Y, FIFO 16'lı).
    //   SLOT2..SLOT5 (0x34..0x37 DATA / 0x38 STAT): genel cihaz slotu (ROM/Floppy takılır).
    //   0x39 CTRL (WO): bit0 = kbd temizle, bit1 = mouse temizle.
    //
    // Asmbelly örneği:
    //   IN R0, 0x31        ; kbd var mı? (0=yok, 1=var)
    //   CMP R0, 0
    //   JZ bekle
    //   IN R0, 0x30        ; klavye binary datası (ör. 0b01000001 = 'A')
    //   IN R1, 0x33        ; mouse var mı?
    //   CMP R1, 0
    //   JZ mouse_yok
    //   IN R2, 0x32        ; mouse paketi (bit7..6:btn, bit5..0: özet — tam XY için 3 okuma)
    public sealed class IO
    {
        public const int SlotCount = 6;
        public const int KbdSlot = 0;
        public const int MouseSlot = 1;

        // Portlar (CPU PortRead/PortWrite ile aynı sayılar):
        public const int P_KBD_DATA = 0x30;
        public const int P_KBD_STAT = 0x31;
        public const int P_MOUSE_DATA = 0x32;
        public const int P_MOUSE_STAT = 0x33;
        public const int P_SLOT_BASE = 0x34; // SLOT2..SLOT5 data: 0x34+ (slot-2)
        public const int P_SLOT_STAT = 0x38; // takılı cihaz var mı (bitmask bit2..5)
        public const int P_CTRL = 0x39;
        public const int P_SEL = 0x3A; // seçili slot (RW; yazınca cursor 0'a sarılır)
        public const int P_HDD_SEC_LO = 0x3B; // HDD sektör lo (RW)
        public const int P_HDD_SEC_HI = 0x3C; // HDD sektör hi (RW)
        public const int P_HDD_OFF_LO = 0x3D; // HDD sektör-içi offset lo (RW)
        public const int P_HDD_OFF_HI = 0x3E; // HDD offset hi (RW, bit0)
        public const int P_HDD_DATA = 0x3F; // HDD data (RW: her erişimde offset+1, taşarsa sektör+1)
        public const int P_REBOOT = 0x64; // WO: 0xFE yazınca makine resetlenir + BIOS açılır
        public const int P_SER_DATA = 0x60; // SERİ DATA (WO: bayt yazar, host --debug ile okur)
        public const int P_SER_STAT = 0x61; // SERİ STAT (RO: hep 1 = hazır)

        // Seri log: guest OUT 0x60 ile satır gönderir, host --debug modunda
        // konsola basar. Debug kapalıysa hiç kimse dinlemez (sıfır maliyet değil, bayt yutulur).
        private readonly System.Text.StringBuilder _ser = new();
        public Action<string>? SerLog;
        private void SerWrite(byte v)
        {
            if (v == 10) // LF: satırı hosta teslim et
            {
                if (_ser.Length > 0)
                {
                    try { SerLog?.Invoke(_ser.ToString()); } catch { }
                    _ser.Clear();
                }
                return;
            }
            if (v >= 32 && v < 127 && _ser.Length < 240) _ser.Append((char)v);
        }

        private readonly Queue<byte> _kbd = new();
        private readonly Queue<MousePkt> _mouse = new();
        private const int MaxQ = 256;

        // Genel slotlara takılan cihazlar (ROM/Floppy). Sanal — host dosyası okumaz,
        // sadece VM belleğinden / kurulumcu imajından beslenir.
        private readonly ROM?[] _slots = new ROM?[SlotCount];

        public struct MousePkt
        {
            public byte Btn;
            public byte X;
            public byte Y;
            public byte Packed => (byte)((Btn & 3) << 6 | (X & 7) << 3 | (Y & 7));
        }

        // ---- sanal besleme (host klavyesi DEĞİL, VM içi) ----
        public void PushKey(byte binaryData)
        {
            if (_kbd.Count < MaxQ) _kbd.Enqueue(binaryData);
        }

        // "01000001" gibi binary string kabul eder (klavyeden gelen binary data).
        public void PushKeyBinary(string bits)
        {
            bits = bits.Trim().Replace(" ", "").Replace("_", "");
            if (bits.StartsWith("0b", StringComparison.OrdinalIgnoreCase)) bits = bits[2..];
            PushKey(Convert.ToByte(bits, 2));
        }

        public void PushMouse(byte btn, byte x, byte y)
        {
            if (_mouse.Count < 16) _mouse.Enqueue(new MousePkt { Btn = btn, X = x, Y = y });
        }

        public void ClearKbd() => _kbd.Clear();
        public void ClearMouse() => _mouse.Clear();

        public int KbdCount => _kbd.Count;
        public int MouseCount => _mouse.Count;

        // ---- slot tak/çıkar: örneğin floppy -> Slots/SLOT3.os_setup_media.floppy ----
        public void Attach(int slot, ROM? dev)
        {
            if (slot < 0 || slot >= SlotCount) throw new Exception($"Slot 0..{SlotCount - 1} olmalı");
            _slots[slot] = dev;
        }

        public void Detach(int slot)
        {
            if (slot < 0 || slot >= SlotCount) throw new Exception($"Slot 0..{SlotCount - 1} olmalı");
            _slots[slot] = null;
        }

        public ROM? GetSlot(int slot) => (slot >= 0 && slot < SlotCount) ? _slots[slot] : null;

        // ---- HDD (8MB, RW): tek disk, sektör+offset cursor'lu ----
        private HardDisk? _hdd;
        private int _hddSec;
        private int _hddOff;
        public HardDisk? Hdd => _hdd;
        // Konuk OUT 0x64, 0xFE yazınca host bir sonraki turda PowerOn() yapar.
        public bool RebootRequested;
        public void AttachHdd(HardDisk? hdd)
        {
            _hdd = hdd;
            _hddSec = 0; _hddOff = 0;
        }
        public void DetachHdd() => _hdd = null;

        // Seçili slot (2..5): yazınca seçer VE cursoru başa sarar (kafa track 0'a döner).
        private int _sel = 2;
        public int SelectedSlot => _sel;
        public void SelectSlot(int slot)
        {
            if (slot < 2 || slot > 5) return;
            _sel = slot;
            GetSlot(slot)?.Rewind();
        }

        // SLOT2 dinlenirse: takılı ROM'un cursorundaki byte döner (asmbelly ile okunabilir).
        // Klavye binary datası SLOT0'dan, mouse SLOT1'den okunur — asmbelly IN ile dinler.
        public byte ReadPort(int p)
        {
            return (p & 0xFF) switch
            {
                P_KBD_DATA => _kbd.Count > 0 ? _kbd.Dequeue() : (byte)0,
                P_KBD_STAT => (byte)(_kbd.Count > 0 ? 1 : 0),
                P_SER_DATA => 0, // yazmaç: okunmaz
                P_SER_STAT => 1, // hep hazır
                P_MOUSE_DATA => _mouse.Count > 0 ? _mouse.Dequeue().Packed : (byte)0,
                P_MOUSE_STAT => (byte)(_mouse.Count > 0 ? 1 : 0),
                P_SLOT_STAT => SlotMask(),
                P_SEL => (byte)_sel,
                0x34 or 0x35 or 0x36 or 0x37 => ReadGenericSlot((p & 0xFF) - P_SLOT_BASE + 2),
                P_HDD_SEC_LO => (byte)(_hddSec & 255),
                P_HDD_SEC_HI => (byte)((_hddSec >> 8) & 255),
                P_HDD_OFF_LO => (byte)(_hddOff & 255),
                P_HDD_OFF_HI => (byte)((_hddOff >> 8) & 1),
                P_HDD_DATA => ReadHdd(),
                _ => 0,
            };
        }

        public void WritePort(int p, byte v)
        {
            if ((p & 0xFF) == P_CTRL)
            {
                if ((v & 1) != 0) ClearKbd();
                if ((v & 2) != 0) ClearMouse();
                if ((v & 4) != 0) _hdd?.Flush();
            }
            else if ((p & 0xFF) == P_SEL) SelectSlot(v);
            else if ((p & 0xFF) == P_HDD_SEC_LO) _hddSec = (_hddSec & 0xFF00) | v;
            else if ((p & 0xFF) == P_HDD_SEC_HI) _hddSec = (_hddSec & 0xFF) | ((v & 63) << 8);
            else if ((p & 0xFF) == P_HDD_OFF_LO) _hddOff = (_hddOff & 0x100) | v;
            else if ((p & 0xFF) == P_HDD_OFF_HI) _hddOff = (_hddOff & 0xFF) | ((v & 1) << 8);
            else if ((p & 0xFF) == P_HDD_DATA) WriteHdd(v);
            else if ((p & 0xFF) == P_REBOOT && v == 0xFE) RebootRequested = true;
            else if ((p & 0xFF) == P_SER_DATA) SerWrite(v);
            // SLOT data portları salt-okunur (cihazdan VM'e akar) — yazım yok.
        }

        private byte ReadHdd()
        {
            if (_hdd == null) return 0;
            byte v = _hdd.ReadAt(_hddSec, _hddOff);
            AdvanceHdd();
            return v;
        }

        private void WriteHdd(byte v)
        {
            if (_hdd == null) return;
            _hdd.WriteAt(_hddSec, _hddOff, v);
            AdvanceHdd();
        }

        private void AdvanceHdd()
        {
            _hddOff++;
            if (_hddOff >= HardDisk.SectorSize)
            {
                _hddOff = 0;
                _hddSec = (_hddSec + 1) % HardDisk.SectorCount;
            }
        }

        // Peek: kuyruğu tüketmeden bak (asmbelly "dinleme" için: STAT okur, DATA bekler).
        public byte PeekKbd() => _kbd.Count > 0 ? _kbd.Peek() : (byte)0;

        private byte SlotMask()
        {
            int m = 0;
            for (int i = 2; i < SlotCount; i++) if (_slots[i] != null) m |= 1 << i;
            // bit0/1: kbd/mouse doluluk — asmbelly tek STAT ile hepsini görebilir
            if (_kbd.Count > 0) m |= 1;
            if (_mouse.Count > 0) m |= 2;
            if (_hdd != null) m |= 64; // bit6: HDD takılı
            return (byte)m;
        }

        private byte ReadGenericSlot(int slot)
        {
            var dev = GetSlot(slot);
            if (dev == null) return 0;
            return dev.ReadNext(); // ROM cursor semantics: her okuma bir byte ilerler
        }
    }
}
