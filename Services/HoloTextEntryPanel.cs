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
    /// <summary>Connects the Direct3D CoreWindow to native text services without XAML.</summary>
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
        private bool inputOpen;
        private bool paneShowing;
        private bool showAccepted;
        private bool layoutTraceLogged;

        public bool HasFocus { get { return focusEntered; } }
        public bool IsInputOpen { get { return inputOpen; } }

        public string Status
        {
            get
            {
                if (!inputOpen) return "hidden";
                return "context=" + (editContext != null ? "on" : "off") +
                    " focus=" + (focusEntered ? "on" : "off") +
                    " pane=" + (paneShowing ? "shown" : showAccepted ? "requested" : "not shown");
            }
        }

        public event Action<uint> CharacterReceived;
        public event Action<VirtualKey> KeyPressed;
        public event Action<string, Exception> UiOperationFailed;
        public event Action StatusChanged;

        public void AttachToWindow(CoreWindow coreWindow)
        {
            if (coreWindow == null) throw new ArgumentNullException(nameof(coreWindow));
            if (!coreWindow.Dispatcher.HasThreadAccess)
                throw new InvalidOperationException("Attach text input on the CoreWindow thread.");
            window = coreWindow;
            dispatcher = coreWindow.Dispatcher;
        }

        public void Show(string currentText)
        {
            string text = currentText ?? string.Empty;
            RunOnUiThread("Show input panel", () => ShowOnUiThread(text));
        }

        private void ShowOnUiThread(string currentText)
        {
            inputOpen = true;
            pendingShowText = currentText;
            if (!windowReady)
            {
                pendingShowRequested = true;
                AppLogger.Info("InputPanel", "Show queued until CoreWindow activation");
                return;
            }

            EnsureAttached();
            SetRelayedText(currentText);
            if (!focusEntered)
            {
                editContext.NotifyFocusEnter();
                focusEntered = true;
                AppLogger.Info("InputPanel", "CoreText focus entered");
            }
            showAccepted = inputPane.TryShow();
            if (showAccepted)
                AppLogger.Info("InputPanel", "System keyboard show request accepted (visibility not confirmed)");
            else
                AppLogger.Warning("InputPanel", "System keyboard show request rejected");
            StatusChanged?.Invoke();
        }

        public void Hide()
        {
            RunOnUiThread("Hide input panel", () =>
            {
                pendingShowRequested = false;
                inputOpen = false;
                showAccepted = false;
                if (focusEntered)
                {
                    focusEntered = false;
                    editContext.NotifyFocusLeave();
                }
                if (inputPane != null && !inputPane.TryHide())
                    AppLogger.Warning("InputPanel", "System keyboard hide request rejected");
                StatusChanged?.Invoke();
            });
        }

        public void OnWindowActivated()
        {
            RunOnUiThread("Handle window activation", () =>
            {
                windowReady = true;
                AppLogger.Info("InputPanel", "CoreWindow activated; pending show=" + pendingShowRequested);
                if (!pendingShowRequested) return;
                pendingShowRequested = false;
                ShowOnUiThread(pendingShowText);
            });
        }

        public void OnWindowBackspace()
        {
            RunOnUiThread("Synchronize physical backspace", () =>
            {
                if (focusEntered)
                    SetRelayedText(TextEntryDelta.RemoveLastCodePoint(relayedText));
            });
        }

        private void EnsureAttached()
        {
            if (editContext != null) return;
            AppLogger.Info("InputPanel", "Creating CoreText input context on CoreWindow thread");

            // Publish the fields only after initialization succeeds, so a failed
            // attachment cannot leave a half-initialized context for the next show.
            var context = CoreTextServicesManager.GetForCurrentView().CreateEditContext();
            context.Name = "HololensHermes";
            context.InputPaneDisplayPolicy = CoreTextInputPaneDisplayPolicy.Manual;
            context.InputScope = CoreTextInputScope.Text;
            context.TextRequested += OnTextRequested;
            context.SelectionRequested += OnSelectionRequested;
            context.TextUpdating += OnTextUpdating;
            context.SelectionUpdating += OnSelectionUpdating;
            context.LayoutRequested += OnLayoutRequested;
            context.FocusRemoved += OnFocusRemoved;
            var pane = InputPane.GetForCurrentView();
            pane.Showing += OnInputPaneShowing;
            pane.Hiding += OnInputPaneHiding;
            inputPane = pane;
            editContext = context;
            AppLogger.Info("InputPanel", "CoreText input context attached");
        }

        private void SetRelayedText(string text)
        {
            if (text == relayedText) return;
            int oldLength = relayedText.Length;
            relayedText = text;
            selection = CreateRange(text.Length, text.Length);
            editContext.NotifyTextChanged(CreateRange(0, oldLength), text.Length, selection);
        }

        private void OnTextRequested(CoreTextEditContext sender, CoreTextTextRequestedEventArgs args)
        {
            var range = ClampRange(args.Request.Range, relayedText.Length);
            args.Request.Text = relayedText.Substring(range.StartCaretPosition,
                range.EndCaretPosition - range.StartCaretPosition);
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
                    AppLogger.Warning("InputPanel", "Rejected text update with invalid range");
                    args.Result = CoreTextTextUpdatingResult.Failed;
                    return;
                }

                string text = relayedText.Substring(0, start) +
                    (args.Text ?? string.Empty) + relayedText.Substring(end);
                var operations = TextEntryDelta.Compute(relayedText, text);
                relayedText = text;
                selection = ClampRange(args.NewSelection, text.Length);
                foreach (var op in operations)
                {
                    if (op.Kind == TextEntryDelta.OpKind.Backspace)
                        KeyPressed?.Invoke(VirtualKey.Back);
                    else
                        CharacterReceived?.Invoke(op.CodePoint);
                }
                args.Result = CoreTextTextUpdatingResult.Succeeded;
                AppLogger.Info("InputPanel", "Relayed CoreText edit; text length=" + text.Length);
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
            var bounds = window.Bounds;
            var caret = new Rect(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2, 1, 1);
            // LayoutBoundsVisualPixels also being set crashes HoloLens 1 OS 17763.
            args.Request.LayoutBounds.ControlBounds = caret;
            args.Request.LayoutBounds.TextBounds = caret;
            if (!layoutTraceLogged)
            {
                layoutTraceLogged = true;
                AppLogger.Info("InputPanel", "CoreText screen-space layout supplied");
            }
        }

        private void OnFocusRemoved(CoreTextEditContext sender, object args)
        {
            focusEntered = false;
            AppLogger.Info("InputPanel", "CoreText focus removed");
            StatusChanged?.Invoke();
        }

        private void OnInputPaneShowing(InputPane sender, InputPaneVisibilityEventArgs args)
        {
            paneShowing = true;
            AppLogger.Info("InputPanel", "System keyboard showing");
            StatusChanged?.Invoke();
        }

        private void OnInputPaneHiding(InputPane sender, InputPaneVisibilityEventArgs args)
        {
            paneShowing = false;
            showAccepted = false;
            if (focusEntered)
            {
                focusEntered = false;
                editContext.NotifyFocusLeave();
            }
            AppLogger.Info("InputPanel", "System keyboard hiding");
            StatusChanged?.Invoke();
        }

        private static CoreTextRange ClampRange(CoreTextRange range, int length)
        {
            int start = Math.Max(0, Math.Min(range.StartCaretPosition, length));
            int end = Math.Max(start, Math.Min(range.EndCaretPosition, length));
            return CreateRange(start, end);
        }

        private static CoreTextRange CreateRange(int start, int end)
        {
            return new CoreTextRange { StartCaretPosition = start, EndCaretPosition = end };
        }

        private void RunOnUiThread(string operation, Action action)
        {
            if (dispatcher == null)
            {
                ReportUiOperationFailure(operation,
                    new InvalidOperationException("The input panel is not attached to a CoreWindow."));
                return;
            }
            try
            {
                if (dispatcher.HasThreadAccess)
                {
                    ApplyUiAction(operation, action);
                    return;
                }
                IAsyncAction dispatchOperation = dispatcher.RunAsync(
                    CoreDispatcherPriority.Normal, () => ApplyUiAction(operation, action));
                dispatchOperation.Completed = (asyncInfo, status) =>
                {
                    if (status == AsyncStatus.Error)
                        ReportUiOperationFailure(operation, asyncInfo.ErrorCode);
                    else if (status == AsyncStatus.Canceled)
                        ReportUiOperationFailure(operation, new OperationCanceledException(
                            "The input panel dispatcher operation was canceled."));
                };
            }
            catch (Exception ex)
            {
                ReportUiOperationFailure(operation, ex);
            }
        }

        private void ApplyUiAction(string operation, Action action)
        {
            try { action(); }
            catch (Exception ex) { ReportUiOperationFailure(operation, ex); }
        }

        private void ReportUiOperationFailure(string operation, Exception exception)
        {
            string context = operation +
                "; ThreadId=" + Thread.CurrentThread.ManagedThreadId +
                "; Apartment=" + Thread.CurrentThread.GetApartmentState() +
                "; DispatcherHasThreadAccess=" + (dispatcher == null ? "unknown" : dispatcher.HasThreadAccess.ToString());
            AppLogger.Error("InputPanel", context, exception);
            Debug.WriteLine("HoloLens text-entry panel UI operation failed: " + context + ": " + exception);
            UiOperationFailed?.Invoke(operation, exception);
        }
    }
}
