using System;
using System.Numerics;

namespace HololensHermes.Services
{
    [Flags]
    internal enum ConversationGestureAction
    {
        None = 0, Photo = 1, Voice = 2, Pair = 4, CheckPairing = 8,
        Cancel = 16, Image = 32, NextPage = 64, Settings = 128, Stop = 256, ContinuousVoice = 512,
        RoomMap = 1024, Coverage = 2048
    }

    internal static class ConversationGestureLayout
    {
        internal const int PanelWidth = 1024;
        internal const int PanelHeight = 512;
        internal const int FooterTop = 432;
        internal const int MaxVisibleChatMessages = 10;
        internal const float HalfWidth = 0.65f;
        internal const float HalfHeight = 0.325f;
        internal static readonly ConversationGestureAction[] Actions =
        {
            ConversationGestureAction.Photo, ConversationGestureAction.Voice,
            ConversationGestureAction.Pair, ConversationGestureAction.CheckPairing,
            ConversationGestureAction.Cancel, ConversationGestureAction.Image,
#if TDLIB
            ConversationGestureAction.NextPage, ConversationGestureAction.Settings,
            ConversationGestureAction.Stop, ConversationGestureAction.ContinuousVoice,
            ConversationGestureAction.RoomMap, ConversationGestureAction.Coverage
#else
            ConversationGestureAction.NextPage
#endif
        };
#if TDLIB
        internal static readonly string[] Labels = { "Photo", "Voice", "Chats", "Check", "Cancel", "Image", "Next", "Settings", "Stop", "Cont", "Update\nroom map", "Coverage" };
#else
        internal static readonly string[] Labels = { "Photo", "Voice", "Pair", "Check", "Cancel", "Image", "Next" };
#endif

        internal static ConversationGestureAction HitTest(Vector3 origin, Vector3 direction, Matrix4x4 world)
        {
            Matrix4x4 inverse;
            if (!Matrix4x4.Invert(world, out inverse)) return ConversationGestureAction.None;
            var localOrigin = Vector3.Transform(origin, inverse);
            var localDirection = Vector3.TransformNormal(direction, inverse);
            if (float.IsNaN(localOrigin.Z) || float.IsNaN(localDirection.Z) ||
                Math.Abs(localDirection.Z) < 0.00001f)
                return ConversationGestureAction.None;
            float distance = -localOrigin.Z / localDirection.Z;
            if (distance <= 0 || float.IsNaN(distance) || float.IsInfinity(distance)) return ConversationGestureAction.None;
            var point = localOrigin + localDirection * distance;
            float u = (point.X + HalfWidth) / (HalfWidth * 2);
            float v = (HalfHeight - point.Y) / (HalfHeight * 2);
            if (float.IsNaN(u) || float.IsNaN(v) || u < 0 || u >= 1 ||
                v < (float)FooterTop / PanelHeight || v > 1)
                return ConversationGestureAction.None;
            return Actions[(int)(u * Actions.Length)];
        }
    }
}
