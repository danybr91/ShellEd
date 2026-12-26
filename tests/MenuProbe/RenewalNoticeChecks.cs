using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using static ShellEd.Probe.ModernPackageChecks;
using static ShellEd.Probe.Program;

namespace ShellEd.Probe
{
    /// <summary>Aviso de la ventana principal cuando el certificado es de una versión anterior, sin abrir la ventana.</summary>
    internal static class RenewalNoticeChecks
    {
        public static void Run()
        {
            using var registry = new TestRegistry();
            using var folder = new TestFolder();
            var context = new ModernServiceChecks.Context(folder.Path);
            Check("Sin certificado no se avisa", !Start(context, out _));
            context.Service.InstallCertificate(null, CancellationToken.None);
            Check("Con el certificado actual tampoco", !Start(context, out _));

            ModernServiceChecks.MakeOld(context, context.Service.FindCertificate().Thumbprint);
            Check("Con uno de una versión anterior se avisa al abrir", Start(context, out WindowDriver driver));
            var notice = driver.Get<RenewalNotice>("RenewalNotice");
            var renew = (Button)notice.FindName("RenewButton");
            var close = (Button)notice.FindName("CloseButton");
            Check("Se puede renovar y cerrar con el teclado, y los dos botones tienen nombre", renew.Focusable && renew.IsTabStop && (string)renew.Content == "Renovar certificado"
                && close.Focusable && close.IsTabStop && close.Visibility == Visibility.Visible && AutomationProperties.GetName(close) == "Cerrar el aviso");
            foreach (AppThemeKind kind in new[] { AppThemeKind.Dark, AppThemeKind.Light })
            {
                AppTheme.Apply(kind);
                Check($"El recuadro sigue el tema {kind}", ((Border)notice.Content).Background == AppTheme.GetBrush("WarningFill")
                    && ((TextBlock)notice.FindName("Explanation")).Foreground == AppTheme.GetBrush("WarningText"));
            }

            int renewals = 0;
            var other = new RenewalNotice();
            other.Renew += (sender, e) => renewals++;
            Click((Button)other.FindName("RenewButton"));
            Check("El botón pide renovar una vez", renewals == 1);
            Click(close);
            Check("Se cierra", notice.Visibility == Visibility.Collapsed);
            Check("Al volver a abrir ShellEd sale otra vez", Start(context, out driver));
            driver.Call("UpdateRenewalNotice");
            notice = driver.Get<RenewalNotice>("RenewalNotice");
            Check("Si no se renueva, sigue", notice.Visibility == Visibility.Visible);
            context.Service.InstallCertificate(null, CancellationToken.None);
            driver.Call("UpdateRenewalNotice");
            Check("Al renovar desaparece", notice.Visibility == Visibility.Collapsed);
            Check("Y no vuelve al abrir otra vez", !Start(context, out _));

            context.Service.Save(ModernServiceChecks.New("Uno"));
            ModernServiceChecks.MakeOld(context, context.Service.FindCertificate().Thumbprint);
            Start(context, out driver);
            notice = driver.Get<RenewalNotice>("RenewalNotice");
            context.Trust.Interrupt = true;
            Fails(() => context.Service.InstallCertificate(null, CancellationToken.None));
            driver.Call("UpdateRenewalNotice");
            Check("Si la renovación se interrumpe, el recuadro sigue y dice lo que falta", notice.Visibility == Visibility.Visible && IsAboutEntries(notice));
            Click((Button)notice.FindName("CloseButton"));
            driver.Call("UpdateRenewalNotice");
            Check("Si se cierra, no vuelve hasta abrir ShellEd otra vez", notice.Visibility == Visibility.Collapsed);
            bool shown = Start(context, out driver);
            notice = driver.Get<RenewalNotice>("RenewalNotice");
            Check("Al abrir otra vez sale con el mismo texto", shown && IsAboutEntries(notice));
            context.Trust.Calls = 0;
            string thumbprint = context.Service.FindCertificate().Thumbprint;
            driver.Show();
            Click((Button)notice.FindName("RenewButton"));
            Check("Su botón termina las entradas sin cambiar el certificado", WaitFor(() => notice.Visibility == Visibility.Collapsed, 5000)
                && context.Trust.Calls == 0 && context.Service.FindCertificate().Thumbprint == thumbprint && context.Service.GetRenewal() == ModernRenewal.None);
        }

        private static bool IsAboutEntries(RenewalNotice notice) =>
            ((TextBlock)notice.FindName("Heading")).Text == "Termina de actualizar tus entradas"
            && ((TextBlock)notice.FindName("Explanation")).Text.StartsWith("El certificado ya está al día")
            && (string)((Button)notice.FindName("RenewButton")).Content == "Actualizar entradas";

        /// <summary>Hace lo mismo que la ventana al abrirse y dice si muestra el aviso.</summary>
        private static bool Start(ModernServiceChecks.Context context, out WindowDriver driver)
        {
            WindowDriver opened = driver = ModernEditorChecks.CreateDriver(context);
            opened.Call("StartModernMenu");
            return WaitFor(() => opened.Get<RenewalNotice>("RenewalNotice").Visibility == Visibility.Visible, 1500);
        }

        private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }
}