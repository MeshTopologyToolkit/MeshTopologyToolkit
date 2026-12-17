using System.Numerics;
using System.Text.Json;
using MeshTopologyToolkit.UltimateTrim;
using System.Text.Json.Nodes;

namespace MeshTopologyToolkit.EditablePoly;

/// <summary>The editor's own scene file (<c>.polyscene.json</c>): the document with its exact polygons, so nothing is lost on save.</summary>
public static class PolySceneSerializer
{
    public const string Format = "polyscene";
    public const int Version = 1;
    public const string Extension = ".polyscene.json";

    public sealed record Loaded(IReadOnlyList<SceneObject> Objects, IReadOnlyList<DocMaterial> Materials, CoordinateConvention Convention, TrimSheet? TrimSheet = null, IReadOnlyDictionary<string, ViewBackdrop>? Backdrops = null, Rig? Rig = null, IReadOnlyDictionary<int, ObjectSkin>? Skins = null);

    public static string Serialize(PolyDocument document, string? baseDirectory = null)
    {
        var root = new JsonObject
        {
            ["format"] = Format,
            ["version"] = Version,
            ["convention"] = document.Convention.Name,
            ["materials"] = new JsonArray(document.Materials.Select(m => (JsonNode)new JsonObject
            {
                ["name"] = m.Name,
                ["color"] = Floats(m.Color.X, m.Color.Y, m.Color.Z, m.Color.W),
                ["texture"] = m.Texture == null ? null : StoredPath(m.Texture, baseDirectory),
            }).ToArray()),
            ["objects"] = new JsonArray(document.Objects.Select(ObjectToJson).ToArray()),
        };
        if (document.TrimSheet is { } sheet)
        {
            var copy = sheet.Clone();
            copy.Albedo = copy.Albedo == null ? null : StoredPath(copy.Albedo, baseDirectory);
            copy.Normal = copy.Normal == null ? null : StoredPath(copy.Normal, baseDirectory);
            root["trimSheet"] = JsonNode.Parse(JsonSerializer.Serialize(copy, TrimSheet.JsonOptions));
        }
        if (document.Backdrops.Count > 0)
        {
            var backdrops = new JsonObject();
            foreach (var (view, b) in document.Backdrops.OrderBy(p => p.Key, StringComparer.Ordinal))
                backdrops[view] = new JsonObject
                {
                    ["path"] = StoredPath(b.Path, baseDirectory),
                    ["by"] = b.By.ToString(),
                    ["size"] = b.Size,
                    ["offset"] = Floats(b.Offset.X, b.Offset.Y),
                    ["opacity"] = b.Opacity,
                    ["contrast"] = b.Contrast,
                    ["saturation"] = b.Saturation,
                    ["brightness"] = b.Brightness,
                    ["flipX"] = b.FlipX,
                    ["flipY"] = b.FlipY,
                    ["visible"] = b.Visible,
                };
            root["backdrops"] = backdrops;
        }
        if (document.Rig is { } rig)
        {
            root["rig"] = new JsonObject
            {
                ["template"] = rig.Template,
                ["bones"] = new JsonArray(rig.Bones.Select(b => (JsonNode)new JsonObject
                {
                    ["id"] = b.Id,
                    ["name"] = b.Name,
                    ["parent"] = b.Parent,
                    ["position"] = Floats(b.Position.X, b.Position.Y, b.Position.Z),
                    ["rotation"] = Floats(b.Rotation.X, b.Rotation.Y, b.Rotation.Z, b.Rotation.W),
                }).ToArray()),
                ["pose"] = new JsonObject(rig.Pose.Select(p => KeyValuePair.Create(p.Key.ToString(), (JsonNode?)Floats(p.Value.X, p.Value.Y, p.Value.Z, p.Value.W)))),
            };
            var skins = new JsonObject();
            foreach (var (id, skin) in document.Skins.OrderBy(p => p.Key))
                skins[id.ToString()] = new JsonObject
                {
                    ["hash"] = skin.TopologyHash,
                    ["joints"] = new JsonArray(skin.Joints.Select(j => (JsonNode)JsonValue.Create(j)!).ToArray()),
                    ["weights"] = new JsonArray(skin.Weights.Select(w => (JsonNode)JsonValue.Create(MathF.Round(w, 5))!).ToArray()),
                };
            if (skins.Count > 0)
                root["skins"] = skins;
        }
        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    public static void Save(PolyDocument document, string path) => File.WriteAllText(path, Serialize(document, Path.GetDirectoryName(Path.GetFullPath(path))));

    public static Loaded Load(string path) => Deserialize(File.ReadAllText(path), Path.GetDirectoryName(Path.GetFullPath(path)));

    /// <summary>A path relative to the scene file when it lies under it, otherwise as given.</summary>
    private static string StoredPath(string path, string? baseDirectory)
    {
        if (baseDirectory == null || !Path.IsPathRooted(path))
            return path;
        var relative = Path.GetRelativePath(baseDirectory, path);
        return Path.IsPathRooted(relative) ? path : relative.Replace('\\', '/');
    }

    private static string? ResolvedPath(string? path, string? baseDirectory) =>
        string.IsNullOrEmpty(path) ? null : baseDirectory == null || Path.IsPathRooted(path) ? path : Path.GetFullPath(path, baseDirectory);

    /// <exception cref="FormatException">The text is not a scene this version understands.</exception>
    public static Loaded Deserialize(string json, string? baseDirectory = null)
    {
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(json);
        }
        catch (JsonException e)
        {
            throw new FormatException("Not a valid scene file: " + e.Message, e);
        }
        if (node is not JsonObject root || (string?)root["format"] != Format)
            throw new FormatException("Not a poly scene file.");
        int version = (int?)root["version"] ?? 0;
        if (version < 1 || version > Version)
            throw new FormatException($"The scene file has version {version}; this editor reads version {Version} and older.");

        try
        {
            var convention = CoordinateConvention.Presets.FirstOrDefault(c => c.Name == (string?)root["convention"]) ?? CoordinateConvention.Unity;
            var materials = new List<DocMaterial>();
            foreach (var m in root["materials"]?.AsArray() ?? new JsonArray())
            {
                var c = ReadFloats(m!["color"], 4, "material color");
                materials.Add(new DocMaterial((string?)m["name"] ?? "Material", new Vector4(c[0], c[1], c[2], c[3]), ResolvedPath((string?)m["texture"], baseDirectory)));
            }
            if (materials.Count == 0)
                materials.Add(new DocMaterial("Default", new Vector4(0.72f, 0.72f, 0.74f, 1f)));

            var objects = new List<SceneObject>();
            var ids = new HashSet<int>();
            foreach (var o in root["objects"]?.AsArray() ?? new JsonArray())
            {
                var obj = ObjectFromJson(o!, materials.Count);
                if (!ids.Add(obj.Id))
                    throw new FormatException($"Object id {obj.Id} is used twice.");
                objects.Add(obj);
            }
            TrimSheet? sheet = null;
            if (root["trimSheet"] is JsonObject sj)
            {
                sheet = JsonSerializer.Deserialize<TrimSheet>(sj.ToJsonString(), TrimSheet.JsonOptions);
                if (sheet != null)
                {
                    sheet.Albedo = ResolvedPath(sheet.Albedo, baseDirectory);
                    sheet.Normal = ResolvedPath(sheet.Normal, baseDirectory);
                    if (sheet.TrimHeights.Count == 0)
                        sheet = null;
                }
            }
            Dictionary<string, ViewBackdrop>? backdrops = null;
            if (root["backdrops"] is JsonObject bj)
            {
                backdrops = new Dictionary<string, ViewBackdrop>();
                foreach (var (view, value) in bj)
                {
                    if (value is not JsonObject b || ResolvedPath((string?)b["path"], baseDirectory) is not { } path)
                        continue;
                    var offset = b["offset"] is JsonArray oa && oa.Count >= 2 ? new Vector2((float)oa[0]!, (float)oa[1]!) : Vector2.Zero;
                    backdrops[ViewBackdrop.KeyOf(view)] = new ViewBackdrop(
                        path,
                        Enum.TryParse<BackdropSizeBy>((string?)b["by"], out var by) ? by : BackdropSizeBy.Height,
                        (float?)b["size"] ?? 1f,
                        offset,
                        (float?)b["opacity"] ?? 1f,
                        (float?)b["contrast"] ?? 1f,
                        (float?)b["saturation"] ?? 1f,
                        (float?)b["brightness"] ?? 0f,
                        (bool?)b["flipX"] ?? false,
                        (bool?)b["flipY"] ?? false,
                        (bool?)b["visible"] ?? true);
                }
            }
            Rig? rig = null;
            Dictionary<int, ObjectSkin>? skinMap = null;
            if (root["rig"] is JsonObject rj)
            {
                var bones = new List<RigBone>();
                foreach (var bn in rj["bones"]?.AsArray() ?? new JsonArray())
                {
                    if (bn is not JsonObject bo)
                        continue;
                    var pos = bo["position"]!.AsArray();
                    var rot = bo["rotation"]!.AsArray();
                    bones.Add(new RigBone((int)bo["id"]!, (string?)bo["name"] ?? "bone", (int?)bo["parent"] ?? -1,
                        new Vector3((float)pos[0]!, (float)pos[1]!, (float)pos[2]!),
                        new Quaternion((float)rot[0]!, (float)rot[1]!, (float)rot[2]!, (float)rot[3]!)));
                }
                var pose = new Dictionary<int, Quaternion>();
                if (rj["pose"] is JsonObject pj)
                    foreach (var (key, value) in pj)
                        if (int.TryParse(key, out var boneId) && value is JsonArray q && q.Count >= 4)
                            pose[boneId] = new Quaternion((float)q[0]!, (float)q[1]!, (float)q[2]!, (float)q[3]!);
                if (bones.Count > 0)
                    rig = new Rig(bones, (string?)rj["template"], pose);
                if (rig != null && root["skins"] is JsonObject sk)
                {
                    skinMap = new Dictionary<int, ObjectSkin>();
                    foreach (var (key, value) in sk)
                        if (int.TryParse(key, out var objectId) && value is JsonObject so && ids.Contains(objectId))
                            skinMap[objectId] = new ObjectSkin(
                                so["joints"]!.AsArray().Select(n => (int)n!).ToArray(),
                                so["weights"]!.AsArray().Select(n => (float)n!).ToArray(),
                                (int)so["hash"]!);
                }
            }
            return new Loaded(objects, materials, convention, sheet, backdrops, rig, skinMap);
        }
        catch (Exception e) when (e is not FormatException)
        {
            throw new FormatException("The scene file is damaged: " + e.Message, e);
        }
    }

