using System.Numerics;

namespace MeshTopologyToolkit.Doom3;

/// <summary>
/// Reads the binary collision models of Doom 3 BFG Edition: the ".bcm" file of a map (the models of the world and of all entities, one after the other)
/// and the ".bcmodel" file of a single model. All numbers are big endian; strings have a little endian length prefix.
/// </summary>
internal static class CollisionModelBinaryReader
{
    private const int Magic = 0x424F0064;

    public static bool HasMagic(byte[] data, int offset = 0)
        => data.Length >= offset + 4 && data[offset] == 'B' && data[offset + 1] == 'O' && data[offset + 2] == 0 && data[offset + 3] == 0x64;

    /// <summary>Reads a ".bcm" file. Throws <see cref="InvalidDataException"/> when it is damaged or not a collision file.</summary>
    public static List<Doom3CollisionModel> ReadFile(byte[] data)
    {
        var r = new BigReader(data);
        var count = r.ReadBigInt();
        r.ReadString(); // map name
        r.ReadBigInt(); // crc of the map file
        var id = r.ReadString();
        var version = r.ReadString();
        if (id != "CM" || version != "1.00" || count < 0 || count > 100000) throw new InvalidDataException("Not a Doom 3 collision file.");

        var models = new List<Doom3CollisionModel>(count);
        for (int i = 0; i < count; ++i)
            models.Add(ReadModel(r));
        if (!r.AtEnd) throw new InvalidDataException("Unexpected data after the last collision model.");
        return models;
    }

    /// <summary>Reads one model: a ".bcmodel" file is exactly one.</summary>
    public static Doom3CollisionModel ReadModel(BigReader r)
    {
        if (r.ReadBigInt() != Magic) throw new InvalidDataException("Not a Doom 3 collision model.");
        r.ReadBigInt64(); // timestamp of the source
        var name = r.ReadString();
        var boundsMin = ReadVec3(r);
        var boundsMax = ReadVec3(r);
        var contents = (Doom3ContentFlags)r.ReadBigInt();
        var isConvex = r.ReadBool();
        var numVertices = Count(r);
        var numEdges = Count(r);
        var numPolygons = Count(r);
        var numBrushes = Count(r);
        var numNodes = Count(r);
        Count(r); // brush references
        Count(r); // polygon references
        Count(r); // internal edges
        Count(r); // sharp edges
        Count(r); // removed polygons
        Count(r); // merged polygons

        var vertices = new Vector3[numVertices];
        for (int i = 0; i < numVertices; ++i)
        {
            vertices[i] = ReadVec3(r);
            r.Skip(12); // check count, side, side set: only used while tracing
        }

        var edges = new (int a, int b)[numEdges];
        for (int i = 0; i < numEdges; ++i)
        {
            r.ReadBigInt();   // check count
            r.ReadBigU16();   // internal
            r.ReadBigU16();   // number of users
            r.ReadBigInt();   // side
            r.ReadBigInt();   // side set
            edges[i] = (r.ReadBigInt(), r.ReadBigInt());
            r.Skip(12);       // edge normal
        }

        r.ReadBigInt(); // polygon memory
        r.ReadBigInt(); // brush memory

        var materialCount = Count(r);
        var materials = new string[materialCount];
        for (int i = 0; i < materialCount; ++i)
            materials[i] = r.ReadString();

        var polygons = new Doom3CollisionPolygon[numPolygons];
        for (int i = 0; i < numPolygons; ++i)
        {
            var material = Material(materials, r.ReadBigInt());
            var edgeCount = Count(r);
            var min = ReadVec3(r);
            var max = ReadVec3(r);
            r.ReadBigInt(); // check count
            var polygonContents = (Doom3ContentFlags)r.ReadBigInt();
            var plane = ReadPlane(r);
            var points = new Vector3[edgeCount];
            for (int e = 0; e < edgeCount; ++e)
            {
                var edge = r.ReadBigInt();
                var index = Math.Abs(edge);
                if (index >= numEdges) throw new InvalidDataException("Collision polygon refers to a missing edge.");
                var vertex = edge < 0 ? edges[index].b : edges[index].a;
                if ((uint)vertex >= (uint)numVertices) throw new InvalidDataException("Collision edge refers to a missing vertex.");
                points[e] = vertices[vertex];
            }
            polygons[i] = new Doom3CollisionPolygon(points, plane, min, max, polygonContents, material);
        }

        var brushes = new Doom3CollisionBrush[numBrushes];
        for (int i = 0; i < numBrushes; ++i)
        {
            var material = Material(materials, r.ReadBigInt());
            var planeCount = Count(r);
            r.ReadBigInt(); // check count
            var min = ReadVec3(r);
            var max = ReadVec3(r);
            var brushContents = (Doom3ContentFlags)r.ReadBigInt();
            var primitive = r.ReadBigInt();
            var planes = new Vector4[planeCount];
            for (int p = 0; p < planeCount; ++p)
                planes[p] = ReadPlane(r);
            brushes[i] = new Doom3CollisionBrush(planes, min, max, brushContents, material, primitive);
        }

        var nodes = ReadNodes(r, numNodes, numPolygons, numBrushes);
        return new Doom3CollisionModel(name, boundsMin, boundsMax, contents, isConvex, polygons, brushes, nodes);
    }

