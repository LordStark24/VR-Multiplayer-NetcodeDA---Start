namespace QFS
{
    [System.Serializable]
    public class EyeColorPreset
    {
        public RangedFloat IrisRadius        = new RangedFloat(0.393f, 0.393f);
        public RangedFloat IrisSoftness      = new RangedFloat(0.017f, 0.017f);
        public RangedFloat IrisDepth         = new RangedFloat(0.224f, 0.224f);
        public RangedFloat IrisDetail        = new RangedFloat(0.241f, 0.241f);
        public RangedFloat IrisDetailDensity = new RangedFloat(15f,    15f);
        public RangedFloat PupilRadius       = new RangedFloat(0.225f, 0.225f);
        public RangedFloat PupilSoftness     = new RangedFloat(0.065f, 0.065f);
        public RangedFloat SpecRadius        = new RangedFloat(0.035f, 0.035f);
        public RangedFloat SpecSoftness      = new RangedFloat(0.028f, 0.028f);
        public RangedFloat ShadowRadius      = new RangedFloat(1f,     1f);
        public RangedFloat ShadowOffset      = new RangedFloat(0.4f,   0.4f);
        public RangedFloat ShadowSoftness    = new RangedFloat(0.2f,   0.2f);
        public RangedFloat ShadowLightness   = new RangedFloat(0.3f,   0.3f);

        public EyeColorPreset Copy() => new EyeColorPreset
        {
            IrisRadius        = new RangedFloat(IrisRadius.Min,        IrisRadius.Max),
            IrisSoftness      = new RangedFloat(IrisSoftness.Min,      IrisSoftness.Max),
            IrisDepth         = new RangedFloat(IrisDepth.Min,         IrisDepth.Max),
            IrisDetail        = new RangedFloat(IrisDetail.Min,        IrisDetail.Max),
            IrisDetailDensity = new RangedFloat(IrisDetailDensity.Min, IrisDetailDensity.Max),
            PupilRadius       = new RangedFloat(PupilRadius.Min,       PupilRadius.Max),
            PupilSoftness     = new RangedFloat(PupilSoftness.Min,     PupilSoftness.Max),
            SpecRadius        = new RangedFloat(SpecRadius.Min,        SpecRadius.Max),
            SpecSoftness      = new RangedFloat(SpecSoftness.Min,      SpecSoftness.Max),
            ShadowRadius      = new RangedFloat(ShadowRadius.Min,      ShadowRadius.Max),
            ShadowOffset      = new RangedFloat(ShadowOffset.Min,      ShadowOffset.Max),
            ShadowSoftness    = new RangedFloat(ShadowSoftness.Min,    ShadowSoftness.Max),
            ShadowLightness   = new RangedFloat(ShadowLightness.Min,   ShadowLightness.Max),
        };
    }
}
