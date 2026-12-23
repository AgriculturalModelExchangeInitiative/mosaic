using System.Xml.Serialization;
using Mosaic.Project;

namespace Mosaic.Runs
{
    [XmlInclude(typeof(RunItem))]
    public class RunFile : ProjectDataFile<RunItem>
    {
        public override string ID
        {
            get { return FileContainer.RunID; }
        }

    }
}
