using System;
using System.Xml.Serialization;

namespace Mosaic.Project
{
    //TR - 10/22
    ///<summary>
    ///Graph file. Contains instance of GraphFile. Graph specify 
    ///algorithms to use.
    ///</summary>
    [Serializable, XmlInclude(typeof(GraphItem))]
    public class GraphFile : ProjectDataFile<GraphItem>
    {
        public override string ID
        {
            get { return FileContainer.GraphID; }
        }

    }
}
