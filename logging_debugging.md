### Implement persistent logging in HoloLensHermes

I recommend implementing a small, centralised logging service that writes diagnostic logs to the HoloLens 1's local app storage, rather than relying on Visual Studio's Output window.

This is particularly important now that the app has several independent areas where failures can occur:

* TDLib initialisation, Telegram authentication and QR login.

* Telegram chat loading, messages and media downloads.

* Direct3D rendering and hologram loading.

* Camera, microphone and speech services.

* UWP lifecycle, suspension, exceptions and device-specific failures.

The goal is that you can reproduce a problem on the headset, retrieve one log file through Windows Device Portal, and use it to diagnose what happened.

The current repository is a UWP Direct3D application targeting HoloLens 1, with an experimental TDLib client and existing QR-login implementation. The logging system should therefore be compatible with UWP and the app's x86/.NET Native deployment, not depend on modern .NET desktop logging packages. GitHub +1

### 1\. Logging architecture

HoloLensHermes application

All application components

AppLogger.cs

Central logging API · levels · timestamps · exceptions · thread safety

Persistent logfile

LocalState/Logs/

Debug output

Visual Studio diagnostics

Windows Device Portal

Download logs from the headset

I would use:

* Plain-text UTF-8 log files.

* Daily log rotation, with a maximum of approximately 5 MB per file.

* Seven days of retained logs.

* A separate crash/exception log if necessary, but initially one consolidated log is sufficient.

* Asynchronous file writing so logging does not block rendering or input.

* Immediate flushing for errors and critical events.

### 2\. Create `Services/AppLogger.cs`

For the first implementation, I would deliberately avoid Serilog, NLog, or another logging framework. A small logger using `System.IO`, `ConcurrentQueue` or a lock, and UWP's application storage is easier to deploy and troubleshoot on this older device.

Use this initial implementation. It writes synchronously to a file under the app's private local storage, serialises concurrent writes, and rotates the log daily. It is designed for diagnostic events, not high-frequency rendering telemetry.

Create `Services/AppLogger.cs`:

