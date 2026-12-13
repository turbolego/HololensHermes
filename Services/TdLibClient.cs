using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Td = Telegram.Td;
using TdApi = Telegram.Td.Api;

namespace HololensHermes.Services
{
    internal sealed class TdLibException : Exception
    {
        public int Code { get; private set; }

        public TdLibException(int code) : base("Telegram request failed (code " + code + ").")
        {
            Code = code;
        }
    }

    internal sealed class TdLibUpdateOverflowException : Exception
    {
        public TdLibUpdateOverflowException() : base("Telegram updates were lost.") { }
    }

    internal sealed class TdLibClient : IDisposable
    {
        private const int UpdateLimit = 256;
        private static readonly object LoopLock = new object();
        private static readonly TaskCompletionSource<Exception> LoopEnded =
            new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
        private static bool loopStarted;
        private static Exception loopFailure;

        private readonly object sync = new object();
        private readonly Queue<TdApi.BaseObject> updates = new Queue<TdApi.BaseObject>();
        private readonly Td.Client client;
        private readonly ResultHandler updateHandler;
        private readonly TaskCompletionSource<bool> disposedSignal =
            new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<bool> closedSignal =
            new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        private long selectedChatId;
        private bool overflowed;
        private bool disposed;
        private bool closed;

        public TdLibClient()
        {
            AppLogger.Info("TDLib", "Creating TDLib client");
            EnsureLoopStarted();
            updateHandler = new ResultHandler(ReceiveUpdate);
            client = Td.Client.Create(updateHandler);
            AppLogger.Info("TDLib", "TDLib client created");
        }

        public void SelectChat(long chatId)
        {
            lock (sync) selectedChatId = chatId;
        }

        public Task<TdApi.BaseObject> SendAsync(TdApi.Function request)
        {
            if (request == null) throw new ArgumentNullException("request");
            var completion = new TaskCompletionSource<TdApi.BaseObject>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            lock (sync)
            {
                if (disposed) throw new ObjectDisposedException("TdLibClient");
                ThrowIfLoopFailed();
                client.Send(request, new ResultHandler(result =>
                {
                    var error = result as TdApi.Error;
                    if (error != null)
                    {
                        AppLogger.Warning("TDLib", "TDLib request failed with code " + error.Code);
                        completion.TrySetException(new TdLibException(error.Code));
                    }
                    else completion.TrySetResult(result);
                }));
            }
            return AwaitResponseAsync(completion.Task);
        }

        private async Task<TdApi.BaseObject> AwaitResponseAsync(Task<TdApi.BaseObject> response)
        {
            var timeout = Task.Delay(TimeSpan.FromSeconds(60));
            var finished = await Task.WhenAny(response, LoopEnded.Task, disposedSignal.Task, timeout);
            if (finished == response) return await response;
            if (finished == LoopEnded.Task)
                throw new InvalidOperationException("The Telegram update loop failed.", await LoopEnded.Task);
            if (finished == disposedSignal.Task) throw new ObjectDisposedException("TdLibClient");
            throw new TimeoutException("Telegram did not respond; the request may still have been processed.");
        }

        public bool TryReadUpdate(out TdApi.BaseObject update)
        {
            lock (sync)
            {
                ThrowIfLoopFailed();
                if (overflowed)
                {
                    overflowed = false;
                    throw new TdLibUpdateOverflowException();
                }
                while (updates.Count != 0)
                {
                    update = updates.Dequeue();
                    if (IsRelevant(update, selectedChatId)) return true;
                }
                update = null;
                return false;
            }
        }

        private void ReceiveUpdate(TdApi.BaseObject update)
        {
            AppLogger.Info("TDLib", "Update: " + GetUpdateName(update));
            lock (sync)
            {
                var authorization = update as TdApi.UpdateAuthorizationState;
                if (authorization != null && authorization.AuthorizationState is TdApi.AuthorizationStateClosed)
                {
                    closed = true;
                    closedSignal.TrySetResult(true);
                }
                if (disposed || !IsRelevant(update, selectedChatId)) return;
                if (updates.Count == UpdateLimit)
                {
                    updates.Clear();
                    overflowed = true;
                }
                updates.Enqueue(update);
            }
        }

