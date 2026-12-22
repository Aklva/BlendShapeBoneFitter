using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading.Tasks;
using nadena.dev.ndmf.preview;
using UnityEngine;

namespace Aklva.BlendShapeBoneFitter
{
    internal sealed class FitPreview : IRenderFilter
    {
        static readonly TogglablePreviewNode Toggle = TogglablePreviewNode.Create(
            () => "BlendShape Bone Fitter", "io.github.aklva.blendshape-bone-fitter/preview", true);

        public IEnumerable<TogglablePreviewNode> GetPreviewControlNodes() { yield return Toggle; }
        public bool IsEnabled(ComputeContext context) => context.Observe(Toggle.IsEnabled);

        public ImmutableList<RenderGroup> GetTargetGroups(ComputeContext context)
        {
            var groups = ImmutableList.CreateBuilder<RenderGroup>();
            foreach (var root in context.GetAvatarRoots())
            foreach (var f in context.GetComponentsInChildren<BlendShapeBoneFitter>(root, true))
            {
                context.Observe(f);
                if (!f.enabled || !f.target) continue;
                context.Observe(f.target);
                if (f.target.sharedMesh) context.Observe(f.target.sharedMesh);
                if (Fit.Calculate(f, root.transform, out var fit) == null && fit != null)
                    groups.Add(RenderGroup.For(f.target).WithData(fit, ReferenceEquals));
            }
            return groups.ToImmutable();
        }

        public Task<IRenderFilterNode> Instantiate(RenderGroup group,
            IEnumerable<(Renderer, Renderer)> proxyPairs, ComputeContext context)
        {
            var source = (SkinnedMeshRenderer)proxyPairs.Single().Item1;
            return Task.FromResult<IRenderFilterNode>(new Node(source, group.GetData<Fit>()));
        }

        internal sealed class Node : IRenderFilterNode
        {
            readonly Fit fit;
            readonly Mesh mesh;
            readonly Matrix4x4[] poses;
            readonly Transform[] bones;

            internal Node(SkinnedMeshRenderer source, Fit fit)
            {
                this.fit = fit;
                mesh = fit.Copy(source.sharedMesh);
                poses = mesh.bindposes;
                bones = source.bones;
            }

            public RenderAspects WhatChanged => RenderAspects.Mesh;

            public void OnFrame(Renderer original, Renderer proxy)
            {
                // B' = Translate(worldShift) * B. Fold B^-1 B' into the preview
                // bind pose so the editor's transforms and physics stay untouched.
                for (int i = 0; i < bones.Length; i++)
                {
                    var b = bones[i];
                    if (!b || !fit.Local.ContainsKey(b)) continue;
                    var shift = Vector3.zero;
                    for (var t = b; t && fit.Local.TryGetValue(t, out var step); t = t.parent)
                        shift += t.parent.TransformVector(step);
                    poses[i] = Matrix4x4.Translate(b.InverseTransformVector(shift)) * fit.Poses[i];
                }
                mesh.bindposes = poses;
                var renderer = (SkinnedMeshRenderer)proxy;
                renderer.sharedMesh = mesh;
                renderer.localBounds = fit.Bounds;
            }

            public void Dispose() => Object.DestroyImmediate(mesh);
        }
    }
}
