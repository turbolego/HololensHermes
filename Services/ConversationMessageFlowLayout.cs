using System;
using System.Collections.Generic;

namespace HololensHermes.Services
{
    internal sealed class ConversationMessageFlowRow
    {
        internal int MessageIndex { get; private set; }
        internal int Top { get; private set; }
        internal int Height { get; private set; }

        private ConversationMessageFlowRow(int messageIndex, int top, int height)
        {
            MessageIndex = messageIndex;
            Top = top;
            Height = height;
        }

        internal static IList<ConversationMessageFlowRow> SelectLatest(
            IList<int> measuredHeights, int availableHeight)
        {
            if (measuredHeights == null) throw new ArgumentNullException("measuredHeights");
            if (availableHeight < 0) throw new ArgumentOutOfRangeException("availableHeight");

            var selected = new List<ConversationMessageFlowRow>();
            int used = 0;
            for (int i = measuredHeights.Count - 1; i >= 0; i--)
            {
                int height = measuredHeights[i];
                if (height <= 0) throw new ArgumentOutOfRangeException("measuredHeights");
                if (used + height > availableHeight)
                    break;
                selected.Add(new ConversationMessageFlowRow(i, 0, height));
                used += height;
            }

            selected.Reverse();
            int top = 0;
            for (int i = 0; i < selected.Count; i++)
            {
                var row = selected[i];
                selected[i] = new ConversationMessageFlowRow(row.MessageIndex, top, row.Height);
                top += row.Height;
            }
            return selected;
        }
    }
}
