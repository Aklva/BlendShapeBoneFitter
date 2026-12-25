using System;
using System.Linq;
using nadena.dev.ndmf;
using UnityEngine;

[assembly: ExportsPlugin(typeof(Aklva.BlendShapeBoneFitter.FitterPlugin))]

namespace Aklva.BlendShapeBoneFitter
{
    [RunsOnAllPlatforms]
    public sealed class FitterPlugin : Plugin<FitterPlugin>
    {
        public override string QualifiedName => "io.github.aklva.blendshape-bone-fitter";
        public override string DisplayName => "BlendShape Bone Fitter";

        protected override void Configure()
        {
            InPhase(BuildPhase.Resolving)
                .BeforePlugin("nadena.dev.modular-avatar")
                .Run("Fit bone chains", context =>
                {
                    var root = context.AvatarRootObject;
                    var components = root.GetComponentsInChildren<BlendShapeBoneFitter>(true);
                    var plans = components.Where(f => f.enabled).Select(f =>
                    {
                        var error = Fit.Calculate(f, root.transform, out var fit);
                        if (error != null) throw new InvalidOperationException(f.name + ": " + error);
                        return (f.target, fit);
                    }).ToArray();

                    foreach (var (renderer, fit) in plans)
                    {
                        if (fit == null) continue;
                        fit.Apply(renderer);
                        context.AssetSaver.SaveAsset(renderer.sharedMesh);
                    }
                    foreach (var component in components) UnityEngine.Object.DestroyImmediate(component);
                }).PreviewingWith(new FitPreview());
        }
    }
}
