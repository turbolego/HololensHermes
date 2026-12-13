using System;
using System.Diagnostics;
using Windows.Foundation;
using Windows.System;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;

namespace HololensHermes.Services
{
    /// <summary>
    /// Drives the HoloLens system input panel (the on-screen "native"
    /// keyboard) from this Direct3D-only UWP app, which has no XAML UI.
    ///
    /// HoloLens shows its input panel only while the app has an active
    /// input scope, which requires a focused editable XAML control. This
    /// class hosts a 1x1 invisible <see cref="TextBox"/> inside an opened
    /// <see cref="Popup"/>. Calling <see cref="Show"/> while the
    /// conversation is in a text-entry mode (settings, API ID/hash,
    /// password, chat selection, compose) focuses the box so the input
    /// panel appears; <see cref="Hide"/> closes the popup, clearing the
    /// input scope and dismissing the panel.
    ///
    /// Typed characters are relayed back through the
    /// <see cref="CharacterReceived"/>/<see cref="KeyPressed"/> events onto
    /// the existing conversation pipeline. The box's displayed text is kept
    /// in sync from the controller's input buffer so the panel's text area
    /// shows what has been entered.
    ///
    /// UWP-only: excluded from the Linux test project (its diff logic is
    /// in <see cref="TextEntryDelta"/> and is tested there).
    /// </summary>
    internal sealed class HoloTextEntryPanel
    {
        private CoreDispatcher dispatcher;
        private Popup popup;
        private TextBox input;
        private bool syncingText;
        private string relayedText = string.Empty;
        private string pendingShowText = string.Empty;
        private bool pendingShowRequested = false;
        private bool windowReady = false; // Must be explicitly set via SetWindowReady() after activation

        /// <summary>A code point typed into the panel (or a physical keyboard while it has focus).</summary>
        public event Action<uint> CharacterReceived;

        /// <summary>Enter / Escape pressed in the panel.</summary>
        public event Action<VirtualKey> KeyPressed;

        /// <summary>Reports failures while dispatching or applying XAML panel updates.</summary>
        public event Action<Exception> UiOperationFailed;

        /// <summary>
        /// Called to attach to the current CoreWindow. This is called before
        /// the controller is constructed, so Show() can safely check if the
        /// window exists (but not if it's activated - that's handled by windowReady).
        /// </summary>
        public void AttachToWindow(CoreWindow window)
        {
            if (window == null) throw new ArgumentNullException(nameof(window));
            dispatcher = window.Dispatcher;
        }

        /// <summary>
        /// Marks the window as ready for XAML operations (popup creation, Focus()).
        /// Called when the CoreWindow is activated.
        /// </summary>
        public void SetWindowReady(bool ready)
        {
            RunOnUiThread(() => windowReady = ready);
        }

        /// <summary>Shows the input panel and pre-fills it with the current input buffer text.</summary>
        public void Show(string currentText)
        {
            string text = currentText ?? string.Empty;
            RunOnUiThread(() => ShowOnUiThread(text));
        }

        private void ShowOnUiThread(string currentText)
        {
            if (!windowReady)
            {
                // Window not activated yet, defer the show request.
                pendingShowText = currentText ?? string.Empty;
                pendingShowRequested = true;
                return;
            }

            EnsureAttached();
            popup.IsOpen = true;
            SetRelayedText(currentText ?? string.Empty);
            input.Focus(FocusState.Programmatic);
        }

        /// <summary>Dismisses the input panel by clearing the input scope.</summary>
        public void Hide()
        {
            RunOnUiThread(() =>
            {
                pendingShowRequested = false;
                if (popup != null) popup.IsOpen = false;
            });
        }

        /// <summary>
        /// Called when the CoreWindow is activated. Processes any deferred Show() call.
        /// </summary>
        public void OnWindowActivated()
        {
            RunOnUiThread(() =>
            {
                windowReady = true;
                if (pendingShowRequested)
                {
                    pendingShowRequested = false;
                    ShowOnUiThread(pendingShowText);
                }
            });
        }

        private void RunOnUiThread(Action action)
        {
            if (dispatcher == null)
                throw new InvalidOperationException("The HoloLens input panel is not attached to a CoreWindow.");

            if (dispatcher.HasThreadAccess)
            {
                ApplyUiAction(action);
                return;
            }

            try
            {
                IAsyncAction dispatchOperation = dispatcher.RunAsync(
                    CoreDispatcherPriority.Normal, () => ApplyUiAction(action));
                dispatchOperation.Completed = (asyncInfo, status) =>
                {
                    if (status == AsyncStatus.Error)
                        ReportUiOperationFailure(asyncInfo.ErrorCode);
                    else if (status == AsyncStatus.Canceled)
                        ReportUiOperationFailure(new OperationCanceledException(
                            "The HoloLens input panel dispatcher operation was canceled."));
                };
            }
            catch (Exception ex)
            {
                ReportUiOperationFailure(ex);
            }
        }

        private void ApplyUiAction(Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                ReportUiOperationFailure(ex);
            }
        }

        private void ReportUiOperationFailure(Exception exception)
        {
            Debug.WriteLine("HoloLens text-entry panel UI operation failed: " + exception);
            UiOperationFailed?.Invoke(exception);
        }

        private void EnsureAttached()
        {
            if (input != null) return;

            // The XAML host is created lazily so it only ever touches the
            // visual tree on the UI thread after the window is activated.
            var host = new Grid
            {
                Width = 1,
                Height = 1,
                Opacity = 0,
            };
            input = new TextBox
            {
                Width = 1,
                Height = 1,
                Opacity = 0,
            };
            host.Children.Add(input);
            popup = new Popup
            {
                Child = host,
                IsOpen = false, // Start closed; Show() will open it.
            };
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
