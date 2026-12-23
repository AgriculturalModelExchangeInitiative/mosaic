using System;
using System.Xml.Serialization;

namespace Mosaic.Project
{
    ///<summary>
    ///Soil file. Contains all instance of Soil profile.
    ///</summary>
    [Serializable, XmlInclude(typeof(SoilItem))]
    public class SoilFile : ProjectDataFile<SoilItem>
    {
        public override string ID
        {
            get { return FileContainer.SoilID; }
        }

    }
}
