using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using TGL;
using static Diablo3DEngine.TSceneParser;

namespace Diablo3DEngine
{
    public static class TStaticBatcher
    {
        private class BatchBucket
        {
            public TMaterial Material;
            public TObject3D BatchedObject;
            public TUvMap UvMap;
        }

        public static List<TObject3D> BuildBatchedScene(List<SceneInstance> instances)
        {
            var fbxCache = new Dictionary<string, TObject3Dfbx>(StringComparer.OrdinalIgnoreCase);
            var buckets = new Dictionary<string, BatchBucket>(StringComparer.OrdinalIgnoreCase);

            foreach (var inst in instances)
            {
                // 1. Wczytaj wzorzec FBX z dysku tylko raz
                if (!fbxCache.TryGetValue(inst.FbxFullPath, out var template))
                {
                    template = new TObject3Dfbx();
                    template.FilePath = Path.GetDirectoryName(inst.FbxFullPath) + "\\";
                    template = (TObject3Dfbx)template.LoadFromFile(inst.FbxFullPath);
                    if (template == null) continue;
                    fbxCache[inst.FbxFullPath] = template;
                }

                // 2. Zbuduj macierz świata dla tej instancji
                Matrix4x4 instWorld =
                    Matrix4x4.CreateScale(inst.Scale) *
                    Matrix4x4.CreateFromQuaternion(inst.Rotation) *
                    Matrix4x4.CreateTranslation(inst.Position);

                // 3. Rekurencyjnie scal wszystkie siatki z hierarchii modelu FBX
                CollectMeshesRecursive(template, instWorld, buckets);
            }

            var result = new List<TObject3D>();
            foreach (var bucket in buckets.Values)
            {
                result.Add(bucket.BatchedObject);
            }
            return result;
        }

        private static void CollectMeshesRecursive(
            TObject3D node,
            Matrix4x4 parentMatrix,
            Dictionary<string, BatchBucket> buckets)
        {
            // Uwzględnij lokalną transformację węzła wewnątrz samego FBX
            Matrix4x4 localMatrix =
                Matrix4x4.CreateScale(node.Scale) *
                Matrix4x4.CreateFromQuaternion(node.Rotation) *
                Matrix4x4.CreateTranslation(node.Origin);

            Matrix4x4 currentMatrix = localMatrix * parentMatrix;

            if (node.Faces != null && node.Faces.Count > 0)
            {
                if (node.Maps != null && node.Maps.Count > 0)
                {
                    foreach (var map in node.Maps)
                    {
                        var mat = map.Material ?? (node.Materials.Count > 0 ? node.Materials[0] : new TMaterial());
                        AppendFacesToBucket(map.Faces, mat, currentMatrix, buckets);
                    }
                }
                else
                {
                    var mat = node.Materials.Count > 0 ? node.Materials[0] : new TMaterial();
                    AppendFacesToBucket(node.Faces, mat, currentMatrix, buckets);
                }
            }

            if (node.Children != null)
            {
                foreach (var child in node.Children)
                {
                    CollectMeshesRecursive(child, currentMatrix, buckets);
                }
            }
        }

        private static void AppendFacesToBucket(
            List<TFace> faces,
            TMaterial sourceMat,
            Matrix4x4 worldMatrix,
            Dictionary<string, BatchBucket> buckets)
        {
            if (faces == null || faces.Count == 0)
                return;

            // Klucz grupowania: ścieżka tekstury dyfuzyjnej (lub kolor materiału, jeśli brak tekstury)
            string texKey = !string.IsNullOrEmpty(sourceMat?.DiffuseTexture?.Path)
                ? sourceMat.DiffuseTexture.Path
                : $"__notex_{sourceMat?.DiffuseTexture?.Color.ToArgb() ?? 0}";

            if (!buckets.TryGetValue(texKey, out var bucket))
            {
                var batchedObj = new TObject3D();
                batchedObj.Name = "Batch_" + Path.GetFileNameWithoutExtension(texKey);
                batchedObj.Materials.Add(sourceMat);

                var uvMap = new TUvMap();
                uvMap.Material = sourceMat;
                batchedObj.Maps.Add(uvMap);

                bucket = new BatchBucket
                {
                    Material = sourceMat,
                    BatchedObject = batchedObj,
                    UvMap = uvMap
                };
                buckets[texKey] = bucket;
            }

            var targetObj = bucket.BatchedObject;

            foreach (var srcFace in faces)
            {
                var newFace = new TFace();

                for (int i = 0; i < srcFace.Vertices.Count; i++)
                {
                    var srcVert = srcFace.Vertices[i];

                    var newVert = new TVertex();
                    newVert.Coords = Vector3.Transform(srcVert.Coords, worldMatrix);

                    var n = Vector3.TransformNormal(srcVert.Normal, worldMatrix);
                    newVert.Normal = n.LengthSquared() > 1e-6f ? Vector3.Normalize(n) : Vector3.UnitY;
                    newVert.Index = targetObj.Vertices.Count;

                    targetObj.Vertices.Add(newVert);
                    newFace.AddVertex(newVert);

                    if (srcFace.UV != null && i < srcFace.UV.Count)
                    {
                        newFace.UV.Add(srcFace.UV[i]);
                    }
                }
                targetObj.Faces.Add(newFace);
                bucket.UvMap.Faces.Add(newFace);
            }
        }
    }
}