using System;
using UnityEngine;

namespace QFS
{
    internal sealed class CharacterRigBinding : IDisposable
    {
        public CompiledBody Body { get; private set; }
        public GameObject ShellInstance { get; private set; }
        public Transform[] Bones { get; private set; } = new Transform[0];
        public Animator Animator { get; private set; }

        public bool IsBound => ShellInstance != null && Bones != null && Bones.Length > 0;
        public Transform Root => ShellInstance != null ? ShellInstance.transform : null;

        private Vector3[] _originalScales = new Vector3[0];
        private Vector3[] _restPositions = new Vector3[0];
        private Quaternion[] _restRotations = new Quaternion[0];
        private Vector3[] _restScales = new Vector3[0];
        private Matrix4x4[] _restMatrices = new Matrix4x4[0];
        private int[] _parents = new int[0];
        private Matrix4x4[] _parentRestMatrices = new Matrix4x4[0];
        private int _restRevision;
        private readonly System.Collections.Generic.Dictionary<PhysicsDefinition, string> _restSignatures = new System.Collections.Generic.Dictionary<PhysicsDefinition, string>();
        private readonly System.Collections.Generic.Dictionary<PhysicsDefinition, int> _restSignatureRevisions = new System.Collections.Generic.Dictionary<PhysicsDefinition, int>();

        public static CharacterRigBinding Bind(Transform shellRoot, CompiledBody body)
        {
            var binding = new CharacterRigBinding
            {
                Body = body,
                ShellInstance = shellRoot != null ? shellRoot.gameObject : null,
                Bones = new Transform[body.BoneNames.Count],
                _originalScales = new Vector3[body.BoneNames.Count], _restPositions = new Vector3[body.BoneNames.Count],
                _restRotations = new Quaternion[body.BoneNames.Count], _restScales = new Vector3[body.BoneNames.Count],
                _restMatrices = new Matrix4x4[body.BoneNames.Count], _parents = new int[body.BoneNames.Count], _parentRestMatrices = new Matrix4x4[body.BoneNames.Count]
            };
            Transform root = shellRoot;
            var boneIndices = new System.Collections.Generic.Dictionary<Transform, int>(body.BoneNames.Count);
            var rootWorldToLocal = root.worldToLocalMatrix;
            for (int b = 0; b < body.BoneNames.Count; b++)
            {
                var path = body.BoneChildPaths[b];
                Transform current = root;
                bool found = true;
                for (int i = 0; i < path.Count; i++)
                {
                    current = current.GetChild(path[i]);
                    if (current == null)
                    {
                        found = false;
                        break;
                    }
                }
                binding.Bones[b] = found ? current : null;
                if (found)
                {
                    binding._originalScales[b] = current.localScale; binding._restScales[b] = current.localScale;
                    binding._restPositions[b] = current.localPosition; binding._restRotations[b] = current.localRotation;
                }
                binding._parents[b] = -1;
                if (boneIndices.TryGetValue(current.parent, out int parent)) binding._parents[b] = parent;
                else binding._parentRestMatrices[b] = rootWorldToLocal * current.parent.localToWorldMatrix;
                boneIndices.Add(current, b);
            }
            binding.Animator = shellRoot != null ? shellRoot.GetComponentInChildren<Animator>() : null;
            binding.UpdateRestMatrices();
            return binding;
        }

        public Transform FindBone(int rigBoneIndex)
        {
            return rigBoneIndex >= 0 && rigBoneIndex < Bones.Length ? Bones[rigBoneIndex] : null;
        }

        public int FindBoneIndex(string boneName)
        {
            return Body != null ? Body.FindBone(boneName) : -1;
        }

        internal Quaternion RestLocalRotation(int boneIndex) => _restRotations[boneIndex];
        internal Matrix4x4 RestBoneToRoot(int bone) => _restMatrices[bone];
        internal int RestRevision => _restRevision;

