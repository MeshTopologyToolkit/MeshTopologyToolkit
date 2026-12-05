using System;
using System.Collections.Generic;

namespace MeshTopologyToolkit
{
    public class Node
    {
        public Node(string? name = null)
        {
            Name = name;
        }
        public string? Name { get; set; }

        private List<Node> _children = new List<Node>();

        public Node? _parent;

        public ITransform Transform { get; set; } = TRSTransform.Identity;

        public MeshReference? Mesh { get; set; }

        /// <summary>
        /// The current weights of the morph targets of <see cref="Mesh"/>, one per target; null means all zero.
        /// Animations write it, renderers read it.
        /// </summary>
        public float[]? MorphWeights { get; set; }

        public IReadOnlyList<Node> Children => _children;

        public Node? Parent => _parent;

        public void AddChild(Node child)
        {
            child.Detach();
            _children.Add(child);
            child._parent = this;
        }

        public void Detach()
        {
            if (_parent != null)
            {
                _parent._children.Remove(this);
                _parent = null;
            }
        }

        public ITransform GetWorldSpaceTransform()
        {
            if (_parent == null)
                return Transform;

            // The whole chain of parents, not only the nearest one.
            return _parent.GetWorldSpaceTransform().Combine(Transform);
        }

        public override string ToString()
        {
            if (Name != null)
                return $"Node \"{Name}\"";
            return "Node";
        }

        public IEnumerable<Node> VisitAllChildren()
        {
            foreach (var child in _children)
            {
                yield return child;
                foreach (var grandChild in child.VisitAllChildren())
                    yield return grandChild;
            }
        }

    }
}
