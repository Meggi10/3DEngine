using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace Diablo3DEngine
{
    public class TSceneParser
    {
        public class SceneInstance
        {
            public string EntityName { get; set; }
            public string FbxFullPath { get; set; }
            public Vector3 Position { get; set; }
            public Quaternion Rotation { get; set; }
            public Vector3 Scale { get; set; }
        }

        private string _fbxRootDir;
        private string _jsonRootDir;
        private readonly List<SceneInstance> _instances = new();
        private readonly Random _rng = new(1337);

        public List<SceneInstance> LoadD2RPreset(string jsonPath, string fbxRootDir, string jsonRootDir)
        {
            _fbxRootDir = fbxRootDir;
            _jsonRootDir = jsonRootDir;
            _instances.Clear();

            LoadJsonRecursive(jsonPath, Matrix4x4.Identity);
            return _instances;
        }

        private void LoadJsonRecursive(string jsonPath, Matrix4x4 parentWorldMatrix)
        {
            if (!File.Exists(jsonPath))
            {
                Debug.WriteLine($"[WARN] Brak pliku JSON: {jsonPath}");
                return;
            }

            string jsonText = File.ReadAllText(jsonPath);
            using var doc = JsonDocument.Parse(jsonText);
            var root = doc.RootElement;

            // 1. Wczytanie głównego terenu (jeśli istnieje w pliku)
            if (root.TryGetProperty("terrain", out var terrainElem))
            {
                ProcessEntity(terrainElem, parentWorldMatrix);
            }

            // 2. Wczytanie wszystkich encji sceny (oraz prefabów)
            if (root.TryGetProperty("entities", out var entitiesElem))
            {
                foreach (var entityElem in entitiesElem.EnumerateArray())
                {
                    ProcessEntity(entityElem, parentWorldMatrix);
                }
            }
        }

        private void ProcessEntity(JsonElement entityElem, Matrix4x4 parentWorldMatrix)
        {
            if (!entityElem.TryGetProperty("components", out var compsElem))
                return;
            string entityName = entityElem.TryGetProperty("name", out var nameProp)
                ? nameProp.GetString()
                : "unnamed";
            Vector3 position = Vector3.Zero;
            Quaternion orientation = Quaternion.Identity;
            Vector3 scale = Vector3.One;
            bool hasTransform = false;
            string modelPath = null;
            string prefabPath = null;
            foreach (var comp in compsElem.EnumerateArray())
            {
                if (!comp.TryGetProperty("type", out var typeProp))
                    continue;
                string type = typeProp.GetString();
                switch (type)
                {
                    case "TransformDefinitionComponent":
                        position = ReadVec3(comp, "position", Vector3.Zero);
                        orientation = ReadQuat(comp, "orientation");
                        scale = ReadVec3(comp, "scale", Vector3.One);
                        hasTransform = true;
                        break;
                    case "TransformVariationDefinitionComponent":
                        position = ReadVec3(comp, "position", Vector3.Zero);
                        Vector3 minRot = ReadVec3(comp, "minRotation", Vector3.Zero);
                        Vector3 maxRot = ReadVec3(comp, "maxRotation", Vector3.Zero);
                        Vector3 minScale = ReadVec3(comp, "minScale", Vector3.One);
                        Vector3 maxScale = ReadVec3(comp, "maxScale", Vector3.One);
                        Vector3 rotDeg = LerpVec3(minRot, maxRot, (float)_rng.NextDouble());
                        orientation = Quaternion.CreateFromYawPitchRoll(
                            MathF.PI / 180f * rotDeg.Y,
                            MathF.PI / 180f * rotDeg.X,
                            MathF.PI / 180f * rotDeg.Z);
                        scale = LerpVec3(minScale, maxScale, (float)_rng.NextDouble());
                        hasTransform = true;
                        break;
                    case "ModelDefinitionComponent":
                        if (comp.TryGetProperty("filename", out var fnProp))
                            modelPath = fnProp.GetString();
                        break;
                    case "ModelVariationDefinitionComponent":
                        if (comp.TryGetProperty("variations", out var varsProp) && varsProp.GetArrayLength() > 0)
                        {
                            int idx = _rng.Next(varsProp.GetArrayLength());
                            if (varsProp[idx].TryGetProperty("filename", out var varFnProp))
                                modelPath = varFnProp.GetString();
                        }
                        break;
                    case "PrefabPlacementDefinitionComponent":
                        if (comp.TryGetProperty("prefab", out var prefabProp))
                            prefabPath = prefabProp.GetString();
                        break;
                }
            }

            if (!hasTransform)
                return;

            // Lokalna macierz encji * macierz rodzica (dla zagnieżdżonych prefabów)
            Matrix4x4 localMatrix =
                Matrix4x4.CreateScale(scale) *
                Matrix4x4.CreateFromQuaternion(orientation) *
                Matrix4x4.CreateTranslation(position);

            Matrix4x4 worldMatrix = localMatrix * parentWorldMatrix;

            if (!string.IsNullOrEmpty(modelPath))
            {
                string resolvedFbx = ResolveFbxPath(modelPath);
                if (!string.IsNullOrEmpty(resolvedFbx))
                {
                    Matrix4x4.Decompose(worldMatrix, out Vector3 worldScale, out Quaternion worldRot, out Vector3 worldPos);

                    _instances.Add(new SceneInstance
                    {
                        EntityName = entityName,
                        FbxFullPath = resolvedFbx,
                        Position = worldPos,
                        Rotation = worldRot,
                        Scale = worldScale
                    });
                }
                else
                {
                    Debug.WriteLine($"[MISSING FBX] {modelPath}");
                }
            }
            else if (!string.IsNullOrEmpty(prefabPath))
            {
                string fullPrefabJson = Path.Combine(_jsonRootDir, prefabPath.Replace('/', Path.DirectorySeparatorChar));
                LoadJsonRecursive(fullPrefabJson, worldMatrix);
            }
        }
        private string ResolveFbxPath(string d2rModelRelPath)
        {
            string relFbx = Path.ChangeExtension(d2rModelRelPath.Replace('/', Path.DirectorySeparatorChar), ".fbx");

            // 1. Sprawdź pełną ścieżkę relatywną (np. _fbxRootDir\data\hd\...\columns01.fbx)
            string fullNestedPath = Path.Combine(_fbxRootDir, relFbx);
            if (File.Exists(fullNestedPath))
                return fullNestedPath;

            // 2. Sprawdź płaski folder testowy (np. _fbxRootDir\columns01.fbx)
            string flatFileName = Path.GetFileName(relFbx);
            string fullFlatPath = Path.Combine(_fbxRootDir, flatFileName);
            if (File.Exists(fullFlatPath))
                return fullFlatPath;

            // 3. Fallback dla terenu (gdy w JSON jest terrain.model, a plik to terrain_lod0.fbx)
            if (flatFileName.Equals("terrain.fbx", StringComparison.OrdinalIgnoreCase))
            {
                string lod0Nested = Path.Combine(Path.GetDirectoryName(fullNestedPath) ?? "", "terrain_lod0.fbx");
                if (File.Exists(lod0Nested))
                    return lod0Nested;

                string lod0Flat = Path.Combine(_fbxRootDir, "terrain_lod0.fbx");
                if (File.Exists(lod0Flat))
                    return lod0Flat;
            }

            return null;
        }

        private Vector3 LerpVec3(Vector3 a, Vector3 b, float t) => a + (b - a) * t;
        private Vector3 ReadVec3(JsonElement parent, string propName, Vector3 defaultValue)
        {
            if (!parent.TryGetProperty(propName, out var vecElem))
                return defaultValue;

            float x = vecElem.TryGetProperty("x", out var xp) ? xp.GetSingle() : defaultValue.X;
            float y = vecElem.TryGetProperty("y", out var yp) ? yp.GetSingle() : defaultValue.Y;
            float z = vecElem.TryGetProperty("z", out var zp) ? zp.GetSingle() : defaultValue.Z;
            return new Vector3(x, y, z);
        }

        private Quaternion ReadQuat(JsonElement parent, string propName)
        {
            if (!parent.TryGetProperty(propName, out var qElem))
                return Quaternion.Identity;

            float x = qElem.TryGetProperty("x", out var xp) ? xp.GetSingle() : 0f;
            float y = qElem.TryGetProperty("y", out var yp) ? yp.GetSingle() : 0f;
            float z = qElem.TryGetProperty("z", out var zp) ? zp.GetSingle() : 0f;
            float w = qElem.TryGetProperty("w", out var wp) ? wp.GetSingle() : 1f;
            return new Quaternion(x, y, z, w);
        }

        //public void LoadD2RPreset(string jsonPath)
        //{
        //    string jsonText = File.ReadAllText(jsonPath);
        //    using var doc = JsonDocument.Parse(jsonText);
        //    var root = doc.RootElement;

        //    // 1. Wczytanie głównego terenu (jeśli istnieje w pliku)
        //    if (root.TryGetProperty("terrain", out var terrainElem))
        //    {
        //        ProcessEntity(terrainElem);
        //    }

        //    // 2. Wczytanie wszystkich encji sceny
        //    if (root.TryGetProperty("entities", out var entitiesElem))
        //    {
        //        foreach (var entityElem in entitiesElem.EnumerateArray())
        //        {
        //            ProcessEntity(entityElem);
        //        }
        //    }
        //}

        //private void ProcessEntity(JsonElement entityElem)
        //{
        //    if (!entityElem.TryGetProperty("components", out var compsElem))
        //        return;

        //    Vector3 position = Vector3.Zero;
        //    Quaternion orientation = Quaternion.Identity;
        //    Vector3 scale = Vector3.One;
        //    bool hasTransform = false;

        //    string modelPath = null;
        //    string prefabPath = null;

        //    foreach (var comp in compsElem.EnumerateArray())
        //    {
        //        if (!comp.TryGetProperty("type", out var typeProp))
        //            continue;

        //        string type = typeProp.GetString();

        //        switch (type)
        //        {
        //            case "TransformDefinitionComponent":
        //                position = ReadVec3(comp, "position", Vector3.Zero);
        //                orientation = ReadQuat(comp, "orientation");
        //                scale = ReadVec3(comp, "scale", Vector3.One);
        //                hasTransform = true;
        //                break;

        //            case "TransformVariationDefinitionComponent":
        //                // Losowe rekwizyty: pobieramy bazową pozycję (rotację/skalę można wylosować z min/max)
        //                position = ReadVec3(comp, "position", Vector3.Zero);
        //                hasTransform = true;
        //                break;

        //            case "ModelDefinitionComponent":
        //                if (comp.TryGetProperty("filename", out var fnProp))
        //                    modelPath = fnProp.GetString();
        //                break;

        //            case "ModelVariationDefinitionComponent":
        //                // Pobieramy pierwszy wariant z tablicy (lub można losować wg pola "weight")
        //                if (comp.TryGetProperty("variations", out var varsProp) && varsProp.GetArrayLength() > 0)
        //                {
        //                    if (varsProp[0].TryGetProperty("filename", out var varFnProp))
        //                        modelPath = varFnProp.GetString();
        //                }
        //                break;

        //            case "PrefabPlacementDefinitionComponent":
        //                if (comp.TryGetProperty("prefab", out var prefabProp))
        //                    prefabPath = prefabProp.GetString();
        //                break;
        //        }
        //    }

        //    if (!hasTransform)
        //        return;

        //    // Zbudowanie gotowej macierzy świata dla OpenGL (System.Numerics)
        //    Matrix4x4 worldMatrix =
        //        Matrix4x4.CreateScale(scale) *
        //        Matrix4x4.CreateFromQuaternion(orientation) *
        //        Matrix4x4.CreateTranslation(position);

        //    if (!string.IsNullOrEmpty(modelPath))
        //    {
        //        // TODO: Dodaj model do sceny w swoim silniku OpenGL
        //        Console.WriteLine($"[MODEL] {modelPath} | Pos: {position}");
        //    }
        //    else if (!string.IsNullOrEmpty(prefabPath))
        //    {
        //        // TODO: Wczytaj rekurencyjnie plik prefabPath i przemnóż jego macierze przez worldMatrix
        //        Console.WriteLine($"[PREFAB] {prefabPath} | Pos: {position}");
        //    }
        //}

        //private Vector3 ReadVec3(JsonElement parent, string propName, Vector3 defaultValue)
        //{
        //    if (!parent.TryGetProperty(propName, out var vecElem))
        //        return defaultValue;

        //    float x = vecElem.TryGetProperty("x", out var xp) ? xp.GetSingle() : defaultValue.X;
        //    float y = vecElem.TryGetProperty("y", out var yp) ? yp.GetSingle() : defaultValue.Y;
        //    float z = vecElem.TryGetProperty("z", out var zp) ? zp.GetSingle() : defaultValue.Z;
        //    return new Vector3(x, y, z);
        //}

        //private Quaternion ReadQuat(JsonElement parent, string propName)
        //{
        //    if (!parent.TryGetProperty(propName, out var qElem))
        //        return Quaternion.Identity;

        //    float x = qElem.TryGetProperty("x", out var xp) ? xp.GetSingle() : 0f;
        //    float y = qElem.TryGetProperty("y", out var yp) ? yp.GetSingle() : 0f;
        //    float z = qElem.TryGetProperty("z", out var zp) ? zp.GetSingle() : 0f;
        //    float w = qElem.TryGetProperty("w", out var wp) ? wp.GetSingle() : 1f;
        //    return new Quaternion(x, y, z, w);
        //}

        //............................................................................

        //public class PresetRoot
        //{
        //    [JsonPropertyName("type")]
        //    public string Type { get; set; }

        //    [JsonPropertyName("name")]
        //    public string Name { get; set; }

        //    [JsonPropertyName("dependencies")]
        //    public Dependencies Dependencies { get; set; }

        //    [JsonPropertyName("entities")]
        //    public List<Entity> Entities { get; set; } = new();

        //    [JsonPropertyName("terrain")]
        //    public Entity Terrain { get; set; }

        //    [JsonPropertyName("biomeFilename")]
        //    public string BiomeFilename { get; set; }
        //}

        //public class Dependencies
        //{
        //    [JsonPropertyName("particles")]
        //    public List<AssetPath> Particles { get; set; } = new();

        //    [JsonPropertyName("models")]
        //    public List<AssetPath> Models { get; set; } = new();

        //    [JsonPropertyName("textures")]
        //    public List<AssetPath> Textures { get; set; } = new();

        //    [JsonPropertyName("physics")]
        //    public List<AssetPath> Physics { get; set; } = new();

        //    [JsonPropertyName("json")]
        //    public List<AssetPath> Json { get; set; } = new();
        //}

        //public class AssetPath
        //{
        //    [JsonPropertyName("path")]
        //    public string Path { get; set; }
        //}

        //public class Entity
        //{
        //    [JsonPropertyName("type")]
        //    public string Type { get; set; }

        //    [JsonPropertyName("name")]
        //    public string Name { get; set; }

        //    [JsonPropertyName("id")]
        //    public long Id { get; set; }

        //    [JsonPropertyName("components")]
        //    public List<ComponentBase> Components { get; set; } = new();
        //}

        //// --- PODSTAWOWE TYPY MATEMATYCZNE ---

        //public struct Vec3
        //{
        //    [JsonPropertyName("x")] public float X { get; set; }
        //    [JsonPropertyName("y")] public float Y { get; set; }
        //    [JsonPropertyName("z")] public float Z { get; set; }
        //}

        //public struct Quat
        //{
        //    [JsonPropertyName("x")] public float X { get; set; }
        //    [JsonPropertyName("y")] public float Y { get; set; }
        //    [JsonPropertyName("z")] public float Z { get; set; }
        //    [JsonPropertyName("w")] public float W { get; set; }
        //}

        //// --- KOMPONENTY POLIMORFICZNE ---

        //[JsonPolymorphic(TypeDiscriminatorPropertyName = "type", UnknownDerivedTypeHandling = JsonUnknownDerivedTypeHandling.FallBackToBaseType)]
        //[JsonDerivedType(typeof(TransformDefinitionComponent), "TransformDefinitionComponent")]
        //[JsonDerivedType(typeof(TransformVariationDefinitionComponent), "TransformVariationDefinitionComponent")]
        //[JsonDerivedType(typeof(ModelDefinitionComponent), "ModelDefinitionComponent")]
        //[JsonDerivedType(typeof(ModelVariationDefinitionComponent), "ModelVariationDefinitionComponent")]
        //[JsonDerivedType(typeof(PrefabPlacementDefinitionComponent), "PrefabPlacementDefinitionComponent")]
        //[JsonDerivedType(typeof(PhysicsBodyDefinitionComponent), "PhysicsBodyDefinitionComponent")]
        //[JsonDerivedType(typeof(DecalDefinitionComponent), "DecalDefinitionComponent")]
        //[JsonDerivedType(typeof(PointLightDefinitionComponent), "PointLightDefinitionComponent")]
        //[JsonDerivedType(typeof(SpotLightDefinitionComponent), "SpotLightDefinitionComponent")]
        //[JsonDerivedType(typeof(VfxDefinitionComponent), "VfxDefinitionComponent")]
        //public class ComponentBase
        //{
        //    [JsonPropertyName("name")]
        //    public string Name { get; set; }
        //}

        //public class TransformDefinitionComponent : ComponentBase
        //{
        //    [JsonPropertyName("position")]
        //    public Vec3 Position { get; set; }

        //    [JsonPropertyName("orientation")]
        //    public Quat Orientation { get; set; }

        //    [JsonPropertyName("scale")]
        //    public Vec3 Scale { get; set; }
        //}

        //public class TransformVariationDefinitionComponent : ComponentBase
        //{
        //    [JsonPropertyName("position")]
        //    public Vec3 Position { get; set; }

        //    [JsonPropertyName("minRotation")]
        //    public Vec3 MinRotation { get; set; }

        //    [JsonPropertyName("maxRotation")]
        //    public Vec3 MaxRotation { get; set; }

        //    [JsonPropertyName("minScale")]
        //    public Vec3 MinScale { get; set; }

        //    [JsonPropertyName("maxScale")]
        //    public Vec3 MaxScale { get; set; }
        //}

        //public class ModelDefinitionComponent : ComponentBase
        //{
        //    [JsonPropertyName("filename")]
        //    public string Filename { get; set; }

        //    [JsonPropertyName("floorModel")]
        //    public bool FloorModel { get; set; }

        //    [JsonPropertyName("visibleLayers")]
        //    public int VisibleLayers { get; set; }

        //    [JsonPropertyName("lightMask")]
        //    public int LightMask { get; set; }

        //    [JsonPropertyName("shadowMask")]
        //    public int ShadowMask { get; set; }
        //}

        //public class ModelVariationDefinitionComponent : ComponentBase
        //{
        //    [JsonPropertyName("variations")]
        //    public List<ModelVariationEntry> Variations { get; set; } = new();
        //}

        //public class ModelVariationEntry
        //{
        //    [JsonPropertyName("name")]
        //    public string Name { get; set; }

        //    [JsonPropertyName("weight")]
        //    public float Weight { get; set; }

        //    [JsonPropertyName("filename")]
        //    public string Filename { get; set; }

        //    [JsonPropertyName("floorModel")]
        //    public bool FloorModel { get; set; }
        //}

        //public class PrefabPlacementDefinitionComponent : ComponentBase
        //{
        //    [JsonPropertyName("prefab")]
        //    public string Prefab { get; set; }
        //}

        //public class DecalDefinitionComponent : ComponentBase
        //{
        //    [JsonPropertyName("diffuseMap")]
        //    public string DiffuseMap { get; set; }

        //    [JsonPropertyName("normalMap")]
        //    public string NormalMap { get; set; }

        //    [JsonPropertyName("ormMap")]
        //    public string OrmMap { get; set; }

        //    [JsonPropertyName("weight")]
        //    public float Weight { get; set; }
        //}

        //public class PointLightDefinitionComponent : ComponentBase
        //{
        //    [JsonPropertyName("color")]
        //    public Vec3 Color { get; set; }

        //    [JsonPropertyName("power")]
        //    public float Power { get; set; }

        //    [JsonPropertyName("radius")]
        //    public float Radius { get; set; }

        //    [JsonPropertyName("attenuation")]
        //    public float Attenuation { get; set; }
        //}

        //public class SpotLightDefinitionComponent : ComponentBase
        //{
        //    [JsonPropertyName("color")]
        //    public Vec3 Color { get; set; }

        //    [JsonPropertyName("power")]
        //    public float Power { get; set; }

        //    [JsonPropertyName("angle")]
        //    public float Angle { get; set; }

        //    [JsonPropertyName("distance")]
        //    public float Distance { get; set; }
        //}

        //public class VfxDefinitionComponent : ComponentBase
        //{
        //    [JsonPropertyName("filename")]
        //    public string Filename { get; set; }
        //}

        //// --- FIZYKA I KOLIZJE ---

        //public class PhysicsBodyDefinitionComponent : ComponentBase
        //{
        //    [JsonPropertyName("bodytype")]
        //    public string BodyType { get; set; }

        //    [JsonPropertyName("filter")]
        //    public string Filter { get; set; }

        //    [JsonPropertyName("fixturedefs")]
        //    public List<PhysicsFixtureDefinition> FixtureDefs { get; set; } = new();
        //}

        //public class PhysicsFixtureDefinition
        //{
        //    [JsonPropertyName("name")]
        //    public string Name { get; set; }

        //    [JsonPropertyName("shapetype")]
        //    public PhysicsShapeBase ShapeType { get; set; }
        //}

        //[JsonPolymorphic(TypeDiscriminatorPropertyName = "type", UnknownDerivedTypeHandling = JsonUnknownDerivedTypeHandling.FallBackToBaseType)]
        //[JsonDerivedType(typeof(PhysicsBoxDefinition), "PhysicsBoxDefinition")]
        //[JsonDerivedType(typeof(PhysicsFileDefinition), "PhysicsFileDefinition")]
        //public class PhysicsShapeBase
        //{
        //    [JsonPropertyName("name")]
        //    public string Name { get; set; }
        //}

        //public class PhysicsBoxDefinition : PhysicsShapeBase
        //{
        //    [JsonPropertyName("center")]
        //    public Vec3 Center { get; set; }

        //    [JsonPropertyName("orientation")]
        //    public Quat Orientation { get; set; }

        //    [JsonPropertyName("extents")]
        //    public Vec3 Extents { get; set; }
        //}

        //public class PhysicsFileDefinition : PhysicsShapeBase
        //{
        //    [JsonPropertyName("filename")]
        //    public string Filename { get; set; }
        //}
    }

}
