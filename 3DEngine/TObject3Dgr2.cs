using Diablo3DEngine;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using static GrannyParser;

public unsafe class TObject3Dgr2 : TObject3D
{
    public string FilePath;
    //List<int> groupMaterialIndices = new List<int>();
    Dictionary<ulong, object> Connections = new Dictionary<ulong, object>();
    Dictionary<string, TMaterial.TTexture> TexturesConn = new Dictionary<string, TMaterial.TTexture>();

    private T GetOrCreate<T>(ulong offset, Func<T> factory) where T : class
    {
        if (Connections.TryGetValue(offset, out object existing) && existing is T typed)
            return typed;

        T created = factory();
        Connections[offset] = created;
        return created;
    }

    public override TObject3D LoadFromStream(Stream s)
    {
        byte[] fileData = new byte[s.Length];
        s.Read(fileData, 0, fileData.Length);

        byte[] memImage = GrannyParser.BuildMemoryImage(fileData);

        fixed (byte* pFile = fileData)
        fixed (byte* pMem = memImage)
        {
            GrannyFileHeader* header = (GrannyFileHeader*)pFile;
            GrannySectionHeader* sections = (GrannySectionHeader*)(pFile + 32 + header->SectionsOffset);

            // Wyliczamy absolutne offsety TypeSection i RootSection w połączonym buforze memImage
            ulong typeOffset = 0, rootOffset = 0, acc = 0;
            for (uint i = 0; i < header->SectionsCount; i++)
            {
                if (i == header->TypeSection) typeOffset = acc + header->TypeOffset;
                if (i == header->RootSection) rootOffset = acc + header->RootOffset;
                acc += sections[i].DecompressedSize;
            }

            var root = new GrannyNode(pMem, rootOffset, typeOffset);
            ExtractModels(root);
        }

        return this;
    }

    private void ExtractModels(GrannyNode root)
    {
        //var materials = root.FollowArray("Materials");
        //var textures = root.FollowArray("Textures");
        //ReadMaterials(root);
        var models = root.FollowArray("Models");
        foreach (var modelCursor in models)
        {
            string modelName = modelCursor.GetString("Name");
            var meshBindings = modelCursor.FollowArray("MeshBindings");

            foreach (var binding in meshBindings)
            {
                var meshNode = binding.FollowReference("Mesh");
                if (meshNode == null) continue;

                var meshObj = new TObject3D();
                meshObj.Name = meshNode.Value.GetString("Name");
                meshObj.Parent = this;
                meshObj.Maps = new List<TUvMap>();

                // 1. Sprawdzenie D2R VertexScale w ExtendedData
                float vertexScale = 1.0f;
                var extData = meshNode.Value.FollowReference("ExtendedData");
                if (extData != null)
                {
                    vertexScale = extData.Value.GetFloat("VertexScale", 1.0f);
                }

                // 2. Odczyt wierzchołków (PrimaryVertexData -> Vertices)
                var vertData = meshNode.Value.FollowReference("PrimaryVertexData");
                if (vertData == null) continue;

                var verticesCursors = vertData.Value.FollowArray("Vertices");
                var uvs = ReadVertices(verticesCursors, meshObj, vertexScale);

                // 3. Odczyt trójkątów i grup materiałów (PrimaryTopology)
                var topology = meshNode.Value.FollowReference("PrimaryTopology");
                if (topology == null) continue;
                var groupMaterialIndices = ReadTopology(topology.Value, meshObj, uvs);

                // 4. Odczyt materiałów i ścieżek do tekstur D2R
                ReadMaterials(meshNode.Value, meshObj, groupMaterialIndices);
            }
        }
    }

