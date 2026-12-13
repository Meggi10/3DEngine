using BCnEncoder.Shared;
using System;
using System.Collections.Generic;
using System.IO;

public class D2RMaterialPacker
{
    public string InputPath;
    public string OutputPath;

    private static readonly HashSet<string> SupportedSuffixes = new(StringComparer.OrdinalIgnoreCase)
    {
        "alb", "nrm", "orm", "flow", "hdr"
    };

    public void Pack()
    {
        var textures = new List<D2RTexture>();
        var baseSizes = new Dictionary<string, (int w, int h)>(StringComparer.OrdinalIgnoreCase);

        // 1. Wczytujemy raz wszystkie obsługiwane tekstury z katalogu i zapamiętujemy wymiary *_alb
        foreach (string file in Directory.GetFiles(InputPath, "*.texture", SearchOption.TopDirectoryOnly))
        {
            string fileName = Path.GetFileNameWithoutExtension(file);
            int idx = fileName.LastIndexOf('_');
            if (idx <= 0) continue;

            string baseName = fileName.Substring(0, idx);
            string suffix = fileName.Substring(idx + 1).ToLowerInvariant();

            if (!SupportedSuffixes.Contains(suffix))
                continue;

            D2RTexture tex = new D2RTexture(file);
            tex.Name = baseName;
            tex.Suffix = suffix;
            textures.Add(tex);

            if (suffix == "alb")
                baseSizes[baseName] = ((int)tex.Width, (int)tex.Height);
        }
        foreach (D2RTexture tex in textures)
        {
            int w = (int)tex.Width;
            int h = (int)tex.Height;
            int dstHalfW = w;
            int dstHalfH = h;
            int dstQuarterW = w;
            int dstQuarterH = h;
            if (baseSizes.TryGetValue(tex.Name, out var sz))
            {
                dstHalfW = Math.Min(Math.Max(16, sz.w / 2), w);
                dstHalfH = Math.Min(Math.Max(16, sz.h / 2), h);
                dstQuarterW = Math.Min(Math.Max(8, sz.w / 4), w);
                dstQuarterH = Math.Min(Math.Max(8, sz.h / 4), h);
            }
            var fmt = tex.BcnFormat;
            string outBase = Path.Combine(OutputPath, tex.Name);
            switch (tex.Suffix)
            {
                case "alb":
                    {
                        tex.SaveRgb($"{outBase}.rgb.jpg", w, h);
                        bool hasTransparency = false;
                        for (int i = 0; i < tex.Pixels.Length; i++)
                            if (tex.Pixels[i].a < 250) { hasTransparency = true; break; }
                        if (hasTransparency)
                            tex.SaveGrayStrip($"{outBase}.a.png", w, h, 3);
                        break;
                    }
                case "nrm":
                        tex.SaveGrayStrip($"{outBase}.n.jpg", dstHalfW, dstHalfH, 0, 1);
                        break;
                case "orm":
                        tex.SaveGrayStrip($"{outBase}.orm.jpg", dstHalfW, dstHalfH, 0, 1, 2);
                        break;
                case "flow":
                    tex.SaveGrayStrip($"{outBase}.f.jpg", dstQuarterW, dstQuarterH, 0, 1);
                    break;
                case "hdr":
                    if (fmt == CompressionFormat.Bc4)
                        tex.SaveGrayStrip($"{outBase}.hdr.png", dstHalfW, dstHalfH, 0);
                    else
                        tex.SaveRgb($"{outBase}.hdr.jpg", dstHalfW, dstHalfH);
                    break;
            }
        }
    }
}