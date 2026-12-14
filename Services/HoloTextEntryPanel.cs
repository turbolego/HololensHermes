using System;
using System.Diagnostics;
using System.Threading;
using Windows.Foundation;
using Windows.System;
using Windows.UI.Core;
using Windows.UI.ViewManagement;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Input;

namespace HololensHermes.Services
{
    /// <summary>
    /// Drives the HoloLens system input panel (the on-screen keyboard) from
    /// this Direct3D-only UWP app, which has no XAML UI.
    ///
    /// HoloLens shows its input panel only while the app has an active input
    /// scope, which requires a focused editable XAML control. This class hosts
    /// a 1x1 invisible <see cref="TextBox"/> inside an opened
    /// <see cref="Popup"/>. The Popup is composited to the app's 2D window,
    /// which HoloLens never shows; the TextBox exists purely to own the input
    /// scope, not to be seen. Show() opens the popup and focuses the box;
    /// Hide() closes it and clears the input scope.
    ///
    /// Typed characters are relayed back through
    /// <see cref="CharacterReceived"/>/<see cref="KeyPressed"/> onto the
    /// existing conversation pipeline. Text edits are diffed in code points
    /// with <see cref="TextEntryDelta"/>, so one Backspace removes one code
    /// point (surrogate pairs included). The box's displayed text is kept in
    /// sync with the controller's input buffer.
    ///
    /// UWP-only: excluded from the Linux test project (its diff logic is in
    /// <see cref="TextEntryDelta"/> and is tested there).
    /// </summary>
    internal sealed class HoloTextEntryPanel
    {
        private CoreDispatcher dispatcher;
        private Popup popup;
        private TextBox input;
        private InputPane inputPane;
        private bool syncingText;
        private bool windowReady;
        private bool pendingShowRequested;
        private string pendingShowText = string.Empty;
        private string relayedText = string.Empty;
        private bool hasFocus;
        private bool paneShowing;
        private DispatcherTimer paneRetryTimer;
        private int paneRetryAttempts;

        public bool HasFocus { get { return hasFocus; } }

        public bool IsInputOpen { get { return popup != null && popup.IsOpen; } }

        public string Status
        {
            get
            {
                if (!IsInputOpen) return "hidden";
                return "popup=on focus=" + (hasFocus ? "on" : "off") +
                    " pane=" + (paneShowing ? "shown" : "waiting");
            }
        }

        /// <summary>A code point typed into the panel (or a physical keyboard while it has focus).</summary>
        public event Action<uint> CharacterReceived;

        /// <summary>Enter, Escape, or F1-F7 pressed in the panel. Backspace arrives via TextChanged.</summary>
        public event Action<VirtualKey> KeyPressed;

        /// <summary>Reports failures while dispatching or applying text input updates.</summary>
        public event Action<string, Exception> UiOperationFailed;

        /// <summary>Raised when the panel/open/focus/pane state changes, for on-device diagnostics.</summary>
        public event Action StatusChanged;

        public void AttachToWindow(CoreWindow coreWindow)
        {
            if (coreWindow == null) throw new ArgumentNullException(nameof(coreWindow));
            dispatcher = coreWindow.Dispatcher;
        }

        /// <summary>Shows the system input panel with the current input buffer.</summary>
        public void Show(string currentText)
        {
            string text = currentText ?? string.Empty;
            RunOnUiThread("Show input panel", () => ShowOnUiThread(text));
        }

        private void ShowOnUiThread(string currentText)
        {
            if (!windowReady)
            {
                pendingShowText = currentText;
                pendingShowRequested = true;
                AppLogger.Info("InputPanel", "Show queued until CoreWindow activation");
                return;
            }

            EnsureAttached();

            if (input.Text != currentText)
            {
                syncingText = true;
                input.Text = currentText;
                relayedText = currentText;
                syncingText = false;
            }
            else
            {
                relayedText = currentText;
            }

            if (!popup.IsOpen)
            {
                popup.IsOpen = true;
                AppLogger.Info("InputPanel", "Input popup opened");
            }

            bool focused = input.Focus(FocusState.Programmatic);
            hasFocus = focused;

            // The focused TextBox is the input scope; this is a best-effort
            // explicit request for systems that do not auto-show on programmatic
            // focus. It should succeed now, unlike with the CoreText-only approach.
            bool paneShown = true;
            if (inputPane != null)
            {
                try
                {
                    paneShown = inputPane.TryShow();
                }
                catch (Exception ex)
                {
                    paneShown = false;
                    AppLogger.Warning("InputPanel", "InputPane.TryShow failed: " + ex.Message);
                }
            }
            AppLogger.Info("InputPanel",
                "Input panel shown; text length=" + currentText.Length +
                ", popup=" + popup.IsOpen + ", focused=" + focused +
                ", inputPane=" + (paneShown ? "shown" : "rejected"));
            SchedulePaneRetry();
            NotifyStatusChanged();
        }

        /// <summary>Dismisses the system input panel by clearing the input scope.</summary>
        public void Hide()
        {
            RunOnUiThread("Hide input panel", () =>
            {
                pendingShowRequested = false;
                if (popup == null)
                {
                    hasFocus = false;
                    return;
                }

                if (popup.IsOpen)
                {
                    popup.IsOpen = false;
                    AppLogger.Info("InputPanel", "Input popup closed");
                }

                hasFocus = false;
                if (paneRetryTimer != null) paneRetryTimer.Stop();
                paneShowing = false;
                NotifyStatusChanged();
            });
        }

