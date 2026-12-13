using System;
using System.Text;

namespace HololensHermes.Services
{
    /// <summary>
    /// Pure phone-number handling shared by the login flow. Keeps TDLib-adjacent
    /// input validation dependency-free so the Linux test project can exercise it.
    /// </summary>
    internal static class TelegramPhoneInput
    {
        private const int MinDigits = 7;
        private const int MaxDigits = 15;

        /// <summary>
        /// Strips common formatting characters (spaces, dashes, parentheses, dots)
        /// and keeps a single leading '+'. Returns null when the input is empty,
        /// malformed, or not a plausible length of digits.
        /// </summary>
        public static string Normalize(string phoneNumber)
        {
            if (string.IsNullOrWhiteSpace(phoneNumber))
                return null;

            var digits = new StringBuilder(phoneNumber.Length);
            var plusSeen = false;
            foreach (char c in phoneNumber.Trim())
            {
                if (c == '+')
                {
                    if (plusSeen || digits.Length > 0)
                        return null; // more than one '+', or one not at the start
                    plusSeen = true;
                }
                else if (c >= '0' && c <= '9')
                {
                    digits.Append(c);
                }
                else if (c == ' ' || c == '-' || c == '(' || c == ')' || c == '.')
                {
                    // formatting separator, ignore
                }
                else
                {
                    return null; // unexpected character (letters etc.)
                }
            }

            if (digits.Length < MinDigits || digits.Length > MaxDigits)
                return null;

            return (plusSeen ? "+" : string.Empty) + digits.ToString();
        }
    }
}