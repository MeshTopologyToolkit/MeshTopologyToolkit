using System.Numerics;
using System.Text.RegularExpressions;

namespace MeshTopologyToolkit.Doom;

/// <summary>
/// Builds the scene of one map. Walls are generated from the linedefs and the heights of the sectors next to them,
/// floors and ceilings from the convex subsector polygons of the BSP (see <see cref="DoomBspPolygons"/>).
/// </summary>
internal sealed class DoomSceneBuilder
{
    private const int FlagUpperUnpegged = 0x08;
    private const int FlagLowerUnpegged = 0x10;
    private const int PolyobjStartLine = 1;
    private const int PolyobjExplicitLine = 5;
    private const int PolyobjAnchor = 3000;
    private const int PolyobjSpawn = 3001;
    private const int PolyobjSpawnCrush = 3002;

    private readonly DoomMapData _map;
    private readonly string _mapName;
    private readonly DoomResources _resources;
    private readonly DoomTextureCache _cache;
    private readonly DoomReadOptions _options;
    private readonly FileContainer _content;

    public DoomSceneBuilder(DoomMapData map, string mapName, DoomResources resources, DoomTextureCache cache, DoomReadOptions options, FileContainer content)
    {
        _map = map;
        _mapName = mapName;
        _resources = resources;
        _cache = cache;
        _options = options;
        _content = content;
    }

    #region Mesh accumulation

    private sealed class Group
    {
        public Material Material = null!;
        public readonly ListMeshVertexAttribute<Vector3> Positions = new ListMeshVertexAttribute<Vector3>();
        public readonly ListMeshVertexAttribute<Vector3> Normals = new ListMeshVertexAttribute<Vector3>();
        public readonly ListMeshVertexAttribute<Vector2> Uvs = new ListMeshVertexAttribute<Vector2>();
        public readonly ListMeshVertexAttribute<Vector4> Colors = new ListMeshVertexAttribute<Vector4>();
        public readonly List<int> Indices = new List<int>();
    }

    private sealed class MeshAccumulator
    {
        private readonly Dictionary<Material, Group> _groups = new Dictionary<Material, Group>();
        private readonly List<Group> _order = new List<Group>();

        public bool IsEmpty => _order.Count == 0;

        /// <summary>Adds a convex polygon as a triangle fan. The points must be counter-clockwise seen from the front.</summary>
        public void AddPolygon(Material material, IReadOnlyList<(Vector3 position, Vector2 uv)> points, Vector3 normal, Vector4 color)
        {
            if (points.Count < 3) return;
            if (!_groups.TryGetValue(material, out var group))
            {
                group = new Group { Material = material };
                _groups[material] = group;
                _order.Add(group);
            }
            var baseVertex = group.Positions.Count;
            foreach (var (position, uv) in points)
            {
                group.Positions.Add(position);
                group.Normals.Add(normal);
                group.Uvs.Add(uv);
                group.Colors.Add(color);
            }
            for (int i = 1; i + 1 < points.Count; ++i)
            {
                group.Indices.Add(baseVertex);
                group.Indices.Add(baseVertex + i);
                group.Indices.Add(baseVertex + i + 1);
            }
        }

        public (UnifiedIndexedMesh mesh, List<Material> materials) Build(string name, bool colors)
        {
            var mesh = new UnifiedIndexedMesh(name);
            var positions = new ListMeshVertexAttribute<Vector3>();
            var normals = new ListMeshVertexAttribute<Vector3>();
            var uvs = new ListMeshVertexAttribute<Vector2>();
            var vertexColors = new ListMeshVertexAttribute<Vector4>();
            var materials = new List<Material>();
            foreach (var group in _order)
            {
                var baseVertex = positions.Count;
                positions.AddRange(group.Positions);
                normals.AddRange(group.Normals);
                uvs.AddRange(group.Uvs);
                vertexColors.AddRange(group.Colors);
                var start = mesh.Indices.Count;
                foreach (var index in group.Indices)
                    mesh.Indices.Add(baseVertex + index);
                mesh.DrawCalls.Add(new MeshDrawCall(materials.Count, MeshTopology.TriangleList, start, group.Indices.Count));
                materials.Add(group.Material);
            }
            mesh.AddAttribute(MeshAttributeKey.Position, positions);
            mesh.AddAttribute(MeshAttributeKey.Normal, normals);
            mesh.AddAttribute(MeshAttributeKey.TexCoord, uvs);
            if (colors)
                mesh.AddAttribute(MeshAttributeKey.Color, vertexColors);
            return (mesh, materials);
        }
    }

