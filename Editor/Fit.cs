using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Mathematics;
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

        internal static string Calculate(BlendShapeBoneFitter f, Transform avatar, out Fit fit)
        {
            fit = null;
            var r = f.target;
            if (!r || !r.sharedMesh || !r.transform.IsChildOf(avatar))
                return "同じアバター内のメッシュ付き Renderer を指定してください。";
            var mesh = r.sharedMesh;
            int shape = mesh.GetBlendShapeIndex(f.blendShape ?? "");
            if (shape < 0) return "対象の BlendShape を選択してください。";
            float weight = r.GetBlendShapeWeight(shape);
            if (weight == 0) return null;
            if (!mesh.isReadable) return "Mesh の Read/Write を有効にしてください。";
            foreach (var other in avatar.GetComponentsInChildren<BlendShapeBoneFitter>(true))
            {
                if (other == f || !other.enabled || other.target != r) continue;
                int otherShape = mesh.GetBlendShapeIndex(other.blendShape ?? "");
                if (otherShape >= 0 && r.GetBlendShapeWeight(otherShape) != 0)
                    return "同じ Renderer に複数の補正が指定されています。";
            }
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
                if (i < 0 || Array.LastIndexOf(bones, b) != i || !ValidPose(poses[i]))
                    return "各関節には一意なバインド姿勢が必要です。";
                chain.Add(i);
            }
            chain.Reverse();
            int parent = Array.IndexOf(bones, f.rootBone.parent);
            if (!f.rootBone.parent || r.transform.IsChildOf(f.rootBone))
                return "Renderer とアバターのルートを含まないチェーンを指定してください。";
            if (parent < 0 && f.rootBone.parent != r.transform)
                return "Root の親を Renderer またはそのスキンボーンにしてください。";
            if (parent >= 0 && (Array.LastIndexOf(bones, f.rootBone.parent) != parent || !ValidPose(poses[parent])))
                return "Root の親には一意で逆変換できるバインド姿勢が必要です。";
            if (bones.Any(b => b && b.IsChildOf(f.rootBone) && !chain.Contains(Array.IndexOf(bones, b))))
                return "範囲外のスキンボーンが Root 配下にあります。分岐を避け、末端まで指定してください。";
            foreach (var other in avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if (other != r && other.bones.Any(b => b && b.IsChildOf(f.rootBone)))
                    return "別の Renderer とボーンを共有しています。専用のチェーンを指定してください。";

            int last = mesh.GetBlendShapeFrameCount(shape) - 1;
            if (last < 0 || mesh.GetBlendShapeFrameWeight(shape, 0) <= 0 ||
                !(weight > 0 && weight <= mesh.GetBlendShapeFrameWeight(shape, last)))
                return "正のフレームと 0 ～ 最終フレームの値に対応しています。";

            var vertices = mesh.vertices;
            var delta = Displacements(mesh, shape, weight);
            var counts = mesh.GetBonesPerVertex();
            if (counts.Length != vertices.Length) return "スキニングウェイトがありません。";
            var weights = mesh.GetAllBoneWeights();
            var points = chain.Select(i => poses[i].inverse.MultiplyPoint3x4(Vector3.zero)).ToArray();
            // localBounds follows rootBone, which can be an unweighted child of the chain.
            // Keep the original bind-space basis before correcting the poses below.
            int anchor = -1;
            var origin = r.rootBone;
            for (var t = origin; t && anchor < 0; t = t.parent)
                anchor = Array.IndexOf(bones, t);
            var basis = Matrix4x4.identity;
            if (origin)
            {
                if (anchor < 0) basis = origin.worldToLocalMatrix * r.transform.localToWorldMatrix;
                else if (bones[anchor] == origin) basis = poses[anchor];
                else basis = origin.worldToLocalMatrix * bones[anchor].localToWorldMatrix * poses[anchor];
            }
            if (!ValidPose(basis)) return "Bounds の基準ボーンを逆変換できません。";
            var originOffset = Vector3.zero;
            var previous = Vector3.zero;
            var local = new Dictionary<Transform, Vector3>();
            for (int j = 0; j < chain.Count; j++)
            {
                int index = chain[j];
                float span = Vector3.Distance(points[j], points[j == 0 ? 1 : j - 1]);
                if (!float.IsFinite(span) || span <= 0) return "隣接する関節の位置が重なっています。";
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
                if (index == anchor) originOffset = offset;
                var step = parent < 0 ? offset : poses[parent].MultiplyVector(offset - previous);
                poses[index] *= Matrix4x4.Translate(-offset);
                if (!float.IsFinite(step.sqrMagnitude) || !ValidPose(poses[index]))
                    return bones[index].name + " の補正結果が不正です。";
                local.Add(bones[index], step);
                previous = offset;
                parent = index;
            }
            // Preserve authored animation bounds as well as the actual deformed surface.
            var originalBounds = r.localBounds;
            var bounds = originalBounds;
            var shiftMin = basis.MultiplyVector(-originOffset);
            var shiftMax = shiftMin;
            for (int v = 0; v < delta.Length; v++)
            {
                var relative = delta[v] - originOffset;
                var shift = basis.MultiplyVector(relative);
                var point = basis.MultiplyPoint3x4(vertices[v] + relative);
                if (!float.IsFinite(shift.sqrMagnitude) || !float.IsFinite(point.sqrMagnitude))
                    return "頂点または BlendShape の変位が不正です。";
                shiftMin = Vector3.Min(shiftMin, shift);
                shiftMax = Vector3.Max(shiftMax, shift);
                bounds.Encapsulate(point);
            }
            bounds.Encapsulate(originalBounds.min + shiftMin);
            bounds.Encapsulate(originalBounds.max + shiftMax);
            fit = new Fit(poses, bounds, local);
            return null;
        }

        static bool ValidPose(Matrix4x4 pose)
        {
            float det = pose.determinant;
            if (!float.IsFinite(det) || det == 0) return false;
            var inverse = pose.inverse;
            for (int i = 0; i < 16; i++)
                if (!float.IsFinite(pose[i]) || !float.IsFinite(inverse[i])) return false;
            return inverse.m33 != 0;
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
        // Weighted Welford updates avoid subtracting large, nearly equal raw moments
        // when many samples lie on the same thin cross section.
        struct Regression
        {
            double total;
            int count;
            double3 position, displacement;
            double3x3 covariance, cross;

            static double3x3 Outer(double3 a, double3 b) => new(a * b.x, a * b.y, a * b.z);

            internal void Add(Vector3 x, Vector3 d, float w)
            {
                if (!(w > 0)) return;
                count++;
                var dx = new double3(x.x, x.y, x.z) - position;
                var dd = new double3(d.x, d.y, d.z) - displacement;
                double next = total + w;
                double fraction = w / next;
                double scale = total * fraction;
                covariance += Outer(dx, dx) * scale;
                cross += Outer(dd, dx) * scale;
                position += dx * fraction;
                displacement += dd * fraction;
                total = next;
            }

            internal bool Estimate(out Vector3 offset)
            {
                offset = default;
                if (count < 3 || !math.all(math.isfinite(displacement))) return false;

                var matrix = covariance / total + double3x3.identity * 1e-5;
                double scale = math.cmax(new double3(matrix.c0.x, matrix.c1.y, matrix.c2.z));
                var estimate = displacement;
                // Fall back to the local mean if the regularized system is still ill-conditioned.
                if (math.determinant(matrix / scale) > 1e-14)
                    estimate -= math.mul(cross / total, math.mul(math.inverse(matrix), position));
                offset = (float3)estimate;
                return float.IsFinite(offset.sqrMagnitude);
            }
        }
    }
}
