using System.Collections.Generic;
using System.Linq;
using nadena.dev.ndmf;
using nadena.dev.ndmf.platform;
using nadena.dev.ndmf.preview;
using nadena.dev.ndmf.runtime.components;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Undo = UnityEditor.Undo;

namespace Aklva.BlendShapeBoneFitter.Tests
{
    public class FitTests
    {
        GameObject avatar;
        SkinnedMeshRenderer renderer;
        BlendShapeBoneFitter fitter;
        Mesh mesh;
        Transform[] bones;

        [SetUp]
        public void SetUp()
        {
            avatar = new GameObject("Avatar");
            renderer = avatar.AddComponent<SkinnedMeshRenderer>();
            bones = new Transform[4];
            var centers = new[] { Vector3.zero, Vector3.right, new Vector3(3, 1, 0), new Vector3(4, 2, 1) };
            for (int i = 0; i < bones.Length; i++)
            {
                bones[i] = new GameObject().transform;
                bones[i].parent = i == 0 ? avatar.transform : bones[i - 1];
                bones[i].position = centers[i];
            }
            var ring = new[] { Vector3.up, Vector3.down, Vector3.forward, Vector3.back, Vector3.left, Vector3.right };
            var vertices = centers.Skip(1).SelectMany(c => ring.Select(x => c + x * .2f)).ToArray();
            mesh = new Mesh
            {
                vertices = vertices,
                bindposes = bones.Select(b => b.worldToLocalMatrix).ToArray(),
                boneWeights = vertices.Select((v, i) => new BoneWeight { boneIndex0 = i < 6 ? 1 : 2, weight0 = 1 }).ToArray()
            };
            mesh.triangles = Enumerable.Range(0, vertices.Length).ToArray();
            var delta = vertices.Select(v => new Vector3(.25f, -.1f, .2f) * v.x).ToArray();
            mesh.AddBlendShapeFrame("Stretch", 40, delta.Select(d => d * .1f).ToArray(), null, null);
            mesh.AddBlendShapeFrame("Stretch", 100, delta, null, null);
            renderer.sharedMesh = mesh;
            renderer.bones = bones;
            renderer.rootBone = bones[0];
            fitter = avatar.AddComponent<BlendShapeBoneFitter>();
            fitter.target = renderer;
            fitter.blendShape = "Stretch";
            fitter.rootBone = bones[1];
            fitter.endBone = bones[3];
            avatar.transform.rotation = Quaternion.Euler(20, 40, 60);
            avatar.transform.localScale = new Vector3(2, .7f, 1);
            renderer.SetBlendShapeWeight(0, 100);
        }

        [TearDown]
        public void TearDown()
        {
            if (renderer.sharedMesh != mesh) Object.DestroyImmediate(renderer.sharedMesh);
            Object.DestroyImmediate(mesh);
            Object.DestroyImmediate(avatar);
        }

        Fit Calculate()
        {
            Assert.IsNull(Fit.Calculate(fitter, avatar.transform, out var fit));
            return fit;
        }

        void SetTwoJointMesh(Vector3[] vertices, Vector3[] delta)
        {
            renderer.sharedMesh = null;
            mesh.ClearBlendShapes();
            mesh.Clear();
            mesh.vertices = vertices;
            mesh.bindposes = new[] { Matrix4x4.identity, Matrix4x4.Translate(Vector3.left) };
            mesh.boneWeights = vertices.Select(_ => new BoneWeight { boneIndex0 = 1, weight0 = 1 }).ToArray();
            mesh.triangles = Enumerable.Range(0, vertices.Length / 3 * 3).ToArray();
            mesh.AddBlendShapeFrame("Stretch", 100, delta, null, null);
            renderer.sharedMesh = mesh;
            renderer.bones = new[] { bones[0], bones[1] };
            renderer.rootBone = fitter.rootBone = bones[0];
            fitter.endBone = bones[1];
            renderer.SetBlendShapeWeight(0, 100);
        }

