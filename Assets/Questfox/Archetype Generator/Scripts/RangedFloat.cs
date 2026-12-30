namespace QFS
{
    [System.Serializable]
    public class RangedFloat
    {
        public float Min;
        public float Max;

        public RangedFloat() { }
        public RangedFloat(float min, float max)
        {
            Min = min;
            Max = max;
        }

        public static implicit operator RangedFloat((float, float) value)
        {
            return new RangedFloat(value.Item1, value.Item2);
        }

        public static implicit operator RangedFloat(float value)
        {
            return new RangedFloat(value, value);
        }
    }
}
