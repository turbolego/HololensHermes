using System;
using System.Globalization;

namespace HololensHermes.Services
{
    internal sealed class TelegramApiCredentials
    {
        private TelegramApiCredentials(int apiId, string apiHash)
        {
            ApiId = apiId;
            ApiHash = apiHash;
        }

        public int ApiId { get; private set; }
        public string ApiHash { get; private set; }

        public static TelegramApiCredentials Create(string apiIdText, string apiHash)
        {
            int apiId;
            var trimmedId = apiIdText == null ? string.Empty : apiIdText.Trim();
            if (!int.TryParse(trimmedId, NumberStyles.None, CultureInfo.InvariantCulture, out apiId) || apiId <= 0)
                throw new ArgumentException("Enter a positive Telegram application API ID.", "apiIdText");

            var normalizedHash = apiHash == null ? string.Empty : apiHash.Trim();
            if (normalizedHash.Length != 32)
                throw new ArgumentException("The Telegram API hash must contain 32 hexadecimal characters.", "apiHash");
            for (int i = 0; i < normalizedHash.Length; i++)
            {
                char value = normalizedHash[i];
                if (!((value >= '0' && value <= '9') ||
                    (value >= 'a' && value <= 'f') ||
                    (value >= 'A' && value <= 'F')))
                    throw new ArgumentException("The Telegram API hash must contain 32 hexadecimal characters.", "apiHash");
            }

            return new TelegramApiCredentials(apiId, normalizedHash.ToLowerInvariant());
        }

        public string ToStorageValue()
        {
            return ApiId.ToString(CultureInfo.InvariantCulture) + "\n" + ApiHash;
        }

        public static TelegramApiCredentials FromStorageValue(string value)
        {
            if (string.IsNullOrEmpty(value))
                throw new InvalidOperationException("The saved Telegram API credentials are invalid.");
            int separator = value.IndexOf('\n');
            if (separator <= 0 || separator != value.LastIndexOf('\n'))
                throw new InvalidOperationException("The saved Telegram API credentials are invalid.");
            try
            {
                return Create(value.Substring(0, separator), value.Substring(separator + 1));
            }
            catch (ArgumentException ex)
            {
                throw new InvalidOperationException("The saved Telegram API credentials are invalid.", ex);
            }
        }
    }
}
