using BCnEncoder.Decoder;
using BCnEncoder.Encoder;
using BCnEncoder.ImageSharp;
using BCnEncoder.Shared;
using BCnEncoder.Shared.ImageFiles;
using Diablo3DEngine;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Forms;
using static System.Windows.Forms.DataFormats;

public class TTextureConvert
{
    // Popularne kody DXGI_FORMAT używane przy konwersji tekstur D2R
    public enum DxgiFormat : uint
    {
        R8G8B8A8_UNORM = 28,
        BC1_UNORM = 71,      // DXT1
        BC1_UNORM_SRGB = 72,
        BC3_UNORM = 77,      // DXT5
        BC3_UNORM_SRGB = 78,
        BC5_UNORM = 83,      // ATI2 (często używany do map normalnych)
        BC7_UNORM = 98,      // Najczęstszy format wysokiej jakości w D2R
        BC7_UNORM_SRGB = 99
    }

    public static void ReadRaw(Stream s, byte[] rawPixelData, uint width, uint height, uint mipMapCount, CompressionFormat format)
    {
        using var writer = new BinaryWriter(s);

        // 1. Sygnatura "DDS " (4 bajty)
        writer.Write(0x20534444u);

        // 2. Główny nagłówek DDS (124 bajty)
        writer.Write(124u); // dwSize
        // Flagi: CAPS | HEIGHT | WIDTH | PIXELFORMAT | MIPMAPCOUNT
        writer.Write(0x1u | 0x2u | 0x4u | 0x1000u | 0x20000u);
        writer.Write(height);
        writer.Write(width);
        writer.Write(0u); // dwPitchOrLinearSize (opcjonalne dla DX10)
        writer.Write(1u); // dwDepth
        writer.Write(Math.Max(1u, mipMapCount));

        // dwReserved1 (11 x uint = 44 bajty)
        for (int i = 0; i < 11; i++) writer.Write(0u);

        // DDS_PIXELFORMAT (32 bajty)
        writer.Write(32u);          // dwSize
        writer.Write(0x4u);         // dwFlags = DDPF_FOURCC
        writer.Write(0x30315844u);  // dwFourCC = "DX10"
        writer.Write(0u);           // dwRGBBitCount
        writer.Write(0u);           // dwRBitMask
        writer.Write(0u);           // dwGBitMask
        writer.Write(0u);           // dwBBitMask
        writer.Write(0u);           // dwABitMask

        // dwCaps (16 bajtów)
        writer.Write(0x1000u | (mipMapCount > 1 ? 0x400008u : 0u)); // TEXTURE | MIPMAP | COMPLEX
        writer.Write(0u); // dwCaps2
        writer.Write(0u); // dwCaps3
        writer.Write(0u); // dwCaps4
        writer.Write(0u); // dwReserved2

        // 3. Rozszerzony nagłówek DX10 (20 bajtów)
        writer.Write((uint)format); // dxgiFormat
        writer.Write(3u);           // resourceDimension = D3D10_RESOURCE_DIMENSION_TEXTURE2D
        writer.Write(0u);           // miscFlag
        writer.Write(1u);           // arraySize
        writer.Write(0u);           // miscFlags2

        // 4. Surowe dane z pliku .texture
        writer.Write(rawPixelData);
    }
    //public DxgiFormat MapFromD2RJson(int d2rFormatCode)
    //{
    //    return d2rFormatCode switch
    //    {
    //        31 => DxgiFormat.R8G8B8A8_UNORM,
    //        57 => DxgiFormat.BC1_UNORM,
    //        58 => DxgiFormat.BC1_UNORM_SRGB,
    //        59 => (DxgiFormat)74, // BC2_UNORM (DXT3)
    //        60 => (DxgiFormat)75, // BC2_UNORM_SRGB (DXT3 sRGB)
    //        61 => DxgiFormat.BC3_UNORM,
    //        62 => DxgiFormat.BC3_UNORM_SRGB,
    //        63 => DxgiFormat.BC3_UNORM,
    //        _ => throw new NotSupportedException($"Nieobsługiwany kod formatu D2R: {d2rFormatCode}")
    //    };
    //}

