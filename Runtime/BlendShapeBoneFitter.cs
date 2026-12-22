using nadena.dev.ndmf;
using UnityEngine;

namespace Aklva.BlendShapeBoneFitter
{
    [AddComponentMenu("Aklva/BlendShape Bone Fitter")]
    public sealed class BlendShapeBoneFitter : MonoBehaviour, INDMFEditorOnly
    {
        public SkinnedMeshRenderer target;
        public string blendShape;
        public Transform rootBone;
        public Transform endBone;

        void Reset()
        {
            target = GetComponent<SkinnedMeshRenderer>();
            if (!target) return;
            rootBone = endBone = target.rootBone;
            while (endBone && endBone.childCount == 1 &&
                   System.Array.IndexOf(target.bones, endBone.GetChild(0)) >= 0)
                endBone = endBone.GetChild(0);
            if (target.sharedMesh && target.sharedMesh.blendShapeCount == 1)
                blendShape = target.sharedMesh.GetBlendShapeName(0);
        }
    }
}
