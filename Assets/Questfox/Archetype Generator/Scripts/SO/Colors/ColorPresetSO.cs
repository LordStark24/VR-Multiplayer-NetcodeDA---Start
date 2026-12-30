using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;

namespace QFS
{
    // This interface ensures both types have the same data structure
    internal interface IColorData
    {
        Texture Texture { get; set; }
        List<Texture> Textures { get; set; }
        Color Color { get; set; }
        float Smoothness { get; set; }
        float Metalic { get; set; }
    }

    // The "Unsaved" version: Serializes directly inside the parent SO
    [Serializable]
    public class InlineColorData : IColorData
    {
        [SerializeField, FormerlySerializedAs("_texture")] private List<Texture> _textures = new();
        [SerializeField] private Color _color;
        [SerializeField, Range(0, 1)] private float _smoothness;
        [SerializeField, Range(0, 1)] private float _metalic;
        [SerializeField, FormerlySerializedAs("_textureAddressableLabels")] private List<string> _textureIds = new();

        // Keys resolved against ArchetypeGeneratorRootSO.SkinColorTextures (TextureRegistry.Resolve).
        public List<string> TextureIds
        {
            get => _textureIds;
            set => _textureIds = value ?? new List<string>();
        }

        public List<Texture> Textures { get => _textures; set => _textures = value ?? new List<Texture>(); }
        public Texture Texture
        {
            get => _textures != null && _textures.Count > 0 ? _textures[0] : null;
            set
            {
                _textures ??= new List<Texture>();
                if (_textures.Count == 0)
                    _textures.Add(value);
                else
                    _textures[0] = value;
            }
        }
        public Color Color { get => _color; set => _color = value; }
        public float Smoothness { get => _smoothness; set => _smoothness = value; }
        public float Metalic { get => _metalic; set => _metalic = value; }

        public Texture GetTexture(int index) =>
            _textures != null && index >= 0 && index < _textures.Count ? _textures[index] : null;

        public InlineColorData Copy()
        {
            var newColorData = new InlineColorData();
            newColorData.Textures = _textures != null ? new List<Texture>(_textures) : new List<Texture>();
            newColorData.TextureIds = _textureIds != null ? new List<string>(_textureIds) : new List<string>();
            newColorData.Color = _color;
            newColorData.Smoothness = _smoothness;
            newColorData.Metalic = _metalic;

            return newColorData;
        }
    }

    // The "Saved" version: Exists as a file on your drive
    [CreateAssetMenu(menuName = "QFS/Characters Pack/Color Preset")]
    public class ColorPresetSO : ScriptableObject, IColorData
    {
        [SerializeField, FormerlySerializedAs("_texture")] private List<Texture> _textures = new();
        [SerializeField,              FormerlySerializedAs("Color"     )] private Color _color;
        [SerializeField, Range(0, 1), FormerlySerializedAs("Smoothness")] private float _smoothness;
        [SerializeField, Range(0, 1), FormerlySerializedAs("Metalic"   )] private float _metallic;

        public List<Texture> Textures { get => _textures; set => _textures = value ?? new List<Texture>(); }
        public Texture Texture
        {
            get => _textures != null && _textures.Count > 0 ? _textures[0] : null;
            set
            {
                _textures ??= new List<Texture>();
                if (_textures.Count == 0)
                    _textures.Add(value);
                else
                    _textures[0] = value;
            }
        }
        public Color Color { get => _color; set => _color = value; }
        public float Smoothness { get => _smoothness; set => _smoothness = value; }
        public float Metalic { get => _metallic; set => _metallic = value; }
    }
}
