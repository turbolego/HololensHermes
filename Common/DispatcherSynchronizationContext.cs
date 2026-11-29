using System;
using System.Threading;
using System.Threading.Tasks;
using Windows.UI.Core;

namespace HololensHermes.Common
{
    internal sealed class DispatcherSynchronizationContext : SynchronizationContext
    {
        private readonly CoreDispatcher _dispatcher;

        public DispatcherSynchronizationContext(CoreDispatcher dispatcher)
        {
            _dispatcher = dispatcher ?? throw new ArgumentNullException("dispatcher");
        }

        public override async void Post(SendOrPostCallback callback, object state)
        {
            await _dispatcher.RunAsync(CoreDispatcherPriority.Normal, () => callback(state)).AsTask().ConfigureAwait(false);
        }
    }
}
