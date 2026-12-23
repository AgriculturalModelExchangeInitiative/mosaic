using System;
using System.Xml.Serialization;

namespace Mosaic.Project
{
    //TR - 05/22
    ///<summary>
    ///Envirotyping file. Contains instance of Envirotyping. Envirotyping specify 
    ///algorithms to use.
    ///</summary>
    [Serializable, XmlInclude(typeof(EnvirotypingItem))]
    public class EnvirotypingFile : ProjectDataFile<EnvirotypingItem>
    {
        public override string ID
        {
            get { return FileContainer.EnvirotypingID; }
        }

    }
}