        // Puts a copy of this rig's bones, given in Bones order, into the built pose without animation.
        internal void ApplyRestPose(Transform[] bones)
        {
            for (int index = 0; index < bones.Length; index++)
            {
                if (bones[index] == null) continue;
                bones[index].localPosition = _restPositions[index];
                bones[index].localRotation = _restRotations[index];
                bones[index].localScale = _restScales[index];
            }
        }

        public void ApplyHeight(float height)
        {
            SetScale(Body.HeightAdjustBoneIndex, Vector3.one * (1f + height));
        }

        public void ApplyAdjustments(ResolvedCharacter resolved)
        {
            Transform foot = FindBone(Body.LeftFootIndex);
            float footY = foot != null ? foot.position.y : 0f;
            ApplyHeight(resolved.Height);
            SetScale(Body.HeadSizeBoneIndex, Vector3.one * (1f + resolved.HeadSize - resolved.Height));
            float fatness = resolved.TryFindMorph("BC_Fatness", out var morph) ? morph.Value : 0f;
            float shoulders = 1f + resolved.Shoulders + fatness * 0.0015f;
            SetScale(Body.LeftShoulderIndex, new Vector3(shoulders, shoulders, 1f));
            SetScale(Body.RightShoulderIndex, new Vector3(shoulders, shoulders, 1f));
            if (foot != null)
                Root.position += Vector3.up * (footY - foot.position.y);
            UpdateRestMatrices();
        }

        private void SetScale(int index, Vector3 factors)
        {
            Transform bone = FindBone(index);
            if (bone != null)
            {
                bone.localScale = Vector3.Scale(_originalScales[index], factors); _restScales[index] = bone.localScale;
            }
        }

        private void UpdateRestMatrices()
        {
            bool changed = false;
            for (int index = 0; index < Bones.Length; index++)
            {
                var local = Matrix4x4.TRS(_restPositions[index], _restRotations[index], _restScales[index]);
                var rest = (_parents[index] >= 0 ? _restMatrices[_parents[index]] : _parentRestMatrices[index]) * local;
                changed |= !SameBits(rest, _restMatrices[index]);
                _restMatrices[index] = rest;
            }
            if (changed) _restRevision++;
        }

        private static bool SameBits(Matrix4x4 a, Matrix4x4 b)
        {
            for (int component = 0; component < 16; component++)
                if (System.BitConverter.SingleToInt32Bits(a[component]) != System.BitConverter.SingleToInt32Bits(b[component])) return false;
            return true;
        }

        internal string RestSignature(PhysicsDefinition definition)
        {
            if (_restSignatures.TryGetValue(definition, out var cached) && _restSignatureRevisions.TryGetValue(definition, out int revision) && revision == _restRevision)
                return cached;
            var selected = new System.Collections.Generic.SortedSet<int>();
            foreach (string name in definition.RestBoneNames) selected.Add(Body.FindBone(name));
            var builder = new System.Text.StringBuilder();
            foreach (int index in selected)
            {
                builder.Append(index).Append(':');
                for (int component = 0; component < 16; component++) builder.Append(GeometryKey.CanonicalFloat(_restMatrices[index][component]).ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append(',');
            }
            cached = builder.ToString();
            _restSignatures[definition] = cached;
            _restSignatureRevisions[definition] = _restRevision;
            return cached;
        }

        public void ResetAdjustments()
        {
            for (int i = 0; i < Bones.Length; i++)
                if (Bones[i] != null) { Bones[i].localScale = _originalScales[i]; _restScales[i] = _originalScales[i]; }
            UpdateRestMatrices();
        }

        public void Dispose()
        {
            Bones = new Transform[0];
            Animator = null;
            ShellInstance = null;
            Body = null;
            _originalScales = new Vector3[0];
            _restPositions = new Vector3[0]; _restRotations = new Quaternion[0]; _restScales = new Vector3[0];
            _restMatrices = new Matrix4x4[0]; _parentRestMatrices = new Matrix4x4[0]; _parents = new int[0];
            _restSignatures.Clear(); _restSignatureRevisions.Clear();
        }
    }
}
