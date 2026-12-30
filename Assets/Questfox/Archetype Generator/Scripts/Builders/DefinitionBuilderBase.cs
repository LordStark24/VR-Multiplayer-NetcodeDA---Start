using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;



#if UNITY_EDITOR
using UnityEditor;
#endif

namespace QFS
{
    internal abstract class DefinitionBuilderBase : MonoBehaviour
    {
        // MT TODO need to alter this to work with the new system for negative and positive blends
        
        public DefinitionBaseSO DefinitionSO;
        public bool ValuesChanged;
        public List<RendererSlotOverride> RendererSlots = new();
        public ItemMaterialSettings MaterialSetup = new();
        protected List<BodySlotItem> _slots = new();
        protected Dictionary<string, List<SkinnedMeshRenderer>> _blendShapeUsage = new();
#if UNITY_EDITOR
        private int _validationQueued;
#endif

        [HideInInspector, NonSerialized] public Dictionary<string, Dictionary<string, TextureScanResult>> LastMaskMapScanResults = new();
        [HideInInspector, NonSerialized] public ColorPresetSO[] CachedColorPresets;


        #region Unity Members

    #if UNITY_EDITOR
        protected virtual void OnValidate()
        {
            if (System.Threading.Interlocked.Exchange(ref _validationQueued, 1) == 0)
                EditorApplication.delayCall += ValidateAuthoringObject;
        }

        private void ValidateAuthoringObject()
        {
            System.Threading.Interlocked.Exchange(ref _validationQueued, 0);
            if (this == null || !gameObject.scene.IsValid() || !gameObject.scene.isLoaded) return;
            if (EditorUtility.IsPersistent(this)) return;
            var stage = UnityEditor.SceneManagement.PrefabStageUtility.GetCurrentPrefabStage();
            if (UnityEditor.SceneManagement.EditorSceneManager.IsPreviewScene(gameObject.scene)
                && (stage == null || stage.scene != gameObject.scene)) return;
            if (DefinitionSO != null)
            {
                ScanAndPopulate();
                EditorUtility.SetDirty(DefinitionSO);
            }
        }

        protected void WithReadableTexture(Texture2D texture, Action<Texture2D> action)
        {
            if (texture == null || action == null) return;

            RenderTexture previous = RenderTexture.active;
            RenderTexture rt = RenderTexture.GetTemporary(texture.width, texture.height, 0,
                RenderTextureFormat.Default, RenderTextureReadWrite.Linear);

            try
            {
                Graphics.Blit(texture, rt);

                RenderTexture.active = rt;

                Texture2D readableTex = new Texture2D(texture.width, texture.height, TextureFormat.RGBA32, false);
                readableTex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                readableTex.Apply();

                action(readableTex);

                UnityEngine.Object.DestroyImmediate(readableTex);
            }
            finally
            {
                RenderTexture.active = previous;
                // extra safety: ensure we're not releasing the active RT
                if (RenderTexture.active == rt) RenderTexture.active = null;
                RenderTexture.ReleaseTemporary(rt);
            }
        }


    #endif

        #endregion

        #region Public Members
        public virtual DefinitionModelType DefinitionModelType => DefinitionModelType.None;