    private Vector2[] ReadVertices(GrannyNode[] vertices, TObject3D meshObj, float vertexScale)
    {
        if (vertices.Length == 0) return Array.Empty<Vector2>();

        var uvBuffer = new Vector2[vertices.Length];
        var sample = vertices[0];

        bool hasPos = sample.TryGetField("Position", out ulong posRel, out var posDef);
        bool hasUv0 = sample.TryGetField("TextureCoordinates0", out ulong uvRel, out var uvDef) ||
                      sample.TryGetField("TextureCoord0", out uvRel, out uvDef);
        bool hasNormal = sample.TryGetField("Normal", out ulong normRel, out var normDef);
        bool hasQTangent = sample.TryGetField("QTangent", out ulong qtanRel, out _);

        ulong posOfs = posRel - sample.Offset;
        ulong uvOfs = uvRel - sample.Offset;
        ulong normOfs = normRel - sample.Offset;
        ulong qtanOfs = qtanRel - sample.Offset;


        for (int i = 0; i < vertices.Length; i++)
        {
            byte* vPtr = vertices[i].BaseMem + vertices[i].Offset;
            var v = new TVertex { Index = i };

            if (hasPos)
            {
                if (posDef.Type == (uint)GrannyParser.MemberType.Real32)
                {
                    float* p = (float*)(vPtr + posOfs);
                    v.Coords = new Vector3(p[0], p[1], p[2]) * vertexScale;
                }
                else if (posDef.Type == (uint)GrannyParser.MemberType.Int16 ||
                         posDef.Type == (uint)GrannyParser.MemberType.BinormalInt16)
                {
                    short* p = (short*)(vPtr + posOfs);
                    const float norm16 = 1.0f / 32767.0f;
                    v.Coords = new Vector3(p[0] * norm16, p[1] * norm16, p[2] * norm16) * vertexScale;
                }
            }

            // Zapisujemy UV do tymczasowej tablicy indeksowanej numerem wierzchołka
            if (hasUv0)
            {
                if (uvDef.Type == (uint)GrannyParser.MemberType.Real32)
                {
                    float* uv = (float*)(vPtr + uvOfs);
                    uvBuffer[i] = new Vector2(uv[0], uv[1]);
                }
                else if (uvDef.Type == (uint)GrannyParser.MemberType.Real16)
                {
                    ushort* uv = (ushort*)(vPtr + uvOfs);
                    uvBuffer[i] = new Vector2(
                        (float)BitConverter.UInt16BitsToHalf(uv[0]),
                        (float)BitConverter.UInt16BitsToHalf(uv[1]));
                }
            }

            if (hasQTangent)
            {
                short* qt = (short*)(vPtr + qtanOfs);
                const float qScale = 0.000030518044f;
                var q = new Quaternion(qt[0] * qScale, qt[1] * qScale, qt[2] * qScale, qt[3] * qScale);
                var mat = Matrix4x4.CreateFromQuaternion(q);
                Vector3 normal = new Vector3(mat.M31, mat.M32, mat.M33);
                if (q.W < 0) normal = -normal;
                v.Normal = Vector3.Normalize(normal);
            }
            else if (hasNormal)
            {
                if (normDef.Type == (uint)GrannyParser.MemberType.Real32)
                {
                    float* n = (float*)(vPtr + normOfs);
                    v.Normal = new Vector3(n[0], n[1], n[2]);
                }
                else if (normDef.Type == (uint)GrannyParser.MemberType.Int8 ||
                         normDef.Type == (uint)GrannyParser.MemberType.BinormalInt8)
                {
                    sbyte* n = (sbyte*)(vPtr + normOfs);
                    const float norm8 = 1.0f / 127.0f;
                    var vec = new Vector3(n[0] * norm8, n[1] * norm8, n[2] * norm8);
                    v.Normal = vec.LengthSquared() > 0 ? Vector3.Normalize(vec) : Vector3.UnitY;
                }
            }

            meshObj.Vertices.Add(v);
        }

        //System.Diagnostics.Debug.WriteLine("=== Struktura wierzchołka ===");
        //int totalVertexBytes = 0;
        //foreach (var m in sample.Members)
        //{
        //    int sz = GrannyNode.GetMemberSize(sample.BaseMem, m.Def);
        //    System.Diagnostics.Debug.WriteLine($"  +{totalVertexBytes:D2}B | {m.Name} (Type={m.Def.Type}, ArraySize={m.Def.ArraySize}, Size={sz}B)");
        //    totalVertexBytes += sz;
        //}
        //System.Diagnostics.Debug.WriteLine($"Całkowity rozmiar wierzchołka: {totalVertexBytes}B");

        //for (int k = 0; k < 5 && k < uvBuffer.Length; k++)
        //    System.Diagnostics.Debug.WriteLine($"  UV[{k}] = ({uvBuffer[k].X:F4}, {uvBuffer[k].Y:F4})");

        return uvBuffer;
    }

