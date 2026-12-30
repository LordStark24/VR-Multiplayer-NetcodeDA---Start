using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace QFS
{
    internal sealed class CompiledAssetList<T> : IReadOnlyList<T> where T : Object
    {
        private readonly List<string> _addresses;
        private readonly Action<int, T> _bind;
        private readonly Dictionary<int, T> _loaded = new Dictionary<int, T>();

        public CompiledAssetList(List<string> addresses, Action<int, T> bind = null)
        {
            _addresses = addresses;
            _bind = bind;
        }

        public int Count => _addresses.Count;

        public T this[int index]
        {
            get
            {
                if (_loaded.TryGetValue(index, out var asset) && asset != null) return asset;
                asset = Resources.Load<T>(_addresses[index]);
                if (asset == null) throw new InvalidOperationException("Compiled asset missing: " + _addresses[index]);
                _bind?.Invoke(index, asset);
                _loaded[index] = asset;
                return asset;
            }
        }

        public void Add(T asset)
        {
            _loaded.Add(_addresses.Count, asset);
            _addresses.Add(string.Empty);
        }

        public void AddAddress(string address) => _addresses.Add(address);
        public string AddressAt(int index) => _addresses[index];
        public void SetAddress(int index, string address) => _addresses[index] = address;
        public IEnumerator<T> GetEnumerator()
        {
            for (int index = 0; index < Count; index++) yield return this[index];
        }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
