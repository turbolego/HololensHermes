using System;
using System.Numerics;
using HololensHermes.Services;
using Xunit;

namespace HololensHermes.Tests
{
    public class ConversationGestureLayoutTests
    {
        [Fact]
        public void GazeRaySelectsEachVisibleFooterActionOnTransformedPanel()
        {
            var world = Matrix4x4.CreateRotationY(0.35f) * Matrix4x4.CreateTranslation(0.3f, 0.1f, -2f);
            for (int i = 0; i < ConversationGestureLayout.Actions.Length; i++)
            {
                var u = (i + 0.5f) / ConversationGestureLayout.Actions.Length;
                var v = (ConversationGestureLayout.FooterTop + 40f) / ConversationGestureLayout.PanelHeight;
                var localPoint = new Vector3(
                    (u * 2 - 1) * ConversationGestureLayout.HalfWidth,
                    (1 - 2 * v) * ConversationGestureLayout.HalfHeight, 0);
                var direction = Vector3.Transform(localPoint, world);
                Assert.Equal(ConversationGestureLayout.Actions[i],
                    ConversationGestureLayout.HitTest(Vector3.Zero, direction, world));
            }
        }

        [Fact]
        public void FooterLabelsAndActionsStayAligned()
        {
            Assert.Equal(ConversationGestureLayout.Actions.Length, ConversationGestureLayout.Labels.Length);
        }

        [Fact]
        public void GazeOutsideFooterBehindPanelOrWithoutDirectionDoesNotSelect()
        {
            var world = Matrix4x4.CreateTranslation(0, 0, -2);
            Assert.Equal(ConversationGestureAction.None,
                ConversationGestureLayout.HitTest(Vector3.Zero, new Vector3(0, 0, -1), world));
            Assert.Equal(ConversationGestureAction.None,
                ConversationGestureLayout.HitTest(Vector3.Zero, new Vector3(0, -0.3f, 1), world));
            Assert.Equal(ConversationGestureAction.None,
                ConversationGestureLayout.HitTest(Vector3.Zero, Vector3.Zero, world));
            Assert.Equal(ConversationGestureAction.None,
                ConversationGestureLayout.HitTest(Vector3.Zero, new Vector3(float.NaN, 0, -1), world));
            Assert.Equal(ConversationGestureAction.None,
                ConversationGestureLayout.HitTest(Vector3.Zero, new Vector3(0, -0.3f, -1), Matrix4x4.CreateScale(0)));
        }
    }
}