    private List<int> ReadTopology(GrannyNode topology, TObject3D meshObj, Vector2[] uvBuffer)
    {
        if (meshObj.Vertices.Count == 0) return null;

        int[] indices = null;
        if (topology.TryGetField("Indices16", out ulong idx16Ofs, out _))
        {
            uint count = *(uint*)(topology.BaseMem + idx16Ofs);
            ulong ptr = *(ulong*)(topology.BaseMem + idx16Ofs + 4);
            if (count > 0 && ptr != 0)
            {
                indices = new int[count];
                ushort* pIdx = (ushort*)(topology.BaseMem + ptr);
                for (int i = 0; i < count; i++) indices[i] = pIdx[i];
            }
        }
        if (indices == null && topology.TryGetField("Indices", out ulong idx32Ofs, out _))
        {
            uint count = *(uint*)(topology.BaseMem + idx32Ofs);
            ulong ptr = *(ulong*)(topology.BaseMem + idx32Ofs + 4);
            if (count > 0 && ptr != 0)
            {
                indices = new int[count];
                int* pIdx = (int*)(topology.BaseMem + ptr);
                for (int i = 0; i < count; i++) indices[i] = pIdx[i];
            }
        }

        if (indices == null) return null;

        // Sortujemy grupy rosnąco po TriFirst i pomijamy duplikaty
        var groups = topology.FollowArray("Groups")
            .OrderBy(g => g.GetInt("TriFirst"))
            .ToArray();
        var groupMaterialIndices = new List<int>();
        int prevTriFirst = -1;
        foreach (var grp in groups)
        {
            int triFirst = grp.GetInt("TriFirst");
            int triCount = grp.GetInt("TriCount");
            int matIdx = grp.GetInt("MaterialIndex"); // <--- KLUCZOWE POLE Z GR2!

            if (triFirst == prevTriFirst) continue; // Pomijamy zduplikowane grupy D2R
            prevTriFirst = triFirst;

            var uvMap = new TUvMap();
            meshObj.Maps.Add(uvMap);
            groupMaterialIndices.Add(matIdx);

            for (int t = 0; t < triCount; t++)
            {
                int baseIdx = (triFirst + t) * 3;
                if (baseIdx + 2 >= indices.Length) break;

                var face = new TFace();
                for (int k = 0; k < 3; k++)
                {
                    int vertIdx = indices[baseIdx + k];
                    face.AddVertex(meshObj.Vertices[vertIdx]);
                    if (uvBuffer.Length > 0)
                        face.UV.Add(uvBuffer[vertIdx]);
                }

                meshObj.Faces.Add(face);
                uvMap.Faces.Add(face);
            }
        }
        return groupMaterialIndices;
    }

    private void ReadMaterials(GrannyNode meshNode, TObject3D meshObj, List<int> groupMaterialIndices)
    {
        var matBindings = meshNode.FollowArray("MaterialBindings");
        for (int i = 0; i < matBindings.Length; i++)
        {
            var matNode = matBindings[i].FollowReference("Material");
            if (matNode == null) continue;

            ulong matOffset = matNode.Value.Offset;

            // Sprawdzamy, czy ten konkretny materiał (pod tym adresem w GR2) był już wczytany!
            Connections.TryGetValue(matOffset, out object matObj);
            var mat = matObj as TMaterial;
            if (mat == null)
            {
                mat = new TMaterial() { Name = matNode.Value.GetString("Name") };
                var maps = matNode.Value.FollowArray("Maps");
                ExtractMaterialMaps(maps, mat);
                Connections[matOffset] = mat;
                Materials.Add(mat);

                var matExt = matNode.Value.FollowReference("ExtendedData");
                if (matExt != null)
                {
                    string technique = matExt.Value.GetString("technique");
                    int thresholdEnabled = matExt.Value.GetInt("PrimaryAlphaThresholdEnabled", 0);
                    float thresholdVal = matExt.Value.GetFloat("PrimaryAlphaThreshold", 0.5f);

                    if (technique == "StandardHair" || technique.Contains("AlphaBlend", StringComparison.OrdinalIgnoreCase))
                    {
                        // Prawdziwa półprzezroczystość (futro wilka, włosy, duchy) -> etap WOIT
                        mat.IsOpaque = false;
                    }
                    else if (thresholdEnabled == 1)
                    {
                        mat.AlphaThreshold = thresholdVal;
                    }
                }
            }

            // Sub-mesh dostaje referencję do współdzielonego obiektu TMaterial
            meshObj.Materials.Add(mat);
        }

        // Przypisanie materiałów do TUvMap
        for (int i = 0; i < meshObj.Maps.Count; i++)
        {
            int matIdx = (i < groupMaterialIndices.Count) ? groupMaterialIndices[i] : i;

            if (matIdx >= 0 && matIdx < meshObj.Materials.Count)
                meshObj.Maps[i].Material = meshObj.Materials[matIdx];
            else if (meshObj.Materials.Count > 0)
                meshObj.Maps[i].Material = meshObj.Materials[0];
        }
    }

