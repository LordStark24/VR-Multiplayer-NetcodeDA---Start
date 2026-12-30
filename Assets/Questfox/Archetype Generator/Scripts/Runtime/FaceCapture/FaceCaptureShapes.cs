using System;
using System.Collections.Generic;

namespace QFS
{
    public enum FaceCaptureShape
    {
        BrowDownLeft = 0, BrowDownRight = 1, BrowInnerUp = 2, BrowOuterUpLeft = 3, BrowOuterUpRight = 4,
        CheekPuff = 5, CheekSquintLeft = 6, CheekSquintRight = 7,
        EyeBlinkLeft = 8, EyeBlinkRight = 9, EyeLookDownLeft = 10, EyeLookDownRight = 11, EyeLookInLeft = 12,
        EyeLookInRight = 13, EyeLookOutLeft = 14, EyeLookOutRight = 15, EyeLookUpLeft = 16, EyeLookUpRight = 17,
        EyeSquintLeft = 18, EyeSquintRight = 19, EyeWideLeft = 20, EyeWideRight = 21,
        JawForward = 22, JawLeft = 23, JawOpen = 24, JawRight = 25,
        MouthClose = 26, MouthDimpleLeft = 27, MouthDimpleRight = 28, MouthFrownLeft = 29, MouthFrownRight = 30,
        MouthFunnel = 31, MouthLeft = 32, MouthLowerDownLeft = 33, MouthLowerDownRight = 34, MouthPressLeft = 35,
        MouthPressRight = 36, MouthPucker = 37, MouthRight = 38, MouthRollLower = 39, MouthRollUpper = 40,
        MouthShrugLower = 41, MouthShrugUpper = 42, MouthSmileLeft = 43, MouthSmileRight = 44, MouthStretchLeft = 45,
        MouthStretchRight = 46, MouthUpperUpLeft = 47, MouthUpperUpRight = 48,
        NoseSneerLeft = 49, NoseSneerRight = 50, TongueOut = 51
    }

    public enum FaceCaptureViseme
    {
        Sil = 0, PP = 1, FF = 2, TH = 3, DD = 4, Kk = 5, CH = 6, SS = 7, Nn = 8, RR = 9, Aa = 10, E = 11, I = 12, O = 13, U = 14
    }

    [Flags]
    public enum FaceRegion
    {
        None = 0,
        Gaze = 1,
        Blink = 2,
        EyeArea = 4,
        Brows = 8,
        JawMouth = 16,
        Nose = 32,
        Head = 64,
        All = Gaze | Blink | EyeArea | Brows | JawMouth | Nose | Head
    }

    public static class FaceCaptureShapes
    {
        public const int ArKitCount = 52;
        public const int VisemeCount = 15;
        internal const int OutputCount = ArKitCount + VisemeCount;
        internal const string VisemePrefix = "viseme_";
        internal const string DerivedPrefix = "QFS.";

        private static readonly string[] s_names =
        {
            "browDownLeft", "browDownRight", "browInnerUp", "browOuterUpLeft", "browOuterUpRight",
            "cheekPuff", "cheekSquintLeft", "cheekSquintRight",
            "eyeBlinkLeft", "eyeBlinkRight", "eyeLookDownLeft", "eyeLookDownRight", "eyeLookInLeft",
            "eyeLookInRight", "eyeLookOutLeft", "eyeLookOutRight", "eyeLookUpLeft", "eyeLookUpRight",
            "eyeSquintLeft", "eyeSquintRight", "eyeWideLeft", "eyeWideRight",
            "jawForward", "jawLeft", "jawOpen", "jawRight",
            "mouthClose", "mouthDimpleLeft", "mouthDimpleRight", "mouthFrownLeft", "mouthFrownRight",
            "mouthFunnel", "mouthLeft", "mouthLowerDownLeft", "mouthLowerDownRight", "mouthPressLeft",
            "mouthPressRight", "mouthPucker", "mouthRight", "mouthRollLower", "mouthRollUpper",
            "mouthShrugLower", "mouthShrugUpper", "mouthSmileLeft", "mouthSmileRight", "mouthStretchLeft",
            "mouthStretchRight", "mouthUpperUpLeft", "mouthUpperUpRight",
            "noseSneerLeft", "noseSneerRight", "tongueOut",
            "viseme_sil", "viseme_PP", "viseme_FF", "viseme_TH", "viseme_DD", "viseme_kk", "viseme_CH", "viseme_SS",
            "viseme_nn", "viseme_RR", "viseme_aa", "viseme_E", "viseme_I", "viseme_O", "viseme_U"
        };

        private static readonly Dictionary<string, int> s_exact = BuildExact();
        private static readonly Dictionary<string, int> s_loose = BuildLoose();
        private static readonly FaceRegion[] s_regions = BuildRegions();
        private static readonly int[] s_mirror = BuildMirror();

        private static readonly IReadOnlyList<string> s_readOnlyNames = Array.AsReadOnly(s_names);

        public static string NameOf(FaceCaptureShape shape) => s_names[(int)shape];

        public static string NameOf(FaceCaptureViseme viseme) => s_names[VisemeOutput(viseme)];

        public static FaceRegion RegionOf(FaceCaptureShape shape) => s_regions[(int)shape];