    //public static int MapToD2RJson(DxgiFormat dxgiFormat, bool isSrgb = false)
    //{
    //    return dxgiFormat switch
    //    {
    //        DxgiFormat.R8G8B8A8_UNORM => 31,
    //        DxgiFormat.BC1_UNORM => isSrgb ? 58 : 57,
    //        DxgiFormat.BC1_UNORM_SRGB => 58,
    //        DxgiFormat.BC3_UNORM => isSrgb ? 62 : 61,
    //        DxgiFormat.BC3_UNORM_SRGB => 62,
    //        _ => throw new NotSupportedException($"Brak mapowania dla formatu DXGI: {dxgiFormat}")
    //    };
    //}
    private static CompressionFormat MapD2RFormatToBcn(int d2rFormatCode)
    {
        return d2rFormatCode switch
        {
            31 => CompressionFormat.Rgba, // Nieskompresowane RGBA32
            57 or 58 => CompressionFormat.Bc1, // DXT1 (BC1)
            59 or 60 => CompressionFormat.Bc2, // DXT3 (BC2)
            61 or 62 or 63 => CompressionFormat.Bc3, // DXT5 (BC3)
            _ => throw new NotSupportedException($"Nieobsługiwany kod formatu D2R: {d2rFormatCode}")
        };
    }

    public class D2RTextureMetadata
{
    [JsonPropertyName("filename")]
    public string Filename { get; set; } = string.Empty;

    [JsonPropertyName("treatAsDecal")]
    public bool TreatAsDecal { get; set; }

    [JsonPropertyName("type")]
    public int Type { get; set; }

    [JsonPropertyName("width")]
    public uint Width { get; set; }

    [JsonPropertyName("height")]
    public uint Height { get; set; }

    [JsonPropertyName("depth")]
    public uint Depth { get; set; }

    [JsonPropertyName("levels")]
    public uint Levels { get; set; }

    [JsonPropertyName("format")]
    public int Format { get; set; }

    [JsonPropertyName("layoutType")]
    public int LayoutType { get; set; }

    [JsonPropertyName("layoutData")]
    public int LayoutData { get; set; }

    [JsonPropertyName("thumbnailMip")]
    public int ThumbnailMip { get; set; }

    [JsonPropertyName("thumbnailBase64")]
    public string ThumbnailBase64 { get; set; } = string.Empty;
}

    public class D2RTextureCache
    {
        private readonly List<D2RTextureMetadata> _entries;
        private readonly Dictionary<string, D2RTextureMetadata> _lookup;

        public D2RTextureCache(string jsonFilePath)
        {
            string jsonContent = File.ReadAllText(jsonFilePath);
            _entries = JsonSerializer.Deserialize<List<D2RTextureMetadata>>(jsonContent)
                       ?? new List<D2RTextureMetadata>();

            // Budowa indeksu do błyskawicznego wyszukiwania po ścieżce
            _lookup = new Dictionary<string, D2RTextureMetadata>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in _entries)
            {
                string normalizedKey = entry.Filename;
                normalizedKey = Path.GetFileName(normalizedKey);
                //normalizedKey = normalizedKey.Replace('\\', '/');
                _lookup[normalizedKey] = entry;
            }
        }

        public bool TryGetMetadata(string texturePath, out D2RTextureMetadata? metadata)
        {
            string normalizedPath = texturePath.Replace('\\', '/').TrimStart('/');
            return _lookup.TryGetValue(normalizedPath, out metadata);
        }

