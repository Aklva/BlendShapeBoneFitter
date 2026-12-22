using System.Linq;
using NUnit.Framework;
using UnityEngine;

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
        public void PreviewMatchesBentBuildWithoutMovingSource()
        {
            bones[1].localRotation = Quaternion.Euler(0, 30, 0);
            bones[1].localScale = Vector3.one * .7f;
            var before = bones[3].position;
            var proxy = new GameObject().AddComponent<SkinnedMeshRenderer>();
            proxy.transform.SetParent(avatar.transform, false);
            var fit = Calculate();
            var baked = new Mesh();
            using var node = new FitPreview.Node(renderer, fit);
            try
            {
                proxy.bones = bones;
                node.OnFrame(renderer, proxy);
                proxy.SetBlendShapeWeight(0, 100);
                proxy.BakeMesh(baked);
                var preview = baked.vertices;
                Assert.AreEqual(before, bones[3].position);
                fit.Apply(renderer);
                renderer.BakeMesh(baked);
                Assert.Less(preview.Zip(baked.vertices, Vector3.Distance).Max(), .00001f);
            }
            finally { Object.DestroyImmediate(baked); }
        }
    }
}
