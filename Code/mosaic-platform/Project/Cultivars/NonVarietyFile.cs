using System;
using System.Xml.Serialization;

namespace Mosaic.Project
{
    ///<summary>
    ///Non Variety file. Contains all non-varietal parameter instance.
    ///</summary>
    [Serializable, XmlInclude(typeof(CropParameterItem))]
    public class NonVarietyFile : ProjectDataFile<CropParameterItem>
    {
        public override string ID
        {
            get { return FileContainer.NonVarietyID; }
        }

    }
}