    #endregion

    public DoomMap Build(SpaceTransform transform)
    {
        var scene = new Scene(_mapName);

        var polyobjects = _map.IsHexen ? FindPolyobjects() : new Dictionary<int, List<int>>();
        var polyobjectLines = new HashSet<int>(polyobjects.Values.SelectMany(l => l));

        // The world: walls of every linedef that does not belong to a polyobject, then the floors and ceilings.
        var meshes = new SortedDictionary<int, MeshAccumulator>();
        MeshAccumulator MeshFor(int sector)
        {
            var key = _options.SplitSectors ? sector : -1;
            if (!meshes.TryGetValue(key, out var acc))
                meshes[key] = acc = new MeshAccumulator();
            return acc;
        }

        for (int i = 0; i < _map.LineDefs.Length; ++i)
        {
            if (polyobjectLines.Contains(i)) continue;
            var line = _map.LineDefs[i];
            if (line.V1 < 0 || line.V1 >= _map.Vertices.Length || line.V2 < 0 || line.V2 >= _map.Vertices.Length) continue;
            AddLineSide(i, true, MeshFor, null);
            AddLineSide(i, false, MeshFor, null);
        }

        foreach (var polygon in DoomBspPolygons.Build(_map))
        {
            var sectorIndex = _map.SectorOfSubsector(polygon.Subsector);
            if (sectorIndex < 0) continue;
            AddFlats(polygon, sectorIndex, MeshFor(sectorIndex));
        }

        foreach (var pair in meshes)
        {
            if (pair.Value.IsEmpty) continue;
            var name = pair.Key < 0 ? "world" : "sector_" + pair.Key;
            var (mesh, materials) = pair.Value.Build(pair.Key < 0 ? _mapName : _mapName + "_" + name, _options.SectorLightAsVertexColor);
            _content.Add(mesh);
            scene.AddChild(new Node(name) { Mesh = new MeshReference(mesh, materials) });
        }

        AddPolyobjects(scene, polyobjects);

        var things = new List<DoomThing>(_map.Things);
        foreach (var thing in things)
        {
            var sub = _map.FindSubsector(thing.X, thing.Y);
            var sector = sub < 0 ? -1 : _map.SectorOfSubsector(sub);
            if (sector >= 0) thing.FloorHeight = _map.Sectors[sector].FloorHeight;
        }
        if (_options.IncludeThings && things.Count > 0)
        {
            var root = new Node("things");
            for (int i = 0; i < things.Count; ++i)
            {
                var t = things[i];
                root.AddChild(new Node($"thing_{t.Type}_{i}") { Transform = new TRSTransform(new Vector3(t.X, t.Y, t.FloorHeight + t.Z)) });
            }
            scene.AddChild(root);
        }

        _content.Add(scene);
        return new DoomMap(_mapName, scene, _content, _map.IsHexen, things,
            _map.Sectors.Select((s, i) => new DoomSectorInfo(i, s)).ToList(), BuildLineInfos(), FindSkyName(), transform);
    }

    private List<DoomLineInfo> BuildLineInfos()
    {
        var result = new List<DoomLineInfo>(_map.LineDefs.Length);
        for (int i = 0; i < _map.LineDefs.Length; ++i)
        {
            var line = _map.LineDefs[i];
            if (line.V1 < 0 || line.V1 >= _map.Vertices.Length || line.V2 < 0 || line.V2 >= _map.Vertices.Length) continue;
            result.Add(new DoomLineInfo(i, line, _map.Vertices[line.V1], _map.Vertices[line.V2], SectorOfSide(line.Right), SectorOfSide(line.Left)));
        }
        return result;
    }

