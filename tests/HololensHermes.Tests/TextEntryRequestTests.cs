using HololensHermes.Services;
using Xunit;

namespace HololensHermes.Tests
{
    public class TextEntryRequestTests
    {
        [Theory]
        [InlineData("ApiId", false)]
        [InlineData("PhoneNumber", false)]
        [InlineData("ApiHash", true)]
        [InlineData("Code", true)]
        [InlineData("Password", true)]
        [InlineData("Chats", false)]
        [InlineData("Compose", false)]
        public void EditableModesSelectVisibleFieldsAndMaskSecrets(string mode, bool secret)
        {
            var request = TextEntryRequest.Create(mode, "draft");
            Assert.True(request.HasTextField);
            Assert.Equal(secret, request.IsSecret);
            Assert.Equal("draft", request.Text);
        }

        [Theory]
        [InlineData("Settings", false)]
        [InlineData("SettingsChangeConfirm", true)]
        [InlineData("LogoutConfirm", true)]
        public void SettingsAndConfirmationsUseButtonsNotTypedSelections(string mode, bool confirmation)
        {
            var request = TextEntryRequest.Create(mode, "");
            Assert.False(request.HasTextField);
            Assert.Equal(confirmation, request.IsConfirmation);
            Assert.Equal(!confirmation, request.IsSettings);
        }

        [Fact]
        public void ModeChangeRejectsOldFormAndAcceptsNewFormOnce()
        {
            var session = new TextEntrySession();
            var phone = session.Open("PhoneNumber", "+47");
            var code = session.Open("Code", "");
            Assert.False(session.TryComplete(phone));
            Assert.True(session.TryComplete(code));
            Assert.False(session.TryComplete(code));
        }

        [Fact]
        public void ReopenedFormInvalidatesPreviousSubmissionAndKeepsUnicodeDraft()
        {
            var session = new TextEntrySession();
            var old = session.Open("Compose", "old");
            var reopened = session.Open("Compose", "hello \U0001F600");
            Assert.Equal("hello \U0001F600", reopened.Text);
            Assert.False(session.TryComplete(old));
            Assert.True(session.TryComplete(reopened));
        }

        [Fact]
        public void RepeatedNotificationKeepsTheActiveFormButExplicitReopenReplacesIt()
        {
            var session = new TextEntrySession();
            var request = session.Open("PhoneNumber", "+47");
            Assert.Same(request, session.Open("PhoneNumber", "+47"));
            var reopened = session.Open("PhoneNumber", "+47", force: true);
            Assert.NotSame(request, reopened);
            Assert.False(session.TryComplete(request));
            Assert.True(session.TryComplete(reopened));
        }

        [Theory]
        [InlineData("Busy")]
        [InlineData("Authorizing")]
        [InlineData("Viewing")]
        [InlineData("QrLogin")]
        public void LeavingTextEntryInvalidatesPendingForm(string mode)
        {
            var session = new TextEntrySession();
            var request = session.Open("Compose", "draft");
            Assert.Null(session.Open(mode, ""));
            Assert.False(session.TryComplete(request));
            Assert.False(session.TryComplete(null));
        }
    }
}
