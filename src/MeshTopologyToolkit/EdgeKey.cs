using System;

namespace MeshTopologyToolkit
{
    /// <summary>An undirected edge between two vertices; the smaller index is always <see cref="A"/>.</summary>
    public readonly record struct EdgeKey
    {
        public EdgeKey(int a, int b)
        {
            A = Math.Min(a, b);
            B = Math.Max(a, b);
        }

        public int A { get; }

        public int B { get; }
    }
}
