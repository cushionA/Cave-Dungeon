using System;
using System.Collections.Generic;
using UnityEngine;

namespace Game.Runtime
{
    public sealed partial class ExpeditionSummonDeployment3D
    {
        private readonly struct SummonUnit
        {
            public readonly CharacterActor3D actor;
            public readonly SpeciesPrefab species;
            public readonly int team;
            public readonly GameObject visual;
            public readonly Transform mount;

            public SummonUnit(CharacterActor3D actor, SpeciesPrefab species, int team, GameObject visual)
            {
                this.actor = actor;
                this.species = species;
                this.team = team;
                this.visual = visual;
                mount = visual != null ? visual.transform.parent : null;
            }

            public void Deconstruct(out CharacterActor3D actor, out string speciesId)
            {
                actor = this.actor;
                speciesId = species.SpeciesId;
            }
        }

        private readonly List<(SpeciesPrefab species, GameObject visual)> _parkedVisuals = new();
        private readonly List<Component> _sourceComponents = new(4);
        private readonly List<Component> _visualComponents = new(4);
        private readonly List<Material> _sourceMaterials = new(1);
        private readonly List<Material> _instanceMaterials = new(1);

        private GameObject AttachVisual(SpeciesPrefab species, CharacterActor3D actor)
        {
            if (species.VisualPrefab == null) { return null; }
            GameObject model = TakeVisual(species, actor.transform);
            actor.MountVisual(model);
            model.SetActive(true);
            return model;
        }

        private GameObject TakeVisual(SpeciesPrefab species, Transform parent)
        {
            GameObject source = species.VisualPrefab;

            for (int i = _parkedVisuals.Count - 1; i >= 0; i--)
            {
                (SpeciesPrefab species, GameObject visual) parked = _parkedVisuals[i];
                if (parked.visual == null || parked.visual.transform.parent != transform)
                {
                    _parkedVisuals.RemoveAt(i);
                    continue;
                }
                if (parked.species.VisualPrefab != source
                    || !string.Equals(parked.species.SpeciesId, species.SpeciesId, StringComparison.Ordinal)) { continue; }

                _parkedVisuals.RemoveAt(i);
                if (!MatchesVisual(source, parked.visual, restorePose: true))
                {
                    Destroy(parked.visual);
                    continue;
                }

                parked.visual.transform.SetParent(parent, false);
                return parked.visual;
            }

            GameObject visual = Instantiate(source, parent, false);
            visual.name = source.name;
            return visual;
        }

        private void ParkVisual(SummonUnit unit)
        {
            // Only the authored model is owned here. Actor generations, callbacks, equipment and FX die with the actor.
            if (unit.actor == null || unit.visual == null || unit.visual.transform.parent != unit.mount
                || !unit.visual.transform.IsChildOf(unit.actor.transform)) { return; }
            unit.actor.UnmountVisual(unit.visual);
            if (!isActiveAndEnabled || unit.species.VisualPrefab == null || deploymentPoints.Length == 0
                || !MatchesVisual(unit.species.VisualPrefab, unit.visual, restorePose: false)) { return; }

            // A change of roster must also be able to warm its own cache when other species occupied every slot.
            if (_parkedVisuals.Count >= deploymentPoints.Length)
            {
                GameObject oldest = _parkedVisuals[0].visual;
                _parkedVisuals.RemoveAt(0);
                if (oldest != null && oldest.transform.parent == transform) { Destroy(oldest); }
            }
            unit.visual.SetActive(false);
            _parkedVisuals.Add((unit.species, unit.visual));
            unit.visual.transform.SetParent(transform, false);
        }

        private bool MatchesVisual(GameObject source, GameObject instance, bool restorePose)
        {
            bool foundMesh = false;
            bool foundAnimator = false;
            bool matches = MatchesNode(source.transform, instance.transform, source.transform, instance.transform,
                restorePose, ref foundMesh, ref foundAnimator);
            _sourceComponents.Clear();
            _visualComponents.Clear();
            return matches && foundMesh;
        }

