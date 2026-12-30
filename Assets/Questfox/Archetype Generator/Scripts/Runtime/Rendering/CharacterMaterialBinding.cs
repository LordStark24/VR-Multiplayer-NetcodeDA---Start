using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    internal sealed class CharacterMaterialBinding
    {
        public readonly struct RecordPart
        {
            public RecordPart(int partIndex, int recordIndex)
            {
                PartIndex = partIndex;
                RecordIndex = recordIndex;
            }

            public int PartIndex { get; }
            public int RecordIndex { get; }
        }

        private readonly Color[] _table = new Color[AppearanceRecord.TableWidth * AppearanceRecord.TableHeight];
        private readonly Color[] _scratch = new Color[AppearanceRecord.TexelsPerRecord];
        private readonly bool[] _recordDirty = new bool[AppearanceRecord.RecordsPerGroup];
        private readonly AppearanceRecord[] _records = new AppearanceRecord[AppearanceRecord.RecordsPerGroup];
        private readonly List<RecordPart> _recordParts = new List<RecordPart>();
        private int[] _basePages;
        private int[] _maskPages;
        private int[] _normalPages;
        private Texture2D _tableTexture;
        private bool _textureCreated;
        private TextureLibrarySO _directLibrary;
        private bool _direct;
        private SkinDetailBinding _skinDetails;

        internal bool DrivesSkinExpression => _skinDetails != null && _skinDetails.DrivesExpression;
        internal float SkinDisplacementRadius => _skinDetails != null ? _skinDetails.DisplacementRadius : 0f;
        internal void SetSkinExpression(Vector3 activation) => _skinDetails?.SetExpression(activation);

        internal string Key;
        internal int References;
        internal CharacterAppearance Owner;
        public Material Material { get; private set; }
        public bool UniformRecord { get; private set; }
        public int UniformRecordId { get; private set; }
        public IReadOnlyList<RecordPart> RecordParts => _recordParts;
        internal bool UsesTexturePages => _basePages != null;

        internal IReadOnlyList<int> PagesFor(string role) => role == "base" ? _basePages : role == "mask" ? _maskPages : _normalPages;

        // The table for a copy of this material whose arrays hold only some slices of each page: records keep
        // their binding slots, and each slice becomes its position in the copy's array.
        internal Color[] CopyTable(System.Func<string, TextureAddress, int> slice)
        {
            var table = new Color[_table.Length];
            var scratch = new Color[AppearanceRecord.TexelsPerRecord];
            for (int index = 0; index < _records.Length; index++)
            {
                if (_records[index] == null)
                {
                    AppearanceRecord.WriteNeutralRecord(table, index);
                    continue;
                }
                var record = _records[index].Copy();
                record.BaseAddress = Moved("base", record.BaseAddress);
                record.MaskAddress = Moved("mask", record.MaskAddress);
                record.NormalAddress = Moved("normal", record.NormalAddress);
                WriteRecordTexels(table, scratch, index, record);
            }
            return table;

            TextureAddress Moved(string role, TextureAddress address) => address.IsValid ? new TextureAddress(address.Page, slice(role, address)) : address;
        }

        public bool InitializeOptimized(TextureLibrarySO library, int[] basePages, int[] maskPages, int[] normalPages, Material template)
        {
            if (Material == null)
            {
                Material = new Material(template);
                Material.name = "CharacterApparel (Runtime)";
            }
            if (Material == null || !Material.HasProperty(CharacterApparelProgram.TableProperty))
                return false;
            _basePages = (int[])basePages.Clone();
            _maskPages = (int[])maskPages.Clone();
            _normalPages = (int[])normalPages.Clone();
            CharacterApparelProgram.BindArrays(Material, library, basePages, maskPages, normalPages);
            EnsureTableTexture();
            Material.SetTexture(CharacterApparelProgram.TableProperty, _tableTexture);
            return true;
        }

        public void InitializeDirect(Material source, TextureLibrarySO library = null)
        {
            Material = OriginalMaterialProgram.CreateDerived(source);
            _direct = true;
            _directLibrary = library;
            UniformRecord = false;
        }

        internal void ApplyRenderState(MaterialDescriptor descriptor) => descriptor.ApplyLegacyRenderState(Material);

        public void RebindPages(TextureLibrarySO library, int[] basePages, int[] maskPages, int[] normalPages)
        {
            if (SamePages(_basePages, basePages) && SamePages(_maskPages, maskPages) && SamePages(_normalPages, normalPages)) return;
            _basePages = (int[])basePages.Clone();
            _maskPages = (int[])maskPages.Clone();
            _normalPages = (int[])normalPages.Clone();
            CharacterApparelProgram.BindArrays(Material, library, basePages, maskPages, normalPages);
            for (int record = 0; record < _records.Length; record++)
                if (_records[record] != null) _recordDirty[record] = true;
        }

        private static bool SamePages(int[] left, int[] right)
        {
            for (int index = 0; index < right.Length; index++) if (left[index] != right[index]) return false;
            return true;
        }

        public void InitializeEye(Material source, SnapshotEyeState eyes)
        {
            Material = OriginalMaterialProgram.CreateDerived(source);
            OriginalMaterialProgram.ApplyEyeState(Material, eyes);
        }

        public void SetUniformRecord(int recordId)
        {
            UniformRecord = true;
            UniformRecordId = recordId;
            if (Material != null && Material.HasProperty(CharacterApparelProgram.RecordIdProperty))
                Material.SetFloat(CharacterApparelProgram.RecordIdProperty, recordId);
        }

        public void SetRecordUvChannel(int channel)
        {
            Material.SetFloat(CharacterApparelProgram.RecordChannelProperty, channel);
            Material.SetFloat(CharacterApparelProgram.RecordIdProperty, -1f);
        }

        public void MapRecordPart(int recordIndex, int partIndex)
        {
            for (int index = 0; index < _recordParts.Count; index++)
                if (_recordParts[index].RecordIndex == recordIndex)
                {
                    _recordParts[index] = new RecordPart(partIndex, recordIndex);
                    return;
                }
            _recordParts.Add(new RecordPart(partIndex, recordIndex));
        }

        public AppearanceRecord GetRecord(int recordIndex)
        {
            return recordIndex >= 0 && recordIndex < _records.Length ? _records[recordIndex] : null;
        }

        public void MarkRecordDirty(int recordIndex)
        {
            if (recordIndex >= 0 && recordIndex < _recordDirty.Length)
                _recordDirty[recordIndex] = true;
        }

        public void SetRecord(int recordIndex, AppearanceRecord record, int partIndex = -1)
        {
            if (recordIndex < 0 || recordIndex >= AppearanceRecord.RecordsPerGroup)
                return;
            // Publish re-sets the same resolved records the bind stage already uploaded; an
            // identical record on a clean table must not dirty the GPU upload again (streamed
            // publish quanta otherwise pay a full-table SetPixels+Apply per group).
            var existing = _records[recordIndex];
            bool unchanged = existing != null && record != null && existing.ValueEquals(record);
            _records[recordIndex] = record;
            if (unchanged && !_recordDirty[recordIndex])
            {
                if (partIndex >= 0) MapRecordPart(recordIndex, partIndex);
                return;
            }
            if (_direct)
            {
                ApplySkinDetails(record);
                if (Material.HasProperty(OriginalMaterialProgram.ChannelColorProperty(0)))
                    OriginalMaterialProgram.ApplyRecord(Material, record, _directLibrary);
                if (partIndex >= 0) MapRecordPart(recordIndex, partIndex);
                return;
            }
            EnsureTableTexture();
            WriteRecordTexels(_table, _scratch, recordIndex, record);
            _recordDirty[recordIndex] = true;
            if (partIndex >= 0)
                MapRecordPart(recordIndex, partIndex);
        }

        public void SetRecords(int firstRecord, IList<AppearanceRecord> records)
        {
            EnsureTableTexture();
            for (int i = 0; i < records.Count && firstRecord + i < AppearanceRecord.RecordsPerGroup; i++)
            {
                SetRecord(firstRecord + i, records[i]);
            }
        }

        public void ClearRecord(int recordIndex)
        {
            if (recordIndex < 0 || recordIndex >= AppearanceRecord.RecordsPerGroup)
                return;
            EnsureTableTexture();
            _records[recordIndex] = null;
            AppearanceRecord.WriteNeutralRecord(_table, recordIndex);
            _recordDirty[recordIndex] = true;
        }

        public void FlushTable()
        {
            if (_tableTexture == null || !_textureCreated)
                return;
            bool anyDirty = false;
            for (int i = 0; i < _recordDirty.Length; i++)
            {
                if (_recordDirty[i])
                {
                    anyDirty = true;
                    if (_records[i] != null) WriteRecordTexels(_table, _scratch, i, _records[i]);
                }
            }
            if (!anyDirty)
                return;
            _tableTexture.SetPixels(_table);
            _tableTexture.Apply(false, false);
            AppearanceRecord skin = null;
            for (int index = 0; index < _records.Length; index++)
                if (_records[index] != null && _records[index].HasSkinDetails)
                {
                    if (skin == null || _records[index].SkinDetailFace) skin = _records[index];
                    if (skin.SkinDetailFace) break;
                }
            ApplySkinDetails(skin);
            for (int i = 0; i < _recordDirty.Length; i++)
                _recordDirty[i] = false;
        }

        private void ApplySkinDetails(AppearanceRecord record)
        {
            if (_skinDetails == null && (record == null || !record.HasSkinDetails)) return;
            _skinDetails ??= new SkinDetailBinding(Material);
            _skinDetails.Apply(record, _direct);
            Owner?.UpdateSkinExpressionBinding(this);
        }

        public void ApplyToRenderer(Renderer renderer, int materialIndex = 0)
        {
            var sources = renderer.sharedMaterials;
            while (materialIndex >= sources.Length)
                System.Array.Resize(ref sources, sources.Length + 1);
            sources[materialIndex] = Material;
            renderer.sharedMaterials = sources;
            CharacterAPI.ClearPropertyBlock(renderer);
        }

        public void Release()
        {
            _skinDetails?.Release();
            if (_tableTexture != null)
            {
                RuntimeObjects.Destroy(_tableTexture);
                _tableTexture = null;
                _textureCreated = false;
            }
            if (Material != null)
            {
                RuntimeObjects.Destroy(Material);
                Material = null;
            }
            _recordParts.Clear();
        }

        private void EnsureTableTexture()
        {
            if (_textureCreated && _tableTexture != null)
                return;
            _tableTexture = new Texture2D(AppearanceRecord.TableWidth, AppearanceRecord.TableHeight, TextureFormat.RGBAFloat, false, true)
            {
                name = "AppearanceTable",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.DontSave
            };
            for (int i = 0; i < AppearanceRecord.RecordsPerGroup; i++)
            {
                if (!_recordDirty[i])
                    AppearanceRecord.WriteNeutralRecord(_table, i);
            }
            _tableTexture.SetPixels(_table);
            _tableTexture.Apply(false, false);
            _textureCreated = true;
        }

        private void WriteRecordTexels(Color[] table, Color[] scratch, int recordIndex, AppearanceRecord record)
        {
            record.WriteTexels(scratch);
            scratch[8].r = BindingSlot(_basePages, record.BaseAddress);
            scratch[8].b = BindingSlot(_maskPages, record.MaskAddress);
            scratch[9].r = BindingSlot(_normalPages, record.NormalAddress);
            for (int row = 0; row < AppearanceRecord.TexelsPerRecord; row++)
                table[AppearanceRecord.TableWidth * row + recordIndex] = scratch[row];
        }

        private static int BindingSlot(int[] pages, TextureAddress address)
        {
            if (!address.IsValid) return -1;
            int slot = System.Array.IndexOf(pages, address.Page);
            if (slot < 0) throw new System.InvalidOperationException("Appearance record references a texture page not bound by its material");
            return slot;
        }
    }
}
