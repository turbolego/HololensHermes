namespace HololensHermes.Services
{
    internal sealed class TextEntryRequest
    {
        public string Mode { get; }
        public string Text { get; }
        public string Label { get; }
        public bool IsSecret { get; }
        public bool IsNumeric { get; }
        public bool IsSettings { get { return Mode == "Settings"; } }
        public bool IsConfirmation { get { return Mode == "SettingsChangeConfirm" || Mode == "LogoutConfirm"; } }
        public bool HasTextField { get { return !IsSettings && !IsConfirmation; } }
        public string SubmitLabel { get { return Mode == "Compose" ? "Send message" : IsConfirmation ? "Confirm" : "Continue"; } }

        private TextEntryRequest(string mode, string text, string label, bool secret = false, bool numeric = false)
        {
            Mode = mode;
            Text = text ?? string.Empty;
            Label = label;
            IsSecret = secret;
            IsNumeric = numeric;
        }

        public static TextEntryRequest Create(string mode, string text)
        {
            switch (mode)
            {
                case "ApiId": return new TextEntryRequest(mode, text, "Telegram API ID", numeric: true);
                case "ApiHash": return new TextEntryRequest(mode, text, "Telegram API hash", secret: true);
                case "PhoneNumber": return new TextEntryRequest(mode, text, "Phone number (+country code), or q for QR login");
                case "Code": return new TextEntryRequest(mode, text, "Telegram login code", secret: true);
                case "Password": return new TextEntryRequest(mode, text, "Two-step verification password", secret: true);
                case "Chats": return new TextEntryRequest(mode, text, "Chat number or @bot_username");
                case "Compose": return new TextEntryRequest(mode, text, "Message");
                case "Settings": return new TextEntryRequest(mode, text, "Telegram settings");
                case "SettingsChangeConfirm": return new TextEntryRequest(mode, text, "Change Telegram API credentials?");
                case "LogoutConfirm": return new TextEntryRequest(mode, text, "Log out and remove saved Telegram credentials and local session?");
                default: return null;
            }
        }
    }

    internal sealed class TextEntrySession
    {
        public TextEntryRequest Current { get; private set; }

        public TextEntryRequest Open(string mode, string text, bool force = false)
        {
            if (!force && Current != null && Current.Mode == mode && Current.Text == (text ?? string.Empty))
                return Current;
            Current = TextEntryRequest.Create(mode, text);
            return Current;
        }

        public bool TryComplete(TextEntryRequest request)
        {
            if (request == null || !ReferenceEquals(Current, request)) return false;
            Current = null;
            return true;
        }
    }
}
