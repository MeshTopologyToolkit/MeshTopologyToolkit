using System.Numerics;
using MeshTopologyToolkit.Lwo;

namespace MeshTopologyToolkit.Doom3;

/// <summary>
/// Maps a LightWave object to a <see cref="Doom3Model"/>: the surface names are the material names, LightWave's left-handed Y-up space is
/// converted to the Z-up space of Doom 3 by swapping Y and Z, and V is flipped. The triangles keep the order of the polygon, which after the
/// swap is the clockwise order Doom 3 wants.
/// </summary>
internal static class Doom3LwoModel
{
    public static Doom3Model Read(byte[] data, string name)
    {
        var model = new Doom3Model(name);
        foreach (var source in LwoMeshBuilder.Build(LwoReader.Read(data)))
        {
            var surface = new Doom3Surface(source.Name.Length == 0 ? "textures/common/default" : source.Name);
            foreach (var p in source.Positions) surface.Positions.Add(ToDoom(p));
            foreach (var n in source.Normals) surface.Normals.Add(ToDoom(n));
            foreach (var uv in source.TexCoords) surface.TexCoords.Add(new Vector2(uv.X, 1f - uv.Y));
            surface.Indices.AddRange(source.Indices);
            if (surface.HasGeometry) model.Surfaces.Add(surface);
        }
        return model;
    }

    private static Vector3 ToDoom(Vector3 p) => new Vector3(p.X, p.Z, p.Y);
}
