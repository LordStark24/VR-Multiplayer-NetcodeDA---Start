using System;
using UnityEngine;

namespace QFS
{
    internal sealed class FaceCaptureEvaluator
    {
        internal const int Version = 1;
        internal FaceCaptureFrame Logical { get; } = new FaceCaptureFrame();
        internal FaceCaptureFrame Pose { get; } = new FaceCaptureFrame();
        internal float[] Weights { get; } = new float[FaceCaptureShapes.OutputCount];
        internal bool[] Provided { get; } = new bool[FaceCaptureShapes.OutputCount];
        private readonly FaceCaptureEvaluationInputs _inputs;
        private readonly FaceCaptureLogicalSmoother _smoother = new FaceCaptureLogicalSmoother();
        internal Vector2 LeftEye { get; private set; }
        internal Vector2 RightEye { get; private set; }

        internal FaceCaptureEvaluator(FaceCaptureEvaluationInputs inputs = null)
        {
            _inputs = inputs ?? new FaceCaptureEvaluationInputs();
        }

        internal void EvaluateUnsmoothed(FaceCaptureFrame input) => Evaluate(input, null, 0f);

        internal void EvaluatePose(FaceCaptureEvaluationInputs inputs = null, float idleLeft = 0f, float idleRight = 0f)
        {
            inputs ??= _inputs;
            for (int output = 0; output < Weights.Length; output++) Weights[output] *= inputs.Weight;
            LeftEye = Gaze(true, inputs);
            RightEye = Gaze(false, inputs);
            if (Pose.HasEyeAngles)
            {
                LeftEye = FaceCaptureMath.ClampGaze(Pose.LeftEye * inputs.GazeGain * inputs.Weight, inputs.EyeYaw, inputs.EyeUp, inputs.EyeDown);
                RightEye = FaceCaptureMath.ClampGaze(Pose.RightEye * inputs.GazeGain * inputs.Weight, inputs.EyeYaw, inputs.EyeUp, inputs.EyeDown);
                SetGaze(LeftEye, true, inputs);
                SetGaze(RightEye, false, inputs);
            }
            Blink((int)FaceCaptureShape.EyeBlinkLeft, idleLeft, inputs.HasLeftEyeLook ? 0f : FaceCaptureMath.Droop(LeftEye.y, inputs.EyeDown));
            Blink((int)FaceCaptureShape.EyeBlinkRight, idleRight, inputs.HasRightEyeLook ? 0f : FaceCaptureMath.Droop(RightEye.y, inputs.EyeDown));
        }

        // The gaze's own lid shapes and a raised lid open the lids again on top of the blink: a shut eye takes neither,
        // and it rests straight ahead behind the lids. Call after the last change to the blink.
        // Under Character Look's lids the look down only helps to cover the eye (keepLookDown).
        internal void SettleShutEyes(bool keepLookDown = false)
        {
            LeftEye *= Settle(FaceCaptureShape.EyeBlinkLeft, FaceCaptureShape.EyeWideLeft, FaceCaptureShape.EyeLookInLeft,
                FaceCaptureShape.EyeLookOutLeft, FaceCaptureShape.EyeLookUpLeft, FaceCaptureShape.EyeLookDownLeft, keepLookDown);
            RightEye *= Settle(FaceCaptureShape.EyeBlinkRight, FaceCaptureShape.EyeWideRight, FaceCaptureShape.EyeLookInRight,
                FaceCaptureShape.EyeLookOutRight, FaceCaptureShape.EyeLookUpRight, FaceCaptureShape.EyeLookDownRight, keepLookDown);
        }

