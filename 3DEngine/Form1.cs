using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Forms;
using TGL;
using static Diablo3DEngine.TSceneParser;

namespace Diablo3DEngine
{
    public partial class Form1 : Form
    {
        TScene Scene = new TScene();
        TObject3D Selected;
        Point StartPos;
        TGLContext Context = new TGLContext();
        TLight Light = new TLight();
        public Form1()
        {
            InitializeComponent();
            var cube = TObject3D.CreateCube();
            cube.Scale = new Vector3(0.5f, 0.5f, 0.5f);
            cube.Parent = Scene.Root;
            tglView1.Context.Camera.Parent = Scene.Root;
            Selected = cube;
            tglView1.MouseWheel += TglView1_MouseWheel;
            Light.Origin = new Vector3(0, 0, -1);
            Light.IsDirectional = true;
            Light.Parent = Scene.Root;
        }

        private void TglView1_MouseWheel(object sender, MouseEventArgs e)
        {
            if (e.Delta > 0)
                Selected.Scale *= 1.1f;
            else
                Selected.Scale *= 0.9f;
            tglView1.Invalidate();
        }

        private void tglView1_MouseDown(object sender, MouseEventArgs e)
        {
            StartPos = e.Location;
        }

        private void tglView1_MouseMove(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                var rotX = (float)Math.PI * (e.Y - StartPos.Y) / tglView1.Height;
                var rotY = (float)Math.PI * (e.X - StartPos.X) / tglView1.Width;
                if (rotX == 0 && rotY == 0)
                    return;
                var axis = new Vector3(rotX, rotY, 0);
                //axis = axis / axis.Length();
                var len = axis.Length();
                //Selected.Transform = TAffine.RotationY(rotY) * TAffine.RotationX(rotX) * Selected.Transform;
                var rot = Quaternion.CreateFromAxisAngle(axis / axis.Length(), axis.Length());
                //var rot = Quaternion.CreateFromAxisAngle(axis, (float)Math.PI / 180);
                Selected.Rotation = rot * Selected.Rotation;
                StartPos = e.Location;
                tglView1.Invalidate();
            }
        }

        private void button1_Click(object sender, EventArgs e)
        {
            if (openFileDialog1.ShowDialog() == DialogResult.OK)
            {
                var cube = Scene.Root.Children[0];
                cube.Materials[0].DiffuseTexture.Path = openFileDialog1.FileName;
                //cube.Materials[0].DiffuseMap.DisplayList *= -1;
                tglView1.Invalidate();
            }
        }

        private void button2_Click(object sender, EventArgs e)
        {
            if (openFileDialog1.ShowDialog() == DialogResult.OK)
            {
                var ext = Path.GetExtension(openFileDialog1.FileName).ToLower();
                if (ext == ".fbx")
                {
                    var obj = new TObject3Dfbx();
                    obj.FilePath = Path.GetDirectoryName(openFileDialog1.FileName) + "\\";
                    obj = (TObject3Dfbx)obj.LoadFromFile(openFileDialog1.FileName);
                    Scene.Root.Children.Clear();
                    obj.Parent = Scene.Root;
                    Selected = obj;
                    obj.Scale *= new Vector3(0.4f, 0.4f, 0.4f);
                    animBox.Items.Clear();
                    var staticObj = obj.Animations;
                    if (staticObj != null)
                    {
                        foreach (var anim in obj.Animations)
                            animBox.Items.Add(anim.Name);
                    }
                    else return;
                }
                else if (ext == ".json")
                {
                    var parser = new TSceneParser();
                    parser.LoadD2RPreset(openFileDialog1.FileName);
                }
                    //LoadScene(openFileDialog1.FileName);
                tglView1.Invalidate();
            }
        }

        //void LoadScene(string filename)
        //{
        //    string jsonText = File.ReadAllText(filename);
        //    var preset = JsonSerializer.Deserialize<PresetRoot>(jsonText);
        //    foreach (var entity in preset.Entities)
        //    {
        //        var transform = entity.Components.OfType<TransformDefinitionComponent>().FirstOrDefault();
        //        var model = entity.Components.OfType<ModelDefinitionComponent>().FirstOrDefault();
        //        var modelVar = entity.Components.OfType<ModelVariationDefinitionComponent>().FirstOrDefault();
        //        var prefab = entity.Components.OfType<PrefabPlacementDefinitionComponent>().FirstOrDefault();
        //        if (transform != null && model != null)
        //        {
        //            // Standardowy model statyczny (np. kolumny, ołtarz, ławki)
        //            Console.WriteLine($"Model: {model.Filename} | Pos: ({transform.Position.X}, {transform.Position.Y}, {transform.Position.Z})");
        //        }
        //        else if (transform != null && modelVar != null && modelVar.Variations.Count > 0)
        //        {
        //            // Wariant modelu (np. łuki archways01 / archways02) - bierzemy pierwszy lub losujemy wg Weight
        //            string chosenModel = modelVar.Variations[0].Filename;
        //            Console.WriteLine($"Wariant: {chosenModel} | Pos: ({transform.Position.X}, {transform.Position.Y}, {transform.Position.Z})");
        //        }
        //        else if (transform != null && prefab != null)
        //        {
        //            // Zagnieżdżony prefabrykat (np. pf_bones01.json) - ma identyczną strukturę PresetRoot/Entity
        //            Console.WriteLine($"Prefab: {prefab.Prefab} | Offset: ({transform.Position.X}, {transform.Position.Y}, {transform.Position.Z})");
        //        }
        //    }
        //}

        private void checkBox1_CheckedChanged(object sender, EventArgs e)
        {
            Context.CullInit(checkBox1.Checked);
            tglView1.Invalidate();
        }

        private void toolStripButton1_Click(object sender, EventArgs e)
        {
            Clock.Start();
        }

        private void toolStripButton2_Click(object sender, EventArgs e)
        {
            Clock.Stop();
        }

        private void Clock_Tick(object sender, EventArgs e)
        {
            var anim = Selected.Animations[animBox.SelectedIndex];
            anim.Animate();
            tglView1.Invalidate();
        }

        private void animBox_SelectedIndexChanged(object sender, EventArgs e)
        {

        }
    }
}
