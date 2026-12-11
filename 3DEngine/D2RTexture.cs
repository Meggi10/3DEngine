using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text;
using BCnEncoder.Decoder;
using BCnEncoder.Shared;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.PixelFormats;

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

    public static void ConvertD2RNormalTexture(string d2rTexturePath, string outputJpegPath, int jpegQuality = 80)
    {
        var texture = Load(d2rTexturePath);
        int width = (int)texture.Width;
        int height = (int)texture.Height;
        BcDecoder decoder = new BcDecoder();
        ColorRgba32[] decodedPixels = decoder.DecodeRaw(
            texture.Mips[0].Data,
            width,
            height,
            CompressionFormat.Bc5);
        int dstW = width / 2;
        int dstH = height / 2;

        // Image<L8> to natywny 1-kanałowy obraz 8-bitowy w ImageSharp
        using Image<L8> outImage = new Image<L8>(dstW, dstH * 2);

        outImage.ProcessPixelRows(accessor =>
        {
            for (int y = 0; y < dstH; y++)
            {
                Span<L8> rowU = accessor.GetRowSpan(y);         // Górna połowa: U
                Span<L8> rowV = accessor.GetRowSpan(y + dstH);  // Dolna połowa: V
                for (int x = 0; x < dstW; x++)
                {
                    Vector3 n00 = ReconstructNormal(decodedPixels[(y * 2) * width + (x * 2)]);
                    Vector3 n10 = ReconstructNormal(decodedPixels[(y * 2) * width + (x * 2 + 1)]);
                    Vector3 n01 = ReconstructNormal(decodedPixels[(y * 2 + 1) * width + (x * 2)]);
                    Vector3 n11 = ReconstructNormal(decodedPixels[(y * 2 + 1) * width + (x * 2 + 1)]);
                    Vector3 sum = n00 + n10 + n01 + n11;
                    Vector3 avgN = sum.LengthSquared() > 1e-6f
                        ? Vector3.Normalize(sum)
                        : Vector3.UnitZ;

                    Vector2 uv = EncodeHemiOctahedral(avgN);
                    rowU[x] = new L8((byte)Math.Clamp(MathF.Round(uv.X * 255.0f), 0, 255));
                    rowV[x] = new L8((byte)Math.Clamp(MathF.Round(uv.Y * 255.0f), 0, 255));
                }
            }
        });
        // JpegEncoder dla Image<L8> automatycznie zapisuje 1-kanałowy Grayscale JPEG!
        var jpegEncoder = new JpegEncoder
        {
            Quality = jpegQuality,
            ColorType = JpegEncodingColor.Luminance
        };
        outImage.SaveAsJpeg(outputJpegPath, jpegEncoder);
    }

    private static Vector3 ReconstructNormal(ColorRgba32 pixel)
    {
        // BC5 przechowuje tylko X (R) i Y (G) w zakresie [0, 1] -> mapujemy na [-1, 1]
        float nx = (pixel.r / 255.0f) * 2.0f - 1.0f;
        float ny = (pixel.g / 255.0f) * 2.0f - 1.0f;

        // Rekonstrukcja składowej Z z równania sfery jednostkowej: z = sqrt(1 - x^2 - y^2)
        float nz = MathF.Sqrt(MathF.Max(0.0f, 1.0f - nx * nx - ny * ny));
        return new Vector3(nx, ny, nz);
    }

    private static Vector2 EncodeHemiOctahedral(Vector3 n)
    {
        float l1Norm = MathF.Abs(n.X) + MathF.Abs(n.Y) + n.Z;
        Vector2 p = l1Norm > 1e-6f ? new Vector2(n.X, n.Y) / l1Norm : Vector2.Zero;
        float u = p.X + p.Y;
        float v = p.X - p.Y;
        return new Vector2(u * 0.5f + 0.5f, v * 0.5f + 0.5f);
    }
}
