using System.Globalization;
using System.Numerics;
using System.Xml.Linq;

namespace MeshTopologyToolkit.Collada
{
    public partial class ColladaFileReader
    {
        /// <summary>The colour or texture of a channel of a shader.</summary>
        private sealed class Channel
        {
            public Vector4? Color;
            public Texture? Texture;
            public string? TexCoord;
        }

        /// <summary>Which UV set of the mesh a texture coordinate symbol of a material stands for (from bind_vertex_input).</summary>
        private static int GetTexCoordSet(IReadOnlyDictionary<string, int> binds, string? symbol)
        {
            if (symbol != null && binds.TryGetValue(symbol, out int set))
                return set;
            return 0;
        }

        /// <summary>Creates (once for every distinct set of bindings) the material a <c>material</c> element stands for.</summary>
        private Material? GetMaterial(string? materialId, IReadOnlyDictionary<string, int> binds)
        {
            if (string.IsNullOrEmpty(materialId) || !_d.ById.TryGetValue(materialId!, out var materialElement))
                return null;
            var cacheKey = materialId + "|" + string.Join(",", binds.OrderBy(b => b.Key, StringComparer.Ordinal).Select(b => b.Key + "=" + b.Value.ToString(CultureInfo.InvariantCulture)));
            if (_materials.TryGetValue(cacheKey, out var cached))
                return cached;

            var name = ColladaDocument.Name(materialElement) ?? "material";
            var effect = _d.Find(materialElement.Element(_d.N("instance_effect")));
            var material = effect != null ? ReadEffect(effect, name, binds) : new Material(name, new Vector4(0.8f, 0.8f, 0.8f, 1f));
            _content.Add(material);
            _materials.Add(cacheKey, material);
            return material;
        }

