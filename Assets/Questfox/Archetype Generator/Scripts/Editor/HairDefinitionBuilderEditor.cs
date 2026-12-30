using UnityEditor;
using UnityEngine;

namespace QFS
{
    [CustomEditor(typeof(HairDefinitionBuilder))]
    internal class HairDefinitionBuilderEditor : DefinitionBuilderBaseEditor
    {



        public override void OnInspectorGUI()
        {
            // Draw everything the base editor already handles
            base.OnInspectorGUI();

            if (_builder.DefinitionSO == null)
                return;

            var hairSO = _builder.DefinitionSO as HairDefinitionSO;

            EditorGUILayout.Space();

            // Hair-specific section header
            EditorGUILayout.LabelField("HAIR SPECIFIC DATA", EditorStyles.boldLabel);

            //Is this a hair bang
            bool isCurrently = hairSO.IsHairBang;
            bool newValue = EditorGUILayout.Toggle("Is Hair Bang", isCurrently);

            if (newValue != isCurrently)
            {
                Undo.RecordObject(_builder.DefinitionSO, "Modify Is bang");
                hairSO.IsHairBang = newValue;
                EditorUtility.SetDirty(_builder.DefinitionSO);
            }


            // Hair adaption (only dirty on actual change)
            var prevMode = hairSO.DefaultAdaptionMode;
            var prevHat = hairSO.HatAdaptionDefinition;
            hairSO.DefaultAdaptionMode = (HairAdaptionMode)EditorGUILayout.EnumPopup(
                "Default Adaption Mode", hairSO.DefaultAdaptionMode);
            hairSO.HatAdaptionDefinition = (HairDefinitionSO)EditorGUILayout.ObjectField(
                "Hat Adaption Definition",
                hairSO.HatAdaptionDefinition,
                typeof(HairDefinitionSO),
                false
            );
            if (hairSO.DefaultAdaptionMode != prevMode || hairSO.HatAdaptionDefinition != prevHat)
            {
                Undo.RecordObject(hairSO, "Change Hat Adaption");
                EditorUtility.SetDirty(hairSO);
            }

            DrawPerHatAdaptions(hairSO);

            //Compatible Bangs list

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Compatible Bangs", EditorStyles.boldLabel);

            // Draw list
            for (int i = 0; i < hairSO.CompatibleBangs.Count; i++)
            {
                var current = hairSO.CompatibleBangs[i];
                EditorGUILayout.BeginHorizontal();
                var newRef = (HairDefinitionSO)EditorGUILayout.ObjectField(current, typeof(HairDefinitionSO), false);
                if (GUILayout.Button("X", GUILayout.Width(20)))
                {
                    Undo.RecordObject(hairSO, "Remove compatible bang");
                    hairSO.CompatibleBangs.RemoveAt(i);
                    EditorUtility.SetDirty(hairSO);
                    EditorGUILayout.EndHorizontal();
                    break;
                }
                EditorGUILayout.EndHorizontal();
                if (newRef != current)
                {
                    Undo.RecordObject(hairSO, "Change compatible bang");
                    hairSO.CompatibleBangs[i] = newRef;
                    EditorUtility.SetDirty(hairSO);
                }
            }

            EditorGUILayout.Space();

            // Add new bang (lazy: only search the asset DB when the menu is actually opened)
            if (GUILayout.Button("Add Compatible Bang"))
            {
                GenericMenu menu = new GenericMenu();

                string[] guids = AssetDatabase.FindAssets("t:HairDefinitionSO");
                foreach (string guid in guids)
                {
                    string path = AssetDatabase.GUIDToAssetPath(guid);
                    var asset = AssetDatabase.LoadAssetAtPath<HairDefinitionSO>(path);
                    //only use where it is marked as bang and does have an adapt field (all parent bangs should have an adapt field set)
                    if (asset != null && asset.IsHairBang && asset.HatAdaptionDefinition != null
                        && !hairSO.CompatibleBangs.Contains(asset))
                    {
                        var captured = asset;
                        menu.AddItem(
                            new GUIContent(asset.name),
                            false,
                            () =>
                            {
                                Undo.RecordObject(hairSO, "Add compatible bang");
                                hairSO.CompatibleBangs.Add(captured);
                                EditorUtility.SetDirty(hairSO);
                            });
                    }
                }

                menu.ShowAsContext();
            }
        }

        private void DrawPerHatAdaptions(HairDefinitionSO hairSO)
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Per-Hat Adaption Overrides", EditorStyles.boldLabel);

            for (int i = 0; i < hairSO.PerHatAdaptions.Count; i++)
            {
                var src = hairSO.PerHatAdaptions[i];

                EditorGUILayout.BeginVertical("box");
                EditorGUILayout.BeginHorizontal();
                var newHat = (AccessoryDefinitionSO)EditorGUILayout.ObjectField(
                    "Hat", src.Hat, typeof(AccessoryDefinitionSO), false);
                bool remove = GUILayout.Button("X", GUILayout.Width(20));
                EditorGUILayout.EndHorizontal();

                if (remove)
                {
                    Undo.RecordObject(hairSO, "Remove per-hat adaption");
                    hairSO.PerHatAdaptions.RemoveAt(i);
                    EditorUtility.SetDirty(hairSO);
                    EditorGUILayout.EndVertical();
                    return;
                }

                var newMode = (HairAdaptionMode)EditorGUILayout.EnumPopup("Mode", src.Mode);
                var newReplaceWith = src.ReplaceWith;
                if (newMode == HairAdaptionMode.ReplaceMesh)
                    newReplaceWith = (HairDefinitionSO)EditorGUILayout.ObjectField(
                        "Replace With", src.ReplaceWith, typeof(HairDefinitionSO), false);

                if (newHat != src.Hat || newMode != src.Mode || newReplaceWith != src.ReplaceWith)
                {
                    Undo.RecordObject(hairSO, "Edit per-hat adaption");
                    src.Hat = newHat;
                    src.Mode = newMode;
                    src.ReplaceWith = newReplaceWith;
                    hairSO.PerHatAdaptions[i] = src;
                    EditorUtility.SetDirty(hairSO);
                }

                EditorGUILayout.EndVertical();
            }

            if (GUILayout.Button("Add Per-Hat Adaption"))
            {
                Undo.RecordObject(hairSO, "Add per-hat adaption");
                hairSO.PerHatAdaptions.Add(new HairHatAdaption());
                EditorUtility.SetDirty(hairSO);
            }
        }

    }
}