        private bool MatchesNode(Transform source, Transform instance, Transform sourceRoot, Transform instanceRoot,
            bool restorePose, ref bool foundMesh, ref bool foundAnimator)
        {
            if (source.childCount != instance.childCount || source.gameObject.layer != instance.gameObject.layer
                || source.name != instance.name || !instance.CompareTag(source.tag)) { return false; }

            source.GetComponents(_sourceComponents);
            instance.GetComponents(_visualComponents);
            int count = _sourceComponents.Count;
            // モデル側にない場合、取り付け時に Animator と同じ場所へ表示制御だけを追加する。
            if (_visualComponents.Count != count && (_visualComponents.Count != count + 1
                || _visualComponents[count] is not CharacterAnimationController { enabled: true }
                || !source.TryGetComponent<Animator>(out _) || source.TryGetComponent<CharacterAnimationController>(out _)))
            {
                return false;
            }

            for (int i = 1; i < count; i++)
            {
                Component original = _sourceComponents[i];
                Component copy = _visualComponents[i];
                if (original == null || copy == null || original.GetType() != copy.GetType()) { return false; }
                switch (original)
                {
                    case MeshFilter filter:
                        if (filter.sharedMesh == null || filter.sharedMesh != ((MeshFilter)copy).sharedMesh) { return false; }
                        break;
                    case MeshRenderer mesh:
                        if (mesh.additionalVertexStreams != ((MeshRenderer)copy).additionalVertexStreams
                            || !MatchesRenderer(mesh, (MeshRenderer)copy, sourceRoot, instanceRoot)) { return false; }
                        foundMesh = true;
                        break;
                    case SkinnedMeshRenderer skin:
                        if (!MatchesSkin(skin, (SkinnedMeshRenderer)copy, sourceRoot, instanceRoot, restorePose)) { return false; }
                        foundMesh = true;
                        break;
                    case Animator animator:
                        // 個体に結び付けて初期化できる Animator は一つ。装備用などが別にあれば再生成する。
                        if (foundAnimator) { return false; }
                        foundAnimator = true;
                        Animator target = (Animator)copy;
                        if (animator.avatar != target.avatar || animator.runtimeAnimatorController != target.runtimeAnimatorController
                            || animator.enabled != target.enabled || animator.applyRootMotion != target.applyRootMotion) { return false; }
                        if (restorePose) { target.speed = animator.speed; }
                        break;
                    case CharacterAnimationController playback:
                        if (playback.enabled != ((CharacterAnimationController)copy).enabled) { return false; }
                        break;
                    default:
                        return false;
                }
            }

            if (restorePose)
            {
                instance.SetLocalPositionAndRotation(source.localPosition, source.localRotation);
                instance.localScale = source.localScale;
                if (source != sourceRoot) { instance.gameObject.SetActive(source.gameObject.activeSelf); }
            }
            for (int i = 0; i < source.childCount; i++)
            {
                if (!MatchesNode(source.GetChild(i), instance.GetChild(i), sourceRoot, instanceRoot,
                    restorePose, ref foundMesh, ref foundAnimator))
                {
                    return false;
                }
            }
            return true;
        }

        private bool MatchesSkin(SkinnedMeshRenderer skin, SkinnedMeshRenderer clone, Transform sourceRoot,
            Transform instanceRoot, bool restorePose)
        {
            if (skin.sharedMesh == null || skin.sharedMesh != clone.sharedMesh
                || !MatchesRenderer(skin, clone, sourceRoot, instanceRoot)
                || !MatchesTransform(skin.rootBone, clone.rootBone, sourceRoot, instanceRoot)) { return false; }
            Transform[] bones = skin.bones;
            Transform[] cloneBones = clone.bones;
            if (bones.Length != cloneBones.Length) { return false; }
            for (int i = 0; i < bones.Length; i++)
            {
                if (!MatchesTransform(bones[i], cloneBones[i], sourceRoot, instanceRoot)) { return false; }
            }
            if (restorePose)
            {
                for (int i = 0; i < skin.sharedMesh.blendShapeCount; i++)
                {
                    clone.SetBlendShapeWeight(i, skin.GetBlendShapeWeight(i));
                }
            }
            return true;
        }

        private static bool MatchesTransform(Transform source, Transform instance, Transform sourceRoot, Transform instanceRoot)
        {
            if (source == null || instance == null) { return source == instance; }
            while (source != sourceRoot && instance != instanceRoot)
            {
                if (source.GetSiblingIndex() != instance.GetSiblingIndex()) { return false; }
                source = source.parent;
                instance = instance.parent;
                if (source == null || instance == null) { return false; }
            }
            return source == sourceRoot && instance == instanceRoot;
        }

        private bool MatchesRenderer(Renderer sourceRenderer, Renderer renderer, Transform sourceRoot, Transform instanceRoot)
        {
            if (renderer.HasPropertyBlock() || sourceRenderer.HasPropertyBlock()
                || renderer.enabled != sourceRenderer.enabled || renderer.forceRenderingOff != sourceRenderer.forceRenderingOff
                || renderer.shadowCastingMode != sourceRenderer.shadowCastingMode || renderer.receiveShadows != sourceRenderer.receiveShadows
                || renderer.renderingLayerMask != sourceRenderer.renderingLayerMask || renderer.sortingLayerID != sourceRenderer.sortingLayerID
                || renderer.sortingOrder != sourceRenderer.sortingOrder
                || !MatchesTransform(sourceRenderer.probeAnchor, renderer.probeAnchor, sourceRoot, instanceRoot)
                || renderer.lightProbeProxyVolumeOverride != sourceRenderer.lightProbeProxyVolumeOverride) { return false; }

            sourceRenderer.GetSharedMaterials(_sourceMaterials);
            renderer.GetSharedMaterials(_instanceMaterials);
            bool matches = _sourceMaterials.Count == _instanceMaterials.Count;
            for (int i = 0; matches && i < _sourceMaterials.Count; i++) { matches = _sourceMaterials[i] == _instanceMaterials[i]; }
            _sourceMaterials.Clear();
            _instanceMaterials.Clear();
            return matches;
        }

        private void ClearParkedVisuals()
        {
            foreach (var parked in _parkedVisuals)
            {
                if (parked.visual != null && parked.visual.transform.parent == transform) { Destroy(parked.visual); }
            }
            _parkedVisuals.Clear();
        }
    }
}
