using System.Globalization;
using System.Numerics;
using System.Text;

namespace MeshTopologyToolkit.Ase;

/// <summary>Reads the 3ds Max ASCII export format (.ase): the scene, the material list and the geometry objects with their meshes.</summary>
public static class AseReader
{
    /// <summary>One <c>*KEY args...</c> entry with an optional braced block of children.</summary>
    private sealed class Node
    {
        public Node(string name)
        {
            Name = name;
        }

        public string Name { get; }

        public List<string> Args { get; } = new List<string>();

        public List<Node> Children { get; } = new List<Node>();

        public Node? Child(string name) => Children.Find(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));

        public string? Arg(int index) => index < Args.Count ? Args[index] : null;
    }

    /// <summary>True when <paramref name="data"/> starts like an ASE file (it contains "*3DSMAX_ASCIIEXPORT" in its first bytes).</summary>
    public static bool HasMagic(byte[] data)
    {
        var head = Encoding.ASCII.GetString(data, 0, Math.Min(data.Length, 64));
        return head.IndexOf("*3DSMAX_ASCIIEXPORT", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    /// <summary>Reads an ASE file held in memory, decoding it as Latin-1 like 3ds Max writes it.</summary>
    /// <exception cref="InvalidDataException">The data is not an ASE file.</exception>
    public static AseScene Read(byte[] data)
    {
        if (!HasMagic(data)) throw new InvalidDataException("Not an ASE file.");
        return Read(Encoding.GetEncoding(28591).GetString(data));
    }

    /// <summary>Reads the text of an ASE file. Unknown blocks are skipped; a damaged geometry object is dropped.</summary>
    public static AseScene Read(string text)
    {
        var root = Parse(text);
        var scene = new AseScene();
        foreach (var node in root.Children)
        {
            switch (node.Name.ToUpperInvariant())
            {
                case "*SCENE":
                    ReadScene(node, scene);
                    break;
                case "*MATERIAL_LIST":
                    ReadMaterialList(node, scene);
                    break;
                case "*GEOMOBJECT":
                {
                    var geom = ReadGeomObject(node);
                    if (geom != null) scene.GeomObjects.Add(geom);
                    break;
                }
            }
        }
        return scene;
    }

    // ---- tokens and the generic tree ----

    private static Node Parse(string text)
    {
        var root = new Node("");
        var stack = new Stack<Node>();
        stack.Push(root);
        Node? last = null;
        var pos = 0;
        while (NextToken(text, ref pos, out var token, out var quoted))
        {
            if (!quoted && token == "{")
            {
                // The block belongs to the entry before it; a block without an entry is a nested anonymous block.
                var owner = last ?? stack.Peek();
                stack.Push(owner);
                last = null;
            }
            else if (!quoted && token == "}")
            {
                if (stack.Count > 1) stack.Pop();
                last = null;
            }
            else if (!quoted && token.Length > 1 && token[0] == '*')
            {
                last = new Node(token);
                stack.Peek().Children.Add(last);
            }
            else
            {
                (last ?? stack.Peek()).Args.Add(token);
            }
        }
        return root;
    }

    private static bool NextToken(string text, ref int pos, out string token, out bool quoted)
    {
        token = "";
        quoted = false;
        while (pos < text.Length && char.IsWhiteSpace(text[pos])) ++pos;
        if (pos >= text.Length) return false;

        var c = text[pos];
        if (c == '{' || c == '}')
        {
            token = c.ToString();
            ++pos;
            return true;
        }
        if (c == '"')
        {
            quoted = true;
            var start = ++pos;
            while (pos < text.Length && text[pos] != '"') ++pos;
            token = text.Substring(start, pos - start);
            if (pos < text.Length) ++pos;
            return true;
        }
        var begin = pos;
        while (pos < text.Length && !char.IsWhiteSpace(text[pos]) && text[pos] != '{' && text[pos] != '}' && text[pos] != '"') ++pos;
        token = text.Substring(begin, pos - begin);
        return true;
    }

    private static float Float(string? s) => float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0f;

    private static int Int(string? s)
    {
        if (s == null) return 0;
        // "0:" and "1,2" (smoothing groups) are read up to the first non-number character.
        var end = 0;
        while (end < s.Length && (char.IsDigit(s[end]) || (end == 0 && (s[end] == '-' || s[end] == '+')))) ++end;
        return int.TryParse(s.Substring(0, end), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 0;
    }

    private static Vector3 Vec3(Node n, int first = 0) => new Vector3(Float(n.Arg(first)), Float(n.Arg(first + 1)), Float(n.Arg(first + 2)));

    // ---- scene and materials ----

    private static void ReadScene(Node node, AseScene scene)
    {
        foreach (var child in node.Children)
        {
            switch (child.Name.ToUpperInvariant())
            {
                case "*SCENE_FILENAME": scene.FileName = child.Arg(0); break;
                case "*SCENE_FIRSTFRAME": scene.FirstFrame = Int(child.Arg(0)); break;
                case "*SCENE_LASTFRAME": scene.LastFrame = Int(child.Arg(0)); break;
                case "*SCENE_FRAMESPEED": scene.FrameSpeed = Int(child.Arg(0)); break;
                case "*SCENE_TICKSPERFRAME": scene.TicksPerFrame = Int(child.Arg(0)); break;
            }
        }
    }

    private static void ReadMaterialList(Node list, AseScene scene)
    {
        foreach (var node in list.Children)
        {
            if (!string.Equals(node.Name, "*MATERIAL", StringComparison.OrdinalIgnoreCase)) continue;
            var index = Math.Max(0, Int(node.Arg(0)));
            // An index that skips ahead leaves empty materials behind.
            while (scene.Materials.Count <= index) scene.Materials.Add(new AseMaterial());
            scene.Materials[index] = ReadMaterial(node);
        }
    }

    private static AseMaterial ReadMaterial(Node node)
    {
        var material = new AseMaterial();
        foreach (var child in node.Children)
        {
            switch (child.Name.ToUpperInvariant())
            {
                case "*MATERIAL_NAME": material.Name = child.Arg(0) ?? ""; break;
                case "*MATERIAL_CLASS": material.Class = child.Arg(0) ?? "Standard"; break;
                case "*MATERIAL_AMBIENT": material.Ambient = Vec3(child); break;
                case "*MATERIAL_DIFFUSE": material.Diffuse = Vec3(child); break;
                case "*MATERIAL_SPECULAR": material.Specular = Vec3(child); break;
                case "*MATERIAL_SHINE": material.Shine = Float(child.Arg(0)); break;
                case "*MATERIAL_SHINESTRENGTH": material.ShineStrength = Float(child.Arg(0)); break;
                case "*MATERIAL_TRANSPARENCY": material.Transparency = Float(child.Arg(0)); break;
                case "*SUBMATERIAL":
                {
                    var index = Math.Max(0, Int(child.Arg(0)));
                    while (material.SubMaterials.Count <= index) material.SubMaterials.Add(new AseMaterial());
                    material.SubMaterials[index] = ReadMaterial(child);
                    break;
                }
            }
        }

        var map = node.Child("*MAP_DIFFUSE");
        var bitmap = map != null ? FindBitmap(map) : null;
        if (bitmap == null)
        {
            // Any other map: the first bitmap of the material (not of its sub-materials).
            foreach (var child in node.Children)
            {
                if (string.Equals(child.Name, "*SUBMATERIAL", StringComparison.OrdinalIgnoreCase)) continue;
                bitmap = FindBitmap(child);
                if (bitmap != null) break;
            }
        }
        material.DiffuseBitmap = bitmap?.Item1;
        if (bitmap?.Item2 != null)
        {
            var map2 = bitmap.Value.Item2;
            material.UOffset = map2.Child("*UVW_U_OFFSET") is { } uo ? Float(uo.Arg(0)) : 0f;
            material.VOffset = map2.Child("*UVW_V_OFFSET") is { } vo ? Float(vo.Arg(0)) : 0f;
            material.UTiling = map2.Child("*UVW_U_TILING") is { } ut ? Float(ut.Arg(0)) : 1f;
            material.VTiling = map2.Child("*UVW_V_TILING") is { } vt ? Float(vt.Arg(0)) : 1f;
        }
        return material;
    }

    /// <summary>The first <c>*BITMAP</c> of a node or its children, with the node that holds it.</summary>
    private static (string, Node)? FindBitmap(Node node)
    {
        foreach (var child in node.Children)
        {
            if (string.Equals(child.Name, "*BITMAP", StringComparison.OrdinalIgnoreCase) && child.Arg(0) is { } path)
                return (path, node);
        }
        foreach (var child in node.Children)
        {
            if (string.Equals(child.Name, "*SUBMATERIAL", StringComparison.OrdinalIgnoreCase)) continue;
            var found = FindBitmap(child);
            if (found != null) return found;
        }
        return null;
    }

    // ---- geometry ----

    private static AseGeomObject? ReadGeomObject(Node node)
    {
        var geom = new AseGeomObject(node.Child("*NODE_NAME")?.Arg(0) ?? "");
        geom.ParentName = node.Child("*NODE_PARENT")?.Arg(0);
        if (node.Child("*MATERIAL_REF") is { } materialRef) geom.MaterialRef = Int(materialRef.Arg(0));
        if (node.Child("*NODE_TM") is { } tm) geom.Transform = ReadTransform(tm);
        if (node.Child("*MESH") is { } mesh && !ReadMesh(mesh, geom.Mesh)) return null;
        return geom;
    }

    private static Matrix4x4 ReadTransform(Node tm)
    {
        Vector3 Row(string key, Vector3 fallback) => tm.Child(key) is { } n ? Vec3(n) : fallback;
        var r0 = Row("*TM_ROW0", Vector3.UnitX);
        var r1 = Row("*TM_ROW1", Vector3.UnitY);
        var r2 = Row("*TM_ROW2", Vector3.UnitZ);
        var r3 = Row("*TM_ROW3", Vector3.Zero);
        return new Matrix4x4(r0.X, r0.Y, r0.Z, 0, r1.X, r1.Y, r1.Z, 0, r2.X, r2.Y, r2.Z, 0, r3.X, r3.Y, r3.Z, 1);
    }

    private static bool ReadMesh(Node node, AseMesh mesh)
    {
        foreach (var list in node.Children)
        {
            switch (list.Name.ToUpperInvariant())
            {
                case "*MESH_VERTEX_LIST":
                    foreach (var v in list.Children)
                        if (string.Equals(v.Name, "*MESH_VERTEX", StringComparison.OrdinalIgnoreCase)) mesh.Vertices.Add(Vec3(v, 1));
                    break;
                case "*MESH_FACE_LIST":
                    ReadFaces(list, mesh);
                    break;
                case "*MESH_TVERTLIST":
                    foreach (var v in list.Children)
                        if (string.Equals(v.Name, "*MESH_TVERT", StringComparison.OrdinalIgnoreCase)) mesh.TVertices.Add(Vec3(v, 1));
                    break;
                case "*MESH_TFACELIST":
                    foreach (var f in list.Children)
                        if (string.Equals(f.Name, "*MESH_TFACE", StringComparison.OrdinalIgnoreCase)) mesh.TFaces.Add(new AseTriangle(Int(f.Arg(1)), Int(f.Arg(2)), Int(f.Arg(3))));
                    break;
                case "*MESH_CVERTLIST":
                    foreach (var v in list.Children)
                        if (string.Equals(v.Name, "*MESH_VERTCOL", StringComparison.OrdinalIgnoreCase)) mesh.CVertices.Add(Vec3(v, 1));
                    break;
                case "*MESH_CFACELIST":
                    foreach (var f in list.Children)
                        if (string.Equals(f.Name, "*MESH_CFACE", StringComparison.OrdinalIgnoreCase)) mesh.CFaces.Add(new AseTriangle(Int(f.Arg(1)), Int(f.Arg(2)), Int(f.Arg(3))));
                    break;
                case "*MESH_NORMALS":
                    ReadNormals(list, mesh);
                    break;
            }
        }

        // A face that points outside the vertex list makes the whole object unusable.
        foreach (var face in mesh.Faces)
        {
            if (face.A < 0 || face.B < 0 || face.C < 0 || face.A >= mesh.Vertices.Count || face.B >= mesh.Vertices.Count || face.C >= mesh.Vertices.Count) return false;
        }
        if (mesh.TFaces.Count != mesh.Faces.Count || mesh.TFaces.Exists(t => !InRange(t, mesh.TVertices.Count)))
            mesh.TFaces.Clear();
        if (mesh.CFaces.Count != mesh.Faces.Count || mesh.CFaces.Exists(t => !InRange(t, mesh.CVertices.Count)))
            mesh.CFaces.Clear();
        return true;
    }

    private static bool InRange(AseTriangle t, int count) => t.A >= 0 && t.B >= 0 && t.C >= 0 && t.A < count && t.B < count && t.C < count;

    private static void ReadFaces(Node list, AseMesh mesh)
    {
        // "*MESH_FACE 0: A: 0 B: 1 C: 2 AB: 1 BC: 1 CA: 0 *MESH_SMOOTHING 1 *MESH_MTLID 0": the smoothing and material id are entries of their own.
        var index = -1;
        foreach (var entry in list.Children)
        {
            switch (entry.Name.ToUpperInvariant())
            {
                case "*MESH_FACE":
                {
                    int a = 0, b = 0, c = 0;
                    for (int i = 0; i + 1 < entry.Args.Count; ++i)
                    {
                        switch (entry.Args[i])
                        {
                            case "A:": a = Int(entry.Args[i + 1]); break;
                            case "B:": b = Int(entry.Args[i + 1]); break;
                            case "C:": c = Int(entry.Args[i + 1]); break;
                        }
                    }
                    mesh.Faces.Add(new AseFace(a, b, c));
                    ++index;
                    break;
                }
                case "*MESH_SMOOTHING":
                    if (index >= 0) SetFace(mesh, index, smoothing: Int(entry.Arg(0)));
                    break;
                case "*MESH_MTLID":
                    if (index >= 0) SetFace(mesh, index, materialId: Int(entry.Arg(0)));
                    break;
            }
        }
    }

    private static void SetFace(AseMesh mesh, int index, int? smoothing = null, int? materialId = null)
    {
        var face = mesh.Faces[index];
        if (smoothing.HasValue) face.Smoothing = smoothing.Value;
        if (materialId.HasValue) face.MaterialId = materialId.Value;
        mesh.Faces[index] = face;
    }

    private static void ReadNormals(Node list, AseMesh mesh)
    {
        // "*MESH_FACENORMAL f nx ny nz" followed by three "*MESH_VERTEXNORMAL v nx ny nz", one for each corner of that face.
        // The vertex normals follow the face normals as children of the same list, so they are matched by the face they come after.
        var faceIndex = -1;
        var corner = 0;
        foreach (var entry in list.Children)
        {
            if (string.Equals(entry.Name, "*MESH_FACENORMAL", StringComparison.OrdinalIgnoreCase))
            {
                faceIndex = Int(entry.Arg(0));
                corner = 0;
                mesh.FaceNormals.Add(Vec3(entry, 1));
                while (mesh.VertexNormals.Count < (mesh.FaceNormals.Count - 1) * 3) mesh.VertexNormals.Add(Vector3.Zero);
                for (int i = 0; i < 3; ++i) mesh.VertexNormals.Add(Vector3.Zero);
            }
            else if (string.Equals(entry.Name, "*MESH_VERTEXNORMAL", StringComparison.OrdinalIgnoreCase) && faceIndex >= 0 && mesh.FaceNormals.Count > 0)
            {
                var slot = (mesh.FaceNormals.Count - 1) * 3;
                var vertex = Int(entry.Arg(0));
                var which = corner;
                if (faceIndex < mesh.Faces.Count)
                {
                    var face = mesh.Faces[faceIndex];
                    for (int i = 0; i < 3; ++i)
                    {
                        var v = i == 0 ? face.A : i == 1 ? face.B : face.C;
                        if (v == vertex && mesh.VertexNormals[slot + i] == Vector3.Zero) { which = i; break; }
                    }
                }
                if (which < 3) mesh.VertexNormals[slot + which] = Vec3(entry, 1);
                ++corner;
            }
        }
    }
}
