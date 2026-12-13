using System;
using System.IO;
using System.Threading.Tasks;
using Windows.Storage;
using TdApi = Telegram.Td.Api;

namespace HololensHermes.Services
{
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

    internal sealed class TelegramAuthorization
    {
        private readonly TdLibClient client;
        private readonly TelegramDatabaseKeyStore keyStore;
        private readonly int apiId;
        private readonly string apiHash;
        private TelegramAuthorizationStage stage;

        public TelegramAuthorization(TdLibClient client, TelegramDatabaseKeyStore keyStore, int apiId, string apiHash)
        {
            if (client == null) throw new ArgumentNullException("client");
            if (keyStore == null) throw new ArgumentNullException("keyStore");
            if (apiId <= 0) throw new ArgumentOutOfRangeException("apiId");
            if (string.IsNullOrWhiteSpace(apiHash)) throw new ArgumentException("Telegram API hash is required.", "apiHash");
            this.client = client;
            this.keyStore = keyStore;
            this.apiId = apiId;
            this.apiHash = apiHash;
        }

        public async Task<TelegramAuthorizationState> ApplyAsync(TdApi.AuthorizationState state)
        {
            if (state == null) throw new ArgumentNullException("state");
            AppLogger.Info("TelegramAuth", "Authorization state: " + GetStateName(state));
            if (state is TdApi.AuthorizationStateWaitTdlibParameters)
            {
                stage = TelegramAuthorizationStage.Starting;
                var key = await keyStore.GetOrCreateAsync();
                await client.SendAsync(new TdApi.SetTdlibParameters
                {
                    DatabaseDirectory = Path.Combine(ApplicationData.Current.LocalFolder.Path, "telegram"),
                    DatabaseEncryptionKey = key,
                    UseFileDatabase = true,
                    UseChatInfoDatabase = true,
                    UseMessageDatabase = true,
                    ApiId = apiId,
                    ApiHash = apiHash,
                    SystemLanguageCode = "en",
                    DeviceModel = "HoloLens",
                    ApplicationVersion = "1.0"
                });
            }
            else if (state is TdApi.AuthorizationStateWaitPhoneNumber)
            {
                // Ask the user for their phone number (then send a login code).
                // The controller also offers QR via RequestQrCodeAsync while in this state.
                stage = TelegramAuthorizationStage.WaitingForPhoneNumber;
            }
            else if (state is TdApi.AuthorizationStateWaitCode)
            {
                stage = TelegramAuthorizationStage.WaitingForCode;
            }
            else if (state is TdApi.AuthorizationStateWaitPassword)
                stage = TelegramAuthorizationStage.WaitingForPassword;
            else if (state is TdApi.AuthorizationStateWaitOtherDeviceConfirmation qr)
            {
                // QR login: TDLib refreshes the link, so the caller re-renders the
                // newest QrLink on every update instead of caching the first image.
                stage = TelegramAuthorizationStage.WaitingForQrConfirmation;
                return new TelegramAuthorizationState { Stage = stage, QrLink = qr.Link };
            }
            else if (state is TdApi.AuthorizationStateReady)
                stage = TelegramAuthorizationStage.Ready;
            else if (state is TdApi.AuthorizationStateClosing || state is TdApi.AuthorizationStateLoggingOut)
                stage = TelegramAuthorizationStage.Closing;
            else if (state is TdApi.AuthorizationStateClosed)
                stage = TelegramAuthorizationStage.Closed;
            else
                stage = TelegramAuthorizationStage.Unsupported;

            return new TelegramAuthorizationState { Stage = stage };
        }

        private static string GetStateName(TdApi.AuthorizationState state)
        {
            if (state is TdApi.AuthorizationStateWaitTdlibParameters) return "AuthorizationStateWaitTdlibParameters";
            if (state is TdApi.AuthorizationStateWaitPhoneNumber) return "AuthorizationStateWaitPhoneNumber";
            if (state is TdApi.AuthorizationStateWaitCode) return "AuthorizationStateWaitCode";
            if (state is TdApi.AuthorizationStateWaitPassword) return "AuthorizationStateWaitPassword";
            if (state is TdApi.AuthorizationStateWaitOtherDeviceConfirmation) return "AuthorizationStateWaitOtherDeviceConfirmation";
            if (state is TdApi.AuthorizationStateReady) return "AuthorizationStateReady";
            if (state is TdApi.AuthorizationStateClosing) return "AuthorizationStateClosing";
            if (state is TdApi.AuthorizationStateLoggingOut) return "AuthorizationStateLoggingOut";
            if (state is TdApi.AuthorizationStateClosed) return "AuthorizationStateClosed";
            return "AuthorizationStateUnsupported";
        }

        public Task<TdApi.BaseObject> RequestQrCodeAsync()
        {
            if (stage != TelegramAuthorizationStage.WaitingForPhoneNumber)
                throw new InvalidOperationException(
                    "Telegram is not waiting for an authentication method.");
            AppLogger.Info("TelegramAuth", "QR authentication requested");
            return client.SendAsync(new TdApi.RequestQrCodeAuthentication());
        }

        public Task<TdApi.BaseObject> SubmitPhoneNumberAsync(string phoneNumber)
        {
            if (stage != TelegramAuthorizationStage.WaitingForPhoneNumber)
                throw new InvalidOperationException("Telegram is not waiting for a phone number.");
            if (string.IsNullOrWhiteSpace(phoneNumber))
                throw new ArgumentException("A phone number is required.", "phoneNumber");
            AppLogger.Info("TelegramAuth", "Phone number submitted");
            return client.SendAsync(new TdApi.SetAuthenticationPhoneNumber
            {
                PhoneNumber = phoneNumber.Trim(),
                Settings = null
            });
        }

        public Task<TdApi.BaseObject> CheckAuthenticationCodeAsync(string code)
        {
            if (stage != TelegramAuthorizationStage.WaitingForCode)
                throw new InvalidOperationException("Telegram is not waiting for a login code.");
            if (string.IsNullOrWhiteSpace(code))
                throw new ArgumentException("A login code is required.", "code");
            AppLogger.Info("TelegramAuth", "Login code submitted");
            return client.SendAsync(new TdApi.CheckAuthenticationCode(code));
        }

        public Task<TdApi.BaseObject> SubmitPasswordAsync(string password)
        {
            if (stage != TelegramAuthorizationStage.WaitingForPassword)
                throw new InvalidOperationException("Telegram is not waiting for a password.");
            if (string.IsNullOrEmpty(password))
                throw new ArgumentException("A Telegram password is required.", "password");
            AppLogger.Info("TelegramAuth", "Two-step password submitted");
            return client.SendAsync(new TdApi.CheckAuthenticationPassword(password));
        }
    }
}