    private int SectorOfSide(int side)
        => side >= 0 && side < _map.SideDefs.Length && _map.SideDefs[side].Sector >= 0 && _map.SideDefs[side].Sector < _map.Sectors.Length ? _map.SideDefs[side].Sector : -1;

    #region Walls

    /// <summary>
    /// Adds the walls of one side of a linedef. The front of a side is on the right of the line, looking from its first to its second vertex;
    /// for the left side the line is walked the other way round. <paramref name="heights"/> replaces the sector heights (polyobjects).
    /// </summary>
    private void AddLineSide(int lineIndex, bool rightSide, Func<int, MeshAccumulator> meshFor, (int floor, int ceiling)? heights)
    {
        var line = _map.LineDefs[lineIndex];
        var sideIndex = rightSide ? line.Right : line.Left;
        var otherIndex = rightSide ? line.Left : line.Right;
        var frontSectorIndex = SectorOfSide(sideIndex);
        if (frontSectorIndex < 0) return;

        var side = _map.SideDefs[sideIndex];
        var front = _map.Sectors[frontSectorIndex];
        var backSectorIndex = heights.HasValue ? -1 : SectorOfSide(otherIndex);
        var a = _map.Vertices[rightSide ? line.V1 : line.V2];
        var b = _map.Vertices[rightSide ? line.V2 : line.V1];
        var length = Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
        if (length < 1e-6) return;

        var acc = meshFor(frontSectorIndex);
        var light = _options.SectorLightAsVertexColor ? Math.Clamp(front.Light / 255f, 0f, 1f) : 1f;
        var color = new Vector4(light, light, light, 1f);
        var upperUnpegged = (line.Flags & FlagUpperUnpegged) != 0;
        var lowerUnpegged = (line.Flags & FlagLowerUnpegged) != 0;

        var frontFloor = heights?.floor ?? front.FloorHeight;
        var frontCeiling = heights?.ceiling ?? front.CeilingHeight;

        if (backSectorIndex < 0)
        {
            // One sided: the middle texture covers the whole height.
            if (IsNone(side.Middle)) return;
            var material = _cache.GetWallMaterial(side.Middle, false, out var w, out var h);
            var texTop = lowerUnpegged ? frontFloor + h : frontCeiling;
            AddWallQuad(acc, material, a, b, length, frontFloor, frontCeiling, texTop, side, w, h, color);
            return;
        }

        var back = _map.Sectors[backSectorIndex];

        if (back.FloorHeight > front.FloorHeight && !IsNone(side.Lower))
        {
            var material = _cache.GetWallMaterial(side.Lower, false, out var w, out var h);
            var texTop = lowerUnpegged ? front.CeilingHeight : back.FloorHeight;
            AddWallQuad(acc, material, a, b, length, front.FloorHeight, back.FloorHeight, texTop, side, w, h, color);
        }

        var bothSky = DoomResources.IsSkyFlat(front.CeilingFlat) && DoomResources.IsSkyFlat(back.CeilingFlat);
        if (back.CeilingHeight < front.CeilingHeight && !IsNone(side.Upper) && !bothSky)
        {
            var material = _cache.GetWallMaterial(side.Upper, false, out var w, out var h);
            var texTop = upperUnpegged ? front.CeilingHeight : back.CeilingHeight + h;
            AddWallQuad(acc, material, a, b, length, back.CeilingHeight, front.CeilingHeight, texTop, side, w, h, color);
        }

        if (!IsNone(side.Middle))
        {
            // A see-through texture in the opening, drawn once (it does not repeat vertically).
            var openingTop = Math.Min(front.CeilingHeight, back.CeilingHeight);
            var openingBottom = Math.Max(front.FloorHeight, back.FloorHeight);
            var material = _cache.GetWallMaterial(side.Middle, true, out var w, out var h);
            var texTop = lowerUnpegged ? openingBottom + h : openingTop;
            var top = Math.Min(openingTop, texTop + side.YOffset);
            var bottom = Math.Max(openingBottom, texTop + side.YOffset - h);
            if (top > bottom)
                AddWallQuad(acc, material, a, b, length, bottom, top, texTop, side, w, h, color);
        }
    }

    private static bool IsNone(string textureName) => textureName.Length == 0 || textureName == "-";

