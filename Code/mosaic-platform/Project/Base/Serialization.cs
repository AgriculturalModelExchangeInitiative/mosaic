using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Serialization;
using Mosaic.Outputs;

namespace Mosaic.Project
{
    public static class Serialization
    {
        /// <summary>
        /// The object written as XML, safely (<see cref="SafeFile"/>: a .tmp swapped in, the old file kept as .bak). A
        /// project data file keeps the fields its items hold and the model no longer reads: the serializer drops them,
        /// they are carried from the previous version.
        /// </summary>
        public static void SerializeXml(object toSerialize, string fileName)
        {
            var xmlSerializer = new XmlSerializer(toSerialize.GetType());
            byte[] bytes;
            using (var memory = new MemoryStream())
            {
                xmlSerializer.Serialize(memory, toSerialize);
                bytes = memory.ToArray();
            }

            SafeFile.WriteBytes(fileName, CarryUnread(toSerialize, bytes, fileName) ?? bytes);
        }

        /// <summary>The serialized file with the unread fields of its items carried from the previous one; null when there are none.</summary>
        private static byte[] CarryUnread(object toSerialize, byte[] bytes, string fileName)
        {
            Type itemType = null;
            for (var type = toSerialize.GetType(); type != null && itemType == null; type = type.BaseType)
                if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ProjectDataFile<>)) itemType = type.GetGenericArguments()[0];
            if (itemType == null) return null;

            var previous = XmlCarry.Previous(fileName)?.Root?.Element("ItemsArray");
            if (previous == null) return null;

            try
            {
                System.Xml.Linq.XDocument written;
                using (var memory = new MemoryStream(bytes)) written = System.Xml.Linq.XDocument.Load(memory);
                var items = written.Root?.Element("ItemsArray");
                var itemName = items?.Elements().FirstOrDefault()?.Name.LocalName ?? previous.Elements().FirstOrDefault()?.Name.LocalName;
                if (items == null || itemName == null) return null;

                var known = new HashSet<string>(StringComparer.Ordinal) { "Comments" };
                foreach (var property in itemType.GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
                {
                    known.Add(property.Name);
                    foreach (var attribute in property.GetCustomAttributes(true))
                        switch (attribute)
                        {
                            case XmlElementAttribute { ElementName: { Length: > 0 } name }: known.Add(name); break;
                            case XmlArrayAttribute { ElementName: { Length: > 0 } name }: known.Add(name); break;
                            case XmlAttributeAttribute { AttributeName: { Length: > 0 } name }: known.Add(name); break;
                        }
                }

                bool carried = XmlCarry.Carry(items, previous, itemName, e => (string)e.Attribute("name") ?? e.Element("Name")?.Value, known, known,
                                              new HashSet<string>(StringComparer.Ordinal) { itemName });
                if (!carried) return null;

                using (var memory = new MemoryStream())
                {
                    written.Save(memory);
                    return memory.ToArray();
                }
            }
            catch (Exception)
            {
                return null;   // carrying is a courtesy: the file itself is written as the serializer wrote it
            }
        }

        public static object DeserializeXml(Type typeToDeserialize, string fileName, bool ReadWrite=true)
        {
            object deserialized;
            var xmlSerializer = new XmlSerializer(typeToDeserialize);
            if (ReadWrite)
            {
                using (var fileStream = new FileStream(fileName, FileMode.Open))
                {
                    deserialized = xmlSerializer.Deserialize(fileStream);
                    fileStream.Close();
                }
                return deserialized;
            }
            else
            {
                using (var fileStream = new FileStream(fileName, FileMode.Open,FileAccess.Read))
                {
                    deserialized = xmlSerializer.Deserialize(fileStream);
                    fileStream.Close();
                }
                return deserialized;

            }
        }


        

///<summary>
///Deserialization of a generic type
///</summary>
///<typeparam name="T"></typeparam>
///<param name="fuleFullPath"></param>
///<returns></returns>
        public static T DeserializeToObj<T>(string fuleFullPath)
        {
            var xmlSerializer = new XmlSerializer(typeof(T));
            using (var reader = new FileStream(fuleFullPath, FileMode.Open))
            {
                return (T)xmlSerializer.Deserialize(reader);
            }
        }

    }
}
