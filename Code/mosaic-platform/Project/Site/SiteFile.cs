using System;
using System.Xml.Serialization;

namespace Mosaic.Project
{
    ///<summary>
    ///Site file. Contains instance of Sites.Site.
    ///</summary>
    [Serializable, XmlInclude(typeof(SiteItem))]
    public class SiteFile : ProjectDataFile<SiteItem>
    {
        public override string ID
        {
            get { return FileContainer.SiteID; }
        }

    }
}