```csharp

using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using Windows.Storage;

namespace HololensHermes.Services
{
    internal static class AppLogger
    {
        private static readonly object Sync = new object();
        private static string LogDirectory;
        private static string CurrentLogPath;
        private static bool Initialized;

        public static void Initialize()
        {
            lock (Sync)
            {
                if (Initialized)
                    return;

                try
                {
                    LogDirectory = Path.Combine(
                        ApplicationData.Current.LocalFolder.Path,
                        "Logs");

                    Directory.CreateDirectory(LogDirectory);

                    CurrentLogPath = Path.Combine(
                        LogDirectory,
                        "HololensHermes-" +
                        DateTime.UtcNow.ToString("yyyy-MM-dd") +
                        ".log");

                    Initialized = true;

                    CleanupOldLogs();

                    WriteLocked("INFO", "Logger",
                        "Logging initialized. Version=" +
                        GetAppVersion() +
                        "; Device=" +
                        Environment.MachineName);
                }
                catch (Exception ex)
                {
                    Debug.WriteLine(
                        "Logger initialization failed: " + ex);
                }
            }
        }

        public static void Info(string category, string message)
        {
            Write("INFO", category, message, null);
        }

        public static void Warning(
            string category, string message)
        {
            Write("WARN", category, message, null);
        }

        public static void Error(
            string category, string message, Exception ex = null)
        {
            Write("ERROR", category, message, ex);
        }

        public static void Critical(
            string category, string message, Exception ex = null)
        {
            Write("CRITICAL", category, message, ex);
        }

        private static void Write(
            string level,
            string category,
            string message,
            Exception exception)
        {
            lock (Sync)
            {
                try
                {
                    if (!Initialized)
                        Initialize();

                    if (!Initialized)
                    {
                        Debug.WriteLine(
                            level + " [" + category + "] " + message);
                        return;
                    }

                    // Switch to a new daily file if the date changed.
                    string expectedPath = Path.Combine(
                        LogDirectory,
                        "HololensHermes-" +
                        DateTime.UtcNow.ToString("yyyy-MM-dd") +
                        ".log");

                    if (expectedPath != CurrentLogPath)
                        CurrentLogPath = expectedPath;

                    string line =
                        DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ") +
                        " [" + level + "]" +
                        " [" + category + "] " +
                        message;

                    if (exception != null)
                    {
                        line += Environment.NewLine +
                            exception.ToString();
                    }

                    Debug.WriteLine(line);

                    // Prevent an individual log file growing indefinitely.
                    FileInfo file = new FileInfo(CurrentLogPath);
                    if (file.Exists && file.Length > 5 * 1024 * 1024)
                    {
                        string archivePath = Path.Combine(
                            LogDirectory,
                            "HololensHermes-" +
                            DateTime.UtcNow.ToString("yyyy-MM-dd-HHmmss") +
                            ".previous.log");

                        File.Move(CurrentLogPath, archivePath);
                    }

                    using (FileStream stream = new FileStream(
                        CurrentLogPath,
                        FileMode.Append,
                        FileAccess.Write,
                        FileShare.Read))
                    using (StreamWriter writer =
                        new StreamWriter(stream, Encoding.UTF8))
                    {
                        writer.WriteLine(line);
                        writer.Flush();
                    }
                }
                catch (Exception loggingException)
                {
                    // Never let a logging failure crash the application.
                    Debug.WriteLine(
                        "LOGGING FAILURE: " + loggingException);
                }
            }
        }

        private static void WriteLocked(
            string level, string category, string message)
        {
            string line =
                DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ") +
                " [" + level + "] [" + category + "] " + message;

            Debug.WriteLine(line);

            using (FileStream stream = new FileStream(
                CurrentLogPath,
                FileMode.Append,
                FileAccess.Write,
                FileShare.Read))
            using (StreamWriter writer =
                new StreamWriter(stream, Encoding.UTF8))
            {
                writer.WriteLine(line);
                writer.Flush();
            }
        }

        private static void CleanupOldLogs()
        {
            try
            {
                foreach (string file in Directory.GetFiles(
                    LogDirectory, "HololensHermes-*.log"))
                {
                    if (File.GetLastWriteTimeUtc(file) <
                        DateTime.UtcNow.AddDays(-7))
                    {
                        File.Delete(file);
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Log cleanup failed: " + ex);
            }
        }

        private static string GetAppVersion()
        {
            try
            {
                var version =
                    Windows.ApplicationModel.Package.Current.Id.Version;

                return version.Major + "." +
                       version.Minor + "." +
                       version.Build + "." +
                       version.Revision;
            }
            catch
            {
                return "unknown";
            }
        }
    }
}
```

Important implementation note: This is a deliberately simple first version. Each call performs a small synchronous file write. That is acceptable for startup, lifecycle, authentication and error events, but do not call it inside `Update()`, `Render()`, or other per-frame loops. If later you need frequent telemetry, replace the writer with a bounded asynchronous queue.

The log lives in UWP `ApplicationData.Current.LocalFolder`, which is private to the application. Microsoft Learn

### 3\. Register the new source file in the project

Your project uses an explicit list of source files in `HololensHermes.csproj`, so creating the C# file alone is not enough.

Find the existing entry:

```xml
<Compile Include="Services\CompassService.cs" />
```

Add:

```xml
<Compile Include="Services\AppLogger.cs" />
```

Keep it alongside the other service classes.

The project targets UWP and uses the .NET Native toolchain for Release x86, so avoid introducing dependencies that require a newer runtime. GitHub

### 4\. Initialise logging before the application starts

This is one of the most important changes.

Your current `AppView.Initialize()` creates `DeviceResources` and `HolographicTemplateAppMain`. Initialise the logger before either of these so that startup failures are recorded.

In `AppView.cs`, add:

```csharp
using HololensHermes.Services;
```

Then update `Initialize()`:

```csharp
public void Initialize(CoreApplicationView applicationView)
{
    AppLogger.Initialize();

    AppLogger.Info("Lifecycle", "AppView.Initialize started");

    applicationView.Activated += this.OnViewActivated;

    CoreApplication.Suspending += this.OnSuspending;
    CoreApplication.Resuming += this.OnResuming;

    deviceResources = new DeviceResources();

    AppLogger.Info("Lifecycle", "DeviceResources created");

    main = new HolographicTemplateAppMain(deviceResources);

    AppLogger.Info("Lifecycle", "Main application object created");
}
```

This gives you a chronological record of startup, including whether the main Direct3D application object was successfully created.

