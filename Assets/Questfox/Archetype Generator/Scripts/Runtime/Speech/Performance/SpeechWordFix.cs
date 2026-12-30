using System;

namespace QFS
{
    [Serializable]
    public struct SpeechWordFix
    {
        public int Word;
        public float Shift;
        public float Amount;

        public SpeechWordFix(int word, float shift, float amount)
        {
            Word = word;
            Shift = shift;
            Amount = amount;
        }
    }
}
