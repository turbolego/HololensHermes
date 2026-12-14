using System;
using System.Diagnostics;
using System.Threading;
using Windows.Foundation;
using Windows.System;
using Windows.UI.Core;
using Windows.UI.Text.Core;
using Windows.UI.ViewManagement;

namespace HololensHermes.Services
{
    /// <summary>
    /// Bridges the HoloLens system input panel to this Direct3D-only UWP app.
    /// CoreTextEditContext provides the text-input connection without creating
    /// XAML controls or requiring a XAML visual tree.
    /// </summary>
    internal sealed class HoloTextEntryPanel
    {
        private CoreWindow window;
        private CoreDispatcher dispatcher;
        private CoreTextEditContext editContext;
        private InputPane inputPane;
        private string relayedText = string.Empty;
        private string pendingShowText = string.Empty;
        private CoreTextRange selection = CreateRange(0, 0);
        private bool pendingShowRequested;
        private bool windowReady;
        private bool focusEntered;
        private bool layoutTraceLogged;

        public bool HasFocus { get { return focusEntered; } }

        /// <summary>A code point typed into the panel or a physical keyboard.</summary>
        public event Action<uint> CharacterReceived;

        /// <summary>Enter, Escape, or Backspace pressed in the panel.</summary>
        public event Action<VirtualKey> KeyPressed;

        /// <summary>Reports failures while dispatching or applying text input updates.</summary>
        public event Action<string, Exception> UiOperationFailed;

        public void AttachToWindow(CoreWindow coreWindow)
        {
            if (coreWindow == null) throw new ArgumentNullException(nameof(coreWindow));
            window = coreWindow;
            dispatcher = coreWindow.Dispatcher;
        }

        public void SetWindowReady(bool ready)
        {
            RunOnUiThread("Set window ready", () => windowReady = ready);
        }

        public void OnWindowBackspace()
        {
            if (!focusEntered) return;
            try
            {
                SetRelayedText(TextEntryDelta.RemoveLastCodePoint(relayedText));
            }
            catch (Exception ex)
            {
                ReportUiOperationFailure("Synchronize physical backspace", ex);
            }
        }

        /// <summary>Shows the system input panel with the current input buffer.</summary>
        public void Show(string currentText)
        {
            string text = currentText ?? string.Empty;
            AppLogger.Info("InputPanel", "Show requested; text length=" + text.Length);
            RunOnUiThread("Show input panel", () => ShowOnUiThread(text));
        }

        private void ShowOnUiThread(string currentText)
        {
            AppLogger.Info("InputPanel", "Applying show request; window ready=" + windowReady +
                "; focus entered=" + focusEntered);
            if (!windowReady)
            {
                pendingShowText = currentText;
                pendingShowRequested = true;
                AppLogger.Info("InputPanel", "Show request queued until window activation");
                return;
            }

            EnsureAttached();
            SetRelayedText(currentText);
            if (!focusEntered)
            {
                AppLogger.Info("InputPanel", "Notifying CoreText focus enter");
                editContext.NotifyFocusEnter();
                focusEntered = true;
                AppLogger.Info("InputPanel", "CoreText focus enter completed");
            }

            bool accepted = inputPane.TryShow();
            if (accepted)
                AppLogger.Info("InputPanel", "System keyboard show request accepted");
            else
                AppLogger.Warning("InputPanel", "System keyboard show request rejected");
        }

        /// <summary>Dismisses the system input panel.</summary>
        public void Hide()
        {
            RunOnUiThread("Hide input panel", () =>
            {
                pendingShowRequested = false;
                if (!focusEntered) return;

                focusEntered = false;
                if (!inputPane.TryHide())
                    AppLogger.Warning("InputPanel", "System keyboard hide request rejected");
                editContext.NotifyFocusLeave();
            });
        }

        public void OnWindowActivated()
        {
            RunOnUiThread("Handle window activation", () =>
            {
                windowReady = true;
                AppLogger.Info("InputPanel", "CoreWindow activated");
                if (!pendingShowRequested) return;

                pendingShowRequested = false;
                ShowOnUiThread(pendingShowText);
            });
        }

        private void EnsureAttached()
        {
            if (editContext != null) return;

            AppLogger.Info("InputPanel", "Creating CoreText edit context");
            editContext = CoreTextServicesManager.GetForCurrentView().CreateEditContext();
            editContext.Name = "HololensHermes";
            editContext.InputPaneDisplayPolicy = CoreTextInputPaneDisplayPolicy.Manual;
            editContext.TextRequested += OnTextRequested;
            editContext.SelectionRequested += OnSelectionRequested;
            editContext.TextUpdating += OnTextUpdating;
            editContext.SelectionUpdating += OnSelectionUpdating;
            editContext.LayoutRequested += OnLayoutRequested;
            editContext.FocusRemoved += OnFocusRemoved;
            inputPane = InputPane.GetForCurrentView();
            inputPane.Showing += OnInputPaneShowing;
            inputPane.Hiding += OnInputPaneHiding;
            AppLogger.Info("InputPanel", "CoreText edit context callbacks attached");
        }

        private void OnInputPaneShowing(InputPane sender, InputPaneVisibilityEventArgs args)
        {
            AppLogger.Info("InputPanel", "System keyboard showing");
        }

        private void OnInputPaneHiding(InputPane sender, InputPaneVisibilityEventArgs args)
        {
            AppLogger.Info("InputPanel", "System keyboard hiding");
        }

        private void SetRelayedText(string text)
        {
            if (text == relayedText) return;

            var oldLength = relayedText.Length;
            relayedText = text;
            selection = CreateRange(text.Length, text.Length);
            editContext.NotifyTextChanged(
                CreateRange(0, oldLength),
                text.Length,
                selection);
        }