    private static void AddWallQuad(MeshAccumulator acc, Material material, DoomVertex a, DoomVertex b, double length, double bottom, double top,
        double textureTop, DoomSideDef side, int textureWidth, int textureHeight, Vector4 color)
    {
        if (top <= bottom) return;
        var dx = (float)((b.X - a.X) / length);
        var dy = (float)((b.Y - a.Y) / length);
        var normal = new Vector3(dy, -dx, 0);
        var u0 = (float)(side.XOffset / (double)textureWidth);
        var u1 = (float)((side.XOffset + length) / textureWidth);
        float V(double z) => (float)((textureTop + side.YOffset - z) / textureHeight);

        // Seen from the front (the right of a to b) this is counter-clockwise.
        acc.AddPolygon(material, new[]
        {
            (new Vector3((float)a.X, (float)a.Y, (float)bottom), new Vector2(u0, V(bottom))),
            (new Vector3((float)b.X, (float)b.Y, (float)bottom), new Vector2(u1, V(bottom))),
            (new Vector3((float)b.X, (float)b.Y, (float)top), new Vector2(u1, V(top))),
            (new Vector3((float)a.X, (float)a.Y, (float)top), new Vector2(u0, V(top))),
        }, normal, color);
    }

    #endregion

    #region Floors and ceilings

    private void AddFlats(DoomBspPolygons.SubsectorPolygon polygon, int sectorIndex, MeshAccumulator acc)
    {
        var sector = _map.Sectors[sectorIndex];
        var light = _options.SectorLightAsVertexColor ? Math.Clamp(sector.Light / 255f, 0f, 1f) : 1f;
        var color = new Vector4(light, light, light, 1f);

        if (_options.IncludeSky || !DoomResources.IsSkyFlat(sector.FloorFlat))
            AddFlat(acc, polygon, sector.FloorFlat, sector.FloorHeight, false, color);
        if (_options.IncludeSky || !DoomResources.IsSkyFlat(sector.CeilingFlat))
            AddFlat(acc, polygon, sector.CeilingFlat, sector.CeilingHeight, true, color);
    }

    private void AddFlat(MeshAccumulator acc, DoomBspPolygons.SubsectorPolygon polygon, string flat, int height, bool ceiling, Vector4 color)
    {
        var material = _cache.GetFlatMaterial(flat, out var w, out var h);
        var points = new List<(Vector3, Vector2)>(polygon.Points.Length);
        foreach (var p in polygon.Points)
            points.Add((new Vector3((float)p.X, (float)p.Y, height), new Vector2((float)(p.X / w), (float)(-p.Y / h))));
        // The polygon is counter-clockwise seen from above: right for a floor, reversed for a ceiling.
        if (ceiling) points.Reverse();
        acc.AddPolygon(material, points, ceiling ? -Vector3.UnitZ : Vector3.UnitZ, color);
    }

    #endregion

    #region Hexen polyobjects

    /// <summary>
    /// Hexen polyobjects (doors that swing, turning walls) are drawn in the map where their linedefs are, which is somewhere out of the way.
    /// Their lines are marked by specials: a start line (1) followed by the connected lines, or explicit lines (5), both with the polyobject number in the first argument.
    /// </summary>
    private Dictionary<int, List<int>> FindPolyobjects()
    {
        var result = new Dictionary<int, List<int>>();
        var byStart = new Dictionary<int, List<int>>();
        for (int i = 0; i < _map.LineDefs.Length; ++i)
        {
            if (!byStart.TryGetValue(_map.LineDefs[i].V1, out var list)) byStart[_map.LineDefs[i].V1] = list = new List<int>();
            list.Add(i);
        }

        var explicitLines = new SortedDictionary<int, SortedDictionary<int, int>>();
        for (int i = 0; i < _map.LineDefs.Length; ++i)
        {
            var line = _map.LineDefs[i];
            if (line.Args.Length < 2) continue;
            var id = line.Args[0];
            if (line.Special == PolyobjStartLine)
            {
                var lines = new List<int> { i };
                var current = line;
                for (int guard = 0; guard < _map.LineDefs.Length; ++guard)
                {
                    var next = -1;
                    if (byStart.TryGetValue(current.V2, out var candidates))
                    {
                        foreach (var c in candidates)
                        {
                            if (c == i || lines.Contains(c) || _map.LineDefs[c].Special == PolyobjStartLine) continue;
                            next = c;
                            break;
                        }
                    }
                    if (next < 0) break;
                    lines.Add(next);
                    current = _map.LineDefs[next];
                }
                result[id] = lines;
            }
            else if (line.Special == PolyobjExplicitLine)
            {
                if (!explicitLines.TryGetValue(id, out var ordered)) explicitLines[id] = ordered = new SortedDictionary<int, int>();
                ordered[line.Args[1] * 65536 + i] = i;
            }
        }
        foreach (var pair in explicitLines)
        {
            if (!result.TryGetValue(pair.Key, out var list)) result[pair.Key] = list = new List<int>();
            list.AddRange(pair.Value.Values);
        }
        return result;
    }

