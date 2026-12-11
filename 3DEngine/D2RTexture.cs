using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

public class D2RTexture
{
    public string Magic { get; set; }
    public uint FormatFlags { get; set; }
    public byte FormatId => (byte)(FormatFlags & 0xFF);
    public uint Width { get; set; }
    public uint Height { get; set; }
    public uint Depth { get; set; }
    public uint MipCount { get; set; }
    public uint BlockDimension { get; set; }
    public List<MipLevel> Mips { get; set; } = new();

    public class MipLevel
    {
        public int Index { get; set; }
        public uint Size { get; set; }
        public long AbsoluteOffset { get; set; }
        public byte[] Data { get; set; }
    }

    public static D2RTexture Load(string filePath)
    {
        using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read);
        using var reader = new BinaryReader(fs);

        var texture = new D2RTexture();

        // 0x00 - 0x03: Sygnatura "<DE("
        byte[] magicBytes = reader.ReadBytes(4);
        texture.Magic = Encoding.ASCII.GetString(magicBytes);
        if (texture.Magic != "<DE(")
            throw new InvalidDataException($"Nieprawidłowy nagłówek pliku: {texture.Magic}");

        // 0x04 - 0x23: Deskryptor tekstury
        texture.FormatFlags = reader.ReadUInt32();
        texture.Width = reader.ReadUInt32();
        texture.Height = reader.ReadUInt32();
        texture.Depth = reader.ReadUInt32();
        reader.ReadUInt32(); // 0x14: Reserved / Flags
        reader.ReadUInt32(); // 0x18: Reserved / Flags
        texture.MipCount = reader.ReadUInt32();
        texture.BlockDimension = reader.ReadUInt32();

        // 0x24 - (0x24 + MipCount * 8): Tablica mipmap
        for (int i = 0; i < texture.MipCount; i++)
        {
            uint size = reader.ReadUInt32();
            long relOffsetPos = fs.Position;
            uint relOffset = reader.ReadUInt32();

            texture.Mips.Add(new MipLevel
            {
                Index = i,
                Size = size,
                AbsoluteOffset = relOffsetPos + relOffset
            });
        }

        // Odczyt surowych danych pikseli dla każdej mipmapy
        foreach (var mip in texture.Mips)
        {
            fs.Position = mip.AbsoluteOffset;
            mip.Data = reader.ReadBytes((int)mip.Size);
        }
        return texture;
    }
}
