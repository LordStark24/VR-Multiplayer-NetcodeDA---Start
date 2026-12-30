using System.Reflection;
using UnityEngine;

namespace QFS
{
    public class ClothInitCleaning : MonoBehaviour
    {
        // Finds MagicaCloth by name instead of referencing its type. This file sat in Scripts/Magica/
        // (the QFS.Runtime assembly) in v1.0 and keeps its GUID, so Unity's importer leaves the updated
        // file at that old path in projects updated from v1.0, where QFS.Runtime has no MagicaCloth2
        // reference. A direct type reference made the whole package fail to compile there.
        private const string MagicaClothTypeName = "MagicaCloth2.MagicaCloth";
        private static MethodInfo s_disableAutoBuild;

        private void Awake()
        {
            foreach (var component in GetComponents<Component>())
            {
                if (component == null || component.GetType().FullName != MagicaClothTypeName) continue;
                s_disableAutoBuild ??= component.GetType().GetMethod("DisableAutoBuild", BindingFlags.Public | BindingFlags.Instance, null, System.Type.EmptyTypes, null);
                s_disableAutoBuild?.Invoke(component, null);
                return;
            }
        }
    }
}
