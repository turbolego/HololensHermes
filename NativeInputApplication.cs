using System;
using System.Threading;
using System.Threading.Tasks;
using HololensHermes.Common;
using HololensHermes.Services;
using Windows.ApplicationModel.Activation;
using Windows.ApplicationModel.Core;
using Windows.System;
using Windows.UI.Core;
using Windows.UI.ViewManagement;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;

namespace HololensHermes
{
    /// <summary>XAML must be initialized before the immersive view on HoloLens 1.</summary>
    public sealed partial class NativeInputApplication : Application
    {
        internal static NativeInputApplication Instance { get; private set; }
        internal CoreDispatcher InputDispatcher { get; private set; }
        private readonly TaskCompletionSource<bool> started = new TaskCompletionSource<bool>();
        private readonly SemaphoreSlim switching = new SemaphoreSlim(1, 1);
        private TextBlock prompt;
        private TextBlock heading;
        private TextBox textBox;
        private PasswordBox passwordBox;
        private Button submit;
        private Button cancel;
        private StackPanel settings;
        private TextEntryRequest current;
        private Action<TextEntryRequest, string, bool> complete;
        private int inputViewId;
        private int holographicViewId;
        private bool inputVisible;
        private bool completing;

        public NativeInputApplication()
        {
            AppLogger.Info("Lifecycle", "Constructing XAML application");
            InitializeComponent();
            Instance = this;
            UnhandledException += (s, e) =>
                AppLogger.Critical("NativeInput", "Unhandled XAML exception", e.Exception);
        }

        protected override async void OnLaunched(LaunchActivatedEventArgs args)
        {
            AppLogger.Info("Lifecycle", "XAML application launched");
            if (InputDispatcher != null)
            {
                try
                {
                    await started.Task;
                    if (inputVisible) Window.Current.Activate();
                    else await ApplicationViewSwitcher.SwitchAsync(holographicViewId, inputViewId);
                }
                catch (Exception ex) { ShowError("Could not reactivate the app view", ex); }
                return;
            }
            AppLogger.Initialize();
            try
            {
                InputDispatcher = Window.Current.Dispatcher;
                SynchronizationContext.SetSynchronizationContext(
                    new DispatcherSynchronizationContext(InputDispatcher));
                inputViewId = ApplicationView.GetForCurrentView().Id;
                CreateInputPage();
                Window.Current.Activate();
                var immersiveView = CoreApplication.CreateNewView(new AppViewSource());
                await immersiveView.Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
                {
                    holographicViewId = ApplicationView.GetForCurrentView().Id;
                    CoreWindow.GetForCurrentThread().Activate();
                });
                await ApplicationViewSwitcher.SwitchAsync(holographicViewId, inputViewId);
                AppLogger.Info("NativeInput", "XAML initialized; switched to SharpDX view");
                started.SetResult(true);
            }
            catch (Exception ex)
            {
                started.TrySetException(ex);
                ShowError("Could not start the holographic view", ex);
            }
        }

