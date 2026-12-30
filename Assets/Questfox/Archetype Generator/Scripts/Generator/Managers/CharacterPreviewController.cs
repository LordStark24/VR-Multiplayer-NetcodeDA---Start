using System.Collections;
using UnityEngine;

namespace QFS
{
    internal class CharacterPreviewController : MonoBehaviour
    {
        public static CharacterPreviewController Instance { get; private set; }

        private CharacterRecipeSO _originalRecipe;
        private RecipeSnapshot _originalSnapshot;
        private GeneratorManager _originalGenerator;
        private CharacterRecipeSO _hoveredRecipe;
        private CharacterRecipeSO _hoverClone;
        private Coroutine _hoverPreviewCoroutine;
        private Coroutine _hoverRestoreCoroutine;

        private void Awake()
        {
            Instance = this;
        }

        private void OnDestroy()
        {
            if (Instance == this)
                Instance = null;
            RestorePreview();
        }

        public void HoverPreview(CharacterRecipeSO recipe)
        {
            _hoveredRecipe = recipe;
            if (_hoverRestoreCoroutine != null) { StopCoroutine(_hoverRestoreCoroutine); _hoverRestoreCoroutine = null; }
            if (_hoverPreviewCoroutine == null)
                _hoverPreviewCoroutine = StartCoroutine(HoverPreviewAfterDelay(0.1f));
        }

        public void HoverExit()
        {
            _hoveredRecipe = null;
            if (_hoverPreviewCoroutine != null) { StopCoroutine(_hoverPreviewCoroutine); _hoverPreviewCoroutine = null; }
            if (_hoverRestoreCoroutine == null)
                _hoverRestoreCoroutine = StartCoroutine(HoverRestoreAfterDelay(0.15f));
        }

        public void CancelHover()
        {
            _hoveredRecipe = null;
            if (_hoverPreviewCoroutine != null) { StopCoroutine(_hoverPreviewCoroutine); _hoverPreviewCoroutine = null; }
            if (_hoverRestoreCoroutine != null) { StopCoroutine(_hoverRestoreCoroutine); _hoverRestoreCoroutine = null; }
            RestorePreview();
        }

        private IEnumerator HoverPreviewAfterDelay(float delay)
        {
            yield return new WaitForSeconds(delay);
            _hoverPreviewCoroutine = null;
            if (_hoveredRecipe != null)
                PreviewRecipe(CharacterCreator.Instance?.ActiveGenerator, _hoveredRecipe);
        }

        private IEnumerator HoverRestoreAfterDelay(float delay)
        {
            yield return new WaitForSeconds(delay);
            _hoverRestoreCoroutine = null;
            if (_hoveredRecipe == null)
                RestorePreview();
        }

        internal void PreviewRecipe(GeneratorManager generator, CharacterRecipeSO recipe)
        {
            if (generator == null || recipe == null) return;
            if (_originalGenerator != null && _originalGenerator != generator) RestorePreview();
            if (_originalSnapshot == null)
            {
                _originalGenerator = generator;
                _originalRecipe = generator.ActiveRecipe;
                _originalSnapshot = generator.Assembly.CaptureCurrentSnapshot();
            }
            var preview = recipe.CloneRuntime();
            generator.Apply(preview, false);
            if (generator.ActiveRecipe != preview) { RuntimeObjects.Destroy(preview); return; }
            RuntimeObjects.Destroy(_hoverClone);
            _hoverClone = preview;
            generator.SuppressMagicaClothForPreview();
            generator.CharacterCreator_OnExpressionChanged(preview.ExpressionPosition, preview.ExpressionRadius);
            generator.CharacterCreator_OnMouthOpenChanged(preview.MouthOpen, preview.ExpressionRadius);
            if (generator.Camera != null) generator.Camera.SnapToCharacter();
        }

        internal void RestorePreview()
        {
            var generator = _originalGenerator;
            if (generator != null && _originalSnapshot != null && generator.ActiveRecipe == _hoverClone)
            {
                generator.ApplySpawnRequest(_originalSnapshot, _originalRecipe, (CharacterPhysicsMode)_originalSnapshot.PhysicsMode, true);
                if (generator.Camera != null) generator.Camera.SnapToCharacter();
            }
            _originalGenerator = null; _originalRecipe = null; _originalSnapshot = null;
            RuntimeObjects.Destroy(_hoverClone);
            _hoverClone = null;
        }
    }
}
