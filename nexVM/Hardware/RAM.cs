using System;

namespace nexVM.Hardware
{
    public class RAM
    {
        public const int Size = 8 * 1024; // 8KB
        private readonly byte[] _data = new byte[Size];

        public int Length => Size;

        public byte Read(int addr)
        {
            if ((uint)addr >= (uint)Size) return 0;
            return _data[addr];
        }

        public void Write(int addr, byte value)
        {
            if ((uint)addr >= (uint)Size) return;
            _data[addr] = value;
        }

        public void Clear() => Array.Clear(_data);
    }
}
