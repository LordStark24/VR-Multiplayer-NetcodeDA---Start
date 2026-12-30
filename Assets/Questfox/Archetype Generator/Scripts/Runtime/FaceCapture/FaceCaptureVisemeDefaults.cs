namespace QFS
{
    internal static class FaceCaptureVisemeDefaults
    {
        internal static float[] Create()
        {
            var table = new float[FaceCaptureShapes.VisemeCount * FaceCaptureShapes.ArKitCount];
            Set(table, FaceCaptureViseme.PP, (FaceCaptureShape.MouthPressLeft, 0.6f), (FaceCaptureShape.MouthPressRight, 0.6f),
                (FaceCaptureShape.MouthRollUpper, 0.3f), (FaceCaptureShape.MouthRollLower, 0.3f), (FaceCaptureShape.MouthClose, 0.2f));
            Set(table, FaceCaptureViseme.FF, (FaceCaptureShape.MouthRollLower, 0.6f), (FaceCaptureShape.MouthUpperUpLeft, 0.25f),
                (FaceCaptureShape.MouthUpperUpRight, 0.25f), (FaceCaptureShape.JawOpen, 0.05f), (FaceCaptureShape.MouthFunnel, 0.1f));
            Set(table, FaceCaptureViseme.TH, (FaceCaptureShape.JawOpen, 0.15f),
                (FaceCaptureShape.MouthLowerDownLeft, 0.2f), (FaceCaptureShape.MouthLowerDownRight, 0.2f));
            Set(table, FaceCaptureViseme.DD, (FaceCaptureShape.JawOpen, 0.2f), (FaceCaptureShape.MouthStretchLeft, 0.2f),
                (FaceCaptureShape.MouthStretchRight, 0.2f), (FaceCaptureShape.MouthLowerDownLeft, 0.15f), (FaceCaptureShape.MouthLowerDownRight, 0.15f));
            Set(table, FaceCaptureViseme.Kk, (FaceCaptureShape.JawOpen, 0.25f), (FaceCaptureShape.MouthStretchLeft, 0.3f),
                (FaceCaptureShape.MouthStretchRight, 0.3f));
            Set(table, FaceCaptureViseme.CH, (FaceCaptureShape.JawOpen, 0.1f), (FaceCaptureShape.MouthFunnel, 0.5f),
                (FaceCaptureShape.MouthPucker, 0.3f), (FaceCaptureShape.MouthShrugUpper, 0.2f));
            Set(table, FaceCaptureViseme.SS, (FaceCaptureShape.JawOpen, 0.05f), (FaceCaptureShape.MouthStretchLeft, 0.45f),
                (FaceCaptureShape.MouthStretchRight, 0.45f), (FaceCaptureShape.MouthClose, 0.1f));
            Set(table, FaceCaptureViseme.Nn, (FaceCaptureShape.JawOpen, 0.15f), (FaceCaptureShape.MouthStretchLeft, 0.2f),
                (FaceCaptureShape.MouthStretchRight, 0.2f), (FaceCaptureShape.MouthClose, 0.1f));
            Set(table, FaceCaptureViseme.RR, (FaceCaptureShape.JawOpen, 0.15f), (FaceCaptureShape.MouthFunnel, 0.35f),
                (FaceCaptureShape.MouthPucker, 0.2f));
            Set(table, FaceCaptureViseme.Aa, (FaceCaptureShape.JawOpen, 0.6f), (FaceCaptureShape.MouthLowerDownLeft, 0.2f),
                (FaceCaptureShape.MouthLowerDownRight, 0.2f));
            Set(table, FaceCaptureViseme.E, (FaceCaptureShape.JawOpen, 0.3f), (FaceCaptureShape.MouthStretchLeft, 0.35f),
                (FaceCaptureShape.MouthStretchRight, 0.35f), (FaceCaptureShape.MouthSmileLeft, 0.15f), (FaceCaptureShape.MouthSmileRight, 0.15f));
            Set(table, FaceCaptureViseme.I, (FaceCaptureShape.JawOpen, 0.2f), (FaceCaptureShape.MouthSmileLeft, 0.35f),
                (FaceCaptureShape.MouthSmileRight, 0.35f), (FaceCaptureShape.MouthStretchLeft, 0.2f), (FaceCaptureShape.MouthStretchRight, 0.2f));
            Set(table, FaceCaptureViseme.O, (FaceCaptureShape.JawOpen, 0.4f), (FaceCaptureShape.MouthFunnel, 0.6f),
                (FaceCaptureShape.MouthPucker, 0.2f));
            Set(table, FaceCaptureViseme.U, (FaceCaptureShape.JawOpen, 0.15f), (FaceCaptureShape.MouthPucker, 0.7f),
                (FaceCaptureShape.MouthFunnel, 0.3f));
            return table;
        }

        // The tongue only moves when a capture source sets tongueOut. Lip sync leaves it in, also with a table that asks for it.
        internal static float[] WithoutTongue(float[] table)
        {
            var copy = (float[])table.Clone();
            for (int viseme = 0; viseme < FaceCaptureShapes.VisemeCount; viseme++) copy[Index((FaceCaptureViseme)viseme, FaceCaptureShape.TongueOut)] = 0f;
            return copy;
        }

        internal static int Index(FaceCaptureViseme viseme, FaceCaptureShape shape) => (int)viseme * FaceCaptureShapes.ArKitCount + (int)shape;

        private static void Set(float[] table, FaceCaptureViseme viseme, params (FaceCaptureShape Shape, float Weight)[] entries)
        {
            foreach (var entry in entries) table[Index(viseme, entry.Shape)] = entry.Weight;
        }
    }
}