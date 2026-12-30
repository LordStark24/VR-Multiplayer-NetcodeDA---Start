#if QFS_SALSA
using System;
using System.Collections.Generic;
using CrazyMinnow.SALSA;
using UnityEngine;

namespace QFS
{
    public static class ArchetypeSalsa
    {
        public static IReadOnlyList<FaceCaptureViseme> Visemes { get; } = Array.AsReadOnly(new[]
        {
            FaceCaptureViseme.PP, FaceCaptureViseme.FF, FaceCaptureViseme.TH, FaceCaptureViseme.DD,
            FaceCaptureViseme.E, FaceCaptureViseme.O, FaceCaptureViseme.Aa
        });

        private static string SalsaName(FaceCaptureViseme viseme) => viseme == FaceCaptureViseme.Aa ? "aa" : viseme.ToString();

        public static Salsa Configure(GameObject root, IReadOnlyList<SkinnedMeshRenderer> faces)
        {
            var audio = root.GetComponent<AudioSource>();
            if (audio == null)
            {
                audio = root.AddComponent<AudioSource>();
                audio.playOnAwake = false;
                audio.loop = false;
            }
            var queue = root.GetComponent<QueueProcessor>();
            if (queue == null) queue = root.AddComponent<QueueProcessor>();
            var salsa = root.GetComponent<Salsa>();
            if (salsa == null)
            {
                salsa = root.AddComponent<Salsa>();
                salsa.useAdvDyn = true;
            }
            salsa.audioSrc = audio;
            salsa.queueProcessor = queue;
            salsa.autoAdjustAnalysis = true;

            var tuned = new Dictionary<string, ExpressionComponent>();
            foreach (var existing in salsa.visemes)
            {
                bool hasTiming = existing?.expData?.components != null && existing.expData.components.Count > 0;
                if (hasTiming) tuned[existing.expData.name] = existing.expData.components[0];
            }
            salsa.visemes.Clear();

            foreach (var viseme in Visemes)
            {
                string name = SalsaName(viseme);
                string shape = FaceCaptureShapes.NameOf(viseme);
                tuned.TryGetValue(name, out var timing);
                LipsyncExpression expression = null;
                foreach (var face in faces)
                {
                    if (face == null || face.sharedMesh == null) continue;
                    int index = face.sharedMesh.GetBlendShapeIndex(shape);
                    if (index < 0) continue;
                    if (expression == null) expression = new LipsyncExpression(name, new InspectorControllerHelperData(), 0f);
                    else
                    {
                        expression.expData.controllerVars.Add(new InspectorControllerHelperData());
                        expression.expData.components.Add(new ExpressionComponent());
                    }
                    var component = expression.expData.components[expression.expData.components.Count - 1];
                    component.name = name + " " + face.name;
                    component.durationOn = timing != null ? timing.durationOn : .12f;
                    component.durationOff = timing != null ? timing.durationOff : .15f;
                    component.easing = timing != null ? timing.easing : LerpEasings.EasingType.SinOut;
                    component.controlType = ExpressionComponent.ControlType.Shape;
                    var controller = expression.expData.controllerVars[expression.expData.controllerVars.Count - 1];
                    controller.smr = face;
                    controller.blendIndex = index;
                    controller.minShape = 0f;
                    controller.maxShape = 1f;
                }
                if (expression != null) salsa.visemes.Add(expression);
            }

            salsa.DistributeTriggers(LerpEasings.EasingType.SquaredIn);
            if (Application.isPlaying) salsa.UpdateExpressionControllers();
            return salsa;
        }
    }
}
#endif
