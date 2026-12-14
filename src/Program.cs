using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Interop;
using System.Windows.Media;

[assembly: AssemblyTitle("待办笔记 · WorkDesk")]
[assembly: AssemblyProduct("待办笔记")]
[assembly: AssemblyDescription("Windows 工作待办与总结")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]
[assembly: AssemblyVersion("2.0.12.0")]
[assembly: AssemblyFileVersion("2.0.12.0")]

namespace WorkDesk
{
    internal static class Program
    {
        static Program()
        {
            EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
                new RoutedEventHandler(WindowFrame.OnLoaded));
        }

        [STAThread]
        public static int Main(string[] args)
        {
            string settingsDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WorkDesk");
            var store = new StateStore(settingsDirectory);
            try
            {
                using (var mutex = new Mutex(false, @"Local\WorkDesk.Instance.v1"))
                using (var activation = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\WorkDesk.Activate.v1"))
                {
                    bool ownsMutex;
                    try { ownsMutex = mutex.WaitOne(0); }
                    catch (AbandonedMutexException) { ownsMutex = true; }
                    if (!ownsMutex) { activation.Set(); return 0; }

                    try
                    {
                        var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                        LoadTheme(application);
                        store = StateStore.Open(settingsDirectory);
                        var window = new MainWindow(store, store.Load());
                        application.MainWindow = window;
                        var registered = ThreadPool.RegisterWaitForSingleObject(activation, delegate {
                            application.Dispatcher.BeginInvoke(new Action(window.ShowWorkspace));
                        }, null, Timeout.Infinite, false);
                        try
                        {
                            using (var desktop = new DesktopHost(application, window))
                            {
                                if (Array.IndexOf(args, "--tray") < 0) window.ShowWorkspace();
                                desktop.Start();
                                return application.Run();
                            }
                        }
                        finally { registered.Unregister(null); }
                    }
                    finally { mutex.ReleaseMutex(); }
                }
            }
            catch (Exception ex)
            {
                new DeskPrompt(null, "待办笔记无法启动", "请检查下方错误详情。", ex.Message + "\n\n数据文件：" + store.FilePath).ShowDialog();
                return 1;
            }
        }

        internal static void LoadTheme(Application app)
        {
            RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
            app.Resources.MergedDictionaries.Add((ResourceDictionary)LoadXaml("Theme.xaml"));
            AppearancePalette.Apply(app.Resources, ThemeColor.ClassicPurple, WorkspaceStyle.Original);
        }

        internal static object LoadXaml(string name)
        {
            using (var stream = typeof(Program).Assembly.GetManifestResourceStream("WorkDesk." + name))
                return XamlReader.Load(stream);
        }
    }
}
