using BCnEncoder.Decoder;
using BCnEncoder.ImageSharp;
using BCnEncoder.Shared;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using System;
using System.Collections.Generic;
using System.IO;

//public class TTextureConvert
//{
//    private static CompressionFormat MapD2RFormatToBcn(int d2rFormatCode)
//    {
//        return d2rFormatCode switch
//        {
//            31 => CompressionFormat.Rgba, // Nieskompresowane RGBA32
//            57 or 58 => CompressionFormat.Bc1, // DXT1 (BC1)
//            59 or 60 => CompressionFormat.Bc2, // DXT3 (BC2)
//            61 or 62 or 63 => CompressionFormat.Bc3, // DXT5 (BC3)
//            _ => throw new NotSupportedException($"Nieobsługiwany kod formatu D2R: {d2rFormatCode}")
//        };
//    }

//    public void Convert(string srcDir, string dstDir)
//    {
//        var files = Directory.GetFiles(srcDir, "*.texture");
//        var decoder = new BcDecoder();
//        foreach (var file in files)
//        {
//            var texture = D2RTexture.Load(file);
//            var outputPath = Path.Combine(dstDir, Path.GetFileNameWithoutExtension(file) + ".jpg");
//            if (texture.FormatId == 64 || texture.FormatId == 65 || file.EndsWith("_nrm.texture", StringComparison.OrdinalIgnoreCase))
//                D2RTexture.ConvertD2RNormalTexture(file, outputPath, jpegQuality: 80);
//            else
//            {
//                var bcnFormat = MapD2RFormatToBcn(texture.FormatId);
//                using Image<Rgba32> image = decoder.DecodeRawToImageRgba32(
//                input: texture.Mips[0].Data,
//                pixelWidth: (int)texture.Width,
//                pixelHeight: (int)texture.Height,
//                format: bcnFormat
//                );
//                image.SaveAsJpeg(outputPath, new SixLabors.ImageSharp.Formats.Jpeg.JpegEncoder { Quality = 80 });
//            }
//        }
//    }
//}