        public void CacheColorPresets()
        {
            var rootSo = Resources.Load<ArchetypeGeneratorRootSO>("ArchetypeGeneratorRoot");
            //cache all color presets for use in the editor
            CachedColorPresets = rootSo != null ? rootSo.GetCachedColorPresets() : Array.Empty<ColorPresetSO>();
        }
        public virtual void ScanAndPopulate()
        {
            if (DefinitionSO == null) return;

            if (CachedColorPresets == null || CachedColorPresets.Length == 0)
                CacheColorPresets();

            SkinnedMeshRenderer[] renderers = GetComponentsInChildren<SkinnedMeshRenderer>(true);
            LastMaskMapScanResults.Clear();

            _slots = new();
            _blendShapeUsage = new();

            //populate slots from children looking at the renderers
            foreach (var r in renderers)
            {
                if (r.sharedMesh == null) continue;

                var slotBlends = GetSlotBlends(r, out var slotType);

                if (slotBlends == null) continue;

                #region Scan each Material

                //now scan for the number of channels on the maskmap on the material
                List<SlotTint> slotTints = new();
                Texture2D mask = null;

                var clothingAssignment = MaterialSetup.Assignments.FirstOrDefault(assignment => assignment.Renderer == r
                    && assignment.Role == ItemMaterialRole.Clothing && assignment.Index < r.sharedMaterials.Length);
                var mat = clothingAssignment != null ? r.sharedMaterials[clothingAssignment.Index] : r.sharedMaterial;
                if (clothingAssignment == null && MaterialSetup.Assignments.Any(assignment => assignment.Renderer == r
                    && assignment.Index == 0 && assignment.Role == ItemMaterialRole.BodySkin))
                    mat = null;

                // check material exists
                if (mat != null && mat.shader != null)
                {
                    // check material exists and has _MaskMap property
                    if (mat.HasProperty("_MaskMap"))
                    {
                        mask = mat.GetTexture("_MaskMap") as Texture2D;
                    }

                    TextureScanResult scanResult = null;

    #if UNITY_EDITOR
                    //temporarily make texture readable in editor
                    if (mask != null)
                    {
                        WithReadableTexture(mask, readableTex =>
                        {
                            scanResult = ScanMaskMapTexture(readableTex);
                        });

                        if (scanResult != null)
                        {
                            //cache the result for later use by the editor
                            if (!LastMaskMapScanResults.ContainsKey(r.gameObject.name))
                                LastMaskMapScanResults.Add(r.gameObject.name, new());

                            if (!LastMaskMapScanResults[r.gameObject.name].ContainsKey(mat.name))
                                LastMaskMapScanResults[r.gameObject.name].Add(mat.name, scanResult);
                          
                        }
                    }
    #endif

                    //save material data to SO
                    var existingSlots = DefinitionSO.Slots.Where(s => s.BodySlot == slotType).ToList();
                    SlotTint existingTint = null;
                    if (existingSlots != null)
                    {
                        foreach (var slot in existingSlots)
                        {
                            existingTint = slot.SlotTints.Where(t => t.SlotAnchorName == r.gameObject.name && t.MaterialName == mat.name).FirstOrDefault();
                            if (existingTint != null) break;
                        }
                    }                

                    SlotTint tint;
                    var defaultPreset = CachedColorPresets.Where(c => c.Color == Color.white).FirstOrDefault();

                    bool usesR = scanResult?.UsesR ?? false;
                    bool usesG = scanResult?.UsesG ?? false;
                    bool usesB = scanResult?.UsesB ?? false;

                    if (existingTint != null)
                    {
                        tint = existingTint;

                        tint.RUsed = usesR;
                        tint.GUsed = usesG;
                        tint.BUsed = usesB;
                        tint.MaterialName = mat.name;

                        if (tint.BaseColorPreset == null)
                            tint.BaseColorPreset = defaultPreset;

                        if (usesR && tint.RColorPreset == null)
                            tint.RColorPreset = defaultPreset;

                        if (usesG && tint.GColorPreset == null)
                            tint.GColorPreset = defaultPreset;

                        if (usesB && tint.BColorPreset == null)
                            tint.BColorPreset = defaultPreset;
                    }
                    else
                    {
                        tint = new SlotTint
                        {
                            SlotAnchorName = r.gameObject.name,
                            MaterialName = mat.name,

                            // Base color should always be available
                            BaseColorPreset = defaultPreset,

                            RUsed = usesR,
                            GUsed = usesG,
                            BUsed = usesB,

                            RUIName = null,
                            GUIName = null,
                            BUIName = null,

                            RColorPreset = usesR ? defaultPreset : null,
                            GColorPreset = usesG ? defaultPreset : null,
                            BColorPreset = usesB ? defaultPreset : null,
                        };
                    }

                    slotTints.Add(tint);

                    //set the NumberOfLayer property on shader otherwise it will not work in shader graph
                    if (mat.HasProperty("_NUMBEROFLAYERS"))
                    {
    #if UNITY_EDITOR
                        Undo.RecordObject(mat, "Auto Set Number Of Layers");
                        int layers = 0;
                        if (usesR) layers = 1;
                        if (usesG) layers = 2;
                        if (usesB) layers = 3;
                        SetMaterialLayerCount(mat, layers);
                        EditorUtility.SetDirty(mat);
    #endif
                    }
                }

                #endregion

                //save slot data to so
                _slots.Add(new BodySlotItem
                {
                    BodySlot = slotType,
                    SlotBlendShapes = slotBlends.ToArray(),
                    SlotAnchorNames = new List<string> { r.gameObject.name },
                    SlotTints = slotTints
                });
            }

            //assign slots to SO
            DefinitionSO.Slots = _slots.ToArray();

            //populate global/expression/mocap blendshapes
            PopulateGroups(_blendShapeUsage);

            //apply all blendshapes to renderers
            ApplyAllBlendshapes();
        }
        public TextureScanResult ScanMaskMapTexture(Texture2D textureToScan)
        {
            byte pixelValueThreshold = 255;
            int minPixelsForUse = 1;

            if (textureToScan == null)
            {
                Debug.LogWarning("No texture assigned to scan.");
                return null;
            }

            Color32[] pixels = textureToScan.GetPixels32();

            int rCount = 0, gCount = 0, bCount = 0;

            var result = new TextureScanResult();

            //Detect channel usage
            foreach (var p in pixels)
            {
                if (p.r >= pixelValueThreshold) rCount++;
                if (p.g >= pixelValueThreshold) gCount++;
                if (p.b >= pixelValueThreshold) bCount++;

                // Early exit
                if (rCount >= minPixelsForUse &&
                    gCount >= minPixelsForUse &&
                    bCount >= minPixelsForUse)
                    break;
            }

            result.UsesR = rCount >= minPixelsForUse;
            result.UsesG = gCount >= minPixelsForUse;
            result.UsesB = bCount >= minPixelsForUse;

            result.NumberOfChannelsUsed =
                (result.UsesR ? 1 : 0) +
                (result.UsesG ? 1 : 0) +
                (result.UsesB ? 1 : 0);

            // If no channels used, return early
            if (result.NumberOfChannelsUsed == 0)
                return result;

            //Generate preview textures for those in use

            int width = textureToScan.width;
            int height = textureToScan.height;

            if (result.UsesR)
                result.RedPreview = CreateChannelPreview(pixels, width, height, ChannelEnum.R);

            if (result.UsesG)
                result.GreenPreview = CreateChannelPreview(pixels, width, height, ChannelEnum.G);

            if (result.UsesB)
                result.BluePreview = CreateChannelPreview(pixels, width, height, ChannelEnum.B);

            return result;
        }
        internal static void SetMaterialLayerCount(Material material, int layers)
        {
            string[] keywords = { "_NUMBEROFLAYERS_ZERO", "_NUMBEROFLAYERS_ONE", "_NUMBEROFLAYERS_TWO", "_NUMBEROFLAYERS_THREE", "_NUMBEROFLAYERS_FOUR" };
            material.SetFloat("_NUMBEROFLAYERS", layers);
            foreach (string keyword in keywords)
                material.DisableKeyword(keyword);
            material.EnableKeyword(keywords[layers]);
        }
        public virtual void ApplyAllBlendshapes()
        {
            //this method will take all blendshapes values in the SO and apply them to the relevant skinned renderer

            if (DefinitionSO == null) return;

            foreach (var g in DefinitionSO.GlobalBlendShapes)
                ApplyBlendShapeToAllSlots(g.BlendShapeName, g.Value);

            foreach (var e in DefinitionSO.ExpressionBlendShapes)
                ApplyBlendShapeToAllSlots(e.BlendShapeName, e.Value);

            foreach (var m in DefinitionSO.MocapBlendShapes)
                ApplyBlendShapeToAllSlots(m.BlendShapeName, m.Value);

            foreach (var slot in DefinitionSO.Slots)
            {
                var renderers = FindRenderers(slot);
                if (renderers.Count == 0) continue;
                foreach(var r in renderers)
                {
                    foreach (var s in slot.SlotBlendShapes)
                    {
                        ApplyBlendShapeToRenderer(r, s.BlendShapeName, s.Value);
                    }
                }
               
                    
            }
        }
        public virtual List<SkinnedMeshRenderer> FindRenderers(BodySlotItem slot)
        {
            List<SkinnedMeshRenderer> result = new();
            foreach (var r in GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (slot.SlotAnchorNames.Contains(r.gameObject.name))
                    result.Add(r);
            }

            return result;
        }
        public virtual SkinnedMeshRenderer FindRenderer(string anchorName)
        {
            var transform = FindChildByName(this.transform, anchorName);
            var renderer = transform.GetComponent<SkinnedMeshRenderer>();

            if(renderer != null) return renderer;

            //try two deep as the hair might cause some issues
            transform = FindChildByName(transform, anchorName);
            renderer = transform.GetComponent<SkinnedMeshRenderer>();


            return renderer;

        }