### 5\. Log application lifecycle events

Your `AppView.cs` already has handlers for suspension, resuming and window activation. These are useful places to capture issues that happen only after leaving the app running for a while.

Add logs to the existing handlers.

Activation:

```csharp
private void OnViewActivated(
    CoreApplicationView sender,
    IActivatedEventArgs args)
{
    AppLogger.Info("Lifecycle", "Application activated");
    sender.CoreWindow.Activate();
}
```

Suspension:

Inside `OnSuspending()`, log before starting the asynchronous work:

```csharp
private void OnSuspending(
    object sender,
    SuspendingEventArgs args)
{
    AppLogger.Info("Lifecycle", "Application suspending");

    var deferral = args.SuspendingOperation.GetDeferral();

    Task.Run(() =>
    {
        try
        {
            deviceResources.Trim();

            if (main != null)
                main.SaveAppState();

            AppLogger.Info("Lifecycle", "Suspension state saved");
        }
        catch (Exception ex)
        {
            AppLogger.Error(
                "Lifecycle", "Failed while suspending", ex);
        }
        finally
        {
            deferral.Complete();
        }
    });
}
```

Resuming:

```csharp
private void OnResuming(object sender, object args)
{
    AppLogger.Info("Lifecycle", "Application resuming");

    if (main != null)
        main.LoadAppState();
}
```

One detail: the existing suspension handler has a short UWP suspension deadline. Keep this logging lightweight and avoid introducing a long-running log flush or network operation there.

### 6\. Capture unhandled exceptions

Logging errors inside individual methods is useful, but you also need a last-resort mechanism for exceptions that escape normal error handling.

In `AppView.Initialize()`, after `AppLogger.Initialize()`, register:

```csharp
AppDomain.CurrentDomain.UnhandledException +=
    (sender, args) =>
    {
        Exception ex = args.ExceptionObject as Exception;

        AppLogger.Critical(
            "UnhandledException",
            "An unhandled application exception occurred. " +
            "IsTerminating=" + args.IsTerminating,
            ex);
    };

TaskScheduler.UnobservedTaskException +=
    (sender, args) =>
    {
        AppLogger.Error(
            "UnobservedTaskException",
            "An unobserved task exception occurred",
            args.Exception);

        args.SetObserved();
    };
```

Do not rely exclusively on these handlers: some native crashes, access violations, device-driver failures and process termination scenarios cannot be recovered by managed exception handlers. Explicit logging at the point where operations happen is still essential.

### 7\. Instrument Telegram and TDLib

This is where I would spend most of the logging effort initially, because Telegram is one of the least-tested parts of the application on actual HoloLens hardware.

Add `using HololensHermes.Services;` to the relevant service files.

### A. `TdLibClient.cs`

Log the creation and disposal of the native TDLib client.

Example:

```csharp
AppLogger.Info("TDLib", "Creating TDLib client");

// After successful creation:
AppLogger.Info("TDLib", "TDLib client created successfully");
```

When processing incoming updates, log the update type, not its contents:

```csharp
AppLogger.Info(
    "TDLib",
    "Received update: " + update.GetType().Name);
```

For errors:

```csharp
AppLogger.Error(
    "TDLib",
    "TDLib operation failed",
    ex);
```

Important events to capture:

* Native client created.

* TDLib parameters accepted.

* Database initialisation completed.

* Authorization state changed.

* Update received.

* TDLib request failed.

* Client closed or disposed.

### B. `TelegramAuthorization.cs`

Log every authorization state transition.

For example:

```csharp
AppLogger.Info(
    "TelegramAuth",
    "Authorization state: " + state.GetType().Name);
```

Log the QR login request:

```csharp
AppLogger.Info(
    "TelegramAuth",
    "QR authentication requested");
```

Log the successful QR confirmation:

```csharp
AppLogger.Info(
    "TelegramAuth",
    "QR login confirmed; waiting for authorization completion");
```

Log phone, verification code and password submission as events, but never log the values themselves.

### C. `TelegramConversationController.cs`

Log the user's actions and the results:

```csharp
AppLogger.Info("TelegramUI", "Login method selected: QR");
```

```csharp
AppLogger.Info("TelegramUI", "Chat list refresh started");
```

```csharp
AppLogger.Info("TelegramUI", "Chat opened successfully");
```

