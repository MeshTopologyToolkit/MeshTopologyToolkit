using System.Numerics;

namespace MeshTopologyToolkit.Doom3;

/// <summary>
/// Reads the text collision files of Doom 3 (".cm": "CM "1.00"", the map CRC, then one "collisionModel" block per model). The text has no
/// contents for polygons, only a material name, so a callback supplies the contents of a material.
/// </summary>
internal static class CollisionModelTextReader
{
    private static readonly (string name, Doom3ContentFlags flag)[] ContentNames =
    {
        ("solid", Doom3ContentFlags.Solid), ("opaque", Doom3ContentFlags.Opaque), ("water", Doom3ContentFlags.Water),
        ("playerclip", Doom3ContentFlags.PlayerClip), ("monsterclip", Doom3ContentFlags.MonsterClip), ("moveableclip", Doom3ContentFlags.MoveableClip),
        ("ikclip", Doom3ContentFlags.IkClip), ("blood", Doom3ContentFlags.Blood), ("body", Doom3ContentFlags.Body),
        ("projectile", Doom3ContentFlags.Projectile), ("corpse", Doom3ContentFlags.Corpse), ("rendermodel", Doom3ContentFlags.RenderModel),
        ("trigger", Doom3ContentFlags.Trigger), ("aas_solid", Doom3ContentFlags.AasSolid), ("aas_obstacle", Doom3ContentFlags.AasObstacle),
        ("flashlight_trigger", Doom3ContentFlags.FlashlightTrigger), ("slime", Doom3ContentFlags.Slime), ("fog", Doom3ContentFlags.Fog),
        ("lava", Doom3ContentFlags.Lava), ("areaportal", Doom3ContentFlags.AreaPortal), ("nocsg", Doom3ContentFlags.NoCsg), ("origin", Doom3ContentFlags.Origin),
    };

    public static bool LooksLikeCollisionFile(string text)
    {
        var lexer = new IdLexer(text);
        return lexer.TryConsume("CM");
    }

    /// <summary>Reads all the models of a ".cm" file. <paramref name="contentsOfMaterial"/> gives the contents of the material of a polygon.</summary>
    public static List<Doom3CollisionModel> ReadFile(string text, Func<string, Doom3ContentFlags> contentsOfMaterial)
    {
        var lexer = new IdLexer(text);
        lexer.Expect("CM");
        var version = lexer.NextString();
        if (version != "1.00") throw new InvalidDataException($"Unsupported collision file version {version}.");
        lexer.NextString(); // crc of the map file

        var models = new List<Doom3CollisionModel>();
        while (!lexer.AtEnd)
        {
            lexer.Expect("collisionModel");
            models.Add(ReadModel(lexer, contentsOfMaterial));
        }
        return models;
    }

    private static Doom3CollisionModel ReadModel(IdLexer lexer, Func<string, Doom3ContentFlags> contentsOfMaterial)
    {
        var name = lexer.NextString();
        lexer.Expect("{");

        var vertices = Array.Empty<Vector3>();
        var edges = Array.Empty<(int a, int b)>();
        var polygons = new List<Doom3CollisionPolygon>();
        var brushes = new List<Doom3CollisionBrush>();
        var nodeAxes = new List<int>();
        var nodeDistances = new List<float>();
        var nodeFronts = new List<int>();
        var nodeBacks = new List<int>();

        while (!lexer.TryConsume("}"))
        {
            var section = lexer.NextString().ToLowerInvariant();
            switch (section)
            {
                case "vertices":
                    lexer.Expect("{");
                    vertices = new Vector3[lexer.NextInt()];
                    for (int i = 0; i < vertices.Length; ++i)
                        vertices[i] = lexer.NextVector3();
                    lexer.Expect("}");
                    break;
                case "edges":
                    lexer.Expect("{");
                    edges = new (int, int)[lexer.NextInt()];
                    for (int i = 0; i < edges.Length; ++i)
                    {
                        var v = lexer.NextVector(2);
                        edges[i] = ((int)v[0], (int)v[1]);
                        lexer.NextInt(); // internal
                        lexer.NextInt(); // number of users
                    }
                    lexer.Expect("}");
                    break;
                case "nodes":
                    lexer.Expect("{");
                    ReadNodes(lexer, nodeAxes, nodeDistances, nodeFronts, nodeBacks);
                    lexer.Expect("}");
                    break;
                case "polygons":
                    if (lexer.Peek() != "{") lexer.NextInt(); // memory use
                    lexer.Expect("{");
                    while (!lexer.TryConsume("}"))
                        polygons.Add(ReadPolygon(lexer, vertices, edges, contentsOfMaterial));
                    break;
                case "brushes":
                    if (lexer.Peek() != "{") lexer.NextInt(); // memory use
                    lexer.Expect("{");
                    while (!lexer.TryConsume("}"))
                        brushes.Add(ReadBrush(lexer, brushes.Count));
                    break;
                default:
                    throw new InvalidDataException($"Line {lexer.Line}: unexpected '{section}' in a collision model.");
            }
        }

        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        var contents = Doom3ContentFlags.None;
        foreach (var p in polygons) { min = Vector3.Min(min, p.BoundsMin); max = Vector3.Max(max, p.BoundsMax); contents |= p.Contents; }
        foreach (var b in brushes) { min = Vector3.Min(min, b.BoundsMin); max = Vector3.Max(max, b.BoundsMax); contents |= b.Contents; }
        if (min.X > max.X) min = max = Vector3.Zero;

        var nodes = BuildNodes(nodeAxes, nodeDistances, nodeFronts, nodeBacks, polygons, brushes);
        return new Doom3CollisionModel(name, min, max, contents, false, polygons, brushes, nodes);
    }

