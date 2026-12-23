using System.Linq;
using System;

namespace Mosaic.Project
{
    public class WarningList : BaseBindingList<WarningItem>
    {
        #region singleton design

        private static readonly WarningList Instance = new WarningList();
        public static WarningList This { get { return Instance; } }

        #endregion 
        
        private WarningList()
        {
            AllowEdit = false;
            AllowNew = false;
        }

        // One list for the whole process, written from wherever a project item changes -- MOSAIC's runs change
        // items on a worker thread while its window reads and changes them: unguarded, two writes at once left an
        // empty slot in the list, and the next reader stopped on it (22 Oct. 2026).
        private readonly object _gate = new object();

        /// <summary>The warnings as they are now, read under the list's lock.</summary>
        public System.Collections.Generic.List<WarningItem> Snapshot()
        {
            lock (_gate) return this.Where(wi => wi != null).ToList();
        }

        public void Clear(IProjectItem item)
        {
            lock (_gate)
            {
                var itemToRemove = this.FirstOrDefault(wi => wi != null && ReferenceEquals(wi.ProjectItem, item));
                while (itemToRemove != null)
                {
                    Remove(itemToRemove);
                    itemToRemove = this.FirstOrDefault(wi => wi != null && ReferenceEquals(wi.ProjectItem, item));
                }
            }
        }

        public void NotifyPropertyChanged(IProjectItem item, string info)
        {
            if (info == "Name" || info == "Parent")
            {
                foreach (var wi in Snapshot())
                {
                    if (ReferenceEquals(wi.ProjectItem, item))
                    {
                        wi.NotifyPropertyChanged("FileID");
                        wi.NotifyPropertyChanged("ItemName");
                    }
                }
            }
        }

        public void CheckStatus(IProjectItem item, string propertyName, string format, object[] arguments, bool warningIfFalse)
        {
            lock (_gate)
            {
                if (warningIfFalse)
                {
                    var itemToRemove = this.FirstOrDefault(wi => wi != null && ReferenceEquals(wi.ProjectItem, item) && wi.PropertyName == propertyName && wi.Format == format);
                    if (itemToRemove != null) Remove(itemToRemove);
                }
                else
                {
                    var itemToAdd = this.FirstOrDefault(wi => wi != null && ReferenceEquals(wi.ProjectItem, item) && wi.PropertyName == propertyName && wi.Format == format);
                    if (itemToAdd == null)
                    {
                        itemToAdd = new WarningItem(item, propertyName, format);
                        itemToAdd.Arguments = arguments;
                        Add(itemToAdd);
                    }
                    else itemToAdd.Arguments = arguments;
                }
            }
        }
    }
}