    /// <summary>Reads the tree: each node is followed by its front child tree and then its back child tree. Done without recursion; the trees are deep.</summary>
    private static Doom3CollisionNode[] ReadNodes(BigReader r, int numNodes, int numPolygons, int numBrushes)
    {
        var nodes = new List<Doom3CollisionNode>(numNodes);
        if (numNodes == 0) return nodes.ToArray();

        var axes = new List<int>(numNodes);
        var distances = new List<float>(numNodes);
        var polygonLists = new List<int[]>(numNodes);
        var brushLists = new List<int[]>(numNodes);
        var fronts = new List<int>(numNodes);
        var backs = new List<int>(numNodes);

        // Pending children: (parent node, true for the front child) in the order they will appear.
        var pending = new Stack<(int parent, bool front)>();
        (int parent, bool front)? attach = null;
        while (true)
        {
            if (axes.Count >= numNodes) throw new InvalidDataException("Collision tree has more nodes than announced.");
            var index = axes.Count;
            var axis = r.ReadBigInt();
            var distance = r.ReadBigFloat();
            if (axis < -1 || axis > 2) throw new InvalidDataException("Invalid collision tree plane.");
            axes.Add(axis);
            distances.Add(distance);
            polygonLists.Add(ReadIndexList(r, numPolygons));
            brushLists.Add(ReadIndexList(r, numBrushes));
            fronts.Add(-1);
            backs.Add(-1);
            if (attach is { } a)
            {
                if (a.front) fronts[a.parent] = index;
                else backs[a.parent] = index;
            }

            if (axis != -1)
            {
                pending.Push((index, false)); // visited second
                attach = (index, true);       // visited first
                continue;
            }
            if (pending.Count == 0) break;
            attach = pending.Pop();
        }

        for (int i = 0; i < axes.Count; ++i)
            nodes.Add(new Doom3CollisionNode(axes[i], distances[i], polygonLists[i], brushLists[i], fronts[i], backs[i]));
        return nodes.ToArray();
    }

    private static int[] ReadIndexList(BigReader r, int limit)
    {
        var list = new List<int>();
        while (true)
        {
            var index = r.ReadBigInt();
            if (index == -1) break;
            if ((uint)index >= (uint)limit) throw new InvalidDataException("Collision tree refers to a missing polygon or brush.");
            list.Add(index);
        }
        return list.ToArray();
    }

    private static int Count(BigReader r)
    {
        var n = r.ReadBigInt();
        if (n < 0 || n > 50_000_000) throw new InvalidDataException("Invalid count in collision file.");
        return n;
    }

    private static string Material(string[] materials, int index) => (uint)index < (uint)materials.Length ? materials[index] : string.Empty;

    private static Vector3 ReadVec3(BigReader r) => new Vector3(r.ReadBigFloat(), r.ReadBigFloat(), r.ReadBigFloat());

    private static Vector4 ReadPlane(BigReader r) => new Vector4(r.ReadBigFloat(), r.ReadBigFloat(), r.ReadBigFloat(), r.ReadBigFloat());
}
