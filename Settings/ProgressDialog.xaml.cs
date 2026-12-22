using System;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace ShellEd
{
    /// <summary>Bloquea la ventana mientras termina una tarea larga. Si acaba enseguida, no llega a mostrarse.</summary>
    public partial class ProgressDialog : Window
    {
        private const int DelayMilliseconds = 300;
        private readonly CancellationTokenSource cancellation;
        private readonly bool canCancel;
        private bool isFinished;

        private ProgressDialog(string message, CancellationTokenSource cancellation, bool canCancel)
        {
            this.cancellation = cancellation;
            this.canCancel = canCancel;
            InitializeComponent();
            Message.Text = message;
            CancelButton.Visibility = canCancel ? Visibility.Visible : Visibility.Collapsed;
        }

        internal static void Run(Window owner, string message, Action work)
        {
            Run(owner, message, (progress, token) => work(), false);
        }

        /// <summary>Hace el trabajo en segundo plano y vuelve cuando termina. Los errores se producen aquí.</summary>
        internal static void Run(Window owner, string message, Action<IProgress<double>, CancellationToken> work, bool canCancel)
        {
            using var cancellation = new CancellationTokenSource();
            var dialog = new ProgressDialog(message, cancellation, canCancel);
            if (owner.IsLoaded) dialog.Owner = owner;
            var progress = new Progress<double>(dialog.ShowProgress);
            Task task = Task.Run(() => work(progress, cancellation.Token));
            if (!((IAsyncResult)task).AsyncWaitHandle.WaitOne(DelayMilliseconds))
            {
                task.ContinueWith(_ => dialog.Dispatcher.BeginInvoke(new Action(dialog.Finish)), TaskScheduler.Default);
                dialog.ShowDialog();
            }
            task.GetAwaiter().GetResult();
        }

        private void ShowProgress(double value)
        {
            // Al completarse queda el último paso, que no se puede medir ni cancelar.
            Bar.IsIndeterminate = value >= 1;
            Bar.Value = value;
            CancelButton.IsEnabled = value < 1;
        }

        private void Finish()
        {
            isFinished = true;
            Close();
        }

        private void Window_Closing(object sender, CancelEventArgs e)
        {
            if (isFinished) return;
            e.Cancel = true;
            if (!canCancel || !CancelButton.IsEnabled) return;
            CancelButton.IsEnabled = false;
            cancellation.Cancel();
        }
    }
}
