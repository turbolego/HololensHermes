using System;
using Windows.System;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace HololensHermes.Services
{
    /// <summary>
    /// Drives the HoloLens system input panel (the on-screen "native"
    /// keyboard) from this Direct3D-only UWP app, which has no XAML UI.
    ///
    /// HoloLens shows its input panel only while the app has an active
    /// input scope, which requires a focused editable XAML control. This
    /// class hosts a <see cref="XamlRoot"/> on the app's
    /// <see cref="CoreWindow"/> containing a 1x1 invisible
    /// <see cref="TextBox"/>. Calling <see cref="Show"/> when the
    /// conversation enters a text-entry mode (settings, API ID/hash,
    /// password, chat selection, compose) focuses the box so the input
    /// panel appears; <see cref="Hide"/> moves focus to a non-editable
    /// sink element, clearing the input scope and dismissing the panel.
    ///
    /// Typed characters are relayed back through the
    /// <see cref="CharacterReceived"/>/<see cref="KeyPressed"/> events
    /// onto the existing conversation pipeline. The box's displayed text
    /// is kept in sync from the controller's buffer so the panel's text
    /// area shows what has been entered.
    ///
    /// UWP-only: excluded from the Linux test project (its diff logic is
    /// in <see cref="TextEntryDelta"/> and is tested there).
    /// </summary>
    internal sealed class HoloTextEntryPanel
    {
        private XamlRoot xamlRoot;
        private TextBox input;
        private ContentControl focusSink;
        private bool syncingText;
        private string relayedText = string.Empty;

        /// <summary>A code point typed into the panel (or a physical keyboard while it has focus).</summary>
        public event Action<uint> CharacterReceived;

        /// <summary>Enter / Escape pressed in the panel.</summary>
        public event Action<VirtualKey> KeyPressed;

        /// <summary>Shows the input panel and pre-fills it with the current input buffer text.</summary>
        public void Show(string currentText)
        {
            EnsureAttached();
            SetRelayedText(currentText ?? string.Empty);
            input.Focus(FocusState.Programmatic);
        }

        /// <summary>Dismisses the input panel by clearing the input scope.</summary>
        public void Hide()
        {
            if (input == null) return;
            focusSink.Focus(FocusState.Programmatic);
        }

        private void EnsureAttached()
        {
            if (input != null) return;

            // The XamlRoot is created lazily so it only ever touches the
            // CoreWindow on the UI thread after the window is activated.
            xamlRoot = new XamlRoot(CoreWindow.GetForCurrentThread());
            var host = new Grid();
            input = new TextBox
            {
                Width = 1,
                Height = 1,
                Opacity = 0,
            };
            focusSink = new ContentControl
            {
                Focusable = true,
                Width = 1,
                Height = 1,
                Opacity = 0,
            };
            host.Children.Add(input);
            host.Children.Add(focusSink);
            xamlRoot.Content = host;
            input.TextChanged += (s, e) => OnTextChanged();
            input.PreviewKeyDown += (s, e) => OnPreviewKeyDown(e.Key);
        }

        private void SetRelayedText(string text)
        {
            if (text == relayedText) return;
            syncingText = true;
            input.Text = text;
            relayedText = text;
            syncingText = false;
        }

        private void OnTextChanged()
        {
            if (syncingText) return;
            string text = input.Text ?? string.Empty;
            foreach (var op in TextEntryDelta.Compute(relayedText, text))
            {
                if (op.Kind == TextEntryDelta.OpKind.Character)
                    CharacterReceived?.Invoke(op.CodePoint);
                else
                    KeyPressed?.Invoke(VirtualKey.Back);
            }
            relayedText = text;
        }

        private void OnPreviewKeyDown(VirtualKey key)
        {
            // Backspace arrives as a TextChanged diff; only structural keys
            // are relayed here.
            if (key == VirtualKey.Enter || key == VirtualKey.Escape)
                KeyPressed?.Invoke(key);
        }
    }
}
