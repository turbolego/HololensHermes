using System.Collections.Generic;

namespace HololensHermes.Services
{
    internal sealed class TelegramSendTracker
    {
        private readonly Queue<long> order = new Queue<long>();
        private readonly HashSet<long> resolved = new HashSet<long>();

        public void MarkResolved(long temporaryId)
        {
            if (!resolved.Add(temporaryId)) return;
            order.Enqueue(temporaryId);
            if (order.Count > 256) resolved.Remove(order.Dequeue());
        }

        public bool IsResolved(long temporaryId) { return resolved.Contains(temporaryId); }

        public void Clear()
        {
            order.Clear();
            resolved.Clear();
        }
    }
}
