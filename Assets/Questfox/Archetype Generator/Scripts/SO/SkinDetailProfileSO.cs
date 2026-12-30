using System;
using UnityEngine;

namespace QFS
{
    /// <summary>
    /// Experimental: may change or be removed in a future update.
    /// An age blend shape and its weight in a skin detail profile.
    /// </summary>
    [Serializable]
    public struct SkinDetailAgeMorph
    {
        [SerializeField] private string _name;
        [SerializeField] private float _weight;

        public string Name => _name;
        public float Weight => _weight;

        public SkinDetailAgeMorph(string name, float weight)
        {
            _name = name;
            _weight = weight;
        }
    }

    /// <summary>
    /// Experimental: may change or be removed in a future update.
    /// Artist strength controls of a skin detail profile.
    /// </summary>
    [Serializable]
    public struct SkinDetailArtistControls
    {
        [SerializeField, Range(0f, 2f)] private float _freckleDensity;
        [SerializeField, Range(0f, 2f)] private float _agePigment;
        [SerializeField, Range(0f, 2f)] private float _wrinkleRelief;
        [SerializeField, Range(0f, 3f)] private float _formStrength;
        [SerializeField, Range(0f, 2f)] private float _expressionStrength;

        public float FreckleDensity => _freckleDensity;
        public float AgePigment => _agePigment;
        public float WrinkleRelief => _wrinkleRelief;
        public float FormStrength => _formStrength;
        public float ExpressionStrength => _expressionStrength;

        public SkinDetailArtistControls(float freckleDensity, float agePigment, float wrinkleRelief, float formStrength, float expressionStrength)
        {
            _freckleDensity = freckleDensity;
            _agePigment = agePigment;
            _wrinkleRelief = wrinkleRelief;
            _formStrength = formStrength;
            _expressionStrength = expressionStrength;
        }

        public static SkinDetailArtistControls Default => new SkinDetailArtistControls(1f, 1f, 1f, 1.5f, 1f);
    }

    /// <summary>
    /// Experimental: may change or be removed in a future update.
    /// Maps and settings the skin details are drawn from.
    /// </summary>
    [CreateAssetMenu(menuName = "QFS/Characters Pack/Skin Detail Profile")]
    public sealed class SkinDetailProfileSO : ScriptableObject
    {
        public const int MapCount = 7;

        [SerializeField] private Texture2D _chart;
        [SerializeField] private Texture2D[] _maps = new Texture2D[MapCount];
        [SerializeField] private Vector4[] _decodeScale = new Vector4[MapCount];
        [SerializeField] private Vector4[] _decodeBias = new Vector4[MapCount];
        [SerializeField] private Vector4 _faceRect = new Vector4(.16f, .5378f, .68f, .4622f);
        [SerializeField] private Vector2 _mapUvScale = Vector2.one;
        [SerializeField] private Texture2D _bodyMask;
        [Tooltip("Freckle zone map, two panels in face rect space. \nLeft RGBA: nose, cheeks, forehead, chin and mouth (bright = early, black = clean). \nRight RGBA: nose growth line (tip 0, bridge 1), cheek growth line (beside the nose 0, outer cheek 1), surface stretch (two channels).")]
        [SerializeField] private Texture2D _freckleZoneMap;
        [SerializeField] private SkinDetailAgeMorph[] _ageMorphs = Array.Empty<SkinDetailAgeMorph>();
        [SerializeField] private SkinDetailArtistControls _artist = SkinDetailArtistControls.Default;
        [SerializeField] private Vector3 _handBackAxis;

        public Texture2D Chart => _chart;
        public Texture2D[] Maps => (Texture2D[])_maps.Clone();
        public Vector4[] DecodeScale => (Vector4[])_decodeScale.Clone();
        public Vector4[] DecodeBias => (Vector4[])_decodeBias.Clone();
        public Vector4 FaceRect => _faceRect;
        public Vector2 MapUvScale => _mapUvScale;
        public Texture2D BodyMask => _bodyMask;
        public Texture2D FreckleZoneMap => _freckleZoneMap;
        public SkinDetailAgeMorph[] AgeMorphs => (SkinDetailAgeMorph[])_ageMorphs.Clone();
        public SkinDetailArtistControls Artist => _artist;
        public Vector3 HandBackAxis => _handBackAxis;

        internal Texture2D GetMap(int index) => _maps[index];
        internal Vector4 GetDecodeScale(int index) => _decodeScale[index];
        internal Vector4 GetDecodeBias(int index) => _decodeBias[index];

#if UNITY_EDITOR
        internal void SetAuthoringData(Texture2D chart, Texture2D[] maps, Vector4[] decodeScale, Vector4[] decodeBias,
            Vector4 faceRect, SkinDetailAgeMorph[] ageMorphs, SkinDetailArtistControls artist, Texture2D bodyMask = null, Vector3? handBackAxis = null, Vector2? mapUvScale = null)
        {
            if (Application.isPlaying) throw new InvalidOperationException("Skin detail profiles cannot be changed during play mode");
            _chart = chart;
            _maps = (Texture2D[])maps.Clone();
            _decodeScale = (Vector4[])decodeScale.Clone();
            _decodeBias = (Vector4[])decodeBias.Clone();
            _faceRect = faceRect;
            _ageMorphs = (SkinDetailAgeMorph[])ageMorphs.Clone();
            _artist = artist;
            _bodyMask = bodyMask;
            if (handBackAxis.HasValue) _handBackAxis = handBackAxis.Value;
            if (mapUvScale.HasValue) _mapUvScale = mapUvScale.Value;
        }
#endif
    }
}
