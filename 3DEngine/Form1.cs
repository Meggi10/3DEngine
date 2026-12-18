using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Diagnostics;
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
        private string _fbxRootDir;
        TScene Scene = new TScene();
        TObject3D Selected;
        Point StartPos;
        TGLContext Context = new TGLContext();
        TLight Light = new TLight();
        TCamera Camera;
        bool Dragging;
        Quaternion Rotation;
        float Speed;

        public Form1()
        {
            InitializeComponent();
            Scene.Root.Rotation = TObject3Dfbx.CreateQuaternionFromPitchYawRoll(new Vector3(0, 90, 0));
            var cube = TObject3D.CreateCube();
            cube.Scale = new Vector3(0.5f, 0.5f, 0.5f);
            cube.Parent = Scene.Root;
            tglView1.Context.Camera.Parent = Scene.Root;
            Selected = cube;
            tglView1.MouseWheel += TglView1_MouseWheel;
            Light.Origin = new Vector3(0, 0, -1);
            Light.IsDirectional = true;
            Light.Parent = Scene.Root;
            Camera = tglView1.Context.Camera;
            Camera.IsPerspective = true;
        }

        private void TglView1_MouseWheel(object sender, MouseEventArgs e)
        {
            if (e.Delta > 0)
                Speed -= 0.01f;
            //Selected.Scale *= 1.1f;
            else
                Speed += 0.01f;
                //Selected.Scale *= 0.9f;
            tglView1.Invalidate();
        }

        private void tglView1_MouseDown(object sender, MouseEventArgs e)
        {
            StartPos = e.Location;
            Dragging = true;
        }

        private void tglView1_MouseMove(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                var rotX = (float)Math.PI * (e.Y - StartPos.Y) / tglView1.Height;
                var rotY = (float)Math.PI * (e.X - StartPos.X) / tglView1.Width;
                if (rotX == 0 && rotY == 0)
                    return;
                var sensitivity = 1f;
                var yaw = -rotY * sensitivity;
                var pitch = -rotX * sensitivity;
                var qYaw = Quaternion.CreateFromAxisAngle(new Vector3(0, 1, 0), yaw);
                var qPitch = Quaternion.CreateFromAxisAngle(Camera.VersorX, pitch);
                Camera.Rotation = qYaw * Camera.Rotation * qPitch;
                Quaternion.Normalize(Camera.Rotation);
                //var axis = new Vector3(rotX, rotY, 0);
                ////axis = axis / axis.Length();
                //var len = axis.Length();
                ////Selected.Transform = TAffine.RotationY(rotY) * TAffine.RotationX(rotX) * Selected.Transform;
                //Rotation = Quaternion.CreateFromAxisAngle(axis / axis.Length(), axis.Length());
                ////var rot = Quaternion.CreateFromAxisAngle(axis, (float)Math.PI / 180);
                //Camera.Rotation = Rotation * Camera.Rotation;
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
                    //obj.Scale *= new Vector3(0.4f, 0.4f, 0.4f);
                    obj.Origin = new Vector3();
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
                    string jsonFullPath = openFileDialog1.FileName;
                    string dataParentDir = FindDataParentDir(jsonFullPath);

                    // Jeśli folder FBX nie został jeszcze wskazany (lub chcesz wybrać inny przytrzymując Shift)
                    if (string.IsNullOrEmpty(_fbxRootDir) || ModifierKeys.HasFlag(Keys.Shift))
                    {
                        using var fbd = new FolderBrowserDialog();
                        fbd.Description = "Wybierz folder zawierający wyeksportowane pliki .fbx";
                        if (fbd.ShowDialog() != DialogResult.OK)
                            return;

                        _fbxRootDir = fbd.SelectedPath;
                    }

                    var parser = new TSceneParser();
                    var instances = parser.LoadD2RPreset(jsonFullPath, _fbxRootDir, dataParentDir);

                    Scene.Root.Children.Clear();

                    var levelRoot = new TObject3D();
                    levelRoot.Scale = new Vector3(0.02f, 0.02f, 0.02f);
                    if (!Scene.Root.Children.Contains(levelRoot))
                        Scene.Root.Children.Add(levelRoot);
                    levelRoot.Parent = Scene.Root;
                    Selected = levelRoot;

                    // Static Mesh Batching: wczytuje każdy FBX tylko raz i scala wszystkie 247 instancji według materiałów
                    var batchedMeshes = TStaticBatcher.BuildBatchedScene(instances);
                    batchedMeshes[0].Scale *= 3.5f;
                    foreach (var batch in batchedMeshes)
                    {
                        batch.Parent = levelRoot;
                        if (!levelRoot.Children.Contains(batch))
                            levelRoot.Children.Add(batch);
                    }
                }

                //else if (ext == ".json")
                //{
                //    var parser = new TSceneParser();
                //    parser.LoadD2RPreset(openFileDialog1.FileName);
                //}
                //LoadScene(openFileDialog1.FileName);
                tglView1.Invalidate();
            }
        }

        private TObject3D CloneObject3D(TObject3D source)
        {
            var copy = new TObject3D();
            copy.Name = source.Name;
            copy.Origin = source.Origin;
            copy.Rotation = source.Rotation;
            copy.EulerAngles = source.EulerAngles;
            copy.Scale = source.Scale;
            copy.Vertices = source.Vertices;
            copy.Faces = source.Faces;
            copy.Maps = source.Maps;
            copy.Materials = source.Materials;

            foreach (var child in source.Children)
            {
                var childCopy = CloneObject3D(child);
                childCopy.Parent = copy;
            }
            return copy;
        }

        private void CloneMeshHierarchy(TObject3D source, TObject3D targetParent)
        {
            foreach (var child in source.Children)
            {
                var copy = new TObject3D();
                copy.Name = child.Name;
                copy.Origin = child.Origin;
                copy.Rotation = child.Rotation;
                copy.Scale = child.Scale;

                // Współdzielimy gotowe bufory geometrii i materiałów (zero narzutu RAM/VRAM!)
                copy.Vertices = child.Vertices;
                copy.Faces = child.Faces;
                copy.Maps = child.Maps;
                copy.Materials = child.Materials;
                copy.Parent = targetParent;

                if (child.Children.Count > 0)
                    CloneMeshHierarchy(child, copy);
            }
        }

        private string FindDataParentDir(string filePath)
        {
            string dir = Path.GetDirectoryName(filePath);
            while (!string.IsNullOrEmpty(dir))
            {
                if (string.Equals(Path.GetFileName(dir), "data", StringComparison.OrdinalIgnoreCase))
                {
                    string parent = Path.GetDirectoryName(dir);
                    if (!string.IsNullOrEmpty(parent) &&
                        string.Equals(Path.GetFileName(parent), "data", StringComparison.OrdinalIgnoreCase))
                    {
                        return parent;
                    }
                    return parent;
                }
                dir = Path.GetDirectoryName(dir);
            }
            return Path.GetDirectoryName(filePath);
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
            if (Selected.Animation != null)
                Selected.Animation.Enabled = true;
        }

        private void toolStripButton2_Click(object sender, EventArgs e)
        {
            if (Selected.Animation != null)
                Selected.Animation.Enabled = false;
        }

        private void Clock_Tick(object sender, EventArgs e)
        {
            //var anim = Selected.Animations[animBox.SelectedIndex];
            if (Dragging)
            {
                //Camera.Rotation = Rotation * Camera.Rotation;
                //Selected.Rotation = Rotation * Selected.Rotation;
                Camera.MoveZ(Speed);
                tglView1.Invalidate();
            }
            if (Selected.Animation != null)
            {
                Selected.Animation.Animate();
                tglView1.Invalidate();
            }
        }

        private void animBox_SelectedIndexChanged(object sender, EventArgs e)
        {
            Selected.Animation = Selected.Animations[animBox.SelectedIndex];
        }

        private void button3_Click(object sender, EventArgs e)
        {
            if (folderBrowserDialog1.ShowDialog() == DialogResult.OK)
            {
                var srcDir = folderBrowserDialog1.SelectedPath;
                var dstDir = dstDirBox.Text;
                var converter = new D2RMaterialPacker();
                converter.InputPath = srcDir;
                converter.OutputPath = dstDir;
                converter.Pack();
            }
        }

        private void button4_Click(object sender, EventArgs e)
        {
            if (folderBrowserDialog1.ShowDialog() == DialogResult.OK)
            {
                dstDirBox.Text = folderBrowserDialog1.SelectedPath;
            }
        }

        private void folderBrowserDialog1_HelpRequest(object sender, EventArgs e)
        {

        }

        private void tglView1_MouseUp(object sender, MouseEventArgs e)
        {
            Dragging = false;
            Speed = 0;
        }
    }
}