    private static JsonNode ObjectToJson(SceneObject o)
    {
        var json = new JsonObject
        {
            ["id"] = o.Id,
            ["name"] = o.Name,
            ["position"] = Floats(o.Position.X, o.Position.Y, o.Position.Z),
            ["rotation"] = Floats(o.Rotation.X, o.Rotation.Y, o.Rotation.Z, o.Rotation.W),
            ["scale"] = Floats(o.Scale.X, o.Scale.Y, o.Scale.Z),
            ["color"] = Floats(o.Color.X, o.Color.Y, o.Color.Z, o.Color.W),
        };
        if (o.Primitive != null)
        {
            var values = new JsonObject();
            foreach (var (name, value) in o.Primitive.Values)
                values[name] = value;
            json["primitive"] = new JsonObject { ["kind"] = o.Primitive.Kind, ["values"] = values };
        }
        json["mesh"] = MeshToJson(o.Mesh);
        return json;
    }

    private static JsonNode MeshToJson(PolyMesh mesh)
    {
        var positions = new JsonArray();
        foreach (var p in mesh.Positions)
        {
            positions.Add(p.X);
            positions.Add(p.Y);
            positions.Add(p.Z);
        }
        var faces = new JsonArray();
        foreach (var f in mesh.Faces)
        {
            var uv = new JsonArray();
            foreach (var t in f.Uv)
            {
                uv.Add(t.X);
                uv.Add(t.Y);
            }
            var json = new JsonObject
            {
                ["v"] = new JsonArray(f.Vertices.Select(v => (JsonNode)JsonValue.Create(v)!).ToArray()),
                ["uv"] = uv,
                ["mat"] = f.MaterialId,
                ["sg"] = f.SmoothingGroups,
            };
            if (f.Hidden)
                json["hidden"] = true;
            if (f.Trim is { } ta)
                json["trim"] = new JsonObject { ["g"] = ta.Group, ["t"] = ta.Trim, ["r"] = ta.Rotation, ["fu"] = ta.FlipU, ["fv"] = ta.FlipV, ["s"] = ta.Scale, ["ou"] = ta.OffsetU, ["cut"] = ta.CutBevels };
            faces.Add(json);
        }
        return new JsonObject { ["positions"] = positions, ["faces"] = faces };
    }