        private float Settle(FaceCaptureShape blink, FaceCaptureShape wide, FaceCaptureShape lookIn, FaceCaptureShape lookOut,
            FaceCaptureShape lookUp, FaceCaptureShape lookDown, bool keepLookDown)
        {
            float shut = Mathf.Clamp01(Weights[(int)blink]);
            float follow = FaceCaptureMath.LidFollow(shut), turn = FaceCaptureMath.ShutEyeTurn(shut);
            Weights[(int)wide] *= follow;
            Weights[(int)lookIn] *= follow;
            Weights[(int)lookOut] *= follow;
            Weights[(int)lookUp] *= follow;
            if (!keepLookDown) Weights[(int)lookDown] *= turn;
            return turn;
        }

        private Vector2 Gaze(bool left, FaceCaptureEvaluationInputs inputs)
        {
            return FaceCaptureMath.ClampGaze(CoefficientGaze(Weights, left, inputs) * inputs.GazeGain,
                inputs.EyeYaw, inputs.EyeUp, inputs.EyeDown);
        }

        private static Vector2 CoefficientGaze(float[] values, bool left, FaceCaptureEvaluationInputs inputs)
            => FaceCaptureMath.GazeFromCoefficients(
                values[(int)(left ? FaceCaptureShape.EyeLookInLeft : FaceCaptureShape.EyeLookInRight)],
                values[(int)(left ? FaceCaptureShape.EyeLookOutLeft : FaceCaptureShape.EyeLookOutRight)],
                values[(int)(left ? FaceCaptureShape.EyeLookUpLeft : FaceCaptureShape.EyeLookUpRight)],
                values[(int)(left ? FaceCaptureShape.EyeLookDownLeft : FaceCaptureShape.EyeLookDownRight)],
                left, inputs.EyeYaw, inputs.EyeUp, inputs.EyeDown);

        private void SetGaze(Vector2 gaze, bool left, FaceCaptureEvaluationInputs inputs)
        {
            FaceCaptureMath.CoefficientsFromGaze(gaze, left, inputs.EyeYaw, inputs.EyeUp, inputs.EyeDown,
                out float lookIn, out float lookOut, out float lookUp, out float lookDown);
            Set(left ? FaceCaptureShape.EyeLookInLeft : FaceCaptureShape.EyeLookInRight, lookIn);
            Set(left ? FaceCaptureShape.EyeLookOutLeft : FaceCaptureShape.EyeLookOutRight, lookOut);
            Set(left ? FaceCaptureShape.EyeLookUpLeft : FaceCaptureShape.EyeLookUpRight, lookUp);
            Set(left ? FaceCaptureShape.EyeLookDownLeft : FaceCaptureShape.EyeLookDownRight, lookDown);
        }

        private void Set(FaceCaptureShape shape, float value)
        {
            Weights[(int)shape] = value;
            Provided[(int)shape] = true;
        }

        private void Blink(int output, float idle, float droop)
        {
            float blink = Provided[output] ? Weights[output] : idle;
            Weights[output] = FaceCaptureMath.CombineClosure(blink, droop);
            Provided[output] |= idle != 0f || droop != 0f;
        }

