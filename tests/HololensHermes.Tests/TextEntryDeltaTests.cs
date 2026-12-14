using System.Collections.Generic;
using System.Linq;
using HololensHermes.Services;
using Xunit;

namespace HololensHermes.Tests
{
    public class TextEntryDeltaTests
    {
        private static (TextEntryDelta.OpKind kind, uint codePoint)[] Ops(string previous, string current)
        {
            return TextEntryDelta.Compute(previous, current)
                .Select(o => (o.Kind, o.CodePoint)).ToArray();
        }

        [Fact]
        public void IdenticalTextProducesNoOperations()
        {
            Assert.Empty(Ops("abc", "abc"));
            Assert.Empty(Ops(null, null));
        }

        [Fact]
        public void AppendedCharactersAreForwardedInOrder()
        {
            var ops = Ops("", "abc");
            Assert.Equal(
                new[] { (TextEntryDelta.OpKind.Character, (uint)'a'),
                        (TextEntryDelta.OpKind.Character, (uint)'b'),
                        (TextEntryDelta.OpKind.Character, (uint)'c') },
                ops);
        }

        [Fact]
        public void SingleAppendAfterPrefixEmitsOnlyTheNewCharacter()
        {
            var ops = Ops("abc", "abcd");
            Assert.Equal(new[] { (TextEntryDelta.OpKind.Character, (uint)'d') }, ops);
        }

        [Fact]
        public void TrailingRemovalsBecomeBackspaces()
        {
            var ops = Ops("abc", "a");
            Assert.Equal(
                new[] { (TextEntryDelta.OpKind.Backspace, 0u),
                        (TextEntryDelta.OpKind.Backspace, 0u) },
                ops);
        }

        [Fact]
        public void ReplacementIsBackspacesFollowedByAppends()
        {
            var ops = Ops("ab", "ac");
            Assert.Equal(
                new[] { (TextEntryDelta.OpKind.Backspace, 0u),
                        (TextEntryDelta.OpKind.Character, (uint)'c') },
                ops);
        }

        [Fact]
        public void BackspaceCountsCodePointsNotUtf16Units()
        {
            // Remove one emoji (a surrogate pair) => exactly one backspace,
            // matching the controller's input.Remove(pair) semantics.
            var withEmoji = "ab\U0001F600";
            var ops = Ops(withEmoji, "ab");
            Assert.Equal(new[] { (TextEntryDelta.OpKind.Backspace, 0u) }, ops);

            var opsTwo = Ops("ab\U0001F600\U0001F601", "ab");
            Assert.Equal(2, opsTwo.Length);
            Assert.All(opsTwo, o => Assert.Equal(TextEntryDelta.OpKind.Backspace, o.kind));
        }

        [Fact]
        public void AppendedSurrogatePairEmitsOneCodePoint()
        {
            var ops = Ops("", "\U0001F600");
            Assert.Equal(new[] { (TextEntryDelta.OpKind.Character, 0x1F600u) }, ops);
        }

        [Fact]
        public void MixedSurroundingBmpAndPairDiffStaysConsistent()
        {
            var ops = Ops("a", "a\U0001F600");
            Assert.Equal(new[] { (TextEntryDelta.OpKind.Character, 0x1F600u) }, ops);
        }

        [Fact]
        public void FocusedCoreTextUsesOnlyItsCharacterEvents()
        {
            var received = new List<string>();
            var router = new TextEntryInputRouter(() => true,
                code => received.Add(char.ConvertFromUtf32((int)code)));

            router.WindowCharacterReceived('4');
            router.CoreTextCharacterReceived('4');
            router.WindowCharacterReceived('4');
            router.CoreTextCharacterReceived('4');
            Assert.Equal(new[] { "4", "4" }, received);
        }

        [Fact]
        public void UnfocusedCoreTextAllowsPhysicalKeyboardFallback()
        {
            var focused = false;
            var received = new List<string>();
            var router = new TextEntryInputRouter(() => focused,
                code => received.Add(char.ConvertFromUtf32((int)code)));

            router.WindowCharacterReceived('1');
            focused = true;
            router.WindowCharacterReceived('2');
            router.CoreTextCharacterReceived('2');
            focused = false;
            router.WindowCharacterReceived('3');

            Assert.Equal(new[] { "1", "2", "3" }, received);
        }

        [Fact]
        public void WindowBackspaceRemovesOneCodePoint()
        {
            Assert.Equal("", TextEntryDelta.RemoveLastCodePoint(""));
            Assert.Equal("1", TextEntryDelta.RemoveLastCodePoint("12"));
            Assert.Equal("1", TextEntryDelta.RemoveLastCodePoint("1\U0001F600"));
        }
    }
}