    private static SceneObject ObjectFromJson(JsonNode o, int materialCount)
    {
        int id = (int?)o["id"] ?? throw new FormatException("An object has no id.");
        var position = ReadFloats(o["position"], 3, "position");
        var rotation = ReadFloats(o["rotation"], 4, "rotation");
        var scale = ReadFloats(o["scale"], 3, "scale");
        var color = o["color"] == null ? new[] { 0.7f, 0.7f, 0.7f, 1f } : ReadFloats(o["color"], 4, "color");
        PrimitiveParams? primitive = null;
        if (o["primitive"] is JsonObject pj)
        {
            var values = new Dictionary<string, double>();
            foreach (var (k, v) in pj["values"]?.AsObject() ?? new JsonObject())
                values[k] = Finite((double?)v ?? 0, k);
            primitive = PrimitiveParams.FromValues((string?)pj["kind"] ?? "", values);
        }

        var mesh = MeshFromJson(o["mesh"] ?? throw new FormatException($"Object {id} has no mesh."), materialCount);
        var q = new Quaternion(rotation[0], rotation[1], rotation[2], rotation[3]);
        if (q.LengthSquared() < 1e-12f)
            q = Quaternion.Identity;
        return new SceneObject(
            id, (string?)o["name"] ?? "Object", new Vector3(position[0], position[1], position[2]), Quaternion.Normalize(q),
            new Vector3(scale[0], scale[1], scale[2]), mesh, primitive, new Vector4(color[0], color[1], color[2], color[3]));
    }

