using System;
using System.Collections.Generic;
using System.Numerics;
using HololensHermes.Models;

namespace HololensHermes.Services
{
    /// <summary>
    /// Pure selection/manipulation state for placed holograms. Gaze picks a model,
    /// hand position moves it, and a gaze sweep rotates it. Keeping this separate
    /// from Direct3D makes the interaction testable without a headset.
    /// </summary>
    public sealed class ModelManipulator
    {
        private readonly List<ModelInstance> _models = new List<ModelInstance>();

        public IReadOnlyList<ModelInstance> Models => _models;
        public ModelInstance SelectedInstance { get; private set; }

        public ModelInstance Add(HologramPackage package, Vector3 position, Quaternion rotation)
            => Add(package, position, rotation, null);

        public ModelInstance Add(HologramPackage package, Vector3 position, Quaternion rotation,
            Vector3? scale)
        {
            if (package == null) throw new ArgumentNullException(nameof(package));
            var instance = new ModelInstance(package, position, rotation, scale);
            _models.Add(instance);
            return instance;
        }

        public bool Remove(ModelInstance instance)
        {
            if (instance == null) return false;
            if (!_models.Remove(instance)) return false;
            if (ReferenceEquals(SelectedInstance, instance)) SelectedInstance = null;
            return true;
        }

        public void Clear()
        {
            _models.Clear();
            SelectedInstance = null;
        }

        public ModelInstance HitTest(Vector3 origin, Vector3 direction, float maxDistance)
        {
            ModelInstance model;
            Vector3 point;
            return TryHitTest(origin, direction, maxDistance, out model, out point) ? model : null;
        }

        public bool TryHitTest(Vector3 origin, Vector3 direction, float maxDistance,
            out ModelInstance model, out Vector3 point)
        {
            model = null;
            point = default;
            if (direction == Vector3.Zero) return false;
            float best = float.MaxValue;
            ModelInstance bestModel = null;
            Vector3 bestPoint = default;
            foreach (var candidate in _models)
            {
                float distance;
                Vector3 candidatePoint;
                if (!TryHitModel(candidate, origin, direction, maxDistance, out distance, out candidatePoint))
                    continue;
                if (bestModel == null || distance < best)
                {
                    best = distance;
                    bestModel = candidate;
                    bestPoint = candidatePoint;
                }
            }

            model = bestModel;
            point = bestPoint;
            return bestModel != null;
        }

        public void Select(ModelInstance model)
        {
            if (model == null) return;
            if (!ReferenceEquals(SelectedInstance, model)) SelectedInstance = model;
            foreach (var candidate in _models) candidate.Selected = ReferenceEquals(candidate, model);
        }

        public void ClearSelection()
        {
            SelectedInstance = null;
            foreach (var model in _models) model.Selected = false;
        }

        public void BeginMove(ModelInstance model, Vector3 pointerPosition)
        {
            if (model == null) return;
            Select(model);
            model.Moving = true;
            model.Rotating = false;
            model.MoveOffset = model.Position - pointerPosition;
        }

        public void BeginRotate(ModelInstance model, Vector3 gazeDirection)
        {
            if (model == null) return;
            Select(model);
            model.Rotating = true;
            model.Moving = false;
            model.RotateStartGaze = gazeDirection;
            model.RotateStartRotation = model.Rotation;
        }

        public void UpdateMove(ModelInstance model, Vector3 pointerPosition)
        {
            if (model == null || !model.Moving) return;
            model.Position = pointerPosition + model.MoveOffset;
        }

        public void UpdateRotate(ModelInstance model, Vector3 gazeDirection)
        {
            if (model == null || !model.Rotating || gazeDirection == Vector3.Zero) return;
            var start = Normalize(gazeDirection == Vector3.Zero ? Vector3.UnitZ : model.RotateStartGaze);
            var current = Normalize(gazeDirection);
            float startYaw = (float)Math.Atan2(start.X, -start.Z);
            float currentYaw = (float)Math.Atan2(current.X, -current.Z);
            float yawDelta = currentYaw - startYaw;
            float startPitch = (float)Math.Asin(Clamp(start.Y, -1f, 1f));
            float currentPitch = (float)Math.Asin(Clamp(current.Y, -1f, 1f));
            float pitchDelta = currentPitch - startPitch;

            model.Rotation = Quaternion.Normalize(
                model.RotateStartRotation *
                Quaternion.CreateFromAxisAngle(Vector3.UnitY, yawDelta) *
                Quaternion.CreateFromAxisAngle(Vector3.UnitX, pitchDelta));
        }

        public void End(ModelInstance model)
        {
            if (model == null) return;
            model.Moving = false;
            model.Rotating = false;
        }

        public void EndAll()
        {
            foreach (var model in _models)
            {
                model.Moving = false;
                model.Rotating = false;
            }
        }

        private static bool TryHitModel(ModelInstance model, Vector3 origin, Vector3 direction,
            float maxDistance, out float distance, out Vector3 point)
        {
            distance = 0f;
            point = default;
            if (model == null || model.Bounds.LengthSquared() <= 0f) return false;

            var rotation = Matrix4x4.CreateFromQuaternion(model.Rotation);
            var inverseRotation = Matrix4x4.Transpose(rotation);
            var localOrigin = Vector3.Transform(origin - model.Position, inverseRotation);
            var localDirection = Vector3.Transform(direction, inverseRotation);
            var half = model.HalfExtents;

            float tMin = 0f;
            float tMax = maxDistance;
            if (!Slab(localOrigin.X, localDirection.X, -half.X, half.X, ref tMin, ref tMax)) return false;
            if (!Slab(localOrigin.Y, localDirection.Y, -half.Y, half.Y, ref tMin, ref tMax)) return false;
            if (!Slab(localOrigin.Z, localDirection.Z, -half.Z, half.Z, ref tMin, ref tMax)) return false;

            distance = tMin >= 0f ? tMin : tMax;
            if (distance < 0f || distance > maxDistance) return false;
            var localPoint = localOrigin + localDirection * distance;
            point = model.Position + Vector3.Transform(localPoint, rotation);
            return true;
        }

        private static bool Slab(float origin, float direction, float min, float max,
            ref float tMin, ref float tMax)
        {
            if (Math.Abs(direction) < 0.000001f)
                return origin >= min && origin <= max;

            float inverse = 1f / direction;
            float t0 = (min - origin) * inverse;
            float t1 = (max - origin) * inverse;
            if (t0 > t1)
            {
                float temp = t0;
                t0 = t1;
                t1 = temp;
            }
            tMin = Math.Max(tMin, t0);
            tMax = Math.Min(tMax, t1);
            return tMin <= tMax;
        }

        private static Vector3 Normalize(Vector3 value)
        {
            return value.LengthSquared() < 0.000001f ? Vector3.UnitZ : Vector3.Normalize(value);
        }

        private static float Clamp(float value, float min, float max) =>
            value < min ? min : (value > max ? max : value);
    }
}