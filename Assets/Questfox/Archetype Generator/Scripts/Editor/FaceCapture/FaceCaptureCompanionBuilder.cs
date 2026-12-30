using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace QFS
{
    internal static class FaceCaptureCompanionBuilder
    {
        internal static FaceCaptureCompanion Extract(AnimationClip source)
        {
            var floatCurves = new List<FaceCaptureCompanion.FloatCurve>();
            foreach (var binding in AnimationUtility.GetCurveBindings(source))
            {
                if (FaceCaptureSourceBindings.TryOutput(binding, out _)) continue;
                var curve = AnimationUtility.GetEditorCurve(source, binding);
                if (curve == null) continue;
                floatCurves.Add(new FaceCaptureCompanion.FloatCurve
                {
                    Path = binding.path,
                    Type = binding.type == null ? string.Empty : binding.type.AssemblyQualifiedName,
                    Property = binding.propertyName,
                    Curve = curve
                });
            }
            var objectCurves = new List<FaceCaptureCompanion.ObjectCurve>();
            foreach (var binding in AnimationUtility.GetObjectReferenceCurveBindings(source))
            {
                var frames = AnimationUtility.GetObjectReferenceCurve(source, binding);
                objectCurves.Add(new FaceCaptureCompanion.ObjectCurve
                {
                    Path = binding.path,
                    Type = binding.type == null ? string.Empty : binding.type.AssemblyQualifiedName,
                    Property = binding.propertyName,
                    Values = Array.ConvertAll(frames, frame => frame.value),
                    Times = Array.ConvertAll(frames, frame => frame.time)
                });
            }
            var settings = AnimationUtility.GetAnimationClipSettings(source);
            var companion = new FaceCaptureCompanion();
            companion.SetCurves(floatCurves.ToArray(), objectCurves.ToArray(), AnimationUtility.GetAnimationEvents(source));
            companion.SetSettings(new FaceCaptureCompanion.ClipSettings
            {
                FrameRate = source.frameRate,
                Length = source.length,
                StartTime = settings.startTime,
                StopTime = settings.stopTime,
                CycleOffset = settings.cycleOffset,
                OrientationOffsetY = settings.orientationOffsetY,
                Level = settings.level,
                LoopTime = settings.loopTime,
                LoopBlend = settings.loopBlend,
                LoopBlendOrientation = settings.loopBlendOrientation,
                LoopBlendPositionY = settings.loopBlendPositionY,
                LoopBlendPositionXZ = settings.loopBlendPositionXZ,
                KeepOriginalOrientation = settings.keepOriginalOrientation,
                KeepOriginalPositionY = settings.keepOriginalPositionY,
                KeepOriginalPositionXZ = settings.keepOriginalPositionXZ,
                HeightFromFeet = settings.heightFromFeet,
                Mirror = settings.mirror,
                AdditiveReferencePoseClip = settings.additiveReferencePoseClip,
                AdditiveReferencePoseTime = settings.additiveReferencePoseTime,
                HasAdditiveReferencePose = settings.hasAdditiveReferencePose
            });
            return companion;
        }

        internal static void Apply(FaceCaptureCompanion companion, AnimationClip target)
        {
            var source = companion.Settings;
            foreach (var curve in companion.FloatCurves)
                AnimationUtility.SetEditorCurve(target, EditorCurveBinding.FloatCurve(curve.Path, Resolve(curve.Type), curve.Property), curve.Curve);
            foreach (var curve in companion.ObjectCurves)
            {
                var frames = new ObjectReferenceKeyframe[curve.Values.Length];
                for (int index = 0; index < frames.Length; index++) frames[index] = new ObjectReferenceKeyframe { time = curve.Times[index], value = curve.Values[index] };
                AnimationUtility.SetObjectReferenceCurve(target,
                    EditorCurveBinding.PPtrCurve(curve.Path, Resolve(curve.Type), curve.Property),
                    frames);
            }
            var settings = new AnimationClipSettings
            {
                startTime = source.StartTime,
                stopTime = source.StopTime <= 0f ? source.Length : source.StopTime,
                cycleOffset = source.CycleOffset,
                orientationOffsetY = source.OrientationOffsetY,
                level = source.Level,
                loopTime = source.LoopTime,
                loopBlend = source.LoopBlend,
                loopBlendOrientation = source.LoopBlendOrientation,
                loopBlendPositionY = source.LoopBlendPositionY,
                loopBlendPositionXZ = source.LoopBlendPositionXZ,
                keepOriginalOrientation = source.KeepOriginalOrientation,
                keepOriginalPositionY = source.KeepOriginalPositionY,
                keepOriginalPositionXZ = source.KeepOriginalPositionXZ,
                heightFromFeet = source.HeightFromFeet,
                mirror = source.Mirror,
                additiveReferencePoseClip = source.AdditiveReferencePoseClip,
                additiveReferencePoseTime = source.AdditiveReferencePoseTime,
                hasAdditiveReferencePose = source.HasAdditiveReferencePose
            };
            AnimationUtility.SetAnimationClipSettings(target, settings);
            AnimationUtility.SetAnimationEvents(target, companion.Events);
            target.frameRate = source.FrameRate;
        }

        private static Type Resolve(string typeName)
        {
            var type = Type.GetType(typeName);
            if (type == null) throw new ArgumentException("Companion curve type cannot be resolved: " + typeName, nameof(typeName));
            return type;
        }
    }
}