    private void AddPolyobjects(Scene scene, Dictionary<int, List<int>> polyobjects)
    {
        foreach (var pair in polyobjects.OrderBy(p => p.Key))
        {
            var anchor = _map.Things.FirstOrDefault(t => t.Type == PolyobjAnchor && t.Angle == pair.Key);
            var spot = _map.Things.FirstOrDefault(t => (t.Type == PolyobjSpawn || t.Type == PolyobjSpawnCrush) && t.Angle == pair.Key);
            if (anchor == null) continue; // without an anchor there is no telling where it belongs

            var position = spot ?? anchor;
            var sub = _map.FindSubsector(position.X, position.Y);
            var sectorIndex = sub < 0 ? -1 : _map.SectorOfSubsector(sub);
            if (sectorIndex < 0) continue;
            var sector = _map.Sectors[sectorIndex];

            var acc = new MeshAccumulator();
            foreach (var lineIndex in pair.Value)
            {
                var line = _map.LineDefs[lineIndex];
                if (line.V1 < 0 || line.V1 >= _map.Vertices.Length || line.V2 < 0 || line.V2 >= _map.Vertices.Length) continue;
                AddLineSide(lineIndex, true, _ => acc, (sector.FloorHeight, sector.CeilingHeight));
            }
            if (acc.IsEmpty) continue;

            var name = "polyobj_" + pair.Key;
            var (mesh, materials) = acc.Build(_mapName + "_" + name, _options.SectorLightAsVertexColor);
            _content.Add(mesh);
            // The lines are authored around the anchor; the node puts them where the polyobject starts.
            scene.AddChild(new Node(name)
            {
                Mesh = new MeshReference(mesh, materials),
                Transform = new TRSTransform(new Vector3(position.X - anchor.X, position.Y - anchor.Y, 0)),
            });
        }
    }

    #endregion

    #region Sky

    /// <summary>The sky texture of the map: from MAPINFO in Hexen, by episode (Doom) or map number (Doom II).</summary>
    private string FindSkyName()
    {
        var name = _mapName.ToUpperInvariant();
        var e = Regex.Match(name, @"^E(\d)M\d+$");
        if (e.Success) return "SKY" + e.Groups[1].Value;

        var m = Regex.Match(name, @"^MAP(\d+)$");
        if (!m.Success) return "SKY1";
        var number = int.Parse(m.Groups[1].Value);

        if (_map.IsHexen && _resources.ReadLump("MAPINFO") is { } mapInfo)
        {
            var text = System.Text.Encoding.ASCII.GetString(mapInfo);
            foreach (Match block in Regex.Matches(text, @"(?im)^\s*map\s+(\d+)\b(.*?)(?=^\s*map\s+\d+\b|\z)", RegexOptions.Singleline))
            {
                if (int.Parse(block.Groups[1].Value) != number) continue;
                var sky = Regex.Match(block.Groups[2].Value, @"(?im)^\s*sky1\s+""?([A-Za-z0-9_]+)""?");
                if (sky.Success) return sky.Groups[1].Value.ToUpperInvariant();
            }
            return "SKY1";
        }
        return number < 12 ? "SKY1" : number < 21 ? "SKY2" : "SKY3";
    }

    #endregion
}
