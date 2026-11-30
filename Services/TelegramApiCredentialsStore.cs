using System;
using Windows.Security.Credentials;

namespace HololensHermes.Services
{
    internal sealed class TelegramApiCredentialsStore
    {
        private const string Resource = "HololensHermes.Telegram.ApiCredentials";
        private const string UserName = "application";
        private const int ElementNotFound = unchecked((int)0x80070490);

        public TelegramApiCredentials Load()
        {
            var credential = RetrieveCredential(new PasswordVault());
            if (credential == null) return null;
            credential.RetrievePassword();
            return TelegramApiCredentials.FromStorageValue(credential.Password);
        }

        public void Save(TelegramApiCredentials credentials)
        {
            if (credentials == null) throw new ArgumentNullException("credentials");

            var vault = new PasswordVault();
            var previous = RetrieveCredential(vault);
            string previousValue = null;
            if (previous != null)
            {
                previous.RetrievePassword();
                previousValue = previous.Password;
                if (string.Equals(previousValue, credentials.ToStorageValue(), StringComparison.Ordinal))
                    return;
                vault.Remove(previous);
            }

            try
            {
                vault.Add(new PasswordCredential(Resource, UserName, credentials.ToStorageValue()));
            }
            catch (Exception saveError)
            {
                if (previousValue == null) throw;
                try
                {
                    vault.Add(new PasswordCredential(Resource, UserName, previousValue));
                }
                catch (Exception restoreError)
                {
                    throw new AggregateException("Telegram API credentials could not be replaced or restored.",
                        saveError, restoreError);
                }
                throw;
            }
        }

        public void Clear()
        {
            var vault = new PasswordVault();
            var credential = RetrieveCredential(vault);
            if (credential != null) vault.Remove(credential);
        }

        private static PasswordCredential RetrieveCredential(PasswordVault vault)
        {
            try
            {
                return vault.Retrieve(Resource, UserName);
            }
            catch (Exception ex) when (ex.HResult == ElementNotFound)
            {
                return null;
            }
        }
    }
}