    private static Doom3CollisionPolygon ReadPolygon(IdLexer lexer, Vector3[] vertices, (int a, int b)[] edges, Func<string, Doom3ContentFlags> contentsOfMaterial)
    {
        var edgeCount = lexer.NextInt();
        if (edgeCount < 0 || edgeCount > 4096) throw new InvalidDataException($"Line {lexer.Line}: invalid polygon.");
        lexer.Expect("(");
        var points = new Vector3[edgeCount];
        for (int i = 0; i < edgeCount; ++i)
        {
            var edge = lexer.NextInt();
            var index = Math.Abs(edge);
            if (index >= edges.Length) throw new InvalidDataException($"Line {lexer.Line}: polygon refers to a missing edge.");
            var vertex = edge < 0 ? edges[index].b : edges[index].a;
            if ((uint)vertex >= (uint)vertices.Length) throw new InvalidDataException($"Line {lexer.Line}: edge refers to a missing vertex.");
            points[i] = vertices[vertex];
        }
        lexer.Expect(")");
        var normal = lexer.NextVector3();
        var dist = lexer.NextFloat();
        var min = lexer.NextVector3();
        var max = lexer.NextVector3();
        var material = lexer.NextString();
        return new Doom3CollisionPolygon(points, new Vector4(normal, -dist), min, max, contentsOfMaterial(material), material);
    }

    private static Doom3CollisionBrush ReadBrush(IdLexer lexer, int index)
    {
        var planeCount = lexer.NextInt();
        if (planeCount < 0 || planeCount > 4096) throw new InvalidDataException($"Line {lexer.Line}: invalid brush.");
        lexer.Expect("{");
        var planes = new Vector4[planeCount];
        for (int i = 0; i < planeCount; ++i)
        {
            var normal = lexer.NextVector3();
            planes[i] = new Vector4(normal, -lexer.NextFloat());
        }
        lexer.Expect("}");
        var min = lexer.NextVector3();
        var max = lexer.NextVector3();
        var token = lexer.NextString();
        return new Doom3CollisionBrush(planes, min, max, ParseContents(token), string.Empty, index);
    }

    /// <summary>Contents are a number in old files, a list of names ("solid,opaque") in newer ones.</summary>
    private static Doom3ContentFlags ParseContents(string token)
    {
        if (int.TryParse(token, out var value)) return (Doom3ContentFlags)value;
        var result = Doom3ContentFlags.None;
        foreach (var part in token.Split(new[] { ',', ' ', '|' }, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var (name, flag) in ContentNames)
            {
                if (string.Equals(part, name, StringComparison.OrdinalIgnoreCase)) result |= flag;
            }
        }
        return result;
    }

    /// <summary>Reads the tree as written: a node is "( axis distance )" and is followed by its front tree and its back tree unless it is a leaf (axis -1).</summary>
    private static void ReadNodes(IdLexer lexer, List<int> axes, List<float> distances, List<int> fronts, List<int> backs)
    {
        var pending = new Stack<(int parent, bool front)>();
        (int parent, bool front)? attach = null;
        while (true)
        {
            var v = lexer.NextVector(2);
            var index = axes.Count;
            var axis = (int)v[0];
            if (axis < -1 || axis > 2) throw new InvalidDataException($"Line {lexer.Line}: invalid collision tree plane.");
            axes.Add(axis);
            distances.Add(v[1]);
            fronts.Add(-1);
            backs.Add(-1);
            if (attach is { } a)
            {
                if (a.front) fronts[a.parent] = index;
                else backs[a.parent] = index;
            }
            if (axis != -1)
            {
                pending.Push((index, false));
                attach = (index, true);
                continue;
            }
            if (pending.Count == 0) break;
            attach = pending.Pop();
        }
    }

    /// <summary>The text file has only the planes of the tree: every polygon and brush is listed on each leaf it touches, as the game does after loading.</summary>
    private static Doom3CollisionNode[] BuildNodes(List<int> axes, List<float> distances, List<int> fronts, List<int> backs,
        List<Doom3CollisionPolygon> polygons, List<Doom3CollisionBrush> brushes)
    {
        if (axes.Count == 0) return Array.Empty<Doom3CollisionNode>();

        var polygonLists = new List<int>[axes.Count];
        var brushLists = new List<int>[axes.Count];
        for (int i = 0; i < axes.Count; ++i)
        {
            polygonLists[i] = new List<int>();
            brushLists[i] = new List<int>();
        }

        void Filter(Vector3 min, Vector3 max, int item, List<int>[] lists)
        {
            var stack = new Stack<int>();
            stack.Push(0);
            while (stack.Count > 0)
            {
                var node = stack.Pop();
                var axis = axes[node];
                if (axis == -1) { lists[node].Add(item); continue; }
                var lo = axis == 0 ? min.X : axis == 1 ? min.Y : min.Z;
                var hi = axis == 0 ? max.X : axis == 1 ? max.Y : max.Z;
                if (hi >= distances[node] && fronts[node] >= 0) stack.Push(fronts[node]);
                if (lo <= distances[node] && backs[node] >= 0) stack.Push(backs[node]);
            }
        }

        for (int i = 0; i < polygons.Count; ++i)
            Filter(polygons[i].BoundsMin, polygons[i].BoundsMax, i, polygonLists);
        for (int i = 0; i < brushes.Count; ++i)
            Filter(brushes[i].BoundsMin, brushes[i].BoundsMax, i, brushLists);

        var nodes = new Doom3CollisionNode[axes.Count];
        for (int i = 0; i < nodes.Length; ++i)
            nodes[i] = new Doom3CollisionNode(axes[i], distances[i], polygonLists[i], brushLists[i], fronts[i], backs[i]);
        return nodes;
    }
}
