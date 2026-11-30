namespace HololensHermes.Services
{
    public static class HologramSenderPolicy
    {
        public static bool IsTrustedMessage(long selectedBotUserId, long senderUserId, bool isOutgoing)
        {
            return selectedBotUserId > 0 && senderUserId == selectedBotUserId && !isOutgoing;
        }
    }
}
