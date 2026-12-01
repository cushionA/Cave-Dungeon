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
            public readonly GameObject visual;

            public SummonUnit(CharacterActor3D actor, SpeciesPrefab species, GameObject visual)
            {
                this.actor = actor;
                this.species = species;
                this.visual = visual;
            }

            public void Deconstruct(out CharacterActor3D actor, out string speciesId)
            {
                actor = this.actor;
                speciesId = species.SpeciesId;
            }
        }

        private readonly List<(SpeciesPrefab species, GameObject visual)> _parkedVisuals = new();
        private readonly List<Component> _visualComponents = new(3);
        private readonly List<Material> _sourceMaterials = new(1);
        private readonly List<Material> _instanceMaterials = new(1);

        private GameObject AttachVisual(SpeciesPrefab species, Transform parent)
        {
            GameObject source = species.VisualPrefab;
            if (source == null) { return null; }

            for (int i = _parkedVisuals.Count - 1; i >= 0; i--)
            {
                var parked = _parkedVisuals[i];
                if (parked.visual == null || parked.visual.transform.parent != transform)
                {
                    _parkedVisuals.RemoveAt(i);
                    continue;
                }
                if (parked.species.VisualPrefab != source
                    || !string.Equals(parked.species.SpeciesId, species.SpeciesId, StringComparison.Ordinal)) { continue; }

                _parkedVisuals.RemoveAt(i);
                if (!MatchesStaticVisual(source, parked.visual))
                {
                    Destroy(parked.visual);
                    continue;
                }

                Transform body = parked.visual.transform;
                body.SetParent(parent, false);
                body.SetLocalPositionAndRotation(source.transform.localPosition, source.transform.localRotation);
                body.localScale = source.transform.localScale;
                parked.visual.SetActive(true);
                return parked.visual;
            }

            GameObject visual = Instantiate(source, parent, false);
            visual.name = source.name;
            visual.SetActive(true);
            return visual;
        }

        private void ParkVisual(SummonUnit unit)
        {
            // Only the authored model is owned here. Actor generations, callbacks, equipment and FX die with the actor.
            if (!isActiveAndEnabled || unit.actor == null || unit.visual == null || unit.species.VisualPrefab == null
                || unit.visual.transform.parent != unit.actor.transform || deploymentPoints.Length == 0
                || !MatchesStaticVisual(unit.species.VisualPrefab, unit.visual)) { return; }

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

        private bool MatchesStaticVisual(GameObject source, GameObject instance)
        {
            if (!TryGetStaticMesh(source, out MeshFilter sourceFilter, out MeshRenderer sourceRenderer)
                || !TryGetStaticMesh(instance, out MeshFilter instanceFilter, out MeshRenderer renderer)
                || instanceFilter.sharedMesh != sourceFilter.sharedMesh || source.layer != instance.layer
                || instance.name != source.name || !instance.CompareTag(source.tag)
                || renderer.HasPropertyBlock() || sourceRenderer.HasPropertyBlock()
                || renderer.enabled != sourceRenderer.enabled || renderer.forceRenderingOff != sourceRenderer.forceRenderingOff
                || renderer.additionalVertexStreams != sourceRenderer.additionalVertexStreams
                || renderer.shadowCastingMode != sourceRenderer.shadowCastingMode || renderer.receiveShadows != sourceRenderer.receiveShadows
                || renderer.renderingLayerMask != sourceRenderer.renderingLayerMask || renderer.sortingLayerID != sourceRenderer.sortingLayerID
                || renderer.sortingOrder != sourceRenderer.sortingOrder || renderer.probeAnchor != sourceRenderer.probeAnchor
                || renderer.lightProbeProxyVolumeOverride != sourceRenderer.lightProbeProxyVolumeOverride) { return false; }

            sourceRenderer.GetSharedMaterials(_sourceMaterials);
            renderer.GetSharedMaterials(_instanceMaterials);
            bool matches = _sourceMaterials.Count == _instanceMaterials.Count;
            for (int i = 0; matches && i < _sourceMaterials.Count; i++) { matches = _sourceMaterials[i] == _instanceMaterials[i]; }
            _sourceMaterials.Clear();
            _instanceMaterials.Clear();
            return matches;
        }

        private bool TryGetStaticMesh(GameObject visual, out MeshFilter filter, out MeshRenderer renderer)
        {
            filter = null;
            renderer = null;
            if (visual.transform.childCount != 0 || !visual.TryGetComponent(out filter)
                || filter.sharedMesh == null || !visual.TryGetComponent(out renderer)) { return false; }
            visual.GetComponents(_visualComponents);
            bool standalone = _visualComponents.Count == 3;
            _visualComponents.Clear();
            return standalone;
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
