using System.IO;
using System.Xml.Serialization;

namespace Mosaic.Project
{
    public static class CloneHelper
    {
        public static T Cast<T>(this object toCast) { return (toCast is T) ? (T)toCast : default(T); }

        static readonly MemoryStream memoryStream;

        static CloneHelper()
        {
            memoryStream = new MemoryStream();
        }

        public static T Clone<T>(this T toClone)
        {
            // using binary formatter produce memory leak

            memoryStream.Seek(0, SeekOrigin.Begin);
            if (toClone != null)
            {
                var xmlSerializer = new XmlSerializer(toClone.GetType());
                xmlSerializer.Serialize(memoryStream, toClone);

                memoryStream.Seek(0, SeekOrigin.Begin);
                var clone = Cast<T>(xmlSerializer.Deserialize(memoryStream));

                memoryStream.SetLength(0);

                return clone;
            }
            else return default(T);
        }
    }
}