        internal void Evaluate(FaceCaptureFrame input, FaceCapturePerformerProfile profile, float deltaTime, float? smoothingOverride = null, float mouthOpeningLimit = 1f)
        {
            Logical.Clear();
            float smoothing = smoothingOverride ?? (profile != null ? profile.Smoothing : 0f);
            bool rawLeftGaze = false, rawRightGaze = false;
            for (int output = 0; output < Weights.Length; output++)
            {
                if (!input.Provided[output])
                {
                    continue;
                }
                float value = input.Raw[output] && profile != null && output < FaceCaptureShapes.ArKitCount
                    ? profile.Map(output, input.Weights[output]) : input.Weights[output];
                Logical.Set(output, value);
                if (input.Raw[output] && profile != null && (FaceCaptureShapes.RegionOf(output) & FaceRegion.Gaze) != 0)
                {
                    rawLeftGaze |= FaceCaptureShapes.IsLeft(output);
                    rawRightGaze |= FaceCaptureShapes.IsRight(output);
                }
            }
            if (mouthOpeningLimit < 1f) LimitMouthOpening(mouthOpeningLimit);
            if (input.HasEyeAngles)
            {
                Vector2 neutral = input.RawEyes && profile != null ? profile.GazeNeutral : Vector2.zero;
                Logical.SetEyeAngles(input.LeftEye - neutral, input.RightEye - neutral);
            }
            else if (rawLeftGaze || rawRightGaze)
            {
                if (rawLeftGaze) CalibrateGaze(true, profile.GazeNeutral);
                if (rawRightGaze) CalibrateGaze(false, profile.GazeNeutral);
            }
            if (input.HasHeadRotation)
                Logical.SetHeadRotation(input.RawHeadRotation && profile != null
                    ? Quaternion.Inverse(profile.HeadNeutral) * input.HeadRotation : input.HeadRotation);
            if (input.HasHeadPosition)
                Logical.SetHeadPosition(input.RawHeadPosition && profile != null
                    ? input.HeadPosition - profile.HeadPositionNeutral : input.HeadPosition);
            Pose.Clear();
            Pose.MergeFrom(Logical);
            _smoother.Apply(Pose, deltaTime, smoothing);
            Array.Copy(Pose.Weights, Weights, Weights.Length);
            Array.Copy(Pose.Provided, Provided, Provided.Length);
        }

        // mouthClose brings the lips together over an open jaw, so it follows the jaw's ratio and closed lips stay closed.
        private void LimitMouthOpening(float limit)
        {
            const int jaw = (int)FaceCaptureShape.JawOpen, close = (int)FaceCaptureShape.MouthClose;
            float open = Logical.Weights[jaw];
            float limited = FaceCaptureMath.LimitOpening(open, limit);
            if (limited == open) return;
            Logical.Set(jaw, limited);
            if (Logical.Provided[close]) Logical.Set(close, Logical.Weights[close] * (limited / open));
        }

        private void CalibrateGaze(bool left, Vector2 neutral)
        {
            Vector2 gaze = CoefficientGaze(Logical.Weights, left, _inputs) - neutral;
            FaceCaptureMath.CoefficientsFromGaze(gaze, left, _inputs.EyeYaw, _inputs.EyeUp, _inputs.EyeDown,
                out float lookIn, out float lookOut, out float lookUp, out float lookDown);
            Logical.Set(left ? FaceCaptureShape.EyeLookInLeft : FaceCaptureShape.EyeLookInRight, lookIn);
            Logical.Set(left ? FaceCaptureShape.EyeLookOutLeft : FaceCaptureShape.EyeLookOutRight, lookOut);
            Logical.Set(left ? FaceCaptureShape.EyeLookUpLeft : FaceCaptureShape.EyeLookUpRight, lookUp);
            Logical.Set(left ? FaceCaptureShape.EyeLookDownLeft : FaceCaptureShape.EyeLookDownRight, lookDown);
        }

        internal static float InteractionWeight(float blink, float driverPercent, float[] knots, int frame)
        {
            float coefficient;
            if (knots.Length == 1) coefficient = knots[0] == 0f ? 0f : driverPercent / knots[0];
            else
            {
                if (knots[0] == 0f && driverPercent <= 0f) return 0f;
                int upper = 0;
                while (upper < knots.Length && driverPercent > knots[upper]) upper++;
                if (upper == 0) coefficient = frame == 0 ? driverPercent / knots[0] : 0f;
                else
                {
                    if (upper == knots.Length)
                        return frame == knots.Length - 1
                            ? blink * (driverPercent - knots[upper - 2]) / (knots[upper - 1] - knots[upper - 2]) * 100f : 0f;
                    float t = (driverPercent - knots[upper - 1]) / (knots[upper] - knots[upper - 1]);
                    coefficient = frame == upper ? t : frame == upper - 1 ? 1f - t : 0f;
                }
            }
            return blink * coefficient * 100f;
        }
    }
}