        public Transform FindChildByName(Transform parent, string name)
        {
            foreach (Transform child in parent)
            {
                if (child.name == name)
                    return child;           
            }

            // Not found
            return null;
        }

        #endregion
        
        #region Private Members

        private List<SlotBlendShape> GetSlotBlends(SkinnedMeshRenderer r, out Slots slotType)
        {
            #region Scan the Slots

            var slotOverride = RendererSlots.FirstOrDefault(binding => binding.Renderer == r && binding.Slot != Slots.None);
            slotType = slotOverride != null ? slotOverride.Slot : GetSlotFromName(r.gameObject.name);
            if (slotType == Slots.None) return null;

            var existingSlotList = GetExistingSlotBlendList(slotType);

            #endregion
            
            List<SlotBlendShape> slotBlends = new();

            Dictionary<string, float> nameAndValue = new();
            
            for (int i = 0; i < r.sharedMesh.blendShapeCount; i++)
            {
                string name = r.sharedMesh.GetBlendShapeName(i);
                
                float value;
                if (!TryGetExistingValue(existingSlotList, name, out value))
                    value = r.GetBlendShapeWeight(i);
                
                nameAndValue.Add(name, value);
            }
            
            //populate slots based on children that has skinned mesh renderers
            foreach (var kvp in nameAndValue)
            {
                string name = kvp.Key; //important check. All child objects must have a name that can be mapped to a slot

                if (!_blendShapeUsage.ContainsKey(name))
                    _blendShapeUsage[name] = new List<SkinnedMeshRenderer>();

                _blendShapeUsage[name].Add(r);

                float value = kvp.Value;

                var slotBlend = GetOrCreateBlend(name, value, slotType);
                slotBlends.Add(slotBlend);

                SlotBlendShape GetOrCreateBlend(string name, float value, Slots slotType)
                {
                    SlotBlendShape blend = null;
                    
                    // Check if there is an existing blendshape in the slot (preserve Expose/UIName)
                    var existingBlend = existingSlotList?.FirstOrDefault(b => b.BlendShapeName == name);
                    if (existingBlend != null)
                    {
                        blend =  existingBlend;
                    }
                    else
                    {
                        blend =  new SlotBlendShape
                        {
                            BlendShapeName = name,
                            Value = value,
                            Expose = false,
                            UIName = null
                        };
                    }
                    return blend;
                }
            }

            return slotBlends;
        }
        #endregion

