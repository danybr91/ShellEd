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
        static void Main()
        {
            Application app = new Application();
            app.Run(new MainWindow());
        }
    }
}
