using System;
using Mosaic.Orchestration;
using Mosaic.Registry;
using System.Xml.Serialization;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Mosaic.Project
{

    ///<summary>
    ///Contain parameter of a variety or a non-variety
    ///</summary>
    [Serializable]
    public class CropParameterItem : ProjectDataFileItemNoChild
    {
        [XmlIgnore]
        public SerializableDictionary<string, double> paramValue;

        /// <summary>The crop library it was read from; null for one made since.</summary>
        [XmlIgnore]
        public string Library { get; set; }

        #region properties

public SerializableDictionary<string, double> ParamValue
        {
            get
            {
                paramValue = new SerializableDictionary<string, double>(paramValue.OrderBy(k => k.Key).ToDictionary(pair => pair.Key, pair => pair.Value));

                return paramValue;
            }
            set { this.SetObject(ref paramValue, ref value, "ParamValue"); }
           // set { paramValue = paramValueIn; }
        }

# endregion

public CropParameterItem(string name)
    :base(name)
{
    paramValue = new SerializableDictionary<string, double>();
        }

public CropParameterItem()
    :this("")
{
}

public override void UpdatePath(string oldAbsolute, string newAbsolute)
{

}

public override void CheckWarnings()
{

}

        #region the names

        /// <summary>Every parameter the installed components read from the parameter files, by name.</summary>
        public static IReadOnlyCollection<string> ParameterNames => Names.Value;

        private static readonly Lazy<IReadOnlyCollection<string>> Names = new(() =>
            ComponentRegistry.Load().Components
                .SelectMany(c => c.Parameters).Where(p => p.Source == ParameterSource.File).Select(p => p.FileName)
                .Distinct(StringComparer.Ordinal).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList());

        #endregion
    }
}
