using System;
using System.Collections.Generic;

namespace HololensHermes.Services
{
    /// <summary>
    /// Pure text-diff logic for the HoloLens input panel bridge. Given the
    /// text a relay control last held and the text it holds now, produces
    /// the key operations (trailing backspaces followed by appended
    /// characters) the conversation controller must see. Kept UWP-free so
    /// it runs in the Linux test project.
    ///
    /// Operations are expressed in code points, matching the controller's
    /// input buffer semantics: one backspace removes one code point
    /// (surrogate pairs included), one character appends one code point.
    /// </summary>
    internal static class TextEntryDelta
    {
        public enum OpKind
        {
            Character,
            Backspace
        }

        public readonly struct Op
        {
            public OpKind Kind { get; }
            public uint CodePoint { get; }

            public Op(OpKind kind, uint codePoint)
            {
                Kind = kind;
                CodePoint = codePoint;
            }
        }

        /// <summary>
        /// Computes the edit operations that transform <paramref name="previousText"/>
        /// into <paramref name="currentText"/> as trailing backspaces followed by
        /// appended characters (the only edits a focused text control performs).
        /// </summary>
        public static List<Op> Compute(string previousText, string currentText)
        {
            var ops = new List<Op>();
            previousText = previousText ?? string.Empty;
            currentText = currentText ?? string.Empty;
            if (previousText == currentText)
                return ops;

            int shared = 0;
            while (shared < previousText.Length && shared < currentText.Length &&
                char.ConvertToUtf32(previousText, shared) == char.ConvertToUtf32(currentText, shared) &&
                IsHighSurrogateAt(previousText, shared) == IsHighSurrogateAt(currentText, shared))
            {
                shared += IsHighSurrogateAt(previousText, shared) ? 2 : 1;
            }

            // Backspaces: one per code point removed from the tail.
            int backspaces = 0;
            for (int i = previousText.Length - 1; i >= shared; )
            {
                backspaces++;
                i -= char.IsLowSurrogate(previousText[i]) ? 2 : 1;
            }
            for (int i = 0; i < backspaces; i++)
                ops.Add(new Op(OpKind.Backspace, 0u));

            // Appended characters: one per code point added.
            for (int i = shared; i < currentText.Length; )
            {
                ops.Add(new Op(OpKind.Character, (uint)char.ConvertToUtf32(currentText, i)));
                i += IsHighSurrogateAt(currentText, i) ? 2 : 1;
            }

            return ops;
        }

        public static string RemoveLastCodePoint(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            int count = text.Length > 1 && char.IsLowSurrogate(text[text.Length - 1]) &&
                char.IsHighSurrogate(text[text.Length - 2]) ? 2 : 1;
            return text.Substring(0, text.Length - count);
        }

        private static bool IsHighSurrogateAt(string text, int index)
        {
            return index < text.Length - 1 &&
                char.IsHighSurrogate(text[index]) && char.IsLowSurrogate(text[index + 1]);
        }
    }

    internal sealed class TextEntryInputRouter
    {
        private readonly Func<bool> panelHasFocus;
        private readonly Action<uint> characterReceived;

        public TextEntryInputRouter(Func<bool> panelHasFocus, Action<uint> characterReceived)
        {
            this.panelHasFocus = panelHasFocus ?? throw new ArgumentNullException(nameof(panelHasFocus));
            this.characterReceived = characterReceived ?? throw new ArgumentNullException(nameof(characterReceived));
        }

        public void WindowCharacterReceived(uint codePoint)
        {
            // A focused input panel (the hidden TextBox) receives the same
            // physical keystrokes through its TextChanged/PreviewKeyDown;
            // drop CoreWindow echoes so keystrokes are not delivered twice.
            if (!panelHasFocus()) characterReceived(codePoint);
        }

        public void PanelCharacterReceived(uint codePoint)
        {
            characterReceived(codePoint);
        }
    }
}
