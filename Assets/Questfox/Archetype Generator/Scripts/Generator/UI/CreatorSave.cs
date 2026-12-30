using System;
using System.IO;
using UnityEngine;

namespace QFS
{
    // Saving from the creator's own windows: a file or folder that can't be written gets a message instead of only a
    // Console error, and the caller learns that nothing was saved.
    internal static class CreatorSave
    {
        public static bool Try(string what, Action save)
        {
            try
            {
                save();
                return true;
            }
            catch (Exception e) when (e is UnauthorizedAccessException || e is IOException)
            {
                Debug.LogError($"[CreatorSave] The {what} could not be saved: {e.Message}");
                ModalWindow.Instance.Show($"This {what} could not be saved.", Advice(e), "OK");
                return false;
            }
        }

        private static string Advice(Exception e)
        {
            if (!(e is UnauthorizedAccessException))
                return "Try a shorter name, and check that the disk isn't full.";
#if UNITY_EDITOR
            return "The file is write-protected. Unlock it (with version control: check it out), then save again.";
#else
            return "The game may not write to its folder. Move it to another folder, for example Documents, then save again.";
#endif
        }
    }
}
