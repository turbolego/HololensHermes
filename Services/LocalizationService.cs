using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace HololensHermes.Localization
{
    /// <summary>
    /// Represents a single localizable string value. When the value is missing
    /// (null, empty, or whitespace) the key itself is returned so the UI degrades
    /// gracefully instead of showing blank text.
    /// </summary>
    public sealed class LocalizedString
    {
        private readonly string _key;
        private readonly string _value;

        private LocalizedString(string key, string value)
        {
            _key = key ?? throw new ArgumentNullException(nameof(key));
            _value = value;
        }

        /// <summary>Creates a string whose value falls back to its own key.</summary>
        public static LocalizedString Create(string key)
        {
            return new LocalizedString(key, null);
        }

        /// <summary>Creates a string with an explicit value.</summary>
        public static LocalizedString Create(string key, string value)
        {
            return new LocalizedString(key, value);
        }

        /// <summary>
        /// Returns the value, applying the format arguments when the value is a
        /// composite format string. Falls back to the key when no value is set.
        /// </summary>
        public string GetString(params object[] args)
        {
            if (string.IsNullOrWhiteSpace(_value))
            {
                return _key;
            }

            if (args == null || args.Length == 0)
            {
                return _value;
            }

            try
            {
                return string.Format(CultureInfo.CurrentCulture, _value, args);
            }
            catch (FormatException)
            {
                // Malformed format specifier: return the raw value so the key
                // still reaches the user instead of throwing at runtime.
                return _value;
            }
        }

        public override bool Equals(object obj)
        {
            return obj is LocalizedString other
                && string.Equals(_key, other._key, StringComparison.Ordinal);
        }

        public override int GetHashCode()
        {
            return _key?.GetHashCode() ?? 0;
        }

        public override string ToString()
        {
            return GetString();
        }
    }

    /// <summary>
    /// In-memory registry of localizable strings. Each instance holds its own
    /// dictionary so services can be composed without leaking registrations.
    /// </summary>
    public sealed class LocalizationService
    {
        private readonly Dictionary<string, string> _entries =
            new Dictionary<string, string>(StringComparer.Ordinal);

        private CultureInfo _culture = CultureInfo.CurrentCulture;

        /// <summary>Registers a value under a key, replacing any prior value.</summary>
        public void Register(string key, string value)
        {
            if (key == null)
            {
                throw new ArgumentNullException(nameof(key));
            }

            _entries[key] = value;
        }

        /// <summary>
        /// Returns the registered value for a key, or the key itself when the key
        /// is unknown or the value is empty. Applies the format arguments when
        /// the value is a composite format string.
        /// </summary>
        public string GetString(string key, params object[] args)
        {
            if (key == null)
            {
                throw new ArgumentNullException(nameof(key));
            }

            if (!_entries.TryGetValue(key, out var value) || string.IsNullOrWhiteSpace(value))
            {
                return key;
            }

            if (args == null || args.Length == 0)
            {
                return value;
            }

            try
            {
                return string.Format(_culture, value, args);
            }
            catch (FormatException)
            {
                return value;
            }
        }

        /// <summary>Changes the culture used when formatting composite strings.</summary>
        public void SetCulture(CultureInfo culture)
        {
            _culture = culture ?? CultureInfo.CurrentCulture;
        }

        /// <summary>Removes all registered strings.</summary>
        public void Clear()
        {
            _entries.Clear();
        }
    }
}
