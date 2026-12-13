using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Diablo3DEngine
{
    //public class TMaterial
    //{
    //    public string Name;
    //    public TTexture DiffuseTexture = new TTexture();
    //    public TTexture SpecularTexture = new TTexture();
    //    public TTexture NormalTexture = new TTexture();
    //    public TTexture[] Textures;
    //    public bool IsOpaque = true;
    //    public float Transparency { get; set; } = 1.0f;
    //    public Color TransparentColor { get; set; }
    //    public float Shininess { get; set; }
    //    public float Reflectivity { get; set; }

    //    public static TMaterial CreateFrom(TMaterial src)
    //    {
    //        string code = JsonSerializer.Serialize(src);
    //        return JsonSerializer.Deserialize<TMaterial>(code);
    //    }
    //    public class TTexture
    //    {
    //        public TMaterial Material;
    //        public Color Color;
    //        string path;
    //        public string Path
    //        {
    //            get => path;
    //            set
    //            {
    //                path = value;
    //                DisplayList *= -1;
    //            }
    //        }
    //        public int DisplayList;
    //        public Bitmap Image
    //        {
    //            get
    //            {
    //                Bitmap bmp = null;
    //                if (File.Exists(Path))
    //                {
    //                    try
    //                    {
    //                        bmp = new Bitmap(Path);
    //                    }
    //                    catch (Exception ex)
    //                    {
    //                        MessageBox.Show(ex.Message);
    //                    }
    //                }
    //                if (bmp == null)
    //                {
    //                    bmp = new Bitmap(1, 1);
    //                    bmp.SetPixel(0, 0, Color);
    //                }
    //                return bmp;
    //            }
    //        }
    //    }
    //    public TMaterial()
    //    {
    //        SpecularTexture.Color = Color.White;
    //        NormalTexture.Color = Color.FromArgb(127, 127, 255);
    //        Textures = new TTexture[] { DiffuseTexture, SpecularTexture, NormalTexture };
    //        foreach (var texture in Textures)
    //            texture.Material = this;
    //    }
    //}

    public enum TextureRole { Diffuse, Normal, Orm, Flow, Hdr }

    public class TMaterial
    {
        public string Name;
        public bool IsOpaque = true;
        public TTexture DiffuseTexture = new(TextureRole.Diffuse, Color.White);
        public TTexture NormalTexture = new(TextureRole.Normal, Color.FromArgb(255, 128, 128, 0)); // U=0.5, V=0.5 -> płaska normalna (0,0,1)
        public TTexture OrmTexture = new(TextureRole.Orm, Color.FromArgb(255, 255, 140, 0)); // AO=1.0, Rough=0.55, Metal=0.0
        public TTexture FlowTexture = new(TextureRole.Flow, Color.FromArgb(255, 128, 128, 0)); // Flow=(0,0)
        public TTexture HdrTexture = new(TextureRole.Hdr, Color.Black);
        public TTexture SpecularTexture => OrmTexture;

        public TTexture[] Textures;
        public float Transparency { get; set; } = 1.0f;
        public Color TransparentColor { get; set; }
        public float Shininess { get; set; }
        public float Reflectivity { get; set; }

        public class TTexture
        {
            public TMaterial Material;
            public TextureRole Role;
            public Color FallbackColor;
            public Color Color;
            public bool IsArray => Role is TextureRole.Normal or TextureRole.Orm or TextureRole.Flow;

            string path;
            public string Path // np. "assets/spiritwolf" (bez .rgb.jpg / .n.jpg)
            {
                get => path;
                set { path = value; if (DisplayList > 0) DisplayList *= -1; }
            }

            public int DisplayList;

            public TTexture(TextureRole role, Color fallback)
            {
                Role = role;
                FallbackColor = fallback;
            }
        }
        public static TMaterial CreateFrom(TMaterial src)
        {
            string code = System.Text.Json.JsonSerializer.Serialize(src);
            return System.Text.Json.JsonSerializer.Deserialize<TMaterial>(code);
        }

        public TMaterial()
        {
            Textures = new[] { DiffuseTexture, NormalTexture, OrmTexture, FlowTexture, HdrTexture };
            foreach (var tex in Textures) tex.Material = this;
        }

        //// Ustawienie ścieżki bazowej dla całego materiału z FBX (odcina dowolne .png/.tga/.texture z FBX)
        //public void SetBaseTexturePath(string fbxTexturePath)
        //{
        //    string dir = System.IO.Path.GetDirectoryName(fbxTexturePath) ?? "";
        //    string name = System.IO.Path.GetFileNameWithoutExtension(fbxTexturePath);
        //    int idx = name.LastIndexOf('_');
        //    if (idx > 0) name = name.Substring(0, idx); // odcina np. "_alb" z nazwy w FBX

        //    string basePath = System.IO.Path.Combine(dir, name);
        //    foreach (var tex in Textures) tex.BasePath = basePath;
        //}
    }
}