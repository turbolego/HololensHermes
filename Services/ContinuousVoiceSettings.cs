using Windows.Storage;

namespace HololensHermes.Services
{
    /// <summary>Persists the continuous voice mode preference across app sessions.</summary>
    internal static class ContinuousVoiceSettings
    {
        private const string Key = "ContinuousVoiceMode";

        public static bool Load()
        {
            try
            {
                object value;
                if (ApplicationData.Current.LocalSettings.Values.TryGetValue(Key, out value))
                    return value is bool ? (bool)value : false;
            }
            catch (System.Exception)
            {
                // App data can be unavailable during unusual shutdown states.
            }
            return false;
        }

        public static void Save(bool enabled)
        {
            try
            {
                ApplicationData.Current.LocalSettings.Values[Key] = enabled;
            }
            catch (System.Exception)
            {
                // The toggle still works for this session if the write fails.
            }
        }
    }
}