```csharp
AppLogger.Info("TelegramUI", "Message send requested");
```

For asynchronous operations, log both start and completion, including failures.

For example:

```csharp
AppLogger.Info("Telegram", "Loading chat history");

try
{
    // Existing chat history loading code.
    AppLogger.Info("Telegram", "Chat history loaded");
}
catch (Exception ex)
{
    AppLogger.Error(
        "Telegram",
        "Failed to load chat history",
        ex);

    throw;
}
```

Do not duplicate the existing operation. Wrap its actual implementation in the logging statements.

### 8\. Instrument hologram and Direct3D operations

The next important category is the HoloLens-specific functionality.

I would add logs to these classes:

| File                                 | What to log                                                |
| ------------------------------------ | ---------------------------------------------------------- |
| BasicHologramMain.cs                 | Main initialisation, scene setup, resource failures        |
| Common/DeviceResources.cs            | Device creation, device loss, resource recreation          |
| Content/HologramModelRenderer.cs     | Model loading, vertex/index counts, rendering setup        |
| Content/ConversationPanelRenderer.cs | Panel initialisation, texture creation, rendering failures |
| Services/HologramPackageReader.cs    | ZIP validation, GLB parsing, checksum failures             |
| Services/SpatialMappingService.cs    | Spatial mapping start/stop and errors                      |
| Services/MediaCaptureService.cs      | Camera and microphone initialisation and capture errors    |

For example, in `HologramPackageReader.cs`:

```csharp
AppLogger.Info(
    "Hologram",
    "Starting hologram package validation");
```

After successful validation:

```csharp
AppLogger.Info(
    "Hologram",
    "Package validated successfully");
```

After parsing the GLB:

```csharp
AppLogger.Info(
    "Hologram",
    "GLB parsed. Vertices=" + vertexCount +
    "; Indices=" + indexCount);
```

For failures, log the exception and the validation stage.

Do not log every frame. A single error during rendering is useful; thousands of repeated frame messages will make the log unusable.

### 9\. Add a diagnostic marker for test sessions

I strongly recommend adding a way to identify individual test sessions.

At application startup, generate a session identifier:

```csharp
private static readonly string SessionId =
    Guid.NewGuid().ToString("N").Substring(0, 8);
```

Then add it to the log prefix in `AppLogger`.

For example:

```text
2026-12-13T13:20:10.123Z [INFO] [Startup] [Session: a12bc345] App started
```

This makes it easier to distinguish between different runs when you have multiple logs from the same day.

Also add a simple startup diagnostic:

```csharp
AppLogger.Info("Startup", "================================");
AppLogger.Info("Startup", "HoloLensHermes session started");
AppLogger.Info("Startup", "Session ID: " + SessionId);
AppLogger.Info("Startup", "================================");
```

I would also log the app version, OS version and build configuration if available.

### 10\. Retrieve logs from HoloLens 1

