using BCnEncoder.Decoder;
using BCnEncoder.Shared;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

public class D2RTexture
{
    public string Name;
    public string Suffix;
    public string Magic { get; set; }
    public uint FormatFlags { get; set; }
    public byte FormatId => (byte)(FormatFlags & 0xFF);
    public int Width { get; set; }
    public int Height { get; set; }
    public uint Depth { get; set; }
    public uint MipCount { get; set; }
    public uint BlockDimension { get; set; }
    public List<MipLevel> Mips { get; set; } = new();
    public static int Quality = 78;
    public ColorRgba32[] Pixels;

    public class MipLevel
    {
        public int Index { get; set; }
        public uint Size { get; set; }
        public long AbsoluteOffset { get; set; }
    }

    public D2RTexture(string filePath)
    {
        using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read);
        using var reader = new BinaryReader(fs);

        // 0x00 - 0x03: Sygnatura "<DE("
        byte[] magicBytes = reader.ReadBytes(4);
        Magic = Encoding.ASCII.GetString(magicBytes);
        if (Magic != "<DE(")
            throw new InvalidDataException($"Nieprawidłowy nagłówek pliku: {Magic}");

        // 0x04 - 0x23: Deskryptor tekstury
        FormatFlags = reader.ReadUInt32();
        Width = (int)reader.ReadUInt32();
        Height = (int)reader.ReadUInt32();
        Depth = reader.ReadUInt32();
        reader.ReadUInt32(); // 0x14: Reserved / Flags
        reader.ReadUInt32(); // 0x18: Reserved / Flags
        MipCount = reader.ReadUInt32();
        BlockDimension = reader.ReadUInt32();

        // 0x24 - (0x24 + MipCount * 8): Tablica mipmap
        for (int i = 0; i < MipCount; i++)
        {
            uint size = reader.ReadUInt32();
            long relOffsetPos = fs.Position;
            uint relOffset = reader.ReadUInt32();

            Mips.Add(new MipLevel
            {
                Index = i,
                Size = size,
                AbsoluteOffset = relOffsetPos + relOffset
            });
        }
        var mip0 = Mips[0];
        fs.Position = mip0.AbsoluteOffset;
        var decoder = new BcDecoder();
        Pixels = decoder.DecodeRaw(reader.ReadBytes((int)mip0.Size), Width, Height, BcnFormat);
    }

    public CompressionFormat BcnFormat
    {
        get
        {
            byte highByte = (byte)((FormatFlags >> 24) & 0xFF);

            return (FormatId, highByte) switch
            {
                (0x3D, 0x0B) => CompressionFormat.Bc5,
                (_, 0x0C) => CompressionFormat.Bc6U,
                (_, 0x0D) => CompressionFormat.Bc6S,
                (_, 0x0E or 0x0F) => CompressionFormat.Bc7,
                (0x1F, _) => CompressionFormat.Rgba,
                (0x39 or 0x3A, _) => CompressionFormat.Bc1,
                (0x3B or 0x3C, _) => CompressionFormat.Bc2,
                (0x3D or 0x3E, _) => CompressionFormat.Bc3,
                (0x3F, _) => CompressionFormat.Bc4,
                _ => throw new NotSupportedException(
                    $"Nieobsługiwany format D2R: FormatFlags=0x{FormatFlags:X8}, FormatId=0x{FormatId:X2}"), //BlockDim={blockDim}, BytesPerBlock={bytesPerBlock}")
            };
        }
    }

    public ColorRgba32[] GetRgba(int dstW, int dstH)
    {
        if (Width == dstW && Height == dstH) return Pixels;
        var dst = new ColorRgba32[dstW * dstH];
        int sw = (int)Width, sh = (int)Height;
        for (int y = 0; y < dstH; y++)
            for (int x = 0; x < dstW; x++)
                dst[y * dstW + x] = Pixels[(y * sh / dstH) * sw + (x * sw / dstW)];
        return dst;
    }

    public byte[][] GetChannels(int dstW, int dstH)
    {
        if (Suffix == "nrm")
            return GetHemiOctNormals(dstW, dstH);
        var dst = new byte[4][]; // Assuming 4 channels (RGBA)
        for (int channel = 0; channel < 4; channel++)
            dst[channel] = new byte[dstW * dstH];
        int sw = (int)Width, sh = (int)Height;
        var i = 0;
        for (int y = 0; y < dstH; y++)
        {
            int srcRow = (y * sh / dstH) * sw;
            for (int x = 0; x < dstW; x++)
            {
                var p = Pixels[srcRow + x * sw / dstW];
                dst[0][i] = p.r;
                dst[1][i] = p.g;
                dst[2][i] = p.b;
                dst[3][i] = p.a;
                i++;
            }
        }
        return dst;
    }

    public byte[][] GetHemiOctNormals(int dstW, int dstH)
    {
        int sw = (int)Width, sh = (int)Height;
        byte[] u = new byte[dstW * dstH], v = new byte[dstW * dstH];
        var dst = new byte[2][] { u, v };

        bool isDxt5nm = (BcnFormat == CompressionFormat.Bc3);

        for (int y = 0; y < dstH; y++)
        {
            for (int x = 0; x < dstW; x++)
            {
                var p = Pixels[(y * sh / dstH) * sw + (x * sw / dstW)];

                // W BC5 X jest w R; w rzadkim wariancie BC3nm X jest w Alpha
                byte rawX = isDxt5nm ? p.a : p.r;
                byte rawY = p.g;

                float nx = rawX / 127.5f - 1f;
                float ny = rawY / 127.5f - 1f;
                float nz = MathF.Sqrt(MathF.Max(0f, 1f - nx * nx - ny * ny));

                float l1 = MathF.Abs(nx) + MathF.Abs(ny) + nz;
                float px = l1 > 1e-6f ? nx / l1 : 0f;
                float py = l1 > 1e-6f ? ny / l1 : 0f;

                int i = y * dstW + x;
                u[i] = (byte)Math.Clamp(MathF.Round(((px + py) * 0.5f + 0.5f) * 255f), 0, 255);
                v[i] = (byte)Math.Clamp(MathF.Round(((px - py) * 0.5f + 0.5f) * 255f), 0, 255);
            }
        }
        return dst;
    }
    public void SaveGrayStrip(string path, int w, int tileH, params int[] channels)
    {
        var ch = GetChannels(w, tileH);
        using var img = new Image<L8>(w, tileH * channels.Length);
        img.DangerousTryGetSinglePixelMemory(out var mem);
        var dst = MemoryMarshal.AsBytes(mem.Span);
        int tileBytes = w * tileH;
        for (int i = 0; i < channels.Length; i++)
            ch[channels[i]].CopyTo(dst.Slice(i * tileBytes, tileBytes));
        if (path.EndsWith(".jpg"))
            img.Save(path, new JpegEncoder { Quality = Quality, ColorType = JpegEncodingColor.Luminance });
        else
            img.Save(path, new PngEncoder { CompressionLevel = PngCompressionLevel.BestCompression, ColorType = PngColorType.Grayscale });
    }
    public void SaveRgb(string path, int w, int h)
    {
        var pixels = GetRgba(w, h);
        using var img = new Image<Rgb24>(w, h);
        img.DangerousTryGetSinglePixelMemory(out var mem);
        var dst = mem.Span;
        for (int i = 0; i < pixels.Length; i++)
            dst[i] = new Rgb24(pixels[i].r, pixels[i].g, pixels[i].b);
        img.SaveAsJpeg(path, new JpegEncoder { Quality = Quality });
    }
}