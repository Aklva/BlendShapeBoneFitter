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

        // Inspector validation and preview use the same dependencies, including references
        // that currently make a fit invalid. Fixing those must also invalidate the cache.
        internal static BlendShapeBoneFitter[] ObserveInputs(ComputeContext context, GameObject root)
        {
            var fitters = context.GetComponentsInChildren<BlendShapeBoneFitter>(root, true);
            if (fitters.Length == 0) return fitters;

            var paths = new HashSet<Transform>();
            void ObservePath(Transform t)
            {
                if (t && paths.Add(t)) context.ObservePath(t);
            }

            foreach (var f in fitters)
            {
                context.Observe(f);
                if (!f.enabled || !f.target) continue;
                ObservePath(f.rootBone);
                ObservePath(f.endBone);
                ObservePath(f.target.transform);
                ObservePath(f.target.rootBone);
                context.Observe(f.target);
                if (f.target.sharedMesh) context.Observe(f.target.sharedMesh);
            }
            foreach (var r in context.GetComponentsInChildren<SkinnedMeshRenderer>(root, true))
            {
                var bones = context.Observe(r, renderer => renderer.bones, Enumerable.SequenceEqual);
                foreach (var bone in bones) ObservePath(bone);
            }
            return fitters;
        }

        public ImmutableList<RenderGroup> GetTargetGroups(ComputeContext context)
        {
            var groups = ImmutableList.CreateBuilder<RenderGroup>();
            foreach (var root in context.GetAvatarRoots())
            foreach (var f in ObserveInputs(context, root))
            {
                if (!f.enabled || !f.target) continue;
                if (Fit.Calculate(f, root.transform, out var fit) == null && fit != null)
                    groups.Add(RenderGroup.For(f.target).WithData(fit, ReferenceEquals));
            }
            return groups.ToImmutable();
        }

        public Task<IRenderFilterNode> Instantiate(RenderGroup group,
            IEnumerable<(Renderer, Renderer)> proxyPairs, ComputeContext context)
        {
            var (original, proxy) = proxyPairs.Single();
            return Task.FromResult<IRenderFilterNode>(new Node((SkinnedMeshRenderer)original,
                (SkinnedMeshRenderer)proxy, group.GetData<Fit>()));
        }

        internal sealed class Node : IRenderFilterNode
        {
            readonly Mesh mesh;
            readonly Bounds bounds;
            readonly (Transform source, Transform parent, Transform shadow, Vector3 step)[] joints;

            internal Node(SkinnedMeshRenderer source, SkinnedMeshRenderer proxy, Fit fit)
            {
                var manager = PreviewContext.Instance.ShadowBoneManager;
                joints = fit.Local.Select(pair =>
                    (pair.Key, pair.Key.parent, manager.GetBone(pair.Key), pair.Value)).ToArray();
                if (source.rootBone && fit.Local.Keys.Any(t => source.rootBone.IsChildOf(t)))
                    manager.GetBone(source.rootBone);
                mesh = fit.Copy(proxy.sharedMesh);
                bounds = fit.Bounds;
            }

            public RenderAspects WhatChanged => RenderAspects.Mesh | RenderAspects.Shapes;

            public void OnFrame(Renderer original, Renderer proxy)
            {
                // Old nodes may receive a frame while a hierarchy change is being processed.
                foreach (var joint in joints)
                    if (!joint.source || !joint.shadow || !joint.parent || joint.source.parent != joint.parent)
                        return;

                // NDMF synchronizes shadows at frame start. Set absolute positions so repeated
                // camera passes cannot compound the correction. Downstream mesh copies stay valid.
                foreach (var joint in joints)
                    joint.shadow.localPosition = joint.source.localPosition + joint.step;
                var renderer = (SkinnedMeshRenderer)proxy;
                renderer.sharedMesh = mesh;
                renderer.localBounds = bounds;
            }

            public void Dispose() => Object.DestroyImmediate(mesh);
        }
    }
}
