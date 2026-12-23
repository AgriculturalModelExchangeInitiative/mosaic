using System;
using System.Xml.Serialization;

namespace Mosaic.Project
{
    ///<summary>
    ///Genotype file. Contains all instance of Genotype.
    ///</summary>
    [Serializable, XmlInclude(typeof(CropParameterItem))]
    public class VarietyFile : ProjectDataFile<CropParameterItem>
    {
        public override string ID
        {
            get { return FileContainer.VarietyID; }
        }

    }
}