        public static bool TryParseShape(string name, out FaceCaptureShape shape)
        {
            bool parsed = TryParse(name, out int output) && !IsViseme(output);
            shape = parsed ? (FaceCaptureShape)output : default;
            return parsed;
        }

        public static bool TryParseViseme(string name, out FaceCaptureViseme viseme)
        {
            bool parsed = TryParse(name, out int output) && IsViseme(output);
            viseme = parsed ? (FaceCaptureViseme)(output - ArKitCount) : default;
            return parsed;
        }

        internal static IReadOnlyList<string> Names => s_readOnlyNames;

        internal static string NameOf(int output) => s_names[output];

        internal static bool IsViseme(int output) => output >= ArKitCount;

        internal static int VisemeOutput(FaceCaptureViseme viseme) => ArKitCount + (int)viseme;

        internal static FaceRegion RegionOf(int output) => s_regions[output];

        internal static int Mirror(int output) => s_mirror[output];

        internal static bool IsLeft(int output) => output < ArKitCount && s_names[output].EndsWith("Left", StringComparison.Ordinal);

        internal static bool IsRight(int output) => output < ArKitCount && s_names[output].EndsWith("Right", StringComparison.Ordinal);

        internal static bool TryParseExact(string name, out int output)
        {
            output = -1;
            return name != null && s_exact.TryGetValue(name, out output);
        }

        internal static bool TryParse(string name, out int output)
        {
            output = -1;
            if (string.IsNullOrEmpty(name)) return false;
            string key = StripCurvePrefix(name);
            if (key.EndsWith("_L", StringComparison.Ordinal)) key = key.Substring(0, key.Length - 2) + "Left";
            else if (key.EndsWith("_R", StringComparison.Ordinal)) key = key.Substring(0, key.Length - 2) + "Right";
            return s_loose.TryGetValue(key, out output);
        }

        internal static bool IsCaptureChannelName(string channelName)
        {
            if (string.IsNullOrEmpty(channelName)) return false;
            int plus = channelName.IndexOf('+');
            string head = plus < 0 ? channelName : channelName.Substring(0, plus);
            return s_exact.TryGetValue(head, out int output) && output < ArKitCount;
        }

        internal static bool TrySplitCorrective(string channelName, out int output, out string stableName)
        {
            output = -1;
            stableName = null;
            if (string.IsNullOrEmpty(channelName)) return false;
            int plus = channelName.IndexOf('+');
            if (plus <= 0 || plus == channelName.Length - 1) return false;
            if (!s_exact.TryGetValue(channelName.Substring(0, plus), out output) || output >= ArKitCount) return false;
            stableName = channelName.Substring(plus + 1);
            return true;
        }

        private static string StripCurvePrefix(string name)
        {
            int slash = name.LastIndexOf('/');
            if (slash >= 0) name = name.Substring(slash + 1);
            if (name.StartsWith("blendShape", StringComparison.Ordinal))
            {
                int dot = name.IndexOf('.');
                if (dot > 0)
                {
                    bool digits = true;
                    for (int i = "blendShape".Length; i < dot; i++) digits &= char.IsDigit(name[i]);
                    if (digits) name = name.Substring(dot + 1);
                }
            }
            return name;
        }

        private static Dictionary<string, int> BuildExact()
        {
            var map = new Dictionary<string, int>(OutputCount, StringComparer.Ordinal);
            for (int i = 0; i < s_names.Length; i++) map.Add(s_names[i], i);
            return map;
        }

        private static Dictionary<string, int> BuildLoose()
        {
            var map = new Dictionary<string, int>(OutputCount * 2, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < s_names.Length; i++)
            {
                map[s_names[i]] = i;
                if (i >= ArKitCount) map[s_names[i].Substring(VisemePrefix.Length)] = i;
            }
            return map;
        }

        private static FaceRegion[] BuildRegions()
        {
            var regions = new FaceRegion[OutputCount];
            for (int i = 0; i < OutputCount; i++)
            {
                string name = s_names[i];
                regions[i] = name switch
                {
                    _ when i >= ArKitCount => FaceRegion.JawMouth,
                    _ when name.StartsWith("eyeBlink", StringComparison.Ordinal) => FaceRegion.Blink,
                    _ when name.StartsWith("eyeLook", StringComparison.Ordinal) => FaceRegion.Gaze,
                    _ when name.StartsWith("eyeSquint", StringComparison.Ordinal) || name.StartsWith("eyeWide", StringComparison.Ordinal)
                        || name.StartsWith("cheekSquint", StringComparison.Ordinal) => FaceRegion.EyeArea,
                    _ when name.StartsWith("brow", StringComparison.Ordinal) => FaceRegion.Brows,
                    _ when name.StartsWith("noseSneer", StringComparison.Ordinal) => FaceRegion.Nose,
                    _ => FaceRegion.JawMouth
                };
            }
            return regions;
        }

        private static int[] BuildMirror()
        {
            var mirror = new int[OutputCount];
            for (int i = 0; i < OutputCount; i++)
            {
                string name = s_names[i];
                string other = name;
                if (name.EndsWith("Left", StringComparison.Ordinal)) other = name.Substring(0, name.Length - 4) + "Right";
                else if (name.EndsWith("Right", StringComparison.Ordinal)) other = name.Substring(0, name.Length - 5) + "Left";
                mirror[i] = Array.IndexOf(s_names, other);
            }
            return mirror;
        }
    }
}
