using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Windows;
using DryIoc;
using LogGrokX.Data;
using LogGrokX.Diagnostics;
using LogGrokX.Localization;
using LogGrokX.MarkedLines;
using LogGrokX.Search;
using LogGrokX.Symbols;
using LogGrokX.Theming;
using LogGrokX.Platform;

namespace LogGrokX.Bootstrap
{
    public partial class App
    {
        private readonly Container _container;
        // WPF generates a parameterless construction site alongside our explicit EntryPoint.
        public App() : this(ApplicationSettings.Load()) { }

        public App(ApplicationSettings settings)
        {
            LocalizationService.Initialize(settings.ViewSettings.Language);
            TracesLogger.Initialize();
            ExceptionsLogger.Initialize();
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            _container = new Container();

            Trace.TraceInformation($"Git info: {ThisAssembly.Git.Branch}:{ThisAssembly.Git.Commit}");

            RegisterDependencies(_container, new WpfUiDispatcher(Dispatcher), new WindowsDesktopService(), settings);
            Trace.TraceInformation("Initialization complete.");
            
            InitializeComponent();
        }

        public void OnNextInstanceStared(IEnumerable<string> commandLine)
        {
            ProcessCommandLine(commandLine);

            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (MainWindow == null) throw new InvalidOperationException();
                if (MainWindow.WindowState == WindowState.Minimized)
                {
                    MainWindow.WindowState = WindowState.Normal;
                }

                MainWindow.Activate();
                MainWindow.Topmost = true;
                MainWindow.Topmost = false;
                MainWindow.Focus(); 
            }));
        }

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            PerfProbe.Start();

            _container.Resolve<UiThemeService>().ApplySavedTheme(
                _container.Resolve<ApplicationSettings>().ViewSettings.AccentColor);

            var mainWindow = _container.Resolve<MainWindow>();
            mainWindow.Show();
            ShowWhatsNewIfAny(mainWindow);
            _container.Resolve<UpdateCheckService>().CheckOnStartup();
            
            ProcessCommandLine(e.Args.Where(item => item != null));
        }

        private void ShowWhatsNewIfAny(Window owner)
        {
            var pending = _container.Resolve<UpdateRestartStore>().TakePendingReleaseForCurrentVersion();
            if (pending == null)
                return;

            var create = _container.Resolve<Func<PendingRelease, WhatsNewViewModel>>();
            var window = new WhatsNewWindow(create(pending));
            if (owner.IsVisible)
                window.Owner = owner;
            window.Show();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            base.OnExit(e);
            _container.Resolve<UpdateCheckService>().LaunchPendingInstaller();
            _container.Resolve<SearchAutocompleteCache>().Save();
            _container.Resolve<SavedSearchPatternStore>().Save();
            _container.Dispose();
        }

        internal static void RegisterDependencies(Container container, IUiDispatcher dispatcher, IDesktopService desktop,
            ApplicationSettings settings)
        {
            LoggerRegistrationHelper.Register(container);
            DocumentContainer.Register(container);
            container.RegisterInstance(settings);
            container.RegisterInstance(settings.Monitor);
            container.Register<MainWindowViewModel>(Reuse.Singleton);
            container.Register<BulkOperationService>(Reuse.Singleton);
            container.Register<SearchAutocompleteCache>(Reuse.Singleton); 
            container.Register<SavedSearchPatternStore>(Reuse.Singleton);
            container.RegisterInstance<IUiDispatcher>(dispatcher);
            container.Register<DisplaySettingsMonitor>(Reuse.Singleton,
                Made.Of(() => new DisplaySettingsMonitor(Arg.Of<IUiDispatcher>(), Arg.Of<CallStackSymbolService>(), Arg.Of<SettingsMonitor>())));
            container.Register<ISymbolReader, DbgHelpSymbolReader>(Reuse.Singleton);
            container.Register<ICallStackPresenter, WpfCallStackPresenter>(Reuse.Singleton);
            container.RegisterDelegate(_ =>
            {
                var handler = new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) };
                var client = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(5) };
                client.DefaultRequestHeaders.UserAgent.ParseAdd("Microsoft-Symbol-Server/10.0.0.0");
                client.DefaultRequestHeaders.UserAgent.ParseAdd("LogGrokX");
                return client;
            }, Reuse.Singleton);
            container.Register<CallStackSymbolService>(Reuse.Singleton);
            container.Register<UpdateHttpClients>(Reuse.Singleton);
            container.RegisterInstance<IDesktopService>(desktop);
            container.Register<IUpdatePresenter, WpfUpdatePresenter>(Reuse.Singleton);
            container.Register<IAppDialogs, WpfAppDialogs>(Reuse.Singleton);
            container.Register<IColorValidator, WpfColorValidator>(Reuse.Singleton);
            container.Register<Settings.SettingsViewModel>();
            container.Register<UiThemeService>(Reuse.Singleton);
            container.RegisterMapping<IThemeService, UiThemeService>();
            container.Register<TimelinePlacementService>(Reuse.Singleton);
            container.Register<ITextSizePresenter, WpfTextSizePresenter>(Reuse.Singleton);
            container.Register<TextZoomService>(Reuse.Singleton);
            container.Register<ThreadGroupingService>(Reuse.Singleton);
            container.Register<MergedFilesViewService>(Reuse.Singleton);
            container.Register<UpdateIndicatorService>(Reuse.Singleton);
            container.Register<IApplicationLifetime, WpfApplicationLifetime>(Reuse.Singleton);
            container.RegisterDelegate(_ => new UpdateRestartStore(
                HomeDirectoryPathProvider.GetDataFileFullPath, BuildInfo.Version), Reuse.Singleton);
            container.Register<SupportViewModel>();
            container.Register<WhatsNewViewModel>();
            container.Register<UpdateCheckService>(Reuse.Singleton);
            container.RegisterMapping<IUpdateService, UpdateCheckService>();
            container.Register<MarkedLinesViewModel>(setup: Setup.With(allowDisposableTransient: true));
            container.Register<MainWindow>();
        }

        private void ProcessCommandLine(IEnumerable<string> commandLine)
        {
            var mainVm = _container.Resolve<MainWindowViewModel>();
            foreach (var item in commandLine)
            {
                if (item == UpdateCheckService.RestoreFilesArgument)
                {
                    var documents = _container.Resolve<UpdateRestartStore>().TakeRestartDocuments();
                    Dispatcher.BeginInvoke(new Action(() => mainVm.RestoreDocuments(documents)));
                }
                else
                {
                    Dispatcher.BeginInvoke(new Action(() => mainVm.AddDocument(item)));
                }
            }
        }
    }
}
