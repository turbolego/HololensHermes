using System;
using System.Threading.Tasks;
using Windows.UI.Core;

namespace HololensHermes.Services
{
    /// <summary>Marshals form requests between the SharpDX and XAML view threads.</summary>
    internal sealed class HoloTextEntryPanel
    {
        private CoreDispatcher dispatcher;
        public event Action<TextEntryRequest, string, bool> Completed;
        public event Action<string, Exception> UiOperationFailed;

        public void AttachToWindow(CoreWindow window)
        {
            if (window == null) throw new ArgumentNullException(nameof(window));
            dispatcher = window.Dispatcher;
        }

        public void Show(TextEntryRequest request)
        {
            OnInputView("Show native input form", () =>
                NativeInputApplication.Instance.PresentAsync(request, Complete));
        }

        public void SetPrompt(string text)
        {
            OnInputView("Update native input prompt", () =>
            {
                NativeInputApplication.Instance.SetPrompt(text);
                return Task.CompletedTask;
            });
        }

        private async void Complete(TextEntryRequest request, string text, bool cancelled)
        {
            try
            {
                await dispatcher.RunAsync(CoreDispatcherPriority.Normal,
                    () => Completed?.Invoke(request, text, cancelled));
            }
            catch (Exception ex) { ReportFailure("Complete native input form", ex); }
        }

        private async void OnInputView(string operation, Func<Task> action)
        {
            try
            {
                var application = NativeInputApplication.Instance;
                if (application == null || application.InputDispatcher == null)
                    throw new InvalidOperationException("The XAML input view has not been initialized.");
                await application.InputDispatcher.RunAsync(CoreDispatcherPriority.Normal, async () =>
                {
                    try { await action(); }
                    catch (Exception ex)
                    {
                        application.ShowError(operation, ex);
                        ReportFailure(operation, ex);
                    }
                });
            }
            catch (Exception ex) { ReportFailure(operation, ex); }
        }

        private void ReportFailure(string operation, Exception exception)
        {
            AppLogger.Error("InputPanel", operation, exception);
            UiOperationFailed?.Invoke(operation, exception);
        }
    }
}