    private static PolyMesh MeshFromJson(JsonNode node, int materialCount)
    {
        var flat = ReadFloats(node["positions"], -1, "positions");
        if (flat.Length % 3 != 0)
            throw new FormatException("The position list is not a multiple of 3.");
        var positions = new Vector3[flat.Length / 3];
        for (int i = 0; i < positions.Length; ++i)
            positions[i] = new Vector3(flat[3 * i], flat[3 * i + 1], flat[3 * i + 2]);

        var faces = new List<PolyFace>();
        foreach (var f in node["faces"]?.AsArray() ?? new JsonArray())
        {
            var v = f!["v"]!.AsArray().Select(x => (int)x!).ToArray();
            if (v.Length < 3)
                throw new FormatException("A face has fewer than 3 corners.");
            if (v.Any(i => i < 0 || i >= positions.Length))
                throw new FormatException("A face refers to a vertex that does not exist.");
            var uvFlat = ReadFloats(f["uv"], -1, "uv");
            if (uvFlat.Length != v.Length * 2)
                throw new FormatException("A face has the wrong number of UV values.");
            var uv = new Vector2[v.Length];
            for (int i = 0; i < uv.Length; ++i)
                uv[i] = new Vector2(uvFlat[2 * i], uvFlat[2 * i + 1]);
            int mat = (int?)f["mat"] ?? 1;
            if (mat < 1)
                throw new FormatException("A face has a material ID below 1.");
            TrimAssignment? trim = null;
            if (f["trim"] is JsonObject tj)
                trim = new TrimAssignment((int?)tj["g"] ?? 0, (int?)tj["t"] ?? -1, (int?)tj["r"] ?? 0, (bool?)tj["fu"] ?? false, (bool?)tj["fv"] ?? false,
                    Finite((double?)tj["s"] ?? 1.0, "trim scale") is var sc && sc > 0 ? (float)sc : 1f, (float)Finite((double?)tj["ou"] ?? 0.0, "trim offset"), (bool?)tj["cut"] ?? false);
            faces.Add(new PolyFace(v, uv, mat, (uint?)f["sg"] ?? 0u, (bool?)f["hidden"] ?? false, trim));
        }
        return new PolyMesh(positions, faces);
    }

    private static JsonArray Floats(params float[] values) => new(values.Select(v => (JsonNode)JsonValue.Create(v)!).ToArray());

    private static double Finite(double value, string what) =>
        double.IsFinite(value) ? value : throw new FormatException($"{what} is not a finite number.");

    private static float[] ReadFloats(JsonNode? node, int count, string what)
    {
        if (node is not JsonArray array)
            throw new FormatException($"Missing {what}.");
        if (count >= 0 && array.Count != count)
            throw new FormatException($"{what} needs {count} numbers.");
        var result = new float[array.Count];
        for (int i = 0; i < result.Length; ++i)
        {
            double d = (double?)array[i] ?? throw new FormatException($"{what} has an empty value.");
            result[i] = (float)Finite(d, what);
        }
        return result;
    }
}