        #region Helper Members

        protected virtual void PopulateGroups(Dictionary<string, List<SkinnedMeshRenderer>> usage)
        {
            List<SlotBlendShape> globals = new();
            List<SlotBlendShape> expressions = new();
            List<SlotBlendShape> mocap = new();

            //these are using the name of the blendshape and placing it into a category to be used later in the generator or other rules 
            //naming standard important!

            foreach (var pair in usage)
            {
                string originalName = pair.Key;
                var renderers = pair.Value;
                float value = GetRendererDefaultWeight(renderers, originalName);

                // Preserve existing full SlotBlendShape if it exists
                var existingGlobal = GetExistingBlend(DefinitionSO.GlobalBlendShapes, originalName);
                var existingExpression = GetExistingBlend(DefinitionSO.ExpressionBlendShapes, originalName);
                var existingMocap = GetExistingBlend(DefinitionSO.MocapBlendShapes, originalName);

                if (originalName.ToLower().StartsWith(CharacterAPI.BLENDSHAPE_PREFIX_EXPRESSIONS.ToLower())) //ex_ prefix to be added into the expressions group
                {
                    if (existingExpression != null)
                        expressions.Add(existingExpression);
                    else
                        expressions.Add(new SlotBlendShape { BlendShapeName = originalName, Value = value, Expose = false, UIName = null});

                    RemoveFromSlot(DefinitionSO.Slots, originalName);
                }
                else if (originalName.ToLower().StartsWith(CharacterAPI.BLENDSHAPE_PREFIX_CORRECTIVE.ToLower())) //corretive_ (spelling?) blendshaped names to be added to a corrective group. These will not be shown to the user as they are internal
                {
                    RemoveFromSlot(DefinitionSO.Slots, originalName);
                }
                else if (!originalName.Contains("_")) //Any blendshape who does not have an _ in the name, are industry standard names used in mocap type animations, so group these under Mocap
                {
                    if (existingMocap != null)
                        mocap.Add(existingMocap);
                    else
                        mocap.Add(new SlotBlendShape { BlendShapeName = originalName, Value = value, Expose = false, UIName = null });

                    RemoveFromSlot(DefinitionSO.Slots, originalName);
                }
                else if (renderers.Count > 1) //if there are blendshapes with the same name accross 2 or more renderers, then add them to a global blendshape group.
                {
                    if (existingGlobal != null)
                        globals.Add(existingGlobal);
                    else
                        globals.Add(new SlotBlendShape { BlendShapeName = originalName, Value = value, Expose = false, UIName = null });

                    RemoveFromSlot(DefinitionSO.Slots, originalName);
                }

                //those that are left will be prefixed with BC_ or FC_, etc. They will remain on the current slot. Add more else if rules here if more needed.
            }

            DefinitionSO.GlobalBlendShapes = globals.ToArray();
            DefinitionSO.ExpressionBlendShapes = expressions.ToArray();
            DefinitionSO.MocapBlendShapes = mocap.ToArray();
        }