![Using the Windows Device Portal - Mixed Reality | Microsoft Learn](https://images.openai.com/static-rsc-4/auTN5eJQR1HljF_zTYNurs3gNgeOdnscjCkwnAhzGeLsWC-rpSwck3mTZGe3bpRHbPLc2-omZ_WbPQcNo4NuZ8o7EtAMrUIrc3VrP61P8U_2mI0MDIzDYebWUxnoykpBrcalF7ZcEQhTKp7nVcVS1nM5bM3Q5ryn0G8Gfy2iDrdzjjNXHh9_vnDPgeEqrrGS?purpose=fullsize)

![Using the Windows Device Portal - Mixed Reality | Microsoft Learn](https://images.openai.com/static-rsc-4/y8rnXviEu5hlCtLTPQp-dnQw0wCJAscULT6zu2ByP-NvmToq9oXYyZ-UVch0RPxewdw4OH7SICtWTEbO8co4NsavlL_EDVgtbbak4LLrA_tQ3YtGUQK41md5dOjVjTS_v6Bo3PsvGmhOu-7F_weGbzz12YJ8GoPQl2v4GDyY2ae9Vq74j4y5xD0IHSAHaWeq?purpose=fullsize)

![Übersicht über das Windows Device Portal - UWP applications | Microsoft Learn](https://images.openai.com/static-rsc-4/KxY1vlLGTNZYRdH0NbzDerZ9FjXFEZ8C-61NEKbNAw-bc9gqbojmNxo2_dzhUG5M7A1axufjSTkdfPuWloLLdaOEkj9e9P7aziqWWkeTFclqstdi12blo0nIW0A9OqhzKvEmEccBrlauUneDTEjACbyQgroC_vQpYO-xcH2yLYr5HYa9rL5rd9DZCjPRJ7vS?purpose=fullsize)

![Using the Windows Device Portal - Mixed Reality | Microsoft Learn](https://images.openai.com/static-rsc-4/F5c7cQmSBqgCIWWZYEYLTKnu-81_v8jvQJniwtn1SlmQ5tyG3Bbk6mOPasJ2b-HouR5Aq_2L2Ps7OZEdVolitMtGnpLDaTXEOXLUHCG4E1a8JwcC1OcLrFG7SE9nxcQKq_ZKKIaTpUGFBfQoE7cZ3mNUwDAOGE1tMgp4BtQjhb5QMpaMITOo1cOeGjQZssX3?purpose=fullsize)

Microsoft's Device Portal supports downloading files from the local storage folders of applications deployed to HoloLens. It also has a dedicated App Crash Dumps page. Microsoft Learn +1

Once the application is deployed:

* Start HoloLens.

* Connect your PC to the Windows Device Portal.

* Open the Device Portal in your browser.

* Navigate to File Explorer.

* Locate the application's local storage folder.

* Open `LocalCache` (or `LocalState` if you retain the original storage choice).

* Open `Logs`.

* Download the relevant `.log` file.

I recommend using `ApplicationData.Current.LocalCacheFolder` instead of `LocalFolder` for the final logging implementation. Logs are diagnostic data rather than user data, and Microsoft specifically identifies LocalCacheFolder as suitable for cached files and logs. Microsoft Learn +1

To make this change in the logger, replace:

```csharp
ApplicationData.Current.LocalFolder.Path
```

with:

```csharp
ApplicationData.Current.LocalCacheFolder.Path
```

You can also enable application crash dumps in Device Portal:

* Open App Crash Dumps.

* Enable crash dumps for HoloLensHermes.

* Reproduce the crash.

* Return to App Crash Dumps.

* Download the generated dump for inspection in Visual Studio.

This is especially useful for crashes that do not produce a managed exception log. Microsoft Learn +1

### 11\. Protect sensitive information

This is particularly important because the app logs into your personal Telegram account.

Never log:

* Telegram API hash.

* Telegram authentication codes.

* Two-step verification password.

* QR login URLs or tokens.

* Telegram database encryption key.

* Session credentials.

* Message contents.

* Photo or voice message contents.

* Full phone numbers.

Instead, log event types, result codes, exception details and timing.

For example:

```text
[INFO] [TelegramAuth] Authorization state: WaitCode
[INFO] [TelegramAuth] Authentication code submitted
[INFO] [TelegramAuth] Authorization state: Ready
```

This gives us enough information to diagnose the login flow without exposing your Telegram account.

### 12\. Test the logging implementation

I would implement and test logging in stages rather than modifying every service simultaneously.

HoloLens logging acceptance tests

0/8 completed

Startup

Start the app and verify that a log file is created.

Lifecycle

Close, suspend and resume the app; verify lifecycle events.

Telegram login

Test phone login and QR login, including cancellation.

Telegram errors

Test an invalid login code and a failed chat load.

Media

Test photo and voice capture.

Holograms

Send a valid GLB ZIP and an invalid package.

Crash diagnostics

Enable crash dumps and verify that Device Portal can retrieve them.

Persistence

Restart the app and verify that previous log files remain available.

### 13\. What I would ask Copilot to implement

I would do the implementation in one focused PR, with the following instructions.

# Task: Implement persistent diagnostic logging for HoloLensHermes

Repository: `turbolego/HololensHermes`

## Objective

Implement a lightweight, persistent diagnostic logging system for the HoloLens 1 UWP application. Logs must be written to the device so that they can be retrieved through Windows Device Portal after reproducing an issue.

Target:
- HoloLens 1
- UWP
- x86
- Existing .NET Native Release build
- Existing TDLib integration
- Existing Direct3D/SharpDX rendering architecture

Do not migrate the application to another framework or introduce a dependency on Serilog, NLog, or modern .NET logging packages.

## 1. Create AppLogger

Add `Services/AppLogger.cs`.

Requirements:
- Write UTF-8 plain-text logs.
- Store logs in `ApplicationData.Current.LocalCacheFolder/Logs`.
- Include UTC timestamps with millisecond precision.
- Include severity and component/category.
- Include an application session ID.
- Support Info, Warning, Error and Critical.
- Include full exception details when supplied.
- Make writes thread-safe.
- Ensure logging failures never crash the application.
- Rotate logs daily.
- Limit individual log files to approximately 5 MB.
- Retain approximately seven days of logs.
- Write to Debug output as well as persistent storage.
- Do not log every rendering frame.
- Avoid APIs unavailable to the existing UWP/.NET Native target.

## 2. Initialise logging early

Modify `AppView.cs` so logging is initialised before creating DeviceResources or the main application object.

Log:
- Application startup.
- Main application initialisation.
- Window activation.
- Suspension.
- Resumption.
- Shutdown/disposal where possible.

## 3. Capture unhandled errors

Register appropriate exception handlers supported by the existing UWP application model.

Capture:
- AppDomain unhandled exceptions.
- Unobserved task exceptions.
- Exceptions in the main application loop where appropriate.

Do not assume all native crashes can be caught by managed handlers.

## 4. Instrument Telegram

Add diagnostic events to:
- `TdLibClient.cs`
- `TelegramAuthorization.cs`
- `TelegramConversationController.cs`
- `TelegramChatsLoader.cs`

Capture:
- TDLib client creation/disposal.
- Authorization state transitions.
- Phone login and QR login transitions.
- QR cancellation.
- Chat-list refresh.
- Chat opening.
- Message send start/completion/failure.
- Media download and upload failures.

Never log API hashes, phone numbers, authentication codes, passwords, QR links/tokens, database keys, session credentials, or message/media contents.

## 5. Instrument HoloLens operations

Add diagnostic events to:
- `BasicHologramMain.cs`
- `Common/DeviceResources.cs`
- `Content/HologramModelRenderer.cs`
- `Content/ConversationPanelRenderer.cs`
- `Services/HologramPackageReader.cs`
- `Services/MediaCaptureService.cs`
- `Services/SpatialMappingService.cs`

Capture initialisation, resource creation, device loss/recovery, package validation, parsing results and exceptions.

Do not add logging inside high-frequency rendering loops.

## 6. Diagnostics and retrieval

Document:
- The exact app storage location.
- How to retrieve log files through Windows Device Portal File Explorer.
- How to enable and retrieve application crash dumps.
- How to identify a session in the log.

## 7. Tests

Add tests for:
- Timestamp and log format.
- Session identifier.
- Concurrent writes.
- Exception formatting.
- Daily rotation.
- Retention cleanup.
- Logging failure not crashing the caller.

Adapt tests to the existing test framework and keep the UWP-specific storage implementation testable through an appropriate abstraction.

## 8. Build and validation

Run:
- Existing cross-platform tests.
- Windows UWP Debug x86 build.
- Windows UWP Release x86/.NET Native build.

Do not claim HoloLens hardware validation unless it has actually been performed.

## Deliverables

- New `Services/AppLogger.cs`.
- Required `.csproj` changes.
- Instrumentation in the existing services.
- Tests.
- README documentation for retrieving logs.
- Summary of modified files, build results and remaining hardware tests.

Keep the PR focused on diagnostics. Do not refactor unrelated application code.

### My recommended implementation order

I would make the first PR smaller than the full Copilot task:

* Implement `AppLogger` and persistent storage.

* Initialise it in `AppView.Initialize()`.

* Add lifecycle and unhandled exception logging.

* Add TDLib and Telegram authentication logging.

* Build and deploy to HoloLens 1.

* Verify that you can retrieve the logfile from Device Portal.

Only after that works would I add the more extensive Direct3D, media and hologram instrumentation.

The key milestone: you should be able to reproduce a failed Telegram QR login on the headset, download the log from Device Portal, and see the complete sequence of TDLib authorization states and errors without needing Visual Studio attached to the HoloLens.

For a later iteration, we can also add an in-app diagnostic export command that packages the log files into a ZIP, making it even easier to send a complete diagnostic report for analysis.
