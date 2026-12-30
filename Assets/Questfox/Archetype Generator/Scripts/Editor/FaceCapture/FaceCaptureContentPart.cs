namespace QFS
{
    internal sealed class FaceCaptureContentPart
    {
        internal readonly int Index;
        internal readonly CompiledPartSO Part;
        internal readonly CompiledCapturePayloadSO Payload;

        internal FaceCaptureContentPart(int index, CompiledPartSO part, CompiledCapturePayloadSO payload)
        {
            Index = index;
            Part = part;
            Payload = payload;
        }
    }
}