    private void ExtractMaterialMaps(GrannyNode[] maps, TMaterial mat)
    {
        foreach (var mapEntry in maps)
        {
            //string usage = mapEntry.GetString("Usage");
            var texMap = mapEntry.FollowReference("Map");
            if (texMap == null) continue;
            var texNode = texMap.Value.FollowReference("Texture");
            if (texNode == null) continue;
            string rawPath = texNode.Value.GetString("FromFileName");
            string baseName = Path.GetFileNameWithoutExtension(rawPath);
            int idx = baseName.LastIndexOf('_');
            string suffix = baseName.Substring(idx + 1).ToLowerInvariant();
            int texIdx = -1;
            if (suffix == "alb")
                texIdx = 0;
            else if (suffix == "nrm")
                texIdx = 1;
            else if (suffix == "orm")
                texIdx = 2;
            else if (suffix == "flow")
                texIdx = 3;
            else if (suffix == "hdr")
                texIdx = 4;
            if (texIdx < 0) continue;
            TexturesConn.TryGetValue(baseName, out TMaterial.TTexture texture);
            if (texture != null)
                mat.Textures[texIdx] = texture;
            else
            {
                texture = mat.Textures[texIdx];
                texture.Path = ResolveTexturePath(baseName);
                TexturesConn.Add(baseName, texture);
            }

            // 2. Rekurencja: w D2R węzeł Map często zawiera pod-tablicę Maps!
            //var subMaps = texMap.Value.FollowArray("Maps");
            //if (subMaps.Length > 0)
            //{
            //    ExtractMaterialMaps(subMaps, mat);
            //}
        }
    }
    private string ResolveTexturePath(string baseName)
    {
        string dir = File.Exists(FilePath) ? Path.GetDirectoryName(FilePath) : FilePath;

        // 1. Szukaj obok modelu (w dir) oraz we wszystkich podfolderach (np. textures)
        var match = Directory.GetFiles(dir, baseName + ".jpg", SearchOption.AllDirectories).FirstOrDefault();
        if (match != null)
            return match; // Zwróci pełną ścieżkę, np. "C:\Modele\Wilk\spiritwolf_body_alb.jpg"

        return Path.Combine(dir, baseName + ".jpg");
    }

    //private string ResolveTexturePath(string baseName)
    //{
    //    //string baseName = Path.GetFileNameWithoutExtension(rawGrannyPath);
    //    var path = FilePath + "texturesPack\\";
    //    // Jeśli masz już rozpakowane tekstury (.png / .jpg / .dds / .texture) w FilePath (tak jak w TObject3Dfbx):
    //    if (!string.IsNullOrEmpty(path) && Directory.Exists(path))
    //    {
    //        var fileName = Path.GetFileNameWithoutExtension(baseName);
    //        var match = Directory.GetFiles(path, baseName + ".jpg").FirstOrDefault();
    //        if (match != null)
    //            return match;
    //    }

    //    // W przeciwnym razie zwracamy oryginalną ścieżkę z pliku GR2 (np. ...\frogdemon_alb.texture)
    //    return baseName;
    //}
}