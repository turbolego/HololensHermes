using System;
using HololensHermes.Services;

namespace HololensHermes
{
    /// <summary>
    /// Windows Holographic application using SharpDX.
    /// </summary>
    internal class Program
    {
        /// <summary>
        /// Defines the entry point of the application.
        /// </summary>
        [MTAThread]
        private static void Main()
        {
            AppLogger.Initialize();
            AppLogger.Info("Lifecycle", "Starting XAML application");
            try
            {
                Windows.UI.Xaml.Application.Start(_ =>
                {
                    AppLogger.Info("Lifecycle", "XAML initialization callback entered");
                    try
                    {
                        new NativeInputApplication();
                    }
                    catch (Exception ex)
                    {
                        AppLogger.Critical("NativeInput", "XAML initialization callback failed", ex);
                        throw;
                    }
                });
            }
            catch (Exception ex)
            {
                AppLogger.Critical("NativeInput", "XAML application startup failed", ex);
                throw;
            }
        }
    }
}
