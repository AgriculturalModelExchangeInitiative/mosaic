using System;
using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Media;

namespace Mosaic.Ui
{
    /// <summary>
    /// The list beside a page — managements, sites, output formats, parameter sections, treatments —, one look for all:
    /// on a soft panel rather than in a box, a search above when the list is long, groups under small faint headers,
    /// what acts on the list at its foot.
    /// </summary>
    public sealed class SideList : Border
    {
        private readonly DockPanel _dock = new();
        private Func<object, string> _textOf = o => o?.ToString();

        public ListBox List { get; }
        public SearchBox Search { get; }

        public SideList(double width, bool searchable = true, ListBox list = null)
        {
            Width = width;
            Margin = new Thickness(16, 0, 12, 12);
            Padding = new Thickness(6);
            CornerRadius = new CornerRadius(10);
            Background = new SolidColorBrush(Color.FromRgb(0xF4, 0xF4, 0xF7));
            Child = _dock;

            List = list ?? new ListBox();
            ScrollViewer.SetHorizontalScrollBarVisibility(List, ScrollBarVisibility.Disabled);
            List.GroupStyle.Add(new GroupStyle
            {
                HeaderTemplate = (DataTemplate)XamlReader.Parse(
                    "<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>"
                    + "<TextBlock Text='{Binding Name}' FontSize='12' FontWeight='SemiBold' Foreground='#45454E' Margin='8,12,0,4'/></DataTemplate>"),
            });

            if (searchable)
            {
                Search = new SearchBox { Margin = new Thickness(0, 0, 0, 6) };
                Search.Changed += Refilter;
                DockPanel.SetDock(Search, Dock.Top);
                _dock.Children.Add(Search);
            }
            _dock.Children.Add(List);
        }

        /// <summary>What acts on the list — New, Duplicate, Delete —, at its foot.</summary>
        public void SetActions(FrameworkElement actions)
        {
            _dock.Children.Remove(List);
            DockPanel.SetDock(actions, Dock.Bottom);
            _dock.Children.Add(actions);
            _dock.Children.Add(List);
        }

        /// <summary>The list's items, grouped by a property when one is named, filtered by the search on their text.</summary>
        public void SetItems(IEnumerable items, string groupBy = null, Func<object, string> textOf = null)
        {
            if (textOf != null) _textOf = textOf;
            List.ItemsSource = items;
            if (items == null) return;
            var view = CollectionViewSource.GetDefaultView(items);
            if (view == null) return;
            if (groupBy != null && view.CanGroup)
            {
                view.GroupDescriptions.Clear();
                view.GroupDescriptions.Add(new PropertyGroupDescription(groupBy));
            }
            if (Search != null && view.CanFilter) view.Filter = o => Search.Matches(_textOf(o));
        }

        private void Refilter()
        {
            if (List.ItemsSource != null) CollectionViewSource.GetDefaultView(List.ItemsSource)?.Refresh();
        }
    }
}
