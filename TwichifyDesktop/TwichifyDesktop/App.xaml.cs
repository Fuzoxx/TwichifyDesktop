using System.Windows;

namespace TwichifyDesktop;

public partial class App : Application
{
    private const string InstanceName = "TwichifyDesktop.Instance";
    private const string ShowName = "TwichifyDesktop.Show";

    private Mutex? _mutex;
    private EventWaitHandle? _show;

    protected override void OnStartup(StartupEventArgs e)
    {
        // Une seule instance : l'application reste dans la zone de notification, un second lancement la réaffiche.
        _mutex = new Mutex(true, InstanceName, out var isFirst);
        _show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowName);

        if (!isFirst)
        {
            _show.Set();
            Environment.Exit(0);
        }

        ThreadPool.RegisterWaitForSingleObject(
            _show,
            (_, _) => Dispatcher.BeginInvoke(() => (MainWindow as MainWindow)?.ShowFromTray()),
            null,
            Timeout.Infinite,
            executeOnlyOnce: false);

        base.OnStartup(e);
    }
}
