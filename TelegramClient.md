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
