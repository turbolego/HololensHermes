### HololensHermes: Add optional Telegram QR-code login

I recommend extending the existing direct TDLib authentication in HololensHermes to support two alternative login methods:

* QR-code login (recommended): Display a Telegram QR code in the HoloLens application. The user opens Windows Device Portal on their computer, views the HoloLens live screen, and scans the QR code using their already-authenticated Telegram mobile application.

* Phone-number login (fallback): Enter the phone number and verification code using the existing HoloLens keyboard interface.

Both methods authenticate the same personal Telegram account and use the existing TDLib session.

Keep phone-number authentication as the default fallback, but make QR login the most convenient option when a computer is available.

### 1\. The intended user experience

The workflow should look like this:

HoloLens Telegram authentication

### Connect Telegram

Select how you want to authenticate.

Option 1: Scan QR code

Recommended

![Can Telegram Be Hacked? | Certo Software](https://images.openai.com/static-rsc-4/lOigYbV4mB00QNHlZa1P1MU4U0jYvK-3XTK1jT8bhowPZgGC2gNEzQR_5Fbp76zqNLA4kjVNsPfZZ5qX7Q7Rah4M_EU3r8yrN8NT_HA5PUmp7F_9l2WbAq5T8StWJ6iKZ4CIfKLoYn2gyZrBCO45836m6ns2ypZhbcVGrTGo0QfWp2Kxqm6XBVUKhMVum_JI?purpose=fullsize)

* Open Telegram on your phone.

* Select Settings → Devices → Link Desktop Device.

* Open Windows Device Portal on your computer.

* Display the HoloLens live stream.

* Scan the QR code displayed by HoloLensHermes.

    Your existing Telegram session authorizes the HoloLens application.

Option 2: Phone number

* Enter your international phone number.

* Receive a Telegram verification code.

* Enter the code using the HoloLens keyboard.

* Enter your two-step-verification password if requested.

The QR approach is particularly useful because you don't need to type long credentials or verification codes using the HoloLens keyboard.

### 2\. How QR authentication works in TDLib

Telegram already supports this natively.

The relevant TDLib API methods and authorization states are:

| TDLib API                                     | Purpose                         |
| --------------------------------------------- | ------------------------------- |
| requestQrCodeAuthentication                   | Request QR authentication       |
| authorizationStateWaitOtherDeviceConfirmation | Wait for another device to scan |
| authorizationStateReady                       | Authentication completed        |
| authorizationStateWaitPassword                | Request 2FA password if needed  |

The QR authorization state provides a `link` property containing a `tg://login?token=...` URL.

This URL must be encoded as a QR code. It is not itself an image. Telegram +1

Official documentation:

* [Telegram QR Login Protocol](https://core.telegram.org/api/qr-login?utm_source=chatgpt.com)

* [TDLib RequestQrCodeAuthentication](https://core.telegram.org/tdlib/docs/classtd_1_1td__api_1_1request_qr_code_authentication.html?utm_source=chatgpt.com)

* [AuthorizationStateWaitOtherDeviceConfirmation](https://core.telegram.org/tdlib/docs/classtd_1_1td__api_1_1authorization_state_wait_other_device_confirmation.html?utm_source=chatgpt.com)

The important detail is that TDLib handles token generation, expiration, refresh and authorization confirmation. Your application only needs to display the latest QR code and process the resulting authorization state.

### 3\. Changes to the existing HololensHermes architecture

I would retain the current service structure and introduce QR support into the existing authorization classes.

| File                              | Changes                                                                |
| --------------------------------- | ---------------------------------------------------------------------- |
| TelegramAuthorization.cs          | Add QR authentication request and QR authorization state handling      |
| TelegramConversationController.cs | Add QR login choice, QR mode and phone fallback                        |
| ConversationPanelRenderer.cs      | Render a large QR code in the holographic panel                        |
| TdLibClient.cs                    | Preserve existing update handling; forward authorization state updates |
| TelegramApiCredentials.cs         | No changes                                                             |
| TelegramApiCredentialsStore.cs    | No changes                                                             |
| TelegramDatabaseKeyStore.cs       | No changes                                                             |
| TelegramService.cs                | No changes; retain legacy relay separately                             |

Your existing implementation already handles phone-number authentication, verification codes, 2FA and persistent sessions. We should extend it rather than replace it. GitHub +1

The resulting architecture:

TelegramConversationController

Login method selection and holographic interface

TelegramAuthorization

Shared TDLib authorization state machine

QR login

Request QR → Display link → Wait for scan

Phone login

Phone → Code → Optional password

AuthorizationStateReady

Existing chat loading and conversation functionality

### 4\. Extend TelegramAuthorization.cs

Your current implementation has these authorization stages:

```csharp
internal enum TelegramAuthorizationStage
{
    Starting,
    WaitingForPhoneNumber,
    WaitingForCode,
    WaitingForPassword,
    Ready,
    Closing,
    Closed,
    Unsupported
}
```

Add a QR stage and expose the QR URL:

```csharp
internal enum TelegramAuthorizationStage
{
    Starting,
    WaitingForPhoneNumber,
    WaitingForCode,
    WaitingForPassword,
    WaitingForQrConfirmation,
    Ready,
    Closing,
    Closed,
    Unsupported
}

internal sealed class TelegramAuthorizationState
{
    public TelegramAuthorizationStage Stage { get; set; }

    public string QrLink { get; set; }
}
```

### Add the QR request method

Inside `TelegramAuthorization`:

```csharp
public Task<TdApi.BaseObject> RequestQrCodeAsync()
{
    if (stage != TelegramAuthorizationStage.WaitingForPhoneNumber)
        throw new InvalidOperationException(
            "Telegram is not waiting for an authentication method.");

    return client.SendAsync(
        new TdApi.RequestQrCodeAuthentication()
    );
}
```

This uses TDLib's native QR authentication function.

### Handle the QR authorization state

Inside your existing `ApplyAsync()` method, add this condition:

```csharp
else if (state is TdApi.AuthorizationStateWaitOtherDeviceConfirmation qr)
{
    stage = TelegramAuthorizationStage.WaitingForQrConfirmation;

    return new TelegramAuthorizationState
    {
        Stage = stage,
        QrLink = qr.Link
    };
}
```

The QR state can be updated repeatedly because Telegram refreshes the login link. Your application should always render the newest link rather than retaining the original QR code.

Also preserve the existing handling for:

* `AuthorizationStateWaitPhoneNumber`

* `AuthorizationStateWaitCode`

* `AuthorizationStateWaitPassword`

* `AuthorizationStateReady`

The QR feature should not change how those states work.

### 5\. Add the login choice to TelegramConversationController.cs

Currently, your controller transitions directly to `Mode.PhoneNumber` when TDLib reports `WaitingForPhoneNumber`.

Instead, introduce two modes:

```csharp
Mode.LoginMethod
Mode.QrLogin
```

The flow becomes:

```text
WaitingForPhoneNumber
        |
        v
     LoginMethod
        |
        +------ QR selected ------> RequestQrCodeAsync()
        |                                  |
        |                                  v
        |                         WaitingForQrConfirmation
        |                                  |
        |                                  v
        |                           Display QR code
        |                                  |
        |                                  v
        |                          Scan using Telegram
        |                                  |
        |                                  v
        |                              Ready
        |
        +------ Phone selected ---> PhoneNumber
                                           |
                                           v
                                         Code
                                           |
                                           v
                                       Password
                                           |
                                           v
                                         Ready
```

### Update ApplyAuthorization()

Replace the current `WaitingForPhoneNumber` handling with:

```csharp
if (result.Stage == TelegramAuthorizationStage.WaitingForPhoneNumber)
{
    input.Clear();

    SetMode(Mode.LoginMethod);

    show(
        "Connect Telegram\n\n" +
        "1. Scan QR code using your Telegram phone app.\n" +
        "2. Log in using phone number and verification code.\n\n" +
        "Enter 1 or 2:"
    );
}
else if (result.Stage == TelegramAuthorizationStage.WaitingForQrConfirmation)
{
    input.Clear();

    SetMode(Mode.QrLogin);

    ShowTelegramQrCode(result.QrLink);
}
```

Add a QR selection handler to your existing `AcceptInput()` method:

```csharp
else if (mode == Mode.LoginMethod)
{
    string selection = input.ToString().Trim();
    input.Clear();

    if (selection == "1")
    {
        StartOperation(async () =>
        {
            processingAuthorization = true;

            try
            {
                await authorization.RequestQrCodeAsync();

                if (!disposed)
                    show("Requesting Telegram QR code...");
            }
            finally
            {
                processingAuthorization = false;
            }
        }, Mode.LoginMethod);
    }
    else if (selection == "2")
    {
        SetMode(Mode.PhoneNumber);
        ShowInput();
    }
    else
    {
        show("Enter 1 for QR login or 2 for phone login.");
    }
}
```

The existing phone-number and code handlers can remain unchanged.

### Important: update the QR display on every authorization update

When Telegram sends another `AuthorizationStateWaitOtherDeviceConfirmation` update, call `ShowTelegramQrCode()` again with its new link.

Do not treat QR authentication as a single static image. The link has a short lifetime, normally around 30 seconds, and TDLib handles expiration and refresh. Telegram +1

### 6\. Generate and display the QR code

For the QR image, I recommend evaluating `QRCoder` for compatibility with your existing UWP x86 application.

Repository:

[QRCoder GitHub](https://github.com/codebude/QRCoder?utm_source=chatgpt.com)

The required functionality is:

* Accept the latest `tg://login?token=...` link.

* Generate a high-resolution black-and-white QR image.

* Convert it into an image format usable by the existing UWP renderer.

* Display it in `ConversationPanelRenderer`.

The renderer should show:

Connect your Telegram account

![QR-код: что это такое, как его создать и использовать — Веб-Центр, блог](https://images.openai.com/static-rsc-4/0rzzju-07Jwo_Tw_GbcZ7cd0trJZJvH-dABX15n86oY8jZkZYItHTdZwDiYLfw5s8tar8RRYs1e-8s2ErC1KBiHsrDOMKzP83XNd2ihTusgFzChqXlj8JyCKkaeuBXHfP4EvOIOHGe2tAHxlh9ABcExI1qLcug2DGN4iGN53EOVuRSTKCAnjCRSi-K2jcmy0?purpose=fullsize)

Scan using Telegram on your phone

Telegram → Settings → Devices → Link Desktop Device

Waiting for confirmation

QR code illustration only; the actual code must be generated from TDLib's current authorization link.

For HoloLens, I recommend:

* At least 300 × 300 pixels for the QR image.

* Black modules on a pure white background.

* No transparency.

* No holographic effects or animations over the QR.

* A quiet zone around all four edges.

* A flat, front-facing panel.

Avoid rendering the QR code on a floating surface with perspective distortion. It should look like a normal desktop login QR code.

A practical implementation is to generate a `WriteableBitmap` or PNG-backed image and pass it to the renderer. Verify the selected QR library's UWP compatibility before adding it to the project.

### 7\. Use Windows Device Portal to scan the QR code

This is the key part of your proposed workflow.

Microsoft supports real-time HoloLens screen sharing through Windows Device Portal. It requires Developer Mode. Microsoft Learn +1

![HoloLens 2: Live Streaming WorkLink through Windows Device Portal – Scope AR](https://images.openai.com/static-rsc-4/Ay1Giq1P3snylYFXdXj9ls0vr4fODwSJy--dA_EDpL66Q9kSYSGNyceo1g3bjzxzifouNvG__feeJJHj82CyrN_EyRClgt_ZAQIi9n4lPEYohDgGc3Q5eyudC2BfaUgvB3XGtV17u5pEwG2EWVXVix5JdZUFKjeSHwjc-A7_224oqiu1j7IgQvAnLfXBqmf8?purpose=fullsize)

### Step-by-step

On HoloLens 1:

* Enable Developer Mode.

* Enable Device Portal.

* Launch HololensHermes.

* Select Telegram QR login.

* Wait for the QR code to appear.

On your computer:

* Connect to the same network as HoloLens.

* Open a browser.

* Navigate to your HoloLens Device Portal address:

```text
https://YOUR-HOLOLENS-IP
```

* Authenticate using your Device Portal credentials.

* Open the live preview / Mixed Reality Capture page.

* Display the HoloLens application view.

* Make sure the Telegram QR code is visible and sufficiently large.

On your phone:

* Open Telegram.

* Navigate to Settings → Devices.

* Select Link Desktop Device.

* Scan the QR code shown on your computer screen.

* Approve the login.

Telegram should then authorize the HoloLens client.

No typing required

You only need to enter the API ID and API Hash during the initial application setup. The QR login handles account authorization.

One important hardware consideration: Windows Device Portal's live preview is based on mixed-reality capture. Verify that the actual QR holographic panel appears in the stream and remains sharp enough to scan. HoloLens 1 has camera and capture limitations, so this must be tested on the physical device rather than assumed. Microsoft Learn +1

If the live preview cannot capture the QR panel, the phone-number login remains available.

### 8\. Handle QR expiration and cancellation

This is particularly important for a HoloLens application because the user might take some time opening Device Portal and Telegram.

Implement these behaviours:

| Event                  | Expected behaviour                  |
| ---------------------- | ----------------------------------- |
| Initial QR request     | Display QR code                     |
| QR link refreshed      | Replace displayed QR immediately    |
| QR expired             | Display the new QR                  |
| User scans QR          | Wait for authorization confirmation |
| Authorization succeeds | Load Telegram chats                 |
| User cancels           | Return to login method selection    |
| QR fails               | Show error and offer phone login    |
| 2FA required           | Display existing password prompt    |

TDLib automatically handles QR token refresh and the underlying login-token exchange. Your controller should handle the state changes.

For cancellation, don't simply change the UI while leaving an active QR authorization request running. Coordinate cancellation with TDLib and, if necessary, close and recreate the authorization client before starting another method. This avoids conflicting authentication requests.

### 9\. Security considerations

The QR code contains a temporary login authorization token.

Treat it as a credential.

* Never write the QR URL or token to diagnostic logs.

* Never save QR images to persistent storage.

* Never send the QR image through Telegram or Hermes.

* Replace the image whenever TDLib provides a new link.

* Remove the QR image after authentication succeeds.

* Keep the existing `PasswordVault` storage for API credentials and database encryption keys.

The QR code should only be displayed to the person who intends to authorize the HoloLens client.

### 10\. Updated development priorities

I would organize the implementation as follows:

### HololensHermes QR authentication roadmap

* Extend TelegramAuthorization.cs

    First priority

    * Add `WaitingForQrConfirmation`.

    * Add `RequestQrCodeAsync()`.

    * Handle `AuthorizationStateWaitOtherDeviceConfirmation`.

    * Expose the latest QR link.

* Extend TelegramConversationController.cs

    * Add `LoginMethod`.

    * Add `QrLogin`.

    * Implement QR/phone selection.

    * Process QR refresh updates.

    * Handle successful authentication.

* Implement QR image generation

    * Evaluate QRCoder.

    * Generate high-resolution QR images.

    * Convert to UWP-compatible bitmap.

* Extend ConversationPanelRenderer.cs

    * Add QR image rendering.

    * Display scanning instructions.

    * Add expiration/refresh status.

    * Add cancel and phone-login fallback.

* Test Windows Device Portal

    * Verify QR visibility in live preview.

    * Verify scan reliability.

    * Test QR refresh.

    * Test successful authorization.

* Test the existing Telegram functionality

    * Load chats.

    * Open Hermes bot conversation.

    * Send and receive messages.

    * Receive ZIP attachments and render GLB holograms.

### 11\. Final target architecture

The resulting application will support both authentication methods without requiring another Telegram implementation.

### HololensHermes

Direct Telegram client · HoloLens 1

Telegram application credentials

API ID + API Hash

Choose authentication method

QR login

Device Portal → PC screen → Telegram mobile scan

Phone login

Phone number → Code → Optional 2FA

Telegram account authenticated

Existing HololensHermes functionality

Telegram messaging

Speech input and output

Photo and voice messages

ZIP/GLB hologram transfer

My recommendation: Make QR login the prominent first choice, phone-number login the fallback, and preserve the existing authenticated TDLib session between application launches. This provides a much more convenient first-run experience while keeping the HoloLens application independent of the Hermes gateway.

The key acceptance test should be: Can I put on HoloLens 1, open Device Portal on my PC, display the QR code from HololensHermes, scan it using Telegram on my phone, and reach my existing Hermes conversation without typing a phone number or verification code?

That is the end-to-end behaviour I'd target.

"""
old version:
"""
# **Build a simple Telegram client in C# using TDLib**

We'll create a Windows 11 console application using C# and TDLib that authenticates with your own Telegram application credentials and your personal Telegram account.

Target: .NET 8 + C# + TDLib

**The finished application will support:**

- Login using Telegram API ID and API Hash.
- Phone number authentication.
- Entering the verification code received from Telegram.
- Optional two-step-verification password.
- Persistent login (no need to log in every time).
- Listing Telegram chats.
- Reading recent messages.
- Sending text messages.

We'll use the strongly typed C# TDLib API rather than manually constructing JSON requests.

## **1. Obtain your Telegram API credentials**

Open:

[Telegram API development portal](https://my.telegram.org?utm_source=chatgpt.com)

1. Log in with your Telegram phone number.
2. Select **API development tools**.
3. Create an application.

Suggested information:

| Field       | Value                    |
| ----------- | ------------------------ |
| App title   | Simple Telegram Client   |
| Short name  | simpletelegramclient     |
| Platform    | Desktop                  |
| Description | Personal C# TDLib client |

Telegram will generate:

- `api_id`: Integer identifying your application.
- `api_hash`: String identifying your application.

Keep these credentials private.

Official instructions: [Obtaining your Telegram API ID and Hash](https://core.telegram.org/api/obtaining_api_id?utm_source=chatgpt.com).

## **2. Create the C# project**

Open PowerShell:

```
mkdir C:\projects\SimpleTelegramClient
cd C:\projects\SimpleTelegramClient

dotnet new console -f net8.0
```

Check that .NET 8 is installed:

```
dotnet --version
```

## **3. Install TDLib**

We'll use the `TDLib` C# bindings maintained in the `egramtel/tdsharp` repository.

The latest package version available at the time of writing is 1.8.71.

Install the C# bindings and Windows x64 native library:

```
dotnet add package TDLib --version 1.8.71

dotnet add package tdlib.native.win-x64 --version 1.8.71
```

The packages provide:

| Package              | Purpose                       |
| -------------------- | ----------------------------- |
| TDLib                | Strongly typed C# API         |
| tdlib.native.win-x64 | Native TDLib Windows binaries |

The native library requires Microsoft Visual C++ Redistributable 2019 or newer.&#x20;

[image](https://www.google.com/s2/favicons?domain=https://www.nuget.org\&sz=32)

TDLib 1.8.71+1



References:

- [TDLib on NuGet](https://www.nuget.org/packages/TDLib/1.8.71?utm_source=chatgpt.com)
- [TDLib native Windows x64](https://www.nuget.org/packages/tdlib.native.win-x64/1.8.71?utm_source=chatgpt.com)
- [TDSharp GitHub repository](https://github.com/egramtel/tdsharp?utm_source=chatgpt.com)

## **4. Configure your credentials**

Use environment variables rather than hardcoding your credentials.

```
$env:TELEGRAM_API_ID = "YOUR_API_ID"
$env:TELEGRAM_API_HASH = "YOUR_API_HASH"
```

These variables are available to programs launched from this PowerShell session.

The phone number and verification code will be entered interactively by the application.

## **5. Implement authentication**

TDLib uses an authorization-state machine.

Your C# client receives `UpdateAuthorizationState` events and responds to the current state.

The initial authentication sequence is:

1. **Initialize TDLib**

   Supply API ID, API Hash and database directory.
2. **Enter phone number**

   Example: `+4712345678`
3. **Enter verification code**

   Enter the code received through Telegram.
4. **Two-step verification**

   Enter your Telegram password if requested.
5. Authenticated

   TDLib transitions to `authorizationStateReady`.

Telegram's official documentation: [TDLib Getting Started](https://core.telegram.org/tdlib/getting-started?utm_source=chatgpt.com).&#x20;

[image](https://www.google.com/s2/favicons?domain=https://core.telegram.org\&sz=32)

Telegram+1



## **6. Create the complete Telegram client**

Replace `Program.cs` with the following code.

This implementation uses `TdClient`, not the lower-level JSON interface.

```

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Channels;
using System.Threading.Tasks;
using TdLib;
using TdLib.Bindings;

internal static class Program
{
    private static async Task Main()
    {
        // Load Telegram application credentials.
        string apiIdText =
            Environment.GetEnvironmentVariable("TELEGRAM_API_ID")
            ?? throw new Exception("Missing TELEGRAM_API_ID");

        string apiHash =
            Environment.GetEnvironmentVariable("TELEGRAM_API_HASH")
            ?? throw new Exception("Missing TELEGRAM_API_HASH");

        if (!int.TryParse(apiIdText, out int apiId))
            throw new Exception("Invalid TELEGRAM_API_ID");

        // Persistent TDLib database.
        string databaseDirectory = Path.Combine(
            Environment.GetFolderPath(
                Environment.SpecialFolder.LocalApplicationData),
            "SimpleTelegramClient",
            "tdlib"
        );

        Directory.CreateDirectory(databaseDirectory);

        // Create TDLib client.
        using var client = new TdClient();

        client.Bindings.SetLogVerbosityLevel(TdLogLevel.Fatal);

        // Queue authorization updates.
        var authorizationStates =
            Channel.CreateUnbounded<TdApi.AuthorizationState>();

        client.UpdateReceived += (_, update) =>
        {
            if (update is TdApi.Update.UpdateAuthorizationState auth)
            {
                authorizationStates.Writer.TryWrite(
                    auth.AuthorizationState
                );
            }
        };

        Console.WriteLine("Starting Telegram client...");

        // Authenticate with Telegram.
        await AuthenticateAsync(
            client,
            authorizationStates.Reader,
            apiId,
            apiHash,
            databaseDirectory
        );

        // Retrieve current user.
        var me = await client.ExecuteAsync(
            new TdApi.GetMe()
        );

        Console.WriteLine();
        Console.WriteLine("Successfully logged in!");
        Console.WriteLine($"Name: {me.FirstName} {me.LastName}");
        Console.WriteLine($"Telegram ID: {me.Id}");
        Console.WriteLine();

        // Start interactive client.
        await RunChatClientAsync(client);
    }

    private static async Task AuthenticateAsync(
        TdClient client,
        ChannelReader<TdApi.AuthorizationState> states,
        int apiId,
        string apiHash,
        string databaseDirectory)
    {
        while (true)
        {
            var state = await states.ReadAsync();

            switch (state)
            {
                // Initialize TDLib.
                case TdApi.AuthorizationState
                    .AuthorizationStateWaitTdlibParameters:

                    Console.WriteLine("Initializing TDLib...");

                    await client.ExecuteAsync(
                        new TdApi.SetTdlibParameters
                        {
                            ApiId = apiId,
                            ApiHash = apiHash,

                            DeviceModel = "Windows PC",
                            SystemLanguageCode = "en",
                            SystemVersion =
                                Environment.OSVersion.VersionString,
                            ApplicationVersion = "1.0.0",

                            DatabaseDirectory = databaseDirectory,
                            FilesDirectory = databaseDirectory
                        }
                    );

                    break;

                // Open the local TDLib database.
                case TdApi.AuthorizationState
                    .AuthorizationStateWaitEncryptionKey:

                    await client.ExecuteAsync(
                        new TdApi.CheckDatabaseEncryptionKey
                        {
                            EncryptionKey = ""
                        }
                    );

                    break;

                // Request phone number.
                case TdApi.AuthorizationState
                    .AuthorizationStateWaitPhoneNumber:

                    string phone = Prompt(
                        "Enter phone number (+country code): "
                    );

                    await client.ExecuteAsync(
                        new TdApi.SetAuthenticationPhoneNumber
                        {
                            PhoneNumber = phone
                        }
                    );

                    break;

                // Request Telegram verification code.
                case TdApi.AuthorizationState
                    .AuthorizationStateWaitCode:

                    string code = Prompt(
                        "Enter Telegram verification code: "
                    );

                    await client.ExecuteAsync(
                        new TdApi.CheckAuthenticationCode
                        {
                            Code = code
                        }
                    );

                    break;

                // Optional two-step verification.
                case TdApi.AuthorizationState
                    .AuthorizationStateWaitPassword:

                    string password = Prompt(
                        "Enter Telegram two-step verification password: "
                    );

                    await client.ExecuteAsync(
                        new TdApi.CheckAuthenticationPassword
                        {
                            Password = password
                        }
                    );

                    break;

                // Successfully authenticated.
                case TdApi.AuthorizationState
                    .AuthorizationStateReady:

                    Console.WriteLine("Telegram authentication successful!");
                    return;

                case TdApi.AuthorizationState
                    .AuthorizationStateClosed:

                    throw new Exception("TDLib client closed.");

                default:

                    throw new NotSupportedException(
                        $"Unsupported authorization state: {state.GetType().Name}"
                    );
            }
        }
    }

    private static string Prompt(string message)
    {
        Console.Write(message);

        return Console.ReadLine()
            ?? throw new Exception("No input received.");
    }

    // List chats and allow the user to open one.
    private static async Task RunChatClientAsync(TdClient client)
    {
        while (true)
        {
            Console.WriteLine();
            Console.WriteLine("Loading Telegram chats...");

            var chatList = await client.ExecuteAsync(
                new TdApi.GetChats
                {
                    Limit = 30
                }
            );

            var chats = new List<TdApi.Chat>();

            foreach (var chatId in chatList.ChatIds)
            {
                var chat = await client.ExecuteAsync(
                    new TdApi.GetChat
                    {
                        ChatId = chatId
                    }
                );

                chats.Add(chat);
            }

            Console.WriteLine();
            Console.WriteLine("YOUR TELEGRAM CHATS");
            Console.WriteLine("-------------------");

            for (int i = 0; i < chats.Count; i++)
            {
                Console.WriteLine(
                    $"{i + 1}. {chats[i].Title} " +
                    $"({chats[i].UnreadCount} unread)"
                );
            }

            if (chats.Count == 0)
            {
                Console.WriteLine("No chats currently loaded.");
            }

            Console.WriteLine();
            Console.Write("Select chat number or Q to quit: ");

            string? choice = Console.ReadLine();

            if (string.Equals(
                choice,
                "q",
                StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            if (!int.TryParse(choice, out int index) ||
                index < 1 ||
                index > chats.Count)
            {
                Console.WriteLine("Invalid selection.");
                continue;
            }

            await OpenChatAsync(client, chats[index - 1]);
        }
    }

    // Display chat history and send messages.
    private static async Task OpenChatAsync(
        TdClient client,
        TdApi.Chat chat)
    {
        Console.WriteLine();
        Console.WriteLine($"CHAT: {chat.Title}");
        Console.WriteLine("-------------------");

        var history = await client.ExecuteAsync(
            new TdApi.GetChatHistory
            {
                ChatId = chat.Id,
                FromMessageId = 0,
                Offset = 0,
                Limit = 20,
                OnlyLocal = false
            }
        );

        // TDLib returns newest messages first.
        foreach (var message in history.Messages.Reverse())
        {
            string content = message.Content switch
            {
                TdApi.MessageContent.MessageText text =>
                    text.Text.Text,

                _ => $"[{message.Content.GetType().Name}]"
            };

            string sender = message.IsOutgoing ? "You" : "Other";

            string timestamp =
                DateTimeOffset
                    .FromUnixTimeSeconds(message.Date)
                    .ToLocalTime()
                    .ToString("HH:mm");

            Console.WriteLine(
                $"[{timestamp}] {sender}: {content}"
            );
        }

        Console.WriteLine();
        Console.Write("Enter message (empty to return): ");

        string? messageText = Console.ReadLine();

        if (string.IsNullOrWhiteSpace(messageText))
            return;

        await client.ExecuteAsync(
            new TdApi.SendMessage
            {
                ChatId = chat.Id,

                InputMessageContent =
                    new TdApi.InputMessageContent.InputMessageText
                    {
                        Text = new TdApi.FormattedText
                        {
                            Text = messageText
                        }
                    }
            }
        );

        Console.WriteLine("Message sent!");
    }
}

```

The authentication structure follows the current TDSharp C# sample, with a queued authorization-state handler and support for phone login, verification code and two-step verification.&#x20;

[image](https://www.google.com/s2/favicons?domain=https://github.com\&sz=32)

GitHub+2



## **7. Run the application**

In the same PowerShell window where you configured the environment variables:

```
dotnet run
```

**Example first login**

CONSOLE OUTPUT

```
Starting Telegram client...
Initializing TDLib...

Enter phone number (+country code): +4712345678

Enter Telegram verification code: 12345

Telegram authentication successful!

Successfully logged in!
Name: Example User
Telegram ID: 123456789
```

Example only. Use the actual code sent by Telegram.

The verification code may arrive inside another active Telegram session rather than by SMS. The application prompts for it after Telegram requests verification.

On subsequent launches, TDLib will reuse the saved session, so the phone-number login should not be necessary.

## **8. Where Telegram stores its session**

The application uses:

```
%LOCALAPPDATA%\SimpleTelegramClient\tdlib
```

This directory contains TDLib's local database and session data.

**Important:** Protect this directory. Someone who obtains your authenticated session data may be able to access your Telegram account. Do not commit it to Git.

## **9. What the first version supports**

**Authentication**

Implemented

**Chat listing**

Implemented

**Read messages**

Implemented

**Send text messages**

Implemented

**Live incoming messages**

Next step

**Photos and attachments**

Next step

**Graphical interface**

Next step

One implementation detail: `GetChats` is an informational query of chats already loaded into TDLib. A production client should use `LoadChats` and process `UpdateNewChat` and `UpdateChatPosition` to maintain a complete, synchronized chat list.&#x20;

[image](https://www.google.com/s2/favicons?domain=https://core.telegram.org\&sz=32)

Telegram+2



The example also deliberately handles the standard phone/code/password flow, not every possible newer authorization state such as email verification or QR login.

## **10. Recommended next development step**

I recommend keeping this as a simple console client initially, and then adding live update handling before developing a graphical interface.

The next architecture would look like this:

```
SimpleTelegramClient
│
├── Authentication
│   ├── API credentials
│   ├── Phone number
│   ├── Verification code
│   └── Persistent session
│
├── TelegramService
│   ├── GetChats()
│   ├── GetMessages()
│   ├── SendMessage()
│   └── DownloadFile()
│
├── UpdateHandler
│   ├── UpdateNewMessage
│   ├── UpdateChatPosition
│   └── UpdateUser
│
└── ConsoleInterface
    ├── Chat list
    ├── Message history
    └── Message composer
```

Official references for further development:

- [TDLib Getting Started](https://core.telegram.org/tdlib/getting-started?utm_source=chatgpt.com)
- [TDLib API documentation](https://core.telegram.org/tdlib/docs/?utm_source=chatgpt.com)
- [TDSharp C# examples](https://github.com/egramtel/tdsharp/tree/master/Samples?utm_source=chatgpt.com)

This gives you a reusable foundation for a custom Telegram client without implementing MTProto, encryption, networking or session management yourself.
"""
revised version:
"""
### HololensHermes: Add optional Telegram QR-code login

I recommend extending the existing direct TDLib authentication in HololensHermes to support two alternative login methods:

* QR-code login (recommended): Display a Telegram QR code in the HoloLens application. The user opens Windows Device Portal on their computer, views the HoloLens live screen, and scans the QR code using their already-authenticated Telegram mobile application.

* Phone-number login (fallback): Enter the phone number and verification code using the existing HoloLens keyboard interface.

Both methods authenticate the same personal Telegram account and use the existing TDLib session.

Keep phone-number authentication as the default fallback, but make QR login the most convenient option when a computer is available.

### 1\. The intended user experience

The workflow should look like this:

HoloLens Telegram authentication

### Connect Telegram

Select how you want to authenticate.

Option 1: Scan QR code

Recommended

![Can Telegram Be Hacked? | Certo Software](https://images.openai.com/static-rsc-4/lOigYbV4mB00QNHlZa1P1MU4U0jYvK-3XTK1jT8bhowPZgGC2gNEzQR_5Fbp76zqNLA4kjVNsPfZZ5qX7Q7Rah4M_EU3r8yrN8NT_HA5PUmp7F_9l2WbAq5T8StWJ6iKZ4CIfKLoYn2gyZrBCO45836m6ns2ypZhbcVGrTGo0QfWp2Kxqm6XBVUKhMVum_JI?purpose=fullsize)

* Open Telegram on your phone.

* Select Settings → Devices → Link Desktop Device.

* Open Windows Device Portal on your computer.

* Display the HoloLens live stream.

* Scan the QR code displayed by HoloLensHermes.

    Your existing Telegram session authorizes the HoloLens application.

Option 2: Phone number

* Enter your international phone number.

* Receive a Telegram verification code.

* Enter the code using the HoloLens keyboard.

* Enter your two-step-verification password if requested.

The QR approach is particularly useful because you don't need to type long credentials or verification codes using the HoloLens keyboard.

### 2\. How QR authentication works in TDLib

Telegram already supports this natively.

The relevant TDLib API methods and authorization states are:

| TDLib API                                     | Purpose                         |
| --------------------------------------------- | ------------------------------- |
| requestQrCodeAuthentication                   | Request QR authentication       |
| authorizationStateWaitOtherDeviceConfirmation | Wait for another device to scan |
| authorizationStateReady                       | Authentication completed        |
| authorizationStateWaitPassword                | Request 2FA password if needed  |

The QR authorization state provides a `link` property containing a `tg://login?token=...` URL.

This URL must be encoded as a QR code. It is not itself an image. Telegram +1

Official documentation:

* [Telegram QR Login Protocol](https://core.telegram.org/api/qr-login?utm_source=chatgpt.com)

* [TDLib RequestQrCodeAuthentication](https://core.telegram.org/tdlib/docs/classtd_1_1td__api_1_1request_qr_code_authentication.html?utm_source=chatgpt.com)

* [AuthorizationStateWaitOtherDeviceConfirmation](https://core.telegram.org/tdlib/docs/classtd_1_1td__api_1_1authorization_state_wait_other_device_confirmation.html?utm_source=chatgpt.com)

The important detail is that TDLib handles token generation, expiration, refresh and authorization confirmation. Your application only needs to display the latest QR code and process the resulting authorization state.

### 3\. Changes to the existing HololensHermes architecture

I would retain the current service structure and introduce QR support into the existing authorization classes.

| File                              | Changes                                                                |
| --------------------------------- | ---------------------------------------------------------------------- |
| TelegramAuthorization.cs          | Add QR authentication request and QR authorization state handling      |
| TelegramConversationController.cs | Add QR login choice, QR mode and phone fallback                        |
| ConversationPanelRenderer.cs      | Render a large QR code in the holographic panel                        |
| TdLibClient.cs                    | Preserve existing update handling; forward authorization state updates |
| TelegramApiCredentials.cs         | No changes                                                             |
| TelegramApiCredentialsStore.cs    | No changes                                                             |
| TelegramDatabaseKeyStore.cs       | No changes                                                             |
| TelegramService.cs                | No changes; retain legacy relay separately                             |

Your existing implementation already handles phone-number authentication, verification codes, 2FA and persistent sessions. We should extend it rather than replace it. GitHub +1

The resulting architecture:

TelegramConversationController

Login method selection and holographic interface

TelegramAuthorization

Shared TDLib authorization state machine

QR login

Request QR → Display link → Wait for scan

Phone login

Phone → Code → Optional password

AuthorizationStateReady

Existing chat loading and conversation functionality

### 4\. Extend TelegramAuthorization.cs

Your current implementation has these authorization stages:

```csharp
internal enum TelegramAuthorizationStage
{
    Starting,
    WaitingForPhoneNumber,
    WaitingForCode,
    WaitingForPassword,
    Ready,
    Closing,
    Closed,
    Unsupported
}
```

Add a QR stage and expose the QR URL:

```csharp
internal enum TelegramAuthorizationStage
{
    Starting,
    WaitingForPhoneNumber,
    WaitingForCode,
    WaitingForPassword,
    WaitingForQrConfirmation,
    Ready,
    Closing,
    Closed,
    Unsupported
}

internal sealed class TelegramAuthorizationState
{
    public TelegramAuthorizationStage Stage { get; set; }

    public string QrLink { get; set; }
}
```

### Add the QR request method

Inside `TelegramAuthorization`:

```csharp
public Task<TdApi.BaseObject> RequestQrCodeAsync()
{
    if (stage != TelegramAuthorizationStage.WaitingForPhoneNumber)
        throw new InvalidOperationException(
            "Telegram is not waiting for an authentication method.");

    return client.SendAsync(
        new TdApi.RequestQrCodeAuthentication()
    );
}
```

This uses TDLib's native QR authentication function.

### Handle the QR authorization state

Inside your existing `ApplyAsync()` method, add this condition:

```csharp
else if (state is TdApi.AuthorizationStateWaitOtherDeviceConfirmation qr)
{
    stage = TelegramAuthorizationStage.WaitingForQrConfirmation;

    return new TelegramAuthorizationState
    {
        Stage = stage,
        QrLink = qr.Link
    };
}
```

The QR state can be updated repeatedly because Telegram refreshes the login link. Your application should always render the newest link rather than retaining the original QR code.

Also preserve the existing handling for:

* `AuthorizationStateWaitPhoneNumber`

* `AuthorizationStateWaitCode`

* `AuthorizationStateWaitPassword`

* `AuthorizationStateReady`

The QR feature should not change how those states work.

### 5\. Add the login choice to TelegramConversationController.cs

Currently, your controller transitions directly to `Mode.PhoneNumber` when TDLib reports `WaitingForPhoneNumber`.

Instead, introduce two modes:

```csharp
Mode.LoginMethod
Mode.QrLogin
```

The flow becomes:

```text
WaitingForPhoneNumber
        |
        v
     LoginMethod
        |
        +------ QR selected ------> RequestQrCodeAsync()
        |                                  |
        |                                  v
        |                         WaitingForQrConfirmation
        |                                  |
        |                                  v
        |                           Display QR code
        |                                  |
        |                                  v
        |                          Scan using Telegram
        |                                  |
        |                                  v
        |                              Ready
        |
        +------ Phone selected ---> PhoneNumber
                                           |
                                           v
                                         Code
                                           |
                                           v
                                       Password
                                           |
                                           v
                                         Ready
```

### Update ApplyAuthorization()

Replace the current `WaitingForPhoneNumber` handling with:

```csharp
if (result.Stage == TelegramAuthorizationStage.WaitingForPhoneNumber)
{
    input.Clear();

    SetMode(Mode.LoginMethod);

    show(
        "Connect Telegram\n\n" +
        "1. Scan QR code using your Telegram phone app.\n" +
        "2. Log in using phone number and verification code.\n\n" +
        "Enter 1 or 2:"
    );
}
else if (result.Stage == TelegramAuthorizationStage.WaitingForQrConfirmation)
{
    input.Clear();

    SetMode(Mode.QrLogin);

    ShowTelegramQrCode(result.QrLink);
}
```

Add a QR selection handler to your existing `AcceptInput()` method:

```csharp
else if (mode == Mode.LoginMethod)
{
    string selection = input.ToString().Trim();
    input.Clear();

    if (selection == "1")
    {
        StartOperation(async () =>
        {
            processingAuthorization = true;

            try
            {
                await authorization.RequestQrCodeAsync();

                if (!disposed)
                    show("Requesting Telegram QR code...");
            }
            finally
            {
                processingAuthorization = false;
            }
        }, Mode.LoginMethod);
    }
    else if (selection == "2")
    {
        SetMode(Mode.PhoneNumber);
        ShowInput();
    }
    else
    {
        show("Enter 1 for QR login or 2 for phone login.");
    }
}
```

The existing phone-number and code handlers can remain unchanged.

### Important: update the QR display on every authorization update

When Telegram sends another `AuthorizationStateWaitOtherDeviceConfirmation` update, call `ShowTelegramQrCode()` again with its new link.

Do not treat QR authentication as a single static image. The link has a short lifetime, normally around 30 seconds, and TDLib handles expiration and refresh. Telegram +1

### 6\. Generate and display the QR code

For the QR image, I recommend evaluating `QRCoder` for compatibility with your existing UWP x86 application.

Repository:

[QRCoder GitHub](https://github.com/codebude/QRCoder?utm_source=chatgpt.com)

The required functionality is:

* Accept the latest `tg://login?token=...` link.

* Generate a high-resolution black-and-white QR image.

* Convert it into an image format usable by the existing UWP renderer.

* Display it in `ConversationPanelRenderer`.

The renderer should show:

Connect your Telegram account

![QR-код: что это такое, как его создать и использовать — Веб-Центр, блог](https://images.openai.com/static-rsc-4/0rzzju-07Jwo_Tw_GbcZ7cd0trJZJvH-dABX15n86oY8jZkZYItHTdZwDiYLfw5s8tar8RRYs1e-8s2ErC1KBiHsrDOMKzP83XNd2ihTusgFzChqXlj8JyCKkaeuBXHfP4EvOIOHGe2tAHxlh9ABcExI1qLcug2DGN4iGN53EOVuRSTKCAnjCRSi-K2jcmy0?purpose=fullsize)

Scan using Telegram on your phone

Telegram → Settings → Devices → Link Desktop Device

Waiting for confirmation

QR code illustration only; the actual code must be generated from TDLib's current authorization link.

For HoloLens, I recommend:

* At least 300 × 300 pixels for the QR image.

* Black modules on a pure white background.

* No transparency.

* No holographic effects or animations over the QR.

* A quiet zone around all four edges.

* A flat, front-facing panel.

Avoid rendering the QR code on a floating surface with perspective distortion. It should look like a normal desktop login QR code.

A practical implementation is to generate a `WriteableBitmap` or PNG-backed image and pass it to the renderer. Verify the selected QR library's UWP compatibility before adding it to the project.

### 7\. Use Windows Device Portal to scan the QR code

This is the key part of your proposed workflow.

Microsoft supports real-time HoloLens screen sharing through Windows Device Portal. It requires Developer Mode. Microsoft Learn +1

![HoloLens 2: Live Streaming WorkLink through Windows Device Portal – Scope AR](https://images.openai.com/static-rsc-4/Ay1Giq1P3snylYFXdXj9ls0vr4fODwSJy--dA_EDpL66Q9kSYSGNyceo1g3bjzxzifouNvG__feeJJHj82CyrN_EyRClgt_ZAQIi9n4lPEYohDgGc3Q5eyudC2BfaUgvB3XGtV17u5pEwG2EWVXVix5JdZUFKjeSHwjc-A7_224oqiu1j7IgQvAnLfXBqmf8?purpose=fullsize)

### Step-by-step

On HoloLens 1:

* Enable Developer Mode.

* Enable Device Portal.

* Launch HololensHermes.

* Select Telegram QR login.

* Wait for the QR code to appear.

On your computer:

* Connect to the same network as HoloLens.

* Open a browser.

* Navigate to your HoloLens Device Portal address:

```text
https://YOUR-HOLOLENS-IP
```

* Authenticate using your Device Portal credentials.

* Open the live preview / Mixed Reality Capture page.

* Display the HoloLens application view.

* Make sure the Telegram QR code is visible and sufficiently large.

On your phone:

* Open Telegram.

* Navigate to Settings → Devices.

* Select Link Desktop Device.

* Scan the QR code shown on your computer screen.

* Approve the login.

Telegram should then authorize the HoloLens client.

No typing required

You only need to enter the API ID and API Hash during the initial application setup. The QR login handles account authorization.

One important hardware consideration: Windows Device Portal's live preview is based on mixed-reality capture. Verify that the actual QR holographic panel appears in the stream and remains sharp enough to scan. HoloLens 1 has camera and capture limitations, so this must be tested on the physical device rather than assumed. Microsoft Learn +1

If the live preview cannot capture the QR panel, the phone-number login remains available.

### 8\. Handle QR expiration and cancellation

This is particularly important for a HoloLens application because the user might take some time opening Device Portal and Telegram.

Implement these behaviours:

| Event                  | Expected behaviour                  |
| ---------------------- | ----------------------------------- |
| Initial QR request     | Display QR code                     |
| QR link refreshed      | Replace displayed QR immediately    |
| QR expired             | Display the new QR                  |
| User scans QR          | Wait for authorization confirmation |
| Authorization succeeds | Load Telegram chats                 |
| User cancels           | Return to login method selection    |
| QR fails               | Show error and offer phone login    |
| 2FA required           | Display existing password prompt    |

TDLib automatically handles QR token refresh and the underlying login-token exchange. Your controller should handle the state changes.

For cancellation, don't simply change the UI while leaving an active QR authorization request running. Coordinate cancellation with TDLib and, if necessary, close and recreate the authorization client before starting another method. This avoids conflicting authentication requests.

### 9\. Security considerations

The QR code contains a temporary login authorization token.

Treat it as a credential.

* Never write the QR URL or token to diagnostic logs.

* Never save QR images to persistent storage.

* Never send the QR image through Telegram or Hermes.

* Replace the image whenever TDLib provides a new link.

* Remove the QR image after authentication succeeds.

* Keep the existing `PasswordVault` storage for API credentials and database encryption keys.

The QR code should only be displayed to the person who intends to authorize the HoloLens client.

### 10\. Updated development priorities

I would organize the implementation as follows:

### HololensHermes QR authentication roadmap

* Extend TelegramAuthorization.cs

    First priority

    * Add `WaitingForQrConfirmation`.

    * Add `RequestQrCodeAsync()`.

    * Handle `AuthorizationStateWaitOtherDeviceConfirmation`.

    * Expose the latest QR link.

* Extend TelegramConversationController.cs

    * Add `LoginMethod`.

    * Add `QrLogin`.

    * Implement QR/phone selection.

    * Process QR refresh updates.

    * Handle successful authentication.

* Implement QR image generation

    * Evaluate QRCoder.

    * Generate high-resolution QR images.

    * Convert to UWP-compatible bitmap.

* Extend ConversationPanelRenderer.cs

    * Add QR image rendering.

    * Display scanning instructions.

    * Add expiration/refresh status.

    * Add cancel and phone-login fallback.

* Test Windows Device Portal

    * Verify QR visibility in live preview.

    * Verify scan reliability.

    * Test QR refresh.

    * Test successful authorization.

* Test the existing Telegram functionality

    * Load chats.

    * Open Hermes bot conversation.

    * Send and receive messages.

    * Receive ZIP attachments and render GLB holograms.

### 11\. Final target architecture

The resulting application will support both authentication methods without requiring another Telegram implementation.

### HololensHermes

Direct Telegram client · HoloLens 1

Telegram application credentials

API ID + API Hash

Choose authentication method

QR login

Device Portal → PC screen → Telegram mobile scan

Phone login

Phone number → Code → Optional 2FA

Telegram account authenticated

Existing HololensHermes functionality

Telegram messaging

Speech input and output

Photo and voice messages

ZIP/GLB hologram transfer

My recommendation: Make QR login the prominent first choice, phone-number login the fallback, and preserve the existing authenticated TDLib session between application launches. This provides a much more convenient first-run experience while keeping the HoloLens application independent of the Hermes gateway.

The key acceptance test should be: Can I put on HoloLens 1, open Device Portal on my PC, display the QR code from HololensHermes, scan it using Telegram on my phone, and reach my existing Hermes conversation without typing a phone number or verification code?

That is the end-to-end behaviour I'd target.

