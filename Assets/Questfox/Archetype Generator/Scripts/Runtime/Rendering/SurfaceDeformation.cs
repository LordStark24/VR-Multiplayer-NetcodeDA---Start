using System;
using System.Collections.Generic;
using UnityEngine;

namespace QFS
{
    internal sealed class SurfaceDeformation
    {
        private readonly int _dimensions;
        private readonly float[] _weights;

        internal SurfaceDeformation(IReadOnlyList<SurfaceDeformationPose> poses)
        {
            _dimensions = poses[0].Source.Length * 3;
            int vertices = poses[0].Target.Length;
            _weights = new float[vertices * 3 * _dimensions];
            var covariance = new double[_dimensions * _dimensions];
            var factor = new double[covariance.Length];
            var right = new double[_dimensions * 3];
            var values = new double[_dimensions];
            var solution = new double[_dimensions];
            for (int vertex = 0; vertex < vertices; vertex++)
            {
                Array.Clear(covariance, 0, covariance.Length);
                Array.Clear(factor, 0, factor.Length);
                Array.Clear(right, 0, right.Length);
                foreach (var pose in poses)
                {
                    for (int input = 0; input < _dimensions; input++) values[input] = pose.Source[input / 3][vertex][input % 3];
                    var residual = pose.Target[vertex] - pose.Baseline[vertex];
                    for (int row = 0; row < _dimensions; row++)
                    {
                        for (int column = 0; column <= row; column++) covariance[row * _dimensions + column] += values[row] * values[column];
                        for (int axis = 0; axis < 3; axis++) right[axis * _dimensions + row] += residual[axis] * values[row];
                    }
                }
                double trace = 0;
                for (int input = 0; input < _dimensions; input++) trace += covariance[input * _dimensions + input];
                if (trace == 0) continue;
                double regularization = trace / _dimensions * .000001;
                for (int row = 0; row < _dimensions; row++)
                    for (int column = 0; column <= row; column++)
                    {
                        double value = covariance[row * _dimensions + column] + (row == column ? regularization : 0);
                        for (int inner = 0; inner < column; inner++) value -= factor[row * _dimensions + inner] * factor[column * _dimensions + inner];
                        factor[row * _dimensions + column] = row == column ? Math.Sqrt(value) : value / factor[column * _dimensions + column];
                    }
                for (int axis = 0; axis < 3; axis++)
                {
                    for (int row = 0; row < _dimensions; row++)
                    {
                        double value = right[axis * _dimensions + row];
                        for (int column = 0; column < row; column++) value -= factor[row * _dimensions + column] * solution[column];
                        solution[row] = value / factor[row * _dimensions + row];
                    }
                    for (int row = _dimensions - 1; row >= 0; row--)
                    {
                        double value = solution[row];
                        for (int column = row + 1; column < _dimensions; column++) value -= factor[column * _dimensions + row] * solution[column];
                        solution[row] = value / factor[row * _dimensions + row];
                        _weights[(vertex * 3 + axis) * _dimensions + row] = (float)solution[row];
                    }
                }
            }
        }

        internal Vector3 Apply(int vertex, Vector3 displacement) => Apply(vertex, displacement, Vector3.zero, Vector3.zero, displacement);

        internal Vector3 Apply(int vertex, Vector3 first, Vector3 second, Vector3 third, Vector3 baseline)
        {
            var result = baseline;
            for (int axis = 0; axis < 3; axis++)
                for (int input = 0; input < _dimensions; input++)
                {
                    float value;
                    if (input < 3) value = first[input];
                    else if (input < 6) value = second[input - 3];
                    else value = third[input - 6];
                    result[axis] += _weights[(vertex * 3 + axis) * _dimensions + input] * value;
                }
            return result;
        }
    }
}
