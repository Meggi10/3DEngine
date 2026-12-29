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
        public float AlphaThreshold { get; set; }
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
    }
}