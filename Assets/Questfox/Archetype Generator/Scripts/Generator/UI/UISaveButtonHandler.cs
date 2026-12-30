using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace QFS
{
    internal class UISaveButtonHandler : MonoBehaviour
    {
        [SerializeField] private Button _saveButton;
        [SerializeField] private TMP_InputField _saveNameText;
        private RecipeSelectionPanel _recipeSelectionPanel;
        public static string SaveName { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticsOnPlaySessionStart() => SaveName = null;

        private void Start()
        {
            _recipeSelectionPanel = FindAnyObjectByType<RecipeSelectionPanel>();
            _recipeSelectionPanel.OnEnterArchetypeDesigner.AddListener(OnEnterArchetypeDesigner);
            _recipeSelectionPanel.OnExitArchetypeDesigner.AddListener(OnExitArchetypeDesigner);
            RecipeManager.Instance.OnBodyDefinitionChanged += OnBodyChanged;
            RecipeManager.Instance.OnRecipeChanged += OnRecipeChanged;
            OnValueChanged(_saveNameText.text);
        }

        private void OnDestroy()
        {
            _recipeSelectionPanel.OnEnterArchetypeDesigner.RemoveListener(OnEnterArchetypeDesigner);
            _recipeSelectionPanel.OnExitArchetypeDesigner.RemoveListener(OnExitArchetypeDesigner);
            RecipeManager.Instance.OnBodyDefinitionChanged -= OnBodyChanged;
            RecipeManager.Instance.OnRecipeChanged -= OnRecipeChanged;
        }

        // The colour files are read and written in the background; what went wrong there is told here, once no other
        // question is open.
        private void Update()
        {
            if (RuntimeColorPaletteStore.Problem == null || ModalWindow.Instance == null || ModalWindow.IsShowing) return;
            var problem = RuntimeColorPaletteStore.Problem;
            RuntimeColorPaletteStore.Problem = null;
            ModalWindow.Instance.Show("There is a problem with your colors.", problem, "OK");
        }

        private void OnRecipeChanged(RecipeChange change)
        {
            if (change.Reason != RecipeChangeReason.UndoRedo && change.Reason != RecipeChangeReason.RecipeReplaced) return;
            _saveNameText.text = change.CurrentRecipe.NameWithoutSuffix;
        }

        private void OnEnable()
        {
            _saveButton.onClick.AddListener(OnButtonClicked);
            _saveNameText.onValueChanged.AddListener(OnValueChanged);
        }
        private void OnDisable()
        {
            _saveButton.onClick.RemoveListener(OnButtonClicked);
            _saveNameText.onValueChanged.RemoveListener(OnValueChanged);
        }

        private void OnBodyChanged(CharacterRecipeSO recipe)
        {
            _saveNameText.text = recipe.NameWithoutSuffix;
        }

        private void OnEnterArchetypeDesigner(string recipe)
        {
            _saveNameText.text = recipe;
        }

        private void OnExitArchetypeDesigner(string recipe)
        {
            _saveNameText.text = recipe;
        }

        private void OnButtonClicked()
        {
            var sanitizedText = RuntimeRecipeStore.SanitizeRecipeName(_saveNameText.text);

            bool doesRecipeExists = RuntimeRecipeStore.Exists(_saveNameText.text, RecipeManager.Instance.CurrentRecipe.IsArchetype);
            if (doesRecipeExists)
            {
                var msg = string.Format("'{0}' already exists. Do you want to replace this {1}?", sanitizedText, RecipeManager.Instance.CurrentRecipe.IsArchetype ? "archetype" : "character");
                ModalWindow.Instance.Show(msg, "", "Yes", "No",
                    () =>
                    {
                        SaveCurrentRecipe(sanitizedText);
                    });
            }
            else
            {
                SaveCurrentRecipe(sanitizedText);
            }
        }

        private void SaveCurrentRecipe(string recipeName)
        {
            string kind = RecipeManager.Instance.CurrentRecipe.IsArchetype ? "archetype" : "character";
            if (!CreatorSave.Try(kind, () => RuntimeRecipeStore.Save(RecipeManager.Instance.CurrentRecipe, recipeName)))
                return;

            Telemetry.Track("save", new Dictionary<string, object>
            {
                ["body"] = RecipeManager.Instance.CurrentRecipe.BodyDefinitionData?.Id,
                ["archetype"] = RecipeManager.Instance.CurrentRecipe.IsArchetype
            });
#if UNITY_WEBGL && !UNITY_EDITOR
            RecipeExportService.Export(RecipeManager.Instance.CurrentRecipe, recipeName);
#elif UNITY_EDITOR
            if (RecipeManager.Instance.DevMode)
                SaveCopyToChosenPath(RecipeManager.Instance.CurrentRecipe, recipeName);
#endif

            if (RecipeManager.Instance.CurrentRecipe.IsArchetype)
                ModalWindow.Instance.Show("Archetype saved!", "", "OK");
            else
                ModalWindow.Instance.Show("Character saved!", "", "OK");
        }

#if UNITY_EDITOR
        // Dev-only: on top of the normal save above, let the developer pick exactly where the
        // JSON goes — e.g. writing straight back into
        // the package's Data/Default Recipes after tweaking one of the
        // default recipes surfaced by RecipeSelectionPanel's DevMode listing. Cancelling the
        // dialog just skips this — the normal save has already happened either way.
        private static void SaveCopyToChosenPath(CharacterRecipeSO recipe, string recipeName)
        {
            var defaultDir = PackagePaths.FullPath("Data", "Default Recipes");
            var suggestedName = RuntimeRecipeStore.SanitizeRecipeName(recipeName) + ".json";
            var path = UnityEditor.EditorUtility.SaveFilePanel("Save Recipe JSON To...", defaultDir, suggestedName, "json");
            if (string.IsNullOrEmpty(path)) return;

            PersistenceIO.WriteAtomic(path, RecipeSerializer.ToJson(recipe));
            UnityEditor.AssetDatabase.Refresh();
        }
#endif

        private void OnValueChanged(string newText)
        {
            // Letters of every language stay; only what a file name can't have goes.
            var usableText = RuntimeRecipeStore.RemoveInvalidNameCharacters(newText);
            if (usableText != newText)
            {
                _saveNameText.text = usableText; // calls this again
                return;
            }

            var sanitizedText = usableText.Trim();
            _saveButton.interactable = sanitizedText.Length > 0;

            if (sanitizedText.Length == 0)
                sanitizedText = "Untitled";
            SaveName = sanitizedText;
        }

    }
}