        private Material ReadEffect(XElement effect, string name, IReadOnlyDictionary<string, int> binds)
        {
            var material = new Material(name);
            var profile = effect.Element(_d.N("profile_COMMON"));
            if (profile == null)
            {
                material.SetVector4(MaterialParam.BaseColor, new Vector4(0.8f, 0.8f, 0.8f, 1f));
                return material;
            }

            // Parameters of the effect: surfaces (an image) and samplers (a surface with wrapping).
            var newParams = new Dictionary<string, XElement>(StringComparer.Ordinal);
            foreach (var p in profile.Elements(_d.N("newparam")).Concat(profile.Elements(_d.N("technique")).SelectMany(t => t.Elements(_d.N("newparam")))))
            {
                var sid = p.Attribute("sid")?.Value;
                if (sid != null && !newParams.ContainsKey(sid))
                    newParams.Add(sid, p);
            }

            var technique = profile.Element(_d.N("technique"));
            var shader = technique?.Elements().FirstOrDefault(e => e.Name.LocalName == "constant" || e.Name.LocalName == "lambert" || e.Name.LocalName == "phong" || e.Name.LocalName == "blinn");
            if (shader == null)
            {
                material.SetVector4(MaterialParam.BaseColor, new Vector4(0.8f, 0.8f, 0.8f, 1f));
                return material;
            }
            bool constant = shader.Name.LocalName == "constant";

            Channel? ReadChannel(string channelName)
            {
                var element = shader.Element(_d.N(channelName));
                if (element == null)
                    return null;
                var channel = new Channel();
                var color = element.Element(_d.N("color"));
                if (color != null)
                {
                    var v = ColladaDocument.ParseFloats(color.Value);
                    if (v.Length >= 3)
                        channel.Color = new Vector4(v[0], v[1], v[2], v.Length > 3 ? v[3] : 1f);
                }
                else if (element.Element(_d.N("float")) is XElement f)
                {
                    float value = ColladaDocument.ParseFloat(f.Value);
                    channel.Color = new Vector4(value, value, value, 1f);
                }
                var texture = element.Element(_d.N("texture"));
                if (texture != null)
                {
                    channel.Texture = ResolveTexture(texture.Attribute("texture")?.Value, newParams);
                    channel.TexCoord = texture.Attribute("texcoord")?.Value;
                }
                return channel;
            }

            float ReadFloat(string channelName, float defaultValue)
            {
                var element = shader.Element(_d.N(channelName));
                var f = element?.Element(_d.N("float"));
                return f != null ? ColladaDocument.ParseFloat(f.Value, defaultValue) : defaultValue;
            }

            var diffuse = ReadChannel("diffuse");
            var emission = ReadChannel("emission");
            var specular = ReadChannel("specular");
            var transparent = ReadChannel("transparent");
            float transparency = ReadFloat("transparency", 1f);

            // Opacity from the transparent colour and the transparency factor, as the opaque mode of the element says.
            float alpha = 1f;
            if (transparent != null || shader.Element(_d.N("transparency")) != null)
            {
                var mode = shader.Element(_d.N("transparent"))?.Attribute("opaque")?.Value ?? "A_ONE";
                var tc = transparent?.Color ?? Vector4.One;
                float luminance = tc.X * 0.2126f + tc.Y * 0.7152f + tc.Z * 0.0722f;
                switch (mode)
                {
                    case "RGB_ZERO": alpha = 1f - luminance * transparency; break;
                    case "A_ZERO": alpha = 1f - tc.W * transparency; break;
                    case "RGB_ONE": alpha = luminance * transparency; break;
                    default: alpha = tc.W * transparency; break;
                }
                if (transparent?.Texture != null && diffuse?.Texture == null)
                    alpha = 1f;
                alpha = Math.Clamp(alpha, 0f, 1f);
            }

            var baseColor = diffuse?.Color ?? (constant ? new Vector4(0, 0, 0, 1) : new Vector4(0.8f, 0.8f, 0.8f, 1f));
            if (diffuse?.Texture != null)
                baseColor = new Vector4(1, 1, 1, baseColor.W);
            if (alpha < 0.999f)
            {
                baseColor = new Vector4(baseColor.X, baseColor.Y, baseColor.Z, baseColor.W * alpha);
                material.AlphaMode = AlphaMode.Blend;
            }
            material.SetVector4(MaterialParam.BaseColor, baseColor);
            if (diffuse?.Texture != null)
            {
                material.SetTexture(MaterialParam.BaseColor, diffuse.Texture);
                material.SetTexCoord(MaterialParam.BaseColor, GetTexCoordSet(binds, diffuse.TexCoord));
            }

            if (emission != null && (emission.Texture != null || (emission.Color.HasValue && (emission.Color.Value.X > 0 || emission.Color.Value.Y > 0 || emission.Color.Value.Z > 0))))
            {
                material.SetVector4(MaterialParam.Emissive, emission.Texture != null ? Vector4.One : new Vector4(emission.Color!.Value.X, emission.Color.Value.Y, emission.Color.Value.Z, 1f));
                if (emission.Texture != null)
                {
                    material.SetTexture(MaterialParam.Emissive, emission.Texture);
                    material.SetTexCoord(MaterialParam.Emissive, GetTexCoordSet(binds, emission.TexCoord));
                }
            }

            float roughness = 1f;
            if (!constant && shader.Name.LocalName != "lambert")
            {
                if (specular?.Color != null)
                    material.SetVector4(MaterialParam.SpecularColor, specular.Color.Value);
                float shininess = ReadFloat("shininess", 0f);
                if (shininess > 0f)
                    roughness = Math.Clamp(MathF.Sqrt(2f / (shininess + 2f)), 0f, 1f);
            }
            material.SetScalar(MaterialParam.MetallicFactor, 0f);
            material.SetScalar(MaterialParam.RoughnessFactor, roughness);

            // Vendor extensions: a normal map ("bump") and the double sided flag.
            foreach (var extra in effect.Descendants(_d.N("extra")))
            {
                foreach (var bump in extra.Descendants().Where(e => e.Name.LocalName == "bump"))
                {
                    var texture = bump.Element(_d.N("texture"));
                    var normalMap = texture != null ? ResolveTexture(texture.Attribute("texture")?.Value, newParams) : null;
                    if (normalMap != null)
                    {
                        material.SetTexture(MaterialParam.Normal, normalMap);
                        material.SetTexCoord(MaterialParam.Normal, GetTexCoordSet(binds, texture!.Attribute("texcoord")?.Value));
                    }
                }
                foreach (var flag in extra.Descendants().Where(e => e.Name.LocalName == "double_sided"))
                {
                    var text = flag.Value.Trim();
                    if (text == "1" || text.Equals("true", StringComparison.OrdinalIgnoreCase))
                        material.DoubleSided = true;
                }
            }
            return material;
        }

