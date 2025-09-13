using System;
using System.Windows.Forms;

namespace vvb
{
    internal static class Program
    {
        /// <summary>
        ///  The main entry point for the application.
        /// </summary>
        [STAThread]
        static void Main()
        {
            // To customize application configuration such as set high DPI settings or default font,
            // see https://aka.ms/applicationconfiguration.
            ApplicationConfiguration.Initialize();

            // Global exception handlers (no logging to files)
            Application.ThreadException += OnThreadException;
            AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
            TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

            Application.Run(new Form1());
        }

        private static void OnThreadException(object? sender, System.Threading.ThreadExceptionEventArgs e)
        {
            try { MessageBox.Show("Une erreur est survenue.", "Erreur", MessageBoxButtons.OK, MessageBoxIcon.Error); } catch { }
        }

        private static void OnUnhandledException(object? sender, UnhandledExceptionEventArgs e)
        {
            try { MessageBox.Show("Erreur critique.", "Erreur critique", MessageBoxButtons.OK, MessageBoxIcon.Error); } catch { }
        }

        private static void OnUnobservedTaskException(object? sender, System.Threading.Tasks.UnobservedTaskExceptionEventArgs e)
        {
            e.SetObserved();
        }
    }
}