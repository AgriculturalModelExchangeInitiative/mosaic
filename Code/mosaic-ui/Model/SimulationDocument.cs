using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;

namespace Mosaic.Ui
{
    /// <summary>
    /// The simulation's page, as the item pages are laid out (<see cref="SideList"/>, <see cref="FormLook"/>): the project's
    /// treatments on the left, grouped by run, a search above them; on the right, the chosen treatment's simulation — its
    /// clock, its crop calendar — edited in place in the files that hold it (<see cref="SimulationSettings"/>), saved with
    /// the project. Each block says the item it writes, and when other treatments share it. The page shows at once, its
    /// blocks fill one after the other.
    /// </summary>
    public sealed class SimulationDocument : DockPanel
    {
        private readonly SideList _side = new(270);
        private readonly ScrollViewer _page = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 16, 0) };
        private readonly List<ItemDocument> _forms = new();
        private List<Treatment> _treatments = new();
        private string _chosen;

        /// <summary>Counts the treatments shown: a block built for one already left is dropped.</summary>
        private int _showing;

        /// <summary>What an edit tells the window: its files modified, to be saved.</summary>
        public ItemHost Host { get; set; }

        /// <summary>An item opened in its own page — its file's id, its name —: the whole site, the whole management.</summary>
        public event Action<string, string> OpenItem;

        public SimulationDocument()
        {
            Background = FormLook.Page;
            var head = new TextBlock { Text = "Simulation", FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(18, 12, 18, 10) };
            SetDock(head, Dock.Top);
            Children.Add(head);

            _side.List.DisplayMemberPath = nameof(Treatment.Name);
            SetDock(_side, Dock.Left);
            Children.Add(_side);
            Children.Add(_page);

            _side.List.SelectionChanged += (_, _) => { if (_side.List.SelectedItem is Treatment t) Show(t); };
        }

        /// <summary>The project's treatments read again — a project opened, a run changed —, the chosen one kept.</summary>
        public void Reload()
        {
            _treatments = SimulationSettings.Treatments();
            _side.SetItems(_treatments, nameof(Treatment.Run), o => o is Treatment t ? t.Label + " " + t.Management : "");
            _side.List.SelectedItem = _treatments.FirstOrDefault(t => t.Label == _chosen) ?? _treatments.FirstOrDefault();
            if (_side.List.SelectedItem == null) Show(null);
        }

        private void Show(Treatment treatment)
        {
            _showing++;
            foreach (var form in _forms) form.ShowItem(null);
            _forms.Clear();

            if (treatment == null)
            {
                _page.Content = new TextBlock
                {
                    Text = "The project has no run: its treatments say when their simulation starts, sows and ends.",
                    Foreground = CardLook.Faint, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6),
                };
                return;
            }
            _chosen = treatment.Label;

            // the page at once, its cards empty; each block built after, one at a time, while the treatment is still shown
            var page = new StackPanel { MaxWidth = 1000, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 24) };
            page.Children.Add(new TextBlock { Text = treatment.Label, FontSize = 16, FontWeight = FontWeights.SemiBold });
            int showing = _showing;
            foreach (var part in SimulationSettings.Blocks.GroupBy(b => b.Part))
            {
                var body = new StackPanel();
                page.Children.Add(FormLook.Card(part.Key, null, body));
                if (part.Key == SimulationSettings.Clock) body.Children.Add(StepLine(treatment));
                foreach (var block in part)
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (showing == _showing) body.Children.Add(Block(block, treatment));
                    }), DispatcherPriority.Background);
            }
            _page.Content = page;
            _page.ScrollToTop();
        }

        /// <summary>
        /// The clock's step: a day; and where the hourly profiles of the components by the hour come from — the weather
        /// file when it is hourly, worked out from the step's minimum and maximum otherwise —, read off the site's format.
        /// </summary>
        private static FrameworkElement StepLine(Treatment treatment)
        {
            var site = ItemDocument.Find(Mosaic.Project.FileContainer.SiteID, treatment.Site) as Mosaic.Project.SiteItem;
            bool hourly = site?.Format is Mosaic.Project.WeatherFileFormat.YearJdayHourlyTempRainRadWindVp
                                       or Mosaic.Project.WeatherFileFormat.YearJdayTempRainRadWindVpHourly;
            var line = new TextBlock { FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 4) };
            line.Inlines.Add(new Run("Time step  ") { Foreground = CardLook.Faint });
            line.Inlines.Add(new Run("the step") { Foreground = CardLook.Ink, FontWeight = FontWeights.SemiBold });
            line.Inlines.Add(new Run("   ·   hourly profiles  ") { Foreground = CardLook.Faint });
            line.Inlines.Add(new Run(site == null ? "no site" : hourly ? "from the weather file" : "worked out from the day's min and max")
            {
                Foreground = CardLook.Ink,
            });
            line.ToolTip = "The hourly components compute hour by hour inside the day; the site's weather format says where their hourly values come from.";
            return line;
        }

        /// <summary>One block: the item it writes — and who else shares it —, then its fields.</summary>
        private FrameworkElement Block(SimulationSettings.Block block, Treatment treatment)
        {
            var panel = new StackPanel { Margin = new Thickness(0, 4, 0, 6) };
            var name = block.ItemOf(treatment);
            var line = new DockPanel { LastChildFill = true };
            var where = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            where.Inlines.Add(new Run(block.File + "  ") { Foreground = CardLook.Faint });
            var item = ItemDocument.Find(block.Fields.FileId, name);
            if (item == null)
            {
                where.Inlines.Add(new Run(string.IsNullOrEmpty(name) ? "the treatment names none" : $"“{name}” is not in the project's file")
                {
                    Foreground = CardLook.AmberInk,
                });
                line.Children.Add(where);
                panel.Children.Add(line);
                return panel;
            }
            where.Inlines.Add(new Run(name) { FontWeight = FontWeights.SemiBold, Foreground = CardLook.Ink });
            int shared = _treatments.Count(t => block.ItemOf(t) == name);
            if (shared > 1)
            {
                where.Inlines.Add(CardLook.Tag($"shared by {shared} treatments", warm: true));
                where.ToolTip = "A change here changes them all";
            }
            // the whole item, in its own page
            var open = ButtonLook.Icon("", $"Open “{name}” in its page", () => OpenItem?.Invoke(block.Fields.FileId, name));
            open.Margin = new Thickness(6, 0, 0, 0);
            DockPanel.SetDock(open, Dock.Right);
            line.Children.Add(open);
            line.Children.Add(where);
            panel.Children.Add(line);

            var form = new ItemDocument(block.Fields, Host ?? new ItemHost(() => { }, (_, _, _) => { }, (_, _) => Array.Empty<string>(), _ => { }),
                                        formOnly: true, compact: false);
            form.ShowItem(item);
            _forms.Add(form);
            panel.Children.Add(form);
            return panel;
        }
    }
}
