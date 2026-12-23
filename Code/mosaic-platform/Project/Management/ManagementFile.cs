using System;
using System.Xml.Serialization;

namespace Mosaic.Project
{
    ///<summary>
    ///Management file. Contains instance of Management.
    ///</summary>
    [Serializable, XmlInclude(typeof(ManagementItem))]
    public class ManagementFile : ProjectDataFile<ManagementItem>
    //public class MaizeManItem : ProjectDataFile<MaizeManItem>
    {
        public override string ID
        {
            get { return FileContainer.ManagementID; }
        }

    }
}