        public void SaveUpdatedCache(string outputJsonPath)
        {
            var options = new JsonSerializerOptions { WriteIndented = true };
            string updatedJson = JsonSerializer.Serialize(_entries, options);
            File.WriteAllText(outputJsonPath, updatedJson);
        }
    }

    /// <summary>
    /// 1. Kompresuje piksele RGBA do bloków BCn (wraz z mipmapami).
    /// 2. Pakuje surowe dane .texture algorytmem Zstd i zapisuje na dysk.
    /// </summary>

    //public static void CompressToZstdTexture(
    //    ColorRgba32[] pixels,
    //    int width,
    //    int height,
    //    CompressionFormat bcnFormat,
    //    string outputZstdPath,
    //    int zstdLevel = 11)
    //{
    //    var encoder = new BcEncoder();
    //    encoder.OutputOptions.GenerateMipMaps = true;
    //    encoder.OutputOptions.Quality = CompressionQuality.Balanced;
    //    encoder.OutputOptions.Format = bcnFormat;
    //    encoder.OutputOptions.FileFormat = OutputFileFormat.Dds;

    //    // Rzutowanie ColorRgba32[] na ReadOnlySpan<byte> bez alokacji pamięci
    //    ReadOnlySpan<byte> pixelBytes = MemoryMarshal.AsBytes(pixels.AsSpan());

    //    // EncodeToDds automatycznie wylicza kolejne potęgi dwójki dla wszystkich mipmap
    //    DdsFile ddsFile = encoder.EncodeToDds(pixelBytes, width, height, PixelFormat.Rgba32);

    //    // Sklejenie wszystkich wygenerowanych poziomów mipmap w surowy strumień .texture
    //    using var rawTextureStream = new MemoryStream();
    //    foreach (var mipMap in ddsFile.Faces[0].MipMaps)
    //    {
    //        rawTextureStream.Write(mipMap.Data, 0, mipMap.Data.Length);
    //    }
    //    byte[] rawTextureBytes = rawTextureStream.ToArray();

    //    // Kompresja Zstd
    //    using var compressor = new Compressor(zstdLevel);
    //    Span<byte> compressedData = compressor.Wrap(rawTextureBytes);

    //    File.WriteAllBytes(outputZstdPath, compressedData.ToArray());
    //}


    /// <summary>
    /// Rozpakowuje plik .zstd z powrotem do czystego formatu .texture (gotowego dla D2R)
    /// oraz opcjonalnie dekoduje główną mipmapę do RGBA.
    /// </summary>
    //public static byte[] DecompressZstdToRawTexture(string inputZstdPath, string? saveRawTexturePath = null)
    //    {
    //        byte[] compressedBytes = File.ReadAllBytes(inputZstdPath);

    //        // Rozpakowanie Zstd do surowych bloków BCn (.texture)
    //        using var decompressor = new Decompressor();
    //        Span<byte> rawTextureSpan = decompressor.Unwrap(compressedBytes);
    //        byte[] rawTextureBytes = rawTextureSpan.ToArray();

    //        // Jeśli podano ścieżkę, zapisujemy gotowy do użycia plik .texture
    //        if (!string.IsNullOrEmpty(saveRawTexturePath))
    //        {
    //            File.WriteAllBytes(saveRawTexturePath, rawTextureBytes);
    //        }

    //        return rawTextureBytes;
    //    }

    /// <summary>
    /// Pełne rozpakowanie z pliku .zstd bezpośrednio do tablicy pikseli RGBA (poziom 0 - pełna rozdzielczość).
    /// </summary>
    //public static ColorRgba32[] DecompressZstdToRgba(string inputZstdPath, int width, int height, CompressionFormat bcnFormat)
    //{
    //    byte[] rawTextureBytes = DecompressZstdToRawTexture(inputZstdPath);

    //    var decoder = new BcDecoder();
    //    // DecodeRaw czyta od początku strumienia, więc automatycznie pobierze największą mipmapę (poziom 0)
    //    return decoder.DecodeRaw(rawTextureBytes, width, height, bcnFormat);
    //}

    private static int CalculateMipByteSize(int width, int height, CompressionFormat format)
    {
        if (format == CompressionFormat.Rgba)
            return width * height * 4;

        int blocksX = Math.Max(1, (width + 3) / 4);
        int blocksY = Math.Max(1, (height + 3) / 4);
        int bytesPerBlock = format == CompressionFormat.Bc1 ? 8 : 16;

        return blocksX * blocksY * bytesPerBlock;
    }

public static byte[] ReadD2RTextureWithCorrectOffset(
    string textureFilePath,
    int width,
    int height,
    int totalLevelsInJson,
    CompressionFormat format)
{
    byte[] fileBytes = File.ReadAllBytes(textureFilePath);

    // 1. Obliczamy teoretyczny rozmiar całego łańcucha mipmap (od poziom 0 do N-1)
    int expectedMipChainSize = 0;
    int w = width;
    int h = height;

    for (int i = 0; i < totalLevelsInJson; i++)
    {
        int blocksX = Math.Max(1, (w + 3) / 4);
        int blocksY = Math.Max(1, (h + 3) / 4);
        int bytesPerBlock = format == CompressionFormat.Bc1 ? 8 : 16;
        expectedMipChainSize += blocksX * blocksY * bytesPerBlock;

        w = Math.Max(1, w / 2);
        h = Math.Max(1, h / 2);
    }

    // 2. Jeśli plik jest większy niż czysty łańcuch mipmap, nadmiarowe bajty to nagłówek na początku pliku
    int headerOffset = fileBytes.Length - expectedMipChainSize;
    if (headerOffset < 0)
        throw new InvalidDataException($"Plik jest mniejszy ({fileBytes.Length} B) niż oczekiwany łańcuch mipmap ({expectedMipChainSize} B).");

    // 3. Wycinamy czysty łańcuch DDS zaczynając tuż po nagłówku (poziom 0 jest na samym początku!)
    byte[] cleanDdsPayload = new byte[expectedMipChainSize];
    Buffer.BlockCopy(fileBytes, headerOffset, cleanDdsPayload, 0, expectedMipChainSize);

    return cleanDdsPayload;
}


