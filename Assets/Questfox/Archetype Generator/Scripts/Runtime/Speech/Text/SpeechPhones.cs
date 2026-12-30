using System.Collections.Generic;

namespace QFS
{
    internal static class SpeechPhones
    {
        internal const byte None = 255;
        internal const int Count = 39;

        internal static readonly string[] Names =
        {
            "AA", "AE", "AH", "AO", "AW", "AY", "B", "CH", "D", "DH", "EH", "ER", "EY", "F", "G", "HH", "IH", "IY", "JH", "K",
            "L", "M", "N", "NG", "OW", "OY", "P", "R", "S", "SH", "T", "TH", "UH", "UW", "V", "W", "Y", "Z", "ZH"
        };

        internal static readonly FaceCaptureViseme[] Anchor = new FaceCaptureViseme[Count];
        internal static readonly float[] Jaw = new float[Count];
        internal static readonly float[] Lip = new float[Count];
        internal static readonly bool[] Vowel = new bool[Count];
        internal static readonly bool[] Round = new bool[Count];
        internal static readonly SpeechContactKind[] Contact = new SpeechContactKind[Count];

        private static readonly Dictionary<string, byte> s_index = new Dictionary<string, byte>();
        private static readonly byte[] s_letters = new byte[128];

        static SpeechPhones()
        {
            for (byte index = 0; index < Count; index++) s_index[Names[index]] = index;
            Vowels();
            Consonants();
            Letters();
        }

        internal static byte Find(string name) => s_index.TryGetValue(name, out byte phone) ? phone : None;

        internal static bool TryParse(string token, out byte phone, out byte stress)
        {
            stress = 0;
            phone = None;
            if (string.IsNullOrEmpty(token)) return false;
            char last = token[token.Length - 1];
            string name = token.ToUpperInvariant();
            if (last >= '0' && last <= '2')
            {
                stress = (byte)(last - '0');
                name = name.Substring(0, name.Length - 1);
            }
            phone = Find(name);
            if (phone != None && Vowel[phone] && last < '0') stress = 1;
            return phone != None;
        }

        internal static byte FromLetter(char letter) => letter < 128 ? s_letters[char.ToLowerInvariant(letter)] : None;

        private static void Set(string name, FaceCaptureViseme anchor, float jaw, float lip, bool vowel = false, bool round = false,
            SpeechContactKind contact = SpeechContactKind.None)
        {
            byte index = s_index[name];
            Anchor[index] = anchor;
            Jaw[index] = jaw;
            Lip[index] = lip;
            Vowel[index] = vowel;
            Round[index] = round;
            Contact[index] = contact;
        }

        private static void Vowels()
        {
            Set("AA", FaceCaptureViseme.Aa, .7f, 1f, true);
            Set("AE", FaceCaptureViseme.Aa, .6f, 1f, true);
            Set("AH", FaceCaptureViseme.Aa, .5f, 1f, true);
            Set("AO", FaceCaptureViseme.O, .6f, 1f, true, true);
            Set("AW", FaceCaptureViseme.Aa, .6f, 1f, true, true);
            Set("AY", FaceCaptureViseme.Aa, .6f, 1f, true);
            Set("EH", FaceCaptureViseme.E, .45f, 1f, true);
            Set("ER", FaceCaptureViseme.RR, .3f, 1f, true, true);
            Set("EY", FaceCaptureViseme.E, .4f, 1f, true);
            Set("IH", FaceCaptureViseme.I, .3f, 1f, true);
            Set("IY", FaceCaptureViseme.I, .2f, 1f, true);
            Set("OW", FaceCaptureViseme.O, .45f, 1f, true, true);
            Set("OY", FaceCaptureViseme.O, .5f, 1f, true, true);
            Set("UH", FaceCaptureViseme.U, .3f, 1f, true, true);
            Set("UW", FaceCaptureViseme.U, .2f, 1f, true, true);
        }

        private static void Consonants()
        {
            Set("B", FaceCaptureViseme.PP, 0f, 1f, contact: SpeechContactKind.Bilabial);
            Set("M", FaceCaptureViseme.PP, 0f, 1f, contact: SpeechContactKind.Bilabial);
            Set("P", FaceCaptureViseme.PP, 0f, 1f, contact: SpeechContactKind.Bilabial);
            Set("F", FaceCaptureViseme.FF, SpeechLabiodentalTarget.Jaw, 1f, contact: SpeechContactKind.Labiodental);
            Set("V", FaceCaptureViseme.FF, SpeechLabiodentalTarget.Jaw, 1f, contact: SpeechContactKind.Labiodental);
            Set("TH", FaceCaptureViseme.TH, .15f, 1f);
            Set("DH", FaceCaptureViseme.TH, .15f, 1f);
            Set("D", FaceCaptureViseme.DD, .2f, .3f);
            Set("T", FaceCaptureViseme.DD, .2f, .3f);
            Set("N", FaceCaptureViseme.Nn, .2f, .3f);
            Set("L", FaceCaptureViseme.Nn, .2f, .3f);
            Set("K", FaceCaptureViseme.Kk, .25f, .3f);
            Set("G", FaceCaptureViseme.Kk, .25f, .3f);
            Set("NG", FaceCaptureViseme.Kk, .25f, .3f);
            Set("HH", FaceCaptureViseme.Kk, .4f, .2f);
            Set("S", FaceCaptureViseme.SS, .05f, 1f);
            Set("Z", FaceCaptureViseme.SS, .05f, 1f);
            Set("SH", FaceCaptureViseme.CH, .1f, 1f, round: true);
            Set("CH", FaceCaptureViseme.CH, .1f, 1f, round: true);
            Set("JH", FaceCaptureViseme.CH, .1f, 1f, round: true);
            Set("ZH", FaceCaptureViseme.CH, .1f, 1f, round: true);
            Set("R", FaceCaptureViseme.RR, .2f, 1f, round: true);
            Set("W", FaceCaptureViseme.U, .15f, 1f, round: true);
            Set("Y", FaceCaptureViseme.I, .2f, .5f);
        }

        private static void Letters()
        {
            for (int index = 0; index < s_letters.Length; index++) s_letters[index] = None;
            const string map = "aAE bB cK dD eEH fF gG hHH iIH jJH kK lL mM nN oAA pP qK rR sS tT uAH vV wW xK yIY zZ";
            foreach (string entry in map.Split(' ')) s_letters[entry[0]] = s_index[entry.Substring(1)];
        }
    }
}