        [TestCase(128)]
        [TestCase(512)]
        [TestCase(1024)]
        public void ConstantTranslationOnThinRing(int count)
        {
            var ring = new Vector3[count];
            for (int i = 0; i < count / 2; i++)
            {
                var angle = 2 * System.Math.PI * i / count;
                var y = (float)(.125 * System.Math.Cos(angle));
                var z = (float)(.125 * System.Math.Sin(angle));
                ring[2 * i] = new Vector3(.88f, -y, -z);
                ring[2 * i + 1] = new Vector3(.88f, y, z);
            }
            var delta = Vector3.right * .1f;
            SetTwoJointMesh(ring, Enumerable.Repeat(delta, count).ToArray());
            Calculate().Apply(renderer);
            Assert.Less(Vector3.Distance(bones[0].localPosition, delta), .00001f);
            Assert.Less(Vector3.Distance(bones[1].localPosition, Vector3.right), .00001f);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void MovingBoundsOriginKeepsUnchangedVerticesVisible(bool useChild)
        {
            var vertices = new[] { -2 * Vector3.right, Vector3.up, Vector3.down, Vector3.forward,
                Vector3.right, Vector3.right + Vector3.up };
            SetTwoJointMesh(vertices, vertices.Select(v => v.x < 0 ? Vector3.zero : .5f * Vector3.right).ToArray());
            if (useChild)
            {
                var anchor = new GameObject("Bounds anchor").transform;
                anchor.SetParent(bones[0], false);
                renderer.rootBone = anchor;
            }
            renderer.localBounds = new Bounds(new Vector3(-.5f, 0, 0), new Vector3(3, 3, 3));
            var stationary = avatar.transform.TransformPoint(vertices[0]);
            Calculate().Apply(renderer);
            Assert.AreEqual(.5f, bones[0].localPosition.x, .00001f);
            var local = renderer.rootBone.InverseTransformPoint(stationary);
            Assert.LessOrEqual(renderer.localBounds.min.x, local.x + .00001f);
        }

        [Test]
        public void RejectsSingularParentPose()
        {
            var poses = mesh.bindposes;
            poses[0] = Matrix4x4.Scale(new Vector3(1, 0, 1));
            mesh.bindposes = poses;
            Assert.IsNotNull(Fit.Calculate(fitter, avatar.transform, out var fit));
            Assert.IsNull(fit);
        }

        [Test]
        public void RejectsAmbiguousParentPose()
        {
            mesh.bindposes = mesh.bindposes.Append(Matrix4x4.identity).ToArray();
            renderer.bones = bones.Append(bones[0]).ToArray();
            Assert.IsNotNull(Fit.Calculate(fitter, avatar.transform, out var fit));
            Assert.IsNull(fit);
        }

        [Test]
        public void ZeroSkipsChainAndConflictChecks()
        {
            renderer.SetBlendShapeWeight(0, 0);
            var other = new GameObject().AddComponent<SkinnedMeshRenderer>();
            other.transform.SetParent(avatar.transform, false);
            other.bones = bones;
            Assert.IsNull(Calculate());
            fitter.endBone = null;
            Assert.IsNull(Calculate());
        }

        [Test]
        public void ZeroSkipsCopy()
        {
            renderer.SetBlendShapeWeight(0, 0);
            Assert.IsNull(Calculate());
            Assert.AreSame(mesh, renderer.sharedMesh);
        }

        [TestCase(40, .1f)]
        [TestCase(70, .55f)]
        [TestCase(100, 1f)]
        public void MovesEachJointOnce(float weight, float factor)
        {
            renderer.SetBlendShapeWeight(0, weight);
            var poses = mesh.bindposes;
            var before = bones.Select(b => b.position).ToArray();
            Calculate().Apply(renderer);
            for (int i = 1; i < bones.Length; i++)
            {
                var expected = avatar.transform.TransformVector(new Vector3(.25f, -.1f, .2f) *
                    (poses[i].inverse.m03 * factor));
                Assert.Less((bones[i].position - before[i] - expected).magnitude, .001f);
            }
            Assert.AreNotSame(mesh, renderer.sharedMesh);
            CollectionAssert.AreEqual(poses, mesh.bindposes);
            CollectionAssert.AreEqual(mesh.boneWeights, renderer.sharedMesh.boneWeights);
            Assert.AreEqual(2, renderer.sharedMesh.GetBlendShapeFrameCount(0));
        }

        [TestCase(0f)]
        [TestCase(-.15f)]
        public void RadialExpansionAndShortening(float stretch)
        {
            mesh.ClearBlendShapes();
            var delta = mesh.vertices.Select(v => new Vector3(v.x * stretch, 0, .5f * v.z)).ToArray();
            mesh.AddBlendShapeFrame("Stretch", 100, delta, null, null);
            var expected = new Vector3(4 * stretch, 0, .5f);
            var before = bones[3].position;
            Calculate().Apply(renderer);
            Assert.Less((bones[3].position - before - avatar.transform.TransformVector(expected)).magnitude, .001f);
            Assert.Less((avatar.transform.InverseTransformPoint(bones[1].position) -
                Vector3.right * (1 + stretch)).magnitude, .001f);
        }

        [Test]
        public void BakePreservesSurface()
        {
            var baked = new Mesh();
            try
            {
                renderer.BakeMesh(baked);
                var before = baked.vertices;
                Calculate().Apply(renderer);
                renderer.BakeMesh(baked);
                Assert.Less(before.Zip(baked.vertices, Vector3.Distance).Max(), .00001f);
            }
            finally { Object.DestroyImmediate(baked); }
        }

        [Test]
        public void RejectsSharedBonesButAllowsSharedMesh()
        {
            var other = new GameObject().AddComponent<SkinnedMeshRenderer>();
            other.transform.parent = avatar.transform;
            other.sharedMesh = mesh;
            other.bones = bones;
            Assert.IsNotNull(Fit.Calculate(fitter, avatar.transform, out var fit));
            Assert.IsNull(fit);
            other.bones = new Transform[0];
            Calculate().Apply(renderer);
            Assert.AreSame(mesh, other.sharedMesh);
            Assert.AreEqual(Vector3.zero, other.transform.localPosition);
        }

        [Test]
        public void RejectsInvalidChain()
        {
            fitter.endBone = bones[0];
            Assert.IsNotNull(Fit.Calculate(fitter, avatar.transform, out var fit));
            Assert.IsNull(fit);
            Assert.AreSame(mesh, renderer.sharedMesh);
        }

        [Test]
        public void InactiveShapeDoesNotConflictWithActiveFit()
        {
            mesh.AddBlendShapeFrame("Idle", 100, mesh.vertices, null, null);
            var idle = avatar.AddComponent<BlendShapeBoneFitter>();
            idle.target = renderer;
            idle.blendShape = "Idle";
            renderer.SetBlendShapeWeight(1, 0);
            Assert.IsNotNull(Calculate());
            renderer.SetBlendShapeWeight(1, 10);
            Assert.IsNotNull(Fit.Calculate(fitter, avatar.transform, out _));
        }

        [Test]
        public void InspectorReportsInsufficientSamples()
        {
            var context = new ComputeContext("Sparse fit");
            try
            {
                mesh.boneWeights = mesh.vertices.Select((v, i) =>
                    new BoneWeight { boneIndex0 = i < 2 ? 1 : 0, weight0 = 1 }).ToArray();
                var error = Fit.Calculate(fitter, avatar.transform, out _);
                Assert.IsNotNull(error);
                Assert.AreEqual(error, FitterInspector.Validate(fitter, context));
            }
            finally { context.Invalidate(); }
        }

        [Test]
        public void InspectorChecksTheAvatarUnderACommonSceneParent()
        {
            var container = new GameObject("Scene");
            var context = new ComputeContext("Avatar boundary");
            try
            {
                avatar.transform.SetParent(container.transform, false);
                avatar.AddComponent<NDMFAvatarRoot>();
                var sibling = new GameObject("Sibling");
                sibling.transform.SetParent(container.transform, false);
                sibling.AddComponent<NDMFAvatarRoot>();
                var misplaced = sibling.AddComponent<BlendShapeBoneFitter>();
                misplaced.target = renderer;
                misplaced.blendShape = fitter.blendShape;
                misplaced.rootBone = fitter.rootBone;
                misplaced.endBone = fitter.endBone;
                fitter.enabled = false;
                Assert.IsNull(Fit.Calculate(misplaced, container.transform, out _));
                Assert.IsNotNull(FitterInspector.Validate(misplaced, context));
            }
            finally
            {
                context.Invalidate();
                avatar.transform.SetParent(null, false);
                Object.DestroyImmediate(container);
            }
        }

        [Test]
        public void GenericBuildAppliesFitAndRemovesSettings()
        {
            avatar.AddComponent<NDMFAvatarRoot>();
            var expected = bones[1].localPosition + Calculate().Local[bones[1]];
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var context = AvatarProcessor.ProcessAvatar(avatar, GenericPlatform.Instance);
            Assert.IsTrue(context.Successful);
            Assert.IsFalse(fitter);
            Assert.AreNotSame(mesh, renderer.sharedMesh);
            Assert.Less(Vector3.Distance(expected, bones[1].localPosition), .00001f);
        }

        [UnityTest]
        public System.Collections.IEnumerator PreviewInvalidatesOnSharedBonesAndReparenting()
        {
            avatar.AddComponent<NDMFAvatarRoot>();
            var other = new GameObject("Other").AddComponent<SkinnedMeshRenderer>();
            other.transform.SetParent(avatar.transform, false);
            yield return null;

            var filter = new FitPreview();
            var context = new ComputeContext("Track shared bones");
            try
            {
                bool HasFit() => filter.GetTargetGroups(context).Any(g => g.Renderers.Contains(renderer));
                Assert.IsTrue(HasFit());
                Undo.RecordObject(other, "Share fitted bones");
                other.bones = bones;
                Undo.FlushUndoRecordObjects();
                for (int i = 0; i < 30 && !context.IsInvalidated; i++) yield return null;
                Assert.IsTrue(context.IsInvalidated, "Sharing must invalidate the active fit.");

                context = new ComputeContext("Track unsharing");
                Assert.IsFalse(HasFit());
                Undo.RecordObject(other, "Unshare fitted bones");
                other.bones = new Transform[0];
                Undo.FlushUndoRecordObjects();
                for (int i = 0; i < 30 && !context.IsInvalidated; i++) yield return null;
                Assert.IsTrue(context.IsInvalidated, "Removing the conflict must restore the fit.");

                context = new ComputeContext("Track reparenting");
                Assert.IsTrue(HasFit());
                Undo.SetTransformParent(bones[3], bones[0], "Move fitted bone");
                for (int i = 0; i < 30 && !context.IsInvalidated; i++) yield return null;
                Assert.IsTrue(context.IsInvalidated, "Reparenting must invalidate the old path.");
                context = new ComputeContext("Check new chain");
                Assert.IsFalse(HasFit());
            }
            finally
            {
                context.Invalidate();
                Undo.ClearUndo(other);
                Undo.ClearUndo(bones[3]);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void BentPreviewMatchesBuildAfterMeshCopy(bool downstreamCopy)
        {
            var fit = Calculate();
            var proxy = new GameObject("Proxy").AddComponent<SkinnedMeshRenderer>();
            proxy.transform.SetParent(avatar.transform, false);
            proxy.sharedMesh = mesh;
            proxy.bones = bones;
            proxy.rootBone = renderer.rootBone;
            var baked = new Mesh();
            Mesh copy = null;
            try
            {
                using var fixture = new ShadowBoneTestFixture();
                using var scope = new PreviewContext { ShadowBoneManager = fixture.Handle }.Activate();
                var renderers = new Dictionary<Renderer, Renderer> { [renderer] = proxy };
                using var node = fixture.ExecuteInStageSync(renderers, () => new FitPreview.Node(renderer, proxy, fit));
                node.OnFrame(renderer, proxy);
                Assert.AreNotSame(bones[1], proxy.bones[1]);
                if (downstreamCopy) copy = Object.Instantiate(proxy.sharedMesh);

                bones[1].localRotation = Quaternion.Euler(0, 90, 0);
                bones[1].localScale = Vector3.one * .7f;
                var before = bones[3].position;
                fixture.SyncPoses();
                node.OnFrame(renderer, proxy);
                node.OnFrame(renderer, proxy);
                if (copy) proxy.sharedMesh = copy;
                proxy.SetBlendShapeWeight(0, 100);
                proxy.BakeMesh(baked);
                var preview = baked.vertices;
                Assert.AreEqual(before, bones[3].position);
                Assert.AreSame(mesh, renderer.sharedMesh);

                fit.Apply(renderer);
                renderer.BakeMesh(baked);
                Assert.AreEqual(mesh.vertexCount, preview.Length);
                Assert.Less(preview.Zip(baked.vertices, Vector3.Distance).Max(), .00001f);

                bones[1].SetParent(null, false);
                try { Assert.DoesNotThrow(() => node.OnFrame(renderer, proxy)); }
                finally { bones[1].SetParent(bones[0], false); }
            }
            finally
            {
                if (proxy) Object.DestroyImmediate(proxy.gameObject);
                if (copy) Object.DestroyImmediate(copy);
                Object.DestroyImmediate(baked);
            }
        }
    }
}