        private void CreateInputPage()
        {
            heading = new TextBlock { Text = "HoloLensHermes", FontSize = 28, TextWrapping = TextWrapping.Wrap };
            prompt = new TextBlock { Text = "Starting holographic view...", TextWrapping = TextWrapping.Wrap };
            textBox = new TextBox
            {
                Header = "Input",
                PlaceholderText = "Air-tap here to type with the HoloLens keyboard",
                FontSize = 24,
                MaxLength = TelegramService.MaxTextCharacters,
                IsSpellCheckEnabled = false,
                IsTextPredictionEnabled = false
            };
            passwordBox = new PasswordBox
            {
                Header = "Secret",
                FontSize = 24,
                MaxLength = TelegramService.MaxTextCharacters,
                PasswordRevealMode = PasswordRevealMode.Hidden
            };
            textBox.KeyDown += OnFieldKeyDown;
            passwordBox.KeyDown += OnFieldKeyDown;
            submit = new Button { Content = "Continue", MinHeight = 48 };
            cancel = new Button { Content = "Back to hologram", MinHeight = 48 };
            submit.Click += (s, e) => Complete(false);
            cancel.Click += (s, e) => Complete(true);
            settings = new StackPanel { Spacing = 16 };
            var change = new Button { Content = "Change Telegram API ID and hash", MinHeight = 48 };
            var logout = new Button { Content = "Log out from Telegram", MinHeight = 48 };
            change.Click += (s, e) => Complete(false, "1");
            logout.Click += (s, e) => Complete(false, "2");
            settings.Children.Add(change);
            settings.Children.Add(logout);
            var panel = new StackPanel { Margin = new Thickness(32), Spacing = 16, MaxWidth = 720 };
            panel.Children.Add(heading);
            panel.Children.Add(prompt);
            panel.Children.Add(textBox);
            panel.Children.Add(passwordBox);
            panel.Children.Add(settings);
            panel.Children.Add(submit);
            panel.Children.Add(cancel);
            Window.Current.Content = new Page
            {
                RequestedTheme = ElementTheme.Dark,
                Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 7, 17, 31)),
                Foreground = new SolidColorBrush(Windows.UI.Colors.White),
                Content = new ScrollViewer { Content = panel }
            };
            InputPane.GetForCurrentView().Showing += (s, e) =>
                AppLogger.Info("NativeInput", "System keyboard showing in XAML input view");
        }

        internal async Task PresentAsync(TextEntryRequest request, Action<TextEntryRequest, string, bool> completion)
        {
            await started.Task;
            await switching.WaitAsync();
            try
            {
                if (ReferenceEquals(current, request) && !completing) return;
                current = request;
                complete = completion;
                completing = false;
                if (request == null)
                {
                    ClearFields();
                    if (inputVisible)
                    {
                        await ApplicationViewSwitcher.SwitchAsync(holographicViewId, inputViewId);
                        inputVisible = false;
                        AppLogger.Info("NativeInput", "Returned to SharpDX view");
                    }
                    return;
                }

                heading.Text = request.Label;
                ClearFields();
                textBox.Visibility = request.HasTextField && !request.IsSecret ? Visibility.Visible : Visibility.Collapsed;
                passwordBox.Visibility = request.IsSecret ? Visibility.Visible : Visibility.Collapsed;
                settings.Visibility = request.IsSettings ? Visibility.Visible : Visibility.Collapsed;
                SetSettingsEnabled(true);
                submit.Visibility = request.IsSettings ? Visibility.Collapsed : Visibility.Visible;
                submit.Content = request.SubmitLabel;
                submit.IsEnabled = true;
                cancel.IsEnabled = true;
                if (request.IsSecret)
                {
                    passwordBox.Header = request.Label;
                    passwordBox.Password = request.Text;
                }
                else
                {
                    textBox.Header = request.Label;
                    textBox.InputScope = new InputScope
                    {
                        Names = { new InputScopeName { NameValue = request.IsNumeric ? InputScopeNameValue.Number : InputScopeNameValue.Default } }
                    };
                    textBox.Text = request.Text;
                }
                if (!inputVisible)
                {
                    await ApplicationViewSwitcher.SwitchAsync(inputViewId, holographicViewId);
                    inputVisible = true;
                }
                Window.Current.Activate();
                // A visible, hit-testable native control also lets an air-tap
                // establish user focus if Windows declines programmatic focus.
                if (request.HasTextField)
                {
                    bool focused = request.IsSecret
                        ? passwordBox.Focus(FocusState.Programmatic)
                        : textBox.Focus(FocusState.Programmatic);
                    AppLogger.Info("NativeInput", "Native field focused=" + focused + "; mode=" + request.Mode);
                }
                else if (request.IsSettings) ((Button)settings.Children[0]).Focus(FocusState.Programmatic);
                else submit.Focus(FocusState.Programmatic);
            }
            finally { switching.Release(); }
        }

        internal void SetPrompt(string value)
        {
            prompt.Text = value ?? string.Empty;
        }

        private void OnFieldKeyDown(object sender, KeyRoutedEventArgs args)
        {
            if (args.Key != VirtualKey.Enter && args.Key != VirtualKey.Escape) return;
            args.Handled = true;
            Complete(args.Key == VirtualKey.Escape);
        }

        private void Complete(bool cancelled, string selection = null)
        {
            if (current == null || completing) return;
            completing = true;
            submit.IsEnabled = false;
            cancel.IsEnabled = false;
            SetSettingsEnabled(false);
            string value = selection ?? (current.IsSecret ? passwordBox.Password : textBox.Text);
            complete(current, value, cancelled);
        }

        private void ClearFields()
        {
            textBox.Text = string.Empty;
            passwordBox.Password = string.Empty;
        }

        private void SetSettingsEnabled(bool enabled)
        {
            foreach (Button button in settings.Children) button.IsEnabled = enabled;
        }

        internal void ShowError(string operation, Exception exception)
        {
            AppLogger.Error("NativeInput", operation, exception);
            if (prompt != null) prompt.Text = operation + " (HRESULT 0x" + exception.HResult.ToString("X8") + "). Return to the app and retry.";
            completing = false;
            if (submit != null) submit.IsEnabled = true;
            if (cancel != null) cancel.IsEnabled = true;
            if (settings != null) SetSettingsEnabled(true);
        }
    }
}
