using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Aklva.BlendShapeBoneFitter.Tests")]

namespace Aklva.BlendShapeBoneFitter
{
    internal sealed class Fit
    {
        internal readonly Dictionary<Transform, Vector3> Local;
        internal readonly Matrix4x4[] Poses;
        internal readonly Bounds Bounds;

        Fit(Matrix4x4[] poses, Bounds bounds, Dictionary<Transform, Vector3> local)
        {
            Poses = poses;
            Bounds = bounds;
            Local = local;
        }

        internal static string Calculate(BlendShapeBoneFitter f, Transform avatar, out Fit fit, bool validateOnly = false)
        {
            fit = null;
            var r = f.target;
            if (!r || !r.sharedMesh || !r.transform.IsChildOf(avatar))
                return "同じアバター内のメッシュ付き Renderer を指定してください。";
            if (avatar.GetComponentsInChildren<BlendShapeBoneFitter>(true).Any(x => x != f && x.enabled && x.target == r))
                return "同じ Renderer に複数の補正が指定されています。";
            var mesh = r.sharedMesh;
            if (!mesh.isReadable) return "Mesh の Read/Write を有効にしてください。";
            int shape = mesh.GetBlendShapeIndex(f.blendShape ?? "");
            if (shape < 0) return "対象の BlendShape を選択してください。";
            if (!f.rootBone || !f.endBone || !f.rootBone.IsChildOf(avatar) ||
                !f.endBone.IsChildOf(f.rootBone) || f.endBone == f.rootBone)
                return "Root とその子孫の End を指定してください。";

            var bones = r.bones;
            var poses = mesh.bindposes;
            if (bones.Length != poses.Length) return "ボーンと bindposes の数が一致しません。";
            var chain = new List<int>();
            for (var b = f.endBone; b != f.rootBone.parent; b = b.parent)
            {
                int i = Array.IndexOf(bones, b);
                if (i < 0 || Array.LastIndexOf(bones, b) != i || poses[i].determinant == 0)
                    return "各関節には一意なバインド姿勢が必要です。";
                chain.Add(i);
            }
            chain.Reverse();
            int parent = Array.IndexOf(bones, f.rootBone.parent);
            if (!f.rootBone.parent || r.transform.IsChildOf(f.rootBone))
                return "Renderer とアバターのルートを含まないチェーンを指定してください。";
            if (parent < 0 && f.rootBone.parent != r.transform)
                return "Root の親を Renderer またはそのスキンボーンにしてください。";
            if (bones.Any(b => b && b.IsChildOf(f.rootBone) && !chain.Contains(Array.IndexOf(bones, b))))
                return "範囲外のスキンボーンが Root 配下にあります。分岐を避け、末端まで指定してください。";
            foreach (var other in avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if (other != r && other.bones.Any(b => b && b.IsChildOf(f.rootBone)))
                    return "別の Renderer とボーンを共有しています。専用のチェーンを指定してください。";

            float weight = r.GetBlendShapeWeight(shape);
            if (weight == 0) return null;
            int last = mesh.GetBlendShapeFrameCount(shape) - 1;
            if (last < 0 || mesh.GetBlendShapeFrameWeight(shape, 0) <= 0 ||
                !(weight > 0 && weight <= mesh.GetBlendShapeFrameWeight(shape, last)))
                return "正のフレームと 0 ～ 最終フレームの値に対応しています。";

            if (validateOnly) return null;
            var vertices = mesh.vertices;
            var delta = Displacements(mesh, shape, weight);
            var counts = mesh.GetBonesPerVertex();
            if (counts.Length != vertices.Length) return "スキニングウェイトがありません。";
            var weights = mesh.GetAllBoneWeights();
            var points = chain.Select(i => poses[i].inverse.MultiplyPoint3x4(Vector3.zero)).ToArray();
            var originalBounds = r.localBounds;
            var bounds = originalBounds;
            var previous = Vector3.zero;
            var local = new Dictionary<Transform, Vector3>();
            for (int j = 0; j < chain.Count; j++)
            {
                int index = chain[j];
                float span = Vector3.Distance(points[j], points[j == 0 ? 1 : j - 1]);
                if (!(span > 0)) return "隣接する関節の位置が重なっています。";
                // Normalize distances by the nearby segment length. Favor a thin
                // cross section while retaining samples on both sides of the joint.
                var axis = (points[Math.Min(j + 1, chain.Count - 1)] - points[Math.Max(0, j - 1)]).normalized;
                var samples = new Regression();
                for (int v = 0, k = 0; v < vertices.Length; v++)
                {
                    float influence = 0;
                    for (int end = k + counts[v]; k < end; k++)
                    {
                        var w = weights[k];
                        if (w.boneIndex == index || (j > 0 && w.boneIndex == chain[j - 1]) ||
                            (j + 1 < chain.Count && w.boneIndex == chain[j + 1]))
                            influence += w.weight;
                    }
                    if (influence == 0) continue;
                    var x = (vertices[v] - points[j]) / span;
                    float axial = Vector3.Dot(x, axis);
                    if (Mathf.Abs(axial) > 1.5f) continue;
                    float distance = 1 + x.sqrMagnitude + 32 * axial * axial;
                    samples.Add(x, delta[v], influence / (distance * distance));
                }
                if (!samples.Estimate(out var offset))
                    return bones[index].name + " 付近に十分な頂点がありません。";
                local.Add(bones[index], parent < 0 ? offset : poses[parent].MultiplyVector(offset - previous));
                poses[index] *= Matrix4x4.Translate(-offset);
                previous = offset;
                parent = index;
            }
            var root = Array.IndexOf(bones, r.rootBone);
            var basis = root >= 0 ? poses[root] : Matrix4x4.identity;
            foreach (var d in delta)
            {
                var shift = basis.MultiplyVector(d);
                bounds.Encapsulate(originalBounds.min + shift);
                bounds.Encapsulate(originalBounds.max + shift);
            }
            fit = new Fit(poses, bounds, local);
            return null;
        }

        static Vector3[] Displacements(Mesh mesh, int shape, float weight)
        {
            int frame = 0;
            while (mesh.GetBlendShapeFrameWeight(shape, frame) < weight) frame++;
            var a = new Vector3[mesh.vertexCount];
            var b = new Vector3[a.Length];
            if (frame > 0) mesh.GetBlendShapeFrameVertices(shape, frame - 1, a, null, null);
            mesh.GetBlendShapeFrameVertices(shape, frame, b, null, null);
            float start = frame == 0 ? 0 : mesh.GetBlendShapeFrameWeight(shape, frame - 1);
            float t = (weight - start) / (mesh.GetBlendShapeFrameWeight(shape, frame) - start);
            for (int i = 0; i < a.Length; i++) a[i] = Vector3.Lerp(a[i], b[i], t);
            return a;
        }

        internal Mesh Copy(Mesh original)
        {
            var mesh = UnityEngine.Object.Instantiate(original);
            mesh.name = original.name;
            mesh.bindposes = Poses;
            return mesh;
        }

        internal void Apply(SkinnedMeshRenderer renderer)
        {
            renderer.sharedMesh = Copy(renderer.sharedMesh);
            renderer.localBounds = Bounds;
            foreach (var pair in Local) pair.Key.localPosition += pair.Value;
        }

        // Weighted affine fit d(x) = offset + A x, with x relative to the joint.
        // Centering removes the intercept. A small ridge leaves flat samples usable.
        struct Regression
        {
            float total;
            int count;
            Vector3 position, displacement;
            Matrix4x4 covariance, cross;

            internal void Add(Vector3 x, Vector3 d, float w)
            {
                count++;
                total += w;
                position += w * x;
                displacement += w * d;
                for (int i = 0; i < 3; i++)
                {
                    covariance.SetColumn(i, covariance.GetColumn(i) + (Vector4)(x * (w * x[i])));
                    cross.SetColumn(i, cross.GetColumn(i) + (Vector4)(d * (w * x[i])));
                }
            }

            internal bool Estimate(out Vector3 offset)
            {
                offset = default;
                if (count < 3 || total <= 0) return false;
                position /= total;
                displacement /= total;
                for (int i = 0; i < 3; i++)
                {
                    covariance.SetColumn(i, covariance.GetColumn(i) / total - (Vector4)(position * position[i]));
                    covariance[i, i] += 0.00001f;
                    cross.SetColumn(i, cross.GetColumn(i) / total - (Vector4)(displacement * position[i]));
                }
                covariance.m33 = 1;
                offset = displacement - cross.MultiplyVector(covariance.inverse.MultiplyVector(position));
                return float.IsFinite(offset.sqrMagnitude);
            }
        }
    }
}
