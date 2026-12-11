using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

public class DdsImage
{
    public uint Width { get; set; }
    public uint Height { get; set; }
    public uint MipMapCount { get; set; }
    public string CompressionFormat { get; set; } = string.Empty;
    public uint DxgiFormat { get; set; }
    public int HeaderSize { get; set; } // 128 bajtów (standard) lub 148 bajtów (DX10)
    public byte[] RawPixelData { get; set; } = Array.Empty<byte>();
}

public static class DdsParser
{
    private const uint DDS_MAGIC = 0x20534444; // "DDS " w Little Endian
    private const uint FOURCC_DX10 = 0x30315844; // "DX10" w Little Endian

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct DdsPixelFormat
    {
        public uint Size;
        public uint Flags;
        public uint FourCC;
        public uint RGBBitCount;
        public uint RBitMask;
        public uint GBitMask;
        public uint BBitMask;
        public uint ABitMask;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct DdsHeader
    {
        public uint Size;
        public uint Flags;
        public uint Height;
        public uint Width;
        public uint PitchOrLinearSize;
        public uint Depth;
        public uint MipMapCount;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 11)]
        public uint[] Reserved1;
        public DdsPixelFormat PixelFormat;
        public uint Caps;
        public uint Caps2;
        public uint Caps3;
        public uint Caps4;
        public uint Reserved2;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct DdsHeaderDx10
    {
        public uint DxgiFormat;
        public uint ResourceDimension;
        public uint MiscFlag;
        public uint ArraySize;
        public uint MiscFlags2;
    }

    public static DdsImage Parse(string filePath)
    {
        using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read);
        using var reader = new BinaryReader(fs);

        // 1. Sprawdzenie sygnatury "DDS " (4 bajty)
        uint magic = reader.ReadUInt32();
        if (magic != DDS_MAGIC)
            throw new InvalidDataException("To nie jest prawidłowy plik DDS (brak sygnatury 'DDS ').");

        // 2. Odczyt głównego nagłówka (124 bajty)
        DdsHeader header = ReadStruct<DdsHeader>(reader);
        if (header.Size != 124)
            throw new InvalidDataException($"Nieprawidłowy rozmiar nagłówka DDS: {header.Size}.");

        var result = new DdsImage
        {
            Width = header.Width,
            Height = header.Height,
            MipMapCount = Math.Max(1, header.MipMapCount),
            HeaderSize = 128 // 4 bajty Magic + 124 bajty Header
        };

        // 3. Sprawdzenie typu kompresji (FourCC)
        if ((header.PixelFormat.Flags & 0x4) != 0) // DDPF_FOURCC
        {
            if (header.PixelFormat.FourCC == FOURCC_DX10)
            {
                // Odczyt dodatkowego nagłówka DX10 (20 bajtów - np. dla formatu BC7)
                DdsHeaderDx10 dx10Header = ReadStruct<DdsHeaderDx10>(reader);
                result.HeaderSize += 20; // Łącznie 148 bajtów
                result.DxgiFormat = dx10Header.DxgiFormat;
                result.CompressionFormat = $"DX10 (DXGI_FORMAT: {dx10Header.DxgiFormat})";
            }
            else
            {
                // Standardowe formaty np. DXT1, DXT3, DXT5, ATI2 (BC5)
                byte[] fourCcBytes = BitConverter.GetBytes(header.PixelFormat.FourCC);
                result.CompressionFormat = Encoding.ASCII.GetString(fourCcBytes);
            }
        }
        else
        {
            result.CompressionFormat = $"Nieskompresowany ({header.PixelFormat.RGBBitCount}-bit)";
        }

        // 4. Odczyt surowych danych pikseli (payload)
        long remainingBytes = fs.Length - result.HeaderSize;
        result.RawPixelData = reader.ReadBytes((int)remainingBytes);

        return result;
    }

    private static T ReadStruct<T>(BinaryReader reader) where T : struct
    {
        int size = Marshal.SizeOf<T>();
        byte[] bytes = reader.ReadBytes(size);
        GCHandle handle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            return Marshal.PtrToStructure<T>(handle.AddrOfPinnedObject());
        }
        finally
        {
            handle.Free();
        }
    }
}
