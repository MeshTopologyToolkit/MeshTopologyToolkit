using SharpGLTF.Geometry;
using SharpGLTF.Materials;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;

namespace MeshTopologyToolkit.Gltf
{
    internal class CustomMeshBuilder : IMeshBuilder<MaterialBuilder>
    {
        private List<IPrimitiveReader<MaterialBuilder>> _primitives = new List<IPrimitiveReader<MaterialBuilder>>();

        public CustomMeshBuilder(string name, UnifiedIndexedMesh sourceMesh, IReadOnlyList<MaterialBuilder> materials, bool skinned = false)
        {
            Name = name;
            Materials = materials;

            // The glTF convention for naming the morph targets of a mesh.
            if (sourceMesh.MorphTargets.Count > 0 && sourceMesh.MorphTargets.Any(_ => _.Name != null))
            {
                var names = new JsonArray();
                foreach (var target in sourceMesh.MorphTargets)
                    names.Add(JsonValue.Create(target.Name ?? string.Empty));
                ((JsonObject)Extras)["targetNames"] = names;
            }

            for (int i = 0; i < sourceMesh.DrawCalls.Count; i++)
            {
                MeshDrawCall drawCall = sourceMesh.DrawCalls[i];
                _primitives.Add(new CustomPrimitiveReader(sourceMesh, drawCall, materials[i], skinned));
            }
        }

        public string Name { get; set; }

        public JsonNode Extras { get; set; } = new JsonObject();

        public bool IsEmpty => _primitives.Count == 0;

        public IEnumerable<MaterialBuilder> Materials { get; set; }

        public IReadOnlyCollection<IPrimitiveReader<MaterialBuilder>> Primitives => _primitives;

        public IMeshBuilder<MaterialBuilder> Clone(Func<MaterialBuilder, MaterialBuilder>? materialCloneCallback = null)
        {
            throw new NotImplementedException();
        }

        public IMorphTargetBuilder UseMorphTarget(int index)
        {
            throw new NotImplementedException();
        }

        public IPrimitiveBuilder UsePrimitive(MaterialBuilder material, int primitiveVertexCount = 3)
        {
            throw new NotImplementedException();
        }

        public void Validate()
        {
        }
    }
}