        public void OnWindowActivated()
        {
            RunOnUiThread("Handle window activation", () =>
            {
                windowReady = true;
                AppLogger.Info("InputPanel", "CoreWindow activated; pending show=" + pendingShowRequested);
                if (pendingShowRequested)
                {
                    pendingShowRequested = false;
                    ShowOnUiThread(pendingShowText);
                }
            });
        }

        private void EnsureAttached()
        {
            if (input != null) return;

            AppLogger.Info("InputPanel", "Creating hidden TextBox input scope");

            // The host exists only to own the input scope. HoloLens never
            // composites the popup's 2D content; keep it 1x1 and invisible.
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
                IsOpen = false,
            };

            input.TextChanged += (s, e) => OnTextChanged();
            input.PreviewKeyDown += (s, e) => OnPreviewKeyDown(e);
            input.GotFocus += (s, e) =>
            {
                hasFocus = true;
                AppLogger.Info("InputPanel", "TextBox got focus");
                NotifyStatusChanged();
            };
            input.LostFocus += (s, e) =>
            {
                hasFocus = false;
                AppLogger.Info("InputPanel", "TextBox lost focus");
                NotifyStatusChanged();
            };

            // Diagnostics only: the focused TextBox should drive the pane
            // automatically. These events tell us whether it actually did.
            inputPane = InputPane.GetForCurrentView();
            if (inputPane != null)
            {
                inputPane.Showing += OnInputPaneShowing;
                inputPane.Hiding += OnInputPaneHiding;
            }
            else
            {
                AppLogger.Warning("InputPanel", "InputPane unavailable");
            }

            AppLogger.Info("InputPanel", "Hidden TextBox input scope attached");
        }

        private void OnTextChanged()
        {
            if (syncingText) return;

            string text = input.Text ?? string.Empty;
            if (text == relayedText) return;

            try
            {
                foreach (var op in TextEntryDelta.Compute(relayedText, text))
                {
                    if (op.Kind == TextEntryDelta.OpKind.Backspace)
                        KeyPressed?.Invoke(VirtualKey.Back);
                    else
                        CharacterReceived?.Invoke(op.CodePoint);
                }

                relayedText = text;
                AppLogger.Info("InputPanel", "Relayed text edit, length=" + text.Length);
            }
            catch (Exception ex)
            {
                ReportUiOperationFailure("Apply text update", ex);
            }
        }

        private void OnPreviewKeyDown(KeyRoutedEventArgs e)
        {
            switch (e.Key)
            {
                // Structural shortcuts. Backspace is deliberately omitted:
                // the TextBox handles it and TextChanged emits a single Backspace.
                case VirtualKey.Enter:
                case VirtualKey.Escape:
                case VirtualKey.F1:
                case VirtualKey.F2:
                case VirtualKey.F3:
                case VirtualKey.F4:
                case VirtualKey.F5:
                case VirtualKey.F6:
                case VirtualKey.F7:
                    e.Handled = true;
                    KeyPressed?.Invoke(e.Key);
                    break;
                default:
                    // Text keys and Backspace flow through TextChanged.
                    break;
            }
        }

        private void OnPaneRetryTick()
        {
            if (paneRetryTimer != null) paneRetryTimer.Stop();
            if (!IsInputOpen || !hasFocus) return;
            if (paneShowing)
            {
                AppLogger.Info("InputPanel", "Input pane appeared");
                return;
            }
            if (paneRetryAttempts >= 2)
            {
                AppLogger.Warning("InputPanel", "Input pane still not showing after retries");
                return;
            }

            paneRetryAttempts++;
            AppLogger.Warning("InputPanel",
                "Input pane not visible; retrying TryShow/focus (attempt " + paneRetryAttempts + ")");
            bool accepted = inputPane == null || inputPane.TryShow();
            bool focused = input.Focus(FocusState.Programmatic);
            hasFocus = focused;
            AppLogger.Info("InputPanel",
                "Retry TryShow/focus accepted=" + accepted + " focused=" + focused);
            if (paneRetryTimer != null) paneRetryTimer.Start();
        }

        private void SchedulePaneRetry()
        {
            if (paneRetryTimer == null)
            {
                paneRetryTimer = new DispatcherTimer();
                paneRetryTimer.Interval = TimeSpan.FromMilliseconds(1500);
                paneRetryTimer.Tick += (s, e) => OnPaneRetryTick();
            }
            paneRetryAttempts = 0;
            paneRetryTimer.Start();
            AppLogger.Info("InputPanel", "Input pane show watchdog started");
        }

        private void OnInputPaneShowing(InputPane sender, InputPaneVisibilityEventArgs args)
        {
            paneShowing = true;
            if (paneRetryTimer != null) paneRetryTimer.Stop();
            AppLogger.Info("InputPanel", "System keyboard showing");
            NotifyStatusChanged();
        }

        private void OnInputPaneHiding(InputPane sender, InputPaneVisibilityEventArgs args)
        {
            paneShowing = false;
            AppLogger.Info("InputPanel", "System keyboard hiding");
            NotifyStatusChanged();
        }

        private void NotifyStatusChanged()
        {
            StatusChanged?.Invoke();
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