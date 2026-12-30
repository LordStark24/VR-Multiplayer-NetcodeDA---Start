using System.Globalization;

namespace QFS
{
    internal static class FaceCaptureRoleNames
    {
        public static string Name(int faceRole) => (FaceRole)faceRole switch
        {
            FaceRole.Head => "Face",
            FaceRole.Eyes => "Eyes",
            FaceRole.FacialHair => "FacialHair",
            FaceRole.Teeth => "Teeth",
            FaceRole.Tongue => "Tongue",
            FaceRole.Eyelashes => "Eyelashes",
            FaceRole.Eyebrows => "Eyebrows",
            FaceRole.FaceDetail => "FaceDetail",
            _ => null
        };

        public static string Name(ResolvedCharacter resolved, CharacterCatalogSO catalog, int partIndex)
        {
            var part = catalog.Parts[partIndex];
            string name = Name(part.FaceRole);
            if (name == null) return catalog.PartAssets[partIndex].SourceRendererName;
            int ordinal = 0;
            foreach (var equipped in resolved.Parts)
            {
                if (equipped.PartIndex == partIndex) break;
                var earlier = catalog.Parts[equipped.PartIndex];
                if (earlier.FaceRole == part.FaceRole && !string.IsNullOrEmpty(earlier.CaptureAddress)) ordinal++;
            }
            return ordinal == 0 ? name : name + " " + (ordinal + 1).ToString(CultureInfo.InvariantCulture);
        }
    }
}