        private void OnTextRequested(CoreTextEditContext sender, CoreTextTextRequestedEventArgs args)
        {
            var request = args.Request;
            int start = Math.Max(0, Math.Min(request.Range.StartCaretPosition, relayedText.Length));
            int end = Math.Max(start, Math.Min(request.Range.EndCaretPosition, relayedText.Length));
            request.Text = relayedText.Substring(start, end - start);
        }

        private void OnSelectionRequested(CoreTextEditContext sender, CoreTextSelectionRequestedEventArgs args)
        {
            args.Request.Selection = selection;
        }

        private void OnTextUpdating(CoreTextEditContext sender, CoreTextTextUpdatingEventArgs args)
        {
            try
            {
                int start = args.Range.StartCaretPosition;
                int end = args.Range.EndCaretPosition;
                if (start < 0 || end < start || end > relayedText.Length)
                {
                    args.Result = CoreTextTextUpdatingResult.Failed;
                    return;
                }

                string text = relayedText.Substring(0, start) +
                    (args.Text ?? string.Empty) +
                    relayedText.Substring(end);
                RelayTextChange(text);
                selection = ClampRange(args.NewSelection, text.Length);
                args.Result = CoreTextTextUpdatingResult.Succeeded;
            }
            catch (Exception ex)
            {
                args.Result = CoreTextTextUpdatingResult.Failed;
                ReportUiOperationFailure("Apply text update", ex);
            }
        }

        private void OnSelectionUpdating(CoreTextEditContext sender, CoreTextSelectionUpdatingEventArgs args)
        {
            selection = ClampRange(args.Selection, relayedText.Length);
            args.Result = CoreTextSelectionUpdatingResult.Succeeded;
        }

        private void OnLayoutRequested(CoreTextEditContext sender, CoreTextLayoutRequestedEventArgs args)
        {
            if (!layoutTraceLogged)
                AppLogger.Info("InputPanel", "CoreText layout requested");

            var bounds = window.Bounds;
            var screenCaret = new Rect(
                bounds.X + bounds.Width / 2,
                bounds.Y + bounds.Height / 2,
                1,
                1);

            // HoloLens 1 terminates the app after this callback if visual-pixel
            // bounds are also populated. Supply screen-space LayoutBounds only.
            args.Request.LayoutBounds.ControlBounds = screenCaret;
            args.Request.LayoutBounds.TextBounds = screenCaret;

            if (!layoutTraceLogged)
            {
                layoutTraceLogged = true;
                AppLogger.Info("InputPanel", "CoreText caret bounds supplied");
            }
        }

        private void OnFocusRemoved(CoreTextEditContext sender, object args)
        {
            focusEntered = false;
        }

        private void RelayTextChange(string text)
        {
            foreach (var op in TextEntryDelta.Compute(relayedText, text))
            {
                if (op.Kind == TextEntryDelta.OpKind.Backspace)
                    KeyPressed?.Invoke(VirtualKey.Back);
                else if (op.CodePoint == '\r' || op.CodePoint == '\n')
                    KeyPressed?.Invoke(VirtualKey.Enter);
                else
                    CharacterReceived?.Invoke(op.CodePoint);
            }

            relayedText = text;
        }

        private static CoreTextRange ClampRange(CoreTextRange range, int textLength)
        {
            int start = Math.Max(0, Math.Min(range.StartCaretPosition, textLength));
            int end = Math.Max(start, Math.Min(range.EndCaretPosition, textLength));
            return CreateRange(start, end);
        }

        private static CoreTextRange CreateRange(int start, int end)
        {
            return new CoreTextRange
            {
                StartCaretPosition = start,
                EndCaretPosition = end
            };
        }

        private void RunOnUiThread(string operation, Action action)
        {
            if (dispatcher == null)
            {
                ReportUiOperationFailure(operation,
                    new InvalidOperationException("The HoloLens input panel is not attached to a CoreWindow."));
                return;
            }

            try
            {
                IAsyncAction dispatchOperation = dispatcher.RunAsync(
                    CoreDispatcherPriority.Normal, () => ApplyUiAction(operation, action));
                dispatchOperation.Completed = (asyncInfo, status) =>
                {
                    if (status == AsyncStatus.Error)
                        ReportUiOperationFailure(operation, asyncInfo.ErrorCode);
                    else if (status == AsyncStatus.Canceled)
                        ReportUiOperationFailure(operation, new OperationCanceledException(
                            "The HoloLens input panel dispatcher operation was canceled."));
                };
            }
            catch (Exception ex)
            {
                ReportUiOperationFailure(operation, ex);
            }
        }

        private void ApplyUiAction(string operation, Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                ReportUiOperationFailure(operation, ex);
            }
        }

        private void ReportUiOperationFailure(string operation, Exception exception)
        {
            bool? hasThreadAccess = dispatcher == null
                ? (bool?)null
                : dispatcher.HasThreadAccess;
            string context = operation +
                "; ThreadId=" + Thread.CurrentThread.ManagedThreadId +
                "; Apartment=" + Thread.CurrentThread.GetApartmentState() +
                "; DispatcherHasThreadAccess=" + (hasThreadAccess.HasValue ? hasThreadAccess.Value.ToString() : "unknown");
            AppLogger.Error("InputPanel", context, exception);
            Debug.WriteLine("HoloLens text-entry panel UI operation failed: " + context + ": " + exception);
            UiOperationFailed?.Invoke(operation, exception);
        }
    }
}