        private static string GetUpdateName(TdApi.BaseObject update)
        {
            if (update is TdApi.UpdateAuthorizationState) return "UpdateAuthorizationState";
            if (update is TdApi.UpdateNewMessage) return "UpdateNewMessage";
            if (update is TdApi.UpdateMessageContent) return "UpdateMessageContent";
            if (update is TdApi.UpdateMessageSendSucceeded) return "UpdateMessageSendSucceeded";
            if (update is TdApi.UpdateMessageSendFailed) return "UpdateMessageSendFailed";
            return "Other";
        }

        private static bool IsRelevant(TdApi.BaseObject update, long chatId)
        {
            var message = update as TdApi.UpdateNewMessage;
            var edited = update as TdApi.UpdateMessageContent;
            var sent = update as TdApi.UpdateMessageSendSucceeded;
            var failed = update as TdApi.UpdateMessageSendFailed;
            return update is TdApi.UpdateAuthorizationState ||
                (chatId != 0 && message != null && message.Message.ChatId == chatId) ||
                (chatId != 0 && edited != null && edited.ChatId == chatId) ||
                sent != null || failed != null;
        }

        private static void EnsureLoopStarted()
        {
            lock (LoopLock)
            {
                ThrowIfLoopFailed();
                if (loopStarted) return;
                var result = Td.Client.Execute(new TdApi.SetLogVerbosityLevel(0));
                var error = result as TdApi.Error;
                if (error != null) throw new TdLibException(error.Code);
                Task.Factory.StartNew(() =>
                {
                    try
                    {
                        Td.Client.Run();
                        SetLoopFailure(new InvalidOperationException("The Telegram update loop stopped."));
                    }
                    catch (Exception ex)
                    {
                        SetLoopFailure(ex);
                    }
                }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
                loopStarted = true;
            }
        }

        private static void SetLoopFailure(Exception failure)
        {
            lock (LoopLock) loopFailure = failure;
            LoopEnded.TrySetResult(failure);
        }

        private static void ThrowIfLoopFailed()
        {
            lock (LoopLock)
            {
                if (loopFailure != null)
                    throw new InvalidOperationException("The Telegram update loop failed.", loopFailure);
            }
        }

        public async Task CloseAsync()
        {
            bool alreadyClosed;
            lock (sync) alreadyClosed = closed;
            if (!alreadyClosed)
            {
                await SendAsync(new TdApi.Close());
                lock (sync) alreadyClosed = closed;
            }
            if (!alreadyClosed)
            {
                var finished = await Task.WhenAny(closedSignal.Task, LoopEnded.Task,
                    Task.Delay(TimeSpan.FromSeconds(60)));
                if (finished == LoopEnded.Task)
                    throw new InvalidOperationException("The Telegram update loop failed while closing.", await LoopEnded.Task);
                if (finished != closedSignal.Task)
                    throw new TimeoutException("Telegram did not finish closing the client.");
            }
            Dispose(false);
        }

        public void Dispose()
        {
            Dispose(true);
        }

        private void Dispose(bool sendClose)
        {
            lock (sync)
            {
                if (disposed) return;
                disposed = true;
                AppLogger.Info("TDLib", "TDLib client disposed");
                updates.Clear();
                disposedSignal.TrySetResult(true);
                if (sendClose && !closed)
                    client.Send(new TdApi.Close(), null);
            }
        }

        private sealed class ResultHandler : Td.ClientResultHandler
        {
            private readonly Action<TdApi.BaseObject> callback;

            public ResultHandler(Action<TdApi.BaseObject> callback)
            {
                this.callback = callback;
            }

            public void OnResult(TdApi.BaseObject result)
            {
                callback(result);
            }
        }
    }
}
