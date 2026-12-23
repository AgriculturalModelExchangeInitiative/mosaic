using System.ComponentModel;
using System.Reflection;

namespace Mosaic.Project
{
    public class BaseBindingList<TChildType> : BindingList<TChildType>
    {
        public BaseBindingList()
        {
            RaiseListChangedEvents = true;
            AllowEdit = true;
            AllowNew = true;
            AllowRemove = true;
        }

        public new void OnListChanged(ListChangedEventArgs e)
        {
            base.OnListChanged(e);
        }

        protected override void RemoveItem(int index)
        {
            var projectItem = this[index] as IProjectItem;
            var warningItem = projectItem as WarningItem;
            if (projectItem != null && warningItem == null)
            {
                WarningList.This.Clear(projectItem);
                var child = projectItem as IChild;
                if (child != null)
                {
                    child.Parent = null;
                }
            }
            base.RemoveItem(index);
        }

        protected override void ClearItems()
        {
            foreach (var item in this)
            {
                var projectItem = item as IProjectItem;
                var warningItem = projectItem as WarningItem;
                if (projectItem == null || warningItem != null) continue;

                WarningList.This.Clear(projectItem);
                var child = projectItem as IChild;
                if (child != null)
                {
                    child.Parent = null;
                }
            }
            base.ClearItems();
        }

}
}