public void Convert(string srcDir, string dstDir)
    {
        var path = Application.StartupPath;
        var cache = new D2RTextureCache($@"{path}texture_desc_cache.json");
        var files = Directory.GetFiles(srcDir, "*.texture");
        foreach (var file in files)
        {
            if (cache.TryGetMetadata(Path.GetFileName(file), out var meta) && meta != null)
            {
                //byte[] rawData = File.ReadAllBytes(file);
                var dxgiFormat = MapD2RFormatToBcn(meta.Format);

                //SaveAsDds(
                //    outputPath: dstDir + Path.GetFileNameWithoutExtension(file) + ".dds",
                //    rawPixelData: rawData,
                //    width: meta.Width,
                //    height: meta.Height,
                //    mipMapCount: meta.Levels,
                //    format: dxgiFormat
                //);

                var decoder = new BcDecoder();
                var outputPath = dstDir + "/" + Path.GetFileNameWithoutExtension(file) + ".jpg";
                //using FileStream fs = File.OpenRead(file);
                //using Image<Rgba32> image = decoder.DecodeToImageRgba32(fs);
                // 3. Wycięcie tylko poziomu 0 (głównej tekstury bez mipmap)
                int mip0Size = CalculateMipByteSize((int)meta.Width, (int)meta.Height, dxgiFormat);
                byte[] mip0Data = new byte[mip0Size];
                //int expectedMipChainSize = 0;
                //int w = (int)meta.Width;
                //int h = (int)meta.Height;

                //for (int i = 0; i < meta.Levels; i++)
                //{
                //    int blocksX = Math.Max(1, (w + 3) / 4);
                //    int blocksY = Math.Max(1, (h + 3) / 4);
                //    int bytesPerBlock = dxgiFormat == CompressionFormat.Bc1 ? 8 : 16;
                //    expectedMipChainSize += blocksX * blocksY * bytesPerBlock;

                //    w = Math.Max(1, w / 2);
                //    h = Math.Max(1, h / 2);
                //}

                using (FileStream fs = File.OpenRead(file))
                {
                    //fs.Seek(-expectedMipChainSize, SeekOrigin.End);
                    //fs.ReadExactly(mip0Data);
                    fs.Position = 124;
                    int bytesRead = fs.Read(mip0Data, 0, mip0Size);
                    //if (bytesRead < mip0Size)
                    //throw new InvalidDataException($"Plik jest za mały ({bytesRead} B) dla wymiarów {width}x{height}.");
                }

                // 4. Dekodowanie surowych bloków prosto do obiektu ImageSharp
                using Image<Rgba32> image = decoder.DecodeRawToImageRgba32(
                    input: mip0Data,
                    pixelWidth: (int)meta.Width,
                    pixelHeight: (int)meta.Height,
                    format: dxgiFormat
                );
                image.SaveAsJpeg(outputPath, new SixLabors.ImageSharp.Formats.Jpeg.JpegEncoder { Quality = 80});
                //ColorRgba32[] pixels = decoder.DecodeRaw(
                //    input: rawData,
                //    pixelWidth: (int)meta.Width,
                //    pixelHeight: (int)meta.Height,
                //    format: dxgiFormat
                //);
                //using var ms = new MemoryStream(148 + rawData.Length);
                //ReadRaw(ms, rawData, meta.Width, meta.Height, meta.Levels, dxgiFormat);

                //var zstdLevel = 15;
                //using var compressor = new Compressor(zstdLevel);
                //Span<byte> compressedDds = compressor.Wrap(ms.ToArray());

                //// 5. Zapis skompresowanego pliku na dysk
                //File.WriteAllBytes(outputPath, compressedDds.ToArray());
                //CompressToZstdTexture(ms.ToArray(), (int)meta.Width, (int)meta.Height, dxgiFormat, outputPath);
            }
        }

    }
}
