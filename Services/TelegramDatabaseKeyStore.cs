using System;
using System.Threading;
using System.Threading.Tasks;
using Windows.Security.Credentials;
using Windows.Security.Cryptography;
using Windows.Storage;

namespace HololensHermes.Services
{
    internal sealed class TelegramDatabaseKeyStore
    {
        private const string Resource = "HololensHermes.Telegram.DatabaseKey";
        private const string UserName = "local";
        private const string DatabaseFolder = "telegram";
        private const int ElementNotFound = unchecked((int)0x80070490);
        private static readonly SemaphoreSlim Gate = new SemaphoreSlim(1, 1);

        public async Task<byte[]> GetOrCreateAsync()
        {
            await Gate.WaitAsync();
            try
            {
                var vault = new PasswordVault();
                PasswordCredential credential;
                try
                {
                    credential = vault.Retrieve(Resource, UserName);
                }
                catch (Exception ex) when (ex.HResult == ElementNotFound)
                {
                    credential = null;
                }

                if (credential != null)
                {
                    credential.RetrievePassword();
                    byte[] existing;
                    try
                    {
                        existing = Convert.FromBase64String(credential.Password);
                    }
                    catch (FormatException ex)
                    {
                        throw new InvalidOperationException("The Telegram database key is invalid.", ex);
                    }
                    if (existing.Length != 32)
                        throw new InvalidOperationException("The Telegram database key is invalid.");
                    return existing;
                }

                if (await ApplicationData.Current.LocalFolder.TryGetItemAsync(DatabaseFolder) != null)
                    throw new InvalidOperationException("The Telegram database exists but its encryption key is unavailable.");

                byte[] key;
                CryptographicBuffer.CopyToByteArray(CryptographicBuffer.GenerateRandom(32), out key);
                vault.Add(new PasswordCredential(Resource, UserName, Convert.ToBase64String(key)));
                return key;
            }
            finally
            {
                Gate.Release();
            }
        }

        public async Task ClearAsync()
        {
            await Gate.WaitAsync();
            try
            {
                var item = await ApplicationData.Current.LocalFolder.TryGetItemAsync(DatabaseFolder);
                if (item != null)
                {
                    var folder = item as StorageFolder;
                    if (folder == null)
                        throw new InvalidOperationException("The Telegram database path is not a folder.");
                    await folder.DeleteAsync(StorageDeleteOption.PermanentDelete);
                }

                var vault = new PasswordVault();
                PasswordCredential credential;
                try
                {
                    credential = vault.Retrieve(Resource, UserName);
                }
                catch (Exception ex) when (ex.HResult == ElementNotFound)
                {
                    return;
                }
                vault.Remove(credential);
            }
            finally
            {
                Gate.Release();
            }
        }
    }
}
