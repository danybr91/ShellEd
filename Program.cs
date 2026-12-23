using System;
using System.Windows;

namespace ShellEd
{
    /// <summary>Inicia ShellEd.</summary>
    static class Program
    {
        /// <summary>
        ///  The main entry point for the application.
        /// </summary>
        [STAThread]
        static int Main(string[] arguments)
        {
            if (arguments.Length > 0 && arguments[0] == ModernCertificateTrust.Argument)
            {
                return ModernCertificateTrust.RunElevated(arguments);
            }

            Application app = new Application();
            AppTheme.Initialize();
            return app.Run(new MainWindow());
        }
    }
}
