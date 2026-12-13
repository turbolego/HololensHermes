using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace HololensHermes.Services
{
    /// <summary>
    /// Outcome of loading chat objects for a list of chat IDs. FailedIds keeps
    /// the IDs whose per-chat load threw so the caller can log them.
    /// </summary>
    internal sealed class TelegramChatLoadResult<T>
    {
        public List<T> Loaded { get; } = new List<T>();
        public List<long> FailedIds { get; } = new List<long>();

        public bool AllSucceeded => FailedIds.Count == 0;
        public bool HadAnything => Loaded.Count + FailedIds.Count > 0;
    }

    /// <summary>
    /// Loads chat objects one ID at a time and never lets a single bad chat
    /// (deleted chat returning 404, transient TDLib error, ...) abort the
    /// whole list. Used for the chat list refresh that runs right after a
    /// Telegram QR-code scan, where one failure used to fail the entire
    /// login. Kept TDLib-free so the Linux test project can exercise it.
    /// </summary>
    internal static class TelegramChatsLoader
    {
        /// <summary>
        /// Loads <paramref name="ids"/> in order via <paramref name="loadChat"/>.
        /// A per-chat exception is recorded in the result's FailedIds and the
        /// loop continues. Throws OperationCanceledException (without touching
        /// partial results) when <paramref name="isAborted"/> returns true,
        /// e.g. the app is being disposed mid-refresh.
        /// </summary>
        public static async Task<TelegramChatLoadResult<T>> LoadAsync<T>(
            IEnumerable<long> ids,
            Func<long, Task<T>> loadChat,
            Func<bool> isAborted = null)
        {
            if (ids == null) throw new ArgumentNullException(nameof(ids));
            if (loadChat == null) throw new ArgumentNullException(nameof(loadChat));

            var result = new TelegramChatLoadResult<T>();
            foreach (var id in ids)
            {
                if (isAborted != null && isAborted())
                    throw new OperationCanceledException("Chat loading was aborted.");
                try
                {
                    result.Loaded.Add(await loadChat(id));
                }
                catch (Exception)
                {
                    result.FailedIds.Add(id);
                }
            }
            return result;
        }
    }
}