        /// <summary>
        /// Finds the image behind the name a <c>texture</c> element gives: the sid of a sampler (which names a surface, which names an image) or an image id.
        /// </summary>
        private Texture? ResolveTexture(string? name, Dictionary<string, XElement> newParams)
        {
            if (string.IsNullOrEmpty(name))
                return null;

            XElement? sampler = null;
            string? imageId = null;
            if (newParams.TryGetValue(name!, out var parameter))
            {
                sampler = parameter.Element(_d.N("sampler2D"));
                if (sampler != null)
                {
                    var sourceSid = sampler.Element(_d.N("source"))?.Value.Trim();
                    if (sourceSid != null && newParams.TryGetValue(sourceSid, out var surfaceParam))
                    {
                        var init = surfaceParam.Element(_d.N("surface"))?.Element(_d.N("init_from"));
                        imageId = init?.Element(_d.N("ref"))?.Value.Trim() ?? init?.Value.Trim();
                    }
                    else if (sampler.Element(_d.N("instance_image")) is XElement instance)
                    {
                        imageId = instance.Attribute("url")?.Value.TrimStart('#');
                    }
                }
                else if (parameter.Element(_d.N("surface")) is XElement surface)
                {
                    var init = surface.Element(_d.N("init_from"));
                    imageId = init?.Element(_d.N("ref"))?.Value.Trim() ?? init?.Value.Trim();
                }
            }
            imageId ??= name;

            var texture = GetImage(imageId!);
            if (texture != null && sampler != null)
            {
                texture.WrapU = ToWrap(sampler.Element(_d.N("wrap_s"))?.Value);
                texture.WrapV = ToWrap(sampler.Element(_d.N("wrap_t"))?.Value);
                var filter = sampler.Element(_d.N("minfilter"))?.Value ?? sampler.Element(_d.N("magfilter"))?.Value;
                if (filter != null && filter.StartsWith("NEAREST", StringComparison.OrdinalIgnoreCase))
                    texture.Filter = TextureFilter.Nearest;
            }
            return texture;
        }

        private static TextureWrap ToWrap(string? value)
        {
            switch (value)
            {
                case "MIRROR": return TextureWrap.Mirror;
                case "CLAMP":
                case "BORDER":
                case "NONE": return TextureWrap.Clamp;
                default: return TextureWrap.Repeat;
            }
        }

        /// <summary>Loads an image of <c>library_images</c>: an embedded data URI, or a file next to the document.</summary>
        private Texture? GetImage(string imageId)
        {
            if (_images.TryGetValue(imageId, out var cached))
                return cached;
            Texture? texture = null;
            if (_d.ById.TryGetValue(imageId, out var image) && image.Name.LocalName == "image")
            {
                var init = image.Element(_d.N("init_from"));
                var uri = (init?.Element(_d.N("ref"))?.Value ?? init?.Value)?.Trim();
                if (!string.IsNullOrEmpty(uri))
                    texture = LoadTexture(uri!, ColladaDocument.Name(image) ?? "image");
            }
            _images.Add(imageId, texture);
            if (texture != null)
                _content.Add(texture);
            return texture;
        }

        private Texture? LoadTexture(string uri, string name)
        {
            if (uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            {
                int comma = uri.IndexOf(',');
                if (comma < 0 || uri.IndexOf(";base64", 0, comma, StringComparison.OrdinalIgnoreCase) < 0)
                    return null;
                try
                {
                    return new Texture(name, Convert.FromBase64String(uri.Substring(comma + 1)));
                }
                catch (FormatException)
                {
                    return null;
                }
            }
            if (_entry == null)
                return null;

            var path = uri;
            if (path.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
            {
                path = path.Substring(5).TrimStart('/');
                // "file:///C:/dir/x.png" is an absolute Windows path, "file:///dir/x.png" an absolute Unix path.
                if (!(path.Length > 1 && path[1] == ':'))
                    path = "/" + path;
            }
            path = Uri.UnescapeDataString(path).Replace('\\', '/');

            // The path as it is (relative to the document), then the file name next to the document.
            foreach (var candidate in new[] { path, path.Substring(path.LastIndexOf('/') + 1) })
            {
                try
                {
                    var neighbour = _entry.GetNeigbourEntry(candidate);
                    if (neighbour != null && neighbour.Exists)
                        return new Texture(neighbour);
                }
                catch (Exception e) when (e is IOException || e is ArgumentException || e is NotSupportedException || e is UnauthorizedAccessException)
                {
                }
            }
            return null;
        }
    }
}
