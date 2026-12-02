using System.Numerics;

namespace MeshTopologyToolkit.Viewer.Lighting;

public enum LightType
{
    Directional,
    Point,
}

/// <summary>A single per-pixel light (no shadows).</summary>
public sealed class Light
{
    public bool Enabled { get; set; } = true;
    public LightType Type { get; set; } = LightType.Directional;

    /// <summary>Direction the light travels (from the light into the scene). Used by directional lights that are not attached to the camera.</summary>
    public Vector3 Direction { get; set; } = Vector3.Normalize(new Vector3(-0.4f, -0.8f, -0.5f));

    /// <summary>World position of a point light that is not attached to the camera.</summary>
    public Vector3 Position { get; set; } = new Vector3(0, 5, 5);

    public Vector3 Color { get; set; } = Vector3.One;
    public float Intensity { get; set; } = 1f;

    /// <summary>When true the light follows the camera (a "headlight" shifted slightly up and left, so shapes read well).</summary>
    public bool AttachToCamera { get; set; } = true;

    /// <summary>Point light reach in world units; the falloff is 1 / (1 + (d / Range)^2 * 4).</summary>
    public float Range { get; set; } = 10f;
}

/// <summary>Light plus the hemispheric ambient term.</summary>
public sealed class SceneLighting
{
    public Light Main { get; } = new Light();
    public Vector3 AmbientSky { get; set; } = new Vector3(0.38f, 0.40f, 0.46f);
    public Vector3 AmbientGround { get; set; } = new Vector3(0.16f, 0.15f, 0.14f);

    /// <summary>Resolves the light for the current camera into the values the shader wants.</summary>
    public ResolvedLight Resolve(Vector3 cameraPosition, Vector3 cameraForward, Vector3 cameraRight, Vector3 cameraUp)
    {
        var light = Main;
        if (!light.Enabled)
            return new ResolvedLight(Vector4.Zero, Vector3.Zero, 0f, false);

        var color = light.Color * light.Intensity;
        if (light.Type == LightType.Directional)
        {
            var travel = light.Direction;
            if (light.AttachToCamera)
                travel = Vector3.Normalize(cameraForward + cameraRight * 0.3f - cameraUp * 0.4f);
            // The shader wants the direction TOWARD the light; w = 0 marks a directional light.
            return new ResolvedLight(new Vector4(-travel, 0f), color, 0f, true);
        }

        var position = light.AttachToCamera ? cameraPosition - cameraRight * 0.5f + cameraUp * 0.5f : light.Position;
        float range = MathF.Max(light.Range, 1e-3f);
        return new ResolvedLight(new Vector4(position, 1f), color, 4f / (range * range), true);
    }
}

/// <summary>Light values ready for upload: <c>Vector.XYZ</c> is the direction toward the light (w = 0) or the position (w = 1).</summary>
public readonly struct ResolvedLight
{
    public ResolvedLight(Vector4 vector, Vector3 color, float pointAttenuation, bool enabled)
    {
        Vector = vector;
        Color = color;
        PointAttenuation = pointAttenuation;
        Enabled = enabled;
    }

    public Vector4 Vector { get; }
    public Vector3 Color { get; }
    public float PointAttenuation { get; }
    public bool Enabled { get; }
}