        protected virtual SlotBlendShape GetExistingBlend(IEnumerable<SlotBlendShape> list, string name)
        {
            return list?.FirstOrDefault(b => b.BlendShapeName == name);
        }

        protected virtual void ApplyBlendShapeToAllSlots(string name, float value)
        {
            foreach (var slot in DefinitionSO.Slots)
            {
                var renderers = FindRenderers(slot);
                if (renderers.Count == 0) continue;

                foreach(var r in renderers)
                {
                    CharacterAPI.SetRendererBlendshapeValue(r, name, value);               
                }
            }
        }

        protected virtual void ApplyBlendShapeToRenderer(SkinnedMeshRenderer r, string name, float value)
        {
            if (r == null || r.sharedMesh == null) return;

            int idx = r.sharedMesh.GetBlendShapeIndex(name);
            if (idx >= 0)
                try
                {
                    r.SetBlendShapeWeight(idx, value);
                }
                catch (Exception)
                {
                    Debug.LogError($"???? {r.name} bs name: {name} bs value: value" );
                    throw;
                }
                
        }

        protected virtual void RemoveFromSlot(BodySlotItem[] slots, string blendName)
        {
            foreach (var slot in slots)
            {
                var list = new List<SlotBlendShape>(slot.SlotBlendShapes);
                list.RemoveAll(b => b.BlendShapeName == blendName);
                slot.SlotBlendShapes = list.ToArray();
            }
        }

