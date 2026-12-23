using System;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Threading;

namespace Mosaic.Ui
{
    public partial class App : Application
    {
        /// <summary>Where the errors the application survives are written, one block each.</summary>
        public static string ErrorLog => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MOSAIC", "errors.log");

        protected override void OnStartup(StartupEventArgs e)
        {
            // every window, and what it holds, in Windows 11's own face — Segoe UI where it is missing
            System.Windows.Documents.TextElement.FontFamilyProperty.OverrideMetadata(typeof(Window),
                new FrameworkPropertyMetadata(new System.Windows.Media.FontFamily("Segoe UI Variable Text, Segoe UI")));

            // a block of a multiple run's treatments, for the window that runs them in parallel: no window of its own
            // (its library, the window's, comes by the environment it inherits)
            if (e.Args.Length > 0 && e.Args[0] == "--worker")
            {
                Mosaic.Components.PackageLibrary.InMemory = true;
                int code = Mosaic.Runs.ParallelRun.Work(e.Args[1..], Console.Out);
                Console.Out.Flush();
                Environment.Exit(code);
            }

            // the same, kept alive for a calibration's evaluations: one block per line of its input
            if (e.Args.Length > 0 && e.Args[0] == "--serve")
            {
                Mosaic.Components.PackageLibrary.InMemory = true;
                int code = Mosaic.Runs.ParallelRun.Serve(Console.In, Console.Out);
                Console.Out.Flush();
                Environment.Exit(code);
            }

            // a click that throws must not close the application with the user's work in it: said, written down, survived
            DispatcherUnhandledException += Survive;
            AppDomain.CurrentDomain.UnhandledException += (_, args) => Write(args.ExceptionObject as Exception);
            TaskScheduler.UnobservedTaskException += (_, args) =>
            {
                Write(args.Exception);
                args.SetObserved();
            };

            // WPF reads and writes dates in en-US whatever the machine says: a sowing typed 03/05 on a French post
            // became the 5th of March. Every date picker takes the machine's own language.
            var language = XmlLanguage.GetLanguage(CultureInfo.CurrentCulture.IetfLanguageTag);
            EventManager.RegisterClassHandler(typeof(DatePicker), FrameworkElement.LoadedEvent,
                new RoutedEventHandler((sender, _) => ((DatePicker)sender).Language = language));

            // a table keeps the wheel even when it has nothing to scroll: the page around it no longer moved. What it
            // cannot scroll itself — no bar, or at its end — goes to what holds it
            foreach (var type in new[] { typeof(DataGrid), typeof(ListBox), typeof(TreeView) })
                EventManager.RegisterClassHandler(type, UIElement.PreviewMouseWheelEvent,
                    new System.Windows.Input.MouseWheelEventHandler(PassWheelOn));

            // the modeller's library, before any registry is read: its models and components take precedence over the shipped ones
            Mosaic.Registry.ModelLibrary.Folder = DesignSettings.Library;
            base.OnStartup(e);
        }

        private static void PassWheelOn(object sender, System.Windows.Input.MouseWheelEventArgs e)
        {
            if (e.Handled || sender is not DependencyObject control) return;
            // the wheel over a cell's open dropdown (its list is a popup, outside the table): the list scrolls, not the page
            if (e.OriginalSource is System.Windows.Media.Visual over && control is System.Windows.Media.Visual table
                && !over.IsDescendantOf(table)) return;
            if (System.Windows.Input.Mouse.Captured is ComboBox { IsDropDownOpen: true }) return;
            var own = InnerScrollViewer(control);
            bool canScroll = own != null && (e.Delta > 0 ? own.VerticalOffset > 0 : own.VerticalOffset < own.ScrollableHeight);
            if (canScroll) return;
            var parent = System.Windows.Media.VisualTreeHelper.GetParent(control) as UIElement;
            if (parent == null) return;
            e.Handled = true;
            parent.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
            {
                RoutedEvent = UIElement.MouseWheelEvent, Source = control,
            });
        }

        private static ScrollViewer InnerScrollViewer(DependencyObject control)
        {
            for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(control); i++)
            {
                var child = System.Windows.Media.VisualTreeHelper.GetChild(control, i);
                if (child is ScrollViewer viewer) return viewer;
                if (InnerScrollViewer(child) is { } deeper) return deeper;
            }
            return null;
        }

        private void Survive(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            Write(e.Exception);
            e.Handled = true;
            MessageBox.Show(
                "An error occurred; the application carries on:\n\n" + e.Exception.Message
                + "\n\nSave your work. The details are in " + ErrorLog + ".",
                "MOSAIC", MessageBoxButton.OK, MessageBoxImage.Error);
        }

        private static void Write(Exception error)
        {
            if (error == null) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(ErrorLog)!);
                File.AppendAllText(ErrorLog, $"--- {DateTime.Now:yyyy-MM-dd HH:mm:ss}\n{error}\n\n");
            }
            catch (IOException)
            {
                // nowhere to write it: the dialog still says it
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