        protected virtual Slots GetSlotFromName(string name)
        {
            string n = name.ToLower();

            if (n.Contains("head") || n.Contains("hair")) return Slots.Head;
            if (n.Contains("top")) return Slots.Top;
            if (n.Contains("hands")) return Slots.Hands;
            if (n.Contains("bottom")) return Slots.Bottom;
            if (n.Contains("feet")) return Slots.Feet;
            if (n.Contains("full")) return Slots.Top_Bottom;

            Debug.LogWarning($"One of the child skinned mesh renderers can not be mapped to a valid slot: {name}!");

            return Slots.None;
        }

        protected virtual SlotBlendShape[] GetExistingSlotBlendList(Slots slot)
        {
            var existing = DefinitionSO.Slots?.FirstOrDefault(s => s.BodySlot == slot);
            return existing?.SlotBlendShapes;
        }

        protected virtual bool TryGetExistingValue(IEnumerable<SlotBlendShape> list, string name, out float value)
        {
            var existing = list?.FirstOrDefault(b => b.BlendShapeName == name);

            if (existing != null)
            {
                value = existing.Value;
                return true;
            }

            value = 0f;
            return false;
        }

        protected virtual float GetRendererDefaultWeight(List<SkinnedMeshRenderer> renderers, string name)
        {
            foreach (var r in renderers)
            {
                int idx = r.sharedMesh.GetBlendShapeIndex(name);
                if (idx >= 0)
                    return r.GetBlendShapeWeight(idx);
            }

            return 0f;
        }

        private Texture2D CreateChannelPreview(Color32[] sourcePixels, int width, int height, ChannelEnum channel)
        {
            Texture2D preview = new Texture2D(width, height, TextureFormat.RGBA32, false);
            preview.wrapMode = TextureWrapMode.Clamp;
            preview.filterMode = FilterMode.Point; // important for mask maps

            Color32[] previewPixels = new Color32[sourcePixels.Length];

            for (int i = 0; i < sourcePixels.Length; i++)
            {
                byte value = 0;

                switch (channel)
                {
                    case ChannelEnum.R: value = sourcePixels[i].r; break;
                    case ChannelEnum.G: value = sourcePixels[i].g; break;
                    case ChannelEnum.B: value = sourcePixels[i].b; break;
                }

                previewPixels[i] = new Color32(value, value, value, 255);
            }

            preview.SetPixels32(previewPixels);
            preview.Apply();

            return preview;
        }

        #endregion
        public class TextureScanResult
        {
            public bool UsesR;
            public bool UsesG;
            public bool UsesB;
            public int NumberOfChannelsUsed = 0;

            public Texture2D RedPreview;        
            public Texture2D GreenPreview;      
            public Texture2D BluePreview;

           
        }

        public enum ChannelEnum
        {
            R,
            G,
            B        
        }

        [Serializable]
        public sealed class RendererSlotOverride
        {
            public SkinnedMeshRenderer Renderer;
            public Slots Slot;
        }

        [Serializable]
        public sealed class ItemMaterialSettings
        {
            public BodyDefinitionSO Body;
            public Material ClothingMaterial;
            public DefinitionBaseSO ClothingDefinition;
            public Texture2D BaseMap;
            public Texture2D MaskMap;
            public Texture2D NormalMap;
            public List<MaterialSlotAssignment> Assignments = new();
        }

        [Serializable]
        public sealed class MaterialSlotAssignment
        {
            public SkinnedMeshRenderer Renderer;
            public int Index;
            public ItemMaterialRole Role;
        }

        public enum ItemMaterialRole { Keep, Clothing, BodySkin }
    }
}
